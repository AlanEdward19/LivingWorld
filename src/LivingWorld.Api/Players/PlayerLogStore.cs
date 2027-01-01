using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>O registro de comandos do jogador persistido ao lado do save (ADR-0048, AD-197a): <c>{mundo}.players.base.json</c> é o
/// snapshot do mundo antes do primeiro comando aceito desde que o mundo foi aberto, e <c>{mundo}.players.log</c> tem um comando
/// por linha (JSON), gravado e descarregado no disco antes da resposta. Reaplicar base + registro até o tick do save reproduz o
/// hash do mundo salvo, também depois de reiniciar o hospedeiro (<see cref="PlayerReplay"/>). Sem pasta (mundo em memória), só
/// guarda em memória. A base se copia na hora e se escreve ao lado (com mil pessoas eram 0,9 s de mundo parado, #691): até ela
/// chegar ao disco não há arquivo de base, e nunca o de antes com o registro novo. Não é estado do mundo: fora do snapshot e do hash. Chamado sob a trava do mundo.</summary>
public sealed class PlayerLogStore(string? directory)
{
    private static readonly JsonSerializerOptions Json = new() { Converters = { new JsonStringEnumConverter() } };

    private string? _worldKey;
    private WorldState? _world;
    private Task<string>? _text; // a cópia do mundo de antes do primeiro comando, já em texto
    private Task<string>? _base; // a mesma, no disco
    private readonly List<PlayerCommandRecord> _records = [];
    private readonly Dictionary<string, long?> _lastConducted = []; // #1196: por mundo, lido do disco uma vez

    public string? BaseSnapshot => _base?.GetAwaiter().GetResult();

    /// <summary>Espera a base chegar ao disco: o processo vai fechar, ou alguém vai ler os arquivos. Se ela falhou, quem a pede (<see cref="BaseSnapshot"/>) recebe a falha.</summary>
    public void Settle() => (_base as IAsyncResult)?.AsyncWaitHandle.WaitOne();

    public IReadOnlyList<PlayerCommandRecord> Records => _records;

    /// <summary>Antes de aplicar um comando ao mundo <paramref name="worldKey"/>: na primeira vez desde que o mundo foi aberto
    /// (ou trocado), fixa a base com o mundo como está e começa um registro novo. Se o mundo já roda com Δ diferente de uma hora
    /// (ADR-0050), o registro começa com essa duração (sequência -1), porque o replay parte de uma hora. Se o disco recusou a base, ela se grava de novo aqui: é a mesma cópia,
    /// e o registro que já corre continua a ser o dela. Se nem a cópia saiu, base e registro recomeçam deste instante.</summary>
    public void BeforeCommand(string worldKey, WorldState world, int tickDeltaMs = WorldMillis.HourTick)
    {
        string? path = directory is null ? null : BasePath(worldKey);
        if (_worldKey == worldKey && ReferenceEquals(_world, world) && _base is not null)
        {
            if (!_base.IsFaulted) return;
            if (_text!.IsCompletedSuccessfully)
            {
                _base = Write(_text, path!);
                return;
            }
        }
        if (LastConductedMs(worldKey) is { } last && directory is not null) // o registro recomeça; isto não
        {
            File.WriteAllText(LastPath(worldKey) + ".tmp", last.ToString(System.Globalization.CultureInfo.InvariantCulture));
            File.Move(LastPath(worldKey) + ".tmp", LastPath(worldKey), overwrite: true);
        }
        Settle(); // a do mundo anterior, se ainda se escreve
        _worldKey = worldKey;
        _world = world;
        _records.Clear();
        _base = null; // se apagar a de antes falhar, o próximo comando recomeça daqui
        if (path is not null)
        {
            File.Delete(path);
            File.WriteAllText(LogPath(worldKey), "");
        }
        var write = WorldSnapshot.SerializeAside(world);
        _text = Task.Run(write);
        _base = path is null ? _text : Write(_text, path);
        if (tickDeltaMs != WorldMillis.HourTick)
            Append(new PlayerCommandRecord(world.CurrentDate.TotalMilliseconds, -1, "host", PlayerCommandKind.TickDelta, DeltaMs: tickDeltaMs));
    }

    private static Task<string> Write(Task<string> copy, string path) => Task.Run(async () =>
    {
        string text = await copy;
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
        return text;
    });

    public void Append(PlayerCommandRecord record)
    {
        _records.Add(record);
        if (_worldKey is not null && IsConducted(record)) _lastConducted[_worldKey] = Math.Max(LastConductedMs(_worldKey) ?? long.MinValue, record.AtMs);
        if (directory is null || _worldKey is null) return;
        using var stream = new FileStream(LogPath(_worldKey), FileMode.Append, FileAccess.Write, FileShare.Read);
        using var writer = new StreamWriter(stream);
        writer.WriteLine(JsonSerializer.Serialize(record, Json));
        writer.Flush();
        stream.Flush(flushToDisk: true);
    }

    /// <summary>Lê base e registro gravados de um mundo (depois de reiniciar). Nulo se não há base.</summary>
    public static (string Base, List<PlayerCommandRecord> Records)? Read(string directory, string worldKey)
    {
        string basePath = Path.Combine(directory, $"{worldKey}.players.base.json");
        if (!File.Exists(basePath)) return null;
        string logPath = Path.Combine(directory, $"{worldKey}.players.log");
        var records = File.Exists(logPath)
            ? File.ReadLines(logPath).Where(l => l.Length > 0).Select(ReadRecord).ToList()
            : [];
        return (File.ReadAllText(basePath), records);
    }

    /// <summary>Uma linha do registro. A forma de antes da troca para ms (<c>DeltaSeconds</c>, ADR-0050) carrega convertida; o
    /// instante (<c>Tick</c>) já é lido em horas, em segundos ou em ms pelo conversor do campo.</summary>
    private static PlayerCommandRecord ReadRecord(string line)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(line)!.AsObject();
        if (node["DeltaSeconds"] is { } seconds && node["DeltaMs"] is null)
            node["DeltaMs"] = seconds.GetValue<int>() * WorldMillis.PerSecond;
        node.Remove("DeltaSeconds");
        return node.Deserialize<PlayerCommandRecord>(Json)!;
    }

    /// <summary>#1196: o último instante do mundo em que alguém conduziu uma pessoa dele; nulo = nunca. Vale também para o que foi jogado antes de reabrir o mundo.</summary>
    public long? LastConductedMs(string worldKey)
    {
        if (_lastConducted.TryGetValue(worldKey, out var last)) return last;
        if (directory is not null)
        {
            if (File.Exists(LastPath(worldKey)) && long.TryParse(File.ReadAllText(LastPath(worldKey)), System.Globalization.CultureInfo.InvariantCulture, out long before)) last = before;
            if (File.Exists(LogPath(worldKey)))
                foreach (string line in File.ReadLines(LogPath(worldKey)))
                    if (TryReadRecord(line) is { } record && IsConducted(record)) last = Math.Max(last ?? long.MinValue, record.AtMs);
        }
        return _lastConducted[worldKey] = last;
    }

    /// <summary>Nulo na linha que a queda do servidor deixou pela metade: ela não pode impedir o próximo comando.</summary>
    private static PlayerCommandRecord? TryReadRecord(string line)
    {
        try { return line.Length == 0 ? null : ReadRecord(line); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static bool IsConducted(PlayerCommandRecord record) =>
        record.NpcId is not null || record.Kind is PlayerCommandKind.Logout or PlayerCommandKind.Release or PlayerCommandKind.Character or PlayerCommandKind.Create;

    private string LastPath(string worldKey) => Path.Combine(directory!, $"{worldKey}.players.last");

    private string BasePath(string worldKey) => Path.Combine(directory!, $"{worldKey}.players.base.json");

    private string LogPath(string worldKey) => Path.Combine(directory!, $"{worldKey}.players.log");
}
