using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#505 (AD-365): a comida por tipo pesa no corpo, na validade e na lista de compras, tudo em dado (<c>Spoilage.items[].kinds[]</c>: <c>life</c>, <c>sate</c>, <c>fun</c>, <c>diet</c>,
/// <c>taste</c>; os blocos <c>Spoilage.diet</c> e <c>Spoilage.thrift</c>). Sem o dado, o mundo é o da #420.</summary>
public class FoodKinds505Tests(ITestOutputHelper output)
{
    private const long HourMs = WorldMillis.PerHour;
    private static readonly string[] KindFields = ["life", "sate", "fun", "diet", "taste"];

    private static JsonObject Catalog() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!.AsObject();

    /// <summary>O mundo da #420: sem a validade, a saciedade, a diversão, a dieta e o gosto por tipo, sem os blocos da dieta e da cesta (o controle da medida).</summary>
    internal static void Before505(JsonObject root)
    {
        var spoil = (root["Spoilage"] ?? Catalog()["Spoilage"])!.DeepClone().AsObject();
        foreach (var item in spoil["items"]!.AsArray())
        {
            item!.AsObject().Remove("diet");
            if (item["kinds"] is JsonArray kinds)
                foreach (var kind in kinds)
                    foreach (var field in KindFields) kind!.AsObject().Remove(field);
        }

        spoil.Remove("diet");
        spoil.Remove("thrift");
        root["Spoilage"] = spoil;
    }

    /// <summary>Só sem a validade por tipo (o resto do dado fica).</summary>
    private static void WithoutLife(JsonObject root) => EditKinds(root, k => k.Remove("life"));

    private static void EditKinds(JsonObject root, Action<JsonObject> edit, Action<JsonObject>? block = null)
    {
        var spoil = (root["Spoilage"] ?? Catalog()["Spoilage"])!.DeepClone().AsObject();
        foreach (var kind in spoil["items"]![0]!["kinds"]!.AsArray()) edit(kind!.AsObject());
        block?.Invoke(spoil);
        root["Spoilage"] = spoil;
    }

    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>A casa do casal com a conta da comida aberta e a despensa trocada por <paramref name="lots"/> lotes frescos de agora (tipo, unidades), sem mantimento seco: o estoque é o dos lotes.</summary>
    private static (Household Home, HouseFood House) Pantry(Run run, params (string Kind, long Units)[] lots)
    {
        var world = run.World;
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        var house = FoodSpoilage.Open(world, home, Now(run))!;
        house.Lots.Clear();
        foreach (var r in new[] { 1, 3, 4 })
        {
            long have = home.Stock.GetValueOrDefault(new ResourceType(r));
            if (have > 0) Assert.True(home.Withdraw(new ResourceType(r), have).IsSuccess);
        }

        long seq = 1000;
        foreach (var (kind, units) in lots)
        {
            house.Lots.Add(new FoodLot { Seq = seq++, Resource = 1, Units = units, AtMs = Now(run), Kind = kind });
            home.Deposit(new ResourceType(1), units);
        }

        return (home, house);
    }

    /// <summary>Aceite (2): na mesma geladeira, comprados juntos, o peixe estraga antes da carne e a fruta antes do pão. Sem a validade por tipo no dado, todos estragam juntos.</summary>
    [Fact]
    public void Fish_spoils_before_meat_and_fruit_before_bread_in_the_same_fridge()
    {
        static Dictionary<string, double> SpoilDays(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 10, 275, edit);
            run.Host.Cycle(run.Service);
            var (home, house) = Pantry(run, ("peixe", 2), ("carne", 2), ("fruta", 2), ("pao", 2));
            Assert.Equal("fridge", house.Storage);
            var days = new Dictionary<string, double>();
            foreach (var kind in new[] { "peixe", "carne", "fruta", "pao" })
                for (double d = 0; d <= 30; d += 0.25) // o primeiro quarto de dia em que o tipo já não está bom na geladeira
                    if (FoodSpoilage.KindStock(run.World, home, kind, Now(run) + (long)(d * 24 * HourMs)) == 0) { days[kind] = d; break; }
            return days;
        }

        var with = SpoilDays(null);
        var without = SpoilDays(WithoutLife);
        output.WriteLine($"com: {string.Join(", ", with.Select(kv => $"{kv.Key} {kv.Value}"))}; sem: {string.Join(", ", without.Select(kv => $"{kv.Key} {kv.Value}"))}");
        Assert.True(with["peixe"] < with["carne"], $"peixe {with["peixe"]} d, carne {with["carne"]} d");
        Assert.True(with["fruta"] < with["pao"], $"fruta {with["fruta"]} d, pão {with["pao"]} d");
        Assert.True(with["peixe"] <= 3, $"o peixe dura poucos dias na geladeira: {with["peixe"]}");
        Assert.Single(without.Values.Distinct()); // sem o dado, a mesma validade para todos (a da geladeira)
        Assert.Equal(7, without["peixe"]);
    }

    /// <summary>O jogador (o corpo de Marina) pega um lanche da geladeira do tipo <paramref name="kind"/> com a fome em 30: quanto a fome subiu, quanto a diversão subiu e a fome 3 horas depois.</summary>
    private static (double Gain, double Fun, double After) Snack(string kind, Action<JsonObject>? edit)
    {
        var run = Couple(body: true, 10, 275, edit);
        run.Host.Cycle(run.Service);
        var (world, marina) = (run.World, run.Marina);
        Pantry(run, (kind, 6));
        var home = HomeLife.HomeOf(world, marina)!;
        var catalog = world.ObjectCatalog!;
        var pieces = HomeFurniture.Of(home, catalog);
        int piece = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Spot is not null && catalog.Find(pieces[i].Id)?.Uses is { } uses && uses.Any(u => u.Id == "snack"));
        Assert.True(marina.SetBuiltinNeedAtMs("hunger", 30, Now(run)));
        double fun0 = HomeLife.Value(world, marina, "fun", Now(run))!.Value;
        Assert.True(ObjectUsage.Begin(world, new TickContext(world, world.Rng, world.Scheduler), marina, home.Id.Value, piece, "snack").IsSuccess);
        for (int i = 0; i < 400 && (marina.BodyTask is not null || Now(run) == 0); i++) run.Host.Cycle(run.Service);
        Assert.Null(marina.BodyTask);
        double gain = HomeLife.Value(world, marina, "hunger", Now(run))!.Value - 30;
        double fun = HomeLife.Value(world, marina, "fun", Now(run))!.Value - fun0;
        long stop = Now(run) + 3 * HourMs;
        while (Now(run) < stop) run.Host.Cycle(run.Service);
        return (gain, fun, HomeLife.Value(world, marina, "hunger", Now(run))!.Value);
    }

    /// <summary>Aceite (2), a guarda: a compra da semana vai à geladeira até o que se come de cada tipo antes de passar e o resto ao freezer, o que passa antes primeiro. O peixe e o frango
    /// congelam; o ovo (que dura semanas) fica na geladeira. Sem a validade por tipo, a geladeira leva a mesma fração de todos os tipos (a janela do alimento).</summary>
    [Fact]
    public void The_weekly_shop_freezes_the_fish_and_keeps_the_eggs_in_the_fridge()
    {
        static (double Fish, double Chicken, double Eggs) FridgeShare(Action<JsonObject>? edit)
        {
            var run = Couple(body: false, 10, 275, edit);
            run.Host.Cycle(run.Service);
            var (home, house) = Pantry(run);
            Assert.True(house.Freezer && house.Storage == "fridge");
            FoodSpoilage.Stash(run.World, home, 1, 60, 600, freshOnly: true, freshPerDay: 4, Now(run));
            double Share(string kind)
            {
                long all = house.Lots.Where(l => l.Kind == kind).Sum(l => l.Units);
                return all == 0 ? double.NaN : house.Lots.Where(l => l.Kind == kind && l.Place is null).Sum(l => l.Units) / (double)all;
            }

            Assert.Equal(60, house.Lots.Sum(l => l.Units));
            return (Share("peixe"), Share("frango"), Share("ovos"));
        }

        var with = FridgeShare(null);
        var without = FridgeShare(WithoutLife);
        output.WriteLine($"na geladeira: com {with}; sem {without}");
        Assert.True(with.Fish < with.Eggs && with.Chicken < with.Eggs, $"com: {with}");
        Assert.Equal(1.0, with.Eggs); // dura semanas: nada dele congela
        Assert.True(with.Fish <= 0.5, $"o peixe da semana congela: {with.Fish}");
        Assert.True(Math.Abs(without.Fish - without.Eggs) < 0.2, $"sem o dado, a mesma fração: {without}");
    }

    /// <summary>Aceite (1), a fome muda pela dieta: no corpo do jogador, o lanche de sorvete enche menos que o de comida sem tipo e diverte; o de carne enche igual e segura a fome nas horas
    /// seguintes (a reserva da saciedade). Sem o dado, o sorvete e a carne enchem o mesmo e a fome cai igual.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_sweet_snack_fills_less_and_amuses_and_meat_keeps_hunger_up_for_hours()
    {
        var sweet = Snack("sorvete", null);
        var meat = Snack("carne", null);
        var sweetBefore = Snack("sorvete", Before505);
        var meatBefore = Snack("carne", Before505);
        output.WriteLine($"sorvete {sweet}, carne {meat}; sem o dado: sorvete {sweetBefore}, carne {meatBefore}");
        Assert.True(sweet.Gain < meat.Gain * 0.6, $"o sorvete encheu {sweet.Gain:F1}, a carne {meat.Gain:F1}");
        Assert.True(sweet.Fun > sweetBefore.Fun + 4, $"o doce diverte: {sweet.Fun:F1} contra {sweetBefore.Fun:F1}");
        Assert.True(meat.After > meatBefore.After + 3, $"três horas depois da carne a fome está em {meat.After:F1}, sem o dado {meatBefore.After:F1}");
        Assert.Equal(sweetBefore.Gain, meatBefore.Gain, 3); // sem o dado o tipo não muda a fome
        Assert.Equal(sweetBefore.After, meatBefore.After, 3);
    }

    /// <summary>O casal por <paramref name="days"/> dias comendo só o tipo <c>legumes</c> com o valor na dieta <paramref name="value"/> (também o mantimento e o básico): a saúde mínima no fim, a média do
    /// sono acordado nos últimos 7 dias, a qualidade da dieta e se os dois seguem vivos.</summary>
    private (int Health, double Sleep, double Quality, bool Alive) Diet(double value, int days, ulong seed)
    {
        void Edit(JsonObject root) => EditKinds(root, k => { if (k["id"]!.ToString() == "legumes") k["diet"] = value; }, spoil =>
        {
            spoil["diet"]!["base"] = value;
            foreach (var item in spoil["items"]!.AsArray()) if (item!["diet"] is not null) item["diet"] = value;
        });

        var run = Couple(body: false, 7, seed, Edit);
        var world = run.World;
        double sleep = 0;
        long count = 0, lastHour = -1;
        long tail = Now(run) + (days - 7) * 24 * HourMs;
        Live(run, days, w =>
        {
            foreach (var house in w.Food?.Houses ?? [])
                foreach (var lot in house.Lots) lot.Kind = lot.Resource is 1 or 3 ? "legumes" : lot.Kind; // a casa só tem verdura (o tipo do teste)
            long now = w.CurrentDate.TotalMilliseconds, hour = now / HourMs;
            if (hour == lastHour || now < tail) return;
            lastHour = hour;
            foreach (var npc in new[] { run.Marina, run.Rafael })
                if (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep) { sleep += HomeLife.Value(w, npc, "sleep", now)!.Value; count++; }
        });
        double quality = new[] { run.Marina, run.Rafael }.Average(n => FoodNutrition.Quality(world, n) ?? 1);
        return (Math.Min(run.Marina.Health, run.Rafael.Health), sleep / Math.Max(1, count), quality, run.Marina.IsAlive && run.Rafael.IsAlive);
    }

    /// <summary>Aceite (1), a saúde muda pela dieta: quatro semanas de dieta pobre (o valor 0,05 em tudo o que se come) baixam a qualidade abaixo da linha, a saúde desce devagar (sem desabar) e o
    /// sono acordado fica mais baixo (menos energia) que na dieta boa (1), com a mesma fome (o mesmo tipo, a mesma saciedade). A diferença do sono é a média de seis sementes: numa só, a agenda do casal pesa tanto quanto
    /// a dieta (de -0,4 a 3,3 em doze sementes; em média 1,95 com a benzedeira do bairro, #208, e 1,85 sem ela).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_poor_diet_for_weeks_slowly_lowers_health_and_energy_and_a_good_one_does_not()
    {
        ulong[] seeds = [275, 1, 2, 3, 4, 5];
        var gap = new double[seeds.Length];
        for (int i = 0; i < seeds.Length; i++)
        {
            var (poor, good) = (Diet(0.05, 28, seeds[i]), Diet(1.0, 28, seeds[i]));
            gap[i] = good.Sleep - poor.Sleep;
            output.WriteLine($"{seeds[i]}: pobre {poor}; boa {good}");
            Assert.True(poor.Quality < 0.35 && good.Quality > 0.85, $"dieta pobre {poor.Quality:F2}, boa {good.Quality:F2}");
            Assert.True(poor.Health <= good.Health - 3, $"saúde {poor.Health} com a dieta pobre, {good.Health} com a boa");
            Assert.True(poor.Health >= 80 && poor.Alive, $"a dieta pobre não derruba ninguém em quatro semanas: saúde {poor.Health}");
        }

        Assert.True(gap.Average() > 1, $"o sono acordado cai {gap.Average():F1} com a dieta pobre: {string.Join(" ", gap.Select(g => g.ToString("F1")))}");
    }

    /// <summary>Aceite (3): o gosto é da pessoa (a semente do mundo: o mesmo a cada leitura, outro para outra pessoa); a cesta da casa segue o gosto e, com o dinheiro apertado, o preço (mais verdura e
    /// ovo, menos peixe; a unidade sai mais barata). Sem o dado, a cesta é a da <c>share</c> e o preço é o do balcão.</summary>
    [Fact]
    public void The_basket_follows_the_household_taste_and_turns_cheap_when_money_is_tight()
    {
        var run = Couple(body: false, 10, 275);
        var world = run.World;
        var item = FoodSpoilage.RulesOf(world)!.Items.First(i => i.Kinds is not null);
        var kinds = item.Kinds!;
        int fish = kinds.ToList().FindIndex(k => k.Id == "peixe"), veg = kinds.ToList().FindIndex(k => k.Id == "legumes");
        Assert.Equal(FoodBasket.Taste(world, run.Marina, kinds[fish], fish), FoodBasket.Taste(world, run.Marina, kinds[fish], fish));
        Assert.NotEqual(FoodBasket.Taste(world, run.Marina, kinds[fish], fish), FoodBasket.Taste(world, run.Rafael, kinds[fish], fish));
        var home = world.FindHousehold(run.Marina.Household!.Value)!;
        var free = FoodBasket.Weights(world, home, item, 0)!;
        var tight = FoodBasket.Weights(world, home, item, 1)!;
        double Part(double[] w, int i) => w[i] / w.Sum();
        Assert.True(Part(tight, veg) > Part(free, veg) && Part(tight, fish) < Part(free, fish), "no aperto, mais verdura e menos peixe");
        Assert.True(FoodBasket.PriceFactor(item, tight) < FoodBasket.PriceFactor(item, free), "a cesta do aperto custa menos");
        Assert.True(FoodBasket.PriceFactor(item, tight) < 0.95);

        var before = Couple(body: false, 10, 275, Before505);
        var plain = FoodSpoilage.RulesOf(before.World)!.Items.First(i => i.Kinds is not null);
        Assert.Null(FoodBasket.Weights(before.World, before.World.FindHousehold(before.Marina.Household!.Value)!, plain, 0)); // sem o gosto no dado, a cesta é a do dado
        Assert.Equal(0, FoodBasket.Tight(before.World, 10, 100)); // e sem a cesta, sem aperto
    }

    /// <summary>A compra no balcão (a mesma do NPC e do jogador): o corpo de Marina com a carteira folgada compra a cesta do gosto pelo preço do balcão; com a carteira justa, o aperto põe o barato na
    /// sacola e a unidade sai mais barata; a sacola guardada em casa tem mais verdura que peixe. Sem o dado, o preço é o do balcão nos dois.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void At_the_counter_a_tight_wallet_buys_the_cheap_basket_for_less(bool data)
    {
        (long Units, long Coins, double Tight, long Veg, long Fish, long Price) Buy(long wallet)
        {
            var run = Couple(body: true, 10, 275, data ? null : Before505);
            run.Host.Cycle(run.Service);
            var (world, marina) = (run.World, run.Marina);
            var (home, house) = Pantry(run);
            var store = Groceries.MarketOf(world, Groceries.RulesOf(world)!.Groceries!)!;
            long price = store.Prices[new ResourceType(1)];
            marina.TryDebitWallet(marina.Wallet);
            marina.CreditWallet(new Money(wallet));
            long at = Now(run);
            house.Trip = new GroceryTrip { Npc = marina.Id.Value, Store = store.Id.Value, AtMs = at, BackMs = at + 1, Big = true, Units = 20 };
            world.FoodLedger().Out++;
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            Groceries.TripEvent(world, ctx, marina, at, "ga");
            var trip = house.Trip!;
            Groceries.TripEvent(world, ctx, marina, at + 1, "gb");
            long Units(string kind) => house.Lots.Where(l => l.Kind == kind).Sum(l => l.Units);
            return (trip.Carried, trip.CarriedCoins, trip.Tight, Units("legumes"), Units("peixe"), price);
        }

        var rich = Buy(10_000);
        var poor = Buy(110);
        output.WriteLine($"folgada {rich}; justa {poor}");
        Assert.Equal(20, rich.Units);
        Assert.True(poor.Units >= 20, $"a carteira justa ainda leva a lista: {poor}");
        if (!data)
        {
            Assert.Equal((0.0, 0.0), (rich.Tight, poor.Tight));
            Assert.Equal(rich.Units * rich.Price, rich.Coins);
            Assert.Equal(poor.Units * poor.Price, poor.Coins);
            return;
        }

        Assert.Equal(0, rich.Tight);
        Assert.True(poor.Tight > 0.9, $"aperto {poor.Tight}");
        Assert.True(poor.Coins < rich.Coins, $"a cesta barata custou {poor.Coins}, a do gosto {rich.Coins}");
        Assert.True(poor.Veg > poor.Fish, $"verdura {poor.Veg}, peixe {poor.Fish}");
    }

    /// <summary>Sem o dado da #505, nada da dieta entra no mundo (fora do snapshot e do hash) e nenhuma ida pesa o aperto.</summary>
    [Fact]
    public void Without_the_data_no_diet_enters_the_world()
    {
        var run = Couple(body: false, 7, 275, Before505);
        var trips = new List<double>();
        Live(run, 3, w => { foreach (var h in w.Food?.Houses ?? []) if (h.Trip is { } t) trips.Add(t.Tight); });
        Assert.Null(run.World.Food!.Diets);
        Assert.All(trips, t => Assert.Equal(0, t));
        var with = Couple(body: false, 7, 275);
        Live(with, 1);
        Assert.NotNull(with.World.Food!.Diets);
    }

    internal sealed record Measure60(double MeanHunger, double MinHunger, double HungryHours, double MeanHealth, int MinHealth, double Diet, long FoodCoins, long Wasted, long Sick, long Met, int CravingDays, long Trips = 0);

    /// <summary>O sandbox por <paramref name="days"/> dias (Marina grávida na semana <paramref name="week"/>, ou como vier): a fome dos adultos (média, mínima, horas abaixo de 18), a saúde (média e mínima a
    /// cada hora), a dieta média no fim, o gasto com comida, o jogado fora, as intoxicações e os desejos (#420).</summary>
    internal static Measure60 Measure(ulong seed, int days, double? week, Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 7, seed, edit);
        if (week is { } w) Pregnancy323Tests.Pregnant(run, w);
        var world = run.World;
        double sum = 0, min = 100, hungry = 0, health = 0;
        int minHealth = 100;
        long count = 0, lastHour = -1;
        var cravingDays = new HashSet<long>();
        Live(run, days, x =>
        {
            long now = x.CurrentDate.TotalMilliseconds, hour = now / HourMs;
            if (hour == lastHour) return;
            lastHour = hour;
            foreach (var npc in x.Npcs)
            {
                if (!npc.IsAlive || npc.ExtraNeeds is null || HomeLife.Value(x, npc, "hunger", now) is not { } h) continue;
                if (Cravings.Today(x, npc, now) is not null) cravingDays.Add(npc.Id.Value * 100_000 + now / (24 * HourMs));
                sum += h;
                health += npc.Health;
                count++;
                min = Math.Min(min, h);
                minHealth = Math.Min(minHealth, npc.Health);
                if (h < 18) hungry++;
            }
        });
        var houses = world.Food?.Houses ?? [];
        var adults = world.Npcs.Where(n => n.IsAlive && n.ExtraNeeds is not null).ToList();
        double diet = adults.Count == 0 ? 0 : adults.Average(n => FoodNutrition.Quality(world, n) ?? 0);
        return new Measure60(count == 0 ? 0 : sum / count, min, hungry, count == 0 ? 0 : health / count, minHealth, diet, houses.Sum(h => h.BoughtCoins), houses.Sum(h => h.Wasted),
            houses.Sum(h => h.Sick), houses.Sum(h => h.CravingsMet), cravingDays.Count, houses.Sum(h => h.BigRuns + h.TopUps + h.Deliveries));
    }

    private static string Show(Measure60 m) => string.Create(CultureInfo.InvariantCulture,
        $"fome média {m.MeanHunger:F2} mín {m.MinHunger:F0} horas<18 {m.HungryHours} | saúde média {m.MeanHealth:F2} mín {m.MinHealth} | dieta {m.Diet:F2} | comida {m.FoodCoins} moedas, jogado fora {m.Wasted}, intoxicações {m.Sick} | desejos {m.CravingDays} dias, atendidos {m.Met} | idas {m.Trips}");

    /// <summary>A medida da issue (sem asserção): 60 dias × 8 sementes. Só roda com <c>LW_505_MEASURE=1</c> (saída em <c>LW_505_OUT</c>; <c>LW_505_CONTROL=1</c>: o mundo da #420, sem o dado;
    /// <c>LW_505_WEEK</c>: Marina grávida nessa semana no começo).</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_sixty_days_eight_seeds()
    {
        if (Environment.GetEnvironmentVariable("LW_505_MEASURE") != "1") return;
        double? week = Environment.GetEnvironmentVariable("LW_505_WEEK") is { Length: > 0 } wk ? double.Parse(wk, CultureInfo.InvariantCulture) : null;
        Action<JsonObject>? edit = Environment.GetEnvironmentVariable("LW_505_CONTROL") == "1" ? Before505 : null;
        edit = Environment.GetEnvironmentVariable("LW_505_WITHOUT") switch // um braço por vez: sem a validade, sem a saciedade ou sem o aperto
        {
            "life" => WithoutLife,
            "sate" => root => EditKinds(root, k => k.Remove("sate")),
            "thrift" => root => EditKinds(root, _ => { }, spoil => spoil.Remove("thrift")),
            _ => edit,
        };
        var lines = new List<string>();
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_505_SEEDS") ?? "7,11,99,275,5,42,123,280").Split(',').Select(ulong.Parse))
        {
            lines.Add($"semente {seed}: {Show(Measure(seed, int.Parse(Environment.GetEnvironmentVariable("LW_505_DAYS") ?? "60", CultureInfo.InvariantCulture), week, edit))}");
            if (Environment.GetEnvironmentVariable("LW_505_OUT") is { Length: > 0 } partial) File.WriteAllText(partial, string.Join('\n', lines) + '\n');
        }

        output.WriteLine(string.Join('\n', lines));
    }
}
