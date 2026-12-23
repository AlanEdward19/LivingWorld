using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: defesa é devolver em quem começou, e isso vale por par: com vários atacando, contra cada um; e quem começou não vira defensor
/// porque apanhou de volta.</summary>
public class PowerSelfDefenseTests
{
    private static readonly string Bolt = Power("dardo", "\"combat.projectile:fogo:40:40:10\"");

    /// <summary>Os três com o dardo, em linha de tiro um do outro; o terceiro ao lado do alvo.</summary>
    private static (PowerArena A, Npc Third) Three()
    {
        var a = Of(3, Bolt, "dardo", apart: 5, player: false);
        var third = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18
            && n.Household != a.Hero.Household && n.Household != a.Other.Household);
        Place(a.World, third, new CellCoord(a.Hero.CurrentLocation.X + 2, a.Hero.CurrentLocation.Y + 1));
        third.SetHealth(100);
        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive)) npc.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds); // ninguém age sozinho
        foreach (var npc in new[] { a.Other, third }) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, npc.Id, "dardo").IsSuccess);
        a.Fast(0);
        return (a, third);
    }

    private static void Hit(PowerArena a, Npc from, Npc to) => PowerCombat.Hit(a.World, a.Ctx, from, to, "fogo", 10, a.World.CurrentDate.TotalMilliseconds);

    private static int Cases(PowerArena a, Npc offender, Npc victim) => a.World.Crime!.Cases.Count(c => c.Offender == offender.Id.Value && c.Victim == victim.Id.Value);

    [Fact]
    public void Attacked_by_two_whoever_hits_back_at_either_is_defending()
    {
        var (a, third) = Three();
        Hit(a, a.Other, a.Hero);
        Hit(a, third, a.Hero); // o último não apaga o primeiro
        Hit(a, a.Hero, a.Other);
        Hit(a, a.Hero, third);
        Assert.Equal((0, 0), (Cases(a, a.Hero, a.Other), Cases(a, a.Hero, third)));
        Assert.Equal((1, 1), (Cases(a, a.Other, a.Hero), Cases(a, third, a.Hero)));
        Assert.Equal([a.Other.Id.Value, third.Id.Value], a.Hero.Combat!.Aggressors!.Select(x => x.Id));
    }

    [Fact]
    public void Who_started_kills_who_hit_back_and_it_is_a_homicide()
    {
        var (a, _) = Three();
        Hit(a, a.Hero, a.Other);
        Hit(a, a.Other, a.Hero);
        a.Other.SetHealth(5);
        Hit(a, a.Hero, a.Other);
        Assert.False(a.Other.IsAlive);
        Assert.Contains(a.World.Crime!.Cases, c => c.Kind == CrimeKind.Homicide && c.Offender == a.Hero.Id.Value && c.Victim == a.Other.Id.Value);
        Assert.Equal(0, Cases(a, a.Other, a.Hero));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_answer_of_an_npc_that_started_is_not_defense(bool fists)
    {
        var (a, _) = Three();
        var spots = (a.Hero.CurrentLocation, a.Other.CurrentLocation);
        var rules = a.World.CrimeRules!;
        a.World.UseCrime(rules with { Justice = rules.Justice with { SleepingSeeChance = 1, MisidentifyChance = 0 } }, a.World.Crime); // quem apanha a soco sempre vê quem foi
        Hit(a, a.Hero, a.Other);
        Hit(a, a.Other, a.Hero);
        int before = Cases(a, a.Hero, a.Other);
        if (fists)
        {
            Place(a.World, a.Hero, new CellCoord(a.Other.CurrentLocation.X - 1, a.Other.CurrentLocation.Y));
            PlayerCombat.Incoming(a.World, a.Ctx, a.Hero, a.Other, a.World.CurrentDate.TotalMilliseconds, "revide");
        }
        else
        {
            Place(a.World, a.Hero, spots.Item1); // quem apanha recua: voltam os dois à linha de tiro, acordados
            Place(a.World, a.Other, spots.Item2);
            Assert.True(PowerConduct.Answer(a.World, a.Ctx, a.Hero, a.Other));
            a.Fast(1000);
        }
        Assert.True(Cases(a, a.Hero, a.Other) > before);
    }

    [Fact]
    public void The_answer_of_an_npc_that_was_attacked_is_defense()
    {
        var (a, _) = Three();
        var at = a.Other.CurrentLocation;
        Hit(a, a.Hero, a.Other);
        Place(a.World, a.Other, at);
        Assert.True(PowerConduct.Answer(a.World, a.Ctx, a.Other, a.Hero));
        a.Fast(1000);
        Assert.True(a.Hero.Health < 100);
        Assert.Equal((1, 0), (Cases(a, a.Hero, a.Other), Cases(a, a.Other, a.Hero)));
    }

    [Fact]
    public void Who_shoots_first_started_even_if_the_other_shot_lands_first()
    {
        var (a, _) = Three();
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "dardo", a.Other.Id, null).Value!.Applied);
        Hit(a, a.Other, a.Hero); // antes de o dardo chegar
        a.Fast(1000);
        Assert.True(a.Other.Health < 100);
        Assert.Equal((1, 0), (Cases(a, a.Hero, a.Other), Cases(a, a.Other, a.Hero)));
    }

    [Fact]
    public void The_right_to_hit_back_ends_and_the_memory_has_a_limit()
    {
        var (a, _) = Three();
        Hit(a, a.Other, a.Hero);
        a.Fast(50);
        long later = a.World.CurrentDate.TotalMilliseconds + PowerCombat.DefenseMs;
        Assert.False(PowerCombat.NoteAttack(a.World, a.Hero, a.Other, later)); // passou do prazo: agora é ele que começa
        Assert.True(PowerCombat.Started(a.Hero, a.Other, later));

        foreach (var npc in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id).Take(12)) PowerCombat.NoteAttack(a.World, npc, a.Hero, later);
        Assert.Equal(8, a.Hero.Combat!.Aggressors!.Count);
    }

    [Fact]
    public void Who_protects_does_not_go_against_who_only_hit_back()
    {
        bool Goes(bool provoked)
        {
            var (a, third) = Three();
            var guard = a.World.Npcs.First(n => n.IsAlive && n.Household == a.Other.Household && n.Id != a.Other.Id);
            guard.RewritePersonality(Personality.Create(50, 40, 50, 60, 60, 50, 80, 95, 80, 5).Value!);
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, guard.Id, "dardo").IsSuccess);
            Place(a.World, guard, new CellCoord(a.Other.CurrentLocation.X, a.Other.CurrentLocation.Y + 1));
            guard.SetCurrentActionAtMs(ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
            if (provoked) Hit(a, a.Other, third);
            guard.SetCombat(null);
            Hit(a, third, a.Other);
            return guard.Combat?.RetaliateTarget == third.Id.Value;
        }

        Assert.True(Goes(provoked: false));
        Assert.False(Goes(provoked: true));
    }
}
