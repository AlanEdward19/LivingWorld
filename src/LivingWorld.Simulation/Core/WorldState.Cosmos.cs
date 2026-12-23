using System.Text.Json.Serialization;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o universo do mundo (#688, ADR-0067).
public sealed partial class WorldState
{
    private CosmosWorld? _cosmos;

    /// <summary>O bloco <c>Cosmos</c> do cenário. Nulo = mundo sem cosmos: omitido do snapshot e do hash canônico (idênticos aos de antes).
    /// O universo inteiro sai daqui e da semente: nenhuma estrela, órbita ou posição entra no estado.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CosmosRules? CosmosRules { get; private set; }

    /// <summary>A leitura do universo deste mundo, feita na primeira pergunta (derivada: fora do snapshot e do hash). Nula sem o bloco.</summary>
    internal CosmosWorld? Cosmos => CosmosRules is null ? null
        : _cosmos ??= new CosmosWorld(CosmosRules, Seed, (ClimateRules.Weather ?? LivingWorld.Domain.Climate.WeatherRules.Default).PlanetOrDefault(), Calendar);

    /// <summary>Declara o universo (cenário) ou o restaura do snapshot; nulo ou desligado = mundo sem cosmos.</summary>
    internal void UseCosmos(CosmosRules? rules)
    {
        CosmosRules = rules is { Enabled: true } ? rules : null;
        _cosmos = null;
        CanonicalHashCache.MarkPropertyDirty(nameof(CosmosRules));
    }
}
