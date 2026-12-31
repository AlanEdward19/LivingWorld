using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Wells;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#194: um poço ou chafariz como o motor o tem. <see cref="Kind"/>: <c>poco</c> ou <c>chafariz</c>. <see cref="Access"/>:
/// <c>livre</c>, <c>pago</c> ou <c>privado</c>. <see cref="Fill"/>: quanto do poço tem
/// água, de 0 a 1 em décimos (cada cântaro não vira um delta; o número exato vem na ficha). <see cref="Condition"/> de 0 a 1 (a borda, a escora, o cano). Dono: a casa (<see cref="HouseholdId"/>, no quintal de
/// <see cref="BuildingId"/>) ou a cidade (os dois nulos).</summary>
public sealed record WellVisual(long Id, string Kind, string CityId, CellCoord Location, string Access, bool Dry)
{
    public long? BuildingId { get; init; }
    public long? HouseholdId { get; init; }
    public double Fill { get; init; }
    public double Condition { get; init; }
    public int DepthM { get; init; }
    public long Price { get; init; }
    public long BuiltTick { get; init; }
}

/// <summary>#194: os poços de uma cidade lidos do estado canônico, sem mexer nele.</summary>
public static class WellProjector
{
    public static IReadOnlyList<WellVisual> InCity(WorldState world, CityId city)
    {
        if (world.Ground?.Wells is not { Count: > 0 } wells) return [];
        List<WellVisual>? result = null;
        foreach (var well in wells)
            if (well.City == city.Value) (result ??= []).Add(Of(world, well));
        if (result is null) return [];
        result.Sort((a, b) => a.Id.CompareTo(b.Id));
        return result;
    }

    public static Well? Find(WorldState world, long id) => world.Ground?.Wells?.Find(w => w.Id == id);

    /// <summary>Quanto ele guarda cheio, em unidades de água.</summary>
    public static long Capacity(WorldState world, Well well) => world.StreetRules.Wells is not { } rules ? Math.Max(1, well.Level)
        : Math.Max(1, well.Kind == WellKind.Fountain ? rules.FountainCapacity : rules.WellCapacity);

    public static WellVisual Of(WorldState world, Well well)
    {
        bool fountain = well.Kind == WellKind.Fountain;
        return new WellVisual(well.Id, fountain ? "chafariz" : "poco", well.City.ToString(), well.Cell,
            well.Access switch { WellAccess.Paid => "pago", WellAccess.Private => "privado", _ => "livre" }, well.Dry)
        {
            BuildingId = well.IsPublic ? null : well.Building,
            HouseholdId = WellView.OwnerOf(world, well)?.Id.Value,
            Fill = Math.Round(well.Level / (double)Capacity(world, well), 1),
            Condition = Math.Round(well.Condition / 1000.0, 1),
            DepthM = well.DepthM,
            Price = well.Price,
            BuiltTick = well.BuiltTick,
        };
    }
}
