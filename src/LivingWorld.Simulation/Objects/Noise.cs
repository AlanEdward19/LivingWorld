using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#281 (17c, ADR-0055): o barulho acorda, e é a mesma regra para todos (cônjuge, jogador, corpo conduzido). Cada uso de objeto declara o volume em <c>DayPlan.rhythm.noise.uses</c> (dado); ao COMEÇAR o uso (um evento, não um tick),
/// o que chega a cada dorminhoco da mesma casa é o volume menos a distância e as paredes (cômodo diferente). O limiar dele vem do estado: sono fundo no começo do sono, cansaço e a sensibilidade dele (sorteio semeado). Quem acorda
/// vira à toa (o jogador segue no comando do corpo); quem ainda está cansado volta à cama pela linha de cama de sempre. Só contas de + - * / e a raiz (exata).</summary>
internal static class Noise
{
    public static void FromUse(WorldState world, TickContext ctx, Npc source, UseTarget target, long nowMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { } nz || !nz.Uses.TryGetValue(target.Use.Id, out double loud) || target.Building.Position is not { } origin) return;
        Emit(world, ctx, target.Building, target.Floor, target.Cell.X - origin.X, target.Cell.Y - origin.Y, loud, source.Id.Value, nowMs, nz);
    }

    /// <summary>Um barulho de <paramref name="loud"/> dB na célula local (<paramref name="x"/>, <paramref name="y"/>) do andar <paramref name="floor"/> da casa.</summary>
    public static void Emit(WorldState world, TickContext ctx, Building home, int floor, int x, int y, double loud, long sourceId, long nowMs, PlanNoise nz)
    {
        if (world.ObjectCatalog is not { } catalog) return;
        List<Npc>? sleepers = null;
        foreach (var n in world.Npcs)
            if (n.IsAlive && n.Id.Value != sourceId && n.CurrentAction == ActionType.Sleep && n.SleepNeed.DecayRatePerHour < 0 && n.Household is { } h && HomeLife.HomeOf(world, n) is { } b && b.Id == home.Id && h.Value >= 0)
                (sleepers ??= []).Add(n);
        if (sleepers is null) return;
        var rooms = BuildingRooms.Of(home, catalog);
        var here = rooms.RoomAt(floor, new CellCoord(x, y));
        var pieces = HomeFurniture.Of(home, catalog);
        double cellM = Math.Max(0.1, world.Players.CellM);
        foreach (var n in sleepers)
        {
            // a cama mais perto do barulho (a casa do dado tem uma cama por casal): o dorminhoco está nela
            double best = double.MaxValue; object? bedRoom = null; bool found = false;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Spot is not { } spot || catalog.Find(pieces[i].Id) is not { Uses: { } uses } || !uses.Any(u => u.Action == (int)ActionType.Sleep)) continue;
                double dx = spot.Cell.X - x, dy = spot.Cell.Y - y, d = spot.Floor == floor ? Math.Sqrt(dx * dx + dy * dy) : 99 + Math.Abs(spot.Floor - floor) * 10;
                if (d >= best) continue;
                best = d; found = true; bedRoom = rooms.RoomAt(spot.Floor, spot.Cell);
            }

            if (!found) continue;
            double received = loud - nz.PerMeterDb * best * cellM - (ReferenceEquals(bedRoom, here) ? 0 : nz.WallDb);
            double hoursIn = Math.Max(0, (nowMs - n.SleepNeed.MsOfLastEvent) / (double)WorldMillis.PerHour);
            double deep = Math.Max(0, 1 - hoursIn / nz.DeepHours);
            double tired = Math.Clamp((100 - (HomeLife.Value(world, n, "sleep", nowMs) ?? 100)) / 100, 0, 1);
            double sens = (world.Rng.OneShot($"noise-sens-{n.Id.Value}").NextDouble() * 2 - 1) * nz.SensitivityDb;
            double threshold = nz.ThresholdDb + nz.DeepDb * deep + nz.TiredDb * tired + sens;
            double chance = Math.Clamp((received - threshold) / nz.RangeDb, 0, 1);
            if (chance <= 0 || world.Rng.OneShot($"noise-{nowMs}-{sourceId}-{n.Id.Value}").NextDouble() >= chance) continue;
            Wake(world, ctx, n, nowMs);
        }
    }

    private static void Wake(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        ObjectUsage.Stop(world, ctx, npc);
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        if (npc.ControllerId is not null && npc.ControlledAction == ActionType.Sleep) npc.SetControlledAction(ActionType.Idle); // o corpo acorda; o que fazer depois é de quem conduz
        LivingWorld.Simulation.Players.PlayerCommands.WakeNow(world, npc);
    }
}
