using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1191: o impacto que move o corpo, pela mesma regra para tudo o que empurra.</summary>
public class ImpactTests
{
    private static readonly string Bang = Power("estouro", "\"combat.burst:fogo:6:40:20\"");
    private static readonly string Wings = Power("asas", "\"movement.flight:6\"");

    private static PowerArena Arena(string? powers = null, string power = "estouro", int apart = 2, BodyImpactRules? rules = null, bool on = true) =>
        Of(3, powers ?? Bang, power, apart, rules: r => r with { Impact = on ? rules ?? new BodyImpactRules() : null });

    private static Npc[] Others(PowerArena a, int count) =>
        a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18).Take(count).ToArray();

    private static void Push(PowerArena a, Npc who, double x, double y, double force, string cause = Impacts.Body, Npc? by = null) =>
        Impacts.Push(a.World, a.Ctx, who, x, y, force, cause, by, defended: false);

    private static double Moved(PowerArena a, Npc who, CellCoord from)
    {
        var at = PlayerGround.PoseOf(a.World, who);
        return Math.Sqrt((at.X - from.X) * (at.X - from.X) + (at.Y - from.Y) * (at.Y - from.Y)) * a.World.Players.CellM;
    }

    /// <summary>O corpo parou num lugar em que se pode ficar: chão aberto, seco, fora de parede.</summary>
    private static void Rests(PowerArena a, Npc who)
    {
        var at = PlayerGround.PoseOf(a.World, who);
        Assert.True(a.World.Map.TryGetCell(at, out var ground) && !ground.HasWater, $"água em {at}");
        Assert.True(PowerMobility.ObstacleM(a.World, at) <= 0, $"dentro de parede em {at}");
        Assert.Equal(0, PowerMobility.HeightM(a.World, who));
    }

    [Fact]
    public void One_explosion_throws_who_is_near_staggers_who_is_far_and_spares_who_is_behind_a_wall()
    {
        var a = Arena();
        var o = Clearing(a, 23, 15);
        var center = new CellCoord(o.X + 8, o.Y + 7);
        var others = Others(a, 2);
        a.ClearOutdoors(center, 30, others);
        Raise(a, new CellCoord(center.X + 3, center.Y - 1), 3, 3, 1);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        Place(a.World, a.Other, new CellCoord(center.X - 1, center.Y));
        Place(a.World, others[0], new CellCoord(center.X, center.Y + 6)); // 9 m: fora do raio do dano, dentro do empurrão
        Place(a.World, others[1], new CellCoord(center.X + 7, center.Y)); // atrás do prédio
        foreach (var npc in others.Append(a.Other)) { npc.SetHealth(100); npc.SetBody(1.75, 70, 30); }
        a.Fast(0);
        Impacts.Burst(a.World, a.Ctx, a.Hero, new ShotPoint(center.X + 0.5, center.Y + 0.5, 1), 6, 60, []);
        Assert.Equal(ThrownHow.Throw, a.Other.Combat?.Thrown?.How);
        Assert.Equal(ThrownHow.Stagger, others[0].Combat?.Thrown?.How);
        Assert.Null(others[1].Combat?.Thrown);
        a.Fast(500);
        Assert.Null(others[0].Combat?.Thrown);
        Assert.Equal(center.Y + 6, PlayerGround.PoseOf(a.World, others[0]).Y);
        a.Fast(3000);
        Rests(a, a.Other);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.BodyThrown && e.Payload.StartsWith($"{a.Other.Id.Value}|{a.Hero.Id.Value}|lancado|estouro|", StringComparison.Ordinal));
    }

    /// <summary>#201: a.Other leva nos braços uma pequena da casa dele, na rua. A casa fica longe dali.</summary>
    internal static Npc InArms(PowerArena a, double weight = 9)
    {
        var world = a.World;
        world.FamilyRules = world.FamilyRules with { SmallChild = LivingWorld.Domain.Population.Family.SmallChildRules.Default };
        var home = world.FindHousehold(a.Other.Household!.Value)!;
        var child = new Npc(world.NextNpcIdAndAdvance(), "pequena", Sex.Female, world.CurrentDate.AddYears(-1), a.Other.Culture, a.Other.CurrentLocation,
            null, null, household: null, health: 100, personality: a.Other.Personality, profession: a.Other.Profession, currentLocation: a.Other.CurrentLocation, city: a.Other.City);
        child.SetBody(0.75, weight, 3);
        world.AddNpc(child);
        home.AddMember(child.Id);
        child.JoinHousehold(home.Id);
        a.Other.SetArms(new LivingWorld.Domain.Population.Family.ArmsLoad([child.Id.Value], (int)(weight * 1000)));
        child.SetCarriedBy(a.Other.Id.Value);
        return child;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_child_in_arms_goes_with_who_is_thrown(bool atTheChild)
    {
        var a = Arena();
        var o = Clearing(a, 24, 7);
        var from = new CellCoord(o.X + 2, o.Y + 3);
        a.ClearOutdoors(from, 60);
        Place(a.World, a.Hero, new CellCoord(from.X - 1, from.Y));
        Place(a.World, a.Other, from);
        var child = InArms(a);
        double alone = a.Other.Weight;
        Assert.Equal(alone + 9, Impacts.MassKg(a.World, a.Other), 3);
        a.Fast(0);
        Push(a, atTheChild ? child : a.Other, 1, 0, alone * 7);
        Assert.Null(child.Combat?.Thrown);
        Assert.Equal(ThrownHow.Throw, a.Other.Combat?.Thrown?.How);
        Assert.DoesNotContain(a.Other.Combat!.Thrown!.Legs, l => l.Wall); // não esbarra em quem leva
        for (int i = 0; i < 5; i++)
        {
            a.Fast(100);
            Assert.Equal(PlayerCombat.Where(a.World, a.Other), PlayerCombat.Where(a.World, child));
            Assert.Equal(PowerMobility.HeightM(a.World, a.Other), PowerMobility.HeightM(a.World, child));
        }
        a.Fast((int)Math.Max(Fine, a.Other.Combat.Thrown.LandMs - a.World.CurrentDate.TotalMilliseconds) + Fine);
        Assert.NotEqual(from, a.Other.CurrentLocation);
        Assert.Equal((a.Other.CurrentLocation, (long?)a.Other.Id.Value), (child.CurrentLocation, child.CarriedBy));
    }

    [Fact]
    public void The_blast_pushes_who_carries_and_the_child_once_and_the_shock_hurts_both()
    {
        var a = Arena();
        var o = Clearing(a, 13, 13);
        a.ClearOutdoors(o, 60);
        Raise(a, new CellCoord(o.X + 7, o.Y + 3), 3, 7, 1);
        Place(a.World, a.Hero, o);
        Place(a.World, a.Other, new CellCoord(o.X + 5, o.Y + 6));
        a.Other.SetBody(1.7, 65, 28);
        var child = InArms(a);
        a.Other.SetHealth(100);
        a.Fast(0);
        Impacts.Burst(a.World, a.Ctx, a.Hero, new ShotPoint(o.X + 4.5, o.Y + 6.5, 1), 6, 90, []);
        Assert.NotNull(a.Other.Combat?.Thrown);
        Assert.Null(child.Combat?.Thrown);
        a.Fast(3000);
        Assert.True(a.Other.Health < 100, $"{a.Other.Health}");
        Assert.True(child.Health < 100, $"{child.Health}");
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.BodyThrown);
        Assert.Equal(a.Other.CurrentLocation, child.CurrentLocation);
    }

    [Fact]
    public void Who_runs_with_a_child_in_arms_does_not_run_it_over()
    {
        var a = Arena();
        var o = Clearing(a, 13, 13);
        a.ClearOutdoors(o, 60);
        Place(a.World, a.Hero, o);
        Place(a.World, a.Other, new CellCoord(o.X + 5, o.Y + 6));
        var child = InArms(a);
        Assert.DoesNotContain(HighSpeed.InTheWay(a.World, a.Other, a.Other.CurrentLocation, 3), n => n.Npc.Id == child.Id);
    }

    [Fact]
    public void The_same_blow_throws_a_child_farther_than_a_heavy_adult()
    {
        double Far(double height, double weight, double muscle)
        {
            var a = Arena();
            var o = Clearing(a, 24, 7);
            var from = new CellCoord(o.X + 2, o.Y + 3);
            a.ClearOutdoors(from, 60);
            Place(a.World, a.Hero, new CellCoord(from.X - 1, from.Y));
            Place(a.World, a.Other, from);
            a.Other.SetBody(height, weight, muscle);
            a.Fast(0);
            Push(a, a.Other, 1, 0, 200);
            a.Fast(4000);
            Rests(a, a.Other);
            return Moved(a, a.Other, from);
        }
        double child = Far(1.2, 24, 8), heavy = Far(1.85, 105, 45);
        Assert.True(child > heavy + 1.5, $"{child} {heavy}");
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(0, 1)]
    [InlineData(-1, 0)]
    [InlineData(1, 1)]
    public void Nobody_ends_inside_a_wall_and_the_shock_hurts_the_body_and_the_building(int x, int y)
    {
        var a = Arena();
        var o = Clearing(a, 13, 13);
        a.ClearOutdoors(o, 60);
        var house = Raise(a, new CellCoord(o.X + 5, o.Y + 5), 3, 3, 1);
        Place(a.World, a.Hero, o);
        Place(a.World, a.Other, new CellCoord(o.X + 6 - 3 * x, o.Y + 6 - 3 * y));
        a.Other.SetHealth(100);
        a.Fast(0);
        Push(a, a.Other, x, y, a.Other.Weight * 9, by: a.Hero);
        a.Fast(3000);
        Rests(a, a.Other);
        Assert.True(a.Other.Health < 100);
        Assert.InRange(house.DamagePm, 1, 1000);
        Assert.NotEqual(house.Id.Value, PlayerGround.BuildingIdAt(a.World, PlayerGround.PoseOf(a.World, a.Other)) ?? -1);
    }

    [Fact]
    public void Who_is_thrown_indoors_stays_in_the_room()
    {
        var a = Arena();
        var o = Clearing(a, 13, 13);
        a.ClearOutdoors(o, 60);
        var house = Raise(a, new CellCoord(o.X + 3, o.Y + 3), 7, 7, 1);
        Place(a.World, a.Hero, o);
        a.Other.EnterBuilding(house.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(3, 3));
        a.Fast(0);
        Push(a, a.Other, 0, -1, a.Other.Weight * 12);
        a.Fast(3000);
        Assert.Equal(house.Id, a.Other.Interior?.Building);
        Assert.True(LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(house).IsWalkable(0, a.Other.Interior!.LocalCell));
    }

    [Fact]
    public void Water_softens_the_fall_and_who_falls_in_comes_out_on_the_bank()
    {
        var a = Arena();
        var (river, shore) = PowerLandingTests.River(a);
        a.ClearOutdoors(river, 60);
        Place(a.World, a.Hero, new CellCoord(shore.X + 4, shore.Y + 4));
        Place(a.World, a.Other, shore);
        a.Other.SetHealth(100);
        a.Fast(0);
        Push(a, a.Other, 0, -1, a.Other.Weight * 6);
        Assert.Equal(ThrownLegKind.Wade, a.Other.Combat!.Thrown!.Legs[^1].Kind);
        a.Fast((int)(a.Other.Combat.Thrown.LandMs - a.World.CurrentDate.TotalMilliseconds) + Fine);
        Rests(a, a.Other);
        Assert.Equal(100, a.Other.Health);
    }

    [Fact]
    public void Who_is_hit_in_the_air_falls_to_the_street_and_is_hurt_by_the_height()
    {
        var a = Arena(Wings, "asas");
        var o = Clearing(a, 15, 9);
        var from = new CellCoord(o.X + 4, o.Y + 4);
        a.ClearOutdoors(from, 60);
        Place(a.World, a.Other, new CellCoord(o.X, o.Y));
        Place(a.World, a.Hero, from);
        a.Fast(0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.World.UpsertExtraordinaryCarrier(a.State with { Runtime = (a.State.Runtime ?? new()) with { Air = new PowerAir("asas", PowerAir.Flight, now, now, 800, 800) { ClimbMps = 10 } } });
        a.Hero.SetHealth(100);
        Push(a, a.Hero, 1, 0, a.Hero.Weight * 4);
        Assert.Null(a.State.Runtime?.Air);
        Assert.Equal(8, PowerMobility.HeightM(a.World, a.Hero), 1);
        double high = 0;
        for (int i = 0; i < 10; i++) { a.Fast(100); high = Math.Max(high, PowerMobility.HeightM(a.World, a.Hero)); }
        Assert.True(high < 8.6, $"{high}");
        a.Fast(3000);
        Rests(a, a.Hero);
        Assert.True(a.Hero.Health < 80, $"{a.Hero.Health}");
    }

    [Fact]
    public void The_body_moves_along_the_route_without_a_jump_and_the_order_waits_until_it_stands()
    {
        var a = Arena();
        var o = Clearing(a, 20, 7);
        var from = new CellCoord(o.X + 2, o.Y + 3);
        a.ClearOutdoors(from, 60);
        Place(a.World, a.Hero, from);
        Place(a.World, a.Other, new CellCoord(o.X, o.Y));
        a.Fast(0);
        Push(a, a.Hero, 1, 0, a.Hero.Weight * 7);
        var thrown = a.Hero.Combat!.Thrown!;
        var last = PlayerCombat.Where(a.World, a.Hero);
        while (a.World.CurrentDate.TotalMilliseconds < thrown.LandMs + 100)
        {
            a.Fast(Fine);
            var at = PlayerCombat.Where(a.World, a.Hero);
            Assert.InRange(Math.Sqrt((at.X - last.X) * (at.X - last.X) + (at.Y - last.Y) * (at.Y - last.Y)) * a.World.Players.CellM, 0, 7.5 * Fine / 1000 + 0.02);
            last = at;
        }
        Assert.Equal(thrown.Legs[^1].X / 1000.0, last.X, 3);
        Assert.Contains("espere levantar", a.Service.Walk(a.World, "alan", 1, 0).Error);
        Assert.Contains("espere levantar", a.Service.Strike(a.World, "alan", a.Other.Id).Error);
        Assert.Equal("down", Fainting.ViewOf(a.World, a.Hero)?.State);
        a.Fast((int)(thrown.UpMs - a.World.CurrentDate.TotalMilliseconds) + 100);
        Assert.Null(a.Hero.Combat!.Thrown);
        Assert.True(a.Service.Walk(a.World, "alan", 1, 0).IsSuccess);
    }

    /// <summary>#1187: largar o corpo no ar ou no chão não prende ninguém. A pessoa possuída cai, levanta e volta à própria vida, e quem o jogador
    /// passa a conduzir atende na hora.</summary>
    [Theory]
    [InlineData("soltar", false)]
    [InlineData("soltar", true)]
    [InlineData("sair", false)]
    [InlineData("sair", true)]
    [InlineData("trocar", false)]
    [InlineData("trocar", true)]
    public void Leaving_the_body_in_the_air_or_on_the_ground_leaves_nobody_stuck(string how, bool landed)
    {
        var a = Arena();
        var o = Clearing(a, 20, 7);
        var from = new CellCoord(o.X + 2, o.Y + 3);
        a.ClearOutdoors(from, 60);
        Place(a.World, a.Hero, from);
        Place(a.World, a.Other, new CellCoord(o.X, o.Y));
        a.Hero.SetBody(1.75, 70, 30);
        a.Fast(0);
        Push(a, a.Hero, 1, 0, a.Hero.Weight * 7);
        var thrown = a.Hero.Combat!.Thrown!;
        a.Fast(landed ? (int)(thrown.LandMs - thrown.StartMs) + 100 : 100);
        Assert.True(Impacts.Down(a.World, a.Hero));
        Assert.Equal(landed, a.Hero.Combat!.Thrown!.Landed);

        if (how == "trocar") Assert.True(a.Service.Switch(a.World, a.Other.Id, "alan").IsSuccess);
        else if (how == "soltar") Assert.True(a.Service.ReleaseDead(a.World, "alan").IsSuccess);
        else Assert.True(a.Service.Logout(a.World, "alan").IsSuccess);
        if (how == "trocar") Assert.True(a.Service.Walk(a.World, "alan", 1, 0).IsSuccess);
        a.Fast((int)(thrown.UpMs - thrown.StartMs) + 500);

        Assert.Null(a.Hero.ControllerId);
        Assert.Null(a.Hero.Combat?.Thrown);
        Assert.False(PowerCombat.IsHeld(a.World, a.Hero));
        Assert.True(a.Hero.IsAlive);
    }

    [Fact]
    public void Who_is_thrown_lets_go_of_sleep_and_of_who_it_held_and_the_thrown_body_knocks_who_is_in_the_way()
    {
        var a = Arena();
        var o = Clearing(a, 20, 7);
        var from = new CellCoord(o.X + 2, o.Y + 3);
        var third = Others(a, 1)[0];
        a.ClearOutdoors(from, 60, third);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        Place(a.World, a.Other, from);
        Place(a.World, third, new CellCoord(from.X + 2, from.Y));
        a.Fast(0);
        long now = a.World.CurrentDate.TotalMilliseconds;
        a.Hero.SetCombat(new CombatState { HeldUntilMs = now + 60_000, HeldBy = a.Other.Id.Value });
        a.Other.SetCurrentActionAtMs(ActionType.Sleep, now);
        Push(a, a.Other, 1, 0, a.Other.Weight * 9, by: a.Hero);
        Assert.NotEqual(ActionType.Sleep, a.Other.CurrentAction);
        Assert.False(PowerCombat.IsHeld(a.World, a.Hero));
        a.Fast(1000);
        Assert.NotNull(third.Combat?.Thrown);
        Assert.Equal(Impacts.Body, third.Combat!.Thrown!.Cause);
    }

    [Fact]
    public void Who_is_held_barely_moves_and_who_is_pushed_hard_enough_is_torn_loose()
    {
        var a = Arena();
        var o = Clearing(a, 20, 7);
        a.ClearOutdoors(o, 60);
        Place(a.World, a.Hero, new CellCoord(o.X + 1, o.Y + 3));
        Place(a.World, a.Other, new CellCoord(o.X + 2, o.Y + 3));
        a.Fast(0);
        void Hold() => a.Other.SetCombat(new CombatState { HeldUntilMs = a.World.CurrentDate.TotalMilliseconds + 60_000, HeldBy = a.Hero.Id.Value });
        Hold();
        Push(a, a.Other, 1, 0, a.Other.Weight * 1.9);
        Assert.NotEqual(ThrownHow.Step, a.Other.Combat?.Thrown?.How ?? ThrownHow.Stagger);
        Assert.Equal(a.Hero.Id.Value, a.Other.Combat!.HeldBy);
        Hold();
        Push(a, a.Other, 1, 0, a.Other.Weight * 20);
        Assert.Equal(a.Other.Id.Value, a.Other.Combat!.HeldBy);
        Assert.Equal(ThrownHow.Throw, a.Other.Combat.Thrown!.How);
    }

    [Fact]
    public void Who_faints_from_the_shock_is_helped_by_who_is_near()
    {
        var a = Arena(rules: new BodyImpactRules { FaintMps = 1, FaintSeconds = 60 });
        var o = Clearing(a, 20, 9);
        var from = new CellCoord(o.X + 2, o.Y + 4);
        a.ClearOutdoors(from, 60);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        Place(a.World, a.Other, from);
        var third = Others(a, 1)[0];
        Place(a.World, third, new CellCoord(from.X + 10, from.Y + 3));
        a.Other.SetHealth(100);
        a.Fast(0);
        Push(a, a.Other, 1, 0, a.Other.Weight * 5, by: a.Hero);
        var thrown = a.Other.Combat!.Thrown!;
        Assert.True(thrown.Out);
        a.Fast(12_000);
        Assert.Equal(Fainting.AidAction, third.BodyTask?.Action);
        Assert.True(a.Other.Combat!.Thrown!.UpMs < thrown.UpMs);
        a.Fast((int)(a.Other.Combat.Thrown.UpMs - a.World.CurrentDate.TotalMilliseconds) + 200);
        Assert.Null(a.Other.Combat.Thrown);
        Assert.Null(third.BodyTask);
    }

    [Fact]
    public void A_punch_pushes_and_the_answer_waits_until_the_body_stands()
    {
        var a = Arena(rules: new BodyImpactRules { FaintMps = 90 }, apart: 1);
        a.Fast(0);
        a.Other.SetHealth(100);
        var struck = a.Service.Strike(a.World, "alan", a.Other.Id);
        Assert.True(struck.IsSuccess, struck.Error);
        Assert.Equal(CombatReaction.None, struck.Value!.Reaction);
        Assert.True(a.Other.Combat?.Thrown is { How: >= ThrownHow.Step, Cause: Impacts.Blow });
        a.Fast(8000);
        Assert.Null(a.Other.Combat?.Thrown);
        Assert.True(a.Other.Combat!.ReactionUntilMs > 0);
    }

    /// <summary>Sair do jogo no ar não salva ninguém: o mesmo dano, a mesma morte e o mesmo responsável de quem fica.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Leaving_the_game_in_the_air_ends_the_fall_as_if_the_player_had_stayed(bool lethal)
    {
        (PowerArena A, int Harm, int Before, WorldEvent[] Told) Fall(bool leaves)
        {
            var a = Arena(rules: new BodyImpactRules { FaintMps = 200 });
            var o = Clearing(a, 23, 15);
            var from = new CellCoord(o.X + 8, o.Y + 7);
            a.ClearOutdoors(from, 40);
            Place(a.World, a.Hero, from);
            Place(a.World, a.Other, new CellCoord(from.X - 1, from.Y));
            a.Fast(0);
            a.Hero.MarkPlayerCharacter("alan");
            a.Hero.SetHealth(100);
            Push(a, a.Hero, 1, 0, a.Hero.Weight * 14, Impacts.Blow, a.Other);
            a.Fast(200);
            var thrown = a.Hero.Combat!.Thrown!;
            Assert.True(!thrown.Landed && thrown.Harm > 1 && PowerMobility.HeightM(a.World, a.Hero) > 0);
            if (lethal) a.Hero.SetHealth(thrown.Harm);
            int before = a.Hero.Health;
            if (leaves) Assert.True(a.Service.Logout(a.World, "alan").IsSuccess);
            else for (int i = 0; i < 100 && a.Hero.Combat?.Thrown is { Landed: false }; i++) a.Fast(50);
            return (a, thrown.Harm, before, [.. a.Sink.Events.Where(e => e.Kind is WorldEventKind.BodyThrown or WorldEventKind.Homicide or WorldEventKind.Death)]);
        }

        var stayed = Fall(leaves: false);
        var left = Fall(leaves: true);
        Assert.Equal((stayed.Harm, stayed.Before), (left.Harm, left.Before));
        Assert.Equal(stayed.Told.Select(e => (e.Kind, e.Payload)), left.Told.Select(e => (e.Kind, e.Payload)));
        Assert.Equal(PlayerGround.PoseOf(stayed.A.World, stayed.A.Hero), PlayerGround.PoseOf(left.A.World, left.A.Hero));
        Assert.Equal((!lethal, false), (stayed.A.Hero.IsAlive, stayed.A.Hero.IsAway));
        Assert.Equal((lethal, !lethal), (left.A.Hero.DeathDate is not null, left.A.Hero.IsAway));
        Assert.Equal(lethal, left.Told.Any(e => e.Kind == WorldEventKind.Homicide));
        Assert.Equal(!lethal, left.A.Sink.Events.Any(e => e.Kind == WorldEventKind.PlayerDisappeared)); // quem morreu não sumiu
        if (lethal) return;
        Assert.Equal((left.Before - left.Harm, stayed.A.Hero.Health), (left.A.Hero.Health, left.A.Hero.Health));
        Assert.Null(left.A.Hero.Combat?.Thrown);
        Assert.False(PowerCombat.IsHeld(left.A.World, left.A.Hero));
    }

    [Fact]
    public void The_ceiling_stops_who_is_thrown_up_indoors()
    {
        var a = Arena();
        var o = Clearing(a, 13, 13);
        a.ClearOutdoors(o, 60);
        var house = Raise(a, new CellCoord(o.X + 3, o.Y + 3), 7, 7, 1);
        Place(a.World, a.Hero, o);
        a.Other.EnterBuilding(house.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(3, 3));
        a.Fast(0);
        Push(a, a.Other, 0, -1, a.Other.Weight * 40);
        var body = a.Other.Combat!.Thrown!;
        Assert.Equal(ThrownHow.Throw, body.How);
        Assert.True(body.LandMs > body.StartMs);
        for (long at = body.StartMs; at <= body.LandMs; at += 10) Assert.InRange(Impacts.At(body, at).H, 0, 1.5);
    }

    [Fact]
    public void A_collapsing_building_knocks_down_who_is_inside()
    {
        var a = Arena();
        var o = Clearing(a, 13, 13);
        var house = Raise(a, new CellCoord(o.X + 3, o.Y + 3), 7, 7, 1);
        Place(a.World, a.Hero, o);
        a.Other.EnterBuilding(house.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(3, 3));
        a.Fast(0);
        StructureDamage.Strike(a.World, a.Ctx, null, house, 100_000);
        Assert.Equal(Impacts.Rubble, a.Other.Combat?.Thrown?.Cause);
    }

    [Fact]
    public void Without_the_block_the_blow_leaves_the_body_where_it_is_and_the_world_the_same()
    {
        string Fight(bool on, double momentum)
        {
            var a = Arena(on: on, rules: new BodyImpactRules { MomentumPerHarm = momentum }, apart: 1);
            a.Fast(0);
            Assert.True(a.Service.Strike(a.World, "alan", a.Other.Id).IsSuccess);
            Assert.Null(a.Other.Combat?.Thrown);
            a.Fast(3000);
            Assert.DoesNotContain("\"Thrown\"", WorldSnapshot.Serialize(a.World));
            a.World.UsePlayers(a.World.Players with { Impact = null }); // o cenário em si é outro: compara-se o que os atos fizeram
            return a.Hash();
        }
        Assert.Equal(Fight(false, 0), Fight(true, 0)); // com o bloco e sem impulso, os mesmos atos dão o mesmo mundo
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_world_saved_with_a_body_in_the_air_reopens_with_it_at_the_same_point(bool binary)
    {
        var a = Arena();
        var o = Clearing(a, 20, 7);
        a.ClearOutdoors(o, 60);
        Place(a.World, a.Hero, new CellCoord(o.X, o.Y));
        Place(a.World, a.Other, new CellCoord(o.X + 3, o.Y + 3));
        a.Fast(0);
        Push(a, a.Other, 1, 0, a.Other.Weight * 9, by: a.Hero);
        a.Fast(200);
        var hash = a.Hash();
        var back = RestoredWorld.Of(new SnapshotBlocks(new WorldSnapshotRecord
        {
            Tick = a.World.CurrentDate.TotalHours,
            Json = WorldSnapshot.Serialize(a.World),
            CanonicalHash = hash,
            VolatileHash = "",
            Binary = binary ? PositionalSnapshot.EncodeFull(a.World, out _) : null
        }, null, false, [])).World;
        var raw = binary ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(raw)); // a volta completa ainda põe no lugar quem a cena de teste tirou de casa: ali se confere o corpo
        var thrown = back.FindNpc(a.Other.Id)!.Combat!.Thrown!;
        Assert.Equal(a.Other.Combat!.Thrown!.Legs, thrown.Legs);
        Assert.Equal(PlayerCombat.Where(a.World, a.Other), PlayerCombat.Where(back, back.FindNpc(a.Other.Id)!));
    }

    [Theory]
    [InlineData("\"FallMps\": 0.5", "Players.Impact.FallMps")]
    [InlineData("\"Friction\": 0", "Players.Impact.Friction")]
    [InlineData("\"WaterShare\": 2", "Players.Impact.WaterShare")]
    public void The_block_is_checked_at_the_edge_and_the_error_names_the_field(string field, string name)
    {
        string json = File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json"));
        var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
        node["Players"] = System.Text.Json.Nodes.JsonNode.Parse($$"""{ "Impact": { {{field}} } }""");
        var loaded = ScenarioLoaderV2.LoadWorld(node.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(name, loaded.Error);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "scenarios"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
