using LivingWorld.Domain.Climate;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: o tempo do lugar como o fogo o sente: <see cref="Dryness"/> multiplica o crescimento e a propagação, <see cref="Rain"/>
/// (0–1) apaga, o vento empurra. Lido do tempo do motor (AD-180); mundo sem tempo diário = meio-termo sem vento.</summary>
public readonly record struct FireWeather(double Dryness, double Rain, double WindMs, double PushX, double PushY)
{
    public static FireWeather At(WorldState world, FireRules rules, CellCoord cell)
    {
        if (WeatherNow.RowAt(world, cell) is not { } row) return new((rules.DryFactor + rules.WetFactor) / 2, 0, 0, 0, 0);
        double rain = row.Kind == Precipitation.None ? 0 : Math.Min(1, row.PrecipTenths / 10.0 / rules.SoakingRainMm);
        double moist = Math.Clamp(0.6 * row.SoilPm / 1000.0 + 0.4 * rain + (row.SnowMm > 0 ? 0.5 : 0), 0, 1);
        if (WeatherNow.InDrought(world.ClimateRules.Weather!, row)) moist *= 0.4;
        double turns = row.WindFromDeg / 360.0;
        // norte = −y: o vento que vem do norte empurra para +y
        return new(rules.WetFactor + (rules.DryFactor - rules.WetFactor) * (1 - moist), rain, row.WindDecims / 10.0,
            -DeterministicMath.SinTurns(turns), DeterministicMath.CosTurns(turns));
    }

    /// <summary>Quanto o vento ajuda (ou segura) o fogo que tenta ir de um lugar ao outro.</summary>
    public double Along(FireRules rules, double dx, double dy)
    {
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length <= 0 || WindMs <= 0) return 1;
        return Math.Clamp(1 + rules.WindPush * WindMs * (dx * PushX + dy * PushY) / length, 0.1, 4);
    }
}
