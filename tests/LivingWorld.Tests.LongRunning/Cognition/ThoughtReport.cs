using LivingWorld.Api.Periods;
using LivingWorld.Domain.Cognition;
using LivingWorld.Tests.Shared.Cognition;

namespace LivingWorld.Tests.LongRunning.Cognition;

/// <summary>#1428: a régua das escolhas estranhas nos mundos do menu, sem asserção. <c>LW_THOUGHT_OUT=arquivo bash scripts/test.sh --project longrunning
/// --filter ThoughtReport</c>; <c>LW_THOUGHT_PERIODS</c>, <c>LW_THOUGHT_SEEDS</c> (1,2,3), <c>LW_THOUGHT_DAYS</c> (21), <c>LW_THOUGHT_WARMUP</c> (30),
/// <c>LW_THOUGHT_STEP</c> (ms do passo fino; 0 = de hora em hora), <c>LW_THOUGHT_BRAIN</c> (variante de <see cref="BrainRules.Variant"/>),
/// <c>LW_THOUGHT_PLAN=off</c> (sem as regras do #1428, o par do antes e depois), <c>LW_THOUGHT_FOLLOW</c> (id de quem ter o diário hora a hora).</summary>
[Trait("Category", "Report")]
public class ThoughtReport
{
    [Fact]
    public void Thought_report_writes_the_odd_choices()
    {
        if (Environment.GetEnvironmentVariable("LW_THOUGHT_OUT") is not { Length: > 0 } path) return;
        string Env(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : otherwise;
        var periods = Env("LW_THOUGHT_PERIODS", string.Join(',', DefaultPeriodSeeder.PresetIds)).Split(',');
        var seeds = Env("LW_THOUGHT_SEEDS", "1,2,3").Split(',').Select(ulong.Parse).ToArray();
        int days = int.Parse(Env("LW_THOUGHT_DAYS", "21")), warmup = int.Parse(Env("LW_THOUGHT_WARMUP", "30")), step = int.Parse(Env("LW_THOUGHT_STEP", "0"));
        var brain = Environment.GetEnvironmentVariable("LW_THOUGHT_BRAIN") is { Length: > 0 } variant ? BrainRules.Variant(variant) : null;
        var runs = periods.SelectMany(p => seeds.Select(s => (p, s))).ToArray();
        var lines = new List<string>[runs.Length];
        Parallel.For(0, runs.Length, i =>
            lines[i] = ThoughtProbe.Run(runs[i].p, runs[i].s, days, warmup, step, brain: brain, follow: long.Parse(Env("LW_THOUGHT_FOLLOW", "-1")),
                mind: Env("LW_THOUGHT_PLAN", "on") == "off" ? m => m with { KeepsDayPlan = null } : null).Lines($"{runs[i].p} seed={runs[i].s}", cases: Env("LW_THOUGHT_CASES", "1") == "1").ToList());
        File.WriteAllLines(path, lines.SelectMany(l => l));
    }
}
