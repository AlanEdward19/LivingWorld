using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#146: o luto no mundo, por pessoa. O mesmo mundo, já vivido, segue com e sem a morte do cônjuge das mesmas pessoas.</summary>
public class WidowhoodTests(ITestOutputHelper output)
{
    private const int WarmupDays = 200, Windows = 13, WindowDays = 30, Couples = 8, Seeds = 20;

    /// <summary>Horas trabalhadas por pessoa em cada janela de 30 dias depois do instante da morte.</summary>
    private static double[] HoursAfter(ulong seed, bool death, int? stability = null, double? affection = null)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        clock.Run(world, WarmupDays * world.Calendar.HoursPerDay);
        var date = world.CurrentDate;
        var chosen = world.Npcs.Where(n => n is { IsAlive: true, Employer: not null, Spouse: not null } && n.AgeYears(date) is >= 20 and < 55
                && world.FindNpc(n.Spouse!.Value) is { IsAlive: true } s && (s.Employer is null || n.Id.Value < s.Id.Value))
            .OrderBy(n => n.Id.Value).Take(Couples).ToList();
        foreach (var npc in chosen)
        {
            if (stability is { } points) npc.RewritePersonality(npc.Personality with { EmotionalStability = points });
            if (affection is { } felt && world.Relationships.TryGetValue(new RelationshipKey(npc.Id, npc.Spouse!.Value), out var bond))
                bond.Shift(RelationshipAxis.Affection, felt - bond.Affection);
        }
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        if (death)
            foreach (var npc in chosen) NpcDeath.Apply(world, ctx, world.FindNpc(npc.Spouse!.Value)!, WorldEventKind.Accident, "acidente");
        var hours = new double[Windows];
        for (int w = 0; w < Windows; w++)
            for (int h = 0; h < WindowDays * world.Calendar.HoursPerDay; h++)
            {
                clock.Run(world, 1);
                foreach (var npc in chosen) if (npc is { IsAlive: true, CurrentAction: ActionType.Work }) hours[w]++;
            }
        return hours.Select(x => x / chosen.Count).ToArray();
    }

    private static readonly Lazy<Dictionary<string, double[][]>> Arms = new(() =>
    {
        (string Name, Func<ulong, double[]> Run)[] arms =
        [
            ("control", s => HoursAfter(s, false)), ("death", s => HoursAfter(s, true)),
            ("steady-control", s => HoursAfter(s, false, stability: 90)), ("steady", s => HoursAfter(s, true, stability: 90)),
            ("fragile-control", s => HoursAfter(s, false, stability: 10)), ("fragile", s => HoursAfter(s, true, stability: 10)),
            ("dear", s => HoursAfter(s, true, affection: 95)), ("neutral", s => HoursAfter(s, true, affection: 0)),
        ];
        var all = ParallelSeeds.Map([.. Enumerable.Range(0, arms.Length * Seeds).Select(i => (ulong)i)], i => arms[(int)i / Seeds].Run(i % Seeds + 1));
        return arms.Select((a, i) => (a.Name, Runs: all[(i * Seeds)..((i + 1) * Seeds)])).ToDictionary(x => x.Name, x => x.Runs);
    });

    /// <summary>Janelas de 30 dias até voltar à faixa do controle (o mês em que a mesma gente, sem a morte, menos trabalhou).</summary>
    private static int WindowsToRecover(double[] bereaved, double[] control)
    {
        double floor = control.Min();
        int w = Array.FindIndex(bereaved, h => h >= floor);
        return w < 0 ? Windows : w;
    }

    private void AtLeast18(string what, Func<int, bool> holds, Func<int, string> show)
    {
        int ok = Enumerable.Range(0, Seeds).Count(holds);
        string line = $"{what}: {ok}/{Seeds} — {string.Join(" ", Enumerable.Range(0, Seeds).Select(show))}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) File.AppendAllText(file, line + "\n"); // os números para o PR
        Assert.True(ok >= 18, line);
    }

    /// <summary>Quem perdeu o cônjuge trabalha menos nos 30 dias seguintes que a mesma pessoa sem a morte, e passada a duração declarada
    /// (<see cref="PsycheRules.MourningDays"/>) está de volta à faixa dela.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void The_widowed_work_less_for_a_month_and_come_back_after_the_declared_mourning()
    {
        var (control, death) = (Arms.Value["control"], Arms.Value["death"]);
        AtLeast18("menos horas no 1º mês", i => death[i][0] < control[i][0], i => $"{death[i][0]:F0}<{control[i][0]:F0}");
        int after = (int)Math.Ceiling(ScenarioRunner.DefaultNeedsRules.Psyche.MourningDays / WindowDays);
        Assert.InRange(after, 1, Windows - 1);
        AtLeast18("de volta à faixa", i => death[i][after..].Average() >= control[i].Min(), i => $"{death[i][after..].Average():F0}>={control[i].Min():F0}");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_emotionally_steady_recover_sooner_from_the_same_loss()
    {
        var a = Arms.Value;
        int[] steady = [.. a["steady"].Select((d, i) => WindowsToRecover(d, a["steady-control"][i]))];
        int[] fragile = [.. a["fragile"].Select((d, i) => WindowsToRecover(d, a["fragile-control"][i]))];
        AtLeast18("janelas até voltar, estável x frágil", i => steady[i] < fragile[i], i => $"{steady[i]}<{fragile[i]}");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Losing_a_dear_spouse_weighs_more_than_losing_one_who_meant_little()
    {
        var (dear, neutral) = (Arms.Value["dear"], Arms.Value["neutral"]);
        AtLeast18("horas no 1º trimestre, querido x neutro", i => dear[i][..3].Sum() < neutral[i][..3].Sum(), i => $"{dear[i][..3].Sum():F0}<{neutral[i][..3].Sum():F0}");
    }

    /// <summary>O afeto de referência é o que os parentes da vila sentem uns pelos outros depois de dez anos: na média o luto da família não muda.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_reference_affection_is_what_kin_feel_in_the_village()
    {
        double mean = ParallelSeeds.Map(1, 4, seed =>
        {
            var (world, clock) = ScenarioRunner.Create(seed);
            clock.Run(world, 5 * world.Calendar.HoursPerYear);
            return world.Relationships.Where(r => world.FindNpc(r.Key.From) is { IsAlive: true } a && world.FindNpc(r.Key.To) is { IsAlive: true } b
                && (a.Spouse == b.Id || RelationshipSystem.IsKin(a, b))).Average(r => r.Value.Affection);
        }).Average();
        output.WriteLine($"afeto médio entre parentes: {mean:F1}");
        double factor = ScenarioRunner.DefaultNeedsRules.Psyche.ClosenessOf(mean);
        Assert.InRange(factor, 0.9, 1.1);
    }

    [Fact]
    public void Family_grief_follows_the_affection_and_the_rule_off_ignores_it()
    {
        Assert.True(Grief(0.6, 100) > Grief(0.6, 70) && Grief(0.6, 70) > Grief(0.6, 0));
        Assert.Equal(Grief(0, 100), Grief(0, 0), 9);

        static double Grief(double weight, double affection)
        {
            var needs = ScenarioRunner.DefaultNeedsRules;
            var (world, clock) = ScenarioRunner.Create(2, needsRules: needs with { Psyche = needs.Psyche with { GriefByAffection = weight, Gossip = GossipRules.Disabled } });
            clock.Run(world, 60 * world.Calendar.HoursPerDay);
            var widow = world.Npcs.First(n => n.IsAlive && n.Spouse is { } s && world.FindNpc(s) is { IsAlive: true });
            widow.RewritePersonality(widow.Personality with { EmotionalStability = 100 }); // longe do teto da emoção
            var dead = world.FindNpc(widow.Spouse!.Value)!;
            var bond = world.Relationships[new RelationshipKey(widow.Id, dead.Id)];
            bond.Shift(RelationshipAxis.Affection, affection - bond.Affection);
            NpcDeath.Apply(world, new TickContext(world, world.Rng, world.Scheduler), dead, WorldEventKind.OldAge, "velhice");
            return PsycheMechanic.EmotionOf(world, widow, Emotion.Grief, world.CurrentDate.TotalHours);
        }
    }
}
