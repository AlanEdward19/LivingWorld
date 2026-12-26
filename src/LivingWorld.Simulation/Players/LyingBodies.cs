using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1188: quem morre fica no chão onde caiu. Depois do velório um adulto livre que está perto (os da família primeiro) vai até o corpo e o
/// leva; se ninguém vem, ele sai no fim do prazo do cenário (<see cref="LyingDeadRules"/>). Só eventos agendados: nada roda por NPC nem por tick.</summary>
public static class LyingBodies
{
    private const long RetryMs = 30 * 60_000L;
    private const int MostSteps = 60; // desiste se o caminho não o leva até lá

    /// <summary>O corpo como estava no último instante de vida; nulo se não fica nenhum à vista (de hora em hora, fora do mapa, bloco desligado).</summary>
    internal static LyingBody? Fall(WorldState world, Npc npc, Npc? killer)
    {
        var rules = world.Players.DeadRules;
        if (!world.FineTime || rules.Hours <= 0 || !Impacts.CanBeMoved(world, npc)) return null;
        var (x, y) = PlayerCombat.Where(world, npc);
        double wx = 0, wy = 0;
        if (npc.Combat?.Thrown is { } thrown) (wx, wy) = (thrown.WayX / 1000.0, thrown.WayY / 1000.0);
        else if (killer is { IsAlive: true } && killer.Id != npc.Id)
        {
            var (kx, ky) = PlayerCombat.Where(world, killer);
            double far = Math.Sqrt((x - kx) * (x - kx) + (y - ky) * (y - ky)); // a raiz é exata (IEEE): vale na regra de determinismo
            if (far > 0.01) (wx, wy) = ((x - kx) / far, (y - ky) / far);
        }
        long now = world.CurrentDate.TotalMilliseconds;
        return new LyingBody(npc.Id.Value, now, now + rules.Hours * WorldMillis.PerHour, Milli(x), Milli(y))
        {
            WayX = (int)Milli(wx),
            WayY = (int)Milli(wy),
            Inside = PlayerGround.InsideBuilding(world, npc) is { } building && npc.Interior is { } inside && inside.Building.Value == building ? inside with { Walk = null } : null,
        };
    }

    internal static void Lay(WorldState world, TickContext ctx, LyingBody body)
    {
        world.SetLyingDead([.. world.LyingDead ?? [], body]);
        ctx.ScheduleEventAtMs(body.UntilMs, LyingBodySystem.SystemName, Payload("end", body));
        long first = body.DiedMs + Math.Max(1, world.Players.DeadRules.TakeAfterMinutes * 60_000L);
        if (first < body.UntilMs) ctx.ScheduleEventAtMs(first, LyingBodySystem.SystemName, Payload("take", body));
    }

    /// <summary>O corpo saiu do chão: levado, no fim do prazo, ou de pé outra vez.</summary>
    internal static void Forget(WorldState world, long npc)
    {
        if (world.LyingDead is { } bodies && bodies.Any(b => b.NpcId == npc)) world.SetLyingDead(bodies.Where(b => b.NpcId != npc).ToList());
    }

    /// <summary>Alguém perto, livre e adulto se dispõe a levá-lo: da família antes de estranho, depois o mais próximo.</summary>
    internal static void Take(WorldState world, TickContext ctx, LyingBody body, Npc dead)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        Npc? taker = null;
        bool family = false;
        double most = PassageWitnesses.RunToM;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (Meters(world, body, other) is var meters && meters > PassageWitnesses.RunToM || !CanGo(world, body, other)) continue;
            bool kin = IsKin(dead, other);
            if (taker is null || kin && !family || kin == family && (meters < most || meters == most && other.Id.Value < taker.Id.Value)) (taker, family, most) = (other, kin, meters);
        }
        if (taker is null)
        {
            if (now + RetryMs < body.UntilMs) ctx.ScheduleEventAtMs(now + RetryMs, LyingBodySystem.SystemName, Payload("take", body));
            return;
        }
        Put(world, body with { Taker = taker.Id.Value });
        ctx.ScheduleEventAtMs(now + PassageWitnesses.StrideMs(world), LyingBodySystem.SystemName, Payload("go", body) + "|0");
    }

    /// <summary>Um passo de quem vai buscá-lo; ao lado dele, leva-o.</summary>
    internal static void Go(WorldState world, TickContext ctx, LyingBody body, Npc dead, int steps)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var at = CellOf(body);
        if (body.Taker is { } id && world.FindNpc(new NpcId(id)) is { } taker && CanGo(world, body, taker))
        {
            var here = PlayerGround.PoseOf(world, taker);
            if (Math.Abs(here.X - at.X) <= 1 && Math.Abs(here.Y - at.Y) <= 1)
            {
                Forget(world, body.NpcId);
                ctx.LogEvent(WorldEventKind.BodyTaken, string.Create(CultureInfo.InvariantCulture,
                    $"{body.NpcId}|{id}|{(IsKin(dead, taker) ? 1 : 0)}|{at.X}|{at.Y}|{body.Inside?.Building.Value ?? -1}"), LyingBodySystem.SystemName);
                return;
            }
            if (steps < MostSteps && PassageWitnesses.StepToward(world, ctx, taker, at))
            {
                ctx.ScheduleEventAtMs(now + PassageWitnesses.StrideMs(world), LyingBodySystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{Payload("go", body)}|{steps + 1}"));
                return;
            }
        }
        Put(world, body with { Taker = null });
        if (now + RetryMs < body.UntilMs) ctx.ScheduleEventAtMs(now + RetryMs, LyingBodySystem.SystemName, Payload("take", body));
    }

    private static void Put(WorldState world, LyingBody body) => world.SetLyingDead(world.LyingDead!.Select(b => b.NpcId == body.NpcId ? body : b).ToList());

    private static bool CanGo(WorldState world, LyingBody body, Npc other) =>
        PassageWitnesses.Free(world, other) && !other.IsAway && world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) != LifeStage.Child
        && PlayerGround.InsideBuilding(world, other) == body.Inside?.Building.Value && PlayerGround.FloorOf(other) == (body.Inside?.Floor.Value ?? 0);

    private static bool IsKin(Npc dead, Npc other) =>
        dead.Spouse == other.Id || dead.MotherId == other.Id || dead.FatherId == other.Id || other.MotherId == dead.Id || other.FatherId == dead.Id
        || dead.MotherId is { } mother && other.MotherId == mother || dead.FatherId is { } father && other.FatherId == father;

    private static double Meters(WorldState world, LyingBody body, Npc other)
    {
        double dx = other.CurrentLocation.X + 0.5 - body.X / 1000.0, dy = other.CurrentLocation.Y + 0.5 - body.Y / 1000.0;
        return Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM;
    }

    internal static LivingWorld.Domain.Geography.CellCoord CellOf(LyingBody body) => new((int)Math.Floor(body.X / 1000.0), (int)Math.Floor(body.Y / 1000.0));

    private static long Milli(double value) => (long)Math.Round(value * 1000);

    private static string Payload(string kind, LyingBody body) => string.Create(CultureInfo.InvariantCulture, $"{kind}|{body.NpcId}|{body.DiedMs}");
}

/// <summary>#1188: a hora de levar o corpo, a ida até ele e o fim do prazo. Só eventos agendados.</summary>
[LivingCapability("LYING_DEAD", Events = [WorldEventKind.BodyTaken], Consumers = ["movement.pose", "timeline.knowledge"])]
public sealed class LyingBodySystem : ISimulationSystem
{
    public const string SystemName = "LyingDead";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload?.Split('|') is not [var kind, var who, var since, .. var rest] || !long.TryParse(who, out long id) || !long.TryParse(since, out long died)
            || world.LyingDead?.FirstOrDefault(b => b.NpcId == id && b.DiedMs == died) is not { } body) return;
        if (kind == "end" || world.FindNpc(new NpcId(id)) is not { IsAlive: false } dead) LyingBodies.Forget(world, id);
        else if (kind == "take") LyingBodies.Take(world, ctx, body, dead);
        else if (kind == "go" && rest is [var count] && int.TryParse(count, out int steps)) LyingBodies.Go(world, ctx, body, dead, steps);
    }
}
