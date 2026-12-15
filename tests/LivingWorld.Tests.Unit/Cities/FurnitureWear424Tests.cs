using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#424 (AD-331): os móveis gastam e quebram pelo uso, em dado (<c>Wear</c>): a hora de uso soma à vida gasta da peça e a chance de quebrar sobe com o desgaste; a peça gasta ou quebrada muda o uso
/// de verdade (o fogão gasto cozinha mais devagar, o quebrado não cozinha, o chuveiro queimado dá banho frio e rápido, o sofá gasto distrai menos, a cama gasta descansa menos, a descarga quebrada vaza
/// na conta de água); o conserto chega e a casa paga a quem conserta (o caminho da geladeira, #298); o desejo do fogão melhor vem do estado do fogão. A mesma regra para o jogador e o NPC.</summary>
public class FurnitureWear424Tests(ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static Building HomeOf(WorldState world, Npc npc) => world.FindBuilding(world.FindHousehold(npc.Household!.Value)!.Dwelling!.Value)!;

    private static int PieceOf(WorldState world, Building home, string id) => HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Spot is not null && p.Id == id);

    private static WearItem ItemOf(WorldState world, string id) => FurnitureWear.RulesOf(world)!.Item(id)!;

    private static HouseFood HouseOf(WorldState world, Npc npc) => FoodSpoilage.Open(world, world.FindHousehold(npc.Household!.Value)!, world.CurrentDate.TotalMilliseconds)!;

    private static double WearNow(WorldState world, Npc npc, string id)
    {
        var home = HomeOf(world, npc);
        return FurnitureWear.WearOf(world, home, PieceOf(world, home, id), ItemOf(world, id), world.Food?.Of(npc.Household!.Value.Value), world.ObjectCatalog!);
    }

    /// <summary>A peça <paramref name="id"/> da casa de <paramref name="npc"/> com a fração <paramref name="wear"/> da vida já gasta (o registro que o uso escreveria).</summary>
    internal static void Age(WorldState world, Npc npc, string id, double wear)
    {
        var home = HomeOf(world, npc);
        var house = HouseOf(world, npc);
        int piece = PieceOf(world, home, id);
        var list = house.Wear ??= [];
        list.RemoveAll(w => w.Building == home.Id.Value && w.Piece == piece);
        list.Add(new PieceWear { Building = home.Id.Value, Piece = piece, Object = id, Hours = wear * ItemOf(world, id).LifeHours });
        list.Sort((a, b) => a.Building != b.Building ? a.Building.CompareTo(b.Building) : a.Piece.CompareTo(b.Piece));
    }

    /// <summary>A peça <paramref name="id"/> quebra agora (o registro que a quebra pelo uso escreve: o conserto vem em <c>repair.hours</c>).</summary>
    private static void Break(WorldState world, Npc npc, string id)
    {
        var item = ItemOf(world, id);
        long now = world.CurrentDate.TotalMilliseconds;
        (HouseOf(world, npc).Broken ??= []).Add(new BrokenStorage { Object = id, UntilMs = now + (long)(item.RepairHours * Hour), Cost = item.RepairCost, Piece = PieceOf(world, HomeOf(world, npc), id) });
    }

    private static Run Awake(bool body = false, ulong seed = 424)
    {
        var run = Couple(body: body, startHour: 10, seed: seed);
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, run.World.CurrentDate.TotalMilliseconds);
        return run;
    }

    /// <summary>Começa o uso e anda o relógio até ele acabar; devolve quanto o uso em si durou (ms; o corpo do jogador anda até a peça antes).</summary>
    private static long Use(Run run, Npc npc, string obj, string use)
    {
        var world = run.World;
        var home = HomeOf(world, npc);
        ObjectUsage.Stop(world, Ctx(world), npc); // o que o livre-arbítrio começou depois do uso anterior
        var begun = ObjectUsage.Begin(world, Ctx(world), npc, home.Id.Value, PieceOf(world, home, obj), use);
        Assert.True(begun.IsSuccess, begun.Error);
        long took = 0;
        for (int i = 0; i < 600 && npc.BodyTask is { Use: { } u } && u == use; i++)
        {
            if (npc.BodyTask is { Doing: true } doing) took = doing.UntilMs - doing.StartedAtMs;
            run.Clock.Tick(world, 30_000);
        }

        for (int i = 0; i < 4; i++) run.Clock.Tick(world, 30_000); // o corpo fica livre
        return took;
    }

    /// <summary>A higiene de <paramref name="npc"/> em <paramref name="level"/> (o banho dura o que falta para encher).</summary>
    private static void Dirty(WorldState world, Npc npc, double level)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        HomeLife.Add(world, npc, "hygiene", level - HomeLife.Value(world, npc, "hygiene", now)!.Value, now);
    }

    [Fact]
    public void Using_a_piece_adds_its_hours_to_the_wear_and_a_piece_nobody_uses_keeps_the_age_it_came_with()
    {
        var run = Awake();
        var world = run.World;
        double shower = WearNow(world, run.Rafael, "shower"), sofa = WearNow(world, run.Rafael, "sofa");
        Assert.InRange(shower, 0, ItemOf(world, "shower").StartAge); // a peça de partida já veio usada, até a idade do dado
        long took = Use(run, run.Rafael, "shower", "shower");
        Assert.Equal(shower + took / (double)Hour / ItemOf(world, "shower").LifeHours, WearNow(world, run.Rafael, "shower"), 9); // a hora do banho é a hora gasta
        Assert.Equal(sofa, WearNow(world, run.Rafael, "sofa"), 12); // o sofá ninguém usou: o controle
    }

    [Fact]
    public void A_burnt_shower_gives_a_quick_cold_shower_the_repair_comes_paid_by_the_household_to_the_shop_and_the_new_part_is_new()
    {
        var run = Awake();
        var world = run.World;
        Dirty(world, run.Marina, 40);
        long full = Use(run, run.Marina, "shower", "shower");
        Assert.False(MoodMechanic.HasMoment(world, run.Marina, "cold-shower", world.CurrentDate.TotalMilliseconds));
        Break(world, run.Marina, "shower");
        Dirty(world, run.Marina, 40);
        long cold = Use(run, run.Marina, "shower", "shower");
        Assert.True(Math.Abs(cold - full / 2) <= 60_000, $"{full} {cold}"); // o banho frio é rápido (o dado: slow 0,5)
        Assert.True(MoodMechanic.HasMoment(world, run.Marina, "cold-shower", world.CurrentDate.TotalMilliseconds));
        Assert.Contains(FoodSpoilage.ViewOf(world, run.Marina)!.Account.Wear!, w => w.Object == "shower" && w.Broken); // o cliente vê a peça quebrada

        var shop = world.Workplaces.Single(w => w.Stock.ContainsKey(new LivingWorld.Domain.Geography.ResourceType(world.ObjectCatalog!.Home!.Item("shower")!.Resource)));
        long household = run.Marina.Household!.Value.Value;
        var broken = world.Food!.Of(household)!.Broken!.Single(x => x.Object == "shower");
        long now = world.CurrentDate.TotalMilliseconds;
        Assert.True(broken.UntilMs > now); // o conserto ainda não veio: o banho segue frio
        FoodSpoilage.Hourly(world, now);
        Assert.NotNull(FoodSpoilage.RepairCostOf(world, household, "shower"));
        broken.UntilMs = now; // chegou a hora do técnico
        long wallets = run.Marina.Wallet.Amount + run.Rafael.Wallet.Amount, treasury = shop.Treasury.Amount, cost = ItemOf(world, "shower").RepairCost;
        FoodSpoilage.Hourly(world, now);
        Assert.Null(FoodSpoilage.RepairCostOf(world, household, "shower")); // consertado
        Assert.Equal(wallets - cost, run.Marina.Wallet.Amount + run.Rafael.Wallet.Amount); // pago pela própria casa
        Assert.Equal(treasury + cost, shop.Treasury.Amount); // a quem conserta (a loja que vende a peça)
        Assert.Contains(world.Careers!.Notices, n => n.Household == household && n.Kind == "wear-fixed" && n.Amount == cost);
        Assert.True(WearNow(world, run.Marina, "shower") < 1e-9, "a resistência nova é nova");
        Dirty(world, run.Marina, 40);
        Assert.True(Math.Abs(Use(run, run.Marina, "shower", "shower") - full) <= 60_000, "o banho volta a ser quente e inteiro");
    }

    [Fact]
    public void A_worn_stove_cooks_slower_and_a_broken_one_does_not_cook_until_the_repair_for_the_player_too()
    {
        foreach (bool body in new[] { false, true })
        {
            var run = Awake(body);
            var world = run.World;
            run.Marina.CreditWallet(new Money(500));
            var cook = (Npc: body ? run.Marina : run.Rafael, Home: HomeOf(world, run.Rafael));
            Age(world, cook.Npc, "stove", 0.2);
            long fresh = Use(run, cook.Npc, "stove", "cook");
            Age(world, cook.Npc, "stove", 0.7);
            long worn = Use(run, cook.Npc, "stove", "cook");
            Assert.InRange(worn, (long)(fresh * 1.3) - 60_000, (long)(fresh * 1.3) + 60_000); // o dado: slow 1,3
            Break(world, cook.Npc, "stove");
            var refused = ObjectUsage.Begin(world, Ctx(world), cook.Npc, cook.Home.Id.Value, PieceOf(world, cook.Home, "stove"), "cook");
            Assert.False(refused.IsSuccess);
            Assert.True((refused.Error ?? "").Contains("quebrado"), refused.Error);
        }
    }

    [Fact]
    public void A_worn_sofa_entertains_less_and_a_worn_bed_rests_less()
    {
        var run = Awake();
        var world = run.World;
        double FunAfterRelax()
        {
            long now = world.CurrentDate.TotalMilliseconds;
            HomeLife.Add(world, run.Rafael, "fun", -100, now);
            HomeLife.Add(world, run.Rafael, "fun", 20, now);
            var home = HomeOf(world, run.Rafael);
            ObjectUsage.Stop(world, Ctx(world), run.Rafael);
            Assert.True(ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, PieceOf(world, home, "sofa"), "relax").IsSuccess);
            long until = run.Rafael.BodyTask!.UntilMs;
            while (world.CurrentDate.TotalMilliseconds < until) run.Clock.Tick(world, (int)Math.Min(30_000, until - world.CurrentDate.TotalMilliseconds));
            return HomeLife.Value(world, run.Rafael, "fun", until)!.Value;
        }

        Age(world, run.Rafael, "sofa", 0.1);
        double whole = FunAfterRelax();
        Age(world, run.Rafael, "sofa", 0.9);
        double torn = FunAfterRelax();
        Assert.True(torn < whole - 2, $"o sofá rasgado distrai menos ({whole:0.0} → {torn:0.0})");

        Age(world, run.Rafael, "bed", 0.1);
        Assert.Equal(1.0, BedQuality.Factor(world, run.Rafael), 9);
        Age(world, run.Rafael, "bed", 0.7);
        Assert.Equal(0.9, BedQuality.Factor(world, run.Rafael), 9); // o colchão gasto: o dado, worn.rate 0,9
    }

    [Fact]
    public void A_broken_toilet_leaks_into_the_water_bill_until_the_repair()
    {
        double Usage(bool broken)
        {
            var run = Awake();
            var world = run.World;
            long household = run.Marina.Household!.Value.Value;
            if (broken) Break(world, run.Marina, "toilet");
            var bill = world.Careers!.BillOf(household, "agua")!;
            double before = bill.Usage;
            long now = world.CurrentDate.TotalMilliseconds;
            FurnitureWear.Hourly(world, world.FindHousehold(run.Marina.Household!.Value)!, HouseOf(world, run.Marina), now);
            return bill.Usage - before;
        }

        Assert.Equal(0, Usage(broken: false));
        Assert.Equal(0.015, Usage(broken: true), 9); // o dado: leakPerHour da descarga
    }

    [Fact]
    public void The_better_stove_wish_comes_from_the_stove_state()
    {
        var run = Couple(body: false, startHour: 3, seed: 4241);
        var world = run.World;
        var catalog = world.ObjectCatalog!;
        var home = HomeOf(world, run.Marina);
        var wish = catalog.Needs!.DayPlan!.Goals!.Items.Single(i => i.Id == "better-stove");
        var worn = wish.When.Single(c => c.Kind == "worn");
        Age(world, run.Marina, "stove", 0.3);
        Assert.False(FurnitureLack.Holds(world, run.Marina, home, catalog, worn)); // o fogão novo não cansou
        Age(world, run.Marina, "stove", 0.7);
        Assert.True(FurnitureLack.Holds(world, run.Marina, home, catalog, worn)); // o gasto, sim: o motivo do desejo é o estado do fogão
    }

    [Fact]
    public void The_loader_refuses_wear_without_the_house_ledger_or_with_a_wrong_field()
    {
        foreach (var (edit, hint) in new (Action<JsonObject>, string)[]
                 {
                     (r => Wear(r)["items"]![0]!["uses"] = new JsonArray("watch"), "Wear.items[0].uses"),
                     (r => Wear(r)["items"]![0]!["broken"]!["moment"] = "clean", "Wear.items[0].broken.moment"),
                     (r => Wear(r)["items"]![0]!.AsObject().Remove("repair"), "Wear.items[0].repair"),
                 })
        {
            var root = SandboxFixtures.Parse();
            edit(root);
            var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains(hint, loaded.Error);
        }
    }

    private static JsonObject Wear(JsonObject root)
    {
        var wear = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Wear"]!.DeepClone().AsObject();
        root["Wear"] = wear;
        return wear;
    }

    internal sealed record Long(double UsedHours, int Broke, int Fixed, int Replaced, long PaidCoins, long Strangers);

    /// <summary>60 dias do sandbox: as horas de vida gastas pelo uso em todas as casas, as peças quebradas pelo uso, as consertadas (pagas pela própria casa: o aviso do conserto com as moedas) e as
    /// trocadas pelo plano. <paramref name="use"/> falso: o controle, nenhum uso gasta peça alguma (o dado com <c>uses</c> vazio e sem a noite na cama).</summary>
    internal static Long Measure(ulong seed, bool use)
    {
        var run = Couple(body: false, 7, seed, use ? null : root =>
        {
            var items = Wear(root)["items"]!.AsArray();
            items.Add(JsonNode.Parse("""{"object": "washer", "name": "a máquina de lavar", "uses": [], "lifeHours": 650, "wornAt": 2}""")); // #428: a máquina do catálogo da roupa (o pedaço dele não entra: o cenário já declara)
            foreach (var item in items)
            {
                item!["uses"] = new JsonArray();
                item.AsObject().Remove("sleep");
                item.AsObject().Remove("run"); // #428: nem o tempo ligado (a lâmpada acesa, a geladeira gelando)
            }
        });
        var world = run.World;
        var start = new Dictionary<(long, int), double>();
        foreach (var h in world.Households)
        {
            if (h.Dwelling is not { } d || world.FindBuilding(d) is not { } b) continue;
            var pieces = HomeFurniture.Of(b, world.ObjectCatalog!);
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i].Spot is not null && FurnitureWear.RulesOf(world)!.Item(pieces[i].Id) is { } item) start[(b.Id.Value, i)] = FurnitureWear.StartHours(world, b, i, item, world.ObjectCatalog!);
        }

        var broke = new HashSet<(long Household, int Piece, string Object)>();
        var open = new Dictionary<(long Household, int Piece, string Object), long>(); // a quebra esperando o conserto: o último aviso do livro até então
        int fixedCount = 0, replaced = 0;
        long paid = 0, strangers = 0;
        Live(run, 60, w =>
        {
            var notices = w.Careers!.Notices;
            long last = notices.Count > 0 ? notices[^1].Id : -1;
            foreach (var key in open.Keys.ToList())
            {
                if (w.Food!.Of(key.Household)?.Broken?.Any(b => b.Piece == key.Piece && b.Object == key.Object) == true) continue;
                var fix = notices.LastOrDefault(n => n.Id > open[key] && n.Kind == "wear-fixed" && n.Household == key.Household);
                if (fix is not null)
                {
                    fixedCount++;
                    paid += fix.Amount;
                    if (!w.FindHousehold(new HouseholdId(key.Household))!.Members.Contains(new NpcId(fix.Npc))) strangers++;
                }
                else replaced++; // a peça saiu de casa (a troca do plano: a quebrada vai para o lixo, a nova é comprada pelo preço da loja)
                open.Remove(key);
            }

            foreach (var house in w.Food?.Houses ?? [])
                foreach (var b in house.Broken ?? [])
                    if (b.Piece is { } p && broke.Add((house.Household, p, b.Object))) open[(house.Household, p, b.Object)] = last;
        });
        double used = 0;
        foreach (var house in world.Food!.Houses)
            foreach (var wr in house.Wear ?? [])
                used += wr.Hours - start.GetValueOrDefault((wr.Building, wr.Piece));
        return new Long(used, broke.Count, fixedCount, replaced, paid, strangers);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void In_sixty_days_use_wears_the_furniture_a_piece_breaks_and_the_household_repairs_it_with_its_own_money_and_without_use_nothing_wears()
    {
        ulong[] seeds = [275, 11, 280];
        var after = seeds.Select(s => Measure(s, use: true)).ToList();
        var control = seeds.Select(s => Measure(s, use: false)).ToList();
        for (int i = 0; i < seeds.Length; i++) output.WriteLine($"semente {seeds[i]}: {after[i]} | controle {control[i]}");
        for (int i = 0; i < seeds.Length; i++)
        {
            Assert.True(after[i].UsedHours > 50, $"semente {seeds[i]}: o uso não gastou os móveis ({after[i]})");
            Assert.Equal(0, control[i].UsedHours, 9); // sem uso, sem desgaste
            Assert.Equal(0, control[i].Broke);
        }

        Assert.True(after.Sum(a => a.Broke) >= 1, "nenhuma peça quebrou pelo uso em 60 dias nas três sementes");
        Assert.True(after.Sum(a => a.Fixed + a.Replaced) >= 1, "a casa não consertou nem trocou a peça quebrada");
    }
}
