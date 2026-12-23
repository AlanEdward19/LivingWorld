using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#184: a largura do lote de casa na rua, em metros reais, cabe na faixa medida em Wharram Percy (Oswald 2004: lotes de ~20 m e 18,5 m de média, e o meio lote de
/// ~9 m); fontes em <c>docs/domain/city-layout-sources.md</c>.</summary>
public class LotWidths184Tests(ITestOutputHelper output)
{
    private const double HalfToftM = 9, ToftM = 20;

    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    public void The_mean_width_of_a_house_lot_on_the_street_is_within_the_measured_range(string period)
    {
        var widths = new List<double>();
        foreach (ulong seed in new[] { 7UL, 11UL, 13UL }) widths.AddRange(Widths(MenuWorlds.Load(period, seed).World));
        double mean = widths.Average();
        output.WriteLine($"{period}: {widths.Count} lotes, média {mean:F1} m, de {widths.Min():F1} a {widths.Max():F1}");
        Assert.True(widths.Count >= 20);
        Assert.InRange(mean, HalfToftM, ToftM);
    }

    /// <summary>A frente da casa na rua mais os dois recuos: o chão que o lote toma ao longo dela.</summary>
    private static IEnumerable<double> Widths(WorldState world)
    {
        int setback = world.CityRules.EffectiveLayout().SideSetbackCells;
        var homes = world.Households.Where(h => h.Dwelling is not null).Select(h => h.Dwelling!.Value).ToHashSet();
        foreach (var house in world.Buildings.Where(b => homes.Contains(b.Id) && b.Position is not null))
        {
            var cells = BuildingFootprintGenerator.Generate(house).Select(c => c.Cell).ToList();
            bool alongX = house.Orientation % 180 == 0;
            int front = alongX ? cells.Max(c => c.X) - cells.Min(c => c.X) + 1 : cells.Max(c => c.Y) - cells.Min(c => c.Y) + 1;
            yield return (front + 2 * setback) * WorldScale.CellMeters;
        }
    }
}
