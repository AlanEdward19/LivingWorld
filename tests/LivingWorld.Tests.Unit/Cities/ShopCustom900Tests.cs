using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#900: o freguês vai onde pode comparar; por isso quem abre fica perto das outras do mesmo ofício.</summary>
public class ShopCustom900Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const int Forge = 2;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static WorldState World(ulong seed, bool on) =>
        MenuWorlds.Load("cidade-media", seed, streets: r => r with { Places = r.Places! with { Compare = on ? new CompareRules() : null } }).World;

    private static (Building Candidate, CityBounds Bounds, City City) Shop(WorldState world)
    {
        var city = world.ActiveCities().OrderBy(c => c.Id.Value).First();
        var id = new BuildingId(world.NextBuildingId);
        return (new Building(id, city.Id, Forge, world.CurrentDate.TotalHours, shape: BuildingSizes.For(world, id, Forge, 4)),
            CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds, city);
    }

    /// <summary>Três ferrarias abrem uma depois da outra, cada uma no lote que quem abre escolhe: a distância média de cada uma à igual mais perto.</summary>
    private static double Gap(ulong seed, bool on)
    {
        var world = World(seed, on);
        for (int i = 0; i < 3; i++)
        {
            var (next, bounds, city) = Shop(world);
            var (lot, shape) = WorkPlaces.Resolve(next, city, world, bounds, Forge, 4, founder: null)!.Value;
            var built = new Building(world.NextBuildingIdAndAdvance(), city.Id, Forge, 0, lot.Position, lot.Orientation, shape: shape);
            world.AddBuilding(built);
            world.AddWorkplace(new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(Forge), lot.Position, 4, [],
                new Dictionary<ResourceType, long>(), Money.Zero, new Dictionary<ResourceType, long>(), city.Id, built.Id));
        }
        var forges = world.Workplaces.Where(w => w.LocationType.Id == Forge).ToList();
        return forges.Average(f => forges.Where(o => o != f).Min(o => Apart(f.Location, o.Location)));
    }

    [Fact]
    [Trait("Speed", "Slow")] // dois mundos por semente, vinte sementes
    public void Equal_trades_end_up_closer_together_with_the_rule()
    {
        int nearer = 0, farther = 0;
        double sumOn = 0, sumOff = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            double on = Gap(seed, true), off = Gap(seed, false);
            output.WriteLine($"{seed}: com {on:F1} sem {off:F1}");
            if (on < off) nearer++;
            if (on > off) farther++;
            sumOn += on;
            sumOff += off;
        }
        // "18 em 20 ou equivalente" (#900): em seis sementes a escolha é a mesma dos dois lados; 14 a 0 no teste de sinal dá p = 0,00006 (18 a 2 dá 0,0002)
        Assert.True(nearer >= 14 && farther == 0, $"mais perto em {nearer}, mais longe em {farther} de 20 ({sumOn:F0} contra {sumOff:F0} células)");
    }

    private static Workplace Seller(WorldState world, CellCoord at, long price)
    {
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), new LocationType(Forge), at, 4, [], new Dictionary<ResourceType, long> { [new(4)] = 5 },
            Money.Zero, new Dictionary<ResourceType, long> { [new(4)] = price }, world.ActiveCities().First().Id);
        world.AddWorkplace(shop);
        return shop;
    }

    /// <summary>O preço da oficina sozinha ninguém sabe de longe: o freguês vai onde há duas e, ali, compra da mais barata; se faltar, segue adiante.</summary>
    [Fact]
    public void The_customer_goes_where_shops_can_be_compared_and_buys_the_cheapest_there()
    {
        foreach (bool on in new[] { true, false })
        {
            var world = World(1, on);
            Assert.Equal(on, world.StreetRules.Places!.Compare is not null);
            var home = new CellCoord(20, 20);
            var alone = Seller(world, new(26, 20), 9);
            var dear = Seller(world, new(60, 20), 12);
            var fair = Seller(world, new(66, 20), 11);
            Workplace[] cheapestFirst = [alone, fair, dear];
            var order = ShopCustom.Arrange(world, home, cheapestFirst, w => w.Prices[new(4)], 5);
            Assert.Equal(on ? [fair, dear, alone] : cheapestFirst, order);
            // a caminhada longa pesa mais do que a comparação: com as duas a 150 km, compra da que está ao lado
            var (far, farther) = (Seller(world, new(100_000, 20), 8), Seller(world, new(100_006, 20), 9));
            Assert.Equal(on ? [alone, far, farther] : [far, farther, alone], ShopCustom.Arrange(world, home, [far, farther, alone], w => w.Prices[new(4)], 1));
        }
    }

    [Fact]
    public void Comparing_more_shops_saves_more_and_one_shop_saves_nothing()
    {
        var rules = new CompareRules();
        Assert.Equal(0, ShopCustom.Saving(rules, 1));
        Assert.InRange(ShopCustom.Saving(rules, 2), 0.10, 0.12); // o menor de dois preços com desvio de 0,19: 0,11 abaixo da média
        Assert.True(ShopCustom.Saving(rules, 3) > ShopCustom.Saving(rules, 2));
    }

    /// <summary>Num mundo rodando: as casas compram das oficinas que se veem, e não da sozinha mais barata.</summary>
    [Fact]
    public void Homes_buy_their_wares_on_the_street_with_two_shops()
    {
        foreach (bool on in new[] { true, false })
        {
            var world = World(1, on);
            var city = world.ActiveCities().First();
            foreach (var old in world.Workplaces.Where(w => w.LocationType.Id == Forge)) old.SetClosed(true);
            var at = city.Location;
            var alone = Seller(world, new(at.X - 40, at.Y), 5);
            var one = Seller(world, new(at.X + 10, at.Y), 6);
            var two = Seller(world, new(at.X + 16, at.Y), 7);
            foreach (var shop in new[] { alone, one, two }) shop.Deposit(new(4), 200, world.EconomyRules);
            foreach (var home in world.Households.Where(h => !h.IsEmpty)) home.Withdraw(new(4), home.Stock.GetValueOrDefault(new(4)));
            foreach (var npc in world.Npcs.Where(n => n.IsAlive)) npc.CreditWallet(new Money(1000)); // dinheiro de sobra: só o lugar decide
            var sink = new Sink();
            new LivingWorld.Simulation.Economy.Circulation.HomeWaresSystem().Tick(world, new TickContext(world, world.Rng, world.Scheduler, sink));
            var sellers = sink.Events.Where(e => e.Kind == LivingWorld.Domain.History.WorldEventKind.HomeWaresBought).Select(e => long.Parse(e.Payload.Split('|')[1])).ToList();
            Assert.NotEmpty(sellers);
            Assert.Equal((on ? one : alone).Id.Value, sellers[0]); // as primeiras; depois que o estoque dela acaba, o resto compra da seguinte
        }
    }
}
