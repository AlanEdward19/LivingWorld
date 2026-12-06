using System.Diagnostics;
using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#278: medição (sem asserção) do custo do tick do sandbox (casal e vizinhos, 7 NPCs): CPU por NPC-ciclo e bytes por NPC-ciclo, em N repetições. Só roda com <c>LW_SANDBOX_PERF=1</c>
/// (saída em <c>LW_SANDBOX_PERF_OUT</c>, repetições em <c>LW_SANDBOX_PERF_REPS</c>, dias em <c>LW_SANDBOX_PERF_DAYS</c>); fora disso volta no primeiro teste. Comparar contra outro commit alternando as execuções.</summary>
[Trait("Category", "Perf")]
public class SandboxTickCostHarness
{
    [Fact]
    public void Measure_the_sandbox_tick_cost_per_npc_cycle()
    {
        if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF") != "1") return;
        int reps = int.TryParse(Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_REPS"), out var r) ? r : 5;
        int days = int.TryParse(Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_DAYS"), out var d) ? d : 20;
        var lines = new List<string>();
        for (int rep = -1; rep < reps; rep++) // a primeira (-1) aquece o JIT e não conta
        {
            var root = SandboxFixtures.Parse();
            root["Seed"] = 275UL;
            root["StartHour"] = 7;
            if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_NOPLAN") == "1") root["DayPlan"] = new System.Text.Json.Nodes.JsonObject { ["habits"] = new System.Text.Json.Nodes.JsonArray() }; // sem hábito, antecipação nem meta: o custo do resto
            if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_NOWAKE") == "1") { var plan = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.AsObject(); plan.Remove("wake"); root["DayPlan"] = plan.DeepClone(); } // #280: sem o bloco `wake` (só o custo do código)
            if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_ZERO") is { Length: > 0 } zero) // #281: zera um botão por vez (atribuição do custo): bed.<chave>, learnShare, chrono, spouse
            {
                var plan = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.AsObject();
                var rh = plan["rhythm"]!.AsObject();
                foreach (var k in zero.Split(','))
                {
                    if (k.StartsWith("bed.")) rh["bed"]![k[4..]] = 0;
                    else if (k == "learnShare") rh["learnShare"] = 0;
                    else if (k == "chrono") { rh["chrono"]!["spreadMin"] = 0; rh["chrono"]!["drawMin"] = 0; }
                    else if (k == "spouse") rh["noise"]!["thresholdDb"] = 120;
                }

                root["DayPlan"] = plan.DeepClone();
            }

            if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_NORHYTHM") == "1") { var plan = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.AsObject(); var rh = plan["rhythm"]!.AsObject(); rh["chrono"]!["spreadMin"] = 0; rh["chrono"]!["drawMin"] = 0; rh["learnShare"] = 0; foreach (var k in new[] { "darkPts", "chronoPts", "spousePts", "habitPts", "customPts", "awakePts" }) rh["bed"]![k] = 0; rh["noise"]!["thresholdDb"] = 120; root["DayPlan"] = plan.DeepClone(); } // #281: o controle do ritmo pessoal: mesmo código e mesmo dado, todos os botões do ritmo zerados (sem cronotipo, aprendizado, cônjuge, escuro, costume nem tempo de pé)
            if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_NOANSWER") == "1") { var social = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject(); social["rules"]!["visits"]!.AsObject().Remove("cannotAnswer"); root["Social"] = social.DeepClone(); } // #280: sem `cannotAnswer`
            var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.True(loaded.IsSuccess, loaded.Error);
            var (world, clock) = loaded.Value;
            world.UsePlayers(null);
            var marina = world.Npcs.Single(n => n.Name == "Marina");
            Assert.True(CareerWork.Hire(world, marina, "ensino", 0, world.FindWorkplace(new WorkplaceId(2))!, world.CurrentDate.TotalMilliseconds).IsSuccess);
            if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_VISIT") == "1") // #279 (15c): uma intenção de visita aberta (o vizinho que ninguém atendeu): o custo do retry por evento
            {
                var rafael = world.Npcs.Single(n => n.Name == "Rafael");
                var neighbour = world.Npcs.Single(n => n.Name == "Dona Lúcia");
                long t0 = world.CurrentDate.TotalMilliseconds;
                world.CareersLedger().VisitIntents = [new LivingWorld.Simulation.Careers.VisitIntent { Visitor = rafael.Id.Value, Host = neighbour.Id.Value, HomeId = neighbour.Household!.Value.Value, FromHome = rafael.Household!.Value.Value, FirstMs = t0, LastMs = t0, Tries = 1, Why = "noAnswer" }];
            }

            int npcs = world.Npcs.Count(n => n.IsAlive);
            long stop = world.CurrentDate.TotalMilliseconds + days * 24L * WorldMillis.PerHour;
            long ticks = 0;
            GC.Collect();
            long bytes0 = GC.GetTotalAllocatedBytes(true);
            var cpu0 = Process.GetCurrentProcess().TotalProcessorTime;
            while (world.CurrentDate.TotalMilliseconds < stop) { clock.Tick(world, 300_000); ticks++; }
            var cpu = Process.GetCurrentProcess().TotalProcessorTime - cpu0;
            long bytes = GC.GetTotalAllocatedBytes(true) - bytes0;
            double cycles = (double)npcs * ticks;
            if (rep >= 0) lines.Add(string.Create(CultureInfo.InvariantCulture, $"rep={rep} npcs={npcs} ticks={ticks} cpu_us_per_npc_cycle={cpu.TotalMilliseconds * 1000 / cycles:F2} kb_per_npc_cycle={bytes / 1024.0 / cycles:F2}"));
        }

        var text = string.Join('\n', lines) + '\n';
        if (Environment.GetEnvironmentVariable("LW_SANDBOX_PERF_OUT") is { Length: > 0 } path) File.AppendAllText(path, text);
        else Console.WriteLine(text);
    }
}
