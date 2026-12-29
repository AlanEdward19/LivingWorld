using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#176: a pescaria como ida de verdade na hora livre e o peixe como comida própria: horas registradas, estrago e valor dele.</summary>
public class FishingOutingTests
{
    private static readonly InventionRules On = new CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules);
    private static readonly ResourceType Fish = new(On.Cargo!.FishResourceId);

    private static (WorldState World, WorldClock Clock, TickContext Ctx) NewWorld(ulong seed = 1)
    {
        var (world, clock) = ScenarioRunner.Create(seed, inventionRules: On);
        return (world, clock, new TickContext(world, world.Rng, world.Scheduler));
    }

    private static Household ByTheWater(WorldState world) => world.Households.OrderBy(h => h.Id.Value)
        .First(h => Fishing.WaterCellsNear(world.Map, h.Location, world.InventionRules!.WaterObservationRadius) > 0
            && Fishing.Freest(world, h, world.InventionRules) is not null);

    private sealed record Days(long AtWater, long Recorded, long FreeElsewhere, long Produced, long InWorld, long Eaten);

    /// <summary>Vinte dias de quem pesca pela casa (ou de quem pescaria, sem a peça): horas à beira d'água, horas registradas e horas à toa.</summary>
    private static Days Live(bool craft)
    {
        var (world, clock, ctx) = NewWorld();
        var home = ByTheWater(world);
        var npc = Fishing.Freest(world, home, world.InventionRules!)!;
        home.Withdraw(new ResourceType(1), home.Stock.GetValueOrDefault(new ResourceType(1)) - (3L * home.Members.Count));
        if (craft) InventionWorldTests.GiveCraft(world, npc);
        Fishing.Month(world, ctx);
        long water = 0, idle = 0;
        for (int hour = 0; hour < 20 * world.Calendar.HoursPerDay; hour++)
        {
            clock.Tick(world);
            if (FishingOuting.AtShore(world, npc)) water++;
            else if (npc.CurrentAction is ActionType.Idle or ActionType.Socialize) idle++;
        }
        int i = world.Invention!.FisherIndex(npc.Id.Value);
        long inWorld = world.Households.Sum(h => h.Stock.GetValueOrDefault(Fish)) + world.Invention.CarriedTotal(Fish.Id) + world.Invention.GroundTotal(Fish.Id);
        return new Days(water, i < 0 ? 0 : world.Invention.Fishers![i].HoursEver, idle, world.ResourceProduced.GetValueOrDefault(Fish),
            inWorld + world.InventionTally.FishSpoiled, world.ResourceConsumed.GetValueOrDefault(Fish));
    }

    [Fact]
    public void Fishing_takes_hours_out_of_the_free_time_and_they_are_recorded_on_the_person()
    {
        var with = Live(craft: true);
        var without = Live(craft: false);
        Assert.Equal(0, without.Recorded + without.AtWater + without.Produced);
        Assert.True(with.Recorded > 0 && Math.Abs(with.Recorded - with.AtWater) <= 20, $"registradas {with.Recorded} h, à beira d'água {with.AtWater} h");
        Assert.True(with.FreeElsewhere < without.FreeElsewhere, $"à toa ou conversando: pescando {with.FreeElsewhere} h, sem pescar {without.FreeElsewhere} h");
        Assert.True(with.Produced > 0 && with.Eaten > 0, $"{with}");
        Assert.Equal(with.Produced, with.InWorld + with.Eaten);
    }

    /// <summary>#96: com ofícios emergentes ligados, as horas da pescaria são a prática de quem pesca.</summary>
    [Fact]
    public void The_hours_at_the_water_are_the_practice_a_trade_is_born_from()
    {
        long Hours(bool craft)
        {
            var (world, clock, ctx) = NewWorld();
            world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
            var home = ByTheWater(world);
            var npc = Fishing.Freest(world, home, world.InventionRules!)!;
            home.Withdraw(new ResourceType(1), home.Stock.GetValueOrDefault(new ResourceType(1)) - (3L * home.Members.Count));
            if (craft) InventionWorldTests.GiveCraft(world, npc);
            Fishing.Month(world, ctx);
            clock.Run(world, 10 * world.Calendar.HoursPerDay);
            int i = world.Invention!.FisherIndex(npc.Id.Value);
            long noted = world.TradeBook?.FindPractice(npc.Id.Value, "activity:Fishing")?.Hours ?? 0;
            if (i >= 0) // as da margem e, uma vez por dia, a ida e a volta
            {
                double walk = 2.0 * LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, npc, home.Location, new CellCoord(world.Invention.Fishers![i].X, world.Invention.Fishers[i].Y), 1.0, sheltered: true) / LivingWorld.Domain.Shared.WorldMillis.PerHour;
                Assert.InRange(noted, 1, world.Invention.Fishers[i].HoursEver + (10 * Math.Round(walk)));
            }
            return noted;
        }

        Assert.True(Hours(craft: true) > 0);
        Assert.Equal(0, Hours(craft: false));
    }

    /// <summary>#96: a tarde inteira na água conta como prática também no dia em que nada mordeu; sem peixe nenhum na água, ninguém vive dela.</summary>
    [Theory]
    [InlineData(200, true)]
    [InlineData(0, false)]
    public void An_afternoon_that_catches_nothing_is_still_practice_unless_the_water_is_empty(int fishKgPerCell, bool counts)
    {
        var (world, clock, ctx) = NewWorld();
        world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
        world.UseInvention(world.InventionRules! with { FishGramsPerHour = 1, FishKgPerWaterCell = fishKgPerCell }); // quase nunca dá uma ração inteira
        var home = ByTheWater(world);
        var npc = Fishing.Freest(world, home, world.InventionRules!)!;
        home.Withdraw(new ResourceType(1), home.Stock.GetValueOrDefault(new ResourceType(1)) - (3L * home.Members.Count));
        InventionWorldTests.GiveCraft(world, npc);
        Fishing.Month(world, ctx);
        clock.Run(world, 10 * world.Calendar.HoursPerDay);

        long atWater = world.Invention!.Fishers![world.Invention.FisherIndex(npc.Id.Value)].HoursEver;
        long noted = world.TradeBook?.FindPractice(npc.Id.Value, "activity:Fishing")?.Hours ?? 0;
        Assert.True(atWater > 0);
        Assert.Equal(0, world.ResourceProduced.GetValueOrDefault(Fish));
        if (counts) Assert.True(noted >= atWater, $"pescou {atWater} h, contaram {noted} h");
        else Assert.Equal(0, noted);
    }

    /// <summary>#96: andar até a água entra na jornada do mês, mas não ensina a pescar.</summary>
    [Fact]
    public void The_walk_counts_as_time_of_the_trade_and_teaches_nothing()
    {
        (int Hours, double Skill) After(long around)
        {
            var (world, _, _) = NewWorld();
            world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
            var book = world.TradesToWrite();
            book.Trades.Add(new LivingWorld.Domain.Population.Trades.EmergentTrade { ProfessionId = 900, SkillId = 900, Activity = "Fishing" });
            var npc = world.Npcs.OrderBy(n => n.Id.Value).First();
            LivingWorld.Simulation.Population.Trades.TradeWork.Note(world, npc, "Fishing", 5, around);
            return (book.FindPractice(npc.Id.Value, "activity:Fishing")!.Hours, npc.Skills.Get(new LivingWorld.Domain.Population.Skills.SkillType(900)));
        }

        var (still, walked) = (After(0), After(3));
        Assert.Equal((5, 8), (still.Hours, walked.Hours));
        Assert.True(still.Skill > 0);
        Assert.Equal(still.Skill, walked.Skill);
    }

    /// <summary>#96: entre dois da casa com o mesmo tempo livre vai à água quem já pesca; sem prática nenhuma, o de menor número, como sempre.</summary>
    [Fact]
    public void Between_two_as_free_the_one_who_already_fishes_goes()
    {
        var (world, _, _) = NewWorld();
        world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
        var home = world.Households.OrderBy(h => h.Id.Value).First(h => Adults(world, h).Count >= 2);
        var adults = Adults(world, home);
        foreach (var a in adults) if (a.Employer is { } e) { world.FindWorkplace(e)!.Fire(a.Id); a.Fire(); }
        Assert.Equal(adults[0].Id, Fishing.Freest(world, home, world.InventionRules!, practiced: true)!.Id);
        world.TradesToWrite().Practice(adults[1].Id.Value, "activity:Fishing").Months = 3;
        Assert.Equal(adults[1].Id, Fishing.Freest(world, home, world.InventionRules!, practiced: true)!.Id);
        Assert.Equal(adults[0].Id, Fishing.Freest(world, home, world.InventionRules!)!.Id);
    }

    private static List<Npc> Adults(WorldState world, Household home) => home.Members.OrderBy(m => m.Value).Select(m => world.FindNpc(m)!)
        .Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= world.InventionRules!.MinInventorAgeYears).ToList();

    [Fact]
    public void Fish_spoils_day_by_day_at_its_own_rate_while_the_grain_stays()
    {
        var (world, _, _) = NewWorld();
        var home = world.Households.OrderBy(h => h.Id.Value).First();
        foreach (var npc in world.Npcs) npc.TryDebitWallet(npc.Wallet); // ninguém compra: só o estrago
        home.Deposit(Fish, 1000);
        long grain = home.Stock.GetValueOrDefault(new ResourceType(1));
        FishingOuting.Day(world, new TickContext(world, world.Rng, world.Scheduler));
        double kept = 1 - (On.Cargo!.FishSpoilagePmPerDay / 1000.0);
        Assert.InRange(home.Stock.GetValueOrDefault(Fish), (1000 * kept) - 1, (1000 * kept) + 1);
        Assert.Equal(grain, home.Stock.GetValueOrDefault(new ResourceType(1)));
    }

    [Fact]
    public void Fish_the_house_does_not_eat_is_sold_to_neighbours_at_its_own_price()
    {
        var (world, _, _) = NewWorld();
        var home = world.Households.OrderBy(h => h.Id.Value).First();
        long coins = world.Npcs.Sum(n => n.Wallet.Amount), before = home.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount);
        home.Deposit(Fish, home.Members.Count + 6);
        long price = FishingOuting.PriceIn(world, home.City);
        FishingOuting.Day(world, new TickContext(world, world.Rng, world.Scheduler));
        long sold = world.InventionTally.FishSold;
        Assert.True(sold > 0);
        Assert.Equal(before + (sold * price), home.Members.Sum(m => world.FindNpc(m)!.Wallet.Amount));
        Assert.Equal(coins, world.Npcs.Sum(n => n.Wallet.Amount));
        Assert.NotEqual(LivingWorld.Simulation.Crime.Theft.PriceOf(world, home.City, Fish.Id), price);
    }

    /// <summary>#1088: o peixe do vizinho não sai da carteira de quem um jogador conduz: vira oferta, e só o sim paga.</summary>
    [Fact]
    public void Fish_for_a_driven_neighbour_is_an_offer_and_only_the_yes_pays()
    {
        var (world, _, ctx) = NewWorld();
        world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.Default);
        var home = world.Households.OrderBy(h => h.Id.Value).First();
        var others = world.Npcs.Where(n => n.IsAlive && n.Household is { } h && h != home.Id).ToList();
        foreach (var other in others)
        {
            other.CreditWallet(new LivingWorld.Domain.Shared.Money(500)); // todos podem pagar: só a condução muda a cena
            Assert.True(other.Incarnate($"jogador-{other.Id.Value}").IsSuccess);
        }
        var before = others.ToDictionary(n => n.Id, n => n.Wallet.Amount);
        home.Deposit(Fish, home.Members.Count + 6);
        FishingOuting.Day(world, ctx);
        Assert.All(others, n => Assert.Equal(before[n.Id], n.Wallet.Amount));
        var buyer = others.First(n => LivingWorld.Simulation.Players.LifeOffers.For(world, n).Any(o => o.Kind == "fish"));
        var asked = LivingWorld.Simulation.Players.LifeOffers.For(world, buyer).Single(o => o.Kind == "fish");
        long eaten = world.FindHousehold(buyer.Household!.Value)!.Stock.GetValueOrDefault(Fish);
        Assert.True(LivingWorld.Simulation.Players.LifeOffers.Answer(world, ctx, buyer, asked.Id, "accept").IsSuccess);
        Assert.True(buyer.Wallet.Amount < before[buyer.Id]);
        Assert.True(world.FindHousehold(buyer.Household!.Value)!.Stock.GetValueOrDefault(Fish) > eaten);
    }

    [Fact]
    public void Fish_price_rises_when_the_water_empties()
    {
        var (world, _, _) = NewWorld();
        var home = ByTheWater(world);
        foreach (var w in world.Workplaces) if (w.Prices.ContainsKey(new ResourceType(1))) w.SetPrice(new ResourceType(1), 10);
        long full = FishingOuting.PriceIn(world, home.City);
        world.Invention!.Fish[0] = world.Invention.Fish[0] with { Grams = 0 };
        Assert.True(FishingOuting.PriceIn(world, home.City) > full);
    }

    [Fact]
    public void Fish_is_eaten_before_the_grain()
    {
        var (world, _, _) = NewWorld();
        var home = world.Households.OrderBy(h => h.Id.Value).First();
        Assert.Equal(1, FoodResolver.ResolveMeal(world, home).Id);
        home.Deposit(Fish, 1);
        Assert.Equal(Fish, FoodResolver.ResolveMeal(world, home));
        Assert.Equal(home.Stock.GetValueOrDefault(new ResourceType(1)) + 1, world.EconomyRules.FoodIn(home.Stock));
    }

    [Fact]
    public void World_without_the_rule_has_only_one_food()
    {
        var (world, _) = ScenarioRunner.Create(1);
        Assert.Equal(0, world.EconomyRules.FreshFoodResourceId);
        Assert.DoesNotContain("FreshFoodResourceId", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
    }
}
