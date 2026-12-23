using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#871: a janela que se vê da rua, provada pelo relógio do motor (não pelo passo <c>light:</c> do cliente): acende quando escurece com gente acordada dentro, apaga quando dormem, saem ou amanhece.</summary>
public class WindowLight871Tests
{
    private static Dictionary<long, bool> Windows(WorldState world) =>
        LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.ToString())).BuildingStates.ToDictionary(b => b.BuildingId, b => b.Lit);

    private static void RunMin(WorldState world, WorldClock clock, int minutes)
    {
        for (int i = 0; i < minutes; i++) clock.Tick(world, 60_000);
    }

    private static void Put(WorldState world, Npc npc, Building home, ActionType action)
    {
        CriticalNeeds.SetFreeWill(world, npc, false);
        var cell = BuildingRooms.Of(home, world.ObjectCatalog).Floors[0].Rooms.First(r => r.Kind == "sala").Cells.First();
        npc.EnterBuilding(home.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), cell);
        npc.SetCurrentAction(action, world.CurrentDate.TotalHours);
    }

    /// <summary>As casas geminadas do sandbox (7 e 8) dividem a parede: a luz de uma não acende a janela da outra, dos dois lados.</summary>
    [Theory]
    [InlineData(7L, 8L)]
    [InlineData(8L, 7L)]
    public void In_semi_detached_houses_only_the_side_with_someone_awake_is_lit(long awakeSide, long asleepSide)
    {
        var run = Playtest13Tests.Couple(body: false, 22, 11);
        var (world, clock) = (run.World, run.Clock);
        var (awake, asleep) = (world.FindBuilding(new BuildingId(awakeSide))!, world.FindBuilding(new BuildingId(asleepSide))!);
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            CriticalNeeds.SetFreeWill(world, npc, false);
            if (npc.Household is { } id && world.FindHousehold(id)!.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { } home)
                Put(world, npc, home, home.Id == awake.Id ? ActionType.Idle : ActionType.Sleep);
        }

        RunMin(world, clock, 6); // a luz olha a casa a cada 5 min

        var windows = Windows(world);
        Assert.True(windows[awake.Id.Value], "o lado de quem está acordado");
        Assert.False(windows[asleep.Id.Value], "o lado de quem dorme, na mesma parede");
    }

    /// <summary>Dois dias pelo relógio do motor, janela a janela, a cada 5 min: de dia nenhuma acende; à noite acende onde alguém está acordado num cômodo com luminária e fica escura onde não há ninguém acordado.
    /// A folga de 7 min é o passo da luz do motor (5 min) mais a leitura.</summary>
    [Theory]
    [InlineData(11UL)]
    [InlineData(23UL)]
    [Trait("Speed", "Slow")]
    public void Every_window_follows_the_people_awake_through_two_days_of_the_engine_clock(ulong seed)
    {
        var run = Playtest13Tests.Couple(body: false, 7, seed);
        var (world, clock) = (run.World, run.Clock);
        var since = new Dictionary<long, (string State, int Minute)>();
        int lit = 0, dark = 0, day = 0;
        var wrong = new List<string>();
        for (int minute = 0; minute < 48 * 60; minute++)
        {
            clock.Tick(world, 60_000);
            foreach (var building in world.Buildings)
            {
                string state = PeopleIn(world, building);
                if (!since.TryGetValue(building.Id.Value, out var before) || before.State != state) since[building.Id.Value] = (state, minute);
            }

            if (minute % 5 != 4) continue;
            double noon = 12 * 60, half = world.Weather!.DaylightMinutes / 2.0, now = world.CurrentDate.TotalMilliseconds / 60_000 % (24 * 60);
            bool night = now < noon - half || now > noon + half, broadDay = now > noon - half + 40 && now < noon + half - 40; // o motor acende 30 min antes de escurecer: a beira do dia fica de fora
            foreach (var (id, window) in Windows(world))
            {
                bool? expected = broadDay ? false : !night || minute - since[id].Minute < 7 ? null : since[id].State switch { "acordado" => true, "ninguém" => false, _ => null };
                if (expected is not { } want) continue;
                if (broadDay) day++; else if (want) lit++; else dark++;
                if (window != want) wrong.Add($"{(int)now / 60:00}:{(int)now % 60:00} prédio {id}: janela {window}, dentro: {since[id].State}");
            }
        }

        Assert.True(wrong.Count == 0, $"{wrong.Count} de {lit + dark + day}:\n" + string.Join("\n", wrong.Take(20)));
        Assert.True(lit > 100 && dark > 500 && day > 500, $"pouca prova: {lit} acesas, {dark} escuras, {day} de dia");
    }

    /// <summary>"acordado": alguém acordado num cômodo com luminária (ou em qualquer canto do prédio que não tem nenhuma); "ninguém": ninguém acordado; "sem luz": acordado só onde não há luminária.</summary>
    private static string PeopleIn(WorldState world, Building building)
    {
        var catalog = world.ObjectCatalog!;
        var rooms = HomeFurniture.Of(building, catalog).Where(p => p.Spot is not null && catalog.Find(p.Id) is { } lamp && HomeTending.LightUse(lamp, true) is not null)
            .Select(p => HomeFurniture.RoomOf(building, catalog, p.Spot!.Value)).ToHashSet();
        string found = "ninguém";
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.CurrentAction is ActionType.Sleep or ActionType.Travel || PlayerGround.InsideBuilding(world, npc) != building.Id.Value) continue;
            string? room = npc.Interior is { } inside && inside.Building == building.Id ? BuildingRooms.Of(building, catalog).RoomAt(inside.Floor.Value, inside.LocalCell)?.Kind : null;
            if (rooms.Count == 0 || room is not null && rooms.Contains(room)) return "acordado";
            found = "sem luz";
        }

        return found;
    }

    /// <summary>#920: a oficina com luminária não tem família, então o motor nunca acende a luz dela: a janela segue a gente acordada dentro.</summary>
    [Fact]
    public void A_workshop_with_a_lamp_is_lit_by_the_people_working_in_it_at_night()
    {
        var run = Playtest13Tests.Couple(body: false, 22, 11, root => root["Furnishings"]!["default"] = new System.Text.Json.Nodes.JsonArray("lamp", "table", "chair"));
        var (world, clock) = (run.World, run.Clock);
        var shop = world.FindBuilding(world.Workplaces.First(w => w.Building is not null).Building!.Value)!;
        Assert.Contains(HomeFurniture.Of(shop, world.ObjectCatalog!), p => p is { Id: "lamp", Spot: not null });
        foreach (var npc in world.AliveNpcIndex.Alive.ToList()) CriticalNeeds.SetFreeWill(world, npc, false);
        RunMin(world, clock, 6);
        Assert.False(Windows(world)[shop.Id.Value], "sem ninguém");

        var worker = world.AliveNpcIndex.Alive.First();
        worker.EnterBuilding(shop.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), BuildingRooms.Of(shop, world.ObjectCatalog).Floors[0].Rooms.First().Cells.First());
        worker.SetCurrentAction(ActionType.Work, world.CurrentDate.TotalHours);
        Assert.True(Windows(world)[shop.Id.Value], "com gente trabalhando");
        worker.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
        Assert.False(Windows(world)[shop.Id.Value], "com a mesma gente dormindo");
    }
}
