using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#921: a cena de uma cidade montada só com o que é dela é a mesma de quando se liam todos; e o índice por cidade, ligado, acompanha quem volta da morte, atravessa de universo ou sai do agregado.</summary>
public class CitySceneSameWorldTests
{
    private static string Scenario(string file) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", file));

    /// <summary>Três cidades sem prédio, e uma vila de 200 pessoas com casas e noite, em todas as horas do dia: a cena inteira de cada uma, montada só com a gente e o limite dela, é a mesma da leitura de todos (a forma antiga), e cada prédio
    /// tem as casas, os moradores e a janela que as varreduras do mundo dão.</summary>
    [Theory]
    [InlineData("test-civilization.json", 360, 0)] // #173: quem tem casa deixou de trocar de cidade todo dia, e a mesma prova (mil pessoas à vista) pede mais dias
    [InlineData("test-living-village.json", 15, 100)]
    public void The_whole_scene_of_each_city_is_the_one_read_from_everyone(string scenario, int days, int windows)
    {
        var root = JsonNode.Parse(Scenario(scenario))!.AsObject();
        if (windows > 0) (root["InitialPopulation"], root["Climate"]) = (200, SandboxFixtures.Parse()["Climate"]!.DeepClone());
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        int people = 0, lit = 0, dark = 0;
        for (int step = 0; step < 24 * days / 7; step++)
        {
            clock.Run(world, 7); // passa por todas as horas do dia
            var all = new ScopeProjectionFrame(world);
            _ = all.Npcs; // a leitura antiga: todas as pessoas e todos os limites, antes de qualquer cidade
            var awake = AwakeByScanning(world);
            foreach (var city in world.ActiveCities())
            {
                var scope = new VisualScope(VisualScopeKind.City, city.Id.ToString());
                var mine = LivingScopeProjector.Build(world, scope);
                Assert.Equal(JsonSerializer.Serialize(LivingScopeProjector.Build(all, scope)), JsonSerializer.Serialize(mine));
                Assert.Equal(all.Npcs.Where(n => n.InCity(city.Id)).Select(n => n.Npc.Id), mine.Npcs.Select(n => n.Id));
                foreach (var state in mine.BuildingStates)
                {
                    var building = world.FindBuilding(new BuildingId(state.BuildingId))!;
                    var homes = world.Households.Where(h => h.Dwelling == building.Id).OrderBy(h => h.JoinedHomeAtTick ?? long.MinValue).ThenBy(h => h.Id.Value).ToList();
                    Assert.Equal(homes.Select(h => h.Id.Value), state.HouseholdIds);
                    Assert.Equal(homes.SelectMany(h => h.Members).Select(m => m.Value).Order(), state.ResidentIds);
                    bool window = ObservableProjector.IsNight(world) && (RoomLighting.LampOn(world, building) ?? awake.Contains(state.BuildingId));
                    Assert.Equal(window, state.Lit);
                    if (window) lit++; else dark++;
                }
                people += mine.Npcs.Count;
            }
        }

        Assert.True(people > 1_000 && lit >= windows && dark >= windows, $"pouca prova: {people} pessoas, {lit} janelas acesas, {dark} apagadas");
    }

    private static HashSet<long> AwakeByScanning(WorldState world)
    {
        var inside = new HashSet<long>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.CurrentAction is not (Domain.Behavior.ActionType.Sleep or Domain.Behavior.ActionType.Travel) && PlayerGround.InsideBuilding(world, npc) is { } id) inside.Add(id);
        return inside;
    }

    /// <summary>#931: a família da casa vem antes do hóspede também quando ele é a família mais antiga (id menor): é ela que dá nome à casa.</summary>
    [Fact]
    public void A_guest_family_with_a_smaller_id_does_not_take_the_first_place_of_the_house()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var homes = world.Households.Where(h => h.Dwelling is { } d && !h.IsEmpty && world.ObjectCatalog?.FamilyBedsFor(world.FindBuilding(d)!.BuildingTypeId) is not null)
            .OrderBy(h => h.Id.Value).ToList();
        var (guest, host) = (homes[0], homes[^1]);
        var home = world.FindBuilding(host.Dwelling!.Value)!;

        world.MoveHousehold(guest, home.Id, host.Location);

        Assert.True(guest.Id.Value < host.Id.Value);
        var state = ObservableProjector.BuildingStates(new ObservableContext(world), [home])[0];
        Assert.Equal([host.Id.Value, guest.Id.Value], state.HouseholdIds);
        Assert.Equal(host.Members.Concat(guest.Members).Select(m => m.Value).Order(), state.ResidentIds);
    }

    private static TickContext Context(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static Npc Adult(WorldState world) => world.Npcs.First(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) is > 20 and < 45);

    private static void Watch(WorldState world) => _ = world.AliveNpcIndex.LivingIn(world.Cities[0].Id);

    /// <summary>O índice de cada cidade tem os vivos dela, um por um (a mesma pessoa, não uma cópia de antes), e ninguém mais.</summary>
    private static void AssertCounts(WorldState world)
    {
        foreach (var city in world.Cities)
        {
            var expected = world.Npcs.Where(n => n.IsAlive && n.City == city.Id).OrderBy(n => n.Id.Value).ToList();
            var tracked = world.AliveNpcIndex.LivingInIfTracked(city.Id)!;
            Assert.Equal(expected.Count, tracked.Count);
            for (int i = 0; i < expected.Count; i++) Assert.Same(expected[i], tracked[i]);
        }
    }

    private static (WorldState World, WorldClock Clock) Village(ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        world.UseMultiverse(new MultiverseRules());
        world.AddCity(new City(world.NextCityId(), new(3, 3), 0, null, AggregatePopulationPool.Empty));
        clock.Run(world, 4 * world.Calendar.HoursPerDay);
        Watch(world);
        return (world, clock);
    }

    [Fact]
    public void The_index_follows_who_dies_and_comes_back_from_the_dead()
    {
        var (world, clock) = Village(5);
        var npc = Adult(world);
        var elsewhere = world.Cities.First(c => c.Id != npc.City).Id;
        NpcDeath.Apply(world, Context(world), npc, WorldEventKind.Accident);
        AssertCounts(world);
        clock.Run(world, 3 * world.Calendar.HoursPerDay);

        Resurrection.Return(world, Context(world), npc, 60, Adult(world));

        Assert.True(npc.IsAlive);
        Assert.Contains(npc, world.AliveNpcIndex.LivingIn(npc.City));
        AssertCounts(world);
        npc.JoinCity(elsewhere);
        Assert.Contains(npc, world.AliveNpcIndex.LivingIn(elsewhere));
        AssertCounts(world);
        clock.Run(world, 3 * world.Calendar.HoursPerDay);
        AssertCounts(world);
    }

    [Fact]
    public void The_index_follows_who_crosses_to_another_universe_and_back()
    {
        var (home, clock) = Village(5);
        var (away, awayClock) = Village(77);
        var npc = Adult(home);
        var id = npc.Id;

        var capsule = Crossing.Leave(home, Context(home), npc, away.Seed);
        AssertCounts(home);
        var visitor = Crossing.Arrive(away, Context(away), capsule);
        Crossing.Settle(home, capsule.CrossingId);
        Assert.Contains(visitor, away.AliveNpcIndex.LivingIn(visitor.City));
        AssertCounts(away);
        clock.Run(home, 24);
        awayClock.Run(away, 24);
        AssertCounts(home);
        AssertCounts(away);

        var back = Crossing.Arrive(home, Context(home), Crossing.Leave(away, Context(away), visitor, home.Seed));

        Assert.Equal(id, back.Id);
        Assert.NotSame(npc, back); // o corpo é refeito: o índice tem de guardar o novo
        Assert.Contains(back, home.AliveNpcIndex.LivingIn(back.City));
        AssertCounts(home);
        AssertCounts(away);
        clock.Run(home, 24);
        AssertCounts(home);
    }

    [Fact]
    public void The_index_follows_who_leaves_the_aggregate_and_goes_back_to_it()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var pool = new AggregatePopulationPool(5, 500, 400);
        var city = new City(world.NextCityId(), new(3, 3), 0, null, pool, poolNpcIds: world.ReserveNpcIdBlock(pool.Count));
        world.AddCity(city);
        Watch(world);

        Assert.True(MaterializationSystem.EnsureMaterialized(world, city.PoolNpcIds[2]).IsSuccess); // id no meio do bloco: entra fora do fim da lista
        Assert.True(MaterializationSystem.EnsureMaterialized(world, city.PoolNpcIds[0]).IsSuccess);

        Assert.Equal(2, world.AliveNpcIndex.LivingIn(city.Id).Count);
        AssertCounts(world);
        world.RemoveNpc(world.AliveNpcIndex.LivingIn(city.Id)[0].Id); // o que a volta ao agregado faz com a linha da pessoa
        Assert.Single(world.AliveNpcIndex.LivingIn(city.Id));
        AssertCounts(world);
    }
}
