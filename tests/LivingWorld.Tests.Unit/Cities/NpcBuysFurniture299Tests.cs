using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#299 (AD-330): a casa compra e arruma móvel por conta própria quando sente uma falta clara, pela mesma regra do jogador (os verbos do modo comprar) e com o próprio dinheiro acima da
/// reserva: a peça quebrada cujo conserto sai mais caro que uma nova (a geladeira de 40 com conserto de 60), o quarto que ficou sem o básico (a beleza relativa do cômodo), a aspiração de conforto; a troca só
/// é comprada se a peça nova couber no lugar da velha (antes, o fogão novo que não cabia ficava no depósito com o dinheiro gasto).</summary>
public class NpcBuysFurniture299Tests
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;

    /// <summary>O plano do catálogo só com o desejo <paramref name="goalId"/>, decidido sem sorteio (chance 100, sem traços).</summary>
    private static Action<JsonObject> Only(string goalId, Action<JsonObject>? goals = null) => root =>
    {
        var all = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = JsonNode.Parse(all["DayPlan"]!.ToJsonString())!.AsObject();
        var g = plan["goals"]!.AsObject();
        var item = JsonNode.Parse(g["items"]!.AsArray().Single(i => i!["id"]!.GetValue<string>() == goalId)!.ToJsonString())!.AsObject();
        item["chance"] = 100;
        item["traits"] = new JsonObject();
        g["items"] = new JsonArray(item);
        goals?.Invoke(g);
        root["DayPlan"] = plan;
    };

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static long Evening(WorldState world) => world.CurrentDate.TotalMilliseconds / DayMs * DayMs + 19 * Hour + 5 * 60_000L;

    /// <summary>O olhar das compras é de quem está de pé e descansado (o teste salta o relógio sem viver as horas).</summary>
    private static bool GoalsAt(WorldState world, Npc npc, long nowMs)
    {
        npc.SetSleep(90, nowMs / Hour);
        return HomePlan.Goals(world, Ctx(world), npc, nowMs);
    }

    private static Building HomeOf(WorldState world, Npc npc) => world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;

    private static int PlacedOf(WorldState world, Building home, string id) => HomeFurniture.Of(home, world.ObjectCatalog!).Count(p => p.Spot is not null && p.Id == id);

    /// <summary>A geladeira da casa de <paramref name="npc"/> quebra agora (o registro da quebra pelo desgaste das horas ligada, #428: o técnico vem em 30 h e cobra o conserto do dado).</summary>
    private static void BreakFridge(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var house = FoodSpoilage.Open(world, world.FindHousehold(npc.Household!.Value)!, now)!;
        var rule = FurnitureWear.RulesOf(world)!.Item("fridge")!;
        var home = world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;
        int piece = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Spot is not null && p.Id == "fridge");
        (house.Broken ??= []).Add(new BrokenStorage { Object = "fridge", UntilMs = now + (long)(rule.RepairHours * Hour), Cost = rule.RepairCost, Piece = piece });
    }

    private static void Drain(WorldState world, Npc npc)
    {
        foreach (var m in world.FindHousehold(npc.Household!.Value)!.Members)
            if (world.FindNpc(m) is { } member && member.Wallet.Amount > 0) Assert.True(member.TryDebitWallet(member.Wallet).IsSuccess);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // #1366: de aluguel, a peça do locador também dá lugar à nova
    public void A_broken_fridge_whose_repair_costs_more_than_a_new_one_is_replaced_the_broken_one_goes_to_the_trash_and_the_repair_is_never_paid(bool rented)
    {
        var run = Couple(body: false, startHour: 3, seed: 2991, edit: Only("broken-fridge"));
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        long household = marina.Household!.Value.Value;
        if (rented) world.CareersLedger().SetTenancy(household, -1);
        BreakFridge(world, marina);
        Assert.True(world.ObjectCatalog!.Home!.Item("fridge")!.Price < FoodSpoilage.RepairCostOf(world, household, "fridge"), "o dado: o conserto sai mais caro que uma geladeira nova");

        Assert.True(GoalsAt(world, marina, Evening(world)));
        var order = Assert.Single(home.Edit!.Parcels, p => p.Buyer is not null);
        Assert.Equal("fridge", order.Id);
        long stop = world.CurrentDate.TotalMilliseconds + 24 * Hour; // o entregador traz no mesmo dia; o técnico só viria em 30 h
        while (world.CurrentDate.TotalMilliseconds < stop && home.Edit.Parcels.Any(p => p.Seq == order.Seq)) run.Host.Cycle(run.Service);

        Assert.DoesNotContain(home.Edit.Parcels, p => p.Seq == order.Seq); // entregue e posta no lugar
        Assert.Equal(1, PlacedOf(world, home, "fridge")); // a quebrada saiu (descartada), a nova ficou
        Assert.Null(FoodSpoilage.RepairCostOf(world, household, "fridge")); // o técnico não vem mais
        Assert.DoesNotContain(world.Careers!.Notices, n => n.Household == household && n.Kind == "food-fixed");
    }

    [Fact]
    public void Without_money_above_the_reserve_or_without_the_lack_nothing_is_bought_and_the_broken_fridge_waits_for_the_repair()
    {
        var broke = Couple(body: false, startHour: 3, seed: 2992, edit: Only("broken-fridge"));
        BreakFridge(broke.World, broke.Marina);
        Drain(broke.World, broke.Marina);
        Assert.False(GoalsAt(broke.World, broke.Marina, Evening(broke.World)));
        Assert.Empty(HomeOf(broke.World, broke.Marina).Edit?.Parcels ?? []);
        Assert.NotNull(FoodSpoilage.RepairCostOf(broke.World, broke.Marina.Household!.Value.Value, "fridge"));

        var whole = Couple(body: false, startHour: 3, seed: 2992, edit: Only("broken-fridge")); // com dinheiro e a geladeira inteira: nenhuma falta
        whole.Marina.CreditWallet(new Money(5000));
        Assert.False(GoalsAt(whole.World, whole.Marina, Evening(whole.World)));
        Assert.Empty(HomeOf(whole.World, whole.Marina).Edit?.Parcels ?? []);
    }

    [Fact]
    public void The_shop_does_not_buy_back_a_broken_piece_and_discarding_it_cancels_the_repair_for_the_player_too()
    {
        var run = Couple(body: false, startHour: 3, seed: 2993);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        int fridge = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Spot is not null && p.Id == "fridge");
        Assert.True(HomeCommands.Check(world, marina, home.Id.Value, $"sell:{fridge}").IsSuccess); // inteira, a loja recompra
        BreakFridge(world, marina);
        var sell = HomeCommands.Check(world, marina, home.Id.Value, $"sell:{fridge}");
        Assert.False(sell.IsSuccess);
        Assert.Contains("quebrada", sell.Error);
        Assert.True(HomeCommands.Apply(world, Ctx(world), marina, home.Id.Value, $"discard:{fridge}").IsSuccess);
        Assert.Null(FoodSpoilage.RepairCostOf(world, marina.Household!.Value.Value, "fridge"));
    }

    [Fact]
    public void A_plain_bedroom_and_the_aspiration_are_lacks_read_from_the_world_and_the_rug_put_in_the_bedroom_ends_the_first()
    {
        var run = Couple(body: false, startHour: 3, seed: 2994);
        var (world, marina) = (run.World, run.Marina);
        var home = HomeOf(world, marina);
        var catalog = world.ObjectCatalog!;
        var plain = new PlanClause("beauty", "quarto", Below: 0.5); // o dado do bare-bedroom
        Assert.False(FurnitureLack.Holds(world, marina, home, catalog, plain)); // a cama, o criado-mudo e o guarda-roupa: o quarto de partida não falta nada (a casa não compra tapete na primeira noite)
        Assert.True(FurnitureLack.Holds(world, marina, home, catalog, new PlanClause("beauty", "quarto", Below: 2))); // a mesma medida, outra faixa
        Assert.False(FurnitureLack.Holds(world, marina, home, catalog, new PlanClause("beauty", "sala", Below: 2))); // a sala já tem o que olhar
        int wardrobe = HomeFurniture.Of(home, catalog).ToList().FindIndex(p => p.Spot is not null && p.Id == "wardrobe");
        Assert.True(HomeCommands.Apply(world, Ctx(world), marina, home.Id.Value, $"discard:{wardrobe}").IsSuccess);
        Assert.True(FurnitureLack.Holds(world, marina, home, catalog, plain)); // sem o guarda-roupa o quarto ficou vazio

        marina.CreditWallet(new Money(500));
        var ctx = Ctx(world);
        Assert.True(HomeCommands.Apply(world, ctx, marina, home.Id.Value, "buy:rug").IsSuccess);
        int seq = home.Edit!.Parcels.Last().Seq;
        int at = home.Edit.Parcels.FindIndex(p => p.Seq == seq);
        home.Edit.Parcels[at] = home.Edit.Parcels[at] with { Where = "depot" }; // trazido para casa
        home.Edit.Touch();
        world.TouchBuildings();
        Assert.True(HomeCommands.Apply(world, ctx, marina, home.Id.Value, $"autoplace:{seq}:quarto").IsSuccess);
        Assert.False(FurnitureLack.Holds(world, marina, home, catalog, plain));

        string mine = MoodMechanic.AspirationOf(world, marina)!.Id;
        Assert.True(FurnitureLack.Holds(world, marina, home, catalog, new PlanClause("aspiration", mine)));
        Assert.False(FurnitureLack.Holds(world, marina, home, catalog, new PlanClause("aspiration", mine == "comfort" ? "romance" : "comfort")));
    }

    [Fact]
    public void A_replacement_is_bought_only_if_the_new_piece_fits_where_the_old_one_stands()
    {
        // #468: a casa apertada é a da planta antiga (a de hoje, em metros reais, tem lugar para os dois fogões)
        var run = Couple(body: false, startHour: 3, seed: 2995, edit: r => { SmallMaps.OldNeighborhood(r); Only("better-stove")(r); });
        var world = run.World;
        var catalog = world.ObjectCatalog!;
        bool Fits(Building b)
        {
            int old = HomeFurniture.Of(b, catalog).ToList().FindIndex(p => p.Spot is not null && p.Id == "stove");
            return HomeFit.Nearest(b, catalog, catalog.Home!, "stove-pro", 0, null, 0, null, ignore: old) is not null;
        }

        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var tight = (Npc: tomas, Home: HomeOf(world, tomas));
        var roomy = (Npc: run.Marina, Home: HomeOf(world, run.Marina));
        foreach (var (npc, _) in new[] { tight, roomy }) npc.CreditWallet(new Money(5000));
        foreach (var (npc, _) in new[] { tight, roomy }) FurnitureWear424Tests.Age(world, npc, "stove", 0.8); // #424: o desejo vem do fogão gasto: os dois fogões já cansados, só o lugar decide
        var ctx = Ctx(world);
        Assert.True(Fits(tight.Home)); // a casa do marceneiro como veio: cabe
        foreach (var (buy, old) in new[] { ("bookshelf", (string?)null), ("bed-deluxe", "bed") }) // o que ele comprou nos dias 0 e 7 da semente 11, posto pela mesma regra do plano
        {
            Assert.True(HomeCommands.Apply(world, ctx, tomas, tight.Home.Id.Value, $"buy:{buy}").IsSuccess);
            var p = tight.Home.Edit!.Parcels.Last();
            tight.Home.Edit.Parcels[^1] = p with { Where = "depot" };
            tight.Home.Edit.Touch();
            world.TouchBuildings();
            if (old is not null)
                Assert.True(HomeCommands.Apply(world, ctx, tomas, tight.Home.Id.Value, $"sell:{HomeFurniture.Of(tight.Home, catalog).ToList().FindIndex(x => x.Spot is not null && x.Id == old)}").IsSuccess);
            Assert.True(HomeCommands.Apply(world, ctx, tomas, tight.Home.Id.Value, $"autoplace:{p.Seq}").IsSuccess);
        }

        Assert.False(Fits(tight.Home), "com a estante e a cama grande, o fogão profissional não cabe mais no lugar do velho");
        Assert.True(Fits(roomy.Home));
        Assert.False(GoalsAt(world, tight.Npc, Evening(world)));
        Assert.DoesNotContain(tight.Home.Edit?.Parcels ?? [], p => p.Id == "stove-pro");
        Assert.True(GoalsAt(world, roomy.Npc, Evening(world))); // controle: onde cabe, a troca é comprada
        Assert.Contains(roomy.Home.Edit!.Parcels, p => p.Id == "stove-pro" && p.Buyer is not null);
    }

    [Fact]
    public void The_loader_refuses_the_lack_clauses_without_what_they_measure()
    {
        foreach (var (clause, hint) in new[] { ("{\"kind\":\"broken\"}", "broken"), ("{\"kind\":\"aspiration\"}", "aspiration"), ("{\"kind\":\"beauty\",\"id\":\"quarto\"}", "beauty") })
        {
            var root = SandboxFixtures.Parse();
            Only("bare-bedroom", g => g["items"]![0]!["when"] = new JsonArray(JsonNode.Parse(clause)))(root);
            var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains(hint, loaded.Error);
        }
    }

    internal sealed record Long(int Placed, int Bought, int Strangers, int Starved);

    /// <summary>60 dias do sandbox: os pedidos do plano (o comprador, que paga), os postos no lugar e, por compra, se a casa atrasou uma conta ou foi ao mercado sem dinheiro para o fresco nos 7 dias
    /// seguintes (a compra não pode tirar a comida nem a conta). <paramref name="desires"/> falso: o plano sem desejos (nenhuma falta), o controle.</summary>
    internal static Long Measure(ulong seed, bool desires)
    {
        var run = Couple(body: false, 7, seed, desires ? null : root =>
        {
            Only("bare-bedroom", g => g["items"] = new JsonArray())(root);
            Making304Tests.Off(root); // #304: sem a peça inventada, que traz o seu próprio desejo
        });
        var world = run.World;
        var seen = new Dictionary<(long Home, int Seq), (string Id, long Household, long Day)>();
        var placed = new HashSet<(long, int)>();
        var trouble = new List<(long Household, long Day)>();
        int strangers = 0;
        Live(run, 60, w =>
        {
            long day = w.CurrentDate.TotalMilliseconds / DayMs;
            foreach (var h in w.Households)
            {
                if (h.Dwelling is not { } d || w.FindBuilding(d) is not { } b) continue;
                var parcels = b.Edit?.Parcels ?? [];
                foreach (var p in parcels)
                    if (p.Buyer is { } buyer && !(p.Paid == 0 && w.Makings?.Kinds.Any(k => k.Id == p.Id && k.Inventor == buyer) == true) // #304: o protótipo que o inventor leva da bancada não é compra (ele pagou o material)
                        && seen.TryAdd((b.Id.Value, p.Seq), (p.Id, h.Id.Value, day)) && (!h.Members.Contains(new NpcId(buyer)) || p.Paid < w.ObjectCatalog!.Home!.Item(p.Id)!.Price))
                        strangers++; // quem pagou é da casa, pelo preço da loja
                foreach (var ((home, seq), _) in seen)
                    if (home == b.Id.Value && !placed.Contains((home, seq)) && parcels.All(p => p.Seq != seq)) placed.Add((home, seq));
                if (w.Food?.Of(h.Id.Value) is { Trip: { Done: true } t } && t.Basic + t.OnTab > 0) trouble.Add((h.Id.Value, day));
                if (w.Careers?.Bills is { } bills && bills.Any(x => x.Household == h.Id.Value && (x.Fee > 0 || x.Cut))) trouble.Add((h.Id.Value, day));
            }
        });
        int starved = seen.Values.Count(s => trouble.Any(t => t.Household == s.Household && t.Day >= s.Day && t.Day <= s.Day + 7));
        return new Long(placed.Count, seen.Count, strangers, starved);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void In_sixty_days_every_seed_has_households_that_buy_and_place_furniture_alone_with_their_own_money_and_no_meal_or_bill_suffers()
    {
        ulong[] seeds = [275, 11, 280];
        var after = seeds.Select(s => Measure(s, desires: true)).ToList();
        var control = seeds.Select(s => Measure(s, desires: false)).ToList();
        for (int i = 0; i < seeds.Length; i++)
        {
            Assert.True(after[i].Placed >= 1, $"semente {seeds[i]}: nenhuma casa pôs um móvel comprado por conta própria ({after[i]})");
            Assert.Equal(0, after[i].Strangers); // pago por quem é da casa, pelo preço da loja
            Assert.Equal(0, after[i].Starved); // nem conta atrasada nem a comida no aperto na semana da compra
            Assert.Equal(0, control[i].Bought); // sem falta, nenhuma compra: nada nasce por regra
        }
    }
}
