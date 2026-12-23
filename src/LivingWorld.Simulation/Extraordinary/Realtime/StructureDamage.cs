using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o disparo que pega em prédio ou calçamento. O prédio guarda o dano em milésimos da estrutura, que cresce com a planta e os
/// andares; o reparo é a obra de sempre (<see cref="LivingWorld.Simulation.Cities.Works.BuildWorks"/>), paga por quem é dono. A rua calçada perde condição e entra
/// no conserto mensal dela.</summary>
internal static class StructureDamage
{
    /// <summary>Dano que derruba uma célula de um andar.</summary>
    private const int PointsPerCell = 10;

    internal static void Strike(WorldState world, TickContext ctx, Npc author, Building building, double damage)
    {
        var layout = BuildingLayoutCache.Of(building);
        int points = Math.Max(1, layout.GroundCells.Count * layout.Layout.Floors * PointsPerCell);
        int pm = (int)Math.Round(damage * 1000 / points);
        if (pm <= 0 || building.DamagePm >= 1000) return;
        building.TakeDamage(pm);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Buildings));
        ctx.LogEvent(WorldEventKind.StructureDamaged,
            $"{building.Id.Value}|{building.City.Value}|{building.DamagePm}|{author.Id.Value}|{building.Position?.X}|{building.Position?.Y}", PowerRealtimeSystem.SystemName);
    }

    /// <summary>A explosão: cada prédio com parede no raio sofre pelo ponto dele mais perto, e a rua calçada no raio perde condição.</summary>
    internal static void Blast(WorldState world, TickContext ctx, Npc author, ShotPoint center, PowerShot shot)
    {
        double cellM = world.Players.CellM;
        int reach = (int)Math.Ceiling(shot.RadiusM / cellM) + 1;
        int cx = (int)Math.Floor(center.X), cy = (int)Math.Floor(center.Y);
        var hit = new SortedDictionary<long, (Building Building, double Meters)>();
        for (int y = cy - reach; y <= cy + reach; y++)
            for (int x = cx - reach; x <= cx + reach; x++)
            {
                var cell = new CellCoord(x, y);
                if (!world.Map.TryGetCell(cell, out _)) continue;
                double dx = (x + 0.5 - center.X) * cellM, dy = (y + 0.5 - center.Y) * cellM;
                var building = BuildingGroundIndex.Covering(world, cell);
                double dh = building is null ? center.H : Math.Max(0, center.H - PowerMobility.HeightM(building));
                double meters = Math.Sqrt(dx * dx + dy * dy + dh * dh);
                if (meters > shot.RadiusM) continue;
                if (building is null) Crack(world, cell, shot.Damage * Falloff(meters, shot.RadiusM));
                else if (!hit.TryGetValue(building.Id.Value, out var had) || meters < had.Meters) hit[building.Id.Value] = (building, meters);
            }
        foreach (var (building, meters) in hit.Values) Strike(world, ctx, author, building, shot.Damage * Falloff(meters, shot.RadiusM));
    }

    private static double Falloff(double meters, double radius) => 1 - 0.5 * Math.Clamp(meters / radius, 0, 1);

    private static void Crack(WorldState world, CellCoord cell, double damage)
    {
        if (!world.StreetsOn || world.Ground is not { } ground || ground.IndexOf(cell) is not (>= 0 and var i)
            || ground.PavingAt(i) is not (not Cities.Streets.GroundSurface.None and var paving)) return;
        ground.SetPaving(i, paving, ground.ConditionAt(i) - (int)Math.Round(damage * 1000 / (PointsPerCell * 10)));
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }
}
