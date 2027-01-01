using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#422 (AD-360): a casa que o motor conduz traz o pedido do plano pela mesma escolha do jogador, por dado (<c>Home.haul.choice</c>): a peça que cabe nas mãos com a loja perto vai buscada a
/// pé (o corpo anda até a soleira da loja, volta mais devagar com a carga, deixa no depósito e põe no lugar), a grande vai de carro se a casa tem um no <c>fleet</c>, senão a entrega; quem da casa
/// trabalha na loja leva a peça pequena na volta do turno. A ida própria só vence se o tempo de quem vai custa menos que a taxa da entrega.</summary>
public class NpcFetchesFurniture422Tests(ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    internal static Building HomeOf(WorldState world, Npc npc) => world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;

    internal static Action<JsonObject> Haul(Action<JsonObject> change) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-build.json")))!;
        var home = JsonNode.Parse(all["Home"]!.ToJsonString())!.AsObject();
        change(home["haul"]!.AsObject());
        root["Home"] = home;
        if (home["haul"]!["fleet"] is JsonArray { Count: 0 }) foreach (var family in root["AuthoredHouseholds"]!.AsArray()) family!.AsObject().Remove("Vehicle"); // #1426: num mundo sem carro ninguém começa com um
    };

    private static Action<JsonObject> Both(params Action<JsonObject>?[] edits) => root => { foreach (var e in edits) e?.Invoke(root); };

    /// <summary>Compra <paramref name="objectId"/> pela casa de <paramref name="npc"/> como o plano compra (a marca do comprador) e devolve o pedido.</summary>
    internal static Parcel BuyAsPlan(WorldState world, Npc npc, string objectId)
    {
        npc.CreditWallet(new Money(1000));
        var home = HomeOf(world, npc);
        Assert.True(HomeCommands.Apply(world, Ctx(world), npc, home.Id.Value, $"buy:{objectId}").IsSuccess);
        int at = home.Edit!.Parcels.Count - 1;
        home.Edit.Parcels[at] = home.Edit.Parcels[at] with { Buyer = npc.Id.Value };
        home.Edit.Touch();
        world.TouchBuildings();
        return home.Edit.Parcels[at];
    }

    [Fact]
    public void The_choice_is_read_from_data_hands_for_the_small_piece_car_for_the_big_one_and_delivery_without_a_car_or_without_the_choice()
    {
        var run = Couple(body: false, startHour: 10, seed: 4221);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        long now = world.CurrentDate.TotalMilliseconds;
        var rug = BuyAsPlan(world, marina, "rug");
        var sofa = BuyAsPlan(world, marina, "sofa");
        var small = HomeHaulTrip.Choose(world, marina, home, rug, now);
        output.WriteLine($"tapete: {small}; sofá: {HomeHaulTrip.Choose(world, marina, home, sofa, now)}");
        Assert.Equal(HomeHaulTrip.Way.Hands, small.Way); // 6 kg, a loja a poucos minutos
        Assert.True(small.TimeCost < small.Fee, $"o tempo da ida ({small.Minutes:0.#} min = {small.TimeCost:0.##}) custa menos que a taxa ({small.Fee})");
        Assert.Equal(HomeHaulTrip.Way.Car, HomeHaulTrip.Choose(world, marina, home, sofa, now).Way); // 45 kg não vai nas mãos; o porta-malas leva

        var noCar = Couple(body: false, startHour: 10, seed: 4221, edit: Haul(h => { h["fleet"] = new JsonArray(); h.Remove("daily"); }));
        var plain = Couple(body: false, startHour: 10, seed: 4221, edit: Haul(h => h["choice"] = null));
        var free = Couple(body: false, startHour: 10, seed: 4221, edit: Haul(h => h["delivery"]!["fee"] = 0));
        foreach (var (r, expectRug, expectSofa) in new[] { (noCar, HomeHaulTrip.Way.Hands, HomeHaulTrip.Way.Delivery), (plain, HomeHaulTrip.Way.Delivery, HomeHaulTrip.Way.Delivery), (free, HomeHaulTrip.Way.Delivery, HomeHaulTrip.Way.Delivery) })
        {
            var h = HomeOf(r.World, r.Marina);
            long t = r.World.CurrentDate.TotalMilliseconds;
            Assert.Equal(expectRug, HomeHaulTrip.Choose(r.World, r.Marina, h, BuyAsPlan(r.World, r.Marina, "rug"), t).Way);
            Assert.Equal(expectSofa, HomeHaulTrip.Choose(r.World, r.Marina, h, BuyAsPlan(r.World, r.Marina, "sofa"), t).Way); // sem carro, sem a escolha no dado ou com a entrega de graça: a entrega
        }
    }

    /// <summary>Sementes do casal às 16 h: <see cref="Dry"/> num dia seco; <see cref="Rainy"/> num dia de chuva até a meia-noite do dia seguinte.</summary>
    private const ulong Dry = 4226, Rainy = 4222;

    internal sealed record Trip(string Way, long Fee, long AwayMs, bool Placed, int ClosestToShop, long Wallet);

    /// <summary>Compra <paramref name="objectId"/> pelo plano na casa de Marina (às 16 h, a escola já fechou e a loja está aberta) e anda o mundo até o pedido sumir (posto no lugar) ou 2 dias: quem da casa
    /// olha os pedidos primeiro o traz, pela regra do dado.</summary>
    private static Trip Follow(string objectId, Action<JsonObject>? edit = null, ulong seed = Dry)
    {
        var run = Couple(body: false, startHour: 16, seed: seed, edit: edit);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        var parcel = BuyAsPlan(world, marina, objectId);
        long wallet = marina.Wallet.Amount;
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!;
        var shopDoor = PlayerGround.DoorOf(HomeFreight.ShopBuilding(world, shop)!)!.Value.Doorstep;
        var members = new[] { run.Marina, run.Rafael };
        string way = "";
        long fee = 0, away = 0, last = world.CurrentDate.TotalMilliseconds, stop = last + 2 * DayMs;
        int closest = int.MaxValue;
        while (world.CurrentDate.TotalMilliseconds < stop && home.Edit!.Parcels.Any(p => p.Seq == parcel.Seq))
        {
            if (HomeFreight.Find(home, parcel.Seq) is { } p)
            {
                if (p.Where is "hands" or "car" or "courier") way = p.Where;
                if (p.Where == "courier") fee = p.Fee;
            }

            foreach (var m in members.Where(HomeHaulTrip.IsAway)) // quem da casa foi buscar (o plano: quem olhar primeiro)
            {
                away += world.CurrentDate.TotalMilliseconds - last;
                var at = m.CurrentLocation;
                closest = Math.Min(closest, Math.Max(Math.Abs(at.X - shopDoor.X), Math.Abs(at.Y - shopDoor.Y)));
            }

            last = world.CurrentDate.TotalMilliseconds;
            run.Host.Cycle(run.Service);
        }

        bool placed = HomeFurniture.Of(home, world.ObjectCatalog!).Count(x => x.Spot is not null && x.Id == objectId) > 0 && home.Edit!.Parcels.All(p => p.Seq != parcel.Seq);
        return new Trip(way, fee, away, placed, closest, wallet - marina.Wallet.Amount);
    }

    [Fact]
    public void The_small_piece_is_fetched_on_foot_with_the_body_reaching_the_shop_door_and_put_in_place_and_without_the_choice_it_comes_by_delivery()
    {
        var after = Follow("rug");
        output.WriteLine($"a pé: {after}");
        Assert.Equal("hands", after.Way);
        Assert.True(after.Placed, "o tapete foi posto no lugar");
        Assert.Equal(0, after.Fee);
        Assert.True(after.ClosestToShop <= 1, $"o corpo foi até a soleira da loja ({after.ClosestToShop} células)");
        Assert.True(after.AwayMs > 0);

        var before = Follow("rug", Haul(h => h["choice"] = null)); // o mundo de antes: o plano sempre pede a entrega
        output.WriteLine($"sem a escolha: {before}");
        Assert.Equal("courier", before.Way);
        Assert.True(before.Fee > 0);
        Assert.True(before.Placed);
    }

    /// <summary>Ninguém leva o tapete a pé na chuva (nem volta com o agasalho encharcado): com carro, vai de carro; sem carro, a ida espera estiar até <c>waitHours</c> e então vem a entrega.</summary>
    [Fact]
    public void In_the_rain_the_small_piece_goes_by_car_and_without_a_car_nobody_walks_and_after_the_wait_it_is_delivered()
    {
        var car = Follow("rug", seed: Rainy);
        output.WriteLine($"chuva, com carro: {car}");
        Assert.Equal("car", car.Way);
        Assert.True(car.Placed);
        Assert.Equal(0, car.Fee);

        var none = Follow("rug", Haul(h => { h["fleet"] = new JsonArray(); h.Remove("daily"); }), seed: Rainy);
        output.WriteLine($"chuva, sem carro: {none}");
        Assert.Equal("courier", none.Way); // choveu as 30 h de espera
        Assert.Equal(0, none.AwayMs); // ninguém saiu a pé na chuva
        Assert.True(none.Placed);
    }

    [Fact]
    public void The_big_piece_goes_by_the_house_car_and_without_a_car_it_comes_by_delivery()
    {
        var car = Follow("armchair");
        output.WriteLine($"de carro: {car}");
        Assert.Equal("car", car.Way);
        Assert.True(car.Placed);
        Assert.Equal(0, car.Fee);

        var none = Follow("armchair", Haul(h => { h["fleet"] = new JsonArray(); h.Remove("daily"); }));
        output.WriteLine($"sem carro: {none}");
        Assert.Equal("courier", none.Way);
        Assert.True(none.Fee > 0);
        Assert.True(none.Placed);
    }

    [Fact]
    public void The_load_slows_the_walk_back()
    {
        var run = Couple(body: true, startHour: 16, seed: 4223); // com o jogador no mundo: o passo fino, o corpo de Rafael anda célula a célula
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        run.Host.SetAccelerated(false); // o relógio em passo fino: mede a ida e a volta no segundo
        var palm = BuyAsPlan(world, marina, "palm"); // 8 kg
        long left = 0, atShop = 0, back = 0;
        long stop = world.CurrentDate.TotalMilliseconds + DayMs;
        Npc? who = null;
        while (world.CurrentDate.TotalMilliseconds < stop && back == 0)
        {
            run.Host.Cycle(run.Service);
            long now = world.CurrentDate.TotalMilliseconds;
            who ??= new[] { run.Marina, run.Rafael }.FirstOrDefault(HomeHaulTrip.IsAway);
            if (who is null) continue;
            if (left == 0) left = who.BodyTask!.StartedAtMs;
            if (atShop == 0 && HomeFreight.Find(home, palm.Seq) is { Where: "hands" }) atShop = now;
            if (atShop > 0 && !HomeHaulTrip.IsAway(who)) back = now;
        }

        Assert.True(atShop > left && back > atShop);
        output.WriteLine($"{who!.Name}: ida {(atShop - left) / 1000.0:0.#} s, volta carregada {(back - atShop) / 1000.0:0.#} s, passo {world.TickDeltaMs} ms");
        Assert.True(back - atShop > atShop - left, "a volta com a palmeira nas mãos leva mais que a ida");
    }

    internal sealed record Long(int Bought, int Hands, int Worker, int Car, int Delivered, int PlacedHands, long Fees, long AwayMs, int CarHelped = 0, int HeavyCar = 0);

    /// <summary>30 dias do sandbox: os pedidos do plano e como vieram (nas mãos, com o colega da loja, de carro, a entrega), a taxa paga e o tempo fora buscando.</summary>
    internal static Long Measure(ulong seed, int days = 30, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!);
        var ways = new Dictionary<(long Home, int Seq), string>();
        var fees = new Dictionary<(long, int), long>();
        var placed = new HashSet<(long, int)>();
        var helped = new HashSet<(long, int)>(); // #503: de carro, com alguém da casa junto para erguer
        var heavy = new HashSet<(long, int)>(); // #503: as peças acima de 25 kg (o que uma pessoa ergue sozinha no sandbox)
        long away = 0, last = world.CurrentDate.TotalMilliseconds;
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.AliveNpcIndex.Alive)
            {
                if (HomeHaulTrip.IsAway(n)) away += now - last;
                if (n.BodyTask is { Action: HomeHaulTrip.RideAction } ride) helped.Add((ride.Building, (int)ride.Units));
            }
            last = now;
            foreach (var h in w.Households)
            {
                if (h.Dwelling is not { } d || w.FindBuilding(d) is not { } b) continue;
                var parcels = b.Edit?.Parcels ?? [];
                foreach (var p in parcels)
                {
                    if (p.Buyer is null) continue;
                    var key = (b.Id.Value, p.Seq);
                    ways.TryAdd(key, "shop");
                    if ((w.ObjectCatalog!.Home!.Haul!.HeftOf(p.Id)?.Kg ?? 0) > 25) heavy.Add(key);
                    if (p.Where == "hands") ways[key] = shop is not null && shop.Employees.Contains(new NpcId(p.Carrier)) ? "worker" : "hands";
                    else if (p.Where is "car" or "courier") ways[key] = p.Where;
                    if (p.Where == "courier") fees[key] = p.Fee;
                }

                foreach (var key in ways.Keys)
                    if (key.Home == b.Id.Value && !placed.Contains(key) && parcels.All(p => p.Seq != key.Seq)) placed.Add(key);
            }
        });
        int Count(string way) => ways.Values.Count(v => v == way);
        return new Long(ways.Count, Count("hands"), Count("worker"), Count("car"), Count("courier"), ways.Count(kv => kv.Value is "hands" or "worker" && placed.Contains(kv.Key)), fees.Values.Sum(), away, helped.Count,
            ways.Count(kv => kv.Value == "car" && heavy.Contains(kv.Key)));
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void In_thirty_days_every_seed_fetches_a_plan_piece_on_foot_and_puts_it_in_place()
    {
        foreach (ulong seed in new ulong[] { 275, 11, 280 })
        {
            var m = Measure(seed);
            output.WriteLine($"semente {seed}: {m}");
            Assert.True(m.PlacedHands >= 1, $"semente {seed}: nenhuma peça do plano buscada a pé e posta ({m})");
        }
    }

    [Fact]
    public void The_carpenter_who_works_at_the_shop_brings_the_small_piece_home_when_his_shift_ends()
    {
        var run = Couple(body: false, startHour: 7, seed: 4224);
        var world = run.World;
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var home = HomeOf(world, tomas);
        var shop = HomeCommands.Shop(world, world.ObjectCatalog!.Home!)!;
        Assert.Contains(tomas.Id, shop.Employees);
        var plant = BuyAsPlan(world, tomas, "plant");
        Assert.Equal(HomeHaulTrip.Way.Worker, HomeHaulTrip.Choose(world, tomas, home, plant, world.CurrentDate.TotalMilliseconds).Way); // ele passa na loja de qualquer jeito
        long pickedAt = 0, stop = world.CurrentDate.TotalMilliseconds + 3 * DayMs;
        long carrier = 0;
        while (world.CurrentDate.TotalMilliseconds < stop && home.Edit!.Parcels.Any(p => p.Seq == plant.Seq))
        {
            run.Host.Cycle(run.Service);
            if (pickedAt == 0 && HomeFreight.Find(home, plant.Seq) is { Where: "hands" } held) (pickedAt, carrier) = (world.CurrentDate.TotalMilliseconds, held.Carrier);
            Assert.DoesNotContain(home.Edit.Parcels, p => p.Seq == plant.Seq && p.Where == "courier"); // ninguém paga a entrega
        }

        Assert.Equal(tomas.Id.Value, carrier);
        Assert.True(pickedAt / Hour % 24 >= 17, $"levou na volta do turno (às {pickedAt / Hour % 24} h)");
        Assert.Contains(HomeFurniture.Of(home, world.ObjectCatalog!), x => x.Spot is not null && x.Id == "plant");
    }

    [Fact]
    public void The_same_seed_gives_the_same_world_with_the_fetching()
    {
        static string Run()
        {
            var run = Couple(body: false, startHour: 16, seed: 4225);
            BuyAsPlan(run.World, run.Marina, "rug");
            BuyAsPlan(run.World, run.Marina, "armchair");
            long stop = run.World.CurrentDate.TotalMilliseconds + DayMs;
            while (run.World.CurrentDate.TotalMilliseconds < stop) run.Host.Cycle(run.Service);
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(Run(), Run());
    }
}
