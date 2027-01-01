using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#954: quem conclui a possessão e é violento só bate ao alcance do braço e sem parede; longe, vai a pé até o corpo.</summary>
public sealed partial class PossessionPursuit954Tests
{
    /// <summary>O corpo conduzido e, <paramref name="apart"/> células a leste, uma pessoa da casa dele.</summary>
    private static PowerArena Scene(int apart, ulong seed = 3, Func<PlayerRules, PlayerRules>? rules = null)
    {
        var arena = PowerArena.Of(seed, PowerArena.Power("forte"), "forte", apart, rules: rules);
        arena.Other.JoinHousehold(arena.Hero.Household!.Value);
        Awake(arena, arena.Other);
        return arena;
    }

    private static void Awake(PowerArena a, Npc npc) => npc.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);

    private static Suspicion React(PowerArena a)
    {
        var s = a.World.PossessionBook().Of(a.Other.Id.Value, a.Hero.Id.Value);
        s.Concluded = true;
        PossessionPursuit.React(a.World, a.Ctx, s, a.Other, a.Hero);
        return s;
    }

    private static List<WorldEvent> Blows(PowerArena a) => a.Sink.Events.Where(e => e.Kind == WorldEventKind.Assault
        && e.Payload!.StartsWith($"{a.Other.Id.Value}|{a.Hero.Id.Value}|possessao|", StringComparison.Ordinal)).ToList();

    private static List<string> Ends(PowerArena a) => a.Sink.Events.Where(e => e.Kind == WorldEventKind.PossessionConfronted)
        .Select(e => e.Payload!.Split('|')[2]).ToList();

    /// <summary>Passos finos até a reação terminar; devolve os ms que levou.</summary>
    private static int Until(PowerArena a, Func<bool> done, int limitMs = 600_000)
    {
        int ms = 0;
        while (!done() && ms < limitMs) { a.Fast(PowerArena.Fine); ms += PowerArena.Fine; }
        Assert.True(done(), $"não terminou em {limitMs} ms");
        return ms;
    }

    private static CellCoord Pose(PowerArena a, Npc npc) => PlayerGround.PoseOf(a.World, npc);

    [Fact]
    public void Within_arms_reach_the_blow_lands_at_once()
    {
        var a = Scene(1);
        var s = React(a);
        Assert.Single(Blows(a));
        Assert.Equal(["ataque"], Ends(a));
        Assert.False(s.Vigil);
        Assert.Null(a.Other.BodyTask);
    }

    [Fact]
    public void From_afar_the_blow_waits_for_the_walk()
    {
        var a = Scene(7);
        double meters = 7 * a.World.Players.CellM - a.World.Players.StrikeReachM;
        double fastest = PlayerWalk.SpeedMps(a.World, a.Other, Pose(a, a.Other), new CellCoord(Pose(a, a.Other).X - 1, Pose(a, a.Other).Y));
        int health = a.Hero.Health;

        var s = React(a);
        Assert.Empty(Blows(a));
        Assert.True(s.Vigil); // desde já de olho: o que interromper a caminhada deixa a vigia

        int ms = Until(a, () => Ends(a).Count > 0);

        Assert.Equal(["ataque"], Ends(a));
        Assert.Single(Blows(a));
        Assert.True(a.Hero.Health < health);
        Assert.True(PossessionPursuit.InReach(a.World, a.Other, a.Hero));
        Assert.InRange(ms / 1000.0, meters / fastest * 0.6, meters / fastest * 4);
        Assert.False(s.Vigil);
        Assert.Null(a.Other.BodyTask);
    }

    [Fact]
    public void The_hour_long_tick_gives_the_same_walk()
    {
        var a = Scene(7);
        React(a);
        a.Clock.Run(a.World, 1);
        Assert.Equal("ataque", Ends(a)[0]);
        Assert.Single(Blows(a));
    }

    [Fact]
    public void A_wall_between_them_stops_the_blow()
    {
        var a = Scene(1);
        var w = a.World;
        var (inside, outside) = (from b in w.Buildings
                                 where b.Position is not null && b.CompletedAtTick <= w.CurrentDate.TotalHours
                                 from c in BuildingLayoutCache.Of(b).WalkableByFloor[0]
                                 let at = new CellCoord(b.Position!.Value.X + c.Cell.X, b.Position.Value.Y + c.Cell.Y)
                                 from d in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }
                                 let to = new CellCoord(at.X + d.Item1, at.Y + d.Item2)
                                 where c.Material == BuildingMaterial.Floor && PlayerGround.At(w, to) is null && w.Map.TryGetCell(to, out var m) && !m.HasWater
                                 select (at, to)).First();
        Place(w, a.Hero, inside);
        a.Hero.SetFine(null);
        Place(w, a.Other, outside);
        Awake(a, a.Other);

        Assert.False(PossessionPursuit.InReach(w, a.Other, a.Hero));
        React(a);
        Assert.Empty(Blows(a));
        Place(w, a.Hero, new CellCoord(outside.X, outside.Y)); // a mesma distância, sem a parede
        Assert.True(PossessionPursuit.InReach(w, a.Other, a.Hero));
    }

    [Fact]
    public void Losing_sight_of_the_body_ends_in_watch_where_it_was_last_seen()
    {
        var a = Scene(7);
        var seen = Pose(a, a.Hero);
        var s = React(a);
        a.Fast(500);
        Assert.NotNull(a.Other.BodyTask);
        var far = a.World.Map.Cells.Select(c => c.Coord).First(c => Math.Max(Math.Abs(c.X - seen.X), Math.Abs(c.Y - seen.Y)) > 40
            && PlayerGround.At(a.World, c) is null);
        Place(a.World, a.Hero, far);
        a.Hero.SetFine(null);

        Until(a, () => Ends(a).Count > 0);

        Assert.Equal(["vigilia"], Ends(a));
        Assert.Empty(Blows(a));
        Assert.True(s.Vigil);
        Assert.Equal(seen, a.Other.CurrentLocation);
        Assert.Null(a.Other.BodyTask);
    }

    [Fact]
    public void The_walk_follows_a_body_that_moves_in_sight()
    {
        var a = Scene(6);
        var first = Pose(a, a.Hero);
        React(a);
        a.Fast(500);
        var moved = new[] { (-3, 0), (-3, 1), (-3, -1), (0, 3), (0, -3), (-2, 2), (-2, -2) }.Select(d => new CellCoord(first.X + d.Item1, first.Y + d.Item2))
            .First(c => a.World.Map.TryGetCell(c, out var m) && !m.HasWater && PlayerGround.At(a.World, c) is null);
        Place(a.World, a.Hero, moved);
        a.Hero.SetFine(null);

        Until(a, () => Ends(a).Count > 0);

        Assert.Equal(["ataque"], Ends(a));
        Assert.True(PossessionPursuit.InReach(a.World, a.Other, a.Hero));
    }

    [Fact]
    public void Upstairs_is_reached_by_the_stairs()
    {
        var a = Scene(1);
        var w = a.World;
        var house = w.Buildings.First(b => b.Position is not null && b.CompletedAtTick <= w.CurrentDate.TotalHours && BuildingLayoutCache.Of(b).Layout.Floors > 1);
        var plan = BuildingLayoutCache.Of(house);
        var stair = plan.WalkableByFloor[0].First(c => c.Material == BuildingMaterial.Stair).Cell;
        var up = plan.WalkableByFloor[1].Where(c => c.Material == BuildingMaterial.Floor).OrderByDescending(c => Math.Abs(c.Cell.X - stair.X) + Math.Abs(c.Cell.Y - stair.Y)).First().Cell;
        var down = plan.WalkableByFloor[0].First(c => c.Material == BuildingMaterial.Floor && c.Cell != stair).Cell;
        a.Hero.MoveTo(house.Position!.Value, w.CurrentDate.TotalHours);
        a.Hero.EnterBuilding(house.Id, new FloorLevel(1), up);
        a.Hero.SetFine(null);
        a.Other.MoveTo(house.Position.Value, w.CurrentDate.TotalHours);
        a.Other.EnterBuilding(house.Id, new FloorLevel(0), down);
        Awake(a, a.Other);

        Book(a).Seen = new BodySighting(house.Position.Value.X + up.X, house.Position.Value.Y + up.Y, 1, house.Id.Value, w.CurrentDate.TotalMilliseconds); // viu-o subir
        React(a);
        Assert.Empty(Blows(a)); // embaixo dele, no outro andar
        Until(a, () => Ends(a).Count > 0);

        Assert.Equal(["ataque"], Ends(a));
        Assert.Equal(1, PlayerGround.FloorOf(a.Other));
    }

    [Theory]
    [InlineData("dorme")]
    [InlineData("conduzido")]
    [InlineData("outra casa")]
    public void Who_cannot_go_only_watches(string why)
    {
        var a = Scene(7);
        if (why == "dorme") a.Other.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        if (why == "conduzido") Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        if (why == "outra casa") a.Other.JoinHousehold(a.World.Households.First(h => h.Id != a.Hero.Household).Id);
        var s = React(a);
        Assert.Equal(["vigilia"], Ends(a));
        a.Fast(2000);
        Assert.True(s.Vigil);
        Assert.Empty(Blows(a));
        Assert.Null(a.Other.BodyTask);
    }

    [Fact]
    public void What_interrupts_the_walk_leaves_the_watch()
    {
        var a = Scene(7);
        var s = React(a);
        a.Fast(500);
        a.Other.SetBodyTask(null); // desmaio, chamado, ordem: quem solta o corpo limpa a ação
        a.Fast(20_000);
        Assert.True(s.Vigil);
        Assert.Empty(Blows(a));
    }

    [Fact]
    public void Being_kidnapped_on_the_way_ends_the_walk()
    {
        var a = Scene(7);
        var s = React(a);
        a.Fast(500);
        var hold = LivingWorld.Simulation.Crime.CaptiveRoom.CellIn(a.World, a.World.FindHousehold(a.Hero.Household!.Value)!); // #1123: num cômodo da casa de quem o levou
        a.World.Crime!.AddCaptivity(new LivingWorld.Simulation.Crime.Captivity { Victim = a.Other.Id.Value, Offender = a.Hero.Id.Value, HoldX = hold.X, HoldY = hold.Y });
        a.Fast(20_000);
        Assert.Equal(["vigilia"], Ends(a));
        Assert.True(s.Vigil);
        Assert.Empty(Blows(a));
        Assert.Equal(hold, a.Other.CurrentLocation);
        Assert.Null(a.Other.BodyTask);
    }

    [Fact]
    public void The_walk_survives_the_save_and_the_same_seed_gives_the_same_world()
    {
        var a = Scene(7);
        var b = Scene(7);
        React(a);
        React(b);
        a.Fast(1000);
        b.Fast(1000);
        Assert.NotNull(a.Other.BodyTask);
        Assert.Equal(a.Hash(), b.Hash());

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        var sink = new PlayerAbsenceTests.AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: back.Extraordinary), sink: sink);
        for (int i = 0; i < 30_000 / PowerArena.Fine; i++) clock.Tick(back, PowerArena.Fine);
        a.Fast(30_000);
        Assert.Single(Blows(a));
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.PossessionConfronted && e.Payload!.EndsWith("|ataque", StringComparison.Ordinal));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void The_scenario_says_for_how_long_and_a_wrong_number_is_refused_naming_the_field()
    {
        var a = Scene(7, rules: r => r with { Possession = r.Possession with { PursuitMinutesValue = 1 } });
        React(a);
        a.Fast(200);
        Assert.Equal(60_000, a.Other.BodyTask!.UntilMs - a.Other.BodyTask.StartedAtMs);

        foreach (var (field, minutes) in new[] { ("PursuitMinutesValue", 0), ("PursuitMinutesValue", 61), ("SightingMinutesValue", 0), ("SightingMinutesValue", 1441) })
        {
            var root = SandboxFixtures.Parse();
            root["Players"]!["Possession"] = new JsonObject { [field] = minutes };
            var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains($"Players.Possession.{field}", loaded.Error, StringComparison.Ordinal);
        }
    }
}
