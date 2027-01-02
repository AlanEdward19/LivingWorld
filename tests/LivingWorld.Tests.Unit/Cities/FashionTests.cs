using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1534: a roupa de hoje. Cada conjunto é feito de peças do dado, escolhidas pelo gosto, pela renda e pelo tempo; a loja tem arara, preço e estoque; o uniforme é o do ofício; o jogador compra, veste e devolve.</summary>
public class FashionTests
{
    private static readonly ResourceType Cloth = new(47);

    private static (WorldState World, WorldClock Clock) City(Action<JsonObject>? edit = null)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "porto-aurora.json")))!.AsObject();
        edit?.Invoke(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static string Look(Garment g) => string.Join("+", g.Parts!.Select(p => p.Piece + p.Color + p.Print));
    private static IEnumerable<Garment> Outs(Npc n) => n.Wardrobe!.Items.Where(g => g.Kind == "out");

    [Fact]
    public void People_side_by_side_wear_different_things_by_age_income_and_taste_and_the_same_seed_dresses_them_the_same()
    {
        var (world, _) = City();
        var rules = Fashion.Rules(world)!;
        var people = world.Npcs.Where(n => n.Wardrobe is not null).ToList();
        Assert.All(people, n => Assert.All(n.Wardrobe!.Items, g => Assert.NotNull(g.Parts)));
        var looks = people.Select(n => Look(Outs(n).First())).ToList();
        Assert.True(looks.Distinct().Count() >= looks.Count * 0.95, $"{looks.Distinct().Count()} roupas diferentes em {looks.Count} pessoas");
        foreach (var n in people)
            foreach (var part in n.Wardrobe!.Items.SelectMany(g => g.Parts!))
                if (rules.Find(part.Piece) is { Ages: { } ages }) Assert.InRange(n.AgeYears(world.CurrentDate), ages[0], ages[1]);

        double Price(Func<double, bool> who) => people.Where(n => n.AgeYears(world.CurrentDate) >= 20 && who(Fashion.Means(world, n))).SelectMany(Outs).SelectMany(g => g.Parts!).Average(p => rules.Find(p.Piece)!.Price);
        Assert.True(Price(m => m >= 400) > Price(m => m < 150) * 1.1, $"quem ganha bem veste {Price(m => m >= 400):0.0}, quem ganha pouco {Price(m => m < 150):0.0}");

        Assert.Equal(looks, City().World.Npcs.Where(n => n.Wardrobe is not null).Select(n => Look(Outs(n).First())));
    }

    [Fact]
    public void The_racks_hold_what_the_stock_allows_change_by_the_week_and_each_store_sells_its_own_kind()
    {
        var (world, _) = City();
        var rules = Fashion.Rules(world)!;
        Workplace Store(int type) => world.Workplaces.Single(w => w.LocationType.Id == type);
        IReadOnlyList<RackItem> Racks(int type, long day = 0) => Fashion.Racks(world, rules, Store(type), 47, day * 24 * WorldMillis.PerHour);
        Assert.NotEmpty(Racks(310));
        Assert.All(Racks(313), r => Assert.Equal("calcado", r.Piece.Tag));
        Assert.All(Racks(312), r => Assert.InRange(r.Condition, 40, 75)); // o brechó vende usada
        Assert.Equal((long)Math.Round(rules.Find("camiseta")!.Price * 2.2 * (world.Neighborhoods?.At(Store(311).Location)?.Prices ?? 1)), Racks(311).First(r => r.Piece.Id == "camiseta").Price); // a loja cara, com a etiqueta do bairro dela (#1367)
        Assert.Equal(Racks(310).Select(r => (r.Piece.Id, r.Color, r.Print)), Racks(310, 3).Select(r => (r.Piece.Id, r.Color, r.Print)));
        Assert.NotEqual(Racks(310).Select(r => (r.Piece.Id, r.Color, r.Print)), Racks(310, 8).Select(r => (r.Piece.Id, r.Color, r.Print)));
        Store(310).Withdraw(Cloth, Store(310).Stock[Cloth] - 3);
        Assert.Equal(3, Racks(310).Count);
        Store(310).Withdraw(Cloth, 3);
        Assert.Empty(Racks(310));
    }

    /// <summary>Duas semanas de cidade, sem comando nenhum: gente compra nas lojas, a roupa comprada vai ao guarda-roupa, o estoque cai e volta, e cada ofício com uniforme o recebe.</summary>
    [Fact]
    public void In_two_weeks_residents_buy_at_the_stores_the_shelves_are_filled_again_and_each_trade_wears_its_uniform()
    {
        var (world, clock) = City();
        var rules = Fashion.Rules(world)!;
        var stores = world.Workplaces.Where(w => rules.StoreOf(w.LocationType.Id) is not null).ToList();
        var last = stores.ToDictionary(w => w.Id, w => w.Stock.GetValueOrDefault(Cloth));
        int sold = 0, filled = 0, shoes = 0;
        bool seen = false;
        for (int h = 0; h < 14 * 24; h++)
        {
            clock.Run(world, 1);
            foreach (var w in stores)
            {
                long now = w.Stock.GetValueOrDefault(Cloth);
                if (now < last[w.Id]) (sold, shoes) = (sold + 1, shoes + (w.LocationType.Id == 313 ? 1 : 0));
                seen |= PlacePantry.Attended(world, w) && world.Npcs.Any(n => n.IsAlive && n.CurrentLocation == w.Location && world.Careers!.JobOf(n.Id.Value)?.Employer == w.Id.Value);
                if (now > last[w.Id]) filled++;
                last[w.Id] = now;
            }
        }

        Assert.True(sold > 5 && filled > 0 && shoes > 0, $"vendas {sold} (calçados {shoes}), reposições {filled}");
        Assert.True(seen, "nenhum atendente na loja");
        var bought = world.Npcs.Where(n => n.Wardrobe is not null).SelectMany(n => n.Wardrobe!.Items).Where(g => g.Parts?.Any(p => p.Paid > 0) == true).ToList();
        Assert.NotEmpty(bought);
        foreach (var n in world.Npcs.Where(n => n.IsAlive && n.Wardrobe is not null))
            foreach (var g in n.Wardrobe!.Items.Where(g => g.Kind == "uniform" && g.Id == n.Wardrobe.Worn))
                if (Fashion.Uniform(world, n, rules) is { } own) Assert.Equal(own.Select(p => p.Piece), g.Parts!.Select(p => p.Piece));
        Assert.Contains(world.Npcs.Where(n => world.Careers!.JobOf(n.Id.Value)?.Career == "enfermagem").SelectMany(n => n.Wardrobe!.Items), g => g.Parts?.Any(p => p.Piece == "jaleco") == true);
    }

    [Fact]
    public void A_suit_helps_the_interview_and_beach_clothes_hurt_it_and_a_wool_sweater_warms()
    {
        var run = Couple(body: false, 10, 275);
        long now = run.World.CurrentDate.TotalMilliseconds;
        double Factor(params string[] pieces) { Wear(run.Rafael, now, pieces); return Wardrobe.InterviewFactor(run.World, run.Rafael, now); }
        double suit = Factor("terno", "sapato-social"), beach = Factor("regata", "bermuda", "chinelo");
        Assert.True(suit > 1 && beach < 1, $"terno {suit:0.00}, praia {beach:0.00}");
        Wear(run.Rafael, now, "terno", "sapato-social");
        // a boa impressão: o laço de quem ouve sobe na conversa, só enquanto mal se conhecem
        var heard = run.World.Relationships[new LivingWorld.Domain.Population.Family.RelationshipKey(run.Marina.Id, run.Rafael.Id)];
        heard.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Affection, -heard.Affection);
        foreach (var need in run.Rafael.ExtraNeeds!.Keys.ToList()) LivingWorld.Simulation.Objects.HomeLife.Add(run.World, run.Rafael, need, 100, now); // de banho tomado: só a roupa pesa
        HomeLife.WeighBond(run.World, run.Rafael, run.Marina, now);
        Assert.Equal(0.4, heard.Affection, 6);
        Wear(run.Rafael, now, "regata", "bermuda", "chinelo");
        HomeLife.WeighBond(run.World, run.Rafael, run.Marina, now);
        Assert.Equal(0.4, heard.Affection, 6);
        Wear(run.Rafael, now, "terno", "sapato-social");
        heard.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Affection, 40);
        HomeLife.WeighBond(run.World, run.Rafael, run.Marina, now);
        Assert.Equal(40.4, heard.Affection, 6);
        var rules = Fashion.Rules(run.World)!;
        Wear(run.Rafael, now, "camiseta", "calca-jeans");
        double thin = Fashion.WarmthC(rules, run.Rafael.Wardrobe!.WornGarment!);
        Wear(run.Rafael, now, "sueter", "calca-jeans");
        Assert.Equal(thin + 5, Fashion.WarmthC(rules, run.Rafael.Wardrobe!.WornGarment!), 6);
        // agasalhada demais, incomoda; cada suéter são cinco graus
        string[] piled = ["sueter", "sueter", "sueter", "sueter", "sueter", "sueter", "sueter", "sueter"];
        Wear(run.Rafael, now, piled);
        double stuffy = Wardrobe.Measure(run.World, run.Rafael, "heat", now)!.Value;
        Assert.True(stuffy > 5, $"{stuffy}");
        Wear(run.Rafael, now, piled[1..]);
        Assert.Equal(stuffy - 5, Wardrobe.Measure(run.World, run.Rafael, "heat", now)!.Value, 6);
    }

    private static void Wear(Npc npc, long now, params string[] pieces)
    {
        var w = npc.Wardrobe!;
        npc.SetWardrobe(w with { WornSinceMs = now, Items = [.. w.Items.Select(g => g.Id == w.Worn ? g with { WornMs = 0, Condition = 100, Parts = [.. pieces.Select(p => new GarmentPart(p, "31527a", "M"))] } : g)] });
    }

    /// <summary>Marina entra na loja, compra uma peça da arara (o dinheiro e o estoque mudam), veste no provador, e devolve outra sem uso; o que não está à venda ali é recusado.</summary>
    [Fact]
    public void A_change_the_player_gave_up_on_does_not_dress_the_body_later()
    {
        var run = Couple(body: false, 23, 275);
        var (world, marina, now) = (run.World, run.Marina, run.World.CurrentDate.TotalMilliseconds);
        run.Host.Cycle(run.Service);
        Wear(marina, now, "terno", "sapato-social");
        var w = marina.Wardrobe!;
        int suit = w.Worn;
        marina.SetWardrobe(w with { Items = [.. w.Items.Select(g => g.Id == suit ? g with { Place = GarmentPlace.Closet } : g)], Worn = -1, WornSinceMs = -1, Chosen = suit }); // mandou vestir o terno e parou no caminho
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        Assert.NotNull(Wardrobe.TryDress(world, ctx, marina, now, forBed: true));
        Assert.Null(marina.Wardrobe!.Chosen);
    }

    [Fact]
    public void The_player_buys_what_hangs_on_the_rack_wears_it_and_returns_another_piece()
    {
        var run = Couple(body: false, 11, 275);
        var (world, marina) = (run.World, run.Marina);
        var store = world.Workplaces.Single(w => w.LocationType.Id == 310);
        Assert.NotNull(FashionShop.PanelFor(world, marina, store.Building, "Loja")); // sem empregado, o dono atende
        world.Careers!.Jobs.RemoveAll(j => j.Npc == run.Rafael.Id.Value);
        var hired = CareerWork.Hire(world, run.Rafael, "moda", 0, store, world.CurrentDate.TotalMilliseconds);
        Assert.True(hired.IsSuccess, hired.Error);
        Assert.Null(FashionShop.PanelFor(world, marina, store.Building, "Loja")); // com empregado que ainda não chegou, não se compra
        for (int i = 0; i < 48 && !PlacePantry.Attended(world, store); i++) run.Clock.Run(world, 1);
        Assert.Equal(store.Location, run.Rafael.CurrentLocation); // o atendente está na loja, à vista
        marina.CreditWallet(new Money(500));
        Wear(marina, world.CurrentDate.TotalMilliseconds, "camiseta", "calca-jeans", "tenis");
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        FashionPanel Panel() => FashionShop.PanelFor(world, marina, store.Building, "Loja")!.Value.Panel;
        var (money, stock) = (marina.Wallet.Amount, store.Stock[Cloth]);
        var top = Panel().Racks.First(r => r.Slot == "top" && r.Name != "Camiseta");
        Assert.Null(FashionShop.Apply(world, ctx, marina, store.Id.Value, top.Verb).Error);
        Assert.Equal((money - top.Price, stock - 1), (marina.Wallet.Amount, store.Stock[Cloth]));

        Assert.Null(FashionShop.Apply(world, ctx, marina, store.Id.Value, Panel().Spare.Single().Verb).Error);
        var worn = Wardrobe.View(world, marina, world.CurrentDate.TotalMilliseconds)!.Parts!;
        Assert.Contains(worn, p => p.Name == top.Name && p.Color == top.Color); // no corpo, na cor da arara
        Assert.Equal("Camiseta", Panel().Spare.Single().Name); // a que ela vestia ficou solta
        Assert.Null(Panel().Spare.Single().Return); // e essa a loja não compra

        var shoes = Panel().Racks.First(r => r.Slot == "feet");
        Assert.Null(FashionShop.Apply(world, ctx, marina, store.Id.Value, shoes.Verb).Error);
        var (paid, left) = (marina.Wallet.Amount, store.Stock[Cloth]);
        Assert.Null(FashionShop.Apply(world, ctx, marina, store.Id.Value, Panel().Spare.Single(s => s.Return is not null).Return!).Error);
        Assert.Equal((paid + shoes.Price, left + 1), (marina.Wallet.Amount, store.Stock[Cloth]));
        Assert.NotNull(FashionShop.Apply(world, ctx, marina, store.Id.Value, "buy:terno:000000:").Error);
        Assert.NotNull(FashionShop.Apply(world, ctx, marina, store.Id.Value, "swap:99").Error);
    }

    [Fact]
    public void A_world_without_the_fashion_catalog_keeps_the_old_clothes_and_a_wrong_piece_is_told()
    {
        var (world, _) = City(root => { var extends = root["CatalogExtends"]!.AsArray(); extends.Remove(extends.First(n => (string)n! == "fashion")); root["CareerStart"] = new JsonArray(); });
        Assert.All(world.Npcs.Where(n => n.Wardrobe is not null).SelectMany(n => n.Wardrobe!.Items), g => Assert.Null(g.Parts));

        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "sandbox-casal.json")))!.AsObject();
        root["Clothes"] = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone();
        root["Clothes"]!["fashion"] = JsonNode.Parse("""{"pieces": [{"id": "kilt", "name": "Kilt", "slot": "perna", "kinds": ["out"], "price": 9, "colors": ["112233"], "shape": "skirt"}]}""");
        var wrong = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.Contains("Clothes.fashion.pieces", wrong.Error);
        Assert.Contains("slot", wrong.Error);
    }
}
