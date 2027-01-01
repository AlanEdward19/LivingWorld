using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1426: o dinheiro que a cidade paga volta: a casa com folga gasta parte dela e a prefeitura ajusta o imposto pela reserva.</summary>
[Trait("Speed", "Slow")]
public sealed class CityBudget1426Tests
{
    private const int Newspaper = 26, Corporation = 25, Hospital = 40;
    private const string Spare = "folga", CityBill = "iptu";

    private sealed class Log : IWorldEventSink
    {
        public readonly List<WorldEvent> Events = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static JsonObject Json()
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(scenarios, "periods", "noite-do-berco.json"))).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!).ToList();
        return JsonNode.Parse(WorldPackMerger.Apply(json, packs).Value!.Json)!.AsObject();
    }

    private static WorldState Town()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Json().ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static TickContext Ctx(WorldState world, IWorldEventSink? log = null) => new(world, world.Rng, world.Scheduler, log);

    private static Workplace Place(WorldState world, int type) => world.Workplaces.Single(w => w.LocationType.Id == type);

    private static City BigCity(WorldState world) => world.FindCity(Place(world, Corporation).City)!;

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);

    /// <summary>A casa de quem trabalha no jornal, com <paramref name="each"/> moedas por morador.</summary>
    private static (Household Home, List<Npc> Members) House(WorldState world, long each)
    {
        var job = world.Careers!.Jobs.First(j => j.Employer == Place(world, Newspaper).Id.Value);
        var home = world.FindHousehold(world.FindNpc(new NpcId(job.Npc))!.Household!.Value)!;
        var members = home.Members.Select(m => world.FindNpc(m)!).ToList();
        foreach (var n in members)
        {
            n.TryDebitWallet(n.Wallet);
            n.CreditWallet(new Money(each));
        }

        return (home, members);
    }

    /// <summary>A conta da folga vence hoje nesta casa; as outras contas não emitem.</summary>
    private static void BillToday(WorldState world, Household home, string bill)
    {
        world.Careers!.Bills.Clear();
        world.Careers.AddBill(new BillState { Household = home.Id.Value, Bill = bill, NextIssueDay = 0 });
    }

    /// <summary>A hora do dia em que as contas andam.</summary>
    private static long BillTime(WorldState world) => CareerWork.CatalogOf(world)!.Rules.BillHour * (long)WorldMillis.PerHour;

    private static void Spend(WorldState world, CityId city, long coins)
    {
        for (int month = 0; month < 12; month++) world.RecordTreasury(city, month * world.Calendar.HoursPerMonth, 0, coins);
    }

    /// <summary>Saiu uma pessoa da redação: quem procura emprego vê a vaga dela, e só ela. Sem o dado, a vaga só abre quando a redação fica vazia; sem caixa para a folha com mais um, não abre.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void A_post_left_in_a_staffed_building_opens_again(bool data, bool rich, bool opens)
    {
        var json = Json();
        if (!data) json["Careers"]!["rules"]!.AsObject().Remove("posts");
        var loaded = ScenarioLoaderV2.LoadWorld(json.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var paper = Place(world, Newspaper);
        long id = paper.Id.Value;
        var staff = world.Careers!.Jobs.Where(j => j.Employer == id).ToList();
        Assert.True(staff.Count > 2);
        var left = world.FindNpc(new NpcId(staff[0].Npc))!;
        Assert.DoesNotContain(CareerWork.Vacancies(world, left), v => v.Employer.Id.Value == id); // cheia
        world.Careers.RemoveJob(left.Id.Value);
        if (!rich) paper.TryDebitTreasury(new Money(paper.Treasury.Amount - 5_000)); // paga três turnos, não a folha de um mês

        var open = CareerWork.Vacancies(world, left).Where(v => v.Employer.Id.Value == id).ToList();
        if (opens) Assert.Equal(1, Assert.Single(open).Free);
        else Assert.Empty(open);
    }

    [Theory]
    [InlineData("redacao", 0)]
    [InlineData("nao-existe", 2)]
    public void The_posts_data_is_checked(string career, int people)
    {
        var json = Json();
        json["Careers"]!["rules"]!["posts"] = new JsonObject { [career] = people };
        var loaded = ScenarioLoaderV2.LoadWorld(json.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains($"Careers.rules.posts.{career}", loaded.Error);
    }

    [Fact]
    public void A_house_with_money_to_spare_spends_part_of_it_in_the_town()
    {
        var world = Town();
        var (home, members) = House(world, 10_000);
        var paper = Place(world, Newspaper);
        foreach (var n in members) HomeLife.Add(world, n, "fun", -60, world.CurrentDate.TotalMilliseconds);
        double fun = HomeLife.Value(world, members[0], "fun", world.CurrentDate.TotalMilliseconds)!.Value;
        BillToday(world, home, Spare);
        long all = Coins(world), till = paper.Treasury.Amount, rich = members.Sum(n => n.Wallet.Amount), due = (long)((rich - 4000L * members.Count) * 0.05);

        CareerWork.TickBills(world, Ctx(world), BillTime(world));

        Assert.True(due > 0);
        Assert.Equal(rich - due, members.Sum(n => n.Wallet.Amount));
        Assert.Equal(till + (long)(due * 0.2), paper.Treasury.Amount);
        Assert.Equal(all, Coins(world));
        Assert.True(HomeLife.Value(world, members[0], "fun", world.CurrentDate.TotalMilliseconds) > fun);
    }

    [Fact]
    public void A_house_without_money_to_spare_spends_nothing()
    {
        var world = Town();
        var (home, members) = House(world, 4000);
        BillToday(world, home, Spare);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        Assert.Equal(4000L * members.Count, members.Sum(n => n.Wallet.Amount));
        Assert.Equal(0, world.Careers!.BillOf(home.Id.Value, Spare)!.Open);
    }

    [Fact]
    public void A_shop_with_nobody_working_sells_nothing()
    {
        var world = Town();
        var (home, _) = House(world, 10_000);
        var paper = Place(world, Newspaper);
        foreach (var job in world.Careers!.Jobs.Where(j => j.Employer == paper.Id.Value).ToList()) world.Careers.RemoveJob(job.Npc);
        BillToday(world, home, Spare);
        long till = paper.Treasury.Amount, all = Coins(world);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        Assert.Equal(till, paper.Treasury.Amount);
        Assert.Equal(all, Coins(world));
    }

    [Fact]
    public void A_short_purse_raises_the_tax_slowly_and_only_idle_money_pays()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var (rules, city) = (catalog.CityBudget!, BigCity(world));
        Spend(world, city.Id, 400_000);
        city.TryDebitTreasury(city.Treasury);
        var (corporation, hospital) = (Place(world, Corporation), Place(world, Hospital));
        hospital.CreditTreasury(new Money(5_000_000)); // o serviço que a cidade paga não paga imposto
        var small = Place(world, 28);
        long all = Coins(world), rich = corporation.Treasury.Amount, clinic = hospital.Treasury.Amount, shop = small.Treasury.Amount;
        var log = new Log();
        long day = rules.FirstDay;
        for (int i = 1; i <= 5; i++, day += rules.EveryDays)
        {
            CityBudget.Tick(world, Ctx(world, log), catalog, day);
            Assert.Equal(i * rules.StepPm, CityBudget.PmOf(world, city));
        }

        Assert.True(corporation.Treasury.Amount < rich);
        Assert.Equal(clinic, hospital.Treasury.Amount);
        Assert.Equal(shop, small.Treasury.Amount); // abaixo do que a regra deixa guardar
        Assert.Equal(all, Coins(world));
        var news = Assert.Single(log.Events, e => e.Kind == WorldEventKind.CityTaxChanged && e.Payload.StartsWith(city.Id.Value.ToString(), StringComparison.Ordinal));
        Assert.EndsWith("|subiu", news.Payload);
    }

    [Fact]
    public void A_full_purse_lowers_the_tax_back_to_nothing()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var (rules, city) = (catalog.CityBudget!, BigCity(world));
        world.Careers!.CityTaxes = [new CityTax { City = city.Id.Value, Pm = rules.StepPm }];
        long rich = Place(world, Corporation).Treasury.Amount;
        CityBudget.Tick(world, Ctx(world), catalog, rules.FirstDay);
        Assert.Equal(0, CityBudget.PmOf(world, city));
        Assert.Equal(rich, Place(world, Corporation).Treasury.Amount);
        Assert.Equal(1, CityBudget.ContractShare(world, catalog, city));
    }

    [Theory]
    [InlineData(100_000, true)]
    [InlineData(5_000, false)]
    public void Only_the_house_with_high_savings_sees_a_dearer_city_bill(long each, bool dearer)
    {
        var world = Town();
        var (home, members) = House(world, each);
        world.Careers!.CityTaxes = [new CityTax { City = home.City.Value, Pm = 1000 }];
        BillToday(world, home, CityBill);
        long before = members.Sum(n => n.Wallet.Amount);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        var state = world.Careers.BillOf(home.Id.Value, CityBill)!;
        long charged = state.Open + state.Paid, usual = CareerWork.CatalogOf(world)!.FindBill(CityBill)!.Fixed;
        Assert.Equal(dearer, charged > usual);
        Assert.True(charged >= usual);
        Assert.True(members.Sum(n => n.Wallet.Amount) <= before);
    }

    [Fact]
    public void A_short_purse_hires_less_from_outside_up_to_the_limit()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var city = BigCity(world);
        world.Careers!.CityTaxes = [new CityTax { City = city.Id.Value, Pm = 1000 }];
        Assert.Equal(1 - catalog.CityBudget!.ContractCut, CityBudget.ContractShare(world, catalog, city), 9);
    }

    [Theory]
    [InlineData("reserveDays", "0")]
    [InlineData("companyPerYear", "1.5")]
    [InlineData("houseBill", "\"aluguel\"")]
    public void A_wrong_budget_is_refused(string key, string value)
    {
        var root = Json();
        var budget = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "hero-trades.json")))!["Careers"]!["cityBudget"]!.DeepClone();
        budget[key] = JsonNode.Parse(value);
        root["Careers"]!["cityBudget"] = budget;
        Assert.Contains("cityBudget", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void A_world_without_the_blocks_keeps_no_tax_state()
    {
        var root = Json();
        root["Careers"]!["cityBudget"] = null;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var catalog = CareerWork.CatalogOf(world)!;
        Assert.Null(catalog.CityBudget);
        CityBudget.Tick(world, Ctx(world), catalog, 112);
        Assert.Null(world.Careers!.CityTaxes);
        Assert.Equal(1, CityBudget.ContractShare(world, catalog, BigCity(world)));
    }
}
