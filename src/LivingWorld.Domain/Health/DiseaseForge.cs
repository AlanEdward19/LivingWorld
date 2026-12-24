using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Health;

/// <summary>Faz uma doença a partir de parâmetros e sorteio semeado (#166): a filha de uma que circula e a que salta do bicho.
/// Nada aqui conhece doença pelo nome; sinais e nome saem dos parâmetros.</summary>
public static class DiseaseForge
{
    private const double MaxCurveLethality = 0.95;

    /// <summary>A filha: cada parâmetro é o da mãe vezes um fator sorteado; contágio, letalidade e prostração dividem um fator comum
    /// (virulência), e parte do que a mãe já se afastara da raiz da família (<paramref name="root"/>) se desfaz. Fonte ambiental e chegada de fora não vêm no perfil: a filha disputa o lugar da família (reservatório).</summary>
    public static DiseaseProfile Mutate(DiseaseProfile parent, DiseaseProfile root, int id, DiseaseEvolutionRules rules, WorldRng rng)
    {
        double From(double mother, double origin) => mother > 0 && origin > 0 && mother != origin
            ? mother * DeterministicMath.Exp(rules.FamilyPull * DeterministicMath.Log(origin / mother)) : mother;
        double? FromRate(double? mother, double? origin) => mother is { } m ? From(m, origin ?? 0) : null;
        double virulence = Bell(rng), shared = Math.Clamp(rules.VirulenceTradeoff, 0, 1);
        double Factor(double common) => DeterministicMath.Exp(rules.MutationSpread * (common * virulence + (1 - Math.Abs(common)) * Bell(rng)));
        double contagion = Factor(shared), lethality = Factor(shared), weakness = Factor(shared);
        double incubation = Factor(0), duration = Factor(0), immunity = Factor(0);
        var route = parent.Route;
        if (rng.NextDouble() < rules.RouteShiftChance)
            route = (DiseaseRoute)(((int)parent.Route + 1 + (int)(rng.NextDouble() * 3)) % 4);

        double mortal = From(parent.Lethality, root.Lethality);
        double peak = mortal * (parent.LethalityByAge?.Max() ?? 1);
        if (peak * lethality > MaxCurveLethality) lethality = MaxCurveLethality / peak;
        return parent with
        {
            Id = id,
            Name = "",
            Route = route,
            ContagionPerContactDay = Unit(From(parent.ContagionPerContactDay, root.ContagionPerContactDay) * contagion),
            HouseholdContagionPerDay = Scaled(FromRate(parent.HouseholdContagionPerDay, root.HouseholdContagionPerDay), contagion),
            CrewContagionPerDay = Scaled(FromRate(parent.CrewContagionPerDay, root.CrewContagionPerDay), contagion),
            CommunityContagionPerContact = Scaled(FromRate(parent.CommunityContagionPerContact, root.CommunityContagionPerContact), contagion),
            Lethality = Tidy(mortal * lethality), // pode passar de 1: é a curva por idade que leva a letalidade do caso
            HealthPenalty = Tidy(Math.Clamp(From(parent.HealthPenalty, root.HealthPenalty) * weakness, 5, 90)),
            BedriddenShare = Tidy(Math.Clamp(From(parent.BedriddenShare, root.BedriddenShare) * weakness, 0.05, 1)),
            IncubationDays = Days(From(parent.IncubationDays, root.IncubationDays) * incubation, 0),
            DurationDays = Days(From(parent.DurationDays, root.DurationDays) * duration, 1),
            ContagiousDays = parent.ContagiousDays is { } days ? Days(From(days, root.ContagiousDays ?? 0) * duration, 1) : null,
            ImmunityDays = parent.ImmunityDays == 0 ? 0 : Math.Min(36_000, Days(From(parent.ImmunityDays, root.ImmunityDays) * immunity, 1)),
            EnvironmentalIncidenceByAge = null,
            ImportAnnualChance = 0,
            FounderImmunityByAge = null,
            Avoidance = 0, // o medo vem do que o povo viu, não do perfil
        };
    }

    /// <summary>A que salta do bicho: cada parâmetro sorteado na faixa do cenário. Ninguém tem imunidade; bebês e velhos morrem mais.</summary>
    public static DiseaseProfile FromAnimal(int id, SpilloverRanges ranges, WorldRng rng)
    {
        double household = LogUniform(ranges.HouseholdContagion, rng), lethality = LogUniform(ranges.Lethality, rng);
        double weakness = LogUniform(ranges.HealthPenalty, rng);
        int duration = Days(LogUniform(ranges.DurationDays, rng), 1), incubation = Days(LogUniform(ranges.IncubationDays, rng), 1);
        return new DiseaseProfile(id, Tidy(household), 1.0, duration, Days(LogUniform(ranges.ImmunityDays, rng), 1))
        {
            Route = (DiseaseRoute)Math.Min(3, (int)(rng.NextDouble() * 4)),
            IncubationDays = incubation,
            IncubationJitterDays = (incubation + 1) / 2,
            CrewContagionPerDay = Tidy(household * ranges.CrewShare),
            CommunityContagionPerContact = Tidy(household * ranges.CommunityShare),
            ImportAnnualChance = 0,
            LethalityByAge = AgeCurve.Of((0, Tidy(Math.Min(MaxCurveLethality, lethality * 2.5))), (5, Tidy(lethality * 0.7)), (15, Tidy(lethality)),
                (50, Tidy(lethality * 1.2)), (75, Tidy(Math.Min(MaxCurveLethality, lethality * 3)))),
            MalnutritionLethalityFactor = 1,
            HealthPenalty = Tidy(weakness),
            BedriddenShare = Tidy(Math.Clamp(weakness / 60, 0.2, 1)),
        };
    }

    /// <summary>Os sinais da doença, do mais marcante ao menos: a via diz por onde o corpo sofre, a duração se ela consome, a
    /// prostração se há febre.</summary>
    public static IReadOnlyList<DiseaseSign> SignsOf(DiseaseProfile profile)
    {
        var signs = new List<DiseaseSign>(3);
        if (profile.DurationDays >= 90) signs.Add(DiseaseSign.Wasting);
        signs.Add(profile.Route switch
        {
            DiseaseRoute.WaterFood => DiseaseSign.Flux,
            DiseaseRoute.Respiratory => DiseaseSign.Cough,
            DiseaseRoute.Contact => DiseaseSign.Rash,
            _ => DiseaseSign.Fever,
        });
        if (profile.HealthPenalty >= 45 && !signs.Contains(DiseaseSign.Fever)) signs.Add(DiseaseSign.Fever);
        return signs;
    }

    /// <summary>Fração da imunidade a uma linhagem que vale contra outra da mesma família.</summary>
    public static double CrossProtection(double antigen, double other) => Math.Clamp(1 - Math.Abs(antigen - other), 0, 1);

    private static double? Scaled(double? value, double factor) => value is { } v ? Unit(v * factor) : null;
    private static double Unit(double value) => Tidy(Math.Clamp(value, 0, 1));
    private static double Tidy(double value) => Math.Round(value, 7);
    private static int Days(double value, int min) => Math.Max(min, (int)Math.Round(value));

    private static double LogUniform(DiseaseRange range, WorldRng rng) =>
        range.Min * DeterministicMath.Exp(rng.NextDouble() * DeterministicMath.Log(range.Max / range.Min));

    /// <summary>Sorteio em sino de média 0 e desvio 1 (soma de três uniformes), sem cauda infinita.</summary>
    private static double Bell(WorldRng rng) => (rng.NextDouble() + rng.NextDouble() + rng.NextDouble() - 1.5) * 2;
}
