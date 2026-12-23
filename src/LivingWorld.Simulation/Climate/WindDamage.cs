using System.Globalization;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Climate;

/// <summary>#317: o vento forte do dia fere os prédios da região. O dano é o de todo prédio (<see cref="Building.DamagePm"/>, ADR-0073) e o conserto é a
/// mesma obra paga por quem é dono (<c>RepairWorks</c>).</summary>
internal static class WindDamage
{
    /// <summary>A regra do mundo; nula sem tempo, sem planeta com tempestades ou com o dano desligado.</summary>
    public static WindDamageRules? RulesOf(WorldState world) =>
        world.WeatherOn ? world.ClimateRules.Weather!.Planet?.Atmosphere?.Storms?.WindDamage : null;

    /// <summary>O que o vento de hoje destrói além do que o de ontem já tinha destruído, em milésimos: a tempestade de vários dias conta pelo dia
    /// mais forte, não uma vez por dia; se amaina e volta a subir, a nova subida fere de novo.</summary>
    public static int AddedPm(WindDamageRules rules, int yesterdayDecims, int todayDecims) =>
        todayDecims <= yesterdayDecims ? 0
        : (int)Math.Round(1000 * rules.Fraction(todayDecims / 10.0)) - (int)Math.Round(1000 * rules.Fraction(yesterdayDecims / 10.0));

    /// <param name="hurt">Por região atingida, os milésimos de dano que o vento de hoje acrescenta.</param>
    public static void Strike(WorldState world, TickContext ctx, IReadOnlyDictionary<int, int> hurt, int windDecims)
    {
        var struck = new List<(Building Building, int Pm)>();
        foreach (var building in world.Buildings.OrderBy(b => b.Id.Value))
            if (building.UnderWork is null && building.DamagePm < 1000 && building.Position is { } at && world.Map.TryGetBaseClimate(at, out _, out var region)
                && hurt.TryGetValue(region.Value, out int pm))
                struck.Add((building, pm));
        if (struck.Count == 0) return;
        long storm = ctx.LogEvent(WorldEventKind.WindStorm, string.Create(CultureInfo.InvariantCulture, $"{windDecims}|{struck.Count}"), WeatherSystem.SystemName);
        foreach (var (building, pm) in struck) StructureDamage.Hurt(world, ctx, building, pm, StructureDamage.NoAuthor, WeatherSystem.SystemName, storm);
    }
}
