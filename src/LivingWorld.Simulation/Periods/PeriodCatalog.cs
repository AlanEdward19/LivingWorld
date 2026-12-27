using LivingWorld.Domain.Population;

namespace LivingWorld.Simulation.Periods;

/// <summary>Catálogo ativo de um período validado: ids de profissão declarados no
/// bloco População (<see cref="PopulationCatalog.ProfessionIds"/> — vazio
/// significa sem restrição, mesma convenção de sempre) + ids de habilidade referenciados no
/// bloco <c>Dynamics</c> (<see cref="SkillBias"/>). O motor só decide por id;
/// <see cref="ProfessionNames"/>/<see cref="SkillNames"/> só devolvem o nome
/// quando ele foi declarado num <see cref="ProfessionBias"/>/<see cref="SkillBias"/> do período —
/// id sem viés nomeado não aparece nesses dicionários.</summary>
public sealed record PeriodCatalog(
    IReadOnlyList<int> ProfessionIds,
    IReadOnlyList<int> SkillIds,
    IReadOnlyDictionary<int, string> ProfessionNames,
    IReadOnlyDictionary<int, string> SkillNames,
    PeriodDescriptors Descriptors,
    IReadOnlyDictionary<int, string>? ProfessionNamesFemale = null) // #534: o ofício da mulher (ProfessionBiases[].NameFemale), só os ids que o declararam
{
    public static PeriodCatalog From(PeriodDefinition definition) => new(
        definition.Population.Catalog.ProfessionIds.OrderBy(id => id).ToList(),
        definition.Dynamics.SkillBiases.Select(b => b.SkillId).Distinct().OrderBy(id => id).ToList(),
        NamesById(definition.Dynamics.ProfessionBiases.Select(b => (b.ProfessionId, b.Name))),
        NamesById(definition.Dynamics.SkillBiases.Select(b => (b.SkillId, b.Name))),
        definition.Descriptors,
        NamesById(definition.Dynamics.ProfessionBiases.Select(b => (b.ProfessionId, b.NameFemale))));

    private static IReadOnlyDictionary<int, string> NamesById(IEnumerable<(int Id, string? Name)> entries) =>
        entries.Where(e => e.Name is not null).DistinctBy(e => e.Id).ToDictionary(e => e.Id, e => e.Name!);
}
