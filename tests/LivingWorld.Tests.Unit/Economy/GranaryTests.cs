using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#167: quem guarda o celeiro decide guardar ou vender o que passa da próxima colheita.</summary>
public sealed class GranaryTests
{
    private const int DayHours = 24, DecisionDay = 11 * 30;
    private static readonly GranaryRules Rules = new();
    private static readonly AgricultureRules Ag = AgricultureRules.Default with { Granary = Rules };
    private static readonly ResourceType Food = new(1);

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static double Keep(GranaryRules rules, double prudence, params int[] harvests) => Granary.YearsWorthKeeping(Ag, rules, harvests, prudence);

    [Fact]
    public void Remembered_bad_years_make_the_owner_keep_more()
    {
        Assert.Equal(0, Keep(Rules, 1, 2600, 2700, 2500));
        Assert.True(Keep(Rules, 1, 1500, 700, 1500, 800) > Keep(Rules, 1, 1500, 1500, 1500, 1500));
    }

    [Fact]
    public void A_careful_owner_keeps_more_and_a_costly_barn_keeps_less()
    {
        int[] mixed = [1500, 1000, 1700, 1200];
        Assert.True(Keep(Rules, 1.2, mixed) > Keep(Rules, 0.8, mixed));
        Assert.True(Keep(Rules with { CarryCostPerYear = 0.6 }, 1, mixed) < Keep(Rules with { CarryCostPerYear = 0.05 }, 1, mixed));
        Assert.True(Granary.YearsWorthKeeping(Ag with { BarnLossPerYear = 0.5 }, Rules, mixed, 1) < Keep(Rules, 1, mixed));
        Assert.InRange(Keep(Rules with { MaxKeepYears = 0.25 }, 1.2, 200, 200), 0, 0.25);
    }

    private static WorldState AtDecision(AgricultureRules rules, long barn, long coins)
    {
        var world = ScenarioRunner.Create(7, initialPopulation: 40, agricultureRules: rules).World;
        world.CurrentDate = world.CurrentDate.AddHours(DecisionDay * DayHours);
        var field = world.CropBatches.Single();
        field.TakeBarn(field.Barn);
        field.StoreBarn(barn);
        foreach (var home in world.Households)
            if (home.Stock.GetValueOrDefault(Food) is > 0 and var had) home.Withdraw(Food, had);
        foreach (var npc in world.Npcs) { npc.TryDebitWallet(npc.Wallet); npc.CreditWallet(new Money(coins)); }
        return world;
    }

    private static long Money(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);

    private static void Day(WorldState world, Sink sink) => new WorldClock([new CropSystem()], sink: sink).Run(world, DayHours);

    [Fact]
    public void The_surplus_goes_first_to_homes_with_coin_and_the_coin_is_conserved()
    {
        var world = AtDecision(Ag, barn: 60_000, coins: 5_000);
        var farm = world.Workplaces.Single(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId);
        long before = Money(world), till = farm.Treasury.Amount;
        var sink = new Sink();
        Day(world, sink);

        var sale = Assert.Single(sink.Events, e => e.Kind == WorldEventKind.GranarySale).Payload.Split('|').Select(long.Parse).ToArray();
        long homes = world.Households.Sum(h => h.Stock.GetValueOrDefault(Food));
        Assert.True(sale[3] > 0);
        Assert.Equal(sale[3], homes);
        Assert.Equal(before, Money(world));
        Assert.True(farm.Treasury.Amount > till);
        Assert.All(world.Households.Where(h => h.Members.Count > 0), h => Assert.True(h.Stock.GetValueOrDefault(Food) <= h.Members.Count * Rules.HomeStoreDays));
        // celeiro + casas + o que saiu (ração, ratos, venda) = o que havia
        long lost = sink.Events.Where(e => e.Kind == WorldEventKind.ResourceLost).Sum(e => long.Parse(e.Payload.Split('|')[2]));
        Assert.Equal(60_000, world.CropBatches.Single().Barn + homes + lost + farm.Stock.GetValueOrDefault(Food) - ShopStart(world));
    }

    /// <summary>#1338: a moeda de quem um jogador conduz só sai por ordem dele, e a do preso não compra nada na vila.</summary>
    [Theory]
    [InlineData("conduzido")]
    [InlineData("preso")]
    public void The_coin_of_a_conducted_or_jailed_person_does_not_buy_the_grain(string why)
    {
        var world = AtDecision(Ag, barn: 60_000, coins: 0);
        var free = new HashSet<long>();
        foreach (var home in world.Households.Where(h => !h.IsEmpty))
        {
            var adults = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.AgeYears(world.CurrentDate) >= 18).ToList();
            foreach (var npc in adults) npc.CreditWallet(new Money(5_000));
            if (home.Id.Value % 2 == 0) { free.Add(home.Id.Value); continue; }
            foreach (var npc in adults)
                if (why == "conduzido") Assert.True(npc.Incarnate($"p{npc.Id.Value}").IsSuccess);
                else LivingWorld.Simulation.Crime.CourtCustody.Put(world, npc, LivingWorld.Simulation.Crime.CustodyKind.Sentence, -1, npc.CurrentLocation, null, world.CurrentDate.TotalHours);
        }

        var sink = new Sink();
        Day(world, sink);
        Assert.Single(sink.Events, e => e.Kind == WorldEventKind.GranarySale);
        Assert.Contains(world.Households, h => free.Contains(h.Id.Value) && h.Stock.GetValueOrDefault(Food) > 0);
        Assert.All(world.Households.Where(h => !h.IsEmpty && !free.Contains(h.Id.Value)), h =>
        {
            Assert.Equal(0, h.Stock.GetValueOrDefault(Food));
            Assert.All(h.Members, m => Assert.True(world.FindNpc(m)!.Wallet.Amount is 0 or 5_000));
        });
    }

    /// <summary>#1338: a tulha cheia de uma casa não mata a fome das outras: o que elas ainda comem do celeiro até a ceifa, na loja ou na cozinha da carestia (#191), não se vende.</summary>
    [Fact]
    public void One_full_home_does_not_let_the_barn_sell_what_the_others_eat()
    {
        long Kept(long hoard)
        {
            var world = AtDecision(Ag, barn: 60_000, coins: 0);
            if (hoard > 0) world.Households.First(h => h.Members.Count > 0).Deposit(Food, hoard);
            var sink = new Sink();
            Day(world, sink);
            Assert.Single(sink.Events, e => e.Kind == WorldEventKind.GranarySale);
            return world.CropBatches.Single().Barn;
        }

        long none = Kept(0), rich = Kept(200_000);
        Assert.InRange(rich, none * 3 / 4, none); // só o que a casa rica comeria sai da conta
    }

    private static long ShopStart(WorldState world) => ScenarioRunner.Create(7, initialPopulation: 40, agricultureRules: Ag).World.Workplaces
        .Single(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId).Stock.GetValueOrDefault(Food);

    [Fact]
    public void Homes_without_spare_coin_buy_nothing_and_a_short_barn_sells_nothing()
    {
        var poor = AtDecision(Ag, barn: 60_000, coins: 0);
        var shortBarn = AtDecision(Ag, barn: 4_000, coins: 5_000);
        var sink = new Sink();
        Day(poor, sink);
        Assert.Equal("0", Assert.Single(sink.Events, e => e.Kind == WorldEventKind.GranarySale).Payload.Split('|')[3]);

        var quiet = new Sink();
        Day(shortBarn, quiet);
        Assert.DoesNotContain(quiet.Events, e => e.Kind == WorldEventKind.GranarySale);
    }

    [Fact]
    public void The_place_remembers_the_last_harvests_and_the_memory_survives_a_reload()
    {
        var rules = Ag with { Granary = Rules with { MemoryYears = 2 } };
        var world = AtDecision(rules, barn: 30_000, coins: 0);
        var field = world.CropBatches.Single();
        foreach (int milli in new[] { 900, 1100, 1300 }) field.RememberHarvest(milli, 2);
        Assert.Equal([1100, 1300], field.HarvestMemory);

        Day(world, new Sink());
        Assert.Equal(2, field.HarvestMemory!.Count);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(field.HarvestMemory, back.CropBatches.Single().HarvestMemory);
        Assert.Equal(rules.Granary!.MemoryYears, back.AgricultureRules.Granary!.MemoryYears);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    [Fact]
    public void Without_the_rule_the_barn_keeps_everything_and_leaves_no_trace()
    {
        var world = AtDecision(AgricultureRules.Default, barn: 60_000, coins: 5_000);
        var sink = new Sink();
        Day(world, sink);

        Assert.True(world.CropBatches.Single().Barn > 58_000);
        Assert.DoesNotContain(sink.Events, e => e.Kind == WorldEventKind.GranarySale);
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Granary\":", json);
        Assert.DoesNotContain("HarvestMemory", json);
    }

    // ---------- bloco do cenário

    private static Result<(WorldState World, WorldClock Clock)> Load(string? block, bool cropYear = true)
    {
        var payload = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(DefaultPeriodSeeder.PresetIds[0]))!.AsObject();
        payload.Remove("Granary");
        if (block is not null) payload["Granary"] = JsonNode.Parse(block);
        if (!cropYear) payload["CropYear"] = JsonNode.Parse("""{"Enabled":false}""");
        return ScenarioLoaderV2.LoadWorld(payload.ToJsonString());
    }

    [Fact]
    public void The_block_turns_the_decision_on_and_its_absence_leaves_it_off()
    {
        Assert.Null(Load(null).Value.World.AgricultureRules.Granary);
        Assert.Null(Load("""{"Enabled":false}""").Value.World.AgricultureRules.Granary);
        var on = Load("""{"Enabled":true,"MemoryYears":5}""").Value.World.AgricultureRules.Granary!;
        Assert.Equal((5, Rules.CarryCostPerYear), (on.MemoryYears, on.CarryCostPerYear));
    }

    [Theory]
    [InlineData("""{"MemoryYears":5}""", "Granary.Enabled")]
    [InlineData("""{"Enabled":true,"Memoria":5}""", "Memoria")]
    [InlineData("""{"Enabled":true,"MemoryYears":0}""", "Granary.MemoryYears")]
    [InlineData("""{"Enabled":true,"CarryCostPerYear":1}""", "Granary.CarryCostPerYear")]
    [InlineData("""{"Enabled":true,"Folklore":[-1]}""", "Granary.Folklore")]
    [InlineData("""{"Enabled":true,"HomeStoreDays":"muito"}""", "Granary.HomeStoreDays")]
    public void A_bad_block_is_refused_with_the_name_of_the_field(string block, string field)
    {
        var loaded = Load(block);
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void The_decision_needs_the_crop_year()
    {
        var loaded = Load("""{"Enabled":true}""", cropYear: false);
        Assert.False(loaded.IsSuccess);
        Assert.Contains("Granary.Enabled", loaded.Error);
    }

    [Fact]
    public void The_rule_comes_back_from_the_saved_world_value_by_value_in_a_short_list()
    {
        var rules = new GranaryRules { CarryCostPerYear = 0.21, MemoryYears = 7, Folklore = [900, 400], PrudenceSpan = 0.3, MaxKeepYears = 1.5, HomeStoreDays = 12, HomeCushionDays = 34 };
        string json = System.Text.Json.JsonSerializer.Serialize(AgricultureRules.Default with { Granary = rules }, WorldSnapshot.PersistedJson);

        Assert.Contains("\"Granary\":[0.21,7,0.3,1.5,12,34,900,400]", json);
        var back = System.Text.Json.JsonSerializer.Deserialize<AgricultureRules>(json, WorldSnapshot.PersistedJson)!.Granary!;
        Assert.Equal(rules.Folklore, back.Folklore);
        Assert.Equal(rules, back with { Folklore = rules.Folklore });
    }
}
