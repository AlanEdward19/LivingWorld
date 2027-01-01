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
using LivingWorld.Simulation.Extraordinary.Realtime;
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
    private const int OtherGroundAfter = 2, MostTries = 4; // sem caminho: outra terra a que se chegue; e, se nem assim, ninguém mais tenta levá-lo

    /// <summary>Quem leva peso anda, não corre: o dobro do tempo por célula.</summary>
    private static long PaceMs(WorldState world) => 2 * PassageWitnesses.StrideMs(world);

    public static Burial? Of(WorldState world, long npc) => world.Burials?.FirstOrDefault(b => b.NpcId == npc) ?? world.Graves?.FirstOrDefault(b => b.NpcId == npc);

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

    /// <summary>Ninguém o levou no prazo: a cidade cuida dos que tem; onde já não vive ninguém ficam os restos, no lugar.</summary>
    internal static void LeftAlone(WorldState world, TickContext ctx, LyingBody body, Npc dead, long now)
    {
        var burial = new Burial(body.NpcId, dead.Name, dead.City.Value, body.DiedMs, body.X, body.Y, BurialStage.Carried) { Marker = "mound", Inside = LyingBodies.InsideOf(world, body) };
        if (!world.AliveNpcIndex.Alive.Any(n => n.City == dead.City && !n.IsAway))
        {
            Rest(world, burial with { Stage = BurialStage.Remains, RestedMs = now });
            return;
        }
        burial = ToTheGround(world, burial);
        world.SetBurials([.. world.Burials ?? [], burial]);
        Call(world, ctx, burial, now);
    }

    /// <summary>De pé outra vez: não há mais quem enterrar.</summary>
    internal static void Forget(WorldState world, long npc)
    {
        if (Of(world, npc) is not { } burial) return;
        if (burial.Stage >= BurialStage.Grave) SetGraves(world, world.Graves!.Where(b => b.NpcId != npc).ToList());
        else world.SetBurials(world.Burials!.Where(b => b.NpcId != npc).ToList());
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

    /// <summary>Um passo: até o corpo, se não o tem nos braços (foi chamado de longe, ou um golpe os separou), e depois com ele.</summary>
    internal static void Go(WorldState world, TickContext ctx, Burial burial, int steps, long now)
    {
        if (burial.Stage != BurialStage.Carried) return;
        if (burial.Bearer is not { } id || world.FindNpc(new NpcId(id)) is not { } bearer || !CanBear(world, bearer, burial.NpcId))
        {
            Call(world, ctx, SetDown(world, burial), now); // outra coisa tomou o tempo dele, ou lhe bateram: o corpo fica ali, e outro vem
            return;
        }
        if (!world.FineTime)
        {
            Arrive(world, ctx, burial, bearer, now);
            return;
        }
        bool holds = Holds(world, burial, bearer);
        var to = holds ? new CellCoord(burial.ToX, burial.ToY) : CellOf(burial);
        var here = PlayerGround.PoseOf(world, bearer);
        if (holds && Math.Abs(here.X - to.X) <= 1 && Math.Abs(here.Y - to.Y) <= 1)
        {
            Arrive(world, ctx, burial, bearer, now);
            return;
        }
        if (steps >= MostSteps || !(!holds && burial.Inside is { } room && PassageWitnesses.RoofOf(world, bearer) == room.Building.Value
            ? PassageWitnesses.StepIndoors(world, ctx, bearer, to) : PassageWitnesses.StepToward(world, ctx, bearer, to)))
        {
            var left = SetDown(world, burial) with { Tries = burial.Tries + 1 }; // cansou, ou não há por onde: pousa-o e alguém tenta outra vez dali a pouco
            if (holds && left.Tries == OtherGroundAfter)
                left = GroundFor(world, left, PlayerWalk.Spread(world, bearer, here)) is { } near ? left with { ToX = near.X, ToY = near.Y, WakeUntilMs = 0 } : left with { Tries = MostTries };
            Put(world, left);
            Wait(world, ctx, left, now);
            return;
        }
        var (x, y) = PlayerCombat.Where(world, bearer);
        Put(world, holds ? burial with { X = Milli(x), Y = Milli(y), Inside = null } : burial with { });
        Reserve(world, bearer, now);
        ctx.ScheduleEventAtMs(now + PaceMs(world), BurialSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{Payload("go", burial)}|{steps + 1}"));
    }

    /// <summary>Quem o leva já o tem nos braços: está junto dele.</summary>
    public static bool Holds(WorldState world, Burial burial, Npc bearer)
    {
        var at = PlayerGround.PoseOf(world, bearer);
        var cell = CellOf(burial);
        return Math.Abs(at.X - cell.X) <= 1 && Math.Abs(at.Y - cell.Y) <= 1;
    }

    /// <summary>O corpo fica onde está, e quem o levava volta à vida dele.</summary>
    private static Burial SetDown(WorldState world, Burial burial)
    {
        var inside = burial.Bearer is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true } bearer && Holds(world, burial, bearer) ? LyingBodies.InsideAt(world, bearer) : burial.Inside;
        var left = burial with { Bearer = null, Inside = inside };
        Put(world, left);
        Release(world, burial);
        return left;
    }

    private static void Wait(WorldState world, TickContext ctx, Burial burial, long now) =>
        ctx.ScheduleEventAtMs(now + (world.FineTime ? RetryMs : WorldMillis.PerHour), BurialSystem.SystemName, Payload("call", burial));

    /// <summary>O velório acabou, ou quem o levava teve de o pousar: o adulto livre mais perto, da família primeiro, vai até ele e segue com ele. Passadas as horas dela, a
    /// cidade manda alguém de mais longe; sem ninguém que possa, enterra-o quando não há quem veja.</summary>
    internal static void Call(WorldState world, TickContext ctx, Burial burial, long now)
    {
        if (burial.Stage is BurialStage.Grave or BurialStage.Remains || burial.Bearer is not null) return;
        if (burial.Stage == BurialStage.Wake) burial = ToTheGround(world, burial) with { Stage = BurialStage.Carried, WakeUntilMs = 0 };
        bool city = now - burial.DiedMs >= CityMs(world) + (burial.WakeUntilMs > 0 ? WorldMillis.PerHour * 24 : 0);
        bool given = burial.Tries >= MostTries;
        if ((city || given) && burial.WakeUntilMs > 0) burial = ToTheGround(world, burial) with { WakeUntilMs = 0 };
        var dead = world.FindNpc(new NpcId(burial.NpcId));
        double cells = (city ? LyingBodies.CityReachM : PassageWitnesses.RunToM) / world.Players.CellM;
        Npc? bearer = null;
        bool family = false;
        double nearest = double.MaxValue;
        foreach (var other in given && world.FineTime ? [] : world.FineTime ? PowerWitness.Around(world, CellOf(burial), (int)Math.Ceiling(cells)) : world.AliveNpcIndex.Alive)
        {
            if (other.City.Value != burial.City) continue;
            var (x, y) = PlayerCombat.Where(world, other);
            double dx = x - burial.X / 1000.0, dy = y - burial.Y / 1000.0, far = dx * dx + dy * dy;
            if (world.FineTime && far > cells * cells) continue;
            bool kin = dead is not null && LyingBodies.IsKin(dead, other);
            if (bearer is not null && !(kin && !family || kin == family && (far < nearest || far == nearest && other.Id.Value < bearer.Id.Value))) continue;
            if (CanBear(world, other, burial.NpcId)) (bearer, family, nearest) = (other, kin, far);
        }
        if (bearer is not null)
        {
            Aftershock.Calm(world, bearer);
            Put(world, burial = burial with { Bearer = bearer.Id.Value });
            SetOut(world, ctx, burial, bearer, now);
            return;
        }
        Put(world, burial);
        if ((city || given) && !(world.FineTime && (Watched(world, CellOf(burial), burial.Inside) || Watched(world, new CellCoord(burial.ToX, burial.ToY), null)))) Arrive(world, ctx, burial, null, now);
        else Wait(world, ctx, burial, now);
    }

    /// <summary>Alguém acordado, morador ou jogador, tem este lugar à vista: ali nada muda de repente.</summary>
    internal static bool Watched(WorldState world, CellCoord at, InteriorOccupancy? inside)
    {
        int sight = PowerWitness.Sight(world);
        return PowerWitness.Around(world, at, sight).Any(n => n.IsAlive && !n.IsAway && n.CurrentAction != ActionType.Sleep && PassageWitnesses.RoofOf(world, n) == inside?.Building.Value
            && PlayerGround.PoseOf(world, n) is var pose && Math.Max(Math.Abs(pose.X - at.X), Math.Abs(pose.Y - at.Y)) <= sight);
    }

    /// <summary>Já vai buscar ou já leva alguém: um corpo por pessoa. <paramref name="but"/> = o morto de que se trata.</summary>
    internal static bool Serves(WorldState world, long npc, long? but = null)
    {
        foreach (var body in world.LyingDead ?? []) if (body.Taker == npc && body.NpcId != but) return true;
        foreach (var burial in world.Burials ?? []) if (burial.Bearer == npc && burial.NpcId != but) return true;
        return false;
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
                Stage = BurialStage.Wake,
                Bearer = null,
                X = at.X * 1000L + 500,
                Y = at.Y * 1000L + 500,
                Inside = building?.Position is { } origin ? new InteriorOccupancy(building.Id, new FloorLevel(0), new CellCoord(at.X - origin.X, at.Y - origin.Y)) : null,
            });
            ctx.ScheduleEventAtMs(burial.WakeUntilMs, BurialSystem.SystemName, Payload("call", burial));
        }
        else
        {
            if (burial.WakeUntilMs > 0) // chegou depois da hora do velório: segue até a terra
            {
                burial = ToTheGround(world, burial) with { WakeUntilMs = 0 };
                if (bearer is not null && world.FineTime)
                {
                    Put(world, burial);
                    SetOut(world, ctx, burial, bearer, now);
                    return;
                }
                to = new CellCoord(burial.ToX, burial.ToY);
            }
            Rest(world, burial with { Stage = BurialStage.Grave, Bearer = null, Inside = null, WakeUntilMs = 0, X = to.X * 1000L + 500, Y = to.Y * 1000L + 500, ToX = 0, ToY = 0, RestedMs = now });
            bool kin = bearer is not null && world.FindNpc(new NpcId(burial.NpcId)) is { } dead && LyingBodies.IsKin(dead, bearer);
            ctx.LogEvent(WorldEventKind.Buried, string.Create(CultureInfo.InvariantCulture, $"{burial.NpcId}|{bearer?.Id.Value ?? -1}|{(kin ? 1 : 0)}|{to.X}|{to.Y}|{burial.Marker}"), BurialSystem.SystemName);
        }
        Release(world, burial with { Bearer = bearer?.Id.Value });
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

    private static bool CanBear(WorldState world, Npc other, long dead) =>
        other.Arms is null && other.Left(LivingWorld.Domain.Population.BodyHarm.Arm) > 0 && !Serves(world, other.Id.Value, dead) && Aftershock.MayServe(world, other, dead) && PassageWitnesses.Unbound(world, other) && world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) != LifeStage.Child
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
        var spot = GroundFor(world, burial) ?? CellOf(burial); // sem terra livre em volta: onde está
        return burial with { ToX = spot.X, ToY = spot.Y };
    }

    /// <summary>Ao lado de quem a cidade já enterrou, em fileiras; o primeiro, no chão aberto mais perto, fora do meio das casas. Nada sorteado: o mesmo mundo dá o mesmo lugar.</summary>
    /// <param name="within">Só destas células, a começar de onde ele está: as que quem o leva alcança.</param>
    private static CellCoord? GroundFor(WorldState world, Burial burial, HashSet<CellCoord>? within = null)
    {
        var here = CellOf(burial);
        var taken = new HashSet<CellCoord>();
        CellCoord? first = null;
        foreach (var other in (world.Burials ?? []).Concat(world.Graves ?? []))
        {
            if (other.NpcId == burial.NpcId || other.City != burial.City || other.Stage == BurialStage.Remains) continue;
            bool grave = other.Stage == BurialStage.Grave;
            if (!grave && other.WakeUntilMs > 0) continue; // ainda não escolheram a terra dele
            var cell = grave ? CellOf(other) : new CellCoord(other.ToX, other.ToY);
            taken.Add(cell);
            if (grave) first ??= cell;
        }
        var streets = CityStreets.AllStreetCells(world);
        bool Open(CellCoord c) => within?.Contains(c) != false && PlayerGround.Walkable(world, c) && PlayerGround.BuildingIdAt(world, c) is null && !WaterCrossing.IsWater(world.Map, c) && !streets.Contains(c);
        if (first is { } row)
            for (int ring = 0; ring <= 12; ring++)
                for (int j = -ring; j <= ring; j++)
                    for (int i = -ring; i <= ring; i++)
                        if (Math.Max(Math.Abs(i), Math.Abs(j)) == ring && new CellCoord(row.X + 2 * i, row.Y + 3 * j) is var next && !taken.Contains(next) && Open(next)) return next;
        var center = within is null && world.FindCity(new CityId(burial.City)) is { } city ? city.Location : here;
        for (int far = 12; far <= 160; far += 4)
            for (int dy = -far; dy <= far; dy += 4)
                for (int dx = -far; dx <= far; dx += Math.Abs(dy) == far ? 4 : 2 * far)
                {
                    var spot = new CellCoord(center.X + dx, center.Y + dy);
                    bool clear = !taken.Contains(spot);
                    for (int y = -3; y <= 3 && clear; y++) for (int x = -3; x <= 3 && clear; x++) clear = Open(new CellCoord(spot.X + x, spot.Y + y));
                    if (clear) return spot;
                }
        return null;
    }

    /// <summary>Descansa: sai dos que estão a caminho. O mais antigo se perde quando passa do que o mundo guarda: fica a lembrança de quem o conheceu.</summary>
    private static void Rest(WorldState world, Burial burial)
    {
        if (world.Burials?.Any(b => b.NpcId == burial.NpcId) == true) world.SetBurials(world.Burials.Where(b => b.NpcId != burial.NpcId).ToList());
        List<Burial> graves = [.. world.Graves ?? [], burial];
        int over = graves.Count - world.Players.DeadRules.MaxGraves;
        if (over <= 0)
        {
            world.SetGraves(graves);
            return;
        }
        graves.RemoveRange(0, over);
        SetGraves(world, graves);
    }

    /// <summary>Um túmulo a menos: a terra dele volta a servir, e quem procura lote recomeça a busca, como ao abrir o mundo.</summary>
    private static void SetGraves(WorldState world, List<Burial> graves)
    {
        world.SetGraves(graves);
        CityOccupancy.ForgetPlans(world);
    }

    private static void Put(WorldState world, Burial burial) => world.SetBurials(world.Burials!.Select(b => b.NpcId == burial.NpcId ? burial : b).ToList());

    internal static CellCoord CellOf(Burial burial) => new((int)Math.Floor(burial.X / 1000.0), (int)Math.Floor(burial.Y / 1000.0));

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
