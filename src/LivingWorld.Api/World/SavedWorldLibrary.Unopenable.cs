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

    private readonly HashSet<Guid> _unopenable = [];
    private readonly HashSet<Guid> _lostCards = []; // o cartão ({id}.json) não se lê: o que está em _info foi feito do nome do arquivo e nunca é gravado
    private readonly List<(Guid Id, Exception Error)> _untold = []; // antes de haver registro
    private ILogger? _log;

    /// <summary>Onde fica o detalhe técnico do que não abriu (o jogador só vê a frase).</summary>
    public ILogger? Log
    {
        set
        {
            lock (Gate)
            {
                _log = value;
                foreach (var (id, error) in _untold) Tell(id, error);
                _untold.Clear();
            }
        }
    }

    private void Tell(Guid id, Exception error)
    {
        if (_log is null) _untold.Add((id, error));
        else _log.LogError(error, "O mundo salvo {WorldId} não abre; o arquivo fica como está", id);
    }

    /// <summary>A falha é do momento (arquivo preso, disco), não do que está gravado.</summary>
    internal static bool IsPassing(Exception error) => error is UnauthorizedAccessException or SqliteException { SqliteErrorCode: 5 or 6 or 10 or 13 or 14 }
        || (error is IOException and not EndOfStreamException);

    private SavedWorldInfo ReadCard(string file, Guid id)
    {
        try
        {
            if (JsonSerializer.Deserialize<SavedWorldInfo>(File.ReadAllText(file)) is { } info && info.WorldId == id) return info with { Name = info.Name ?? "" };
            Tell(id, new InvalidDataException("o cartão do mundo não é deste arquivo"));
        }
        catch (Exception error) when (error is JsonException or NotSupportedException || IsPassing(error)) { Tell(id, error); }
        _lostCards.Add(id);
        _unopenable.Add(id);
        return new SavedWorldInfo(id, "Mundo salvo", 0, 0, 0, 0, File.GetLastWriteTimeUtc(file), Origin: PlayerOrigin);
    }

    /// <summary>Lê o mundo gravado. O que não abre é marcado, solta o arquivo e sai como <see cref="WorldUnopenableException"/>.</summary>
    private WorldState Restore(Guid id)
    {
        if (_lostCards.Contains(id)) throw new WorldUnopenableException(UnopenableText);
        try
        {
            var world = Open(id).Runner.LoadLatest() ?? throw new InvalidDataException("Mundo salvo sem snapshot.");
            if (_unopenable.Remove(id) && _directory is not null) File.Delete(MarkPath(id));
            return world;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Tell(id, error);
            CloseFileOf(id);
            if (IsPassing(error)) throw new WorldUnopenableException(BusyFileText, error);
            _unopenable.Add(id);
            if (_directory is not null) WriteAtomic(MarkPath(id), Stamp(id));
            throw new WorldUnopenableException(UnopenableText, error);
        }
    }

    private WorldState? TryRestore(Guid id)
    {
        try { return Restore(id); }
        catch (WorldUnopenableException) { return null; }
    }

    /// <summary>A ordem em que a API tenta abrir ao ligar: o último aberto, os outros do mais novo ao mais velho e, no fim, os que já se sabe que não abrem.</summary>
    private Guid[] Candidates()
    {
        Guid marked = default;
        if (_directory is not null && File.Exists(Path.Combine(_directory, "current"))) Guid.TryParse(File.ReadAllText(Path.Combine(_directory, "current")), out marked);
        return [.. List().Select(w => w.WorldId).OrderBy(_unopenable.Contains).ThenByDescending(id => id == marked)];
    }

    /// <summary>Um mundo novo com uma semente que nenhum arquivo salvo usa: o que não abre nunca é sobrescrito.</summary>
    private WorldState FreshWorld()
    {
        ulong seed = BootstrapSeed;
        while (Contains(seed) || (_directory is not null && File.Exists(DatabasePath(WorldIdentity.WorldIdFor(seed))))) seed++;
        return HostStore.NewWorld(seed);
    }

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
