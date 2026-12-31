using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Api.World;

// Parte de SavedWorldLibrary: ler o registro de eventos sem parar o mundo (#1194).
public sealed partial class SavedWorldLibrary
{
    private readonly Dictionary<Guid, int> _reading = []; // arquivo → leituras em curso; com o próprio cadeado, para quem termina não esperar o tick

    /// <summary>Uma linha do tempo a ler: o ramo, até que instante e antes de que evento.</summary>
    private readonly record struct Stretch(IWorldRepository Live, BranchId Branch, long UpTo, long First);

    /// <summary>Uma leitura do registro presa a um instante só: o que esperava na memória e o banco como estava quando ela começou.
    /// <see cref="Events"/> é a parte demorada e roda fora do <see cref="Gate"/>: o que for gravado depois não entra, e nada se perde entre a memória e o banco.</summary>
    public sealed class EventReading : IDisposable
    {
        private readonly Func<IReadOnlyList<WorldEvent>> _read;
        private Action? _close;

        internal EventReading(Func<IReadOnlyList<WorldEvent>> read, Action? close) => (_read, _close) = (read, close);

        public IReadOnlyList<WorldEvent> Events() => _read();

        public void Dispose() => Interlocked.Exchange(ref _close, null)?.Invoke();
    }

    /// <summary>Os eventos do mundo aberto dos tipos pedidos, com as causas deles: os já gravados e os que ainda esperam a próxima
    /// gravação (#125). Numa linha derivada (#690), os dela e, das linhas de cima, só o que foi vivido antes de ela se separar.</summary>
    public IReadOnlyList<WorldEvent> EventsWithCauses(IReadOnlyCollection<WorldEventKind> kinds)
    {
        using var reading = ReadEvents(kinds);
        return reading.Events();
    }

    /// <summary>Começa a leitura de <see cref="EventsWithCauses"/>. Com o <see cref="Gate"/> só se espera o save do dia, se copia o que está na memória e se
    /// abre outra conexão, que fica vendo o banco deste instante. Banco em memória não tem segunda conexão: é lido aqui mesmo.</summary>
    public EventReading ReadEvents(IReadOnlyCollection<WorldEventKind> kinds)
    {
        lock (Gate)
        {
            FinishDailySave(wait: true); // os eventos do dia já saíram da memória e só chegam ao banco aqui
            var pending = _sink.Pending().ToList();
            var names = kinds.Select(k => k.ToString()).ToList();
            var stretches = new List<Stretch>();
            (long upTo, long first) = (long.MaxValue, long.MaxValue);
            for (var line = _entries[_current].Line; line is not null; line = line.Parent)
            {
                stretches.Add(new Stretch(line.Repository, line.Branch, upTo, first));
                if (line.DivergeTick is { } split && split <= upTo) (upTo, first) = (split, PersistentWorldRunner.FirstEventOf(line, split)); // na hora da separação, a mãe seguiu com os mesmos números
            }

            if (_directory is null)
            {
                var now = Join(pending, names, stretches, null);
                return new EventReading(() => now, null);
            }

            var file = _info.GetValueOrDefault(_current)?.Line?.FileId ?? _current;
            var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = DatabasePath(file),
                Mode = SqliteOpenMode.ReadOnly,
                Pooling = false,
            }.ToString());
            try
            {
                connection.Open();
                var moment = connection.BeginTransaction(deferred: true);
                using (var pin = connection.CreateCommand()) // só a primeira leitura prende o instante
                {
                    pin.Transaction = moment;
                    pin.CommandText = "SELECT COUNT(*) FROM sqlite_master";
                    pin.ExecuteScalar();
                }

                var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
                context.Database.UseTransaction(moment);
                lock (_reading) _reading[file] = _reading.GetValueOrDefault(file) + 1;
                return new EventReading(() => Join(pending, names, stretches, new SqliteWorldRepository(context, resetOnTickZero: false)), () =>
                {
                    context.Dispose();
                    moment.Dispose();
                    connection.Dispose();
                    lock (_reading)
                        if (--_reading[file] == 0) _reading.Remove(file);
                });
            }
            catch
            {
                connection.Dispose();
                throw;
            }
        }
    }

    /// <summary>#1194: daqui em diante, quem lê o registro não segura quem grava. O modo fica no arquivo.</summary>
    private static void ReadWhileWriting(SqliteConnection connection)
    {
        using var wal = connection.CreateCommand();
        wal.CommandText = "PRAGMA journal_mode=WAL;";
        if (wal.ExecuteScalar() as string is not "wal" and var mode) throw new IOException($"o banco seguiu no modo {mode}: quem lê o registro segura quem grava");
    }

    /// <summary>O mesmo num arquivo que já existia. Sem conseguir, o mundo segue aberto no modo antigo e o registro diz.</summary>
    private void LetReadWhileWriting(Guid id, Entry entry)
    {
        if (_directory is null) return;
        try { ReadWhileWriting(entry.Connection); }
        catch (Exception error) when (error is SqliteException or IOException) { Tell(id, error, opened: true); }
    }

    /// <summary>Quantas leituras do registro correm agora.</summary>
    public int Reading { get { lock (_reading) return _reading.Values.Sum(); } }

    /// <summary>O mundo aberto e, se ele é uma linha derivada, as de cima até a raiz.</summary>
    public IReadOnlyList<Guid> CurrentAndMothers()
    {
        lock (Gate)
        {
            var line = new List<Guid> { _current };
            while (_info.GetValueOrDefault(line[^1])?.Line is { } at && !line.Contains(at.ParentId)) line.Add(at.ParentId);
            return line;
        }
    }

    /// <summary>Alguém está lendo o arquivo deste mundo: apagá-lo agora prenderia o arquivo ou deixaria a leitura pela metade.</summary>
    private bool IsBeingRead(Guid id)
    {
        lock (_reading) return _reading.ContainsKey(_info.GetValueOrDefault(id)?.Line?.FileId ?? id);
    }

    private static List<WorldEvent> Join(List<WorldEvent> pending, List<string> names, List<Stretch> stretches, IWorldRepository? own)
    {
        int depth = CausalRules.Default.MaxCauseChainDepth;
        var known = pending.Select(e => e.EventId).ToHashSet();
        var before = pending.Where(e => e.CauseEventId is { } cause && !known.Contains(cause)).Select(e => e.CauseEventId!.Value).ToHashSet(); // a causa já gravada do que ainda espera
        var parts = new List<List<WorldEvent>> { pending };
        foreach (var part in stretches)
        {
            var lived = (own ?? part.Live).LoadEventsWithCauses(part.Branch, names, depth, before, part.UpTo, part.First).Select(ToEvent).ToList();
            parts.Add(lived);
            known.UnionWith(lived.Select(e => e.EventId));
            before = [.. before.Concat(lived.Select(e => e.CauseEventId ?? 0)).Where(id => id != 0 && !known.Contains(id))]; // a causa que ficou na linha de cima
        }

        parts.Reverse();
        return [.. parts.SelectMany(p => p)];
    }
}
