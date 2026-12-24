using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#1214: quem vê alguém à beira da morte não larga o pão por isso: trabalha, compra e come; só não fica à toa ao lado. Antes todos fugiam, e um
/// doente na célula da banca parava a cidade (vila de código, semente 18).</summary>
public sealed class DyingInSightTests
{
    private static (WorldState World, WorldClock Clock) Village(DyingInSightRules rules, ulong seed = 7) =>
        ScenarioRunner.Create(seed, needsRules: ScenarioRunner.DefaultNeedsRules with { DyingInSight = rules });

    /// <summary>Um crescido fora de casa, na célula da banca de comida, com alguém à beira da morte ao lado.</summary>
    private static (WorldState World, Npc Passer, Npc Dying) AtTheStall(DyingInSightRules rules)
    {
        var (world, _) = Village(rules);
        long now = world.CurrentDate.TotalHours;
        var stall = world.Workplaces.First(w => w.LocationType.Id == 1).Location;
        var grown = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20 && n.Household is { } h && world.FindHousehold(h)!.Location != stall).Take(2).ToList();
        foreach (var n in grown) n.MoveTo(stall, now);
        grown[1].SetHealth(AliveNpcIndex.EndangeredHealth);
        return (world, grown[0], grown[1]);
    }

    [Theory]
    [InlineData(ActionType.Work)]
    [InlineData(ActionType.Buy)]
    [InlineData(ActionType.Eat)] // também a sopa na cozinha do celeiro (#191)
    public void Whoever_came_to_work_buy_or_eat_goes_on_beside_the_dying(ActionType errand)
    {
        var (world, passer, _) = AtTheStall(DyingInSightRules.Default);
        Assert.Equal(errand, BehaviorDecisionSystem.ApplyPerceptionWithin(world, passer, errand, 1));
        Assert.Equal(errand, BehaviorDecisionSystem.ApplyPerceptionWithin(world, passer, errand, 60)); // quem enxerga longe também

        var (before, flees, _) = AtTheStall(DyingInSightRules.Legacy);
        Assert.Equal(ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(before, flees, errand, 1));
    }

    [Theory]
    [InlineData(ActionType.Idle)]
    [InlineData(ActionType.Socialize)]
    [InlineData(ActionType.Sleep)] // a cama é em casa: vai para lá
    public void Whoever_has_nothing_to_do_there_keeps_away_from_the_dying(ActionType leisure)
    {
        var (world, passer, dying) = AtTheStall(DyingInSightRules.Default);
        Assert.Equal(ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(world, passer, leisure, 1));
        dying.SetHealth(80);
        Assert.Equal(leisure, BehaviorDecisionSystem.ApplyPerceptionWithin(world, passer, leisure, 1));
    }

    [Fact]
    public void Nobody_is_driven_out_of_their_own_home_by_the_dying_who_lives_there()
    {
        foreach (var rules in new[] { DyingInSightRules.Default, DyingInSightRules.Legacy })
        {
            var (world, _) = Village(rules);
            var home = world.Households.First(h => !h.IsHomeless && h.Members.Count(m => world.FindNpc(m)!.IsAlive) >= 2);
            var kin = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive).Take(2).ToList();
            foreach (var n in kin) n.MoveTo(home.Location, world.CurrentDate.TotalHours);
            kin[1].SetHealth(0);
            foreach (var action in new[] { ActionType.Idle, ActionType.Sleep, ActionType.Socialize })
                Assert.Equal(rules.NobodyFleesHome ? action : ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(world, kin[0], action, 1));
        }
    }

    /// <summary>A prova da issue: alguém à beira da morte passa o mês na célula da banca, e as casas seguem se abastecendo. Com a fuga de antes, a
    /// mesma vila come o que tinha guardado e passa fome.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_someone_dying_at_the_stall_all_month_the_homes_stay_supplied()
    {
        var (now, before) = (Month(DyingInSightRules.Default), Month(DyingInSightRules.Legacy));
        Assert.True(now.Starving == 0, $"horas de fome crítica: {now.Starving} (antes {before.Starving})");
        Assert.True(now.Worked > 2 * before.Worked, $"horas de trabalho na roça: {now.Worked} contra {before.Worked}");
        Assert.True(before.Starving > 100, $"o controle tem de passar fome: {before.Starving}");
    }

    private static (long Starving, long Worked) Month(DyingInSightRules rules)
    {
        var (world, clock) = Village(rules, 18);
        clock.Run(world, 60 * 24); // a vila assenta
        var stall = world.Workplaces.First(w => w.LocationType.Id == 1);
        var dying = world.Npcs.Where(n => n.IsAlive && n.Employer is null).OrderByDescending(n => n.AgeYears(world.CurrentDate)).First();
        long starving = 0, worked = 0;
        for (int h = 0; h < 45 * 24; h++)
        {
            long tick = world.CurrentDate.TotalHours;
            dying.MoveTo(stall.Location, tick);
            dying.SetHealth(1);
            dying.SetHunger(100, tick);
            dying.SetThirst(100, tick);
            clock.Run(world, 1);
            tick = world.CurrentDate.TotalHours;
            foreach (var n in world.AliveNpcIndex.Alive)
            {
                if (n.HungerAt(tick) <= 5) starving++;
                if (n.CurrentAction == ActionType.Work && n.CurrentLocation == stall.Location) worked++;
            }
        }
        return (starving, worked);
    }
}
