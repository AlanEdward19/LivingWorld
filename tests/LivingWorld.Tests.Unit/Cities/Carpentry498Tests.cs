using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#498 e #491: a loja de móveis e o ofício de reparos do sandbox têm freguesia que paga a vida de quem trabalha neles.</summary>
public class Carpentry498Tests(ITestOutputHelper output)
{
    private const long DayMs = 24L * WorldMillis.PerHour;

    internal sealed record Sixty(long[] Cash, long MinCash, int Paid, int Short, int Layoffs, string TomasJob, long TomasWage, long PauloIn, long PauloMin, long FatherHome,
        int Bought, long WoodMin, long WoodEnd, long Furniture, long CityEnd);

    /// <summary>Anda o sandbox <paramref name="days"/> dias e mede a loja (caixa a cada 10 dias, o mínimo, a madeira e os móveis no estoque), o Seu Tomás (turnos pagos inteiros e curtos,
    /// dispensas, o salário recebido da loja), o Paulo (o que entrou na carteira, a menor carteira), a casa do pai dele no fim, as compras de móvel das casas e o tesouro da cidade no fim.</summary>
    internal static Sixty Measure(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var paulo = world.Npcs.SingleOrDefault(n => n.Name == "Paulo");
        var store = world.FindWorkplace(new WorkplaceId(3))!;
        var wood = new ResourceType(40);
        var cash = new long[days / 10 + 1];
        long minCash = store.Treasury.Amount, lastNotice = 0, tomasWage = 0, pauloIn = 0, pauloWallet = paulo?.Wallet.Amount ?? 0, pauloMin = paulo?.Wallet.Amount ?? 0, woodMin = store.Stock.GetValueOrDefault(wood);
        int paid = 0, shortPaid = 0, layoffs = 0;
        Live(run, days, w =>
        {
            long day = w.CurrentDate.TotalMilliseconds / DayMs;
            minCash = Math.Min(minCash, store.Treasury.Amount);
            woodMin = Math.Min(woodMin, store.Stock.GetValueOrDefault(wood));
            if (day % 10 == 0 && day / 10 < cash.Length) cash[day / 10] = store.Treasury.Amount;
            var fresh = w.Careers!.Notices.Where(n => n.Id > lastNotice).ToList();
            if (fresh.Count > 0) lastNotice = fresh.Max(n => n.Id);
            foreach (var n in fresh.Where(n => n.Npc == tomas.Id.Value))
            {
                if (n.Kind == "wage-short") shortPaid++;
                else if (n.Kind == "paid" && w.Careers.JobOf(tomas.Id.Value) is { Career: "marcenaria" })
                {
                    tomasWage += n.Amount;
                    if (!fresh.Any(x => x.Npc == n.Npc && x.Ms == n.Ms && x.Kind == "wage-short")) paid++;
                }
                else if (n.Kind == "laid-off") layoffs++;
            }

            if (paulo is null) return;
            long dw = paulo.Wallet.Amount - pauloWallet;
            if (dw > 0 && !fresh.Any(n => SoldFurniture(n, paulo))) pauloIn += dw; // #409: o móvel velho da casa vendido à loja (75 da cama do pai, no dia 7) não é renda do ofício
            pauloWallet = paulo.Wallet.Amount;
            pauloMin = Math.Min(pauloMin, paulo.Wallet.Amount);
        });
        var job = world.Careers!.JobOf(tomas.Id.Value);
        var father = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        long fatherHome = world.Npcs.Where(n => n.IsAlive && n.Household == father.Household).Sum(n => n.Wallet.Amount);
        int bought = world.Buildings.Sum(b => b.Edit?.NextParcel ?? 0);
        long furniture = store.Stock.Where(kv => kv.Key.Id is >= 20 and <= 50 and not 40).Sum(kv => kv.Value);
        return new Sixty(cash, minCash, paid, shortPaid, layoffs, job is null ? "-" : $"{job.Career}@{job.Employer}", tomasWage, pauloIn, pauloMin, fatherHome, bought,
            woodMin, store.Stock.GetValueOrDefault(wood), furniture, world.Cities.Sum(c => c.Treasury.Amount));
    }

    internal static string Show(Sixty s) => string.Create(CultureInfo.InvariantCulture,
        $"caixa [{string.Join(' ', s.Cash)}] mín {s.MinCash} | Tomás pago {s.Paid} curto {s.Short} dispensado {s.Layoffs} salário da loja {s.TomasWage} fim {s.TomasJob} | " +
        $"Paulo recebeu {s.PauloIn} carteira mín {s.PauloMin}, casa do pai {s.FatherHome} | compras {s.Bought} | madeira mín {s.WoodMin} fim {s.WoodEnd} móveis {s.Furniture} | cidade {s.CityEnd}");

    /// <summary>A medida das issues (sem asserção): 60 dias × 8 sementes. Só roda com <c>LW_498_MEASURE=1</c> (saída em <c>LW_498_OUT</c>).</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_sixty_days_eight_seeds()
    {
        if (Environment.GetEnvironmentVariable("LW_498_MEASURE") != "1") return;
        var lines = new List<string>();
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_498_SEEDS") ?? "7,11,99,275,5,42,123,280").Split(',').Select(ulong.Parse))
        {
            lines.Add($"semente {seed}: {Show(Measure(seed, 60))} || sem o Paulo: casa do pai {Measure(seed, 60, root => SandboxFixtures.WithoutTradesman(root)).FatherHome}");
            if (Environment.GetEnvironmentVariable("LW_498_OUT") is { Length: > 0 } partial) File.WriteAllText(partial, string.Join('\n', lines) + '\n');
        }

        output.WriteLine(string.Join('\n', lines));
    }

    /// <summary>O catálogo de carreiras do sandbox com <paramref name="change"/> aplicado à carreira <paramref name="career"/> (o controle: a mesma carreira sem a oficina ou sem os chamados de fora).</summary>
    internal static Action<JsonObject> CareerEdit(string career, Action<JsonObject> change) => root =>
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!.DeepClone().AsObject();
        change(block["careers"]!.AsArray().Single(c => c!["id"]!.GetValue<string>() == career)!.AsObject());
        root["Careers"] = block;
    };

    /// <summary>O aviso de que ele vendeu à loja o móvel velho da casa ao pôr o novo no lugar: a moeda que entra na carteira aí é da casa, não do ofício.</summary>
    internal static bool SoldFurniture(CareerNotice notice, LivingWorld.Domain.Population.Npc npc) => notice.Npc == npc.Id.Value && notice.Kind == "plan" && notice.Text.Contains("vendido à loja", StringComparison.Ordinal);

    private static long Coins(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.ActiveCities().Sum(c => c.Treasury.Amount);

    /// <summary>#498: a loja que só vende às cinco casas não paga o marceneiro (o controle, sem a oficina e sem a freguesia de fora: dispensa no dia ~25); com a oficina, as horas dele fazem as
    /// encomendas de fora, que a economia de fora paga, e a loja paga o salário inteiro sem dispensar.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_carpenters_hours_make_outside_orders_that_pay_his_wage_and_the_store_does_not_lay_him_off()
    {
        var with = Measure(275, 40);
        var without = Measure(275, 40, CareerEdit("marcenaria", c => c.Remove("workshop")));
        output.WriteLine($"com a oficina: {Show(with)} || sem: {Show(without)}");
        Assert.True(without.Layoffs == 1 && without.TomasJob != "marcenaria@3", $"sem freguesia de fora, a loja quebra e dispensa ({Show(without)})");
        Assert.True(with.Layoffs == 0 && with.TomasJob == "marcenaria@3" && with.Short == 0 && with.Paid >= 32, $"com a oficina, todo turno pago inteiro ({Show(with)})");
        Assert.True(with.WoodMin > 0 || with.WoodEnd > 0, $"a madeira tem fornecedor ({Show(with)})");
    }

    /// <summary>#498: a encomenda de fora sai do material da loja e das horas do marceneiro e, pronta, sai do mapa paga pela economia de fora: a moeda só muda de mão (nunca nasce) e o caixa da loja
    /// recebe o preço do catálogo.</summary>
    [Fact]
    public void An_outside_order_is_made_from_the_stores_wood_in_the_carpenters_hours_and_paid_without_creating_money()
    {
        var run = Couple(body: false, 7, 275, CareerEdit("marcenaria", c => c["workshop"]!["orders"]!["perDay"] = 4));
        var world = run.World;
        var store = world.FindWorkplace(new WorkplaceId(3))!;
        long coins = Coins(world), wood = store.Stock.GetValueOrDefault(new ResourceType(40));
        var open = new Dictionary<long, long>(); // a encomenda de fora vista aberta → o preço
        long shippedValue = 0, cash = store.Treasury.Amount, wages = 0, lastNotice = 0;
        Live(run, 3, w =>
        {
            var now = (w.Careers!.Crafts ?? []).Where(o => o.Price > 0).ToDictionary(o => o.Seq, o => o.Price);
            foreach (var (seq, price) in open)
                if (!now.ContainsKey(seq)) shippedValue += price; // saiu da bancada: pronta e entregue
            open.Clear();
            foreach (var kv in now) open[kv.Key] = kv.Value;
            foreach (var n in w.Careers.Notices.Where(n => n.Id > lastNotice))
                if (n.Kind == "paid" && w.FindNpc(new NpcId(n.Npc)) is { Name: "Seu Tomás" }) wages += n.Amount;
            lastNotice = w.Careers.Notices.Count > 0 ? w.Careers.Notices.Max(n => n.Id) : lastNotice;
        });
        Assert.Equal(coins, Coins(world)); // a moeda só muda de mão
        Assert.True(store.Stock.GetValueOrDefault(new ResourceType(40)) < wood, "a madeira das peças sai do estoque da loja");
        Assert.True(shippedValue > 0, "alguma encomenda de fora ficou pronta e saiu do mapa");
        Assert.True(store.Treasury.Amount > cash, $"a loja recebeu das encomendas mais do que pagou ao marceneiro (caixa {cash} → {store.Treasury.Amount}, entregue {shippedValue}, salário {wages})");
        Assert.All(world.Careers!.Crafts ?? [], o => Assert.True(o.DoneMs <= o.NeedMs));
    }

    /// <summary>#491: o ofício de reparos sem chamado no bairro atende chamados de fora do mapa: sai pelo tempo do chamado (fora do mapa), leva a peça da loja e recebe a mão de obra. Sem os chamados
    /// de fora (o controle), as cinco casas não lhe dão renda.</summary>
    [Fact]
    public void The_tradesman_takes_outside_calls_off_the_map_and_earns_his_living_from_them()
    {
        var with = Measure(275, 14);
        var without = Measure(275, 14, CareerEdit("reparos", c => c.Remove("outsideCalls")));
        output.WriteLine($"com os chamados de fora: {Show(with)} || sem: {Show(without)}");
        Assert.True(without.PauloIn < 20, $"sem os chamados de fora, quase nada ({Show(without)})");
        Assert.True(with.PauloIn >= 14 * 15, $"com eles, ao menos a comida de um adulto por dia (3 × 5 moedas) ({Show(with)})");

        var run = Couple(body: false, 7, 275);
        var world = run.World;
        var paulo = world.Npcs.Single(n => n.Name == "Paulo");
        var store = world.FindWorkplace(new WorkplaceId(3))!;
        long parts = store.Stock.GetValueOrDefault(new ResourceType(61));
        bool sawAway = false, wasOut = false;
        long backPay = 0, wallet = paulo.Wallet.Amount;
        Live(run, 3, w =>
        {
            bool outNow = OutsideCall.Out(w, paulo);
            sawAway |= outNow && CareerWork.IsAway(w, paulo) && CareerWork.ErrandOf(w, paulo) is { Kind: "call" };
            if (wasOut && !outNow) backPay += Math.Max(0, paulo.Wallet.Amount - wallet); // a volta paga a mão de obra
            wasOut = outNow;
            wallet = paulo.Wallet.Amount;
        });
        Assert.True(sawAway, "no chamado de fora o corpo está fora do mapa");
        Assert.True(store.Stock.GetValueOrDefault(new ResourceType(61)) < parts, "o chamado leva a peça da loja");
        Assert.True(backPay > 0, "a volta do chamado paga a mão de obra na carteira");
    }

    /// <summary>#498: toda peça feita na loja custa ao freguês ao menos o que custa fazê-la: as horas do marceneiro pelo salário dele e o material pelo preço do fornecedor (o dado, não o código).</summary>
    [Fact]
    public void Every_piece_the_store_makes_is_priced_above_the_carpenters_hours_and_the_wood()
    {
        var world = Couple(body: false).World;
        var home = world.ObjectCatalog!.Home!;
        long wage = CareerWork.CatalogOf(world)!.Find("marcenaria")!.Levels[0].WagePerHour;
        var supply = Groceries.RulesOf(world)!.Supply.Where(r => r.LocationType == 4).ToDictionary(r => r.Resource, r => r.UnitCost);
        var crafted = home.Items.Where(i => i.Craft is not null).ToList();
        Assert.NotEmpty(crafted);
        foreach (var item in crafted)
        {
            long cost = item.Craft!.Hours * wage + item.Craft.Materials.Sum(m => m.Value * supply[int.Parse(m.Key, CultureInfo.InvariantCulture)]);
            Assert.True(item.Price >= cost * 3 / 2, $"{item.Object}: preço {item.Price} contra custo {cost} (horas × {wage} + material)");
        }
    }
}
