using System.Runtime.CompilerServices;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;

namespace LivingWorld.Simulation.Wildlife;

/// <summary>O que o animal faz agora (#167).</summary>
public enum AnimalActivity : byte
{
    Rest = 0,
    Sleep = 1,
    Graze = 2,
    Hunt = 3,
    Flee = 4,
    Fly = 5, // #1427
    Swim = 6,
    Hide = 7,
}

/// <summary>Idade, porte e atividade do animal, lidos do estado (#167): nada é guardado além de quando nasceu.</summary>
public static class AnimalBody
{
    /// <summary>Energia abaixo da qual o predador sai à caça (o mesmo limiar do ciclo: cabe uma refeição).</summary>
    private const double HungryBelow = LazyNeed.Max - FaunaLifecycleSystem.PredationEnergyGain;

    private static readonly ConditionalWeakTable<WildlifeRules, Dictionary<string, SpeciesBody>> Index = new();

    internal static Dictionary<string, SpeciesBody> Bodies(WildlifeRules rules) =>
        Index.GetValue(rules, r => r.Species.ToDictionary(s => s.Species, StringComparer.Ordinal));

    /// <summary>O corpo da espécie; nulo no mundo sem a regra e na espécie que ela não descreve.</summary>
    public static SpeciesBody? BodyOf(WorldState world, string species) =>
        world.WildlifeRules is { } rules ? Bodies(rules).GetValueOrDefault(species) : null;

    public static long AgeDays(WorldState world, Animal animal, long tick) =>
        animal.BornTick is { } born ? Math.Max(0, tick - born) / world.Calendar.HoursPerDay : 0;

    /// <summary>Peso de agora em gramas: cresce rápido no começo e devagar no fim, 95% do adulto em <see cref="SpeciesBody.GrowthDays"/>.</summary>
    public static int Grams(WorldState world, SpeciesBody body, Animal animal, long tick)
    {
        int adult = AdultGrams(body, animal);
        double grown = 1 - DeterministicMath.Exp(-3.0 * AgeDays(world, animal, tick) / body.GrowthDays);
        return body.BirthGrams + (int)((adult - body.BirthGrams) * grown);
    }

    /// <summary>Quanto do adulto da espécie o animal já é (0–1).</summary>
    internal static double SizeShare(WorldState world, SpeciesBody body, Animal animal, long tick) =>
        Math.Clamp(Grams(world, body, animal, tick) / (double)body.AdultGrams, 0, 1);

    /// <summary>O peso que este indivíduo terá adulto: sai de quem ele é (número e nascimento, que o mundo sorteou), sempre o mesmo. Por isso não vai
    /// para o mundo salvo, onde custava 19 bytes por bicho.</summary>
    internal static int AdultGrams(SpeciesBody body, Animal animal)
    {
        if (animal.BornTick is not { } born) return body.AdultGrams;
        ulong z = unchecked((ulong)animal.Id.Value * 0x9E3779B97F4A7C15UL ^ (ulong)born * 0xD1B54A32D192ED03UL);
        z = unchecked((z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL);
        z = unchecked((z ^ (z >> 27)) * 0x94D049BB133111EBUL);
        double roll = ((z ^ (z >> 31)) >> 11) * (1.0 / (1UL << 53));
        return Math.Max(body.BirthGrams, (int)Math.Round(body.AdultGrams * (1 + body.SizeSpread * (2 * roll - 1))));
    }

    internal static bool AwakeAt(SpeciesBody body, int hour) =>
        body.WakeHour < body.SleepHour ? hour >= body.WakeHour && hour < body.SleepHour : hour >= body.WakeHour || hour < body.SleepHour;

    /// <summary>A atividade de um animal agora, do estado: predador perto → foge; hora de dormir → dorme; predador com fome → caça; herbívoro com
    /// fome → pasta; senão descansa. Nulo no mundo sem a regra.</summary>
    public static AnimalActivity? ActivityOf(WorldState world, Animal animal, long tick)
    {
        if (!animal.IsAlive || BodyOf(world, animal.Species) is not { } body) return null;
        if (PredatorNear(world, animal, body.AlertCells) is not null) return AnimalActivity.Flee;
        if (!AwakeAt(body, (int)(tick % world.Calendar.HoursPerDay))) return AnimalActivity.Sleep;
        if (!FaunaLifecycleSystem.IndexRules(world).TryGetValue(animal.Species, out var life)) return AnimalActivity.Rest;
        double energy = animal.Energy.ValueAt(tick);
        if (!string.IsNullOrEmpty(life.PredatorOf) && energy <= HungryBelow) return AnimalActivity.Hunt;
        return life.Diet == AnimalSpeciesRules.FloraDiet && energy <= LazyNeed.Max - life.MealEnergy ? AnimalActivity.Graze : AnimalActivity.Rest;
    }

    /// <summary>O predador vivo mais perto que caça esta espécie, dentro do alcance; empate pelo menor id.</summary>
    internal static Animal? PredatorNear(WorldState world, Animal prey, int cells)
    {
        if (cells <= 0) return null;
        var rules = FaunaLifecycleSystem.IndexRules(world);
        Animal? nearest = null;
        int best = int.MaxValue;
        foreach (var other in world.Fauna)
        {
            if (!other.IsAlive || !rules.TryGetValue(other.Species, out var life) || !string.Equals(life.PredatorOf, prey.Species, StringComparison.Ordinal)) continue;
            int distance = FaunaLifecycleSystem.Chebyshev(other.Position, prey.Position);
            if (distance > cells || distance >= best) continue;
            best = distance;
            nearest = other;
        }
        return nearest;
    }
}
