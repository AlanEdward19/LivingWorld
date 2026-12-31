using System.Text.Json;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Api.World;

// Parte de SavedWorldLibrary (#1437): o mundo salvo que não abre nesta versão. Ele fica na lista com o aviso, o arquivo dele não é tocado, e
// nem a partida da API nem o mundo aberto dependem dele.
public sealed partial class SavedWorldLibrary
{
    public const string UnopenableText = "Feito numa versão antiga do jogo: não abre nesta.";
    public const string BusyFileText = "O arquivo deste mundo está ocupado agora. Tente de novo daqui a pouco.";
    public const string LostCardText = "A ficha deste mundo estragou e ele não pode ser aberto. O mundo continua guardado no arquivo.";
    public const string LooseWorldText = UnopenableText + " O arquivo não foi apagado.";
    public const string LooseFileText = "Arquivo estragado: o que estava nele (períodos criados por você e mundos antigos) não aparece. O arquivo não foi apagado.";

    // SavedWorldSummary.UnopenableCause
    public const string VersionCause = "version"; // não abre nesta versão: só se apaga
    public const string BusyCause = "busy";       // não deu para ler agora: tenta-se de novo, e não se apaga
    public const string FileCause = "file";       // um arquivo estragado que não se abre nem se apaga pelo jogo

    private readonly HashSet<Guid> _unopenable = [];
    private readonly HashSet<Guid> _busy = []; // a última leitura falhou por algo do momento (arquivo preso, disco); nunca vai para o disco
    private readonly HashSet<Guid> _lostCards = []; // o cartão ({id}.json) não se lê: o que está em _info foi feito do nome do arquivo e nunca é gravado
    private readonly List<SavedWorldSummary> _loose = [];
    private bool _keepMark; // o último mundo jogado estava ocupado ao ligar: "current" segue nele até o jogador escolher outro
    private readonly List<(Guid Id, Exception Error, bool Opened)> _untold = []; // antes de haver registro
    private ILogger? _log;

    /// <summary>Onde fica o detalhe técnico do que não abriu (o jogador só vê a frase).</summary>
    public ILogger? Log
    {
        set
        {
            lock (Gate)
            {
                _log = value;
                foreach (var (id, error, opened) in _untold) Tell(id, error, opened);
                _untold.Clear();
            }
        }
    }

    private void Tell(Guid id, Exception error, bool opened = false)
    {
        if (_log is null) _untold.Add((id, error, opened));
        else if (opened) _log.LogWarning(error, "O mundo {WorldId} abriu, mas ler a história dele pode atrasar o save", id);
        else _log.LogError(error, "O mundo salvo {WorldId} não abre; o arquivo fica como está", id);
    }

    /// <summary>A falha é do momento (arquivo preso, disco), não do que está gravado.</summary>
    internal static bool IsPassing(Exception error) => error is UnauthorizedAccessException or SqliteException { SqliteErrorCode: 5 or 6 or 10 or 13 or 14 }
        || (error is IOException and not EndOfStreamException);

    /// <summary>Por que o mundo não abre; nulo = abre, até onde se sabe.</summary>
    private (string Text, string Cause)? Trouble(Guid id) =>
        _busy.Contains(id) ? (BusyFileText, BusyCause)
        : _unopenable.Contains(id) ? (UnopenableText, VersionCause)
        : _lostCards.Contains(id) ? (LostCardText, FileCause) : null;

    private SavedWorldInfo ReadCard(string file, Guid id)
    {
        if (TryCard(file, id, tries: 3) is { } info) return info;
        _lostCards.Add(id);
        return new SavedWorldInfo(id, "Mundo salvo", 0, 0, 0, 0, File.GetLastWriteTimeUtc(file), Origin: PlayerOrigin);
    }

    /// <summary>O cartão, ou nulo se não se lê. O que é do momento (antivírus, cópia de segurança) se tenta de novo e fica em <see cref="_busy"/>.</summary>
    private SavedWorldInfo? TryCard(string file, Guid id, int tries)
    {
        _busy.Remove(id);
        for (int n = 1; ; n++)
        {
            try
            {
                if (JsonSerializer.Deserialize<SavedWorldInfo>(File.ReadAllText(file)) is { } info && info.WorldId == id) return info with { Name = Multiverse.LineNames.Modern(info.Name ?? "") };
                Tell(id, new InvalidDataException("o cartão do mundo não é deste arquivo"));
                return null;
            }
            catch (Exception error) when (error is JsonException or NotSupportedException) { Tell(id, error); return null; }
            catch (Exception error) when (IsPassing(error))
            {
                if (n < tries) { Thread.Sleep(100); continue; }
                Tell(id, error);
                _busy.Add(id);
                return null;
            }
        }
    }

    /// <summary>O cartão que não se lia agora se lê: o mundo volta a ser o que era.</summary>
    private bool CardIsBack(Guid id, int tries)
    {
        if (TryCard(CardPath(id), id, tries) is not { } info) return false;
        _lostCards.Remove(id);
        _info[id] = info;
        return true;
    }

    /// <summary>O mundo abriu sem cartão: ele se refaz do mundo, com a data do arquivo do banco.</summary>
    private void RemakeCard(Guid id, WorldState world)
    {
        if (WorldIdentity.WorldIdFor(world.Seed) != id) throw new InvalidDataException("o banco do mundo não é deste arquivo");
        _info.Remove(id); // o de mentira não empresta nome nem origem
        var when = new DateTimeOffset(File.GetLastWriteTimeUtc(DatabasePath(id)));
        var card = CardOf(world) with { Name = Multiverse.LineNames.Modern(world.Name), LastSavedAtUtc = when, LastPlayedAtUtc = when };
        _info[id] = card;
        _lostCards.Remove(id);
        Guarded(id, () => Store(card));
    }

    /// <summary>Uma escrita de apoio (a marca, o cartão refeito): o disco cheio ou só para leitura não impede abrir nem ligar.</summary>
    private void Guarded(Guid id, Action write)
    {
        try { write(); }
        catch (Exception error) when (IsPassing(error)) { Tell(id, error); }
    }

    /// <summary>Lê o mundo gravado. O que não abre é marcado, solta o arquivo e sai como <see cref="WorldUnopenableException"/>.</summary>
    private WorldState Restore(Guid id)
    {
        if (_lostCards.Contains(id) && !CardIsBack(id, tries: 3))
        {
            if (_busy.Contains(id)) throw new WorldUnopenableException(BusyFileText);
            if (!File.Exists(DatabasePath(id))) throw new WorldUnopenableException(LostCardText); // uma linha: sem o cartão não se sabe o ramo dela
        }
        try
        {
            var entry = Open(id);
            var world = entry.Runner.LoadLatest() ?? throw new InvalidDataException("Mundo salvo sem snapshot.");
            if (_lostCards.Contains(id)) RemakeCard(id, world);
            LetReadWhileWriting(id, entry); // só agora: o que não abre fica byte a byte como estava, e o cartão refeito leva a data do arquivo
            _busy.Remove(id);
            if (_unopenable.Remove(id) && _directory is not null) Guarded(id, () => File.Delete(MarkPath(id)));
            return world;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Tell(id, error);
            CloseFileOf(id);
            if (IsPassing(error))
            {
                _busy.Add(id);
                throw new WorldUnopenableException(BusyFileText, error);
            }
            _busy.Remove(id);
            _unopenable.Add(id);
            if (_directory is not null) Guarded(id, () => WriteAtomic(MarkPath(id), Stamp(id)));
            throw new WorldUnopenableException(UnopenableText, error);
        }
    }

    /// <summary>Ao ligar: refaz o cartão perdido de todo mundo cujo banco abre, para nenhum mundo bom ficar com aviso.</summary>
    private void RecoverCards()
    {
        foreach (var id in _lostCards.Where(id => !_busy.Contains(id) && !_unopenable.Contains(id) && File.Exists(DatabasePath(id))).ToArray())
            if (TryRestore(id) is not null) CloseFileOf(id);
    }

    /// <summary>Espera um pouco pelo último mundo jogado, se o arquivo dele só está ocupado.</summary>
    private WorldState? RestoreAtStart(Guid id, bool wait)
    {
        var since = System.Diagnostics.Stopwatch.GetTimestamp();
        while (true)
        {
            if (TryRestore(id) is { } world) return world;
            if (!wait || !_busy.Contains(id) || System.Diagnostics.Stopwatch.GetElapsedTime(since) > StartWait) return null;
            Thread.Sleep(200);
        }
    }

    private static readonly TimeSpan StartWait = TimeSpan.FromSeconds(3);

    /// <summary>O banco solto do host que não abre (<see cref="HostStore.Problems"/>) entra na lista com o motivo, sem Jogar nem Apagar. Antes de
    /// <see cref="Initialize"/>. O mundo dele só conta se não há mundo salvo: havendo, ele já foi trazido para cá quando a pasta nasceu.</summary>
    public void ReportLoose(IReadOnlyList<LooseProblem> problems)
    {
        lock (Gate)
        {
            foreach (var problem in problems)
            {
                string name = Path.GetFileName(problem.File);
                var id = new Guid(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("banco solto " + name))[..16]);
                if (problem.OnlyWorld && _directory is not null)
                {
                    string noted = Path.Combine(_directory, name + ".unopenable"); // a partida seguinte já tem mundo salvo, e o aviso continua
                    if (_info.Count > 0 && !File.Exists(noted)) continue;
                    Guarded(id, () => File.WriteAllText(noted, ""));
                }
                var when = new DateTimeOffset(File.GetLastWriteTimeUtc(problem.File));
                _loose.Add(new SavedWorldSummary(id, name, 0, 0, 0, 0, when, "", "", 0, when, false, PlayerOrigin,
                    problem.OnlyWorld ? LooseWorldText : LooseFileText, FileCause));
            }
        }
    }

    private WorldState? TryRestore(Guid id)
    {
        try { return Restore(id); }
        catch (WorldUnopenableException) { return null; }
    }

    /// <summary>A ordem em que a API tenta abrir ao ligar: o último aberto, os outros do mais novo ao mais velho e, no fim, os que já se sabe que não abrem.</summary>
    private Guid[] Candidates(Guid marked) => [.. List().Select(w => w.WorldId).OrderBy(_unopenable.Contains).ThenByDescending(id => id == marked)];

    private Guid Marked()
    {
        Guid marked = default;
        string path = _directory is null ? "" : Path.Combine(_directory, "current");
        try { if (File.Exists(path)) Guid.TryParse(File.ReadAllText(path), out marked); }
        catch (Exception error) when (IsPassing(error)) { Tell(marked, error); }
        return marked;
    }

    /// <summary>Um <c>.db</c> sem cartão no lugar onde o mundo <paramref name="seed"/> vai nascer (exclusão interrompida, cartão perdido) sai para o
    /// lado: nunca se abre nem se grava por cima. Falso = não deu para tirá-lo.</summary>
    private bool SetOrphanAside(ulong seed)
    {
        if (_directory is null) return true;
        string file = DatabasePath(WorldIdentity.WorldIdFor(seed));
        if (!File.Exists(file)) return true;
        string aside = file + ".sem-ficha";
        for (int n = 2; File.Exists(aside); n++) aside = $"{file}.sem-ficha-{n}";
        try
        {
            foreach (string part in (string[])["-journal", "-wal", ".coldtier", ""]) // o banco por último: enquanto ele está ali, a semente segue ocupada
                if (File.Exists(file + part)) File.Move(file + part, aside + part);
            return true;
        }
        catch (Exception error) when (IsPassing(error)) { Tell(WorldIdentity.WorldIdFor(seed), error); return false; }
    }

    /// <summary>Um mundo novo com uma semente que nenhum arquivo salvo usa: o que não abre nunca é sobrescrito.</summary>
    private WorldState FreshWorld()
    {
        ulong seed = BootstrapSeed;
        while (Contains(seed) || (_directory is not null && File.Exists(DatabasePath(WorldIdentity.WorldIdFor(seed))))) seed++;
        return HostStore.NewWorld(seed);
    }

    private string CardPath(Guid id) => Path.Combine(_directory!, $"{id:D}.json");

    private string MarkPath(Guid id) => Path.Combine(_directory!, $"{id:D}.unopenable");

    /// <summary>A marca só vale para este jogo e este arquivo: outra versão, ou o arquivo trocado, tenta abrir de novo.</summary>
    private string Stamp(Guid id)
    {
        var file = new FileInfo(DatabasePath(_info[id].Line?.FileId ?? id));
        return string.Join(' ', typeof(WorldState).Module.ModuleVersionId, typeof(BranchId).Module.ModuleVersionId, typeof(PersistentWorldRunner).Module.ModuleVersionId,
            file.Exists ? file.Length : 0, file.Exists ? file.LastWriteTimeUtc.Ticks : 0);
    }

    private bool IsMarked(Guid id)
    {
        try { return File.Exists(MarkPath(id)) && File.ReadAllText(MarkPath(id)) == Stamp(id); }
        catch (IOException) { return false; }
    }

    /// <summary>Atualiza as tabelas de um save antigo. Antes, prova numa cópia que ele abre: o que não abre fica como estava, byte a byte.</summary>
    private void Migrate(Guid id, WorldDbContext context)
    {
        if (!context.Database.GetPendingMigrations().Any()) return;
        if (_directory is not null && _info.ContainsKey(id))
        {
            string copy = Path.Combine(Path.GetTempPath(), $"lw-{id:N}-{Environment.ProcessId}.db");
            string[] parts = ["", "-journal", "-wal"];
            try
            {
                foreach (string part in parts.Where(p => File.Exists(DatabasePath(id) + p))) File.Copy(DatabasePath(id) + part, copy + part, overwrite: true);
                using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = copy, Pooling = false }.ToString());
                connection.Open();
                using var trial = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
                trial.Database.Migrate();
                var cold = new ColdTierPersistence(DatabasePath(id) + ".coldtier");
                if (new PersistentWorldRunner(new SqliteWorldRepository(trial, resetOnTickZero: false), BranchId.Root, 24, cold).LoadLatest() is null)
                    throw new InvalidDataException("Mundo salvo sem snapshot.");
            }
            finally
            {
                foreach (string part in (string[])[.. parts, "-shm"]) File.Delete(copy + part);
            }
        }
        context.Database.Migrate();
    }

    /// <summary>Solta o arquivo de <paramref name="id"/>, com todas as linhas dele, se ninguém mais o usa.</summary>
    private void CloseFileOf(Guid id)
    {
        if (_directory is null) return; // em memória o banco É a conexão
        var root = _info.GetValueOrDefault(id)?.Line?.FileId ?? id;
        if (root != FileInUse && root != _kept && !_held.Contains(root) && _entries.TryGetValue(root, out var entry)) CloseFile(entry);
    }

    private Guid FileInUse => _info.GetValueOrDefault(_current)?.Line?.FileId ?? _current;

    private void CloseFile(Entry entry)
    {
        foreach (var line in _entries.Where(e => ReferenceEquals(e.Value.Context, entry.Context)).Select(e => e.Key).ToArray()) _entries.Remove(line);
        entry.Context.Dispose();
        entry.Connection.Dispose();
    }
}

/// <summary>#1437: o mundo salvo não abre. A mensagem é a do jogador; o detalhe técnico vai para o registro.</summary>
public sealed class WorldUnopenableException(string message, Exception? inner = null) : Exception(message, inner);
