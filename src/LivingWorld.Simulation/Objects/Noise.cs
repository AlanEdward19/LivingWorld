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
        Emit(world, ctx, target.Building, target.Floor, target.Cell.X - origin.X, target.Cell.Y - origin.Y, loud, source.Id.Value, nowMs, nz, target.Use.Name);
    }

    /// <summary>Um barulho de <paramref name="loud"/> dB na célula local (<paramref name="x"/>, <paramref name="y"/>) do andar <paramref name="floor"/> do prédio, ouvido por quem dorme DENTRO dele (onde o corpo está de fato, <see cref="Npc.Interior"/>, e não a casa da pessoa),
    /// pelo índice de quem está em cada prédio: o custo é de quem está ali, não do mundo. O fundo do sono conta do começo dele (<see cref="Npc.ActionStartedAtMs"/>, canônico). Quem ainda não foi posto na cama (a passada de ocupação é de hora em hora) não ouve: é o começo do sono, o mais fundo.</summary>
    public static void Emit(WorldState world, TickContext ctx, Building home, int floor, int x, int y, double loud, long sourceId, long nowMs, PlanNoise nz, string? what = null)
    {
        if (world.ObjectCatalog is not { } catalog || world.AliveNpcIndex.InsideOf(home.Id.Value) is not { } inside) return;
        List<Npc>? sleepers = null;
        foreach (var n in inside)
            if (n.Id.Value != sourceId && n.IsAlive && n.CurrentAction == ActionType.Sleep && n.SleepNeed.DecayRatePerHour < 0) (sleepers ??= []).Add(n); // copia: acordar alguém mexe no índice
        if (sleepers is null) return;
        var rooms = BuildingRooms.Of(home, catalog);
        var from = new CellCoord(x, y);
        double cellM = Math.Max(0.1, world.Players.CellM);
        foreach (var n in sleepers)
        {
            var body = n.Interior!;
            double dx = body.LocalCell.X - x, dy = body.LocalCell.Y - y;
            double dist = body.Floor.Value == floor ? Math.Sqrt(dx * dx + dy * dy) : 99 + Math.Abs(body.Floor.Value - floor) * 10;
            int walls = Walls(rooms, floor, from, body.Floor.Value, body.LocalCell);
            double received = loud - nz.PerMeterDb * dist * cellM - nz.WallDb * walls;
            double hoursIn = Math.Max(0, (nowMs - n.ActionStartedAtMs) / (double)WorldMillis.PerHour);
            double deep = Math.Max(0, 1 - hoursIn / nz.DeepHours);
            double tired = Math.Clamp((100 - (HomeLife.Value(world, n, "sleep", nowMs) ?? 100)) / 100, 0, 1);
            double sens = (world.Rng.OneShot($"noise-sens-{n.Id.Value}").NextDouble() * 2 - 1) * nz.SensitivityDb;
            double threshold = nz.ThresholdDb + nz.DeepDb * deep + nz.TiredDb * tired + sens;
            double chance = Math.Clamp((received - threshold) / nz.RangeDb, 0, 1);
            if (chance <= 0 || world.Rng.OneShot($"noise-{nowMs}-{sourceId}-{n.Id.Value}").NextDouble() >= chance) continue;
            Wake(world, ctx, n, nowMs, what, sourceId);
        }
    }

    /// <summary>Quantas paredes (mudanças de cômodo) a linha reta entre as duas células cruza: 0 no mesmo cômodo. Andares diferentes contam o andar. Células fora de qualquer cômodo (a parede em si) não contam.</summary>
    private static int Walls(CachedRooms rooms, int floorA, CellCoord a, int floorB, CellCoord b)
    {
        if (floorA != floorB) return 1 + Math.Abs(floorA - floorB);
        var current = rooms.RoomAt(floorA, a);
        int n = 0, cx = a.X, cy = a.Y, dx = Math.Abs(b.X - a.X), dy = Math.Abs(b.Y - a.Y), sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1, err = dx - dy;
        while (cx != b.X || cy != b.Y)
        {
            int e2 = 2 * err;
            if (e2 > -dy) { err -= dy; cx += sx; }
            if (e2 < dx) { err += dx; cy += sy; }
            if (rooms.RoomAt(floorA, new CellCoord(cx, cy)) is { } room && !ReferenceEquals(room, current)) { n++; current = room; }
        }

        return n;
    }

    private static void Wake(WorldState world, TickContext ctx, Npc npc, long nowMs, string? what, long sourceId)
    {
        ObjectUsage.Stop(world, ctx, npc);
        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        if (npc.ControllerId is not null && npc.ControlledAction == ActionType.Sleep) npc.SetControlledAction(ActionType.Idle); // o corpo acorda; o que fazer depois é de quem conduz
        world.CareersLedger().RhythmFor(npc.Id.Value).InterruptedMs = nowMs; // o sono interrompido: quem ainda está cansado volta à cama (`RestedWake.StaysInBed`)
        world.CareersChanged();
        LivingWorld.Simulation.Players.PlayerCommands.WakeNow(world, npc);
        if (npc.ControllerId is not null && what is not null) HomePlan.Note(world, npc, nowMs, HomePlan.SaidNoise(world, npc, what, world.FindNpc(new NpcId(sourceId))?.GivenName)); // o jogador sabe o que acordou o corpo dele
    }
}
