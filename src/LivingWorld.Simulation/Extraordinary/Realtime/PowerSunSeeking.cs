using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1156: no tempo livre, quem vive do sol escolhe quando e onde se recarregar. Com a reserva baixa vai para fora na hora que rende (espera o sol
/// subir, a sombra passar e o tempo abrir), ao ponto mais alto por perto se a altitude rende, e fica até encher. Sob a estrela que lhe tira energia ou o
/// adoece, passa o dia em casa.</summary>
internal static class PowerSunSeeking
{
    /// <summary>Sai abaixo da metade da reserva e fica até quase cheia; com menos de um décimo não espera hora melhor.</summary>
    private const double Low = 0.5, Enough = 0.95, Urgent = 0.1;

    /// <summary>Até onde vai atrás de chão mais alto, e o que cada célula de caminhada pesa contra o que ele rende a mais.</summary>
    private const int ClimbCells = 160, ClimbStep = 4, NearCells = 6;
    private const double WalkWeight = 0.0001, Gain = 1.002;

    /// <summary>Aonde o sol (ou o abrigo dele) o leva agora; nulo = não é por isso que ele sai ou fica.</summary>
    internal static CellCoord? Spot(WorldState world, Npc npc)
    {
        if (PowerSickness.Away(world, npc) is { } away) return away; // #1323: antes do sol, longe do que faz mal
        if (npc.ControllerId is not null || !world.Extraordinary.Enabled || world.CarrierOf(npc.Id) is not { IsManifested: true } carrier
            || PowerEnergy.DescriptorOf(world, carrier) is not { Sun: { } sun }) return null;
        long now = world.CurrentDate.TotalMilliseconds, hour = now - now % WorldMillis.PerHour;
        double here = PowerSun.Expected(world, sun, npc.CurrentLocation, hour);
        if (here <= 0) return null;
        if (PowerSun.BandAt(world, sun) is >= 0 and var band && sun.Stars[band] is { Percent: <= 0 } or { Sickens: not null }) return HomeOf(world, npc);

        double full = PowerEnergy.NowMilli(world, carrier) / (double)Math.Max(1, PowerEnergy.MaxMilli(world, carrier));
        if (full >= (PlayerGround.InsideBuilding(world, npc) is null ? Enough : Low)) return null;
        if (full >= Urgent && Better(world, sun, npc.CurrentLocation, hour) > 2 * here) return null;
        return Best(world, npc, sun, hour);
    }

    /// <summary>O melhor que se espera do sol até o fim do dia, e o que um dia de céu limpo daria nesta hora: com menos da metade, vale esperar.</summary>
    private static double Better(WorldState world, PowerSunDescriptor sun, CellCoord cell, long hour)
    {
        double best = PowerSun.Expected(world, sun with { Weather = null }, cell, hour);
        long left = world.Calendar.HoursPerDay - WorldMillis.ToHourFloor(hour) % world.Calendar.HoursPerDay;
        for (int i = 1; i < left; i++) best = Math.Max(best, PowerSun.Expected(world, sun, cell, hour + i * WorldMillis.PerHour));
        return best;
    }

    /// <summary>A célula de rua com mais luz ao alcance: a mais perto ou, se a altitude rende, a mais alta que vale a caminhada. Quem já está ao sol só
    /// troca de lugar se ganha com isso.</summary>
    internal static CellCoord? Best(WorldState world, Npc npc, PowerSunDescriptor sun, long hour)
    {
        var building = PlayerGround.InsideBuilding(world, npc) is { } inside ? world.FindBuilding(new(inside)) : null;
        var from = building is not null && PlayerGround.DoorOf(building) is { } door ? door.Doorstep : npc.CurrentLocation;
        bool climbs = sun.PerKm > 0 && world.Map.Geology is not null;
        double light = PowerSun.Expected(world, sun with { PerKm = 0 }, from, hour), most = 0;
        CellCoord? best = null;
        for (int far = 0; far <= (climbs ? ClimbCells : NearCells); far += far < NearCells ? 1 : ClimbStep)
        {
            int step = far <= NearCells ? 1 : ClimbStep;
            for (int y = from.Y - far; y <= from.Y + far; y += step)
                for (int x = from.X - far; x <= from.X + far; x += Math.Abs(y - from.Y) == far ? step : 2 * far)
                {
                    var cell = new CellCoord(x, y);
                    double worth = light * PowerSun.Altitude(world, sun, cell, 0) * (1 - WalkWeight * far);
                    if (worth <= most * Gain || !world.Map.TryGetCell(cell, out _) || !Open(world, from, cell)) continue;
                    (best, most) = (cell, worth);
                }
            if (best is not null && !climbs) break;
        }
        return best;
    }

    /// <summary>Chão da rua aonde se vai a pé dali.</summary>
    private static bool Open(WorldState world, CellCoord from, CellCoord cell) => !world.IsExtraordinaryConstructCell(cell) && !BuildingGroundIndex.Covered(world, cell)
        && !HillGround.Takes(world, cell) && PlayerGround.Walkable(world, cell) && RestPlaceResolver.IsReachable(world.Map, from, cell);

    private static CellCoord? HomeOf(WorldState world, Npc npc) =>
        npc.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home ? home.Location : null;
}
