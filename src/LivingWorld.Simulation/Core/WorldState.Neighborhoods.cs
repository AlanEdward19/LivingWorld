using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — os bairros (#1367).
public sealed partial class WorldState
{
    /// <summary>Os bairros do cenário (bloco <c>Neighborhoods</c>). Nulo = a cidade é uma só: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NeighborhoodRules? Neighborhoods { get; private set; }

    public void UseNeighborhoods(NeighborhoodRules? rules)
    {
        Neighborhoods = rules;
        CanonicalHashCache.MarkPropertyDirty(nameof(Neighborhoods));
    }

    /// <summary>A criação do mundo: cada loja que o cenário pôs começa com a etiqueta do bairro dela.</summary>
    internal void TagPricesByNeighborhood()
    {
        if (Neighborhoods is null) return;
        foreach (var shop in _workplaces)
            foreach (var (resource, price) in shop.Prices.OrderBy(p => p.Key.Id).ToList()) shop.SetPrice(resource, LocalPrice(shop.Location, price));
    }

    /// <summary>O preço de dado <paramref name="price"/> no bairro de <paramref name="at"/>.</summary>
    internal long LocalPrice(CellCoord at, long price) => Neighborhoods is { } areas ? areas.PriceAt(at, price) : price;
}
