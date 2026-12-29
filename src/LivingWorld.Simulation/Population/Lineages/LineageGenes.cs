using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Inheritance;

namespace LivingWorld.Simulation.Population.Lineages;

/// <summary>Os genes que contam a história de um povo (#61): 32 loci de dois alelos num <c>ulong</c>. Os 16 primeiros não fazem nada (só derivam);
/// os 16 últimos são de calor (1) ou de frio (0), e o clima do lugar escolhe por eles. O fundador tem os alelos sorteados da semente, metade a
/// metade; quem nasce recebe um de cada pai, com mutação rara.</summary>
public static class LineageGenes
{
    public const int Loci = 32, ClimateFrom = 16;
    private const string FounderPurpose = "lineage-genome-founder", InheritPurpose = "lineage-genome";

    public static ulong Of(WorldState world, Npc npc)
    {
        if (npc.LineageGenome != 0 || npc.GestationAtBirthDays is not null) return npc.LineageGenome;
        ulong state = world.Rng.StreamStateFor(FounderPurpose, npc.Id.Value);
        ulong genome = 0;
        for (int i = 0; i < Loci; i++)
            genome = PowerGenome.With(genome, i, (WorldRng.NextDouble(ref state) < 0.5 ? 1 : 0) + (WorldRng.NextDouble(ref state) < 0.5 ? 1 : 0));
        return genome;
    }

    /// <summary>Os genes e a linhagem de quem nasce. Pais de linhagens diferentes: o filho é da que os genes dele mais parecem. O gêmeo do
    /// mesmo óvulo (#161) repete os do irmão.</summary>
    internal static void OnBirth(WorldState world, Npc baby, Npc mother, Npc? father, Npc? identicalTwin = null)
    {
        if (world.LineageRules is not { } rules) return;
        if (identicalTwin is not null)
        {
            baby.SetLineage(identicalTwin.LineageGenome, identicalTwin.Lineage);
            return;
        }
        ulong m = Of(world, mother), f = father is null ? m : Of(world, father), child = 0;
        ulong state = world.Rng.StreamStateFor(InheritPurpose, baby.Id.Value);
        for (int i = 0; i < Loci; i++)
            child = PowerGenome.With(child, i, Gamete(PowerGenome.Copies(m, i), rules, ref state) + Gamete(PowerGenome.Copies(f, i), rules, ref state));
        baby.SetLineage(child, BelongsTo(world, child, mother.Lineage, father?.Lineage ?? mother.Lineage));
    }

    private static int Gamete(int copies, LineageRules rules, ref ulong state)
    {
        double segregation = WorldRng.NextDouble(ref state);
        int allele = copies switch { 0 => 0, 2 => 1, _ => segregation < 0.5 ? 1 : 0 };
        return WorldRng.NextDouble(ref state) * 1_000_000 < rules.MutationPerMillion ? 1 - allele : allele;
    }

    private static int BelongsTo(WorldState world, ulong genome, int mother, int father)
    {
        if (mother == father || world.LineageBook is not { } book) return mother;
        int fromMother = Away(genome, Reference(book, mother, father)), fromFather = Away(genome, Reference(book, father, mother));
        return fromFather < fromMother ? father : mother;
    }

    /// <summary>Os alelos típicos da linhagem; os da de todos (0) são os do resto quando a outra se separou.</summary>
    private static IReadOnlyList<int>? Reference(LineageBook book, int lineage, int other) =>
        book.Find(lineage)?.Frequencies ?? book.Find(other)?.RestFrequencies;

    private static int Away(ulong genome, IReadOnlyList<int>? frequencies)
    {
        if (frequencies is null) return int.MaxValue;
        int sum = 0;
        for (int i = 0; i < Loci; i++) sum += Math.Abs(PowerGenome.Copies(genome, i) * 500 - frequencies[i]);
        return sum;
    }

    /// <summary>Quanto da fecundidade do casal fica: menos entre linhagens diferentes e para quem não tem os genes do clima onde mora.</summary>
    internal static double FertilityMultiplier(WorldState world, Npc mother, Npc father)
    {
        if (world.LineageRules is not { } rules) return 1.0;
        double cross = mother.Lineage == father.Lineage ? 1.0 : rules.CrossFertilityPm / 1000.0;
        return cross == 0 ? 0 : cross * ClimateFit(world, rules, mother) * ClimateFit(world, rules, father);
    }

    private static double ClimateFit(WorldState world, LineageRules rules, Npc npc)
    {
        if (rules.ClimateLossPm == 0 || !world.Map.TryGetBaseClimate(npc.CurrentLocation, out float meanC, out _)) return 1.0;
        int warm = 0;
        ulong genome = Of(world, npc);
        for (int i = ClimateFrom; i < Loci; i++) warm += PowerGenome.Copies(genome, i);
        double wanted = Math.Clamp((meanC - rules.ColdC) / (rules.HotC - rules.ColdC), 0, 1);
        return 1 - rules.ClimateLossPm / 1000.0 * Math.Abs(warm / (2.0 * (Loci - ClimateFrom)) - wanted);
    }
}
