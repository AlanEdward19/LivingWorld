using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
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
    private const int MostFarSteps = 400;
    internal const double CityReachM = 300; // #1461
    private static int StepsFor(WorldState world, double meters) => meters <= PassageWitnesses.RunToM ? MostSteps : MostFarSteps;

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
            Inside = InsideAt(world, npc),
        };
    }

    /// <summary>O prédio, o andar e a célula da planta em que ele está; quem está acordado em casa sem peça marcada está no térreo dela.</summary>
    internal static InteriorOccupancy? InsideAt(WorldState world, Npc npc)
    {
        if (PassageWitnesses.RoofOf(world, npc) is not { } id) return null;
        if (npc.Interior is { } inside) return inside;
        if (world.FindBuilding(new BuildingId(id)) is not { Position: { } origin } building) return null;
        var at = PlayerGround.PoseOf(world, npc);
        return new InteriorOccupancy(building.Id, new FloorLevel(0), new CellCoord(at.X - origin.X, at.Y - origin.Y));
    }

    /// <summary>Onde o corpo está dentro de um prédio; nulo na rua, ou se o prédio já não existe.</summary>
    public static InteriorOccupancy? InsideOf(WorldState world, LyingBody body) => body.Inside is { } inside && world.FindBuilding(inside.Building) is not null ? inside : null;

    internal static void Lay(WorldState world, TickContext ctx, LyingBody body, Npc dead, Npc? killer)
    {
        if (Aftershock.Saw(world, dead, killer) is { Count: > 0 } saw) body = body with { Seen = saw }; // quem o matou, e quem viu, não o «acha»
        world.SetLyingDead([.. world.LyingDead ?? [], body]);
        ctx.ScheduleEventAtMs(body.UntilMs, LyingBodySystem.SystemName, Payload("end", body));
        long first = body.DiedMs + Math.Max(1, world.Players.DeadRules.TakeAfterMinutes * 60_000L);
        if (first < body.UntilMs) ctx.ScheduleEventAtMs(first, LyingBodySystem.SystemName, Payload("take", body));
        ctx.ScheduleEventAtMs(body.DiedMs + FirstLookMs, LyingBodySystem.SystemName, Payload("look", body)); // #1461
    }

    private const long FirstLookMs = 3_000, LookMs = 60_000;
    internal const long LateLookMs = 15 * 60_000L;

    /// <summary>#1461: quem passa e vê o corpo para, chora, chama ou foge; quem já o viu não se assusta outra vez. De minuto em minuto na primeira hora, depois mais espaçado.</summary>
    internal static void Look(WorldState world, TickContext ctx, LyingBody body, Npc dead, long now)
    {
        if (world.FineTime)
        {
            var found = Aftershock.Found(world, ctx, dead, body, now);
            if (found.Count > 0) Put(world, body = body with { Called = body.Called || found.Any(id => world.FindNpc(new NpcId(id))?.Combat?.Shaken?.How == CombatReaction.CallHelp), Seen = [.. (body.Seen ?? []).Concat(found).Distinct().Order()] });
        }
        long next = now + (now - body.DiedMs < WorldMillis.PerHour ? LookMs : LateLookMs);
        if (next < body.UntilMs) ctx.ScheduleEventAtMs(next, LyingBodySystem.SystemName, Payload("look", body));
    }

    /// <summary>O corpo saiu do chão: levado, no fim do prazo, ou de pé outra vez. Quem vinha buscá-lo volta à vida dele.</summary>
    internal static void Forget(WorldState world, long npc)
    {
        if (world.LyingDead?.FirstOrDefault(b => b.NpcId == npc) is not { } body) return;
        world.SetLyingDead(world.LyingDead.Where(b => b.NpcId != npc).ToList());
        Release(world, body);
    }

    /// <summary>Quem foi chamado decide de novo. Se outra coisa já tomou o corpo dele (o sono, o desmaio, um jogador), é ela que o acorda.</summary>
    private static void Release(WorldState world, LyingBody body)
    {
        if (body.Taker is { } id && world.FindNpc(new NpcId(id)) is { } taker && PassageWitnesses.Unbound(world, taker)) PlayerCommands.WakeNow(world, taker);
    }

    /// <summary>Alguém perto, livre e adulto se dispõe a levá-lo: da família antes de estranho, depois o mais próximo.</summary>
    /// <param name="now">O instante do evento, e não o do fim do tick: num tick grande a ida inteira cabe nele, passo a passo.</param>
    internal static void Take(WorldState world, TickContext ctx, LyingBody body, Npc dead, long now)
    {
        Npc? taker = null;
        bool family = false;
        // #1461: passadas as horas dela, a cidade manda alguém de mais longe, mesmo de outra casa
        bool city = now - body.DiedMs >= world.Players.DeadRules.CityAfterHours * WorldMillis.PerHour;
        double reach = city ? CityReachM : PassageWitnesses.RunToM, most = reach;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (Meters(world, body, other) is var meters && meters > reach || !CanGo(world, body, other, anywhere: city)) continue;
            bool kin = IsKin(dead, other);
            if (taker is null || kin && !family || kin == family && (meters < most || meters == most && other.Id.Value < taker.Id.Value)) (taker, family, most) = (other, kin, meters);
        }
        if (taker is null)
        {
            if (now + RetryMs < body.UntilMs) ctx.ScheduleEventAtMs(now + RetryMs, LyingBodySystem.SystemName, Payload("take", body));
            return;
        }
        if (!world.FineTime)
        {
            Carry(world, ctx, body, dead, taker, now);
            return;
        }
        Aftershock.Calm(world, taker);
        long stride = PassageWitnesses.StrideMs(world);
        Put(world, body with { Taker = taker.Id.Value, Far = city });
        // vai buscá-lo: não decide outra coisa até chegar ou desistir. As decisões correm antes dos eventos, então a reserva cobre o tick seguinte inteiro
        world.ReplaceNpcWakeAtMs(taker.Id.Value, Math.Max(now + (StepsFor(world, most) + 2) * stride, world.CurrentDate.TotalMilliseconds + world.TickDeltaMs + 1));
        ctx.ScheduleEventAtMs(now + stride, LyingBodySystem.SystemName, Payload("go", body) + "|0");
    }

    /// <summary>Um passo de quem vai buscá-lo; ao lado dele, leva-o.</summary>
    internal static void Go(WorldState world, TickContext ctx, LyingBody body, Npc dead, int steps, long now)
    {
        var at = CellOf(body);
        if (body.Taker is { } id && world.FindNpc(new NpcId(id)) is { } taker && CanGo(world, body, taker, anywhere: body.Far))
        {
            var here = PlayerGround.PoseOf(world, taker);
            if (!world.FineTime || Math.Abs(here.X - at.X) <= 1 && Math.Abs(here.Y - at.Y) <= 1)
            {
                Carry(world, ctx, body, dead, taker, now);
                return;
            }
            if (steps < (body.Far ? MostFarSteps : MostSteps) && (InsideOf(world, body) is { } inside && PassageWitnesses.RoofOf(world, taker) == inside.Building.Value && PassageWitnesses.StepIndoors(world, ctx, taker, at) || PassageWitnesses.StepToward(world, ctx, taker, at)))
            {
                ctx.ScheduleEventAtMs(now + PassageWitnesses.StrideMs(world), LyingBodySystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{Payload("go", body)}|{steps + 1}"));
                return;
            }
        }
        Release(world, body);
        Put(world, body with { Taker = null, Far = false });
        if (now + RetryMs < body.UntilMs) ctx.ScheduleEventAtMs(now + RetryMs, LyingBodySystem.SystemName, Payload("take", body));
    }

    /// <summary>Leva-o. De hora em hora é aqui que a ida acaba: 40 m a pé são menos de um minuto, então dentro da hora a pessoa foi, levou o corpo e voltou
    /// ao que fazia. Nada do que ela faz na hora muda, nem o lugar dela.</summary>
    private static void Carry(WorldState world, TickContext ctx, LyingBody body, Npc dead, Npc taker, long now)
    {
        var at = CellOf(body);
        ctx.LogEvent(WorldEventKind.BodyTaken, string.Create(CultureInfo.InvariantCulture,
            $"{body.NpcId}|{taker.Id.Value}|{(IsKin(dead, taker) ? 1 : 0)}|{at.X}|{at.Y}|{InsideOf(world, body)?.Building.Value ?? -1}"), LyingBodySystem.SystemName);
        Forget(world, body.NpcId);
        Burials.Lift(world, ctx, body, dead, taker, now); // #1461: não some: vai com ele
    }

    private static void Put(WorldState world, LyingBody body) => world.SetLyingDead(world.LyingDead!.Select(b => b.NpcId == body.NpcId ? body : b).ToList());

    /// <summary>Quem tem uma criança nos braços, vai buscar uma que ficou só ou a deixaria sozinha em casa não vai (#201): o vivo vem antes do morto.</summary>
    private static bool CanGo(WorldState world, LyingBody body, Npc other, bool anywhere = false) =>
        other.Arms is null && !Burials.Serves(world, other.Id.Value, body.NpcId) && Aftershock.MayServe(world, other, body.NpcId) && PassageWitnesses.Unbound(world, other) && world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) != LifeStage.Child
        && InsideOf(world, body) is var inside && (anywhere || PassageWitnesses.RoofOf(world, other) == inside?.Building.Value && PlayerGround.FloorOf(other) == (inside?.Floor.Value ?? 0))
        && !Population.Family.StrandedChildren.Fetches(world, other.Id) && (inside is not null || !Population.Family.ChildCare.WouldBeAlone(world, other));

    internal static bool IsKin(Npc dead, Npc other) =>
        dead.Spouse == other.Id || dead.MotherId == other.Id || dead.FatherId == other.Id || other.MotherId == dead.Id || other.FatherId == dead.Id
        || dead.MotherId is { } mother && other.MotherId == mother || dead.FatherId is { } father && other.FatherId == father;

    private static double Meters(WorldState world, LyingBody body, Npc other)
    {
        var (x, y) = PlayerCombat.Where(world, other); // quem viaja, onde está na rota
        double dx = x - body.X / 1000.0, dy = y - body.Y / 1000.0;
        return Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM;
    }

    internal static CellCoord CellOf(LyingBody body) => new((int)Math.Floor(body.X / 1000.0), (int)Math.Floor(body.Y / 1000.0));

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
        if (world.FindNpc(new NpcId(id)) is not { IsAlive: false } dead) LyingBodies.Forget(world, id);
        else if (kind == "end" && world.FineTime && (body.Taker is not null || Burials.Watched(world, LyingBodies.CellOf(body), LyingBodies.InsideOf(world, body))))
            ctx.ScheduleEventAtMs(evt.TargetMs + LyingBodies.LateLookMs, SystemName, evt.Payload); // #1461: à vista de alguém não muda de lugar
        else if (kind == "end")
        {
            LyingBodies.Forget(world, id);
            Burials.LeftAlone(world, ctx, body, dead, evt.TargetMs); // #1461
        }
        else if (kind == "look") LyingBodies.Look(world, ctx, body, dead, evt.TargetMs);
        else if (kind == "take") LyingBodies.Take(world, ctx, body, dead, evt.TargetMs);
        else if (kind == "go" && rest is [var count] && int.TryParse(count, out int steps)) LyingBodies.Go(world, ctx, body, dead, steps, evt.TargetMs);
    }
}
