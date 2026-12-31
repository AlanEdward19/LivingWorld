using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1461: o corpo que alguém levanta do chão não some: quem o leva anda com ele até o velório (o costume de <c>Rhythm.Calendar</c>, na casa ou no largo) e, acabado
/// este, até a terra, onde fica o túmulo com o nome. Sem família nem costume, vai direto. Se ninguém o levou no prazo, a cidade o enterra; numa terra sem ninguém, ficam os
/// restos. Só eventos agendados: nada roda por NPC nem por tick.</summary>
public static class Burials
{
    private const int MostSteps = 400; // mais longe do que isto, o resto do caminho não se vê
    private const long RetryMs = 5 * 60_000L;

    /// <summary>Quem leva peso anda, não corre: o dobro do tempo por célula.</summary>
    private static long PaceMs(WorldState world) => 2 * PassageWitnesses.StrideMs(world);

    public static Burial? Of(WorldState world, long npc) => world.Burials?.FirstOrDefault(b => b.NpcId == npc);

    /// <summary>Alguém o levantou do chão.</summary>
    internal static void Lift(WorldState world, TickContext ctx, LyingBody body, Npc dead, Npc taker, long now)
    {
        var burial = new Burial(body.NpcId, dead.Name, dead.City.Value, body.DiedMs, body.X, body.Y, BurialStage.Carried) { Bearer = taker.Id.Value };
        var rite = RiteOf(world, dead);
        var wake = rite is not { Wake: false } ? WakeOf(world, dead) : null;
        bool mourned = wake is not null || LyingBodies.IsKin(dead, taker);
        burial = burial with { Marker = rite?.Marker ?? (!mourned ? "mound" : world.Careers is not null ? "stone" : "wood") };
        burial = wake is { } at && at.ToTick * WorldMillis.PerHour > now
            ? burial with { ToX = at.X, ToY = at.Y, WakeUntilMs = at.ToTick * WorldMillis.PerHour }
            : ToTheGround(world, burial);
        world.SetBurials([.. world.Burials ?? [], burial]);
        SetOut(world, ctx, burial, taker, now);
    }

    /// <summary>Ninguém o levou no prazo: a cidade enterra os que tem; onde já não vive ninguém ficam os restos, no lugar.</summary>
    internal static void LeftAlone(WorldState world, TickContext ctx, LyingBody body, Npc dead, long now)
    {
        var burial = new Burial(body.NpcId, dead.Name, dead.City.Value, body.DiedMs, body.X, body.Y, BurialStage.Carried) { Marker = "mound" };
        bool anyone = world.AliveNpcIndex.Alive.Any(n => n.City == dead.City && !n.IsAway);
        burial = anyone ? ToTheGround(world, burial) : burial with { Stage = BurialStage.Remains, Inside = LyingBodies.InsideOf(world, body), RestedMs = now };
        world.SetBurials([.. world.Burials ?? [], burial]);
        if (anyone) Arrive(world, ctx, burial, null, now);
        else Trim(world);
    }

    /// <summary>De pé outra vez: não há mais quem enterrar.</summary>
    internal static void Forget(WorldState world, long npc)
    {
        if (Of(world, npc) is not { } burial) return;
        world.SetBurials(world.Burials!.Where(b => b.NpcId != npc).ToList());
        Release(world, burial);
    }

    private static void SetOut(WorldState world, TickContext ctx, Burial burial, Npc bearer, long now)
    {
        if (!world.FineTime)
        {
            Arrive(world, ctx, burial, bearer, now); // de hora em hora ninguém vê o caminho
            return;
        }
        Reserve(world, bearer, now);
        ctx.ScheduleEventAtMs(now + PaceMs(world), BurialSystem.SystemName, Payload("go", burial) + "|0");
    }

    /// <summary>Não decide outra coisa enquanto o leva; as decisões correm antes dos eventos, então a reserva cobre o tick seguinte inteiro.</summary>
    private static void Reserve(WorldState world, Npc bearer, long now) =>
        world.ReplaceNpcWakeAtMs(bearer.Id.Value, Math.Max(now + 3 * PaceMs(world), world.CurrentDate.TotalMilliseconds + world.TickDeltaMs + 1));

    internal static void Go(WorldState world, TickContext ctx, Burial burial, int steps, long now)
    {
        if (burial.Stage != BurialStage.Carried) return;
        if (burial.Bearer is not { } id || world.FindNpc(new NpcId(id)) is not { } bearer || !CanBear(world, bearer))
        {
            Put(world, burial = burial with { Bearer = null }); // outra coisa tomou o tempo dele: pousa o corpo, e outro continua
            Call(world, ctx, burial, now);
            return;
        }
        var to = new CellCoord(burial.ToX, burial.ToY);
        var here = PlayerGround.PoseOf(world, bearer);
        bool there = Math.Abs(here.X - to.X) <= 1 && Math.Abs(here.Y - to.Y) <= 1;
        if (!world.FineTime || there || steps >= MostSteps || !PassageWitnesses.StepToward(world, ctx, bearer, to))
        {
            Arrive(world, ctx, burial, bearer, now);
            return;
        }
        var (x, y) = PlayerCombat.Where(world, bearer);
        Put(world, burial with { X = Milli(x), Y = Milli(y) });
        Reserve(world, bearer, now);
        ctx.ScheduleEventAtMs(now + PaceMs(world), BurialSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{Payload("go", burial)}|{steps + 1}"));
    }

    /// <summary>O velório acabou, ou quem o levava teve de o pousar: o adulto livre mais perto, da família primeiro, onde estiver na cidade, segue com ele.</summary>
    internal static void Call(WorldState world, TickContext ctx, Burial burial, long now)
    {
        if (burial.Stage is BurialStage.Grave or BurialStage.Remains || burial.Bearer is not null) return;
        if (burial.Stage == BurialStage.Wake) burial = ToTheGround(world, burial) with { Stage = BurialStage.Carried, Inside = null, WakeUntilMs = 0 };
        var dead = world.FindNpc(new NpcId(burial.NpcId));
        Npc? bearer = null;
        bool family = false;
        double nearest = double.MaxValue;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.City.Value != burial.City || !CanBear(world, other)) continue;
            var (x, y) = PlayerCombat.Where(world, other);
            double dx = x - burial.X / 1000.0, dy = y - burial.Y / 1000.0, far = dx * dx + dy * dy;
            bool kin = dead is not null && LyingBodies.IsKin(dead, other);
            if (bearer is null || kin && !family || kin == family && (far < nearest || far == nearest && other.Id.Value < bearer.Id.Value)) (bearer, family, nearest) = (other, kin, far);
        }
        double cells = PassageWitnesses.RunToM / world.Players.CellM;
        if (bearer is null || nearest > cells * cells && world.FineTime)
        {
            // ninguém à mão: espera um pouco; passado o tempo do costume, a cidade cuida
            if (now - burial.DiedMs < CityMs(world) + (burial.WakeUntilMs > 0 ? WorldMillis.PerHour * 24 : 0))
            {
                Put(world, burial);
                ctx.ScheduleEventAtMs(now + RetryMs, BurialSystem.SystemName, Payload("call", burial));
            }
            else
            {
                Put(world, burial = burial.WakeUntilMs > 0 ? ToTheGround(world, burial) with { WakeUntilMs = 0 } : burial);
                Arrive(world, ctx, burial, bearer, now);
            }
            return;
        }
        Put(world, burial = burial with { Bearer = bearer.Id.Value });
        SetOut(world, ctx, burial, bearer, now);
    }

    private static void Arrive(WorldState world, TickContext ctx, Burial burial, Npc? bearer, long now)
    {
        var to = new CellCoord(burial.ToX, burial.ToY);
        if (burial.WakeUntilMs > now)
        {
            var building = PlayerGround.BuildingIdAt(world, to) is { } roof ? world.FindBuilding(new BuildingId(roof)) : null;
            var at = building is null ? to : bearer is not null && PassageWitnesses.RoofOf(world, bearer) == building.Id.Value ? PlayerGround.PoseOf(world, bearer) : FreeIn(world, building, to);
            Put(world, burial with
            {
                Stage = BurialStage.Wake, Bearer = null, X = at.X * 1000L + 500, Y = at.Y * 1000L + 500,
                Inside = building?.Position is { } origin ? new InteriorOccupancy(building.Id, new FloorLevel(0), new CellCoord(at.X - origin.X, at.Y - origin.Y)) : null,
            });
            ctx.ScheduleEventAtMs(burial.WakeUntilMs, BurialSystem.SystemName, Payload("call", burial));
        }
        else
        {
            if (burial.WakeUntilMs > 0) to = CellOf(burial = ToTheGround(world, burial)); // chegou depois da hora do velório
            Put(world, burial with { Stage = BurialStage.Grave, Bearer = null, Inside = null, WakeUntilMs = 0, X = to.X * 1000L + 500, Y = to.Y * 1000L + 500, ToX = 0, ToY = 0, RestedMs = now });
            bool kin = bearer is not null && world.FindNpc(new NpcId(burial.NpcId)) is { } dead && LyingBodies.IsKin(dead, bearer);
            ctx.LogEvent(WorldEventKind.Buried, string.Create(CultureInfo.InvariantCulture, $"{burial.NpcId}|{bearer?.Id.Value ?? -1}|{(kin ? 1 : 0)}|{to.X}|{to.Y}|{burial.Marker}"), BurialSystem.SystemName);
            Trim(world);
        }
        Release(world, burial with { Bearer = bearer?.Id.Value });

        static CellCoord CellOf(Burial b) => new(b.ToX, b.ToY);
    }

    /// <summary>Um lugar livre da planta, o mais perto de <paramref name="near"/>.</summary>
    private static CellCoord FreeIn(WorldState world, Building building, CellCoord near)
    {
        for (int ring = 0; ring <= 8; ring++)
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx++)
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) == ring && new CellCoord(near.X + dx, near.Y + dy) is var cell
                        && PlayerGround.BuildingIdAt(world, cell) == building.Id.Value && PlayerGround.Walkable(world, cell)) return cell;
        return near;
    }

    private static void Release(WorldState world, Burial burial)
    {
        if (burial.Bearer is { } id && world.FindNpc(new NpcId(id)) is { } bearer && PassageWitnesses.Unbound(world, bearer)) PlayerCommands.WakeNow(world, bearer);
    }

    private static bool CanBear(WorldState world, Npc other) =>
        other.Arms is null && PassageWitnesses.Unbound(world, other) && world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) != LifeStage.Child
        && !world.IsHeld(other.Id) && !Health.SickBehavior.IsBedridden(world, other.Id)
        && !Population.Family.StrandedChildren.Fetches(world, other.Id) && !Population.Family.ChildCare.WouldBeAlone(world, other);

    private static long CityMs(WorldState world) => world.Players.DeadRules.CityAfterHours * WorldMillis.PerHour;

    private static BurialRite? RiteOf(WorldState world, Npc dead) =>
        world.Players.DeadRules.Rites?.FirstOrDefault(r => r.CultureIds is not { } those || those.Contains(dead.Culture.Id));

    /// <summary>O velório para que os dele foram chamados; nulo se não houve chamado.</summary>
    private static Invitation? WakeOf(WorldState world, Npc dead)
    {
        foreach (var npc in world.AliveNpcIndex.Alive)
            for (var at = npc.Invitation; at is not null; at = at.Next)
                if (at.Kind == CustomKind.Funeral && at.Of == dead.Id.Value) return at;
        return null;
    }

    // ------------------------------------------------------------------------------------------------ o lugar dos mortos

    private static Burial ToTheGround(WorldState world, Burial burial)
    {
        var spot = GroundFor(world, burial);
        return burial with { ToX = spot.X, ToY = spot.Y };
    }

    /// <summary>Ao lado de quem a cidade já enterrou, em fileiras; o primeiro, no chão aberto mais perto, fora do meio das casas. Nada sorteado: o mesmo mundo dá o mesmo lugar.</summary>
    private static CellCoord GroundFor(WorldState world, Burial burial)
    {
        var here = new CellCoord((int)Math.Floor(burial.X / 1000.0), (int)Math.Floor(burial.Y / 1000.0));
        var taken = new HashSet<CellCoord>();
        CellCoord? first = null;
        foreach (var other in world.Burials ?? [])
        {
            if (other.NpcId == burial.NpcId || other.City != burial.City || other.Stage == BurialStage.Remains) continue;
            bool grave = other.Stage == BurialStage.Grave;
            if (!grave && other.WakeUntilMs > 0) continue; // ainda não escolheram a terra dele
            var cell = grave ? new CellCoord((int)Math.Floor(other.X / 1000.0), (int)Math.Floor(other.Y / 1000.0)) : new CellCoord(other.ToX, other.ToY);
            taken.Add(cell);
            if (grave) first ??= cell;
        }
        var streets = CityStreets.AllStreetCells(world);
        bool Open(CellCoord c) => PlayerGround.Walkable(world, c) && PlayerGround.BuildingIdAt(world, c) is null && !WaterCrossing.IsWater(world.Map, c) && !streets.Contains(c);
        if (first is { } row)
            for (int ring = 0; ring <= 12; ring++)
                for (int j = -ring; j <= ring; j++)
                    for (int i = -ring; i <= ring; i++)
                        if (Math.Max(Math.Abs(i), Math.Abs(j)) == ring && new CellCoord(row.X + 2 * i, row.Y + 3 * j) is var next && !taken.Contains(next) && Open(next)) return next;
        var center = world.FindCity(new CityId(burial.City))?.Location ?? here;
        for (int far = 12; far <= 160; far += 4)
            for (int dy = -far; dy <= far; dy += 4)
                for (int dx = -far; dx <= far; dx += Math.Abs(dy) == far ? 4 : 2 * far)
                {
                    var spot = new CellCoord(center.X + dx, center.Y + dy);
                    bool clear = !taken.Contains(spot);
                    for (int y = -3; y <= 3 && clear; y++) for (int x = -3; x <= 3 && clear; x++) clear = Open(new CellCoord(spot.X + x, spot.Y + y));
                    if (clear) return spot;
                }
        return here; // sem terra livre em volta: onde está
    }

    /// <summary>O mais antigo se perde quando passa do que o mundo guarda: fica a lembrança de quem o conheceu.</summary>
    private static void Trim(WorldState world)
    {
        int over = world.Burials!.Count(b => b.Stage >= BurialStage.Grave) - world.Players.DeadRules.MaxGraves;
        if (over <= 0) return;
        world.SetBurials(world.Burials!.Where(b => b.Stage < BurialStage.Grave || over-- <= 0).ToList());
    }

    private static void Put(WorldState world, Burial burial) => world.SetBurials(world.Burials!.Select(b => b.NpcId == burial.NpcId ? burial : b).ToList());

    private static long Milli(double value) => (long)Math.Round(value * 1000);

    private static string Payload(string kind, Burial burial) => string.Create(CultureInfo.InvariantCulture, $"{kind}|{burial.NpcId}|{burial.DiedMs}");
}

/// <summary>#1461: os passos de quem leva, o fim do velório e a espera por quem leve. Só eventos agendados.</summary>
[LivingCapability("BURIALS", Events = [WorldEventKind.Buried], Consumers = ["movement.pose", "timeline.knowledge"])]
public sealed class BurialSystem : ISimulationSystem
{
    public const string SystemName = "Burials";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload?.Split('|') is not [var kind, var who, var since, .. var rest] || !long.TryParse(who, out long id) || !long.TryParse(since, out long died)
            || Burials.Of(world, id) is not { } burial || burial.DiedMs != died) return;
        if (kind == "call") Burials.Call(world, ctx, burial, evt.TargetMs);
        else if (kind == "go" && rest is [var count] && int.TryParse(count, out int steps)) Burials.Go(world, ctx, burial, steps, evt.TargetMs);
    }
}
