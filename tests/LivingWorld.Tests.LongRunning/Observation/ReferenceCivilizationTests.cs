using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.LongRunning.Observation;

/// <summary>Issue #112 fatia D: o cenário de referência de séculos (<c>scenarios/test-civilization.json</c>) rodado por todas as
/// seeds do baseline pelo mesmo caminho do <c>civ-report</c>, com asserts de propriedade a cada ano e o relatório gravado em
/// <c>artifacts/</c>. Seeds, anos e diversidade vêm de <c>tests/baselines/civilization-diversity.json</c> (bloco
/// <c>Reference</c>), sem número no teste. Categoria <c>Heavy</c>: só o <c>verify.sh --nightly</c> roda, dividido em shards (<see cref="ReferenceCivilization"/>).</summary>
public class ReferenceCivilizationTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }

    // Verificações puras, cada uma com seu par de mutação nos testes abaixo.
    internal static string? ExtinctionViolation(WorldYearSample sample) =>
        sample.Cities.Any(c => c.Metrics["population"] > 0) ? null : $"ano {sample.Year}: nenhuma cidade com população";

    internal static string? LongevityViolation(WorldState world)
    {
        int max = world.PopulationRules.LifeTable.MaxLongevityYears;
        var oldest = world.Npcs.Where(n => n.IsAlive).Select(n => (Npc: n, Age: n.AgeYears(world.CurrentDate)))
            .OrderByDescending(x => x.Age).FirstOrDefault();
        return oldest.Npc is not null && oldest.Age > max ? $"npc {oldest.Npc.Id.Value} vivo com {oldest.Age} anos (máx {max})" : null;
    }

    /// <summary>Moeda total (carteiras, oficinas, cofres das cidades, obras pagas e riqueza dos pools) menos o saldo cunhado e destruído
    /// deve ser o total do início.</summary>
    internal static long NetCoin(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount + c.AggregatePool.WealthSum)
        + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0) // AD-184: o que a cidade (o celeiro) ou o fundador guardou na obra
        - (world.MoneyMinted.Amount - world.MoneyDestroyed.Amount);

    internal static string? CoinViolation(WorldState world, long initialNetCoin) =>
        NetCoin(world) == initialNetCoin ? null : $"moeda não conservada: {NetCoin(world)} contra {initialNetCoin} no início";

    private static (string Scenario, ReferenceCivilization.Request Request, JsonNode Baseline) Pinned()
    {
        var baseline = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "tests", "baselines", "civilization-diversity.json")))!["Reference"]!;
        var request = new ReferenceCivilization.Request(baseline["Scenario"]!.GetValue<string>(),
            baseline["FirstSeed"]!.GetValue<ulong>(), baseline["Seeds"]!.GetValue<int>(), baseline["Years"]!.GetValue<int>());
        return (File.ReadAllText(Path.Combine(Root(), "scenarios", request.Scenario)), request, baseline);
    }

    [Fact]
    [Trait("Category", "Heavy")]
    [Trait("Baseline", "Reference")]
    public void Reference_scenario_keeps_its_properties_for_every_seed_and_writes_the_report()
    {
        var (scenario, request, baseline) = Pinned();
        var results = ReferenceCivilization.All(scenario, request);
        Assert.Equal(ReferenceCivilization.SeedsOf("0/1", request), results.Select(r => r.Run.Seed));
        Assert.All(results, r => Assert.Equal(request.Years, r.Run.Years.Count)); // corrida cortada não passa por inteira

        string json = CivilizationReport.ToJson(request.Scenario, results.Select(r => r.Run).ToList());
        string artifact = Path.Combine(Root(), "artifacts", "civ-report-reference.json");
        Directory.CreateDirectory(Path.GetDirectoryName(artifact)!);
        File.WriteAllText(artifact, json);

        var violations = results.SelectMany(r => r.Violations).ToList();
        Assert.True(violations.Count == 0, string.Join("\n", violations.OrderBy(v => v).Take(20)));
        var diversity = JsonNode.Parse(json)!["summary"]!["diversity"]!;
        Assert.True(baseline["Diversity"] is not null, "baseline sem Reference.Diversity: bash scripts/refresh-reference.sh <pasta das corridas>");
        Assert.Equal(baseline["Diversity"]!["Index"]!.GetValue<double>(), diversity["index"]!.GetValue<double>(), 12);
        foreach (var (name, expected) in baseline["Diversity"]!["ByMetric"]!.AsObject())
            Assert.Equal(expected!.GetValue<double>(), diversity["byMetric"]![name]!.GetValue<double>(), 12);
    }

    /// <summary>O passo do runner de shard da noite: sem <c>LW_REFERENCE_SHARD</c> não faz nada.</summary>
    [Fact]
    [Trait("Category", "ReferenceShard")]
    public void Simulate_this_shard_of_the_reference_and_write_its_runs()
    {
        if (ReferenceCivilization.ShardSpec is not { } shard) return;
        string dir = ReferenceCivilization.RunsDir ?? throw new InvalidOperationException("LW_REFERENCE_SHARD sem LW_REFERENCE_DIR");
        var (scenario, request, _) = Pinned();
        var seeds = ReferenceCivilization.SeedsOf(shard, request);
        Assert.NotEmpty(seeds);
        Directory.CreateDirectory(dir);
        Parallel.ForEach(seeds, seed => File.WriteAllText(ReferenceCivilization.FileOf(dir, seed),
            ReferenceCivilization.Serialize(request.Scenario, ReferenceCivilization.Simulate(scenario, seed, request.Years))));
    }

    /// <summary>Juntar os shards dá o relatório de uma corrida só: a série volta do arquivo sem mudar um dígito.</summary>
    [Fact]
    public void A_reference_run_survives_the_file_and_the_shards_cover_every_seed_once()
    {
        var (scenario, request, _) = Pinned();
        var result = ReferenceCivilization.Simulate(scenario, request.FirstSeed, 1) with { Violations = ["seed 1: exemplo"] };
        var back = ReferenceCivilization.Deserialize(ReferenceCivilization.Serialize(request.Scenario, result));

        Assert.Equal(CivilizationReport.ToJson(request.Scenario, [result.Run]), CivilizationReport.ToJson(request.Scenario, [back.Run]));
        Assert.Equal(result.Violations, back.Violations);
        var all = ReferenceCivilization.SeedsOf("0/1", request);
        Assert.Equal(request.Seeds, all.Length);
        Assert.Equal(all, Enumerable.Range(0, 4).SelectMany(k => ReferenceCivilization.SeedsOf($"{k}/4", request)).Order());
        foreach (var bad in new[] { "4/4", "-1/4", "1/0", "x", "1/2/3" })
            Assert.Throws<ArgumentException>(() => ReferenceCivilization.SeedsOf(bad, request));
    }

    /// <summary>#141: o mapa e o passo do cenário são os do motor (1,5 m por célula, 1,4 m/s). Com a célula de 0,3 h da escala antiga o
    /// adulto passava 10 h por dia andando dentro da própria vila.</summary>
    [Fact]
    public void Reference_scenario_uses_the_engine_scale()
    {
        var (world, _) = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(Root(), "scenarios", "test-civilization.json"))).Value;
        Assert.Equal(LivingWorld.Domain.Geography.WorldScale.CellBaseHours, world.Map.Cost.Base, 6);
        Assert.True(world.Map.Width * LivingWorld.Domain.Geography.WorldScale.CellMeters >= 200, "o mapa não cabe três vilas de casas em metros");
    }

    /// <summary>#141: na vila de referência ninguém troca de cidade todo dia (antes, com o mapa cheio, as 42 casas mudavam as 30 vezes do mês).</summary>
    [Fact]
    public void Families_of_the_reference_scenario_do_not_move_every_day()
    {
        var (world, clock) = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(Root(), "scenarios", "test-civilization.json"))).Value;
        const int days = 60;
        var moving = new HashSet<long>();
        int moves = 0;
        for (int hour = 0; hour < days * world.Calendar.HoursPerDay; hour++)
        {
            clock.Run(world, 1);
            foreach (var h in world.Households)
                if (h.PendingRelocationCity is null) moving.Remove(h.Id.Value);
                else if (moving.Add(h.Id.Value)) moves++;
        }
        int houseDays = world.Households.Count(h => !h.IsEmpty) * days; // com o mapa cheio era uma mudança por casa e por dia
        Assert.True(moves * 10 < houseDays, $"{moves} mudanças em {houseDays} dias de casa");
    }

    // ---- pares de mutação (rápidos, sem Heavy): cada verificação aceita o estado são e reprova o estado quebrado ----

    private static WorldYearSample Sample(params double[] populations) => new(
        7, 0, new Dictionary<string, double>(),
        populations.Select((p, i) => new CitySample($"c{i}", new Dictionary<string, double> { ["population"] = p })).ToList());

    [Fact]
    public void Extinction_check_accepts_one_living_city_and_rejects_none()
    {
        Assert.Null(ExtinctionViolation(Sample(0, 1)));
        Assert.NotNull(ExtinctionViolation(Sample(0, 0)));
        Assert.NotNull(ExtinctionViolation(Sample()));
    }

    [Fact]
    public void Longevity_check_accepts_the_limit_and_rejects_one_year_over()
    {
        var (world, clock) = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(Root(), "scenarios", "test-civilization.json"))).Value;
        clock.Run(world, world.Calendar.HoursPerDay);
        Assert.Null(LongevityViolation(world));

        int max = world.PopulationRules.LifeTable.MaxLongevityYears;
        var old = world.Npcs.First(n => n.IsAlive);
        var born = world.CurrentDate.AddYears(-(max + 1));
        var atLimit = world.CurrentDate.AddYears(-max);
        SetBirth(old, atLimit);
        Assert.Null(LongevityViolation(world));
        SetBirth(old, born);
        Assert.NotNull(LongevityViolation(world));
    }

    private static void SetBirth(Npc npc, WorldDate date) =>
        typeof(Npc).GetField("<BirthDate>k__BackingField", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(npc, date);

    [Fact]
    public void Coin_check_accepts_a_wallet_move_and_rejects_a_coin_from_nowhere()
    {
        var (world, clock) = ScenarioLoaderV2.LoadWorld(File.ReadAllText(Path.Combine(Root(), "scenarios", "test-civilization.json"))).Value;
        long start = NetCoin(world);
        clock.Run(world, world.Calendar.HoursPerDay * 30);
        Assert.Null(CoinViolation(world, start));

        world.Npcs.First(n => n.IsAlive).CreditWallet(new Money(1)); // moeda criada fora do livro de cunhagem
        Assert.NotNull(CoinViolation(world, start));
    }
}
