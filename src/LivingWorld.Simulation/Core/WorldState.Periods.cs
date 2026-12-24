using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — as mudanças que o período declara (#910): moram no mundo para valerem também depois de salvar e carregar.
public sealed partial class WorldState
{
    /// <summary>As regras de <c>Dynamics.TransformationRules</c> do cenário, na ordem declarada. Nulo sem nenhuma (e em mundo salvo antes da
    /// #910): omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PeriodTransformationRule>? PeriodRules { get; private set; }

    /// <summary>Único ponto de mutação de <see cref="PeriodRules"/>: na carga do cenário e ao reidratar.</summary>
    internal void UsePeriodRules(IReadOnlyList<PeriodTransformationRule>? rules)
    {
        PeriodRules = rules is { Count: > 0 } ? rules : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(PeriodRules));
    }

    /// <summary>O período mudou os ofícios do catálogo. O <c>HashSet</c> é refeito na ordem em que já enumera: depois de uma remoção ele guarda
    /// a vaga e o próximo ofício entraria no meio, enquanto o mundo recarregado o põe no fim (e o hash dos dois divergia).</summary>
    internal void ProfessionsChanged()
    {
        var ids = PopulationCatalog.ProfessionIds;
        int[] order = [.. ids];
        ids.Clear();
        foreach (int id in order) ids.Add(id);
        CanonicalHashCache.MarkPropertyDirty(nameof(PopulationCatalog));
    }
}
