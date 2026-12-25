using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Population.Trades;

/// <summary>#96 com #955: o que a vida propõe ao personagem de um jogador conta o ofício nascido como o de um morador.</summary>
public sealed class TradeOffersTests
{
    private const int Born = 1_000_001, BornSkill = 1_000_002, Farm = 1;

    private static (WorldState World, int From) Create(string activity, int days)
    {
        var (world, clock) = ScenarioRunner.Create(5, initialPopulation: 40);
        clock.Run(world, days * 24);
        world.UseTrades(null, new());
        int from = world.EconomyCatalog.LocationTypeByProfession.Where(p => p.Value == Farm).Min(p => p.Key);
        var trade = new EmergentTrade { Key = EmergentTrade.ActivityKey(activity), ProfessionId = Born, SkillId = BornSkill, Activity = activity };
        world.TradesToWrite().Trades.Add(trade);
        world.AddTrade(trade, new(Born, BornSkill), new(BornSkill));
        return (world, from);
    }

    private static Npc Drive(Npc npc)
    {
        npc.MarkPlayerCharacter("alan");
        Assert.True(npc.Incarnate("alan").IsSuccess);
        return npc;
    }

    [Fact]
    public void The_player_who_took_up_fishing_is_offered_the_job_by_the_trade_that_has_a_wage()
    {
        var (world, from) = Create(TradeActivity.Fishing, days: 5);
        var farm = world.Workplaces.First(w => w.LocationType.Id == Farm && w.Employees.Count > 2);
        var me = farm.Employees.Select(id => world.FindNpc(id)!).First(n => world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult
            && world.PopulationRules.IsTradeAge(n.AgeYears(world.CurrentDate)) && farm.Owner != n.Id);
        me.ChangeTrade(new ProfessionType(from), 0);
        farm.Fire(me.Id);
        me.Fire();
        me.ChangeTrade(new ProfessionType(Born), 0);
        farm.CreditTreasury(new Money(1_000_000));
        Drive(me);

        new EmploymentSystem().Tick(world, new(world, world.Rng, world.Scheduler));

        var offer = Assert.Single(world.LifeOffers!.Open, o => o.To == me.Id.Value && o.Kind == LifeOfferActs.Job);
        Assert.Equal(from.ToString(System.Globalization.CultureInfo.InvariantCulture), offer.Place);
        Assert.Equal(world.EconomyRules.WageByProfession[from], offer.Amount);
        Assert.True(offer.Amount > 0);
    }

    [Fact]
    public void A_building_site_calls_the_player_by_what_the_craft_earns()
    {
        var (world, _) = Create(TradeActivity.SiteWork, days: 35);
        double cap = world.SkillsFor(ScenarioRunner.DefaultSkillsRules).Cap;
        int called = 0; // passados os 30 dias em que quem mudou de emprego não larga o novo
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => n.Employer is not null).ToList())
        {
            var home = npc.Household is { } h && world.FindHousehold(h) is { } house ? house.Location : npc.CurrentLocation;
            double needed = SiteWork.WageDayOf(world, npc) * SiteWork.MarginFor(world, npc);
            var site = new WorkSite(null, null, null, new BuildWork
            {
                Id = 9_000,
                City = npc.City.Value,
                X = home.X,
                Y = home.Y,
                Household = BuildWork.CityPays,
                OfferPm = (int)(needed * 0.95 * 1000 / PavingDecision.DayWage(world))
            });
            Assert.False(SiteWork.Tempts(world, npc, site)); // sem o ofício, a obra paga menos que o emprego
            npc.GainSkill(new(BornSkill), cap, cap);
            if (SiteWork.Evaluate(world, npc, site).Value < world.StreetRules.SiteJoinMin) continue; // a dona da oficina, quem trocou há pouco
            Assert.True(SiteWork.Tempts(world, npc, site));
            LifeOfferActs.AskSite(world, Drive(npc), site);
            var offer = Assert.Single(world.LifeOffers!.Open, o => o.To == npc.Id.Value && o.Kind == LifeOfferActs.Site);
            Assert.InRange(offer.Amount, (long)(needed * 0.95 * 1.45) - 1, (long)(needed * 0.95 * 1.55) + 1); // metade a mais, com a habilidade no teto
            called++;
        }
        Assert.True(called > 0);
    }
}
