using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#281 (17c, ADR-0055): o barulho acorda, e é a mesma regra para todos (cônjuge, jogador, corpo conduzido). Cada uso de objeto declara o volume em <c>DayPlan.rhythm.noise.uses</c> (dado); ao COMEÇAR o uso (um evento, não um tick),
/// o que chega a cada dorminhoco da mesma casa é o volume menos a distância e as paredes (cômodo diferente). O limiar dele vem do estado: sono fundo no começo do sono, cansaço e a sensibilidade dele (sorteio semeado). Quem acorda
/// vira à toa (o jogador segue no comando do corpo); quem ainda está cansado volta à cama pela linha de cama de sempre. Só contas de + - * / e a raiz (exata).
/// #283: também as fontes de evento (<c>events</c>: campainha, despertador, porta, carro; <c>social</c>: a conversa) e as contínuas (<c>continuous</c>: a TV, o chuveiro), que sorteiam de novo quando o sono de quem dorme
/// muda de faixa (<c>bands</c> faixas até <c>deepHours</c>), por evento agendado na troca de faixa, nunca por tick.</summary>
internal static class Noise
{
    public const string EventDoorbell = "doorbell", EventAlarm = "alarm", EventDoor = "door", EventCar = "car";
    private const char KindUse = 'u', KindSocial = 's';

    public static void FromUse(WorldState world, TickContext ctx, Npc source, UseTarget target, long nowMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { } nz || !nz.Uses.TryGetValue(target.Use.Id, out double loud) || target.Building.Position is not { } origin) return;
        Emit(world, ctx, target.Building, target.Floor, target.Cell.X - origin.X, target.Cell.Y - origin.Y, loud, source.Id.Value, nowMs, nz, target.Use.Name);
    }

    /// <summary>#283: o uso contínuo (<c>continuous</c>: a TV, o chuveiro) segue tocando até <paramref name="untilMs"/>: agenda o próximo sorteio na troca de faixa do sono de quem dorme na casa.</summary>
    public static void Keep(WorldState world, TickContext ctx, Npc source, string useId, long startedMs, long untilMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { Bands: > 0, Continuous: { } continuous } nz || !continuous.Contains(useId) || !nz.Uses.ContainsKey(useId)) return;
        ScheduleSweep(world, ctx, source, KindUse, useId, startedMs, startedMs, untilMs, nz);
    }

    /// <summary>#283: a conversa (<c>social</c>, pelo id da interação) começou: o barulho dela sai do corpo de quem a começou; contínua (<c>continuous</c>), segue sorteando na troca de faixa até <paramref name="untilMs"/>.</summary>
    public static void FromTalk(WorldState world, TickContext ctx, Npc actor, SocialInteractionDef def, long nowMs, long untilMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { Social: { } social } nz || !social.TryGetValue(def.Id, out double loud) || Where(world, actor) is not { } at) return;
        Emit(world, ctx, at.Building, at.Floor, at.X, at.Y, loud, actor.Id.Value, nowMs, nz, def.Name, salt: "-s");
        if (nz.Bands > 0 && nz.Continuous?.Contains(def.Id) == true) ScheduleSweep(world, ctx, actor, KindSocial, def.Id, nowMs, nowMs, untilMs, nz);
    }

    /// <summary>#283: um barulho de evento (<c>events</c>: o despertador) no corpo de <paramref name="source"/>, onde ele está.</summary>
    public static void FromBody(WorldState world, TickContext ctx, Npc source, string ev, long nowMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { Events: { } events } nz || !events.TryGetValue(ev, out var e) || Where(world, source) is not { } at) return;
        Emit(world, ctx, at.Building, at.Floor, at.X, at.Y, e.Db, source.Id.Value, nowMs, nz, e.Name, salt: "-" + ev);
    }

    /// <summary>#283: um barulho de evento na porta da frente de <paramref name="home"/>: a porta que bate (<c>door</c>, na própria célula da porta) ou a campainha (<c>doorbell</c>, que toca do lado de dentro).</summary>
    public static void AtDoor(WorldState world, TickContext ctx, Building home, long sourceId, string ev, long nowMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { Events: { } events } nz || !events.TryGetValue(ev, out var e) || home.Position is not { } origin || PlayerGround.DoorOf(home) is not { } door) return;
        var cell = ev == EventDoorbell ? new CellCoord(door.Door.X + (door.Door.X - door.Doorstep.X), door.Door.Y + (door.Door.Y - door.Doorstep.Y)) : door.Door;
        Emit(world, ctx, home, 0, cell.X - origin.X, cell.Y - origin.Y, e.Db, sourceId, nowMs, nz, e.Name, salt: "-" + ev);
    }

    /// <summary>#283: um barulho de evento do lado de fora de <paramref name="home"/> (o carro na frente da casa): a parede de fora conta uma parede a mais.</summary>
    public static void Outside(WorldState world, TickContext ctx, Building home, CellCoord worldCell, long sourceId, string ev, long nowMs)
    {
        if (Rhythm.Rules(world)?.Noise is not { Events: { } events } nz || !events.TryGetValue(ev, out var e) || home.Position is not { } origin) return;
        Emit(world, ctx, home, 0, worldCell.X - origin.X, worldCell.Y - origin.Y, e.Db, sourceId, nowMs, nz, e.Name, extraWalls: 1, salt: "-" + ev);
    }

    /// <summary>Um barulho de <paramref name="loud"/> dB na célula local (<paramref name="x"/>, <paramref name="y"/>) do andar <paramref name="floor"/> do prédio, ouvido por quem dorme DENTRO dele (onde o corpo está de fato, <see cref="Npc.Interior"/>, e não a casa da pessoa),
    /// pelo índice de quem está em cada prédio: o custo é de quem está ali, não do mundo. O fundo do sono conta do começo do bloco de sono (<see cref="SleepStartMs"/>, canônico). Quem dorme em casa já começa na cama (#314, <see cref="SleepPlace"/>; #284: também o corpo conduzido no livre-arbítrio e o que anda por outra célula da casa).
    /// #283: com <paramref name="sinceMs"/> (o sorteio anterior da mesma fonte contínua) só sorteia quem mudou de faixa de sono desde então (ou dormiu depois dele); <paramref name="extraWalls"/> conta a parede de fora.</summary>
    public static void Emit(WorldState world, TickContext ctx, Building home, int floor, int x, int y, double loud, long sourceId, long nowMs, PlanNoise nz, string? what = null, long sinceMs = -1, int extraWalls = 0, string salt = "")
    {
        if (world.ObjectCatalog is not { } catalog || world.AliveNpcIndex.InsideOf(home.Id.Value) is not { } inside) return;
        List<Npc>? sleepers = null;
        foreach (var n in inside)
            if (n.Id.Value != sourceId && Asleep(n) && (sinceMs < 0 || Band(n, sinceMs, nz) != Band(n, nowMs, nz))) (sleepers ??= []).Add(n); // copia: acordar alguém mexe no índice
        if (sleepers is null) return;
        var rooms = BuildingRooms.Of(home, catalog);
        var from = new CellCoord(x, y);
        double cellM = Math.Max(0.1, world.Players.CellM);
        foreach (var n in sleepers)
        {
            var body = n.Interior!;
            double dx = body.LocalCell.X - x, dy = body.LocalCell.Y - y;
            double dist = body.Floor.Value == floor ? Math.Sqrt(dx * dx + dy * dy) : 99 + Math.Abs(body.Floor.Value - floor) * 10;
            int walls = Walls(rooms, floor, from, body.Floor.Value, body.LocalCell) + extraWalls;
            double received = loud - nz.PerMeterDb * dist * cellM - nz.WallDb * walls;
            double hoursIn = Math.Max(0, (nowMs - SleepStartMs(n)) / (double)WorldMillis.PerHour);
            double deep = Math.Max(0, 1 - hoursIn / nz.DeepHours);
            double tired = Math.Clamp((100 - (HomeLife.Value(world, n, "sleep", nowMs) ?? 100)) / 100, 0, 1);
            double sens = (world.Rng.OneShot($"noise-sens-{n.Id.Value}").NextDouble() * 2 - 1) * nz.SensitivityDb;
            double threshold = nz.ThresholdDb + nz.DeepDb * deep + nz.TiredDb * tired + sens;
            double chance = Math.Clamp((received - threshold) / nz.RangeDb, 0, 1);
            if (chance <= 0 || world.Rng.OneShot($"noise-{nowMs}-{sourceId}-{n.Id.Value}{salt}").NextDouble() >= chance) continue;
            Wake(world, ctx, n, nowMs, what, sourceId);
            SymptomCauses.Noise(world, ctx, n, received, nowMs); // #320: o estrondo que acorda assusta
        }
    }

    private static bool Asleep(Npc n) => n.IsAlive && n.CurrentAction == ActionType.Sleep && n.SleepNeed.DecayRatePerHour < 0;

    /// <summary>#283: a faixa do sono de <paramref name="n"/> no instante <paramref name="ms"/>: −1 antes de deitar, 0 (a mais funda) até <c>bands</c> (sono leve, de <c>deepHours</c> em diante).</summary>
    private static long Band(Npc n, long ms, PlanNoise nz)
    {
        long start = SleepStartMs(n);
        if (ms < start) return -1;
        return Math.Min(nz.Bands, (ms - start) / BandMs(nz));
    }

    private static long BandMs(PlanNoise nz) => Math.Max(60_000L, (long)(nz.DeepHours * WorldMillis.PerHour / Math.Max(1, nz.Bands)));

    /// <summary>#283: agenda o próximo sorteio da fonte contínua: a primeira troca de faixa de quem dorme na casa agora, ou uma faixa adiante (quem deitar depois entra no próximo); nada depois do fim do uso.</summary>
    private static void ScheduleSweep(WorldState world, TickContext ctx, Npc source, char kind, string id, long startedMs, long nowMs, long untilMs, PlanNoise nz)
    {
        if (Where(world, source) is not { } at) return;
        long bandMs = BandMs(nz), next = nowMs + bandMs;
        if (world.AliveNpcIndex.InsideOf(at.Building.Id.Value) is { } inside)
            foreach (var n in inside)
            {
                if (n.Id.Value == source.Id.Value || !Asleep(n)) continue;
                long start = SleepStartMs(n), k = (nowMs - start) / bandMs + 1;
                if (k <= nz.Bands) next = Math.Min(next, start + k * bandMs);
            }

        if (next >= untilMs) return;
        ctx.ScheduleEventAtMs(next, BodyTaskSystem.SystemName, $"{source.Id.Value}|{startedMs}|n|{nowMs}|{kind}{id}");
    }

    /// <summary>#283: o evento da fonte contínua (<see cref="BodyTaskSystem"/>): se a mesma TV (o mesmo uso, começado no mesmo instante) ainda toca, sorteia quem mudou de faixa desde <paramref name="sinceMs"/> e agenda o próximo.</summary>
    public static void Sweep(WorldState world, TickContext ctx, Npc source, long startedMs, long sinceMs, string key)
    {
        if (key.Length < 2 || Rhythm.Rules(world)?.Noise is not { Bands: > 0 } nz) return;
        long now = world.CurrentDate.TotalMilliseconds;
        string id = key[1..];
        if (source.BodyTask is not { Doing: true } task || task.StartedAtMs != startedMs || task.Use != id || now >= task.UntilMs) return;
        if (key[0] == KindUse)
        {
            if (task.Action != ObjectUsage.Action || !nz.Uses.TryGetValue(id, out double loud) || ObjectUsage.Resolve(world, task.Building, task.Piece, id) is not { IsSuccess: true } resolved
                || resolved.Value!.Building.Position is not { } origin) return;
            var target = resolved.Value;
            Emit(world, ctx, target.Building, target.Floor, target.Cell.X - origin.X, target.Cell.Y - origin.Y, loud, source.Id.Value, now, nz, target.Use.Name, sinceMs, salt: "-b");
        }
        else if (key[0] == KindSocial)
        {
            if (task.Action != SocialInteractions.Action || nz.Social?.TryGetValue(id, out double loud) != true || Where(world, source) is not { } at) return;
            Emit(world, ctx, at.Building, at.Floor, at.X, at.Y, loud, source.Id.Value, now, nz, SocialInteractions.CatalogOf(world)?.Find(id)?.Name, sinceMs, salt: "-b");
        }
        else return;

        if (source.BodyTask is { } still && still.StartedAtMs == startedMs) ScheduleSweep(world, ctx, source, key[0], id, startedMs, now, still.UntilMs, nz);
    }

    /// <summary>Onde o corpo está, para o barulho que sai dele: o prédio e a célula local do <see cref="Npc.Interior"/>; sem ele (o térreo do corpo conduzido), o prédio que cobre a célula. Nulo na rua.</summary>
    private static (Building Building, int Floor, int X, int Y)? Where(WorldState world, Npc npc)
    {
        if (npc.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: not null } building) return (building, inside.Floor.Value, inside.LocalCell.X, inside.LocalCell.Y);
        var cell = PlayerGround.PoseOf(world, npc);
        return PlayerGround.At(world, cell) is { } spot ? (spot.Building, 0, cell.X - spot.Origin.X, cell.Y - spot.Origin.Y) : null;
    }

    /// <summary>#284: o começo do bloco de sono de quem dorme: o deitar (a âncora do sono, escrita quando a taxa vira para recuperar). A ação Sleep que termina a duração e recomeça no meio da noite reinicia
    /// <see cref="Npc.ActionStartedAtMs"/>, mas não o sono: o fundo dele não volta. Quem não recupera dormindo (o mundo grande), o começo da ação, como antes.</summary>
    internal static long SleepStartMs(Npc npc) =>
        npc.SleepRecoverPerHour > 0 && npc.SleepNeed.DecayRatePerHour < 0 && npc.SleepNeed.MsOfLastEvent < npc.ActionStartedAtMs ? npc.SleepNeed.MsOfLastEvent : npc.ActionStartedAtMs;

    /// <summary>Quantas paredes (mudanças de cômodo) a linha reta entre as duas células cruza: 0 no mesmo cômodo. Andares diferentes contam o andar. Células fora de qualquer cômodo (a parede em si) não contam; #284: a fonte
    /// numa célula de parede (fora de cômodo) está no primeiro cômodo em que a linha entra, sem parede a mais.</summary>
    internal static int Walls(CachedRooms rooms, int floorA, CellCoord a, int floorB, CellCoord b)
    {
        if (floorA != floorB) return 1 + Math.Abs(floorA - floorB);
        var current = rooms.RoomAt(floorA, a);
        int n = 0, cx = a.X, cy = a.Y, dx = Math.Abs(b.X - a.X), dy = Math.Abs(b.Y - a.Y), sx = a.X < b.X ? 1 : -1, sy = a.Y < b.Y ? 1 : -1, err = dx - dy;
        while (cx != b.X || cy != b.Y)
        {
            int e2 = 2 * err;
            if (e2 > -dy) { err -= dy; cx += sx; }
            if (e2 < dx) { err += dx; cy += sy; }
            if (rooms.RoomAt(floorA, new CellCoord(cx, cy)) is { } room && !ReferenceEquals(room, current)) { if (current is not null) n++; current = room; }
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
