using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#765, sob demanda (não é gate): quanto os poderes ligados custam por hora simulada, separando o custo fixo (ninguém com poder) do custo
/// por portador, e o hash de mundos com poderes, para comparar duas árvores. <c>LW_POWER_COST_OUT=dir bash scripts/test.sh --project longrunning
/// --filter PowerCostReport</c> escreve <c>cost.txt</c> e <c>hashes.txt</c>; <c>LW_POWER_COST_SAVES=dir</c> guarda ali mundos salvos, e a segunda
/// árvore abre os que a primeira salvou. <c>LW_POWER_COST_SEEDS</c>, <c>LW_POWER_COST_ROUNDS</c> e <c>LW_POWER_COST_HOURS</c> ajustam o tamanho; zero sementes pula os hashes, zero rodadas pula o custo.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Scenario")]
[Trait("Category", "Measure")]
[Trait("Category", "Report")]
public sealed class PowerCostReport
{
    private const int Chunk = 120;

    /// <summary>Poder que ninguém herda e ninguém oferece à decisão, sem efeito na fome nem na fertilidade: com e sem portador o mundo anda igual, e a
    /// diferença é só o custo de tê-lo.</summary>
    private const string Inert = """
        { "Enabled": true, "Descriptors": [{ "Id": "parado", "Source": "medida", "Effects": ["npc.health:+8"], "Mode": "Triggered", "Reliability": "Guaranteed",
          "Genetics": { "AlleleFrequency": 0, "MutationRate": 0, "HungerMultiplier": 1, "ThirstMultiplier": 1, "FertilityMultiplier": 1 } }] }
        """;

    /// <summary>O poder do pacote <c>vigia-do-farol</c>, o da medida da issue.</summary>
    private const string Lighthouse = """
        { "Enabled": true, "Descriptors": [{ "Id": "lume-do-farol", "Source": "linhagem do farol", "Effects": ["area:radius:3", "npc.health:+8"], "Mode": "Active",
          "Costs": ["carrier.sleep:12", "carrier.hunger:6"], "Reliability": "Guaranteed", "Manifestations": ["luz âmbar na pele"],
          "Genetics": { "Mode": "Dominant", "AlleleFrequency": 0.03, "Penetrance": 0.8, "OnsetAgeMeanYears": 14, "OnsetAgeStdDevYears": 2 } }] }
        """;

    private static int Read(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value >= 0 ? value : fallback;

    [Fact]
    public void Report()
    {
        string dir = Environment.GetEnvironmentVariable("LW_POWER_COST_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-power-cost");
        Directory.CreateDirectory(dir);
        int seeds = Read("LW_POWER_COST_SEEDS", 1), rounds = Read("LW_POWER_COST_ROUNDS", 1), hours = Read("LW_POWER_COST_HOURS", 1440);
        if (seeds > 0) File.WriteAllText(Path.Combine(dir, "hashes.txt"), Hashes(seeds, hours, Environment.GetEnvironmentVariable("LW_POWER_COST_SAVES")));
        if (rounds > 0) File.WriteAllText(Path.Combine(dir, "cost.txt"), Cost(hours, rounds));
        Assert.True(Directory.EnumerateFiles(dir).Any());
    }

    // ---- custo ----

    private sealed record Arm(string Name, string? Block, int Carriers);

    private static string Cost(int hours, int rounds)
    {
        Arm[] arms = [new("sem-bloco", null, 0), new("ligado-sem-portador", Inert, 0), new("um-portador", Inert, 1), new("todos-portadores", Inert, int.MaxValue),
            new("vigia-do-farol", Lighthouse, 0), new("sem-bloco-de-novo", null, 0)]; // o último é a prova A/A: o que ele difere do primeiro é ruído
        int chunks = hours / Chunk;
        var micros = new double[arms.Length, chunks];
        var bytes = new long[arms.Length];
        var carriers = new double[arms.Length];
        var ends = new string[arms.Length];
        for (int round = 0; round < rounds; round++)
        {
            var worlds = arms.Select(a => Village(1, a.Block, a.Carriers)).ToArray();
            Array.Clear(bytes);
            Array.Clear(carriers);
            foreach (var (world, clock) in worlds) clock.Run(world, 240); // aquece o JIT e os caches do mundo
            for (int c = 0; c < chunks; c++)
                for (int k = 0; k < arms.Length; k++)
                {
                    int a = (k + c + round) % arms.Length; // a ordem gira: o ruído da máquina se reparte entre os braços
                    var (world, clock) = worlds[a];
                    long before = GC.GetTotalAllocatedBytes(true), started = Stopwatch.GetTimestamp();
                    clock.Run(world, Chunk);
                    double took = Stopwatch.GetElapsedTime(started).TotalMicroseconds;
                    bytes[a] += GC.GetTotalAllocatedBytes(true) - before;
                    carriers[a] += world.LivingCarriers().Count;
                    micros[a, c] = round == 0 ? took : Math.Min(micros[a, c], took); // o menor de cada trecho entre as rodadas
                }
            for (int a = 0; a < arms.Length; a++)
                ends[a] = $"vivos={worlds[a].World.Npcs.Count(n => n.IsAlive)} eventos={worlds[a].World.NextHistoryEventId}";
        }

        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        double Micros(int a) => Enumerable.Range(0, chunks).Sum(c => micros[a, c]) / (chunks * Chunk);
        for (int a = 0; a < arms.Length; a++)
            sb.AppendLine(inv, $"{arms[a].Name,-22} bytes/h={(double)bytes[a] / (chunks * Chunk),9:F1} ({100.0 * bytes[a] / bytes[0]:F2}%)  us/h={Micros(a),8:F2} ({100 * Micros(a) / Micros(0):F2}%)  portadores={carriers[a] / chunks:F2}  {ends[a]}");
        double perCarrier = (double)(bytes[3] - bytes[2]) / (chunks * Chunk) / Math.Max(1, (carriers[3] - carriers[2]) / chunks);
        sb.AppendLine(inv, $"por portador parado: {perCarrier:F1} bytes/h, {(Micros(3) - Micros(2)) / Math.Max(1, (carriers[3] - carriers[2]) / chunks):F3} us/h");

        foreach (var arm in new[] { arms[1], arms[3] })
        {
            var (world, clock) = Village(1, arm.Block, arm.Carriers);
            var report = SystemProfiler.Measure(world, clock, warmupTicks: 240, 720);
            sb.AppendLine(inv, $"-- bytes/h por sistema, {arm.Name} (portadores={world.LivingCarriers().Count}, total={(double)report.TotalAllocatedBytes / 720:F0})");
            foreach (var s in report.Systems.Where(s => s.Name.StartsWith("Extraordinary", StringComparison.Ordinal) || s.Name is "DimensionPortal" or "PowerRealtime"))
                sb.AppendLine(inv, $"   {s.Name,-28} {(double)s.AllocatedBytes / 720,9:F1}  {s.Milliseconds * 1000 / 720,8:F3} us/h");
        }
        return sb.ToString();
    }

    private static (WorldState World, WorldClock Clock) Village(int seed, string? block, int carriers)
    {
        var node = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!.AsObject();
        node["Seed"] = seed;
        if (block is not null) node["Extraordinary"] = JsonNode.Parse(block);
        var loaded = ScenarioLoaderV2.LoadWorld(node.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, _) = loaded.Value;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive).Take(carriers).ToList()) // direto no estado: conceder por evento viraria lembrança e mudaria o mundo
            world.UpsertExtraordinaryCarrier(ExtraordinaryStateSystem.Resolve(world, npc, ["parado"]));
        return loaded.Value;
    }

    // ---- mundo igual ----

    private static string Hashes(int seeds, int hours, string? saves)
    {
        var sb = new StringBuilder();
        for (int seed = 1; seed <= seeds; seed++)
        {
            var villages = new (string Name, Func<(WorldState World, WorldClock Clock)> Make)[]
            {
                ("sem-bloco", () => Village(seed, null, 0)),
                ("sem-portador", () => Village(seed, Inert, 0)),
                ("vigia-do-farol", () => Village(seed, Lighthouse, 0)),
                ("genetica", () => ScenarioRunner.Create((ulong)seed, extraordinary: PowerGeneticsReport.ReferenceScenario())),
                ("de-tudo", () => EveryKind((ulong)seed)),
            };
            foreach (var (name, make) in villages)
            {
                var (world, clock) = make();
                string seen = name == "de-tudo" ? RunWatching(world, clock, hours) : "";
                if (seen.Length == 0) clock.Run(world, hours);
                sb.Append(Line($"{name} semente={seed} h={hours}{seen}", world));
                if (saves is null) continue;
                Directory.CreateDirectory(saves);
                string file = Path.Combine(saves, $"{name}-{seed}.json");
                if (!File.Exists(file)) File.WriteAllText(file, WorldSnapshot.Serialize(world));
                var reopened = WorldSnapshot.Deserialize(File.ReadAllText(file));
                sb.Append(Line($"{name} semente={seed} salvo-e-aberto", reopened));
                new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: reopened.Extraordinary)).Run(reopened, 720);
                sb.Append(Line($"{name} semente={seed} salvo-e-aberto+720h", reopened));
            }
        }
        return sb.ToString();
    }

    private static string Line(string label, WorldState world) =>
        $"{label}: {WorldSnapshot.CanonicalHash(world)} {WorldSnapshot.VolatileHash(world)} portadores={world.ExtraordinaryCarriers.Count} "
        + $"usos={world.ExtraordinaryCarriers.Sum(c => c.UseCount)} eventos={world.NextHistoryEventId}\n";

    /// <summary>Anda e conta, de 7 em 7 h, energia acertada, forma ativa e fraqueza: a comparação só vale se elas aconteceram.</summary>
    private static string RunWatching(WorldState world, WorldClock clock, int hours)
    {
        int energy = 0, form = 0, weak = 0, turns = 0;
        var weakened = new Dictionary<long, bool>();
        for (int left = hours; left > 0; left -= 7)
        {
            clock.Run(world, Math.Min(7, left));
            foreach (var (state, npc) in world.LivingCarriers())
            {
                if (state.Runtime?.EnergyMilli is not null) energy++;
                if (state.Runtime?.FormId is not null) form++;
                bool now = state.Runtime?.WeakenedBy is not null;
                if (now) weak++;
                if (weakened.TryGetValue(npc.Id.Value, out bool before) && before != now) turns++;
                weakened[npc.Id.Value] = now;
            }
        }
        Assert.True(energy > 0 && form > 0 && weak > 0, $"energia={energy} forma={form} fraqueza={weak} viradas={turns}");
        return $" energia={energy} forma={form} fraqueza={weak} viradas={turns}";
    }

    /// <summary>A vila do código com um poder de cada condição, modo e efeito contínuo, mais energia, formas (uma que gasta, uma sem prazo), fraqueza
    /// perto da casa de quem tem o poder frágil e flora, repartidos entre os fundadores, e um possuído.</summary>
    private static (WorldState World, WorldClock Clock) EveryKind(ulong seed)
    {
        static PowerDescriptor Power(string id, string mode, string[] effects, string? when = null) =>
            new(id, "medida", effects, mode, [], "Guaranteed", [], [], [], [], ManifestationCondition: when);
        PowerDescriptor[] powers =
        [
            Power("noite", "Active", ["npc.health:5"], "world:is-night") with { Appearance = new(1.2, "cinza", "sombra"), SenescenceRateMultiplier = 0.5 },
            Power("dia", "Conditional", ["attribute.strength:2"], "world:hour-range:6-18") with { Appearance = new(1.5, "azul", "luz") },
            Power("ciclo", "Conditional", ["npc.health:3"], "world:tick-cycle:72:6:30"),
            Power("sono", "Conditional", ["npc.health:2"], "carrier:action:sleep"),
            Power("etapas", "Active", ["npc.health:1"]) with { Stages = [new(20, null, ["npc.health:4"]), new(null, 5, ["npc.health:6"])] },
            Power("fera", "Triggered", ["fauna.dominate:3"]),
            Power("animo", "Passive", ["mind.alter-trait:agreeableness:+10"], "world:hour-range:20-20"),
            Power("porta", "Passive", ["dimension.portal:1,1:5,5"], "world:hour-range:12-12"),
            Power("sentidos", "Triggered", ["attribute.perception:3"]),
            Power("reserva", "Active", ["npc.health:2"]) with
            {
                Energy = new(100, ["rest:5", "sun:3", "food:2"], Start: 0.5, MasteryPerUse: 0.5, MasteryScale: 0.5),
                Forms = [new("acesa", ["attribute.strength:3"], ["sentidos"], [], [], ["asleep"], DrainPerSecond: 0.001, CooldownMs: 3_600_000, Scale: 1.5, EnergyFactor: 2)],
            },
            Power("vulto", "Active", ["npc.health:1"]) with { Forms = [new("alta", ["attribute.strength:2"], [], [], [], [], Scale: 1.3)] },
            Power("fragil", "Triggered", ["attribute.strength:1"]) with { IntrinsicVulnerabilities = ["brasa:2"] },
            Power("verde", "Triggered", ["flora.growth-rate:2", "area:radius:4"], "world:hour-range:8-16"),
        ];
        var plain = ScenarioRunner.Create(seed).World;
        var home = plain.Npcs.Where(n => n.IsAlive).ElementAt(Array.FindIndex(powers, p => p.Id == "fragil")).CurrentLocation; // o primeiro que terá o poder frágil
        var origins = new PowerOriginRules(PowerEnvironment.Usual, [new PowerEmitter("pedra", "brasa", $"place:{home.X}:{home.Y}", 1.5 * plain.Players.CellM, 0)], [], []);
        var (world, clock) = ScenarioRunner.Create(seed, extraordinary: new ExtraordinaryScenarioData(true, powers) { Origins = origins });
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var people = world.Npcs.Where(n => n.IsAlive).Take(30).ToList();
        for (int i = 0; i < people.Count; i++)
        {
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, people[i].Id, powers[i % powers.Length].Id).IsSuccess);
            if (i % 4 == 0) Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, people[i].Id, powers[(i + 3) % powers.Length].Id).IsSuccess);
        }
        foreach (var npc in people)
            foreach (var (_, form) in PowerForms.All(world, world.CarrierOf(npc.Id)!).ToList())
                _ = PowerForms.Switch(world, ctx, npc, form.Id); // quem não pode agora (dormindo) fica sem; a contagem confere que alguém assumiu
        world.UpsertExtraordinaryCarrier(world.CarrierOf(people[1].Id)! with { PossessedBy = people[0].Id });
        return (world, clock);
    }

    private static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("LivingWorld.sln não encontrado");
    }
}
