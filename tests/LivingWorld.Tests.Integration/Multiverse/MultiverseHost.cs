using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Players;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.World;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>O hospedeiro do multiverso montado como o <c>Program.cs</c> monta, sem HTTP. Sem pasta, tudo em memória.</summary>
internal sealed class MultiverseHost : IDisposable
{
    public const int Day = 24;
    public const long DayMs = Day * (long)WorldMillis.PerHour;
    private readonly BufferingWorldEventSink _sink = new();

    public MultiverseHost(string? directory = null, MultiverseRules? rules = null, int population = 12, ulong seed = 690, bool on = true, ExtraordinaryScenarioData? powers = null,
        Domain.History.HistoryRules? history = null, string name = "Mundo de teste", TimeProvider? time = null)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: population, extraordinary: powers, historyRules: history);
        world.Rename(name); // sem nome ele ganharia um com a data de hoje, e quem colide guarda o nome do outro no estado canônico
        world.UsePlayers(PlayerRules.Default);
        if (on) world.UseMultiverse(rules ?? new MultiverseRules());
        Library = new SavedWorldLibrary(directory, _sink, time);
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        world = Library.Initialize(world, new SqliteWorldRepository(context));
        Host = new WorldHost(world, ClockFor(world));
        Simulation = new SimulationHost(Host);
        Players = new PlayerService(_sink);
        Gateway = new PlayerCommandGateway(Host, Simulation, Players, Library, new PlayerLogStore(directory), new ConversationSessionStore());
        Service = new MultiverseService(Host, Library, Simulation, Gateway, new LivingWorld.Api.Packs.PackLibrary(null),
            new PresentationNameResolver(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>()), ClockFor);
    }

    public SavedWorldLibrary Library { get; }
    public WorldHost Host { get; }
    public SimulationHost Simulation { get; }
    public PlayerService Players { get; }
    public PlayerCommandGateway Gateway { get; }
    public MultiverseService Service { get; }
    public WorldState World => Host.Current;
    public BufferingWorldEventSink Sink => _sink;

    /// <summary>Uma falha posta de propósito no instante em que o universo aberto ia ser trocado: o disco fica como numa queda ali.</summary>
    public bool FailSwitch { get; set; }

    /// <summary>Roda quando um mundo ganha relógio; na troca do aberto, quem viaja já saiu de um lado e ainda não está no outro.</summary>
    public Action? OnClock { get; set; }

    public WorldClock ClockFor(WorldState world)
    {
        OnClock?.Invoke();
        return NewClock(world);
    }

    private WorldClock NewClock(WorldState world) => FailSwitch ? throw new IOException("queda de teste") : new(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: new Witness(_sink, Lived));

    /// <summary>Tudo o que o mundo aberto viveu pelo relógio, na ordem (o buffer do save esvazia a cada gravação).</summary>
    public List<WorldEvent> Lived { get; } = [];

    /// <summary>O que houve com uma pessoa, para a mensagem de um teste.</summary>
    public string StoryOf(NpcId npc) => string.Join(" / ", Lived.Where(e => e.Payload.StartsWith($"{npc.Value}|", StringComparison.Ordinal) || e.Payload == npc.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
        .TakeLast(12).Select(e => $"{e.Tick}h {e.Kind} {e.Payload}"));

    private sealed class Witness(IWorldEventSink inner, List<WorldEvent> lived) : IWorldEventSink
    {
        public void Record(WorldEvent evt)
        {
            lived.Add(evt);
            inner.Record(evt);
        }
    }

    /// <summary>O laço do mundo: hora a hora, gravando na virada do dia como o <c>TickLoopService</c> (o save do último dia pode ficar por
    /// confirmar). Com <paramref name="wait"/>, cada save entra no banco antes da hora seguinte.</summary>
    public void Live(int days, bool wait = false) => LiveHours(days * Day, wait);

    public void LiveHours(int hours, bool wait = false)
    {
        for (int h = 0; h < hours; h++)
        {
            Library.FinishDailySave(wait);
            Host.Clock.Tick(World);
            if (World.CurrentDate.TotalHours % Day != 0) continue;
            if (wait) Library.Save(World);
            else Library.SaveDaily(World);
        }
    }

    /// <summary>O mesmo laço, esperando o que o serviço pediu ao mundo aberto que espere (a colisão da #691), como o laço de verdade.
    /// Sem <paramref name="paced"/>, só a última hora do dia espera a fatia: as outras só mudam o ritmo. <paramref name="loop"/>: o save do dia corre ao lado do relógio, como
    /// no <c>TickLoopService</c>; sem ele, cada dia está no banco antes da hora seguinte.</summary>
    public void LiveWaiting(int days, Action? eachDay = null, bool paced = false, int deltaMs = WorldMillis.HourTick, int hours = 0, bool loop = false)
    {
        for (long left = days * DayMs + hours * (long)WorldMillis.PerHour; left > 0; left -= deltaMs) // o tempo vivido, não a data: o aberto pode passar a ser outro, com outra data
        {
            if (loop) Library.FinishDailySave();
            while (Library.Waits!() && (paced || World.CurrentDate.TotalHours % Day == Day - 1))
            {
                Thread.Sleep(1);
                if (loop) Library.FinishDailySave();
            }
            if (loop) LoopTick(deltaMs);
            else Host.Clock.Tick(World, deltaMs);
            WaitCollision();
            if (World.CurrentDate.TotalMilliseconds % DayMs != 0) continue;
            if (loop) Library.SaveDaily(World);
            else Library.Save(World);
            eachDay?.Invoke();
        }
    }

    /// <summary>#691: vive, hora a hora, até a colisão acabar e a última leva de quem escapou estar aqui e no registro. O que corre ao lado acaba antes de cada hora.</summary>
    public void LiveFlight(Action? eachHour = null)
    {
        for (int hour = 0; hour < 8 * Day; hour++)
        {
            LiveWaiting(0, hours: 1);
            Library.Settling!();
            eachHour?.Invoke();
            var registry = Service.Registry()!;
            if (registry.Incursions!.Records.All(r => r.Over) && !registry.Crossings.Any(c => c is { Seat: not null, Waiting: not null })) return;
        }
        Assert.Fail("a colisão não acabou em oito dias");
    }

    public void LoopTick(int deltaMs = WorldMillis.HourTick) => Library.DuringLoop(() =>
    {
        Host.Clock.Tick(World, deltaMs);
        return 0;
    });

    /// <summary>Entra e espera a simulação sob demanda; devolve o andamento final.</summary>
    public MultiverseJobView Enter(Guid id, Voyager? voyager = null)
    {
        var started = Service.Enter(id, voyager);
        Assert.True(started.Ok, started.Error);
        Wait();
        var job = Service.Job(started.Value!.JobId)!;
        Assert.False(job.Failed, job.Error);
        return job;
    }

    /// <summary>Guarda o que o laço pôs no log.</summary>
    public sealed class Heard<T> : Microsoft.Extensions.Logging.ILogger<T>
    {
        public System.Collections.Concurrent.ConcurrentQueue<Exception?> Errors { get; } = new();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;
        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? error, Func<TState, Exception?, string> text) => Errors.Enqueue(error);
    }

    /// <summary>O laço de verdade deste mundo, parado: <c>StartAsync</c> o põe no ar.</summary>
    public LivingWorld.Api.Simulation.TickLoopService Loop(Microsoft.Extensions.Logging.ILogger<LivingWorld.Api.Simulation.TickLoopService>? log = null) => new(Host, Simulation, new LivingWorld.Api.Realtime.RealtimeGateway(() => World.CurrentDate.TotalHours), Library, _sink,
        new PresentationNameResolver(new ServiceCollection().BuildServiceProvider().GetRequiredService<IServiceScopeFactory>()), Players, Gateway, log);

    public void WaitCollision() => Service.Following.GetAwaiter().GetResult();

    /// <summary>Quem joga começou uma passagem: o mundo anda até ela o levar, falhar ou ser desfeita, e o hospedeiro acabar. <paramref name="until"/>: para antes.</summary>
    public void Through(string player, Func<bool>? until = null)
    {
        for (int at = 0; at < 60_000; at += 100)
        {
            if (until?.Invoke() == true) return;
            Host.Clock.Tick(World, 100);
            if (PlayerCommands.ControlledBy(World, player) is { } opener && World.Multiverse!.Portals?.FirstOrDefault(p => p.Owner == opener.Id && !p.Used) is { } portal)
            {
                StepInto(opener, portal);
                Host.Clock.Tick(World, 100);
            }
            if (PlayerCommands.ControlledBy(World, player) is { } npc && World.Multiverse!.OngoingOf(npc.Id) is { Step: not PassageStep.Arrive }) continue;
            Service.Following.GetAwaiter().GetResult();
            return;
        }
        Assert.Fail("a passagem não acabou");
    }

    /// <summary>#1453: o corpo entra no portal.</summary>
    public void StepInto(Npc npc, WorldPortal portal)
    {
        npc.SetFine(null);
        npc.MoveTo(portal.Cell, World.CurrentDate.TotalHours);
        Portals.Stepped(World, new LivingWorld.Simulation.Scheduling.TickContext(World, World.Rng, World.Scheduler), npc, portal.Cell);
    }

    /// <summary>O banco deste universo recusa gravar, do instante <paramref name="after"/> (em horas) em diante, até <see cref="Accept"/>.</summary>
    public void Refuse(string directory, Guid universe, long after = 0)
    {
        int branch = Library.Info(universe)!.Line?.Branch ?? 0;
        foreach (string write in new[] { "INSERT", "UPDATE" }) // o instante de uma hora já gravada se reescreve
            Sql(directory, Service.Registry()!.RootId, $"CREATE TRIGGER recusa{write} BEFORE {write} ON Snapshots WHEN NEW.BranchId = {branch} AND NEW.Tick > {after} BEGIN SELECT RAISE(ABORT, 'disco cheio'); END");
    }

    /// <summary>O disco volta a um save anterior deste universo: os instantes e os eventos depois de <paramref name="after"/> (em horas) somem.</summary>
    public void GoBack(string directory, Guid universe, long after)
    {
        foreach (string table in new[] { "Snapshots", "EventLog" })
            Sql(directory, Service.Registry()!.RootId, $"DELETE FROM {table} WHERE BranchId = {Library.Info(universe)!.Line?.Branch ?? 0} AND Tick > {after}");
    }

    public void Accept(string directory) => Accept(directory, Service.Registry()!.RootId);

    public static void Accept(string directory, Guid root) => Sql(directory, root, "DROP TRIGGER IF EXISTS recusaINSERT; DROP TRIGGER IF EXISTS recusaUPDATE");

    private static void Sql(string directory, Guid root, string text)
    {
        using var other = new SqliteConnection($"Data Source={Path.Combine(directory, $"{root:D}.db")};Pooling=False");
        other.Open();
        using var command = other.CreateCommand();
        command.CommandText = text;
        command.ExecuteNonQuery();
    }

    public void Wait() => Service.Running.GetAwaiter().GetResult();

    public UniverseView View(Guid id) => Service.Universes().Single(u => u.Id == id);

    /// <summary>A mesma ordem da parada do <c>Program.cs</c>: o registro do jogador chega ao disco, e só então o banco fecha.</summary>
    public void Dispose()
    {
        Gateway.Log.Settle();
        Library.Dispose();
    }
}
