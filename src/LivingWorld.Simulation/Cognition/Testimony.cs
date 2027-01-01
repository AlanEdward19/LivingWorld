using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Cognition;

/// <summary>A testemunha imperfeita (AD-150 no crime, #144 na história): uma regra só para quem a memória troca pelo verdadeiro, e o erro
/// de quem lembra, que cresce com o tempo e com a distância emocional. Só leitura; o sorteio é de quem lembra e do fato, então a mesma
/// pessoa erra sempre do mesmo jeito e cada vez mais.</summary>
internal static class Testimony
{
    private const double Ln2 = 0.6931471805599453;

    /// <summary>As chances de ver e de trocar a pessoa: as do crime do cenário, ou o padrão onde o crime está desligado.</summary>
    public static JusticeRules RulesOf(WorldState world) => world.CrimeRules?.Justice ?? DefaultRules;

    private static readonly JusticeRules DefaultRules = new();

    /// <summary>Quem a memória troca pela pessoa certa: o de pior fama entre os conhecidos de quem viu, senão outro presente. <paramref name="only"/>: só gente desse sexo (#1436).</summary>
    public static long WrongPerson(WorldState world, NpcId witness, NpcId actual, IReadOnlyList<Npc> present, long now, int minAge = 0, Sex? only = null)
    {
        long best = -1;
        double worst = -1;
        foreach (var id in world.RelationshipTargetsOf(witness))
        {
            if (id == actual || world.FindNpc(id) is not { IsAlive: true } known || minAge > 0 && known.AgeYears(world.CurrentDate) < minAge || only is not null && known.Sex != only) continue;
            double infamy = Justice.ReputationOf(world, id.Value, now);
            if (infamy > worst) { worst = infamy; best = id.Value; }
        }
        if (best >= 0) return best;
        foreach (var other in present)
            if (other.Id != witness && (minAge == 0 || other.AgeYears(world.CurrentDate) >= minAge) && (only is null || other.Sex == only)) return other.Id.Value;
        return actual.Value;
    }

    /// <summary>#1367: o boato de um crime que o dado diz ser só entre adultos não troca ninguém por um menor. O relato do sequestro não traz o motivo, então vale para todo sequestro. Zero = sem limite.</summary>
    internal static int AdultsFrom(WorldState world, WorldEventKind what) => what switch
    {
        WorldEventKind.SexualAssault when world.CrimeRules?.SexualViolence is { MinVictimAgeYears: >= 18 } rules => rules.MinVictimAgeYears,
        WorldEventKind.Kidnapped => world.CrimeRules?.Kidnapping?.PossessionMinVictimAgeYears ?? 0,
        _ => 0,
    };

    /// <summary>Distância emocional (0 = ele mesmo, a casa ou parente; 1 = um desconhecido) de quem lembra até a pessoa do fato.</summary>
    public static double DistanceTo(WorldState world, Npc npc, long who)
    {
        if (who == npc.Id.Value) return 0;
        if (who < 0 || world.FindNpc(new NpcId(who)) is not { } other) return 1;
        if (npc.Household is { } home && other.Household == home || RelationshipSystem.IsKin(npc, other)) return 0;
        return world.Relationships.TryGetValue(new RelationshipKey(npc.Id, other.Id), out var bond) ? 1 - Math.Clamp(bond.Affection, 0, 100) / 100.0 : 1;
    }

    /// <summary>O fato como a testemunha o lembra em <paramref name="now"/>: a data e a gravidade se afastam do que ela viu e, para quem não é
    /// próximo, às vezes a pessoa também. O que chegou por boato já traz o próprio erro, e envelhece igual.</summary>
    public static HeardFact RecallOf(WorldState world, Npc npc, in HeardFact known, long now)
    {
        var rules = world.NeedsRules.Psyche.GossipOrDefault;
        long age = now - known.Tick;
        if (!rules.WitnessError || age <= 0) return known;
        double distance = DistanceTo(world, npc, known.Who);
        double lost = LostPrecision(rules, age, distance, world.Calendar.HoursPerDay);
        long key = unchecked(npc.Id.Value * 1_000_003L + known.Fact);
        double date = 2 * world.Rng.DrawFor("testimony-when", key) - 1, gravity = 2 * world.Rng.DrawFor("testimony-weight", key) - 1;
        long who = known.Who;
        if (who >= 0 && distance > 0
            && world.Rng.DrawFor("testimony-who", key) < RulesOf(world).MisidentifyChance * distance * lost * (1 + rules.ConfusionGrowth))
            who = WrongPerson(world, npc.Id, new NpcId(who), [], now, AdultsFrom(world, known.What));
        return known with
        {
            Who = who,
            When = Math.Clamp(known.When + (long)Math.Round(date * lost * rules.DateErrorAtFullLoss * age), 0, now),
            Magnitude = (int)Math.Round(Math.Clamp(known.Magnitude + gravity * lost * rules.MagnitudeErrorAtFullLoss, 0, 100)),
        };
    }

    /// <summary>Precisão perdida (0–1): cai pela metade a cada meia-vida, até três vezes mais depressa para quem não tem laço nenhum.</summary>
    public static double LostPrecision(GossipRules rules, long ageHours, double distance, int hoursPerDay) =>
        1 - DeterministicMath.Exp(-Ln2 * Math.Max(0, ageHours) * (1 + 2 * distance) / (rules.RecallHalfLifeDays * hoursPerDay));
}
