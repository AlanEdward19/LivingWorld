using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Ocean;

/// <summary>#312: o mar na costa. A maré do mar aberto (lua + sol, forma de equilíbrio) cresce na plataforma rasa e larga, que ressoa
/// como um quarto de onda, e no fundo do golfo, que a afunila; a ressurgência e a mistura da maré dão o peixe.</summary>
public static class CoastalSea
{
    /// <summary>Período (h) da maré que manda: meio dia lunar (Terra 12,42 h), ou meio dia solar sem lua.</summary>
    public static double TidePeriodHours(PlanetRules planet) =>
        planet.DayHours / 2 / (planet.Moon is { SynodicPeriodDays: > 1 } moon ? 1 - 1 / moon.SynodicPeriodDays : 1);

    /// <summary>Amplitude da maré de sizígia (m, da baixa-mar à preamar) na célula de mar que encosta em terra; no mar aberto, a de
    /// equilíbrio; em terra, zero. A do dia é esta × <see cref="PlanetAstronomy.TideRange"/>.</summary>
    public static double SpringTideRangeM(PlanetGeography g, PlanetRules planet, OceanRules ocean, double gravity, int cell)
    {
        if (g.Land[cell]) return 0;
        double open = 2 * ocean.SolarTideM * (1 + (planet.Moon?.TideRatio ?? 0));
        int row = cell / g.Width, col = cell % g.Width;
        var (x, y) = OceanCirculation.Offshore(g, row, col);
        if (x == 0 && y == 0) return open;

        var (width, depth) = Shelf(g, ocean, row, col, x, y);
        double wave = TidePeriodHours(planet) * 3600 * Math.Sqrt(gravity * Math.Max(5, depth));
        double cos = Math.Abs(DeterministicMath.CosTurns(width / wave));
        double resonance = Math.Min(ocean.MaxShelfResonance, 1 / Math.Max(1e-3, cos));

        // golfo: mais da metade da volta é terra (costa reta = 3 de 8 vizinhos); até 1,8 vez no fundo de uma baía fechada
        int land = 0;
        for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if (row + dy >= 0 && row + dy < g.Height && g.Land[(row + dy) * g.Width + (col + dx + g.Width) % g.Width]) land++;
        double funnel = 1 + 0.2 * Math.Clamp(land - 3, 0, 4);
        return open * resonance * funnel;
    }

    /// <summary>Quanto peixe a água dessa costa sustenta em relação à costa comum (1): sobe com a ressurgência, que traz o nutriente do
    /// fundo, e com a maré que o mistura.</summary>
    public static double FisheryFactor(OceanRules ocean, double upwellingM2PerS, double tideRangeM)
    {
        double fed = (ocean.MaxFisheryFactor - 1) * (1 - DeterministicMath.Exp(-upwellingM2PerS / ocean.UpwellingForFishM2PerS));
        return Math.Min(ocean.MaxFisheryFactor, 1 + fed + ocean.TideFishPerM * tideRangeM);
    }

    /// <summary>Largura (m) e profundidade média (m) da plataforma para fora da costa, até a quebra.</summary>
    private static (double WidthM, double DepthM) Shelf(PlanetGeography g, OceanRules ocean, int row, int col, double x, double y)
    {
        double step = g.Dy, width = 0, area = 0, before = 0;
        for (int k = 0; k < 8; k++)
        {
            int r = Math.Clamp((int)Math.Round(row - y * k), 0, g.Height - 1);
            int c = (((int)Math.Round(col + x * k * step / g.Dx[row]) % g.Width) + g.Width) % g.Width, i = r * g.Width + c;
            if (g.Land[i]) break; // braço de mar: a plataforma acaba na outra margem
            double depth = -g.ElevationM[i];
            // o centro da primeira célula fica a meia célula da costa
            double length = k == 0 ? step / 2 : step;
            if (depth >= ocean.ShelfBreakM)
            {
                double share = depth > before ? (ocean.ShelfBreakM - before) / (depth - before) : 0;
                return (width + share * length, (area + share * length * (before + ocean.ShelfBreakM) / 2) / Math.Max(1, width + share * length));
            }
            area += length * (before + depth) / 2;
            width += length;
            before = depth;
        }
        return (width, width > 0 ? area / width : ocean.ShelfBreakM);
    }
}
