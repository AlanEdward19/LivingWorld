using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Objects;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1505: o gosto de cada casa: madeira, tecidos, pisos e paredes. Só para mostrar: nada entra no mundo, então o mundo antigo também ganha. Os estilos são os do cenário
/// (<c>Presentation.houseStyles</c>) ou, sem eles, os de <c>scenarios/catalog/house-styles.json</c> que servem à época: um conjunto vale se o mundo tem o móvel do campo <c>has</c>.</summary>
public static class HouseStyles
{
    private sealed record Set(string? Has, IReadOnlyList<PresentationHouseStyle> Styles);

    private static readonly IReadOnlyList<Set> Sets = Read();

    public static IReadOnlyList<PresentationHouseStyle> Of(WorldState world) => world.Presentation?.HouseStyles
        ?? Sets.FirstOrDefault(s => s.Has is null || world.ObjectCatalog?.Find(s.Has) is not null)?.Styles ?? [];

    /// <summary>O estilo de cada andar deste prédio; vazio se ninguém mora num prédio assim. A casa tem um só; no prédio de andares iguais, cada andar é um lar.</summary>
    public static IReadOnlyList<PresentationHouseStyle> Of(WorldState world, Building building, IReadOnlyList<FloorRooms> floors)
    {
        if (!floors.Any(f => f.Rooms.Any(r => r.Kind == Bedroom))) return [];
        var styles = Of(world);
        if (styles.Count == 0) return [];
        bool flats = floors.Count(f => f.Rooms.Any(r => r.Kind == Kitchen)) > 1;
        return [.. floors.Select((_, floor) => styles[(int)(HouseChoice.Mix((int)building.Id.Value, flats ? floor : 0) % (uint)styles.Count)])];
    }

    /// <summary>Os cômodos de morar, pelo id do tipo: o quarto diz que o prédio é casa; só os que o estilo cita mudam.</summary>
    private const string Bedroom = "quarto", Kitchen = "cozinha";

    private static List<Set> Read()
    {
        var root = HomeLifeLoader.Embedded("house-styles") ?? throw new InvalidOperationException("o catálogo 'house-styles' não está embutido");
        return [.. root["sets"]!.AsArray().Select((s, i) => new Set((string?)s!["has"], PresentationLoader.HouseStylesOf(s["styles"], $"sets[{i}].styles")))];
    }
}
