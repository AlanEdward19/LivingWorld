using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1369: o que o frio e o calor de um poder fazem com o mundo: gelo, queimadura, fogo, lavoura, gente presa e membro perdido. Tudo pelo tipo do dano, seja qual for o poder.</summary>
public class PowerElementsTests
{
    private static readonly string Chill = Power("gelada", "\"combat.burst:frio:5:14:12\"");
    private static readonly string Ember = Power("brasa", "\"combat.beam:calor:70:26\"");
    private static readonly string Lamp = Power("farol", "\"combat.beam:luz:70:26\"");

    private static PowerArena Scene(string power, string id, int apart = 4, ElementRules? rules = null)
    {
        var a = Of(3, power, id, apart, rules: r => r with { Elements = rules });
        a.ClearOutdoors(a.Hero.CurrentLocation, 60);
        return a;
    }

    private static void Shoot(PowerArena a, string power, Npc? at = null, CellCoord? cell = null)
    {
        a.Fast(0);
        var used = a.Service.UsePower(a.World, "alan", power, at?.Id.Value, cell?.X, cell?.Y);
        Assert.True(used.IsSuccess && used.Value!.Applied, used.Error ?? used.Value?.Reason);
        a.Fast(600);
    }

    private static CellCoord Ahead(PowerArena a, int cells) => new(a.Hero.CurrentLocation.X + cells, a.Hero.CurrentLocation.Y);

    [Fact]
    public void Cold_freezes_the_ground_for_a_while_and_then_it_melts()
    {
        var a = Scene(Chill, "gelada");
        Place(a.World, a.Other, new CellCoord(1, 1));
        var at = Ahead(a, 4);
        Assert.Null(a.World.GroundMarks);
        Shoot(a, "gelada", cell: at);
        var ice = Assert.Single(a.World.GroundMarks!);
        Assert.Equal(ElementMark.Ice, ice.Kind);
        Assert.True(PowerElements.Iced(a.World, at));
        Assert.False(PowerElements.Iced(a.World, new CellCoord(at.X + 6, at.Y)));

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World)); // salvo e aberto, o gelo está lá
        Assert.Equal(ice, Assert.Single(back.GroundMarks!));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));

        a.Clock.Run(a.World, 3);
        Assert.False(PowerElements.Iced(a.World, at));
        Assert.Null(a.World.GroundMarks);
    }

    [Fact]
    public void The_same_spot_again_renews_the_mark_and_heat_melts_the_ice()
    {
        var a = Scene(Chill + ", " + Ember, "gelada");
        Place(a.World, a.Other, new CellCoord(1, 1));
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "brasa").IsSuccess);
        var at = Ahead(a, 4);
        Shoot(a, "gelada", cell: at);
        Shoot(a, "gelada", cell: at);
        Assert.Single(a.World.GroundMarks!);
        Shoot(a, "brasa", cell: at);
        Assert.Equal(ElementMark.Scorch, Assert.Single(a.World.GroundMarks!).Kind);
        Assert.False(PowerElements.Iced(a.World, at));
    }

    [Fact]
    public void Who_is_caught_by_the_cold_cannot_leave_until_it_lets_go()
    {
        var a = Scene(Chill, "gelada", apart: 3);
        Shoot(a, "gelada", a.Other);
        Assert.True(a.Other.Health < 100);
        long until = a.Other.Combat!.HeldUntilMs, now = a.World.CurrentDate.TotalMilliseconds;
        Assert.InRange(until - now, 500, 10_000);
    }

    private static long Left(PowerArena a, Npc who) => Math.Max(0, (who.Combat?.HeldUntilMs ?? 0) - a.World.CurrentDate.TotalMilliseconds);

    private static readonly PowerShot Ray = new(PowerShotKind.Beam, "frio", 30, 14, 0, 29);

    /// <summary>Alguém que outro jogador conduz, de corpo comum (mais <paramref name="muscle"/> de força), preso num jato de 29 pontos.</summary>
    private static PowerArena Iced(double muscle = 23, string powers = "", string? own = null)
    {
        var a = Scene(powers.Length > 0 ? Chill + ", " + powers : Chill, "gelada", apart: 3);
        a.Other.SetBody(1.75, 70, muscle);
        if (own is not null) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, own).IsSuccess);
        Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
        a.Fast(0);
        PowerElements.Body(a.World, a.Ctx, a.Hero, a.Other, Ray, 29, "gelada");
        Assert.Equal(10_150, Left(a, a.Other));
        return a;
    }

    /// <summary>Anda contra o gelo por <paramref name="ms"/>, renovando o passo como a tela faz.</summary>
    private static void Push(PowerArena a, int ms)
    {
        for (int i = 0; i <= ms; i += 100)
        {
            Assert.True(a.Service.Walk(a.World, "bia", 1000, 0).IsSuccess);
            if (i < ms) a.Fast(100);
        }
    }

    /// <summary>#1426: andar preso força o gelo: cansa, e a força de quem está preso diz quanto encurta; parado, só espera.</summary>
    [Fact]
    public void Walking_against_the_ice_tires_and_breaks_it_sooner_by_the_strength_of_the_body()
    {
        var still = Iced();
        still.Fast(2_000);
        Assert.Equal(8_150, Left(still, still.Other));

        var common = Iced();
        var at = PlayerGround.PoseOf(common.World, common.Other);
        double rest = common.Other.SleepNeed.ValueAtMs(common.World.CurrentDate.TotalMilliseconds), idle = still.Other.SleepNeed.ValueAtMs(still.World.CurrentDate.TotalMilliseconds);
        Push(common, 2_000);
        Assert.Equal(6_150, Left(common, common.Other)); // dois segundos de relógio e dois de esforço
        Assert.Equal(at, PlayerGround.PoseOf(common.World, common.Other));
        Assert.True(common.Other.SleepNeed.ValueAtMs(common.World.CurrentDate.TotalMilliseconds) < Math.Min(rest, idle));

        var strong = Iced(muscle: 51);
        Push(strong, 2_000);
        Assert.Equal(4_150, Left(strong, strong.Other));
        Push(strong, 1_400);
        Assert.False(PowerCombat.IsHeld(strong.World, strong.Other));
        Assert.True(strong.Service.Walk(strong.World, "bia", 1000, 0).IsSuccess);
        Assert.Equal(1000, strong.Other.Fine!.HeadingX); // solto, o mesmo passo já anda
    }

    [Fact]
    public void Without_strength_or_rest_the_ice_only_waits()
    {
        var a = Iced();
        a.Other.SetHealth(20);
        Push(a, 1_000);
        Assert.Equal(9_150, Left(a, a.Other));
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.True(PowerElements.IsIced(back, back.FindNpc(a.Other.Id)!));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
    }

    /// <summary>#1426: preso e de pé, apara; não esquiva. Caído, nem uma coisa nem outra.</summary>
    [Fact]
    public void Held_and_standing_one_can_block_but_not_dodge()
    {
        var a = Iced();
        Assert.False(a.Service.Guard(a.World, "bia", CombatGuard.Dodge).IsSuccess);
        Assert.True(a.Service.Guard(a.World, "bia", CombatGuard.Block).IsSuccess);
        Assert.Equal(CombatGuard.Block, a.Other.Combat!.Guard);

        var down = Iced();
        down.World.UsePlayers(down.World.Players with { Impact = new BodyImpactRules() });
        Impacts.Struck(down.World, down.Ctx, down.Hero, down.Other, 900, Impacts.Shot, false);
        Assert.NotNull(down.Other.Combat!.Thrown);
        Assert.False(down.Service.Guard(down.World, "bia", CombatGuard.Block).IsSuccess);
    }

    [Fact]
    public void Ones_own_heat_melts_the_ice_that_holds()
    {
        var a = Iced(powers: Power("brasa", "\"combat.beam:calor:26:20\""), own: "brasa");
        Assert.True(a.Service.UsePower(a.World, "bia", "brasa", a.Hero.Id.Value, null, null).Value!.Applied);
        Assert.Equal(3_150, Left(a, a.Other)); // 20 pontos de calor tiram o que 20 de frio dariam
    }

    /// <summary>#1426: a mesma conta para quem ninguém joga: força desde o começo, com a força, o cansaço e o calor que tem.</summary>
    [Fact]
    public void Who_nobody_plays_fights_the_ice_by_the_same_rule()
    {
        PowerArena Caught(double muscle, string? own = null, int health = 100)
        {
            var a = Scene(Chill + ", " + Power("brasa", "\"combat.beam:calor:26:20\""), "gelada", apart: 3);
            a.Other.SetBody(1.75, 70, muscle);
            a.Other.SetHealth(health);
            if (own is not null) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, own).IsSuccess);
            a.Fast(0);
            PowerElements.Body(a.World, a.Ctx, a.Hero, a.Other, Ray, 29, "gelada");
            return a;
        }
        Assert.Equal(10_150, Left(Caught(23, health: 20), Caught(23, health: 20).Other));
        var common = Caught(23);
        Assert.Equal(5_075, Left(common, common.Other));
        var strong = Caught(51);
        Assert.Equal(3_383, Left(strong, strong.Other));
        var warm = Caught(23, "brasa");
        Assert.Equal(1_575, Left(warm, warm.Other));
        common.Fast(5_100);
        Assert.False(PowerCombat.IsHeld(common.World, common.Other));
    }

    /// <summary>#1426: a mão ou a corda que já segura alguém não vira gelo, e o frio não a solta antes da hora.</summary>
    [Fact]
    public void Cold_does_not_turn_a_hand_or_a_rope_into_ice()
    {
        var a = Scene(Chill, "gelada", apart: 3);
        a.Fast(0);
        PowerCombat.Seize(a.World, a.Ctx, a.Hero, a.Other, 60_000);
        PowerElements.Body(a.World, a.Ctx, a.Hero, a.Other, Ray, 29, "gelada");
        Assert.Equal(60_000, Left(a, a.Other));
        Assert.False(PowerElements.IsIced(a.World, a.Other));
    }

    /// <summary>#1426: a tela recebe quanto falta, e o número encurta com o esforço.</summary>
    [Fact]
    public void The_screen_is_told_how_long_the_ice_still_holds()
    {
        var a = Iced();
        var seen = ThrownVisual.Of(a.World, a.Other)!;
        Assert.Equal(("hold", "gelo", 10_150L, "9fe3ff"), (seen.How, seen.Cause, seen.UpMs - seen.StartMs, seen.Color));
        Assert.Same(seen, ThrownVisual.Of(a.World, a.Other, seen));
        Push(a, 1_000);
        var later = ThrownVisual.Of(a.World, a.Other, seen)!;
        Assert.Equal((seen.StartMs, seen.UpMs - 1_000), (later.StartMs, later.UpMs));
        a.Fast(8_200);
        Assert.Null(ThrownVisual.Of(a.World, a.Other, later));
    }

    /// <summary>#1426: o que o anel e a borda da tela dizem vem do tipo do dano, por dado.</summary>
    [Fact]
    public void What_hit_the_body_is_said_by_its_kind()
    {
        var a = Scene(Chill, "gelada", apart: 3);
        Assert.Equal(("Levou gelo", "9fe3ff"), (ThrownVisual.LookOf(a.World, "frio")!.Said, ThrownVisual.LookOf(a.World, "frio")!.Color));
        Assert.Null(ThrownVisual.LookOf(a.World, "impacto"));
        a.World.UsePlayers(a.World.Players with { Impact = new BodyImpactRules() });
        a.Fast(0);
        Impacts.Struck(a.World, a.Ctx, a.Hero, a.Other, 60, Impacts.Shot, false, element: "frio");
        Assert.Equal("Levou gelo", ThrownVisual.Of(a.World, a.Other)!.Said);
    }

    [Fact]
    public void Another_kind_of_damage_leaves_the_world_as_it_is()
    {
        var a = Scene(Lamp, "farol");
        Shoot(a, "farol", a.Other);
        Assert.Null(a.Other.Harms);
        Assert.Null(a.World.GroundMarks);
    }

    [Fact]
    public void Cold_cools_a_fire_and_enough_of_it_puts_the_fire_out()
    {
        var a = Scene(Chill, "gelada");
        Place(a.World, a.Other, new CellCoord(1, 1));
        a.World.UseFire(Fire.FireWorlds.Quiet);
        var at = Ahead(a, 4);
        var fire = Fires.Start(a.World, a.Ctx, FireTarget.Woods, 0, at, "raio", 300, null, null);
        Assert.NotNull(fire);
        int hot = fire!.HeatPm;
        Shoot(a, "gelada", cell: at);
        Assert.True(a.World.Fire!.Burning ? fire.HeatPm < hot : a.Sink.Events.Any(e => e.Kind == LivingWorld.Domain.History.WorldEventKind.FireOut));
        for (int i = 0; i < 4 && a.World.Fire!.Burning; i++) Shoot(a, "gelada", cell: at);
        Assert.False(a.World.Fire!.Burning);

        // outro foco logo depois arde no ritmo de sempre: um passo por vez, não dois
        Assert.NotNull(Fires.Start(a.World, a.Ctx, FireTarget.Woods, 0, new CellCoord(at.X + 12, at.Y), "raio", 300, null, null));
        Assert.Single(a.World.Scheduler.Snapshot(), e => e.SystemName == FireSystem.SystemName && e.Payload == "step");
    }

    [Fact]
    public void Cold_kills_part_of_the_field_it_covers()
    {
        var a = Scene(Chill, "gelada");
        Place(a.World, a.Other, new CellCoord(1, 1));
        var crop = a.World.ActiveCropBatches.First();
        var plot = crop.Plot;
        crop.Ripen(a.World.CurrentDate.TotalHours, 100_000);
        bool Open(int x, int y) => PowerMobility.ObstacleM(a.World, new CellCoord(x, y)) <= 0 && PlayerGround.Walkable(a.World, new CellCoord(x, y));
        var row = (from dy in Enumerable.Range(-5, 11)
                   from dx in Enumerable.Range(-5, 7) // um trecho do campo sem casa em cima
                   where Enumerable.Range(0, 5).All(i => Open(plot.X + dx + i, plot.Y + dy))
                   select new CellCoord(plot.X + dx, plot.Y + dy)).First();
        Place(a.World, a.Hero, row);
        Shoot(a, "gelada", cell: new CellCoord(row.X + 4, row.Y));
        Assert.InRange(crop.Standing, 40_000, 97_000);
    }

    [Fact]
    public void A_strong_heat_beam_can_take_a_limb_of_an_adult_for_good_and_he_walks_or_works_with_what_is_left()
    {
        var sure = new ElementRules { CutPerHarm = 1, CutChance = 1 };
        var a = Scene(Ember, "brasa", rules: sure);
        double walk = LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(a.World, a.Other), work = LivingWorld.Simulation.Behavior.Needs.BodyMechanic.WorkCapacityMultiplier(a.World, a.Other);
        Shoot(a, "brasa", a.Other);
        var lost = Assert.Single(a.Other.Harms!);
        Assert.Contains(lost.Kind, new[] { BodyHarm.Arm, BodyHarm.Leg });
        Assert.Equal(50, a.Other.Left(lost.Kind));
        Assert.Equal(0, lost.HealMilli);
        a.Other.SetHealth(100); // só o que falta pesa, não a ferida
        Assert.True(lost.Kind == BodyHarm.Leg
            ? LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(a.World, a.Other) > walk
            : LivingWorld.Simulation.Behavior.Needs.BodyMechanic.WorkCapacityMultiplier(a.World, a.Other) < work);
    }

    [Fact]
    public void A_weak_hit_or_a_young_body_never_loses_a_limb()
    {
        var weak = Scene(Ember, "brasa", rules: new ElementRules { CutBelowHealth = 20, CutChance = 1 });
        Shoot(weak, "brasa", weak.Other);
        Assert.Null(weak.Other.Harms);

        var a = Scene(Ember, "brasa", rules: new ElementRules { CutPerHarm = 1, CutChance = 1 });
        var young = a.World.Npcs.First(n => n.IsAlive && n.AgeYears(a.World.CurrentDate) is > 11 and < 18);
        var there = a.Other.CurrentLocation;
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, young, there);
        Shoot(a, "brasa", young);
        Assert.Null(young.Harms);
    }
}
