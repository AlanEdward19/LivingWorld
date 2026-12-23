using System.Text.Json.Serialization;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Organizations;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — organizações (#116).
public sealed partial class WorldState
{
    /// <summary>Regras de organização do cenário. Nulo = sem o bloco: omitido do snapshot e do hash, nada muda no mundo.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationRules? OrganizationRules { get; private set; }

    /// <summary>As organizações do mundo, vivas e acabadas. Nulo sem o bloco.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public OrganizationLedger? Organizations { get; private set; }

    /// <summary>Liga as organizações (criação do mundo) ou restaura o estado guardado (snapshot). Regras desligadas = nulo.</summary>
    public void UseOrganizations(OrganizationRules? rules, OrganizationLedger? ledger = null)
    {
        if (rules?.Validate() is { } error) throw new ArgumentException($"Organizations.{error}", nameof(rules));
        OrganizationRules = rules is { Enabled: true } ? rules : null;
        Organizations = OrganizationRules is null ? null : ledger ?? new OrganizationLedger();
        CanonicalHashCache.MarkPropertyDirty(nameof(OrganizationRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Organizations));
    }
}
