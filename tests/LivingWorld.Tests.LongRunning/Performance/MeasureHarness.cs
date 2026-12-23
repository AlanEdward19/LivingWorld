using System.Diagnostics;
using System.Text;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>Medição antes/depois de mudanças de comportamento (não é gate). Rode com
/// <c>LW_MEASURE_OUT=arquivo dotnet test ... --filter MeasureHarness</c>: escreve µs/NPC-tick,
/// alocação, bytes de snapshot por NPC e a estabilidade da vila padrão (10 anos, 5 seeds).</summary>
// Determinístico (sem tempo de relógio): fora da coleção serial "Scale performance", roda em paralelo no verify.sh.
[Trait("Category", "Scenario")]
[Trait("Category", "Measure")]
[Trait("Category", "Report")] // sem asserção: fora do gate (scripts/test.sh), roda no --nightly e quando pedido no --filter
public class MeasureHarness
{
    private sealed class CountingSink : IWorldEventSink
    {
        public Dictionary<WorldEventKind, int> Counts { get; } = [];
        public void Record(WorldEvent e) => Counts[e.Kind] = Counts.GetValueOrDefault(e.Kind) + 1;
    }

    /// <summary>LW_MEASURE_OBJECTS=1 liga o catálogo de objetos com efeitos nos lares (mede o custo de ObjectUse); sem ele, como sempre.</summary>
    private static LivingWorld.Domain.Objects.ObjectCatalog? MeasuredCatalog()
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_OBJECTS") != "1") return null;
        var root = new System.Text.Json.Nodes.JsonObject();
        LivingWorld.Simulation.Objects.DefaultObjects.AddTo(root);
        ((System.Text.Json.Nodes.JsonObject)root["Furnishings"]!)["-1"] = new System.Text.Json.Nodes.JsonArray("bed", "table");
        foreach (var o in (System.Text.Json.Nodes.JsonArray)root["Objects"]!)
        {
            var id = (string)o!["id"]!;
            if (id == "bed") o["effects"] = new System.Text.Json.Nodes.JsonArray("sleep:0.5");
            if (id == "table") o["effects"] = new System.Text.Json.Nodes.JsonArray("eat:0.5");
        }

        return LivingWorld.Simulation.Objects.ObjectCatalogScenarioLoader.Load(root).Value;
    }

    /// <summary>LW_MEASURE_BRAIN=1 liga o cérebro com ganhos aprendidos (AD-142) em todos os mundos medidos; sem ele, como sempre.
    /// AD-160: <c>frozen</c> liga o mecanismo inteiro com ganhos presos em zero (escolhe igual à utilidade: separa o custo do mecanismo
    /// do efeito no mundo); <c>ad142</c> é o experimento como foi juntado (sem o corpo decidir na necessidade crítica).</summary>
    private static LivingWorld.Domain.Cognition.BrainRules? Brain =>
        Environment.GetEnvironmentVariable("LW_MEASURE_BRAIN") is { Length: > 0 } name
            ? LivingWorld.Domain.Cognition.BrainRules.Variant(name)
            : null;

    private static void MaybeBrain(WorldState world)
    {
        // AD-160b: o cenário liga o cérebro; LW_MEASURE_BRAIN=0 (ou off) mede sem, uma variante mede com ela
        if (Brain is { } brain) world.UseBrain(brain);
        // LW_MEASURE_NO_INVENTION=1 desliga a invenção (AD-143): mede o custo dela na mesma árvore, com o mesmo código
        if (Environment.GetEnvironmentVariable("LW_MEASURE_NO_INVENTION") == "1") world.UseInvention(null);
        // LW_MEASURE_CHEMISTRY=1 liga o bloco opcional Invention.Chemistry (#177): mede o custo dele ligado
        if (Environment.GetEnvironmentVariable("LW_MEASURE_CHEMISTRY") == "1")
            world.UseInvention((world.InventionRules ?? LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultInventionRules) with { Chemistry = new LivingWorld.Domain.Invention.ChemistryRules() });
        // LW_MEASURE_CARGO=1 liga a carga como coisa física (#176): peça num lugar só, tampa, material, peixe e vista
        if (Environment.GetEnvironmentVariable("LW_MEASURE_CARGO") == "1" && world.InventionRules is { } invention)
            world.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(invention));
        // LW_MEASURE_MULTIVERSE=1 liga o bloco Multiverse (#690): mede o custo dele na mesma árvore
        if (Environment.GetEnvironmentVariable("LW_MEASURE_MULTIVERSE") == "1") world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
        // LW_MEASURE_MULTIVERSE=incursions liga também as incursões (#691), sem nenhuma em curso
        if (Environment.GetEnvironmentVariable("LW_MEASURE_MULTIVERSE") == "incursions") world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules { Incursions = LivingWorld.Domain.Multiverse.Incursions.IncursionRules.Default });
        // LW_MEASURE_FIRE=1 liga o incêndio com as causas padrão (#210): mede o custo dele e a vila com e sem fogo, nas mesmas seeds
        if (Environment.GetEnvironmentVariable("LW_MEASURE_FIRE") == "1") world.UseFire(new LivingWorld.Domain.Fire.FireRules());
        // LW_MEASURE_FIRE=quieto sorteia todo dia as mesmas causas com chance ínfima: o custo de ter o bloco sem ninguém queimando
        else if (Environment.GetEnvironmentVariable("LW_MEASURE_FIRE") == "quieto")
        {
            var rules = new LivingWorld.Domain.Fire.FireRules();
            world.UseFire(rules with { Causes = [.. rules.Causes.Select(c => c with { Rate = c.Rate * 1e-9 })] });
        }
        // LW_MEASURE_COSMOS=1 declara o universo padrão (#688): mede o bloco presente com o céu calmo
        if (Environment.GetEnvironmentVariable("LW_MEASURE_COSMOS") == "1") world.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules());
    }

    /// <summary>ADR-0073: LW_MEASURE_POWERS=plain mede com um poder antigo em 1 de cada 20 pessoas; =realtime dá às mesmas o poder com energia, formas,
    /// golpe, reação da cidade e origens. Os dois braços comparados separam o custo dos blocos novos do custo de ter poderes. O sufixo
    /// <c>-none</c> declara o mesmo dado sem ninguém com poder; <c>-sight</c> soma ver através de parede e o bloco <c>Conduct</c> (#825).</summary>
    private static string? Powers => Environment.GetEnvironmentVariable("LW_MEASURE_POWERS") is { Length: > 0 } mode ? mode : null;

    private static LivingWorld.Domain.Extraordinary.ExtraordinaryScenarioData? MeasuredPowers()
    {
        if (Powers is not { } mode) return null;
        bool real = mode.StartsWith("realtime", StringComparison.Ordinal);
        string blocks = real
            ? """
              , "Energy": { "Max": 100, "Start": 0.5, "Regen": ["rest:5", "sun:3"], "ChargePerSecond": 1, "MasteryPerUse": 0.1 },
              "Forms": [{ "Id": "alta", "Effects": ["attribute.strength:3"], "Scale": 1.5, "DrainPerSecond": 0.01, "Loss": ["asleep", "weakness"], "Learn": ["training:5"] }],
              "Cast": { "DurationMs": 500, "CooldownMs": 2000 }
              """ : "";
        string origins = real
            ? """
              , "Origins": { "Emitters": [{ "Id": "pedra", "Type": "brasa", "Source": "place:5:5", "RadiusM": 30, "DosePerHour": 1 }],
              "Exposures": [{ "Type": "brasa", "Threshold": 1000, "Powers": ["medido"], "DecayPerDay": 10 }] }
              """ : "";
        bool sight = mode.EndsWith("-sight", StringComparison.Ordinal);
        if (sight) origins += """, "Conduct": { "SightM": 100, "DefenseSeconds": 90, "SeenStrikes": true }""";
        string effects = (real ? "\"attribute.strength:2\", \"combat.beam:luz:40:10\"" : "\"attribute.strength:2\"") + (sight ? ", \"perception.see-through:30\"" : "");
        string reaction = real ? ", \"Reaction\": \"fear:40\"" : "";
        var loaded = LivingWorld.Simulation.Extraordinary.Culture.ExtraordinaryScenarioLoader.Load($$"""
            { "Extraordinary": { "Enabled": true, "Descriptors": [{ "Id": "medido", "Source": "medida", "Mode": "Active", "Reliability": "Guaranteed",
              "Effects": [{{effects}}], "Costs": [], "IntrinsicVulnerabilities": ["brasa"], "Manifestations": ["brilho"]{{blocks}} }],
              "CulturalResponses": [{ "CultureId": 1, "Manifestation": "brilho", "Response": "costume"{{reaction}} }]{{origins}} } }
            """);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    /// <summary>LW_MEASURE_CARRIERS=n dá o poder às n primeiras pessoas, em vez de a 1 em 20 (#825).</summary>
    private static int? Carriers => int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_CARRIERS"), out int count) && count > 0 ? count : null;

    private static void GrantPowers(WorldState world)
    {
        if (Powers is null || Powers.EndsWith("-none", StringComparison.Ordinal)) return;
        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        foreach (var npc in (Carriers is { } count ? world.Npcs.Take(count) : world.Npcs.Where((_, i) => i % 20 == 0)).ToList())
            Assert.True(LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.GrantAuthored(world, ctx, npc.Id, "medido").IsSuccess);
    }

    /// <summary>LW_MEASURE_PLANET=1 (#311): o mesmo clima da cidade, com as tempestades do planeta passando por ela: o custo no tick da
    /// atmosfera e do oceano. A geração fica fora da medida (roda ao carregar).</summary>
    private static LivingWorld.Domain.Climate.ClimateRules? MeasuredClimate(ulong seed)
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_PLANET") != "1") return null;
        var planet = LivingWorld.Domain.Astronomy.PlanetRules.Earth with
        {
            Tectonics = LivingWorld.Domain.Tectonics.TectonicsRules.Earth,
            Atmosphere = LivingWorld.Domain.Atmosphere.AtmosphereRules.Earth,
            Ocean = LivingWorld.Domain.Ocean.OceanRules.Earth,
        };
        var climate = LivingWorld.Domain.Climate.ClimateRules.Default;
        var derived = LivingWorld.Simulation.Climate.CityClimatology.Apply(climate with { Weather = climate.Weather! with { Planet = planet } }, seed,
            ScenarioRunner.DefaultCalendar, null);
        return climate with { Weather = climate.Weather! with { Planet = planet, Site = derived.Weather!.Site! with { SeasonsFromPlanet = false } } };
    }

    /// <summary>LW_MEASURE_POP muda a população da medida de escala (padrão 1000); LW_MEASURE_SCALE_ONLY=1 pula vila e mundo ao vivo.</summary>
    private static int Population => int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_POP"), out int pop) && pop > 0 ? pop : 1000;

    [Fact]
    public void Measure()
    {
        var sb = new StringBuilder();
        // Perf: 1000 NPCs, 30 dias, melhor de 3 (ruído de máquina).
        double bestMicros = double.MaxValue, bestCpu = double.MaxValue, alloc = 0;
        int population = Population;
        for (int run = 0; run < 3; run++)
        {
            var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population, objectCatalog: MeasuredCatalog(), climateRules: MeasuredClimate(42), extraordinary: MeasuredPowers());
            MaybeBrain(world);
            GrantPowers(world);
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            long alive = 0, before = GC.GetTotalAllocatedBytes(true);
            var cpuBefore = Process.GetCurrentProcess().TotalProcessorTime; // AD-160b: CPU do processo, menos sensível à máquina cheia
            var sw = Stopwatch.StartNew();
            for (int t = 0; t < 720; t++) { alive += world.Npcs.Count(n => n.IsAlive); clock.Tick(world); }
            sw.Stop();
            bestCpu = Math.Min(bestCpu, (Process.GetCurrentProcess().TotalProcessorTime - cpuBefore).TotalMicroseconds / Math.Max(1, alive));
            bestMicros = Math.Min(bestMicros, sw.Elapsed.TotalMicroseconds / Math.Max(1, alive));
            alloc = (GC.GetTotalAllocatedBytes(true) - before) / 720.0;
            if (run == 2)
                sb.AppendLine($"scale{population} snapshotBytesPerAlive={Encoding.UTF8.GetByteCount(WorldSnapshot.Serialize(world)) / Math.Max(1, world.Npcs.Count(n => n.IsAlive))} alive={world.Npcs.Count(n => n.IsAlive)}");
        }
        sb.AppendLine($"scale{population} microsPerNpcTick={bestMicros:F3} allocPerTick={alloc:F0} cpuMicrosPerNpcTick={bestCpu:F3}");
        if (Environment.GetEnvironmentVariable("LW_MEASURE_SCALE_ONLY") == "1")
        {
            File.WriteAllText(Environment.GetEnvironmentVariable("LW_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-measure.txt"), sb.ToString());
            return;
        }

        // Vila padrão: 100 NPCs, 10 anos.
        for (ulong seed = 1; seed <= 5; seed++)
        {
            var (world, _) = ScenarioRunner.Create(seed);
            MaybeBrain(world);
            var sink = new CountingSink();
            var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
            var marks = new List<int>();
            var sw = Stopwatch.StartNew();
            for (int year = 1; year <= 10; year++)
            {
                clock.Run(world, 360 * 24);
                marks.Add(world.Npcs.Count(n => n.IsAlive));
            }
            sw.Stop();
            var living = world.Npcs.Where(n => n.IsAlive).ToList();
            double skill = living.Count == 0 ? 0 : living.Average(n => n.Skills.Values.Values.DefaultIfEmpty(0).Sum());
            sb.AppendLine($"village seed={seed} alive@1..10y=[{string.Join(",", marks)}] employed={living.Count(n => n.Employer is not null)} "
                + $"meanSkillSum={skill:F1} withMentor={living.Count(n => n.Mentor is not null)} ms={sw.ElapsedMilliseconds} "
                + $"events={string.Join(",", sink.Counts.OrderBy(k => k.Key).Select(k => $"{k.Key}:{k.Value}"))}");
        }

        // Mundo "ao vivo": scenarios/default.json pelo ScenarioLoaderV2 (cidades ligadas), 10 anos × 3 seeds.
        string json = File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json"));
        for (int seed = 1; seed <= 3; seed++)
        {
            var node = System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject();
            node["Seed"] = seed;
            var loaded = ScenarioLoaderV2.LoadWorld(node.ToJsonString());
            Assert.True(loaded.IsSuccess, loaded.Error);
            var (world, clock) = loaded.Value;
            MaybeBrain(world);
            var marks = new List<int>();
            var sw = Stopwatch.StartNew();
            for (int year = 1; year <= 10; year++)
            {
                clock.Run(world, 360 * 24);
                marks.Add(world.Npcs.Count(n => n.IsAlive));
            }
            sw.Stop();
            sb.AppendLine($"live seed={seed} alive@1..10y=[{string.Join(",", marks)}] cities={world.ActiveCities().Count()} buildings={world.Buildings.Count} workplaces={world.Workplaces.Count} ms={sw.ElapsedMilliseconds}");
        }
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-measure.txt"), sb.ToString());
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
