using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1281: o bar dos mundos de hoje. É do dado (<c>nightlife.json</c>): gente de folga vai lá à noite, pede o que quer e paga; o estoque acaba e volta; menor de idade não vai nem é servido.</summary>
public class NightlifeTests
{
    private const int Bar = 215;
    private static readonly ResourceType Drink = new(120), Snack = new(121);

    private static (WorldState World, WorldClock Clock) City()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "porto-aurora.json")));
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static bool Serving(WorldState world, LivingWorld.Domain.Economy.Workplace bar) => PlacePantry.OpenAt(world, bar, world.CurrentDate.TotalMilliseconds) && PlacePantry.Attended(world, bar);

    /// <summary>Em duas semanas a cidade grande enche as mesas à noite: só adultos, só com a porta aberta, e cada pedido tira do estoque e entra no caixa.</summary>
    [Fact]
    public void Adults_fill_the_tables_at_night_pay_for_what_they_order_and_the_bar_restocks()
    {
        var (world, clock) = City();
        var bar = world.Workplaces.Single(w => w.LocationType.Id == Bar);
        var guests = new HashSet<long>();
        long sold = 0, came = 0, cash = bar.Treasury.Amount;
        for (int hour = 0; hour < 14 * 24; hour++)
        {
            long before = bar.Stock.GetValueOrDefault(Drink) + bar.Stock.GetValueOrDefault(Snack);
            clock.Run(world, 1);
            long after = bar.Stock.GetValueOrDefault(Drink) + bar.Stock.GetValueOrDefault(Snack);
            sold += Math.Max(0, before - after);
            came += Math.Max(0, after - before);
            foreach (var o in world.Careers!.Outings ?? [])
            {
                if (o.Store != bar.Id.Value || o.Stage != "there") continue;
                guests.Add(o.Npc);
                Assert.True(world.FindNpc(new(o.Npc))!.AgeYears(world.CurrentDate) >= 18);
                Assert.True(CareerWork.PlaceIsOpen(world, CareerWork.CatalogOf(world)!, Bar, o.LeftMs));
            }
        }

        for (int h = 0; h < 7 * 24 && !Serving(world, bar); h++) clock.Run(world, 1);
        var young = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 8 and < 18);
        young.CreditWallet(new Money(100));
        var menu = world.ObjectCatalog!.Find("bar-table")!.Uses!;
        Assert.Equal("só servimos a partir dos 18 anos", PlacePantry.Shortage(world, young, menu.Single(u => u.Id == "bar-beer"), bar));
        for (int h = 0; h < 7 * 24 && !Serving(world, bar); h++) clock.Run(world, 1);
        Assert.Null(PlacePantry.Shortage(world, young, menu.Single(u => u.Id == "bar-juice"), bar));

        Assert.True(guests.Count >= 10, $"foram ao bar {guests.Count}");
        Assert.True(sold >= 12, $"pedidos {sold}, fregueses {guests.Count}, reposto {came}, caixa {bar.Treasury.Amount}");
        Assert.True(came > 0, "o estoque não voltou");
        Assert.Contains(world.Careers!.Jobs, j => j.Employer == bar.Id.Value);
        Assert.True(bar.Treasury.Amount > 0 && !bar.Closed, $"caixa {cash} → {bar.Treasury.Amount}");
    }

    /// <summary>Quem está no balcão: o adulto paga o chope que o estoque tem; de manhã o bar está fechado.</summary>
    [Fact]
    public void The_bar_serves_by_the_hour_and_by_the_purse()
    {
        var run = Couple(body: false, 11, 275, root => // Paulo no balcão do bar, em vez da oficina: quem serve e falta é ele
        {
            var places = root["Workplaces"]!.AsArray();
            var paulo = root["CareerStart"]!.AsArray().Single(s => (string)s!["Member"]! == "Paulo")!;
            (paulo["Career"], paulo["Employer"]) = ("bar", places.IndexOf(places.Single(w => (int)w!["LocationTypeId"]! == Bar)));
        });
        var (world, marina) = (run.World, run.Marina);
        var bar = world.Workplaces.Single(w => w.LocationType.Id == Bar);
        var building = world.FindBuilding(bar.Building!.Value)!;
        var table = world.ObjectCatalog!.Find("bar-table")!;
        string? Ask(string use) => PlacePantry.Shortage(world, marina, table.Uses!.Single(u => u.Id == use), bar);
        Assert.Equal(bar, PlacePantry.Of(world, building, table.Uses![0]));
        marina.CreditWallet(new Money(100));

        var careers = CareerWork.CatalogOf(world)!;
        for (int h = 0; h < 48 && CareerWork.PlaceIsOpen(world, careers, Bar, world.CurrentDate.TotalMilliseconds); h++) run.Clock.Run(world, 1);
        Assert.Equal("o lugar está fechado a esta hora", Ask("bar-beer"));
        for (int h = 0; h < 21 * 24 && !Serving(world, bar); h++) run.Clock.Run(world, 1);
        Assert.Null(Ask("bar-beer"));

        var (money, stock, cash) = (marina.Wallet.Amount, bar.Stock[Drink], bar.Treasury.Amount);
        PlacePantry.Serve(world, marina, table.Uses!.Single(u => u.Id == "bar-beer"), bar);
        Assert.Equal((money - 7, stock - 1, cash + 7), (marina.Wallet.Amount, bar.Stock[Drink], bar.Treasury.Amount));
        Assert.Null(PlacePantry.Shortage(world, marina, world.ObjectCatalog!.Find("pool-table")!.Uses![0], bar)); // só se paga, não gasta nada

        var job = world.Careers!.Jobs.First(j => j.Employer == bar.Id.Value);
        long arrive = job.ArriveMs;
        job.ArriveMs = 0; // ninguém no balcão: não há quem sirva
        Assert.Equal("não há ninguém para atender agora", Ask("bar-beer"));
        job.ArriveMs = arrive;
        Assert.Contains(careers.OutsideSales!, o => o.Career == "bar"); // o freguês do resto da cidade paga as horas de quem atendeu
    }

    /// <summary>Na cidade pequena em que todo adulto já tem emprego, o bar não fica semanas fechado à espera de garçom: o dono atende, no horário.</summary>
    [Fact]
    public void With_nobody_to_hire_the_owner_serves()
    {
        var run = Couple(body: false, 11, 275);
        var bar = run.World.Workplaces.Single(w => w.LocationType.Id == Bar);
        Assert.DoesNotContain(run.World.Careers!.Jobs, j => j.Employer == bar.Id.Value);
        Assert.False(Serving(run.World, bar)); // 11 h: fechado
        for (int h = 0; h < 48 && !Serving(run.World, bar); h++) run.Clock.Run(run.World, 1);
        Assert.True(Serving(run.World, bar));
    }

    /// <summary>O dado torto é recusado com o lugar do erro.</summary>
    [Theory]
    [InlineData("""{"place": "venue", "store": 215, "stayMin": [10, 20], "minAge": 400}""", "minAge")]
    [InlineData("""{"place": "venue", "stayMin": [10, 20]}""", "store")]
    public void A_wrong_outing_is_told(string outing, string where)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!.AsObject();
        root["DayPlan"]!["pastimes"]!["items"]!.AsArray().Add(new JsonObject { ["id"] = "o", ["kind"] = "outing", ["weight"] = 1, ["when"] = new JsonArray(), ["outing"] = JsonNode.Parse(outing) });
        var world = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "sandbox-casal.json")))!.AsObject();
        world["DayPlan"] = root["DayPlan"]!.DeepClone();
        var loaded = ScenarioLoaderV2.LoadWorld(world.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(where, loaded.Error);
    }
}
