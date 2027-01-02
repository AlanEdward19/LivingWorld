using System.Globalization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>Um ponto do mundo: células (fracionárias) no plano e metros de altura.</summary>
internal readonly record struct ShotPoint(double X, double Y, double H);

/// <summary>O uso de que o disparo saiu: o poder e o instante (ms de mundo). <c>Goes</c> (#1452): é o mesmo uso que segue saindo, não um novo.</summary>
internal readonly record struct ShotUse(string PowerId, long StartMs, bool Goes = false);

/// <summary>ADR-0073: projétil, feixe e explosão no tempo do mundo. Usado o poder, o preparo (<c>Cast.WindupMs</c>) corre, o disparo mira onde o
/// alvo está quando sai, e o impacto acontece quando chega: quem saiu do caminho não é atingido. Prédio mais alto que a linha barra e
/// sofre o dano. O que falta acontecer é evento em ms; sem passo fino (mundo por hora) resolve na hora.</summary>
public static class PowerShots
{
    private const double MuzzleM = 1.2; // a altura do peito, de quem dispara e de quem é mirado
    private const double BodyM = 0.9; // a que distância do ponto de impacto um corpo é atingido
    private const double MaxPitchDeg = 85; // a prumo a célula não daria a direção
    private const double PathM = 0.5; // a que distância da linha um corpo está no caminho do projétil
    private const double SamePointM = 0.1; // até aqui dois pontos da linha são o mesmo (o evento guarda milésimos de célula)
    private static readonly ShotMechanic[] Kinds = [new ProjectileMechanic(), new BeamMechanic(), new BurstMechanic()];

    internal static bool TryRead(string token, out PowerShot shot)
    {
        foreach (var kind in Kinds)
            if (kind.Shot.TryParse(token, out shot)) return true;
        shot = default;
        return false;
    }

    /// <summary>Por que o disparo não sai agora, ou nulo. Só lê.</summary>
    internal static string? Refusal(WorldState world, Npc npc, Npc target, CellCoord? cell, PowerShot shot)
    {
        if (PowerCombat.IsHeld(world, npc) && shot.Kind == PowerShotKind.Projectile) return "npcId: quem está preso não arremessa";
        if (Aim(world, npc, target, cell, shot) is not { } aim) return shot.Kind == PowerShotKind.Burst ? null : "npcId, x, y: diga em quem ou onde";
        double meters = Meters(world, Muzzle(world, npc), aim);
        if (npc.Harms is not null && meters > shot.RangeM * npc.Left(BodyHarm.Sight) / 100) return "npcId, x, y: longe demais para a vista que resta"; // #1158
        return meters <= shot.RangeM ? null
            : string.Create(CultureInfo.InvariantCulture, $"npcId, x, y: longe demais (a {meters:0.0} m; alcança {shot.RangeM:0.0} m)");
    }

    /// <summary>Quando e onde o disparo mais lento do poder bate se nada mudar, para o uso visível; nulo se ele não dispara nada.</summary>
    internal static PowerStrike? Expected(WorldState world, PowerDescriptor power, NpcId carrier, NpcId target, CellCoord? cell, double? pitch = null)
    {
        PowerStrike? last = null;
        if (world.FindNpc(carrier) is not { } npc || world.FindNpc(target) is not { } other) return null;
        long release = world.CurrentDate.TotalMilliseconds + (world.FineTime ? PowerHolds.WindupMs(world, carrier, power) : 0);
        foreach (string effect in power.Effects)
        {
            if (!TryRead(effect, out var shot)) continue;
            shot = shot with { PitchDeg = pitch };
            var from = Muzzle(world, npc);
            var aim = Aim(world, npc, other, cell, shot);
            if (aim is null && shot.Kind != PowerShotKind.Burst) continue;
            var at = FirstStop(world, npc, shot, from, Reach(world, from, aim ?? from, shot));
            long hit = release + (world.FineTime ? FlightMs(world, shot, from, at) : 0);
            if (last is null || hit > last.HitMs) last = StrikeOf(release, hit, at);
        }
        return last;
    }

    internal static PowerStrike StrikeOf(long releaseMs, long hitMs, ShotPoint at) => new(releaseMs, hitMs, Milli(at.X), Milli(at.Y), Milli(at.H));

    private static long Milli(double value) => (long)Math.Round(value * 1000);

    /// <summary>Até onde a linha vai agora: a parede, o fim dela ou, no projétil, o primeiro corpo.</summary>
    private static ShotPoint FirstStop(WorldState world, Npc npc, PowerShot shot, ShotPoint from, ShotPoint to)
    {
        var stop = Trace(world, from, to).Stop;
        return shot.Kind == PowerShotKind.Projectile ? InTheWay(world, npc, from, stop)?.At ?? stop : stop;
    }

    /// <summary>O poder foi usado: sai já ou depois do preparo.</summary>
    internal static void Begin(WorldState world, TickContext ctx, Npc npc, Npc target, ExtraordinaryInvocation use, string token, PowerShot shot)
    {
        if (shot.Damage <= 0) return; // a tentativa falhou: pagou e não saiu nada
        shot = shot with { Damage = (int)Math.Round(shot.Damage * Inheritance.PowerGeneticsMechanic.Intensity(world, npc, use.PowerId)) };
        PowerCombat.NoteAttack(world, npc, target, world.CurrentDate.TotalMilliseconds); // começa quem mira primeiro, não quem acerta primeiro
        long windup = PowerEffects.Find(world, use.PowerId) is { } power ? PowerHolds.WindupMs(world, npc.Id, power) : 0;
        long now = world.CurrentDate.TotalMilliseconds, due = now + windup;
        if (windup <= 0 || !world.FineTime)
        {
            Release(world, ctx, npc, target.Id.Value, use.TargetCell, token, shot, new ShotUse(use.PowerId, now));
            return;
        }
        ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, string.Create(CultureInfo.InvariantCulture,
            $"aim|{npc.Id.Value}|{due}|{token}|{shot.Damage}|{target.Id.Value}|{use.TargetCell?.X}|{use.TargetCell?.Y}|{use.PowerId}|{now}")
            + (shot.PitchDeg is { } up ? string.Create(CultureInfo.InvariantCulture, $"|{Milli(up)}") : ""));
    }

    /// <summary>Acabou o preparo: quem dormiu no meio, ou foi preso com o braço que arremessa, perdeu o disparo.</summary>
    internal static void OnAim(WorldState world, TickContext ctx, Npc npc, string[] parts)
    {
        if (parts.Length is not (10 or 11) || !long.TryParse(parts[9], out long began) || !TryRead(parts[3], out var shot) || !int.TryParse(parts[4], out int damage) || !long.TryParse(parts[5], out long target)) return;
        var use = new ShotUse(parts[8], began);
        if (npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep || shot.Kind == PowerShotKind.Projectile && PowerCombat.IsHeld(world, npc))
        {
            PowerCasts.Aimed(world, npc.Id, use, null);
            return;
        }
        CellCoord? cell = int.TryParse(parts[6], out int x) && int.TryParse(parts[7], out int y) ? new CellCoord(x, y) : null;
        Release(world, ctx, npc, target, cell, parts[3], shot with { Damage = damage, PitchDeg = parts.Length == 11 && long.TryParse(parts[10], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long up) ? up / 1000.0 : null }, use);
    }

    /// <summary>#1452: o disparo que não parou de sair: sem preparo, na mira de agora.</summary>
    internal static void Stream(WorldState world, TickContext ctx, Npc npc, Npc target, CellCoord? cell, string token, PowerShot shot, ShotUse use) =>
        Release(world, ctx, npc, target.Id.Value, cell, token, shot, use with { Goes = true });

    /// <summary>Sai agora: mira onde o alvo está.</summary>
    private static void Release(WorldState world, TickContext ctx, Npc npc, long targetId, CellCoord? cell, string token, PowerShot shot, ShotUse use)
    {
        PowerElements.Heat(world, npc, shot, shot.Damage); // #1426: o próprio calor derrete o gelo que o prende
        var from = Muzzle(world, npc);
        var target = world.FindNpc(new NpcId(targetId));
        if (target is not { IsAlive: true })
        {
            if (cell is null) // o alvo morreu no preparo: o disparo se perde
            {
                PowerCasts.Aimed(world, npc.Id, use, null);
                return;
            }
            target = npc;
        }
        var aim = Aim(world, npc, target, cell, shot);
        if (aim is null && shot.Kind != PowerShotKind.Burst) return;
        Fly(world, ctx, npc, targetId, token, shot, from, Reach(world, from, aim ?? from, shot), use);
    }

    /// <summary>Segue até onde pode bater: o fim da linha ou, no projétil, o primeiro corpo que está nela agora. Avisa quem sente o perigo e marca a
    /// chegada.</summary>
    private static void Fly(WorldState world, TickContext ctx, Npc npc, long targetId, string token, PowerShot shot, ShotPoint from, ShotPoint to, ShotUse use)
    {
        var check = FirstStop(world, npc, shot, from, to);
        long now = world.CurrentDate.TotalMilliseconds, flight = world.FineTime ? FlightMs(world, shot, from, check) : 0;
        foreach (var body in Exposed(world, npc, shot, from, check))
        {
            PowerCombat.NoteAttack(world, npc, body, now, use.StartMs);
            PowerCombat.Alert(world, body, npc, now + flight);
        }
        PowerCasts.Aimed(world, npc.Id, use, (now + flight, check));
        if (flight <= 0)
        {
            Arrive(world, ctx, npc, targetId, token, shot, from, check, to, use);
            return;
        }
        long due = now + flight;
        static string Point(ShotPoint p) => string.Create(CultureInfo.InvariantCulture, $"{Milli(p.X)}|{Milli(p.Y)}|{Milli(p.H)}");
        ctx.ScheduleEventAtMs(due, PowerRealtimeSystem.SystemName, string.Create(CultureInfo.InvariantCulture,
            $"hit|{npc.Id.Value}|{due}|{token}|{shot.Damage}|{targetId}|{Point(from)}|{Point(check)}|{Point(to)}|{use.PowerId}|{use.StartMs}"));
    }

    internal static void OnHit(WorldState world, TickContext ctx, Npc npc, string[] parts)
    {
        if (parts.Length != 17 || !long.TryParse(parts[16], out long began) || !TryRead(parts[3], out var shot) || !int.TryParse(parts[4], out int damage) || !long.TryParse(parts[5], out long target)) return;
        var at = new double[9];
        for (int i = 0; i < at.Length; i++)
        {
            if (!long.TryParse(parts[6 + i], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long milli)) return;
            at[i] = milli / 1000.0;
        }
        Arrive(world, ctx, npc, target, parts[3], shot with { Damage = damage }, new ShotPoint(at[0], at[1], at[2]), new ShotPoint(at[3], at[4], at[5]),
            new ShotPoint(at[6], at[7], at[8]), new ShotUse(parts[15], began));
    }

    /// <summary>Chegou aonde alguém estava: se há alguém ali, o projétil para nele; se saiu do caminho, segue. No fim da linha, o prédio que a barra
    /// sofre, ou quem está ali agora.</summary>
    private static void Arrive(WorldState world, TickContext ctx, Npc npc, long targetId, string token, PowerShot shot, ShotPoint from, ShotPoint check, ShotPoint to,
        ShotUse use)
    {
        var (stop, wall) = Trace(world, from, to);
        if (shot.Kind == PowerShotKind.Projectile && Meters(world, check, stop) > SamePointM)
        {
            if (Exposed(world, npc, shot, from, check).Count == 0) Fly(world, ctx, npc, targetId, token, shot, check, to, use);
            else Impact(world, ctx, npc, targetId, shot, from, check, null, use);
        }
        else Impact(world, ctx, npc, targetId, shot, from, stop, wall, use);
    }

    private static void Impact(WorldState world, TickContext ctx, Npc npc, long targetId, PowerShot shot, ShotPoint from, ShotPoint stop, Building? wall, ShotUse use)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var bodies = Struck(world, npc, targetId, shot, from, stop);
        bool burst = shot.Kind == PowerShotKind.Burst;
        List<long>? dodged = null;
        foreach (var body in bodies)
        {
            int harm = PowerCombat.Hit(world, ctx, npc, body, shot.Type, shot.Damage * Falloff(world, shot, stop, body), now, sinceMs: use.StartMs, powerId: use.PowerId,
                impact: burst ? null : Impacts.Shot, from: (from.X, from.Y), goes: use.Goes);
            PowerElements.Body(world, ctx, npc, body, shot, harm, use.PowerId); // #1369
            if (burst && body.Combat is { LastIncoming: CombatOutcome.Dodged } c && c.LastIncomingAtMs == now) (dodged ??= []).Add(body.Id.Value);
        }
        if (burst) Impacts.Burst(world, ctx, npc, stop, shot.RadiusM, shot.Damage, dodged ?? []); // #1191: empurra também quem o dano não alcança
        if (targetId != npc.Id.Value && bodies.TrueForAll(b => b.Id.Value != targetId) && world.FindNpc(new NpcId(targetId)) is { IsAlive: true } missed)
            PlayerCombat.NoteIncoming(missed, CombatOutcome.Missed, 0, npc.Id.Value, now);
        PowerElements.Ground(world, ctx, shot, stop, wall is null); // #1369
        if (shot.Kind == PowerShotKind.Burst) StructureDamage.Blast(world, ctx, npc, stop, shot);
        else if (wall is not null && (shot.Kind == PowerShotKind.Beam || bodies.Count == 0)) StructureDamage.Strike(world, ctx, npc, wall, shot.Damage, shot.Type);
        else if (wall is null && bodies.Count == 0 && stop.H <= StructureDamage.GroundM)
            LivingWorld.Simulation.Fire.Fires.Spark(world, ctx, npc, shot.Type, shot.Damage, new CellCoord((int)Math.Floor(stop.X), (int)Math.Floor(stop.Y)), null); // #210
    }

    /// <summary>Quem o impacto ali atinge: o projétil para num corpo só (o mirado, se está ali; senão o mais perto).</summary>
    private static List<Npc> Struck(WorldState world, Npc npc, long targetId, PowerShot shot, ShotPoint from, ShotPoint stop)
    {
        var bodies = Exposed(world, npc, shot, from, stop);
        return shot.Kind == PowerShotKind.Projectile && bodies.Count > 1 ? [bodies.Find(b => b.Id.Value == targetId) ?? bodies[0]] : bodies;
    }

    /// <summary>Em quem o disparo pegaria se saísse e chegasse agora. Só lê: a vontade de quem é conduzido e a escolha do NPC olham isto.</summary>
    internal static List<Npc> WouldStrike(WorldState world, Npc npc, Npc target, CellCoord? cell, PowerShot shot)
    {
        var from = Muzzle(world, npc);
        var aim = Aim(world, npc, target, cell, shot);
        if (aim is null && shot.Kind != PowerShotKind.Burst) return [];
        return Struck(world, npc, target.Id.Value, shot, from, FirstStop(world, npc, shot, from, Reach(world, from, aim ?? from, shot)));
    }

    /// <summary>Nada de pé entre os dois: nem prédio, parede, porta fechada ou laje, nem construção de um poder.</summary>
    internal static bool InSight(WorldState world, Npc a, Npc b) => Clear(world, Muzzle(world, a), Muzzle(world, b));

    /// <summary>#1053: o chão desta célula do andar em que ele está, sem parede, porta fechada nem laje no meio.</summary>
    internal static bool SeesFloor(WorldState world, Npc npc, CellCoord cell) =>
        Muzzle(world, npc) is var from && Clear(world, from, new ShotPoint(cell.X + 0.5, cell.Y + 0.5, PowerIndoors.StoreyM(world, npc, cell) + MuzzleM));

    internal static bool Clear(WorldState world, ShotPoint from, ShotPoint to) => Trace(world, from, to).Stop == to; // a construção de um poder barra sem ser prédio

    // --- geometria ---

    internal static ShotPoint Muzzle(WorldState world, Npc npc)
    {
        var (x, y) = PlayerCombat.Where(world, npc);
        return new ShotPoint(x, y, PowerMobility.HeightM(world, npc) + PowerIndoors.StoreyM(npc) + MuzzleM);
    }

    /// <summary>Onde mira: a pessoa, senão a célula; nulo sem nenhuma das duas. #1361: o feixe com inclinação sobe ou desce do peito de quem
    /// dispara até a célula, em vez de apontar para o chão dela.</summary>
    private static ShotPoint? Aim(WorldState world, Npc npc, Npc target, CellCoord? cell, PowerShot shot)
    {
        if (target.Id != npc.Id) return Muzzle(world, target);
        if (cell is not { } at) return null;
        double x = at.X + 0.5, y = at.Y + 0.5;
        if (shot.Kind == PowerShotKind.Beam && shot.PitchDeg is { } pitch && double.IsFinite(pitch)) return Pitched(world, npc, x, y, pitch, shot.RangeM);
        return new ShotPoint(x, y, PowerIndoors.StoreyM(world, npc, at) + (shot.Kind == PowerShotKind.Beam ? 0 : MuzzleM)); // #1369: o feixe apontado para o chão para nele
    }

    /// <summary>O ponto sobre a célula na inclinação dita. A célula ao alcance nunca vira "longe demais" por estar alta: o ponto recua na própria linha.</summary>
    private static ShotPoint Pitched(WorldState world, Npc npc, double x, double y, double pitchDeg, double rangeM)
    {
        var from = Muzzle(world, npc);
        double flat = Meters(world, from, new ShotPoint(x, y, from.H));
        double turns = Math.Clamp(pitchDeg, -MaxPitchDeg, MaxPitchDeg) / 360;
        var aim = new ShotPoint(x, y, from.H + flat * DeterministicMath.SinTurns(turns) / DeterministicMath.CosTurns(turns));
        double meters = Meters(world, from, aim);
        return flat <= rangeM && meters > rangeM ? Lerp(from, aim, rangeM * 0.999 / meters) : aim;
    }

    /// <summary>Distância em metros entre dois pontos.</summary>
    internal static double Meters(WorldState world, ShotPoint a, ShotPoint b)
    {
        double dx = (a.X - b.X) * world.Players.CellM, dy = (a.Y - b.Y) * world.Players.CellM, dh = a.H - b.H;
        return Math.Sqrt(dx * dx + dy * dy + dh * dh);
    }

    private static long FlightMs(WorldState world, PowerShot shot, ShotPoint from, ShotPoint to) =>
        shot.Mps <= 0 ? 0 : (long)Math.Round(Meters(world, from, to) / shot.Mps * 1000);

    internal static ShotPoint Lerp(ShotPoint a, ShotPoint b, double t) => new(a.X + (b.X - a.X) * t, a.Y + (b.Y - a.Y) * t, a.H + (b.H - a.H) * t);

    /// <summary>Até onde vai: o feixe segue pelo alcance todo (até o chão); o resto para na mira, ou no alcance se o alvo se afastou.</summary>
    private static ShotPoint Reach(WorldState world, ShotPoint from, ShotPoint aim, PowerShot shot)
    {
        double meters = Meters(world, from, aim);
        if (meters <= 0) return aim;
        double t = shot.Kind == PowerShotKind.Beam ? shot.RangeM / meters : Math.Min(1, shot.RangeM / meters);
        if (shot.Kind == PowerShotKind.Beam && aim.H < from.H) t = Math.Min(t, Math.Max(1, from.H / (from.H - aim.H)));
        return Lerp(from, aim, t);
    }

    /// <summary>Segue a linha a cada quarto de célula: para na primeira parede mais alta que ela; de dentro de um prédio, na parede de fora dele, na de um
    /// cômodo, na porta fechada ou na laje (<see cref="PowerIndoors"/>).</summary>
    internal static (ShotPoint Stop, Building? Wall) Trace(WorldState world, ShotPoint from, ShotPoint to)
    {
        var inside = Covering(world, from);
        var rooms = inside is null ? null : BuildingRooms.Of(inside, world.ObjectCatalog);
        double cells = Math.Sqrt((to.X - from.X) * (to.X - from.X) + (to.Y - from.Y) * (to.Y - from.Y));
        int steps = Math.Max(1, (int)Math.Ceiling(cells * 4));
        var clear = from;
        for (int i = 1; i <= steps; i++)
        {
            var at = Lerp(from, to, i / (double)steps);
            var cell = Cell(at);
            if (!world.Map.TryGetCell(cell, out _)) return (clear, null);
            if (inside is not null)
            {
                if (Covering(world, at)?.Id != inside.Id || PowerIndoors.Stops(world, inside, rooms!, clear, at)) return (clear, inside);
            }
            else if (PowerMobility.ObstacleM(world, cell) >= at.H) return (clear, Covering(world, at));
            clear = at;
        }
        return (to, null);
    }

    private static CellCoord Cell(ShotPoint at) => new((int)Math.Floor(at.X), (int)Math.Floor(at.Y));

    private static Building? Covering(WorldState world, ShotPoint at) =>
        BuildingGroundIndex.Covering(world, Cell(at)) is { } building && PowerMobility.HeightM(building) >= at.H ? building : null;

    /// <summary>Quem está no caminho agora, do mais perto da origem ao mais longe (empate: menor id): em volta do ponto, ou na linha do feixe.</summary>
    private static List<Npc> Exposed(WorldState world, Npc shooter, PowerShot shot, ShotPoint from, ShotPoint to)
    {
        double radius = shot.Kind == PowerShotKind.Burst ? shot.RadiusM : BodyM;
        var found = new List<(double Meters, Npc Npc)>();
        foreach (var body in world.AliveNpcIndex.Alive)
        {
            if (body.Id == shooter.Id) continue;
            var at = Muzzle(world, body);
            var near = shot.Kind == PowerShotKind.Beam ? Closest(world, from, to, at) : to;
            if (Meters(world, near, at) > radius || !Clear(world, near, at)) continue; // a parede abriga: do estouro e do disparo que bate do outro lado dela
            found.Add((Meters(world, from, at), body));
        }
        return found.OrderBy(f => f.Meters).ThenBy(f => f.Npc.Id.Value).Select(f => f.Npc).ToList();
    }

    /// <summary>O primeiro corpo na linha do projétil, da saída (sem contar quem está colado nela) até o fim, e o ponto da linha em que ele está.</summary>
    private static (Npc Npc, ShotPoint At)? InTheWay(WorldState world, Npc shooter, ShotPoint from, ShotPoint to)
    {
        (Npc, ShotPoint)? first = null;
        double nearest = Meters(world, from, to) - SamePointM;
        foreach (var body in world.AliveNpcIndex.Alive)
        {
            if (body.Id == shooter.Id) continue;
            var at = Muzzle(world, body);
            var on = Closest(world, from, to, at);
            double along = Meters(world, from, on);
            if (along < BodyM || along >= nearest || Meters(world, on, at) > PathM || !Clear(world, on, at)) continue;
            (first, nearest) = ((body, on), along);
        }
        return first;
    }

    private static ShotPoint Closest(WorldState world, ShotPoint a, ShotPoint b, ShotPoint p)
    {
        double k = world.Players.CellM * world.Players.CellM;
        double length = k * ((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)) + (b.H - a.H) * (b.H - a.H);
        if (length <= 0) return a;
        double along = k * ((p.X - a.X) * (b.X - a.X) + (p.Y - a.Y) * (b.Y - a.Y)) + (p.H - a.H) * (b.H - a.H);
        return Lerp(a, b, Math.Clamp(along / length, 0, 1));
    }

    private static double Falloff(WorldState world, PowerShot shot, ShotPoint center, Npc body) =>
        shot.Kind == PowerShotKind.Burst ? 1 - 0.5 * Math.Clamp(Meters(world, center, Muzzle(world, body)) / shot.RadiusM, 0, 1) : 1;
}
