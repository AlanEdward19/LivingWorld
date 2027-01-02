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
        // #115: LW_MEASURE_CULTURE=1 liga a cultura do preset (o custo dela na mesma árvore)
        if (Environment.GetEnvironmentVariable("LW_MEASURE_CULTURE") == "1") world.UseCultures(new LivingWorld.Domain.Cultures.CultureRules());
        // #116: LW_MEASURE_ORGANIZATIONS=1 liga as organizações do preset (o custo delas na mesma árvore); "plain", as mesmas sem aval nem ensino (#786)
        if (Environment.GetEnvironmentVariable("LW_MEASURE_ORGANIZATIONS") is "1" or "plain")
        {
            var preset = new LivingWorld.Domain.Organizations.OrganizationRules();
            world.UseOrganizations(Environment.GetEnvironmentVariable("LW_MEASURE_ORGANIZATIONS") == "1" ? preset
                : preset with { Types = [.. preset.Types.Select(t => t with { Guarantee = null, Teaching = 0 })] });
        }
        // LW_MEASURE_NO_INVENTION=1 desliga a invenção (AD-143): mede o custo dela na mesma árvore, com o mesmo código
        if (Environment.GetEnvironmentVariable("LW_MEASURE_NO_INVENTION") == "1") world.UseInvention(null);
        // LW_MEASURE_CHEMISTRY=1 liga o bloco opcional Invention.Chemistry (#177): mede o custo dele ligado
        if (Environment.GetEnvironmentVariable("LW_MEASURE_CHEMISTRY") == "1")
            world.UseInvention((world.InventionRules ?? LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultInventionRules) with { Chemistry = new LivingWorld.Domain.Invention.ChemistryRules() });
        // LW_MEASURE_SIGNALS=1 liga o bloco opcional Invention.Signals (#187): mede o custo dele ligado
        if (Environment.GetEnvironmentVariable("LW_MEASURE_SIGNALS") == "1")
            world.UseInvention((world.InventionRules ?? LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultInventionRules) with { Signals = LivingWorld.Domain.Invention.SignalRules.Default });
        // LW_MEASURE_CARGO=1 liga a carga como coisa física (#176): peça num lugar só, tampa, material, peixe e vista
        if (Environment.GetEnvironmentVariable("LW_MEASURE_CARGO") == "1" && world.InventionRules is { } invention)
            world.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(invention));
        // LW_MEASURE_AIR=1 liga ir pelo ar (#178) sobre a carga puxada: compare com LW_MEASURE_HAUL=1
        else if (Environment.GetEnvironmentVariable("LW_MEASURE_AIR") == "1" && world.InventionRules is { } flown)
            world.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(flown) with { Haul = new LivingWorld.Domain.Invention.HaulRules(), Air = new LivingWorld.Domain.Invention.AirRules() });
        // LW_MEASURE_HAUL=1 liga a carga puxada (#179) sobre a de cima: compare com LW_MEASURE_CARGO=1
        else if (Environment.GetEnvironmentVariable("LW_MEASURE_HAUL") == "1" && world.InventionRules is { } hauled)
            world.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(hauled) with { Haul = new LivingWorld.Domain.Invention.HaulRules() });
        // LW_MEASURE_MULTIVERSE=1 liga o bloco Multiverse (#690): mede o custo dele na mesma árvore
        if (Environment.GetEnvironmentVariable("LW_MEASURE_MULTIVERSE") == "1") world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules());
        // LW_MEASURE_MULTIVERSE=incursions liga também as incursões (#691), sem nenhuma em curso
        if (Environment.GetEnvironmentVariable("LW_MEASURE_MULTIVERSE") == "incursions") world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules { Incursions = LivingWorld.Domain.Multiverse.Incursions.IncursionRules.Default });
        // LW_MEASURE_MULTIVERSE=passages declara também uma travessia em etapas (#1166), sem ninguém atravessando
        if (Environment.GetEnvironmentVariable("LW_MEASURE_MULTIVERSE") == "passages")
            world.UseMultiverse(new LivingWorld.Domain.Multiverse.MultiverseRules { Passages = [new LivingWorld.Domain.Multiverse.PassageRules { Id = "medida" }] });
        // LW_MEASURE_IMPACT=1 liga Players.Impact e Players.Fast (#1191, #1163): mede os blocos presentes sem ninguém ser empurrado
        if (Environment.GetEnvironmentVariable("LW_MEASURE_IMPACT") == "1")
            world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.ForNewWorld(world.Players)); // #1383: a regra de um mundo novo
        // LW_MEASURE_COURT=1 liga a corte (#165); =rondas soma a visita ao preso e a ronda da guarda (#1022, #1020): compare os dois
        if (Environment.GetEnvironmentVariable("LW_MEASURE_COURT") is "1" or "rondas" && world.CrimeRules is { } crime)
        {
            var court = crime.Court ?? new LivingWorld.Domain.Crime.CourtRules();
            world.UseCrime(crime with { Court = Environment.GetEnvironmentVariable("LW_MEASURE_COURT") == "1" ? court : court with { JailVisits = new(), Patrol = new() } });
        }
        // LW_MEASURE_FIRE=1 liga o incêndio com as causas padrão (#210): mede o custo dele e a vila com e sem fogo, nas mesmas seeds
        if (Environment.GetEnvironmentVariable("LW_MEASURE_FIRE") == "1") world.UseFire(new LivingWorld.Domain.Fire.FireRules());
        // LW_MEASURE_FIRE=quieto sorteia todo dia as mesmas causas com chance ínfima: o custo de ter o bloco sem ninguém queimando
        else if (Environment.GetEnvironmentVariable("LW_MEASURE_FIRE") == "quieto")
        {
            var rules = new LivingWorld.Domain.Fire.FireRules();
            world.UseFire(rules with { Causes = [.. rules.Causes.Select(c => c with { Rate = c.Rate * 1e-9 })] });
        }
        // LW_MEASURE_REFUSED=1 liga a gestação interrompida e o infanticídio com os costumes padrão (#1436)
        if (Environment.GetEnvironmentVariable("LW_MEASURE_REFUSED") == "1")
            world.UseCrime(world.CrimeRules! with { RefusedBirth = new LivingWorld.Domain.Crime.RefusedBirthRules() });
        // LW_MEASURE_COSMOS=1 declara o universo padrão (#688): mede o bloco presente com o céu calmo
        if (Environment.GetEnvironmentVariable("LW_MEASURE_COSMOS") == "1") world.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules());
        // LW_MEASURE_TRADES=1 liga o nascimento de ofícios (#96)
        if (Environment.GetEnvironmentVariable("LW_MEASURE_TRADES") == "1") world.UseTrades(null, new LivingWorld.Domain.Population.Trades.EmergentTradeRules());
        // LW_MEASURE_NAMES=1 liga nomes por cultura, limiar de novidade e linhagens (#61)
        if (Environment.GetEnvironmentVariable("LW_MEASURE_NAMES") == "1")
        {
            world.UseEmergentNames(new LivingWorld.Domain.Naming.EmergentNameRules(), new LivingWorld.Domain.Invention.NoveltyRules());
            world.UseLineages(new LivingWorld.Domain.Population.Lineages.LineageRules());
        }
    }

    /// <summary>ADR-0073: LW_MEASURE_POWERS=plain mede com um poder antigo em 1 de cada 20 pessoas; =realtime dá às mesmas o poder com energia, formas,
    /// golpe, reação da cidade e origens. Os dois braços comparados separam o custo dos blocos novos do custo de ter poderes. O sufixo
    /// <c>-none</c> declara o mesmo dado sem ninguém com poder; <c>-sight</c> soma ver através de parede e o bloco <c>Conduct</c> (#825);
    /// <c>-mineral</c> põe o que o enfraquece em 20 m no meio da cidade; <c>-weakness</c> dá a ele uma regra própria (#1155); <c>-weakness-town</c>, na cidade inteira.
    /// <c>-daily</c> troca o golpe por um efeito que o NPC usa no dia a dia e que cobra; <c>-toll</c> é o mesmo com o preço no corpo (#1158);
    /// <c>-sun</c> dá à energia dele o bloco do céu (#1156); <c>-mastery-daily</c> soma a <c>-daily</c> o domínio do poder e as lições (#1444).</summary>
    private static string? Powers => Environment.GetEnvironmentVariable("LW_MEASURE_POWERS") is { Length: > 0 } mode ? mode : null;

    internal static LivingWorld.Domain.Extraordinary.ExtraordinaryScenarioData? MeasuredPowers(string? asked = null)
    {
        if ((asked ?? Powers) is not { } mode) return null;
        bool real = mode.StartsWith("realtime", StringComparison.Ordinal);
        string blocks = real
            ? """
              , "Energy": { "Max": 100, "Start": 0.5, "Regen": ["rest:5", "sun:3"], "ChargePerSecond": 1, "MasteryPerUse": 0.1@SUN },
              "Forms": [{ "Id": "alta", "Effects": ["attribute.strength:3"], "Scale": 1.5, "DrainPerSecond": 0.01, "Loss": ["asleep", "weakness"], "Learn": ["training:5"] }],
              "Cast": { "DurationMs": 500, "CooldownMs": 2000 }
              """.Replace("@SUN", mode.EndsWith("-sun", StringComparison.Ordinal) ? """
              , "WeakBelow": 40, "Sun": { "Height": 100, "Eclipse": true, "Weather": { "Rain": 40, "Snow": 40, "Storm": 10 }, "PerKm": 10,
                "Stars": [{ "FromK": 5000, "ToK": 6500, "Percent": 120, "Name": "amarela" }], "Store": { "Max": 200, "Keep": 10, "PerHour": 2 } }
              """ : "", StringComparison.Ordinal) : "";
        bool everywhere = mode.EndsWith("-weakness-town", StringComparison.Ordinal), weak = everywhere || mode.EndsWith("-weakness", StringComparison.Ordinal);
        bool near = weak || mode.EndsWith("-mineral", StringComparison.Ordinal);
        string mineral = near ? $$""", { "Id": "veio", "Type": "brasa-viva", "Source": "near:town:0", "RadiusM": {{(everywhere ? 200 : 20)}} }""" : "";
        string rules = weak
            ? """
              , "Weaknesses": [{ "Type": "brasa-viva", "CutPercent": 60, "FullWithinM": 10, "FullDoseSeconds": 7200, "AfterSeconds": 3600, "Trait": "agreeableness:-10",
                "Emotion": "fear:20", "Damage": ["luz"], "BlockedBy": ["wall:stone"] }]
              """ : "";
        string origins = real
            ? $$"""
              , "Origins": { "Emitters": [{ "Id": "pedra", "Type": "brasa", "Source": "place:5:5", "RadiusM": 30, "DosePerHour": 1 }{{mineral}}]{{rules}},
              "Exposures": [{ "Type": "brasa", "Threshold": 1000, "Powers": ["medido"], "DecayPerDay": 10 }] }
              """ : "";
        bool toll = mode.EndsWith("-toll", StringComparison.Ordinal), daily = toll || mode.EndsWith("-daily", StringComparison.Ordinal);
        if (toll)
            blocks += """
                , "Toll": { "StrainPerUse": 5, "RestPerHour": 1, "CostPercentPerStrain": 1, "HealthPerMissing": 0.1, "WearPerDay": 0.01,
                  "Harms": [{ "Harm": "sight:1", "Chance": 0.01, "CareDays": 5 }, { "Harm": "wound:5", "Chance": 0.05, "AboveStrain": 20 }] }
                """;
        bool sight = mode.EndsWith("-sight", StringComparison.Ordinal);
        if (sight) origins += """, "Conduct": { "SightM": 100, "DefenseSeconds": 90, "SeenStrikes": true }""";
        string effects = (real && !daily ? "\"attribute.strength:2\", \"combat.beam:luz:40:10\"" : "\"attribute.strength:2\"") + (sight ? ", \"perception.see-through:30\"" : "");
        string mastery = mode.Contains("-mastery", StringComparison.Ordinal) ? $", \"Mastery\": {LivingWorld.Simulation.Extraordinary.Culture.PowerMasteryLoader.Node().ToJsonString()}" : "";
        string reaction = real ? ", \"Reaction\": \"fear:40\"" : "";
        var loaded = LivingWorld.Simulation.Extraordinary.Culture.ExtraordinaryScenarioLoader.Load($$"""
            { "Extraordinary": { "Enabled": true, "Descriptors": [{ "Id": "medido", "Source": "medida", "Mode": "Active", "Reliability": "Guaranteed",
              "Effects": [{{effects}}], "Costs": [{{(daily ? "\"energy.spend:2\"" : "")}}], "IntrinsicVulnerabilities": ["brasa"{{(near ? ", \"brasa-viva\"" : "")}}], "Manifestations": ["brilho"]{{blocks}} }]{{mastery}},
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

    /// <summary>LW_MEASURE_AGAINST=&lt;modo&gt; compara, no mesmo processo, o modo de LW_MEASURE_POWERS com este: os dois mundos andam alternados e cada tick vale o
    /// melhor de LW_MEASURE_ROUNDS (padrão 6). O que a máquina oscila cai nos dois braços; serve para diferenças de poucos por cento (#1155).</summary>
    [Fact]
    public void MeasureAgainst()
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_AGAINST") is not { Length: > 0 } other || Powers is not { } mode) return;
        const int Ticks = 720;
        int rounds = int.TryParse(Environment.GetEnvironmentVariable("LW_MEASURE_ROUNDS"), out int asked) && asked > 0 ? asked : 6;
        string[] modes = [other, mode];
        long[][] best = [new long[Ticks], new long[Ticks]], bytes = [new long[Ticks], new long[Ticks]];
        foreach (long[] arm in best) Array.Fill(arm, long.MaxValue);
        for (int round = 0; round < rounds; round++)
        {
            var arms = modes.Select(m =>
            {
                var made = ScaleScenarioFixture.CreateWorld(42, Population, objectCatalog: MeasuredCatalog(), climateRules: MeasuredClimate(42), extraordinary: MeasuredPowers(m));
                MaybeBrain(made.World);
                GrantPowers(made.World);
                return made;
            }).ToArray();
            GC.Collect();
            for (int t = 0; t < Ticks; t++)
                for (int turn = 0; turn < 2; turn++)
                {
                    int arm = (t + round + turn) % 2;
                    long before = GC.GetAllocatedBytesForCurrentThread(), from = Stopwatch.GetTimestamp();
                    arms[arm].Clock.Tick(arms[arm].World);
                    best[arm][t] = Math.Min(best[arm][t], Stopwatch.GetTimestamp() - from);
                    bytes[arm][t] = GC.GetAllocatedBytesForCurrentThread() - before;
                }
        }
        string line = string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $"{mode}/{other} time={(double)best[1].Sum() / best[0].Sum():F4} alloc={(double)bytes[1].Sum() / bytes[0].Sum():F4} microsPerTick={Stopwatch.GetElapsedTime(0, best[0].Sum()).TotalMicroseconds / Ticks:F0}->{Stopwatch.GetElapsedTime(0, best[1].Sum()).TotalMicroseconds / Ticks:F0}");
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_MEASURE_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-measure.txt"), line + Environment.NewLine);
    }

    /// <summary>LW_MEASURE_PLAYER=1 põe um personagem próprio de jogador no mundo (#1187, #955): mede a espera, os avisos e as propostas.</summary>
    private static void MaybePlayer(WorldState world)
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_PLAYER") != "1") return;
        var me = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is >= 20 and <= 40);
        var service = new LivingWorld.Simulation.Players.PlayerService(new LivingWorld.Infrastructure.EventLog.BufferingWorldEventSink());
        Assert.True(service.Incarnate(world, me.Id, "p1").IsSuccess);
        me.MarkPlayerCharacter("p1");
    }

    /// <summary>LW_MEASURE_TRAVELER=1 liga o multiverso e traz dez pessoas de outro universo: o custo com viajante presente. Com <c>all</c>, também a assinatura, o rastro e o guardião (#1172, #1173, #1174).</summary>
    private static void MaybeTravelers(WorldState world)
    {
        if (Environment.GetEnvironmentVariable("LW_MEASURE_TRAVELER") is not ("1" or "all")) return;
        var rules = new LivingWorld.Domain.Multiverse.MultiverseRules();
        world.UseMultiverse(rules);
        if (Environment.GetEnvironmentVariable("LW_MEASURE_TRAVELER") == "all") WatchHistory(world, rules);
        var (home, _) = ScaleScenarioFixture.CreateWorld(43, 100);
        home.UseMultiverse(rules);
        foreach (var npc in home.Npcs.Where(n => n.IsAlive && n.AgeYears(home.CurrentDate) is >= 20 and <= 45).Take(10).ToList())
            LivingWorld.Simulation.Multiverse.Crossing.Arrive(world, new(world, world.Rng, world.Scheduler), LivingWorld.Simulation.Multiverse.Crossing.Leave(home, new(home, home.Rng, home.Scheduler), npc, world.Seed));
    }

    private static void WatchHistory(WorldState world, LivingWorld.Domain.Multiverse.MultiverseRules rules) =>
        world.UseMultiverse(rules with { Signature = new(), Alteration = new(), Guardian = new() });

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
            if (Environment.GetEnvironmentVariable("LW_MEASURE_MODELS") is "on" or "off" &&
                world.InventionRules is { } invention)
                world.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(invention) with
                {
                    TransportModels = Environment.GetEnvironmentVariable("LW_MEASURE_MODELS") == "on"
                });
            GrantPowers(world);
            MaybePlayer(world);
            MaybeTravelers(world);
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
                sb.AppendLine($"scale{population} hash={WorldSnapshot.CanonicalHash(world)} snapshotBytesPerAlive={Encoding.UTF8.GetByteCount(WorldSnapshot.Serialize(world)) / Math.Max(1, world.Npcs.Count(n => n.IsAlive))} alive={world.Npcs.Count(n => n.IsAlive)}");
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
