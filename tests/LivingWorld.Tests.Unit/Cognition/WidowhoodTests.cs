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
    private const int WarmupDays = 200, Windows = 24, WindowDays = 30, Couples = 12, Seeds = 20;
    private static readonly ulong FirstSeed = ulong.Parse(Environment.GetEnvironmentVariable("LW_FIRST_SEED") ?? "1");

    /// <summary>Horas trabalhadas de cada pessoa em cada dia depois do instante da morte; nulo para quem também morreu no período.</summary>
    private static double[]?[] HoursAfter(ulong seed, bool death, int? stability = null, double? affection = null)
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
        var hours = chosen.Select(_ => new double[Windows * WindowDays]).ToArray();
        for (int d = 0; d < Windows * WindowDays; d++)
            for (int h = 0; h < world.Calendar.HoursPerDay; h++)
            {
                clock.Run(world, 1);
                for (int i = 0; i < chosen.Count; i++) if (chosen[i].CurrentAction == ActionType.Work) hours[i][d]++;
            }
        return [.. chosen.Select((npc, i) => npc.IsAlive ? hours[i] : null)];
    }

    private static readonly Lazy<Dictionary<string, double[]?[][]>> Arms = new(() =>
    {
        (string Name, Func<ulong, double[]?[]> Run)[] arms =
        [
            ("control", s => HoursAfter(s, false)), ("death", s => HoursAfter(s, true)),
            ("steady-control", s => HoursAfter(s, false, stability: 90)), ("steady", s => HoursAfter(s, true, stability: 90)),
            ("fragile-control", s => HoursAfter(s, false, stability: 10)), ("fragile", s => HoursAfter(s, true, stability: 10)),
            ("dear", s => HoursAfter(s, true, affection: 95)), ("neutral", s => HoursAfter(s, true, affection: 0)),
        ];
        var all = ParallelSeeds.Map([.. Enumerable.Range(0, arms.Length * Seeds).Select(i => (ulong)i)], i => arms[(int)i / Seeds].Run(i % Seeds + FirstSeed));
        return arms.Select((a, i) => (a.Name, Runs: all[(i * Seeds)..((i + 1) * Seeds)])).ToDictionary(x => x.Name, x => x.Runs);
    });

    /// <summary>As mesmas pessoas em dois braços da mesma semente, só as que chegaram vivas ao fim nos dois.</summary>
    private static List<(double[] A, double[] B)> Pairs(string a, string b, int seed) =>
        [.. Arms.Value[a][seed].Zip(Arms.Value[b][seed]).Where(p => p is { First: not null, Second: not null }).Select(p => (p.First!, p.Second!))];

    /// <summary>Horas por mês de uma pessoa entre dois dias.</summary>
    private static double Monthly(double[] days, int from, int to) => WindowDays * days[from..to].Average();

    /// <summary>O mês em que a própria pessoa, sem a morte, menos trabalhou: o piso da faixa dela.</summary>
    private static double Floor(double[] control) => Enumerable.Range(0, Windows).Min(w => Monthly(control, w * WindowDays, (w + 1) * WindowDays));

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = [.. values.Order()];
        return (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2;
    }

    private static readonly int Mourning = (int)Math.Ceiling(ScenarioRunner.DefaultNeedsRules.Psyche.MourningDays);

    /// <summary>Quanto ainda falta por mês para as horas da mesma pessoa sem a morte, do quarto mês ao fim do luto declarado: quem se recupera antes
    /// já chegou mais perto.</summary>
    private static double StillMissing(string bereaved, string control, int seed) => Pairs(bereaved, control, seed)
        .Average(p => Monthly(p.B, 3 * WindowDays, Mourning) - Monthly(p.A, 3 * WindowDays, Mourning));

    private void AtLeast18(string what, Func<int, bool> holds, Func<int, string> show)
    {
        int ok = Enumerable.Range(0, Seeds).Count(holds);
        string line = $"{what}: {ok}/{Seeds} — {string.Join(" ", Enumerable.Range(0, Seeds).Select(show))}";
        output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) File.AppendAllText(file, line + "\n"); // os números para o PR
        Assert.True(ok >= 18, line);
    }

    /// <summary>Quem perdeu o cônjuge trabalha menos nos 30 dias seguintes que a mesma pessoa sem a morte, e passada a duração declarada
    /// (<see cref="PsycheRules.MourningDays"/>) a pessoa mediana está de volta à faixa dela mesma.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void The_widowed_work_less_for_a_month_and_come_back_after_the_declared_mourning()
    {
        Assert.InRange(Mourning, WindowDays, Windows * WindowDays / 2);
        double[][] month = [.. Enumerable.Range(0, Seeds).Select(i => new[] { Pairs("death", "control", i).Average(p => Monthly(p.A, 0, WindowDays)), Pairs("death", "control", i).Average(p => Monthly(p.B, 0, WindowDays)) })];
        AtLeast18("horas no 1º mês, com e sem a morte", i => month[i][0] < month[i][1], i => $"{month[i][0]:F0}<{month[i][1]:F0}");
        double Above(int seed, int from, int to) => Median(Pairs("death", "control", seed).Select(p => Monthly(p.A, from, to) - Floor(p.B)));
        double[] first = [.. Enumerable.Range(0, Seeds).Select(i => Above(i, 0, WindowDays))], after = [.. Enumerable.Range(0, Seeds).Select(i => Above(i, Mourning, Windows * WindowDays))];
        // a medida vê o luto: no primeiro mês a mesma pessoa está bem mais longe da própria faixa que depois
        AtLeast18("distância da própria faixa, no 1º mês e passado o luto", i => first[i] < after[i], i => $"{first[i]:F0}<{after[i]:F0}");
        AtLeast18("passado o luto está de volta à própria faixa", i => after[i] >= 0, i => $"{after[i]:F0}");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void The_emotionally_steady_recover_sooner_from_the_same_loss()
    {
        double[] steady = [.. Enumerable.Range(0, Seeds).Select(i => StillMissing("steady", "steady-control", i))];
        double[] fragile = [.. Enumerable.Range(0, Seeds).Select(i => StillMissing("fragile", "fragile-control", i))];
        AtLeast18("horas por mês que ainda faltam, estável x frágil", i => steady[i] < fragile[i], i => $"{steady[i]:F0}<{fragile[i]:F0}");
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Losing_a_dear_spouse_weighs_more_than_losing_one_who_meant_little()
    {
        double[][] quarter = [.. Enumerable.Range(0, Seeds).Select(i => Pairs("dear", "neutral", i)).Select(p =>
            new[] { p.Average(x => Monthly(x.A, 0, 3 * WindowDays)), p.Average(x => Monthly(x.B, 0, 3 * WindowDays)) })];
        AtLeast18("horas por mês no 1º trimestre, querido x neutro", i => quarter[i][0] < quarter[i][1], i => $"{quarter[i][0]:F0}<{quarter[i][1]:F0}");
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
