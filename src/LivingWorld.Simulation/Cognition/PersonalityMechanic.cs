using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cognition;

/// <summary>#150: a personalidade que amadurece com a idade e muda com o que a pessoa viveu (<see cref="PersonalityRules"/>). Escreve só na própria
/// pessoa, em <see cref="Npc.Personality"/> (que todos leem direto) e no quanto ela se afastou da de nascimento.</summary>
internal static class PersonalityMechanic
{
    /// <summary>O fundador já tem a personalidade da idade que tem.</summary>
    public static void Settle(WorldState world, Npc npc)
    {
        var rules = world.NeedsRules.Psyche.PersonalityOrDefault;
        int age = npc.AgeYears(world.CurrentDate);
        if (rules.Maturation.Count == 0 || age <= rules.Maturation[0].Age) return;
        Apply(npc, trait => Matured(world, npc, rules, trait, age), rules.MaxDrift);
    }

    /// <summary>O temperamento de quem planeja um crime, comparado com o esperado para a idade (<see cref="PersonalityRules.AgainstPeers"/>): a idade já pesa pela testosterona.</summary>
    public static Personality AgainstPeers(WorldState world, Npc npc) => world.NeedsRules.Psyche.PersonalityOrDefault.AgainstPeers(npc.Personality, npc.AgeYears(world.CurrentDate));

    /// <summary>No dia do aniversário, o que a curva da idade muda neste ano.</summary>
    public static void Mature(WorldState world, Npc npc, double age, PersonalityRules rules)
    {
        if (rules.Maturation.Count == 0 || age <= rules.Maturation[0].Age || age > rules.Maturation[^1].Age + 1) return;
        int years = (int)age;
        if ((age - years) * world.Calendar.HoursPerYear >= world.Calendar.HoursPerDay) return;
        Birthday(world, npc, rules, years);
    }

    /// <summary>À parte para que os dias sem aniversário não aloquem a captura.</summary>
    private static void Birthday(WorldState world, Npc npc, PersonalityRules rules, int years) =>
        Apply(npc, trait => Matured(world, npc, rules, trait, years) - Matured(world, npc, rules, trait, years - 1), rules.MaxDrift);

    /// <summary>Pontos inteiros que a idade já deu a esta pessoa: a curva média vezes o passo próprio dela, fixo pela semente.</summary>
    private static int Matured(WorldState world, Npc npc, PersonalityRules rules, int trait, int age)
    {
        double mean = rules.MeanShiftAt(trait, age);
        if (mean == 0) return 0;
        double pace = 1 + rules.MaturationSpread * (2 * world.Rng.DrawFor("maturation", unchecked(npc.Id.Value * 16 + trait)) - 1);
        return (int)Math.Round(mean * pace, MidpointRounding.AwayFromZero);
    }

    /// <summary>O fim da infância (AD-132): a natureza recebe o ambiente de quem criou, o que a infância já mudou segue por cima, e quem cresceu com
    /// violência em casa (a lembrança ainda viva, AD-154) leva a marca.</summary>
    public static void GrowUp(WorldState world, Npc npc, RearingRules rearing, RearingRecord record, long tick)
    {
        var rules = world.NeedsRules.Psyche.PersonalityOrDefault;
        ulong drift = npc.TraitDrift;
        var adult = rearing.Apply(npc.Nature, record, world.FamilyRules.PersonalityHeritability);
        npc.ConcludeRearing(adult);
        if (drift != 0) (adult, drift) = TraitDrift.Shift(adult, 0, trait => TraitDrift.Of(npc.TraitDrift, trait), TraitDrift.Limit);
        npc.DriftPersonality(adult, drift);
        double violence = PsycheMechanic.Strongest(world, npc, LifeEventKind.Violence, tick);
        if (violence >= rules.ViolentHomeMemory) Live(npc, rules, rules.ViolentHome, 1);
    }

    /// <summary>O que um acontecimento muda para sempre, no tamanho dele; o que já mudou muito muda menos.</summary>
    public static void Live(Npc npc, PersonalityRules rules, TraitShift shift, double scale, int stability = 0)
    {
        ulong drift = npc.TraitDrift;
        double size = Math.Clamp(scale, 0, 1);
        Apply(npc, trait =>
        {
            double wanted = shift[trait] * size + (trait == 3 ? stability : 0);
            int had = TraitDrift.Of(drift, trait);
            double room = wanted * had > 0 ? Math.Max(0, 1 - Math.Abs(had) / (double)rules.MaxDrift) : 1;
            return (int)Math.Round(wanted * room, MidpointRounding.AwayFromZero);
        }, rules.MaxDrift);
    }

    private static void Apply(Npc npc, Func<int, int> points, int max)
    {
        var (now, drift) = TraitDrift.Shift(npc.Personality, npc.TraitDrift, points, max);
        npc.DriftPersonality(now, drift);
    }
}
