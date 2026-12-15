using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#423: a loja de móveis sem caixa não segue empregando sem pagar até cortarem a luz de quem trabalha nela.</summary>
public class StoreCash423Tests(ITestOutputHelper output)
{
    private const long DayMs = 24L * WorldMillis.PerHour;

    internal sealed record Sixty(long[] Cash, long MinCash, int Paid, int Short, int MaxShortRun, int LightCutDays, int AnyCutDays, int MinHealth, int EndangeredDays,
        bool TomasEmployed, string TomasJob, long PauloLabor, long TomasWalletMin, int Layoffs);

    /// <summary>Anda o sandbox por <paramref name="days"/> dias e mede a loja (caixa a cada 10 dias e o mínimo) e o Seu Tomás: turnos pagos e com caixa curto (pelo livro de avisos), a maior sequência
    /// de turnos sem salário inteiro, dias com a luz (ou qualquer serviço) cortada na casa dele, a pior saúde e os dias em perigo; e o que entrou na carteira do Paulo (sem salário: a mão de obra e o que a casa passa).</summary>
    internal static Sixty Measure(ulong seed, int days, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var world = run.World;
        var tomas = world.Npcs.Single(n => n.Name == "Seu Tomás");
        var paulo = world.Npcs.Single(n => n.Name == "Paulo");
        var store = world.FindWorkplace(new WorkplaceId(3))!;
        long home = tomas.Household!.Value.Value;
        var cash = new long[days / 10 + 1];
        long minCash = store.Treasury.Amount, lastNotice = 0, pauloLabor = 0, pauloWallet = paulo.Wallet.Amount, walletMin = tomas.Wallet.Amount;
        int paid = 0, shortPaid = 0, run_ = 0, maxRun = 0, minHealth = 100, layoffs = 0;
        var lightDays = new HashSet<long>();
        var cutDays = new HashSet<long>();
        var danger = new HashSet<long>();
        Live(run, days, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds, day = now / DayMs;
            minCash = Math.Min(minCash, store.Treasury.Amount);
            if (day % 10 == 0 && day / 10 < cash.Length) cash[day / 10] = store.Treasury.Amount;
            if (tomas.IsAlive)
            {
                minHealth = Math.Min(minHealth, tomas.Health);
                walletMin = Math.Min(walletMin, tomas.Wallet.Amount);
                if (tomas.Health <= AliveNpcIndex.EndangeredHealth) danger.Add(day);
            }

            foreach (var bill in w.Careers!.Bills)
            {
                if (bill.Household != home || !bill.Cut) continue;
                cutDays.Add(day);
                if (bill.Bill == "luz") lightDays.Add(day);
            }

            var fresh = w.Careers.Notices.Where(n => n.Id > lastNotice).ToList();
            if (fresh.Count > 0) lastNotice = fresh.Max(n => n.Id);
            foreach (var n in fresh.Where(n => n.Npc == tomas.Id.Value))
            {
                if (n.Kind == "wage-short") { shortPaid++; run_++; maxRun = Math.Max(maxRun, run_); }
                else if (n.Kind == "paid" && !fresh.Any(x => x.Npc == n.Npc && x.Ms == n.Ms && x.Kind == "wage-short")) { paid++; run_ = 0; } // o pago inteiro zera a sequência (o curto também avisa o que pagou)
                else if (n.Kind == "laid-off") layoffs++;
            }

            long dw = paulo.Wallet.Amount - pauloWallet;
            if (dw > 0) pauloLabor += dw; // o que entrou na carteira dele (sem salário: a mão de obra e o que a casa passa)
            pauloWallet = paulo.Wallet.Amount;
        });
        var job = world.Careers!.JobOf(tomas.Id.Value);
        return new Sixty(cash, minCash, paid, shortPaid, maxRun, lightDays.Count, cutDays.Count, minHealth, danger.Count, job is not null, job is null ? "-" : $"{job.Career}@{job.Employer}",
            pauloLabor, walletMin, layoffs);
    }

    private static string Show(Sixty s) => string.Create(CultureInfo.InvariantCulture,
        $"caixa [{string.Join(' ', s.Cash)}] mín {s.MinCash} | Tomás pago {s.Paid} curto {s.Short} (seguidos {s.MaxShortRun}) dispensado {s.Layoffs} luz cortada {s.LightCutDays} d (algum corte {s.AnyCutDays} d) " +
        $"saúde mín {s.MinHealth} perigo {s.EndangeredDays} d carteira mín {s.TomasWalletMin} fim {s.TomasJob} | Paulo recebeu {s.PauloLabor}");

    /// <summary>A medida da issue (sem asserção): 60 dias × 8 sementes. Só roda com <c>LW_423_MEASURE=1</c> (saída em <c>LW_423_OUT</c>; <c>LW_423_CONTROL=1</c> mede sem a regra).</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_sixty_days_eight_seeds()
    {
        if (Environment.GetEnvironmentVariable("LW_423_MEASURE") != "1") return;
        var lines = new List<string>();
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_423_SEEDS") ?? "7,11,99,275,5,42,123,280").Split(',').Select(ulong.Parse))
        {
            lines.Add($"semente {seed}: {Show(Measure(seed, 60, Environment.GetEnvironmentVariable("LW_423_CONTROL") == "1" ? WithoutLayoff : null))}");
            if (Environment.GetEnvironmentVariable("LW_423_OUT") is { Length: > 0 } partial) File.WriteAllText(partial, string.Join('\n', lines) + '\n');
        }

        output.WriteLine(string.Join('\n', lines));
    }

    /// <summary>A loja de móveis (o local id 3 do sandbox) começa com <paramref name="coins"/> no caixa e sem móveis nem madeira no estoque (só as peças de conserto): sem venda a fazer, o caixa é o que paga o marceneiro.</summary>
    internal static Action<JsonObject> StoreCash(long coins, bool layoff = true) => root =>
    {
        root["Workplaces"]![3]!["Treasury"] = coins;
        root["Workplaces"]![3]!["Stock"] = new JsonObject { ["61"] = 6 };
        if (!layoff) WithoutLayoff(root);
    };

    /// <summary>O controle: o mesmo catálogo de carreiras sem a regra (<c>unpaidShiftsToLeave</c> 0): o empregador sem caixa segue pagando o que há, como antes.</summary>
    internal static void WithoutLayoff(JsonObject root)
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!.DeepClone().AsObject();
        block["rules"]!["unpaidShiftsToLeave"] = 0;
        root["Careers"] = block;
    }

    [Fact]
    public void A_store_without_cash_lays_off_the_carpenter_after_the_unpaid_shifts_in_the_data_and_he_looks_for_other_work()
    {
        var broke = Measure(275, 9, StoreCash(0));
        var control = Measure(275, 9, StoreCash(0, layoff: false));
        var stocked = Measure(275, 9, StoreCash(100_000));
        output.WriteLine($"sem caixa: {Show(broke)} || sem a regra: {Show(control)} || caixa cheio: {Show(stocked)}");
        Assert.True(control.MaxShortRun > 3 && control.TomasJob == "marcenaria@3", $"sem a regra ele segue na loja trabalhando sem salário ({Show(control)})");
        Assert.True(broke.MaxShortRun <= 3 && broke.Layoffs == 1 && broke.TomasJob != "marcenaria@3", $"dispensado no 3º turno sem salário inteiro, sai da loja ({Show(broke)})");
        Assert.True(stocked.Short == 0 && stocked.Layoffs == 0 && stocked.TomasJob == "marcenaria@3", $"com o caixa abastecido, pago e empregado ({Show(stocked)})");
    }
}
