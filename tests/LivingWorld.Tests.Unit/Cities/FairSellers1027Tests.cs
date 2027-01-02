using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1027: na feira de sábado há quem venda em cada barraca aberta e os fregueses se espalham pela manhã.</summary>
public class FairSellers1027Tests
{
    private const long Hour = WorldMillis.PerHour, Day = 24 * Hour;

    private sealed class Saturday
    {
        public HashSet<long> Sellers { get; } = [];
        public int[] SellersAt { get; } = new int[24];
        public HashSet<long>[] CustomersAt { get; } = Enumerable.Range(0, 24).Select(_ => new HashSet<long>()).ToArray();
        public int Purchases { get; set; }
        public long Coins { get; set; }
        public long Earned { get; set; }
        public int Hours => CustomersAt.Count(c => c.Count > 0);
    }

    private static Workplace FairOf(WorldState world) => world.Workplaces.Single(w => w.LocationType.Id == 7);

    private static Saturday Live(Run run)
    {
        var seen = new Saturday();
        var done = new HashSet<(long, long)>();
        Playtest13Tests.Live(run, 6, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            int hour = (int)(now % Day / Hour), sellers = 0;
            if (now / Day != 5) return;
            var fair = FairOf(world);
            foreach (var npc in world.Npcs.Where(n => n.IsAlive))
            {
                if (FairGround.StallOf(world, npc) is not { } stall) continue;
                if (PastimeOuting.Of(world, npc) is { Place: FairSellers.Selling } selling)
                {
                    sellers++;
                    seen.Sellers.Add(npc.Id.Value);
                    seen.Earned = Math.Max(seen.Earned, selling.Earned);
                    continue;
                }

                seen.CustomersAt[hour].Add(npc.Id.Value);
                Assert.Contains(stall, FairGround.StallsOf(world, fair)); // só em barraca aberta
            }

            Assert.Equal(sellers, FairGround.StallsOf(world, fair).Count); // cada barraca aberta tem quem venda
            if (hour is >= 7 and < 13) Assert.Equal(sellers > 0, FairGround.OpenIn(world, fair.City).Count == 1); // antes das 7 a pessoa monta a barraca
            seen.SellersAt[hour] = Math.Max(seen.SellersAt[hour], sellers);
            foreach (var house in world.Food!.Houses)
                if (house.Trip is { Fair: true, Done: true, Carried: > 0 } trip && done.Add((trip.Npc, trip.AtMs))) { seen.Purchases++; seen.Coins += trip.CarriedCoins; }
        });
        return seen;
    }

    /// <summary>O aceite: hora a hora, nas quatro sementes da issue, há quem venda a manhã toda e fregueses em horas diferentes, também depois das 9.</summary>
    [Theory]
    [InlineData(252)]
    [InlineData(275)]
    [InlineData(11)]
    [InlineData(280)]
    public void On_saturday_someone_sells_all_morning_and_the_customers_come_at_different_hours(ulong seed)
    {
        var day = Live(Couple(body: false, 7, seed, root => SandboxFixtures.WithoutFashion(SandboxFixtures.WithoutFaith(root)))); // #1534: a loja de roupas e o bar mudam a manhã de cada semente (em 24 a média fica igual); #305: a manhã de cada semente muda com a reza; com a fé quem responde é Faith305Tests.Faith_does_not_empty_the_saturday_fair
        for (int hour = 7; hour < 13; hour++) Assert.True(day.SellersAt[hour] == 1, $"{hour} h: {day.SellersAt[hour]} vendendo"); // oito moradores em cinco casas: uma barraca
        Assert.True(day.Hours >= 3, $"fregueses em {day.Hours} horas");
        Assert.Contains(day.CustomersAt[9..13], c => c.Count > 0);
        Assert.True(day.Earned * 2 >= day.Coins, $"ganhou {day.Earned} de {day.Coins}"); // metade de cada compra é de quem vende
    }

    /// <summary>Com sessenta moradores a feira cresce: as quatro barracas com gente vendendo e fregueses em todas as horas até o meio-dia.</summary>
    [Fact]
    public void With_sixty_people_the_four_stalls_open_and_every_hour_has_customers()
    {
        var day = Live(Couple(body: false, 7, 275, root => root["InitialPopulation"] = 52));
        Assert.Equal(4, day.SellersAt.Max());
        for (int hour = 7; hour < 12; hour++) Assert.NotEmpty(day.CustomersAt[hour]);
        Assert.True(day.CustomersAt.SelectMany(c => c).Distinct().Count() >= 15);
        Assert.True(day.Purchases > 0 && day.Earned > 0);
    }

    /// <summary>Na feira cheia ninguém fica em cima de ninguém que vende: o lugar atrás da mesa é só dele.</summary>
    [Fact]
    public void In_a_full_fair_nobody_stands_on_the_sellers()
    {
        var run = Couple(body: false, 7, 275, root => root["InitialPopulation"] = 52);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 7 * Hour) run.Host.Cycle(run.Service);
        int together = 0;
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 11 * Hour)
        {
            var state = LivingScopeProjector.Build(run.World, new VisualScope(VisualScopeKind.City, run.World.ActiveCities().Single().Id.ToString()));
            var sellers = run.World.Npcs.Where(n => PastimeOuting.Of(run.World, n) is { Place: FairSellers.Selling }).Select(n => n.Id).ToHashSet();
            var cells = state.Npcs.Where(n => sellers.Contains(n.Id)).Select(n => n.Location).ToList();
            Assert.Equal(cells.Count, cells.Distinct().Count());
            foreach (var customer in state.Npcs.Where(n => !sellers.Contains(n.Id) && run.World.FindNpc(n.Id) is { } who && FairGround.StallOf(run.World, who) is not null))
            {
                together++;
                Assert.DoesNotContain(customer.Location, cells);
            }

            run.Host.Cycle(run.Service);
        }

        Assert.True(together > 0);
    }

    /// <summary>Quem vende volta com o fresco que falta em casa, pago pelo preço da barraca, e a casa não vai à feira outra vez naquele dia.</summary>
    [Fact]
    public void The_seller_takes_home_what_the_house_needs()
    {
        var run = Couple(body: false, 7, 275);
        var world = run.World;
        OutingState? selling = null;
        while (selling is null || PastimeOuting.Of(world, world.FindNpc(new NpcId(selling.Npc))!) is not null && world.CurrentDate.TotalMilliseconds < selling.BackMs - 10 * 60_000)
        {
            run.Host.Cycle(run.Service);
            selling ??= world.Careers!.Outings?.FirstOrDefault(o => o.Place == FairSellers.Selling);
        }

        var seller = world.FindNpc(new NpcId(selling.Npc))!;
        var house = world.FindHousehold(seller.Household!.Value)!;
        var food = world.Food!.Of(house.Id.Value)!;
        var fair = FairOf(world);
        foreach (var key in house.Stock.Keys.ToList()) house.Withdraw(key, house.Stock[key]); // a casa está sem nada
        (food.LastRunMs, food.FairDay) = (0, 0);
        seller.CreditWallet(new Money(500));
        long runs = food.FairRuns, coins = world.Npcs.Sum(n => n.Wallet.Amount) + fair.Treasury.Amount, stock = fair.Stock.Values.Sum();
        FairSellers.Settle(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), seller, selling, world.CurrentDate.TotalMilliseconds);
        Assert.Equal(runs + 1, food.FairRuns);
        Assert.True(house.Stock.Values.Sum() > 0);
        Assert.Equal(stock - house.Stock.Values.Sum(), fair.Stock.Values.Sum());
        Assert.Equal(coins, world.Npcs.Sum(n => n.Wallet.Amount) + fair.Treasury.Amount); // a moeda só mudou de mão
        Assert.Equal(world.CurrentDate.TotalMilliseconds / Day + 1, food.FairDay);
    }

    private static void Sellers(JsonObject root, Action<JsonObject> edit) =>
        edit(SandboxFixtures.Shopping349(root)["groceries"]!["stores"]!.AsArray().Select(s => s!["fair"]).First(f => f is not null)!["sellers"]!.AsObject());

    /// <summary>Sem ninguém que queira vender, nenhuma barraca abre e ninguém compra. #1122: ninguém sabe disso de longe: quem foi perdeu a ida, e a casa dele se lembra.</summary>
    [Fact]
    public void Without_anyone_to_sell_no_stall_opens_and_who_goes_finds_nobody()
    {
        static void Nobody(JsonObject root) => Sellers(root, s => { s["chance"] = 0; s["jobless"] = 0; });
        var run = Couple(body: false, 7, 275, Nobody);
        var day = Live(run);
        Assert.Empty(day.Sellers);
        Assert.Equal((0, 0), (day.Hours, day.Purchases));
        Assert.Contains(run.World.Food!.Houses, h => h.FairEmpty > 0);

        run = Couple(body: true, 7, 275, Nobody);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 8 * Hour) run.Host.Cycle(run.Service);
        Assert.False(Groceries.HasStallNow(run.World, FairOf(run.World)));
        Assert.Contains(Groceries.StoreOffers(run.World, run.Marina, run.World.CurrentDate.TotalMilliseconds), o => o.Type == 7); // o jogador também não sabe de longe
    }

    /// <summary>Quem vende aparece no retrato ao lado da mesa, não em cima do freguês, e está fora de casa trabalhando.</summary>
    [Fact]
    public void The_seller_is_seen_beside_the_table()
    {
        var run = Couple(body: false, 7, 275);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 8 * Hour) run.Host.Cycle(run.Service);
        var world = run.World;
        var state = LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, world.ActiveCities().Single().Id.ToString()));
        var table = Assert.Single(Assert.Single(state.Fairs).Stalls);
        var seller = world.Npcs.Single(n => PastimeOuting.Of(world, n) is { Place: FairSellers.Selling });
        var drawn = state.Npcs.Single(n => n.Id == seller.Id);
        Assert.NotEqual(table.Cell, drawn.Location);
        Assert.Equal(1, Math.Max(Math.Abs(table.Cell.X - drawn.Location.X), Math.Abs(table.Cell.Y - drawn.Location.Y)));
        Assert.Equal("stall", drawn.ActionTarget?.Kind);
    }

    /// <summary>O jogador compra a pé na barraca: metade vai na hora para quem vende, e nenhuma moeda nasce nem some.</summary>
    [Fact]
    public void What_the_player_buys_at_the_stall_pays_the_seller()
    {
        var run = Couple(body: false, 7, 275);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 8 * Hour) run.Host.Cycle(run.Service);
        var world = run.World;
        var fair = FairOf(world);
        var seller = world.Npcs.Single(n => PastimeOuting.Of(world, n) is { Place: FairSellers.Selling });
        var buyer = world.Npcs.First(n => n.Id != seller.Id && n.IsAlive);
        long till = fair.Treasury.Amount, wallet = seller.Wallet.Amount;
        FairSellers.PlayerBought(world, buyer, fair, 10);
        Assert.Equal((till - 5, wallet + 5), (fair.Treasury.Amount, seller.Wallet.Amount));
    }

    /// <summary>A mesma semente dá o mesmo sábado, e o mundo salvo no meio da feira segue igual.</summary>
    [Fact]
    public void The_same_seed_gives_the_same_fair_and_a_save_in_the_middle_goes_on_the_same()
    {
        string At(bool save)
        {
            var run = Couple(body: false, 7, 280);
            while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 9 * Hour) run.Host.Cycle(run.Service);
            if (save) Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(run.World))));
            while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 14 * Hour) run.Host.Cycle(run.Service);
            return WorldSnapshot.CanonicalHash(run.World);
        }

        Assert.Equal(At(false), At(true));
    }

    /// <summary>O mundo gravado antes da issue (sem quem venda no dado, sem os campos da ida no JSON) reabre com o hash de quem nunca o teve, e a feira dele abre sozinha.</summary>
    [Fact]
    public void A_world_saved_before_the_issue_reopens_to_the_same_canonical_hash()
    {
        var run = Couple(body: false, 7, 275);
        while (run.World.CurrentDate.TotalMilliseconds < 5 * Day + 9 * Hour) run.Host.Cycle(run.Service);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(run.World))!;
        Assert.Equal(["AtMs", "Earned", "Sellers"], Strip(saved).Distinct().Order()); // (a primeira barraca é a 0, que não se grava)
        string before = saved.ToJsonString();
        var reopened = WorldSnapshot.Deserialize(before);
        string hash = WorldSnapshot.CanonicalHash(reopened);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(reopened))));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(Database(reopened)));
        Assert.DoesNotMatch("\"Sellers\":", WorldSnapshot.Serialize(reopened)); // reaberto, não ganha campo nenhum
        Assert.Equal(WorldSnapshot.CanonicalHash(run.World), WorldSnapshot.CanonicalHash(Database(run.World))); // e o mundo novo volta inteiro do formato do banco
        Assert.Equal(4, FairGround.StallsOf(reopened, FairOf(reopened)).Count); // e a feira dele abre sozinha, como antes

        // o hash original: o mundo que nunca teve o bloco
        var fresh = JsonNode.Parse(WorldSnapshot.Serialize(Couple(body: false, 7, 275).World))!;
        Assert.Equal(["Sellers"], Strip(fresh).Distinct());
        var never = Couple(body: false, 7, 275, root => SandboxFixtures.Shopping349(root)["groceries"]!["stores"]!.AsArray().Select(x => x!["fair"]).First(f => f is not null)!.AsObject().Remove("sellers")).World;
        Assert.Equal(WorldSnapshot.CanonicalHash(never), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(fresh.ToJsonString())));

        static WorldState Database(WorldState w) => LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(w, out _));

        static List<string> Strip(JsonNode? node, bool outing = false)
        {
            var gone = new List<string>();
            if (node is JsonObject o)
                foreach (var (key, value) in o.ToList())
                    if (key == "Sellers" || outing && key is "AtMs" or "Stall" or "Earned" && outing) { gone.Add(key); o.Remove(key); }
                    else gone.AddRange(Strip(value, key == "Outings"));
            else if (node is JsonArray a) foreach (var item in a) gone.AddRange(Strip(item, outing));
            return gone;
        }
    }

    [Theory]
    [InlineData("cut", 1.5, "fair.sellers.cut")]
    [InlineData("homesPerStall", 0, "fair.sellers.homesPerStall")]
    [InlineData("minHours", 0, "fair.sellers.minHours")]
    [InlineData("chance", 2, "fair.sellers.chance")]
    public void A_wrong_value_is_refused_with_the_path_of_the_field(string field, double value, string path)
    {
        var root = SandboxFixtures.Parse();
        Sellers(root, s => s[field] = value);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(path, loaded.Error);
    }
}
