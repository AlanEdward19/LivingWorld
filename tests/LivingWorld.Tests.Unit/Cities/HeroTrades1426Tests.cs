using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1426: nos dois mundos de herói todo ofício tem quem faça e quem pague: a cozinha, a lanchonete, o supermercado, a enfermagem, a segurança pública e a barbearia.</summary>
public sealed class HeroTrades1426Tests
{
    private const int Supermarket = 27, Hospital = 40, Police = 43, Restaurant = 50, Snacks = 62, Barber = 81, Water = 2, Meal = 3;
    private static readonly string Scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
    private static readonly (string Career, int Place, int Workers)[] Trades =
        [("cozinha", Restaurant, 2), ("lanchonete", Snacks, 2), ("supermercado", Supermarket, 2), ("enfermagem", Hospital, 3), ("seguranca-publica", Police, 3), ("beleza", Barber, 1)];

    public static TheoryData<string> Worlds => ["campina-do-poente", "noite-do-berco"];

    private static (WorldState World, WorldClock Clock) Town(string period)
    {
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(Scenarios, "periods", period + ".json"))).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(Scenarios, "packs", id, "pack.json"))).Value!).ToList();
        if (packs.Count > 0) json = WorldPackMerger.Apply(json, packs).Value!.Json;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static Workplace Place(WorldState world, int type) => Assert.Single(world.Workplaces, w => w.LocationType.Id == type);

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_trade_has_a_building_people_and_someone_who_pays(string period)
    {
        var (world, _) = Town(period);
        var careers = world.ObjectCatalog!.Careers!;
        foreach (var (career, type, workers) in Trades)
        {
            var place = Place(world, type);
            Assert.Equal(type, careers.Find(career)!.EmployerType);
            Assert.True(careers.Find(career)!.OnSite, career);
            Assert.Equal(type, world.FindBuilding(place.Building!.Value)!.BuildingTypeId);
            Assert.Equal(workers, world.Careers!.Jobs.Count(j => j.Career == career && j.Employer == place.Id.Value));
            bool paid = careers.PublicServices!.Any(s => s.EmployerType == type) || careers.OutsideSales!.Any(s => s.Career == career)
                || Groceries.RulesOf(world)!.Groceries!.Stores!.Any(s => s.LocationType == type);
            Assert.True(paid, $"{career}: ninguém paga");
        }
    }

    [Theory]
    [MemberData(nameof(Worlds))]
    public void No_trade_of_the_career_list_is_left_without_an_employer(string period)
    {
        var (world, _) = Town(period);
        var missing = world.ObjectCatalog!.Careers!.Careers.Where(c => world.Workplaces.All(w => w.LocationType.Id != c.EmployerType || w.MaxVacancies == 0)).Select(c => c.Id);
        Assert.Empty(missing);
    }

    /// <summary><c>CareerStart.Employer</c> é o índice na lista <c>Workplaces</c>: um local inserido no meio dela põe a enfermeira no restaurante. Cada um começa no lugar do cargo dele, e com a vaga que pediu.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Everyone_starts_at_an_employer_of_their_own_trade(string period)
    {
        var (world, _) = Town(period);
        var start = JsonNode.Parse(File.ReadAllText(Path.Combine(Scenarios, "periods", period + ".json")))!["CareerStart"]!.AsArray();
        Assert.NotEmpty(start);
        foreach (var entry in start)
        {
            string member = (string)entry!["Member"]!, career = (string)entry["Career"]!;
            var npc = world.Npcs.First(n => n.Name == member); // como o carregador: o primeiro com o nome
            var job = Assert.Single(world.Careers!.Jobs, j => j.Npc == npc.Id.Value);
            int type = world.FindWorkplace(new WorkplaceId(job.Employer))!.LocationType.Id;
            Assert.True(job.Career == career && type == world.ObjectCatalog!.Careers!.Find(career)!.EmployerType, $"{member}, {career}: o empregador {entry["Employer"]} é do tipo {type}");
        }
    }

    /// <summary>A lista de compras dos dois mundos é a do catálogo da casa com os lugares deles: o que mudar lá precisa chegar aqui.</summary>
    [Fact]
    public void The_shopping_of_the_hero_worlds_only_adds_to_the_common_one()
    {
        JsonNode Shopping(string catalog) => JsonNode.Parse(File.ReadAllText(Path.Combine(Scenarios, "catalog", catalog + ".json")))!["Shopping"]!;
        var ours = Shopping("hero-trades");
        foreach (var list in new[] { ours["groceries"]!["stores"]!, ours["mealsOut"]!["places"]!, ours["supply"]! })
            foreach (var extra in list.AsArray().Where(i => i!["locationType"]!.GetValue<int>() is Supermarket or Restaurant or Snacks).ToList()) list.AsArray().Remove(extra);
        Assert.True(JsonNode.DeepEquals(Shopping("home-life"), ours));
    }

    /// <summary>Os horários das portas também são os do catálogo de carreiras, com os dos lugares novos.</summary>
    [Fact]
    public void The_door_hours_of_the_hero_worlds_only_add_to_the_common_ones()
    {
        JsonArray Places(string catalog) => JsonNode.Parse(File.ReadAllText(Path.Combine(Scenarios, "catalog", catalog + ".json")))!["Careers"]!["places"]!.AsArray();
        var ours = Places("hero-trades");
        foreach (var extra in ours.Where(i => i!["locationType"]!.GetValue<int>() is Supermarket or Restaurant or Snacks or Barber).ToList()) ours.Remove(extra);
        Assert.True(JsonNode.DeepEquals(Places("careers"), ours));
    }

    /// <summary>Casa nenhuma nasce no mato fechado nem na água: o lote dos moradores novos foi limpo no mapa.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_written_home_stands_on_clear_ground(string period)
    {
        const int thicket = 3;
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(Scenarios, "periods", period + ".json")))!;
        var legend = root["Cells"]!["Legend"]!;
        var rows = root["Cells"]!["Rows"]!.AsArray().Select(r => string.Concat(System.Text.RegularExpressions.Regex.Matches((string)r!, @"(\d*)(\D)")
            .Select(m => new string(m.Groups[2].Value[0], m.Groups[1].Length == 0 ? 1 : int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture))))).ToList();
        foreach (var home in root["AuthoredHouseholds"]!.AsArray().Select(h => h!["Home"]).OfType<JsonNode>())
        {
            int left = (int)home["X"]!, top = (int)home["Y"]!;
            for (int y = top; y < top + (int)home["Depth"]!; y++)
                for (int x = left; x < left + (int)home["Width"]!; x++)
                {
                    var cell = legend[rows[y][x].ToString()]!;
                    Assert.True((int)cell["Terrain"]! != thicket && cell["Water"] is null, $"casa em ({left}, {top}): célula ({x}, {y})");
                }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_sick_pay_the_hospital_only_while_someone_is_on_duty(bool duty)
    {
        var (world, clock) = Town("campina-do-poente");
        var hospital = Place(world, Hospital);
        var city = world.FindCity(hospital.City)!;
        var patient = world.AliveNpcIndex.Alive.First(n => n.Name == "Quitéria");
        patient.CreditWallet(new Money(500));
        bool went = false;
        for (int h = 0; h < 24 * 7 && !went; h++) // o primeiro horário do posto em que ela pode ir
        {
            clock.Tick(world);
            went = Illness.SeeDoctor(world, Ctx(world), patient, Now(world));
        }

        Assert.True(went);
        var errand = world.Illness!.ErrandOf(patient.Id.Value)!;
        var nurses = world.Careers!.Jobs.Where(j => j.Employer == hospital.Id.Value).ToList();
        foreach (var nurse in nurses) nurse.ArriveMs = 0;
        if (duty) nurses[0].ArriveMs = 1;
        long till = hospital.Treasury.Amount, purse = city.Treasury.Amount, wallet = patient.Wallet.Amount, fee = Illness.DoctorOf(world)!.Fee;
        Illness.ErrandStep(world, Ctx(world), patient, errand.AtMs, "ia");
        Assert.Equal(wallet - fee, patient.Wallet.Amount);
        Assert.Equal(till + (duty ? fee : 0), hospital.Treasury.Amount);
        Assert.Equal(purse + (duty ? 0 : fee), city.Treasury.Amount);
    }

    [Fact]
    public void Whoever_gets_a_haircut_pays_the_barber()
    {
        var (world, _) = Town("noite-do-berco");
        var shop = Place(world, Barber);
        var customer = world.AliveNpcIndex.Alive.First(n => n.Name == "Teodoro");
        customer.CreditWallet(new Money(5000));
        customer.EnterBuilding(shop.Building!.Value, FloorLevel.Ground, new CellCoord(1, 1));
        HomeLife.Add(world, customer, "hygiene", -60, Now(world));
        long till = shop.Treasury.Amount, water = shop.Stock.GetValueOrDefault(new ResourceType(Water)), wallet = customer.Wallet.Amount;
        Assert.True(PlacePantry.Order(world, Ctx(world), customer, shop));
        long price = world.ObjectCatalog!.Find("barber-chair")!.Uses!.Single(u => u.Id == "haircut").Place!.Price;
        Assert.Equal((till + price, water - 1, wallet - price), (shop.Treasury.Amount, shop.Stock.GetValueOrDefault(new ResourceType(Water)), customer.Wallet.Amount));
    }

    [Fact]
    public void The_neighbours_eat_out_and_shop_where_the_trades_work()
    {
        var (world, clock) = Town("campina-do-poente");
        var sold = new Dictionary<int, long>();
        var before = new Dictionary<int, long>();
        (int Place, int Resource)[] counters = [(Supermarket, 1), (Snacks, Meal)];
        bool restaurant = false; // uma ou duas refeições por mês: aqui basta que alguém possa escolhê-lo
        for (int h = 0; h < 24 * 14; h++)
        {
            foreach (var (type, resource) in counters) before[type] = Place(world, type).Stock.GetValueOrDefault(new ResourceType(resource));
            clock.Tick(world);
            foreach (var (type, resource) in counters) sold[type] = sold.GetValueOrDefault(type) + Math.Max(0, before[type] - Place(world, type).Stock.GetValueOrDefault(new ResourceType(resource)));
            restaurant = restaurant || world.AliveNpcIndex.Alive.Any(n => MealsOut.Offers(world, n, Now(world)).Any(o => o.Type == Restaurant));
        }

        Assert.True(restaurant);
        Assert.All(counters, c => Assert.True(sold[c.Place] > 0, $"{c.Place}: ninguém comprou"));
    }
}
