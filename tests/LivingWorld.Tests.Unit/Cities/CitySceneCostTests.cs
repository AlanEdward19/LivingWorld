using System.Diagnostics;
using System.Text.Json;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#921: a cena de uma cidade e a ficha de um prédio custam o que está nelas, não os vivos do mundo; e a janela segue igual à varredura de antes.</summary>
public class CitySceneCostTests(ITestOutputHelper output)
{
    /// <summary>A varredura que a projeção fazia (#907): os prédios com alguém acordado debaixo do teto.</summary>
    private static HashSet<long> AwakeByScanning(WorldState world)
    {
        var inside = new HashSet<long>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && PlayerGround.InsideBuilding(world, npc) is { } id) inside.Add(id);
        return inside;
    }

    /// <summary>Um dia e meio do sandbox pelo relógio do motor: em todo prédio, a cada 5 min, a pergunta pelo prédio responde o mesmo que a varredura.</summary>
    [Fact]
    public void The_question_per_building_answers_what_the_scan_of_everyone_answered()
    {
        var run = Playtest13Tests.Couple(body: false, 7, 11);
        var (world, clock) = (run.World, run.Clock);
        int awake = 0, empty = 0;
        for (int minute = 0; minute < 36 * 60; minute++)
        {
            clock.Tick(world, 60_000);
            if (minute % 5 != 0) continue;
            var expected = AwakeByScanning(world);
            foreach (var building in world.Buildings)
            {
                bool answer = RoomLighting.SomeoneAwakeIn(world, building);
                Assert.True(answer == expected.Contains(building.Id.Value), $"minuto {minute}, prédio {building.Id.Value}: {answer}");
                if (answer) awake++; else empty++;
            }
        }

        Assert.True(awake > 100 && empty > 100, $"pouca prova: {awake} com gente, {empty} sem");
    }

    /// <summary>Sobre a planta, sem cômodo (quem passou da porta): em cada célula de cada prédio a resposta é a da varredura; dormindo, não conta.</summary>
    [Fact]
    public void Whoever_stands_on_the_floor_plan_without_a_room_counts_on_every_cell()
    {
        var world = Playtest13Tests.Couple(body: false, 22, 11).World;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList()) npc.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
        var someone = world.AliveNpcIndex.Alive.First();
        someone.ExitBuilding();
        int cells = 0;
        foreach (var building in world.Buildings.Where(b => b.Position is not null))
            foreach (var cell in BuildingLayoutCache.Of(building).GroundCells)
            {
                someone.MoveTo(new CellCoord(building.Position!.Value.X + cell.X, building.Position!.Value.Y + cell.Y), world.CurrentDate.TotalHours);
                someone.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
                var expected = AwakeByScanning(world);
                foreach (var any in world.Buildings) Assert.Equal(expected.Contains(any.Id.Value), RoomLighting.SomeoneAwakeIn(world, any));
                someone.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
                Assert.False(RoomLighting.SomeoneAwakeIn(world, building));
                cells++;
            }

        Assert.True(cells > 200, $"só {cells} células");
    }

    /// <summary>Os índices por cidade ligados dão a mesma conta das varreduras num mundo de três cidades, com nascimento, morte e mudança: gente, limites, indicadores e
    /// prédios, todo dia por um ano, contra o mesmo mundo sem ninguém olhando (e o mundo em si não muda).</summary>
    [Fact]
    public void The_city_indexes_count_what_the_scans_counted_through_births_deaths_and_moves()
    {
        string json = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "test-civilization.json"));
        var (watched, clock) = ScenarioLoaderV2.LoadWorld(json).Value;
        var (alone, other) = ScenarioLoaderV2.LoadWorld(json).Value;
        var home = watched.Npcs.ToDictionary(n => n.Id, n => n.City);
        bool born = false, died = false, moved = false;
        for (int day = 0; day < 365 || (!born && day < 730); day++) // a vila abre sem grávida e, com o costume (#192), com menos casais: pode passar um ano sem nascer ninguém
        {
            if (day == 30) // #141: sem a corrida para a vila vazia, neste ano ninguém se muda por conta própria
            {
                SendToAnotherCity(watched);
                SendToAnotherCity(alone);
            }
            clock.Run(watched, 24);
            other.Run(alone, 24);
            foreach (var city in watched.ActiveCities())
            {
                var living = watched.Npcs.Where(n => n.IsAlive && n.City == city.Id).Select(n => n.Id.Value).Order();
                Assert.Equal(living, watched.AliveNpcIndex.LivingIn(city.Id).Select(n => n.Id.Value));
                Assert.Equal(watched.Buildings.Where(b => b.City == city.Id).OrderBy(b => b.Id.Value), watched.BuildingsIn(city.Id));
                var twin = alone.FindCity(city.Id)!;
                Assert.Null(alone.AliveNpcIndex.LivingInIfTracked(city.Id));
                Assert.Equal(CityPopulationQuery.Indicators(alone, city.Id), CityPopulationQuery.Indicators(watched, city.Id));
                long people = CityPopulationQuery.Population(alone, city.Id);
                Assert.Equal(people, CityPopulationQuery.Population(watched, city.Id));
                Assert.Equal(CityOccupancy.ResolveGrownBounds(alone, twin, people), CityOccupancy.ResolveGrownBounds(watched, city, people));
            }
            born |= watched.Npcs.Any(n => !home.ContainsKey(n.Id)); // por quem é, não pela conta: o morto sai da lista
            died |= watched.Npcs.Any(n => !n.IsAlive);
            foreach (var npc in watched.Npcs) moved |= home.TryGetValue(npc.Id, out var first) && first != npc.City;
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(alone), WorldSnapshot.CanonicalHash(watched));
        Assert.Equal(WorldJsonCapture.VolatileHashOf(alone), WorldJsonCapture.VolatileHashOf(watched));
        Assert.True(born && died && moved, $"pouca prova: nasceu {born}, morreu {died}, mudou de cidade {moved}");
    }

    /// <summary>A primeira casa com gente parte para outra cidade, como a migração a manda.</summary>
    private static void SendToAnotherCity(WorldState world)
    {
        var home = world.Households.OrderBy(h => h.Id.Value).First(h => h.PendingRelocationCity is null && world.FindNpc(h.Head) is { IsAlive: true });
        var from = world.FindNpc(home.Head)!.City;
        home.BeginRelocation(world.ActiveCities().OrderBy(c => c.Id.Value).First(c => c.Id != from).Id);
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } member && member.City == from)
                member.SetCurrentAction(ActionType.Travel, world.CurrentDate.TotalHours);
    }

    /// <summary>A noite de uma cidade entre nove vizinhas vazias e entre as mesmas nove com 27 mil pessoas acordadas: a mesma janela em cada prédio, a mesma alocação e, folgado,
    /// o mesmo tempo. A varredura dos vivos do mundo (a de antes) custa bem mais que a cena inteira.</summary>
    [Fact]
    public void The_scene_and_the_cards_do_not_grow_with_the_people_of_other_cities()
    {
        // #1388: dois mundos iguais, um com as vizinhas vazias e outro com elas cheias, lidos um atrás do outro (ver Settled)
        var (empty, scene, card, name) = NightTown(0);
        var (world, crowdedScene, crowdedCard, crowdedName) = NightTown(27_000);
        var costs = Settled(scene, crowdedScene, card, crowdedCard, name, crowdedName);
        var alone = (Scene: costs[0], Card: costs[2], Name: costs[4]);
        var crowded = (Scene: costs[1], Card: costs[3], Name: costs[5]);

        output.WriteLine($"cena {alone.Scene} → {crowded.Scene}; ficha {alone.Card} → {crowded.Card}; nome {alone.Name} → {crowded.Name} (µs, bytes)");
        Assert.Equal(Windows(empty), Windows(world));
        Assert.InRange(crowded.Scene.Bytes, 0, alone.Scene.Bytes * 1.02);
        Assert.InRange(crowded.Card.Bytes, 0, alone.Card.Bytes * 1.02);
        Assert.InRange(crowded.Name.Bytes, 0, alone.Name.Bytes * 1.02);
        double scan = Cost(() => AwakeByScanning(world)).Micros;
        Assert.True(crowded.Scene.Micros < scan / 3 && crowded.Card.Micros < scan / 10 && crowded.Name.Micros < scan / 10,
            $"cena {crowded.Scene.Micros:F1}, ficha {crowded.Card.Micros:F1}, nome {crowded.Name.Micros:F1}, varredura {scan:F1} µs");

        static string Windows(WorldState w) => JsonSerializer.Serialize(LivingScopeProjector.Build(w, Scope(w.ActiveCities().First())).BuildingStates);
    }

    /// <summary>#1017: a ficha de uma pessoa e a da cidade entre nove vizinhas vazias e entre as mesmas nove com 27 mil pessoas: a mesma resposta e, folgado, o mesmo custo.</summary>
    [Fact]
    public void The_sheet_of_a_person_and_of_a_city_do_not_grow_with_the_people_of_other_cities()
    {
        var (empty, _, _, _) = NightTown(0);
        var (world, _, _, _) = NightTown(27_000);
        var names = PresentationNames.None;
        string person = empty.Npcs.First(n => n.IsAlive).Id.Value.ToString(), city = empty.ActiveCities().First().Id.ToString();
        Func<object> Sheet(WorldState w, string kind, string id) => () => EntityInspectionQuery.Inspect(w, kind, id, names, null)!;

        var costs = Settled(Sheet(empty, "npc", person), Sheet(world, "npc", person), Sheet(empty, "city", city), Sheet(world, "city", city));

        output.WriteLine($"pessoa {costs[0]} → {costs[1]}; cidade {costs[2]} → {costs[3]} (µs, bytes)");
        Assert.Equal(JsonSerializer.Serialize(Sheet(empty, "npc", person)()), JsonSerializer.Serialize(Sheet(world, "npc", person)()));
        Assert.Equal(JsonSerializer.Serialize(Sheet(empty, "city", city)()), JsonSerializer.Serialize(Sheet(world, "city", city)()));
        Assert.InRange(costs[1].Bytes, 0, costs[0].Bytes * 1.02);
        Assert.InRange(costs[3].Bytes, 0, costs[2].Bytes * 1.02);
        double scan = Cost(() => world.Npcs.Where(n => n.IsAlive && n.MotherId is not null).ToList()).Micros;
        Assert.True(costs[1].Micros < costs[0].Micros + scan && costs[3].Micros < costs[2].Micros + scan, $"{costs[0]} → {costs[1]}, {costs[2]} → {costs[3]}, varredura {scan:F1} µs");
    }

    /// <summary>A noite da primeira cidade com <paramref name="people"/> pessoas nas nove vizinhas, e as três leituras medidas nela: a cena, a ficha e o nome de uma casa.</summary>
    private static (WorldState World, Func<object> Scene, Func<object> Card, Func<object> Name) NightTown(int people)
    {
        // #468: no chão de antes: as vizinhas ficam fora do mapa e, no bairro de 56 células, a borda corta o limite delas em cima do da primeira cidade
        var world = Playtest13Tests.Couple(body: false, 22, 11, root => SmallMaps.OldNeighborhood(root)).World;
        var home = world.ActiveCities().First();
        Neighbours(world, people);
        var ctx = new ObservableContext(world);
        var house = world.Buildings.First(b => b.City == home.Id);
        Assert.True(ObservableProjector.IsNight(world));
        return (world, () => LivingScopeProjector.Build(world, Scope(home)), () => ObservableProjector.BuildingStates(ctx, [house]),
            () => ObservableProjector.BuildingStates(ctx, [house], windows: false));
    }

    /// <summary>#1388: os bytes de um mesmo método mudam com o nível do JIT (a ficha de um mundo parado aloca 1696, depois 1568, 1536 e 1608), então medir um mundo inteiro
    /// e depois o outro compara códigos diferentes. Aqui todas as leituras se intercalam e vale a volta de 20 em que os menores já não mudam há cinco voltas.</summary>
    private static (double Micros, long Bytes)[] Settled(params Func<object>[] reads)
    {
        var micros = Enumerable.Repeat(double.MaxValue, reads.Length).ToArray();
        long[] last = [];
        for (int round = 0, same = 0; round < 500 && same < 5; round++)
        {
            var bytes = Enumerable.Repeat(long.MaxValue, reads.Length).ToArray();
            for (int i = 0; i < 20; i++)
                for (int r = 0; r < reads.Length; r++)
                {
                    var (took, allocated) = Read(reads[r]);
                    micros[r] = Math.Min(micros[r], took);
                    bytes[r] = Math.Min(bytes[r], allocated);
                }
            same = bytes.SequenceEqual(last) ? same + 1 : 0;
            last = bytes;
        }
        return [.. micros.Zip(last)];
    }

    private static (double Micros, long Bytes) Read(Func<object> read)
    {
        long before = GC.GetAllocatedBytesForCurrentThread(), start = Stopwatch.GetTimestamp();
        GC.KeepAlive(read());
        double micros = Stopwatch.GetElapsedTime(start).TotalMicroseconds;
        return (micros, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    private static VisualScope Scope(City city) => new(VisualScopeKind.City, city.Id.ToString());

    private static (double Micros, long Bytes) Cost(Func<object> read)
    {
        for (int i = 0; i < 5; i++) read();
        var best = Read(read);
        for (int i = 1; i < 20; i++)
        {
            var next = Read(read);
            best = (Math.Min(best.Micros, next.Micros), Math.Min(best.Bytes, next.Bytes));
        }
        return best;
    }

    /// <summary>Nove cidades longe da primeira (criadas na primeira chamada), com famílias de quatro, cada uma na casa dela e acordada.</summary>
    private static void Neighbours(WorldState world, int people)
    {
        long npc = world.Npcs.Max(n => n.Id.Value) + 1, household = world.Households.Max(h => h.Id.Value) + 1;
        var model = world.Npcs[0];
        while (world.Cities.Count < 10) world.AddCity(new City(world.NextCityId(), new CellCoord(1_000 * world.Cities.Count, 1_000), 0, null, AggregatePopulationPool.Empty));
        foreach (var city in world.Cities.Skip(1))
        {
            var at = city.Location;
            for (int family = 0; family < people / 9 / 4; family++)
            {
                var id = new HouseholdId(household++);
                var building = new Building(world.NextBuildingIdAndAdvance(), city.Id, 1, 0, new CellCoord(at.X + family % 30 * 20, at.Y + family / 30 * 20));
                world.AddBuilding(building);
                var members = new List<NpcId>();
                for (int i = 0; i < 4; i++)
                {
                    var person = new Npc(new NpcId(npc++), model.Name, model.Sex, model.BirthDate, model.Culture, at, null, null, id, 100, model.Personality, ProfessionType.None,
                        building.Position!.Value, city: city.Id, currentAction: ActionType.Idle);
                    world.AddNpc(person);
                    members.Add(person.Id);
                }
                world.AddHousehold(new Household(id, building.Position!.Value, members[0], members, city: city.Id, dwelling: building.Id));
            }
        }
    }
}
