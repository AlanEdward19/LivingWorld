using System.Text.Json.Nodes;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>#183: os costumes que mudam de uma época para outra e que o período pode declarar, cada bloco por cima do padrão do motor
/// (<see cref="RuleBlock"/>): <c>Family</c> (riscos do parto, namoro, casa nova), <c>Unions</c> (separação, luto, tabu, intimidade), <c>Crime</c>
/// (violência, justiça, herança), <c>Invention</c> e <c>CropYear</c> (a lavoura do ano agrícola). Bloco ausente = o padrão, como sempre foi.</summary>
internal sealed record PeriodCustoms(FamilyRules Family, CrimeRules? Crime, InventionRules? Invention, AgricultureRules Agriculture)
{
    public static Result<PeriodCustoms> Load(JsonNode root, FamilyRules standard)
    {
        var family = FamilyOver(root, standard);
        if (!family.IsSuccess) return Result<PeriodCustoms>.Fail(family.Error!);
        var unions = RuleBlock.Over(root, "Unions", family.Value!.Unions);
        if (!unions.IsSuccess) return Result<PeriodCustoms>.Fail(unions.Error!);
        if (unions.Value!.Validate() is { } union) return Result<PeriodCustoms>.Fail(union);
        var crime = RuleBlock.Over(root, "Crime", CrimeRules.Default);
        if (!crime.IsSuccess) return Result<PeriodCustoms>.Fail(crime.Error!);
        if (crime.Value!.Inheritance.SpouseShare is < 0 or > 1) return Result<PeriodCustoms>.Fail("Crime.Inheritance.SpouseShare: fora de [0,1]");
        // #177: a química do cenário só vale contra doença que ele tem
        var diseases = root["Invention"]?["Chemistry"] is null ? null : WorldRulesScenarioLoader.LoadDisease(root.ToJsonString()).Value;
        var invention = InventionScenarioReader.Read(root["Invention"], diseases ?? LivingWorld.Domain.Health.DiseaseRules.Disabled, Epochs.Declared(root));
        if (!invention.IsSuccess) return Result<PeriodCustoms>.Fail(invention.Error!);
        var agriculture = RuleBlock.Over(root, "CropYear", AgricultureRules.Default);
        if (!agriculture.IsSuccess) return Result<PeriodCustoms>.Fail(agriculture.Error!);
        return Result<PeriodCustoms>.Ok(new PeriodCustoms(
            family.Value! with { Unions = unions.Value! },
            crime.Value!.Enabled ? crime.Value : null,
            invention.Value,
            agriculture.Value!.Enabled ? agriculture.Value : AgricultureRules.Disabled));
    }

    /// <summary>Do que a <see cref="FamilyRules"/> tem, só os números soltos são do período: as tabelas por par de enum não se escrevem em JSON
    /// simples, e a vida conjugal e os nomes têm bloco próprio (<c>Unions</c>, <c>Naming</c>).</summary>
    private static Result<FamilyRules> FamilyOver(JsonNode root, FamilyRules standard)
    {
        var declared = RuleBlock.Over(root, "Family", FamilyNorms.Of(standard));
        if (!declared.IsSuccess) return Result<FamilyRules>.Fail(declared.Error!);
        var norms = declared.Value!;
        return norms.Error() is { } error ? Result<FamilyRules>.Fail($"Family.{error}") : Result<FamilyRules>.Ok(norms.Over(standard));
    }
}

/// <summary>#183: os números de família que o período declara no bloco <c>Family</c>.</summary>
internal sealed record FamilyNorms(
    double MaternalDeathRisk, double InfantDeathRisk, double CourtshipThreshold, int CourtshipDurationDays,
    double UpbringingWealthWeight, IReadOnlyDictionary<int, long> MarriageInitialStock)
{
    public static FamilyNorms Of(FamilyRules r) => new(
        r.MaternalDeathRisk, r.InfantDeathRisk, r.CourtshipThreshold, r.CourtshipDurationDays, r.UpbringingWealthWeight, r.MarriageInitialStock);

    public FamilyRules Over(FamilyRules r) => this == Of(r) ? r : r with
    {
        MaternalDeathRisk = MaternalDeathRisk,
        InfantDeathRisk = InfantDeathRisk,
        CourtshipThreshold = CourtshipThreshold,
        CourtshipDurationDays = CourtshipDurationDays,
        UpbringingWealthWeight = UpbringingWealthWeight,
        MarriageInitialStock = MarriageInitialStock,
    };

    public string? Error() =>
        MaternalDeathRisk is not (>= 0 and <= 1) ? "MaternalDeathRisk: fora de [0,1]"
        : InfantDeathRisk is not (>= 0 and <= 1) ? "InfantDeathRisk: fora de [0,1]"
        : CourtshipThreshold is not >= 0 ? "CourtshipThreshold: deve ser >= 0"
        : CourtshipDurationDays <= 0 ? "CourtshipDurationDays: deve ser > 0"
        : UpbringingWealthWeight is not >= 0 ? "UpbringingWealthWeight: deve ser >= 0"
        : MarriageInitialStock.Any(s => s.Value < 0) ? "MarriageInitialStock: deve ser >= 0"
        : null;
}
