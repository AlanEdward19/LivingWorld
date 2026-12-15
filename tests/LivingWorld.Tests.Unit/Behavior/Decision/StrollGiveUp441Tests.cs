using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior.Decision;

/// <summary>#441 (AD-350): na vila de código (sem catálogo <c>Social</c>) quem sai para o passeio curto (#242) para numa célula qualquer; a desistência de quem não vê ninguém (#378, #398) só olhava
/// o largo, o mercado e a casa do conhecido, e a pessoa ficava lá sozinha até o bloco de 6 h virar. Agora o destino da saída que a trouxe (o intento <c>Socialize</c> "x,y") também é sair para ver
/// gente, como no sandbox (#297, AD-327). Controle: <c>LW_AD192=nowentout</c> (<c>StreetRules.SightAtOutingDestination</c> desligado), o de antes.</summary>
public class StrollGiveUp441Tests
{
    private static readonly Personality Neutral = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    internal static CityLayoutRules? Layout(bool wentOut) =>
        wentOut ? null : CityLayoutRules.Default with { Streets = CityLayoutRules.Default.Streets with { SightAtOutingDestination = false } };

    /// <summary>Ela, adulta, chega ao fim do passeio curto (5 células a leste de casa, longe do largo, do mercado e de conhecidos), sem ninguém ao alcance, e olha em volta com
    /// <paramref name="minutes"/> minutos entre as olhadas.</summary>
    private static (WorldState World, Npc Her, CellCoord Home) Strolled(bool wentOut, int minutes)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0, cityLayout: Layout(wentOut)).World;
        world.CurrentDate = world.CurrentDate.AddHours((15 - world.CurrentDate.Hour + 24) % 24);
        var city = world.ActiveCities().First();
        var home = new CellCoord(city.Location.X, city.Location.Y + 6);
        var npc = new Npc(new NpcId(1), "p1 Galmor", Sex.Female, world.CurrentDate.AddYears(-30), ScenarioRunner.DefaultCulture, home,
            motherId: null, fatherId: null, household: null, health: 100, personality: Neutral, profession: ProfessionType.None, currentLocation: home, city: city.Id);
        world.AddNpc(npc);
        var house = new Household(new HouseholdId(1), home, npc.Id, [npc.Id], city: city.Id);
        world.AddHousehold(house);
        npc.JoinHousehold(house.Id);
        var stroll = new CellCoord(home.X + 5, home.Y);
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetIntent(ActionType.Socialize, world.CurrentDate.TotalHours, stroll.X.ToString(CultureInfo.InvariantCulture) + "," + stroll.Y.ToString(CultureInfo.InvariantCulture));
        npc.MoveTo(stroll, world.CurrentDate.TotalHours);
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        var markets = MarketIndex.BuildForTick(world);
        Assert.False(SocialOuting.IsGatheringPlace(world, npc, stroll, markets)); // nem largo, nem mercado, nem casa de conhecido
        SocialOuting.Look(world, npc, now, markets);
        SocialOuting.Look(world, npc, now + minutes * 60_000L, markets);
        return (world, npc, home);
    }

    [Fact]
    public void At_the_end_of_the_stroll_with_nobody_in_reach_she_gives_up_after_the_wait_and_heads_home()
    {
        var (early, earlyHer, _) = Strolled(wentOut: true, minutes: 10);
        Assert.False(SocialOuting.GaveUpHere(early, earlyHer)); // ainda espera (aloneGiveUpMin 20)
        var (world, her, home) = Strolled(wentOut: true, minutes: 21);
        Assert.True(SocialOuting.GaveUpHere(world, her));
        Assert.Equal(home, BehaviorDecisionSystem.OutingDestinationOf(world, her, ActionType.Socialize, MarketIndex.BuildForTick(world)));
    }

    [Fact]
    public void Without_the_rule_she_stays_at_the_end_of_the_stroll_as_before()
    {
        var (world, her, _) = Strolled(wentOut: false, minutes: 60);
        Assert.False(SocialOuting.GaveUpHere(world, her));
        Assert.Null(world.Careers?.OutingsSeen);
    }

    internal sealed record Wait(double AloneHours, int LongestAloneHours, double AtDestinationHours, int Adults);

    /// <summary>A vila de código de verdade (100 pessoas), <paramref name="days"/> dias: as horas de adulto no destino do passeio curto (a célula do intento, que não é casa nem lugar de ver gente)
    /// sem ninguém ao alcance, a maior espera seguida de alguém lá sozinho e as horas no destino.</summary>
    internal static Wait Measure(ulong seed, bool wentOut, int days) => Measure(seed, days, Layout(wentOut));

    /// <summary>A mesma medida com outra regra de ruas (#488).</summary>
    internal static Wait Measure(ulong seed, int days, CityLayoutRules? layout)
    {
        var (world, clock) = ScenarioRunner.Create(seed, cityLayout: layout);
        var streak = new Dictionary<long, int>();
        double alone = 0, at = 0;
        int longest = 0;
        for (int h = 0; h < days * world.Calendar.HoursPerDay; h++)
        {
            clock.Run(world, 1);
            var markets = MarketIndex.BuildForTick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                bool there = npc.AgeYears(world.CurrentDate) >= 16 && npc.CurrentAction is not (ActionType.Sleep or ActionType.Work or ActionType.Travel)
                    && npc.CurrentIntent == ActionType.Socialize && npc.IntentTarget == Cell(npc.CurrentLocation)
                    && npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && npc.CurrentLocation != home.Location
                    && !SocialOuting.IsGatheringPlace(world, npc, npc.CurrentLocation, markets);
                bool lonely = there && !SocialInteractions.AnyoneInReach(world, npc);
                if (there) at++;
                if (!lonely) { streak.Remove(npc.Id.Value); continue; }
                alone++;
                int s = streak[npc.Id.Value] = streak.GetValueOrDefault(npc.Id.Value) + 1;
                longest = Math.Max(longest, s);
            }
        }

        return new Wait(alone, longest, at, world.AliveNpcIndex.Alive.Count(n => n.AgeYears(world.CurrentDate) >= 16));
    }

    private static string Cell(CellCoord c) => c.X.ToString(CultureInfo.InvariantCulture) + "," + c.Y.ToString(CultureInfo.InvariantCulture);

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_the_code_village_whoever_finds_nobody_at_the_end_of_the_stroll_gives_up_instead_of_waiting_out_the_block()
    {
        var seeds = new[] { 1UL, 2UL, 3UL };
        var rows = seeds.Select(seed => (Seed: seed, Now: Measure(seed, wentOut: true, days: 10), Before: Measure(seed, wentOut: false, days: 10))).ToList();
        string table = string.Join("; ", rows.Select(r => $"{r.Seed}: sozinho {r.Before.AloneHours:F0} -> {r.Now.AloneHours:F0} h (maior espera {r.Before.LongestAloneHours} -> {r.Now.LongestAloneHours} h), no destino {r.Before.AtDestinationHours:F0} -> {r.Now.AtDestinationHours:F0} h"));
        Assert.True(rows.Any(r => r.Before.LongestAloneHours >= 4), table); // o achado: sem a regra, horas seguidas sozinho no fim do passeio
        foreach (var r in rows)
            Assert.True(r.Now.LongestAloneHours <= 3, table); // chega, olha na hora seguinte e desiste (quem achou companhia e a viu ir embora, no despertar seguinte)
        Assert.True(rows.Sum(r => r.Now.AloneHours) < 0.75 * rows.Sum(r => r.Before.AloneHours), table);
    }
}
