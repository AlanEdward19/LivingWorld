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

    /// <summary>#1426: quem joga sente o gelo e ainda tem saída: a prisão é curta, não engrossa, e há um respiro antes da próxima.</summary>
    [Fact]
    public void The_cold_holds_a_played_body_for_less_and_leaves_it_a_way_out()
    {
        var a = Scene(Chill, "gelada", apart: 3);
        var shot = new PowerShot(PowerShotKind.Beam, "frio", 30, 14, 0, 29);
        long Left() => (a.Other.Combat?.HeldUntilMs ?? 0) - a.World.CurrentDate.TotalMilliseconds;
        void Freeze() => PowerElements.Body(a.World, a.Ctx, a.Hero, a.Other, shot, 29, "gelada");
        Freeze();
        Assert.Equal(10_150, Left());
        a.Other.SetCombat(null);
        Assert.True(a.Other.Incarnate("bia").IsSuccess);
        Freeze();
        Assert.Equal(3_552, Left()); // 29 pontos: pouco mais de três segundos e meio
        a.Fast(1_000);
        Freeze();
        Assert.Equal(2_552, Left());
        a.Fast(4_000); // solto há um segundo e pouco: o gelo ainda não o pega de novo
        Freeze();
        Assert.False(PowerCombat.IsHeld(a.World, a.Other));
        a.Fast(2_000);
        Freeze();
        Assert.True(PowerCombat.IsHeld(a.World, a.Other));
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
