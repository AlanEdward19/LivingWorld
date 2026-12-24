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

    public MultiverseHost(string? directory = null, MultiverseRules? rules = null, int population = 12, ulong seed = 690, bool on = true, ExtraordinaryScenarioData? powers = null)
    {
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: population, extraordinary: powers);
        world.UsePlayers(PlayerRules.Default);
        if (on) world.UseMultiverse(rules ?? new MultiverseRules());
        Library = new SavedWorldLibrary(directory, _sink);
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

    public WorldClock ClockFor(WorldState world) => new(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: _sink);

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

    /// <summary>Quem joga começou uma passagem: o mundo anda até ela o levar, falhar ou ser desfeita, e o hospedeiro acabar. <paramref name="until"/>: para antes.</summary>
    public void Through(string player, Func<bool>? until = null)
    {
        for (int at = 0; at < 60_000; at += 100)
        {
            if (until?.Invoke() == true) return;
            Host.Clock.Tick(World, 100);
            if (PlayerCommands.ControlledBy(World, player) is { } npc && World.Multiverse!.OngoingOf(npc.Id) is { Step: not PassageStep.Arrive }) continue;
            Service.Following.GetAwaiter().GetResult();
            return;
        }
        Assert.Fail("a passagem não acabou");
    }

    public void Wait() => Service.Running.GetAwaiter().GetResult();

    public UniverseView View(Guid id) => Service.Universes().Single(u => u.Id == id);

    public void Dispose() => Library.Dispose();
}
