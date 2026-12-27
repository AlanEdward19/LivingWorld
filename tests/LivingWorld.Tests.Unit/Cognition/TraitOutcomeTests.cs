using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#150: cada um dos dez traços tem um desfecho que só ele produz. A mesma vila vive um ano com só aquele traço baixo ou alto em todos.</summary>
public class TraitOutcomeTests(ITestOutputHelper output)
{
    private const int Low = 20, High = 80, WarmupDays = 60, Days = 360;

    private sealed class Counter : IWorldEventSink
    {
        public List<long> Helpers = [];
        public bool On;

        public void Record(WorldEvent e)
        {
            if (On && e.Kind == WorldEventKind.AidGiven && char.IsAsciiDigit(e.Payload[0])) Helpers.Add(long.Parse(e.Payload[..e.Payload.IndexOf('|')]));
        }
    }

    private static Personality With(Personality p, int trait, int value) => trait switch
    {
        0 => p with { Extroversion = value },
        1 => p with { Agreeableness = value },
        2 => p with { Conscientiousness = value },
        3 => p with { EmotionalStability = value },
        4 => p with { Openness = value },
        5 => p with { Ambition = value },
        6 => p with { Loyalty = value },
        7 => p with { Altruism = value },
        8 => p with { Impulsivity = value },
        _ => p with { RiskAversion = value },
    };

    /// <summary>Vínculos por pessoa; ofício no fim ÷ no começo; tristeza, medo, raiva e vergonha; lições pagas; a parte do tempo à toa fora de casa que foi passeio ao ar livre
    /// (a abertura muda aonde se vai; quem se recolhe de tristeza sai menos para qualquer lugar, e por isso não se conta quantos lugares); moeda da farra;
    /// comida por boca; afeto que sobra por quem não se vê há 60 dias; afeto recebido e ajudas dadas da metade alta ÷ da baixa.</summary>
    private static readonly string[] Outcomes =
        ["ties", "skill", "distress", "training", "strolls", "splurge", "pantry", "bond", "liked", "helps"];

    private static double[] Live(ulong seed, int trait, int value)
    {
        var (world, clock) = ScenarioRunner.Create(seed);
        clock.Run(world, WarmupDays * world.Calendar.HoursPerDay);
        var people = world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).ToList();
        foreach (var npc in people) npc.RewritePersonality(With(npc.Personality, trait, value));
        var skills = people.ToDictionary(n => n.Id, SkillOf);
        var food = new Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId);
        long splurge = world.PurchaseTally.PaydaySplurge, training = world.PurchaseTally.Training;
        var known = world.Relationships.ToDictionary(r => r.Key, r => r.Value.Affection);
        double pantry = 0, houses = 0, kept = 0, distress = 0, samples = 0, unseen = 0, ties = 0, away = 0, strolls = 0;
        for (int h = 1; h <= Days * world.Calendar.HoursPerDay; h++)
        {
            clock.Run(world, 1);
            foreach (var npc in people)
            {
                if (npc is not { IsAlive: true, CurrentAction: ActionType.Idle, Household: { } hid } || world.FindHousehold(hid) is not { } own || own.Location == npc.CurrentLocation) continue;
                away++;
                if (!BuildingGroundIndex.Covered(world, npc.CurrentLocation) && world.FindCity(npc.City)?.Location != npc.CurrentLocation) strolls++;
            }

            if (h % (30 * world.Calendar.HoursPerDay) != 0) continue;
            long tick = world.CurrentDate.TotalHours;
            foreach (var npc in people.Where(n => n.IsAlive))
            {
                samples++;
                var felt = PsycheMechanic.AffectOf(world, npc, tick);
                distress += felt.Grief + felt.Fear + felt.Anger + felt.Shame;
            }
            foreach (var home in world.Households.Where(x => x.Members.Count > 0))
            {
                houses++;
                pantry += (double)home.Stock.GetValueOrDefault(food) / home.Members.Count;
            }
            foreach (var (key, bond) in world.Relationships)
            {
                ties++;
                if (tick - bond.LastContactTick <= 60 * world.Calendar.HoursPerDay || !known.TryGetValue(key, out double before) || before < 5) continue;
                unseen++;
                kept += bond.Affection / before;
            }
        }
        var living = people.Where(n => n.IsAlive).ToList();
        return [ties / samples, living.Sum(SkillOf) / living.Sum(n => skills[n.Id]), distress / samples, world.PurchaseTally.Training - training, strolls / away,
            world.PurchaseTally.PaydaySplurge - splurge, pantry / houses, kept / unseen, 0, 0];
    }

    /// <summary>A mesma vila com o traço alto em metade da gente e baixo na outra: quanto mais os outros gostam da metade alta (razão dos afetos recebidos) e quanto mais ela ajuda. Todo mês uma casa
    /// em seis perde a despensa e a moeda: com a moeda repartida (#770) quase nenhuma casa pede ajuda sozinha, e sem pedido não há o que o altruísmo decida.</summary>
    private static (double Liked, double Helps) Split(ulong seed, int trait)
    {
        var counter = new Counter();
        var (world, standard) = ScenarioRunner.Create(seed);
        var clock = new WorldClock(standard.Systems, standard.MaxIterationsPerTick, counter);
        clock.Run(world, WarmupDays * world.Calendar.HoursPerDay);
        var people = world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).ToList();
        for (int i = 0; i < people.Count; i++) people[i].RewritePersonality(With(people[i].Personality, trait, i % 2 == 0 ? High : Low));
        var high = people.Where((_, i) => i % 2 == 0).Select(n => n.Id).ToHashSet();
        counter.On = true;
        for (int month = 0; month < Days / 30; month++)
        {
            foreach (var home in world.Households.Where(x => x.Members.Count > 0 && x.Id.Value % 6 == month % 6).OrderBy(x => x.Id.Value).ToList()) Ruin(world, home);
            clock.Run(world, 30 * world.Calendar.HoursPerDay);
        }

        double Mean(bool wanted) => world.Relationships.Where(r => high.Contains(r.Key.To) == wanted).Average(r => r.Value.Affection);
        var helpers = counter.Helpers.Where(id => people.Any(n => n.Id.Value == id)).ToList();
        return (Mean(true) / Mean(false), (1.0 + helpers.Count(id => high.Contains(new NpcId(id)))) / (1.0 + helpers.Count(id => !high.Contains(new NpcId(id)))));
    }

    private static void Ruin(WorldState world, Domain.Population.Family.Household home)
    {
        var food = new Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId);
        if (home.Stock.GetValueOrDefault(food) is > 0 and var stored) Assert.True(home.Withdraw(food, stored).IsSuccess);
        foreach (var member in home.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive && n.Wallet.Amount > 0))
            Assert.True(member.TryDebitWallet(member.Wallet).IsSuccess);
    }

    private static double SkillOf(Npc npc) => ScenarioRunner.DefaultSkillsRules.SkillByProfession.TryGetValue(npc.Profession.Id, out var craft) ? npc.Skills.Get(craft) : 0;

    /// <summary>Traço, desfecho e direção (o traço alto dá mais ou menos). A ordem dos traços é a de <see cref="Personality"/>.</summary>
    private static readonly (int Trait, string Outcome, int Direction)[] Own =
    [
        (0, "ties", 1), (1, "liked", 1), (2, "skill", 1), (3, "distress", -1), (4, "strolls", 1),
        (5, "training", 1), (6, "bond", 1), (7, "helps", 1), (8, "splurge", 1), (9, "pantry", 1),
    ];

    private const int Seeds = 20;

    /// <summary>[braço][desfecho]; braço = traço × (baixo, alto) × semente.</summary>
    private static readonly Lazy<double[][]> Runs = new(() =>
    {
        var runs = ParallelSeeds.Map([.. Enumerable.Range(0, 20 * Seeds).Select(i => (ulong)i)],
            i => Live(i % Seeds + 1, (int)i / Seeds / 2, (int)i / Seeds % 2 == 0 ? Low : High));
        var halves = ParallelSeeds.Map([.. Enumerable.Range(0, 10 * Seeds).Select(i => (ulong)i)], i => Split(i % Seeds + 1, (int)i / Seeds));
        for (int i = 0; i < runs.Length; i++) (runs[i][^2], runs[i][^1]) = i / Seeds % 2 == 0 ? (1, 1) : halves[i / Seeds / 2 * Seeds + i % Seeds];
        return runs;
    });

    /// <summary>Em quantas sementes o traço alto moveu o desfecho na direção dada, e o tamanho médio (log da razão).</summary>
    private static (int Seeds, double Size) Effect(int trait, int outcome, int direction)
    {
        double[] ratios = [.. Enumerable.Range(0, Seeds).Select(s => direction * DeterministicMath.Log(
            (Runs.Value[(2 * trait + 1) * Seeds + s][outcome] + Tiny) / (Runs.Value[2 * trait * Seeds + s][outcome] + Tiny)))];
        return (ratios.Count(r => r > 0), ratios.Average());
    }

    private const double Tiny = 1e-9;

    /// <summary>O traço move o desfecho dele em ≥ 18 de 20 sementes; nenhum outro o move na mesma direção em ≥ 18 com ao menos metade do tamanho.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Each_trait_has_an_outcome_that_no_other_trait_produces()
    {
        var lines = new List<string>();
        var failures = new List<string>();
        foreach (var (trait, name, direction) in Own)
        {
            int outcome = Array.IndexOf(Outcomes, name);
            var own = Effect(trait, outcome, direction);
            var others = Enumerable.Range(0, 10).Where(t => t != trait).Select(t => (Trait: t, Effect: Effect(t, outcome, direction))).ToList();
            lines.Add($"{name} (traço {trait}): {own.Seeds}/20 {own.Size:F2} | {string.Join(" ", others.Select(o => $"{o.Trait}:{o.Effect.Seeds}/{o.Effect.Size:F2}"))}");
            if (own.Seeds < 18) failures.Add(lines[^1]);
            failures.AddRange(others.Where(o => o.Effect.Seeds >= 18 && o.Effect.Size >= own.Size / 2).Select(o => $"o traço {o.Trait} também produz {name}: {lines[^1]}"));
        }
        output.WriteLine(string.Join("\n", lines));
        if (Environment.GetEnvironmentVariable("LW_PAIRS_OUT") is { Length: > 0 } file) File.WriteAllLines(file, lines); // os números para o PR
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }
}
