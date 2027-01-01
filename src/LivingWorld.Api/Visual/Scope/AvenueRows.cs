using System.Runtime.CompilerServices;
using LivingWorld.Api.Visual.Layers;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Visual.Scope;

/// <summary>#1369: as ruas asfaltadas de uma cidade desenhada, em linhas de letras repetidas a partir de <see cref="X"/> e <see cref="Y"/>: <c>a</c> é a pista, <c>c</c> a
/// calçada, <c>.</c> nada. Uma cidade grande tem 29 mil células de rua, e cada uma ia inteira (250 letras) e de novo a cada chuva: assim o traçado vai uma vez, e
/// <c>roads</c> só leva a célula em obra.</summary>
public sealed record AvenueRows(CityId City, int X, int Y, IReadOnlyList<string> Rows)
{
    private sealed record Split(IReadOnlyList<StreetCellView> Rest, AvenueRows? Avenue);

    private static readonly ConditionalWeakTable<IReadOnlyList<StreetCellView>, Split> Known = new();

    /// <summary>As células da cidade que não são avenida (todas, na cidade sem asfalto: a mesma lista).</summary>
    public static IReadOnlyList<StreetCellView> RestOf(WorldState world, City city) => Of(world, city).Rest;

    /// <summary>As avenidas das cidades; nulo se nenhuma tem asfalto.</summary>
    public static IReadOnlyList<AvenueRows>? In(WorldState world, IEnumerable<City> cities)
    {
        var found = cities.Select(city => Of(world, city).Avenue).OfType<AvenueRows>().ToList();
        return found.Count > 0 ? found : null;
    }

    private static Split Of(WorldState world, City city)
    {
        var all = CityStreets.RoadsOf(world, city);
        if (!StreetPavement.AnyAsphalt(world)) return new Split(all, null);
        return Known.GetValue(all, cells => Cut(city, cells, StreetPavement.IsAsphalt(world, city), StreetPavement.DrawnLanes(world), StreetPavement.OnFoot(world, city)));
    }

    private static Split Cut(City city, IReadOnlyList<StreetCellView> cells, bool asphalt, IReadOnlySet<CellCoord> lanes, Func<CellCoord, bool> onFoot)
    {
        var rest = new List<StreetCellView>();
        var paved = new List<StreetCellView>();
        foreach (var cell in cells) (cell.Surface == StreetSurface.Paved && cell.Work is null && (asphalt || lanes.Contains(cell.Cell)) ? paved : rest).Add(cell);
        if (paved.Count == 0) return new Split(cells, null);

        int x = paved.Min(c => c.Cell.X), y = paved.Min(c => c.Cell.Y);
        int width = paved.Max(c => c.Cell.X) - x + 1, height = paved.Max(c => c.Cell.Y) - y + 1;
        var letters = new char[width * height];
        Array.Fill(letters, '.');
        foreach (var cell in paved) letters[(cell.Cell.Y - y) * width + cell.Cell.X - x] = lanes.Contains(cell.Cell) || cell.Planned && asphalt && !onFoot(cell.Cell) ? 'a' : 'c';
        return new Split(rest, new AvenueRows(city.Id, x, y, MapRows.Lines(letters, width)));
    }
}
