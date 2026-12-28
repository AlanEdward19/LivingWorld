using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>#365 (AD-304): a API grava escopos noutra thread enquanto a simulação lê. A leitura não pode quebrar nem ver
/// meio estado, o tick inteiro vê um estado só, e o caminho quente segue sem trava e sem alocar.</summary>
public class ObservationRegistryConcurrencyTests
{
    private static readonly Personality SomePersonality =
        Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class ProbeSystem(string name, Action<WorldState> act) : ISimulationSystem
    {
        public string Name => name;
        public TickFrequency Frequency => TickFrequency.Hourly;
        public void Tick(WorldState world, TickContext ctx) => act(world);
    }

    private static (WorldState World, CityId CityA, Npc InCityA, Npc InCityB) BuildFixture()
    {
        var world = ScenarioRunner.Create(seed: 365, initialPopulation: 0).World;
        var cityA = new City(world.NextCityId(), new CellCoord(5, 5), 0, null, AggregatePopulationPool.Empty);
        var cityB = new City(world.NextCityId(), new CellCoord(20, 20), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(cityA);
        world.AddCity(cityB);
        return (world, cityA.Id, AddNpc(world, new CellCoord(5, 5), cityA.Id), AddNpc(world, new CellCoord(20, 20), cityB.Id));
    }

    private static Npc AddNpc(WorldState world, CellCoord location, CityId city)
    {
        var npcId = world.NextNpcIdAndAdvance();
        var npc = new Npc(
            npcId, $"npc-{npcId.Value}", Sex.Female, WorldDate.Epoch(ScenarioRunner.DefaultCalendar), new CultureId(1), location,
            motherId: null, fatherId: null, household: null, health: 100, personality: SomePersonality,
            profession: new ProfessionType(1), currentLocation: location, city: city);
        world.AddNpc(npc);
        return npc;
    }

    [Fact]
    public async Task Api_writes_in_parallel_with_real_ticks_never_throw_and_end_coherent()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 365, initialPopulation: 40);
        var npcs = world.Npcs.ToArray(); // a cópia: o leitor paralelo não varre a lista que o tick muda
        var cityA = npcs.Select(n => n.City).OfType<CityId>().First();
        var registry = world.ObservationRegistry;
        using var stop = new CancellationTokenSource();
        using var started = new CountdownEvent(2);
        long writes = 0, reads = 0;

        // threads próprias (não o pool, que a suíte paralela ocupa): as duas já estão rodando quando o primeiro tick começa
        var writer = Task.Factory.StartNew(() =>
        {
            started.Signal();
            for (int i = 0; !stop.IsCancellationRequested; i++, Interlocked.Increment(ref writes))
            {
                string source = $"client-{i % 8}";
                if (i % 3 == 0) registry.ClearScope(source);
                else registry.SetScope(source, i % 2 == 0 ? SpaceScope.World() : SpaceScope.City(cityA));
            }
        }, TaskCreationOptions.LongRunning);
        var reader = Task.Factory.StartNew(() => // o outro leitor da API (projeção, consulta de população)
        {
            started.Signal();
            while (!stop.IsCancellationRequested)
                foreach (var npc in npcs) { _ = registry.IsObserved(npc, world); Interlocked.Increment(ref reads); }
        }, TaskCreationOptions.LongRunning);

        try
        {
            Assert.True(started.Wait(TimeSpan.FromSeconds(30)));
            for (int tick = 0; tick < 72 || (Interlocked.Read(ref writes) < 1_000 && tick < 2_000); tick++)
                clock.Tick(world);
        }
        finally { await stop.CancelAsync(); }
        await Task.WhenAll(writer, reader);
        Assert.True(writes >= 1_000 && reads > 0, $"a escrita e a leitura correram junto com o tick ({writes} escritas, {reads} leituras)");

        for (int i = 0; i < 8; i++) registry.ClearScope($"client-{i}");
        registry.SetScope("final", SpaceScope.City(cityA));
        foreach (var npc in npcs)
            Assert.Equal(npc.City == cityA, registry.IsObserved(npc, world));
    }

    [Fact]
    public void A_scope_written_during_a_tick_applies_from_the_next_tick()
    {
        var (world, _, inCityA, _) = BuildFixture();
        var seen = new List<bool>();
        var clock = new WorldClock(
        [
            new ProbeSystem("before", w => seen.Add(w.ObservationRegistry.IsObserved(inCityA, w))),
            new ProbeSystem("api-write", w => w.ObservationRegistry.SetScope("api", SpaceScope.World())),
            new ProbeSystem("after", w => seen.Add(w.ObservationRegistry.IsObserved(inCityA, w))),
        ]);

        clock.Tick(world);
        Assert.NotEmpty(seen);
        Assert.All(seen, observed => Assert.False(observed)); // o tick inteiro viu o estado do começo dele
        Assert.True(world.ObservationRegistry.IsObserved(inCityA, world)); // fora do tick, o último publicado

        seen.Clear();
        clock.Tick(world);
        Assert.All(seen, observed => Assert.True(observed));
    }

    /// <summary>Cinco registros novos, cada um aquecido e medido: o que a leitura aloca, sempre, ao crescer ou ao encher um cache do registro, está nos
    /// cinco. Só uma medida em dez pode ter sobra, e menor que um bloco de alocação da thread (8 kB): a CI viu 7.368 bytes uma vez, sem causa achada
    /// (#1329). O que escapa: um cache estático de menos de 8 kB que enche uma vez no processo.</summary>
    [Fact]
    public void Reading_scopes_allocates_nothing_inside_or_outside_a_tick()
    {
        var bytes = new List<long>();
        for (int round = 0; round < 5; round++)
        {
            var (world, cityA, inCityA, inCityB) = BuildFixture();
            var registry = world.ObservationRegistry;
            registry.SetScope("street", SpaceScope.City(cityA));
            registry.SetScope("other", SpaceScope.Building(cityA, new BuildingId(77)));

            long Measure()
            {
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < 10_000; i++)
                {
                    _ = registry.IsObserved(inCityA, world);
                    _ = registry.IsObserved(inCityB, world);
                    _ = registry.ActiveScopes.Length;
                }
                return GC.GetAllocatedBytesForCurrentThread() - before;
            }

            Measure(); // aquece o JIT
            bytes.Add(Measure());
            registry.PinForTick();
            try { bytes.Add(Measure()); }
            finally { registry.UnpinTick(); }
        }

        Assert.True(bytes.Count(b => b != 0) <= 1 && bytes.Max() < 8192, $"bytes por medida: {string.Join(", ", bytes)}");
    }
}
