using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#788: uma barraca: a célula de quem compra nela e o lado em que a mesa se encosta (0 norte, 1 leste, 2 sul, 3 oeste).</summary>
public sealed record FairStallVisual(CellCoord Cell, int Side);

/// <summary>#788: o que a feira vende agora: o estoque e o preço da unidade.</summary>
public sealed record FairGoodVisual(int ResourceId, string? Name, long Quantity, long Price);

/// <summary>#788: a feira de rua aberta agora na cidade; fechada, sai da lista. <see cref="Id"/>: o local (<c>Workplaces</c>), o mesmo da banca do jogador.</summary>
public sealed record FairVisual(long Id, string? Name, CellCoord Location, long? OpensAtMs, long? ClosesAtMs)
{
    public IReadOnlyList<FairStallVisual> Stalls { get; init; } = ValueList<FairStallVisual>.Empty;
    public IReadOnlyList<FairGoodVisual> Goods { get; init; } = ValueList<FairGoodVisual>.Empty;
}

public static class FairProjector
{
    public static IReadOnlyList<FairVisual> InCity(WorldState world, CityId city, PresentationNames names)
    {
        var open = FairGround.OpenIn(world, city);
        if (open.Count == 0) return [];
        return open.OrderBy(store => store.Id.Value).Select(store =>
        {
            var hours = FairGround.HoursOf(world, store);
            return new FairVisual(store.Id.Value, CareerWork.CatalogOf(world)?.PlaceOf(store.LocationType.Id)?.Name, store.Location, hours?.OpensAtMs, hours?.ClosesAtMs)
            {
                Stalls = ValueList<FairStallVisual>.Of(FairGround.StallsOf(world, store).Select(s => new FairStallVisual(s.Cell, s.Side))),
                Goods = ValueList<FairGoodVisual>.Of(store.Prices.Where(p => p.Value > 0).OrderBy(p => p.Key.Id)
                    .Select(p => new FairGoodVisual(p.Key.Id, names.Resource(p.Key.Id), store.Stock.GetValueOrDefault(p.Key), p.Value))),
            };
        }).ToList();
    }
}
