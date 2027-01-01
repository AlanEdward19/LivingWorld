using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#697: o que cai no mapa, uma pedra ou alguém: onde cai, quem viu e decide ir, a ida a pé e o que acontece quando chega. A ida é a de
/// todo encontro (<see cref="Encounters"/>): disputa a hora com o resto da vida, anda pela rota de verdade e é da mesma pessoa até o fim. Só há conta
/// enquanto há algo caído à espera: uma por hora.</summary>
public static class Landings
{
    private const string Source = CosmosSystem.SystemName;
    internal const string WatchKind = "watch";

    /// <summary>Com quanta antecedência (dias do mundo) o lugar da queda é escolhido: quem olha o céu lê antes de cair.</summary>
    internal const int AheadDays = 2;

    /// <summary>Quem saiu e em tantas horas não chegou desistiu: outro pode ir.</summary>
    private const int GiveUpHours = 12;

    /// <summary>Uma pedra que ninguém quis em tantos dias deixa de ser novidade.</summary>
    private const int ForgetDays = 30;

    // ---- o lugar ----

    /// <summary>Escolhe o lugar antes da queda e o anota: a célula livre mais perto de onde mira.</summary>
    internal static SkyFall Aim(WorldState world, string id, CosmosEventKind kind, long atMs, long x, long y, string? artifact = null)
    {
        var at = Free(world, new CellCoord((int)Math.Clamp(x, 0, world.Map.Width - 1), (int)Math.Clamp(y, 0, world.Map.Height - 1)));
        var fall = new SkyFall(id, kind, atMs, at.X, at.Y, artifact);
        (world.SkyBook().Falls ??= []).Add(fall);
        return fall;
    }

    /// <summary>Chegou: se alguém entrou na célula ou ergueu parede nela desde a escolha, a mais perto que esteja livre.</summary>
    internal static SkyFall Touch(WorldState world, SkyFall fall)
    {
        var at = Free(world, new CellCoord(fall.X, fall.Y));
        return Put(world, fall with { X = at.X, Y = at.Y });
    }

    /// <summary>A célula de chão livre mais perto (anel a anel, na ordem fixa): sem água, prédio nem gente. Sem nenhuma no mapa, a pedida.</summary>
    private static CellCoord Free(WorldState world, CellCoord from)
    {
        int most = Math.Max(world.Map.Width, world.Map.Height);
        for (int r = 0; r <= most; r++)
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx += Math.Abs(dy) == r ? 1 : 2 * r)
                {
                    var cell = new CellCoord(from.X + dx, from.Y + dy);
                    if (world.Map.TryGetCell(cell, out _) && !WaterCrossing.IsWater(world.Map, cell) && PlayerGround.BuildingIdAt(world, cell) is null
                        && !world.IsExtraordinaryConstructCell(cell) && !world.AliveNpcIndex.At(cell).Any()) return cell;
                }
        return from;
    }

    internal static SkyFall Put(WorldState world, SkyFall fall)
    {
        var falls = world.SkyBook().Falls!;
        falls[falls.FindIndex(f => f.Id == fall.Id)] = fall;
        return fall;
    }

    internal static SkyFall? Find(WorldState world, string id)
    {
        foreach (var f in world.Sky?.Falls ?? []) if (f.Id == id) return f;
        return null;
    }

    /// <summary>O casco no chão: peça comum do mundo, sem dono, que ninguém carrega. Devolve o id em <c>Leavings</c>; nulo = o cenário não o comporta.</summary>
    internal static long? Hull(WorldState world, TickContext ctx, ExodusRules rules, SkyFall fall, CityId city)
    {
        if (rules.Capsule is not { } parts || !world.InventionOn || !world.InventionRules!.Leavings.Enabled) return null;
        if (parts.Any(p => world.InventionRules.Materials.All(m => m.Id != p.Material))) return null;
        var ledger = world.Invention!;
        var design = Design.Create(parts, -1, ctx.CurrentTick, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(design);
        long item = ledger.NextItemId++, leaving = ++ledger.LastLeavingId;
        ledger.Items.Add(new CraftedItem(item, design.Id, -1, city, ctx.CurrentTick, ctx.CurrentTick + rules.CapsuleLifeHours, 1000));
        ledger.PutLeaving(new Leaving(leaving, fall.X, fall.Y, -1, -1, -1, ctx.CurrentTick, item));
        ledger.Touch();
        return leaving;
    }

    /// <summary>#904: quando este objeto do chão caiu do céu; nulo = não veio de lá.</summary>
    public static long? FellMs(WorldState world, long leavingId)
    {
        foreach (var f in world.Sky?.Falls ?? []) if (f.Leaving == leavingId) return f.AtMs;
        return null;
    }

    /// <summary>Isto não se leva: o casco não sai do lugar, e a pedra só vai com quem tem casa onde a guardar.</summary>
    internal static bool StaysPut(WorldState world, long leavingId, Npc npc)
    {
        foreach (var f in world.Sky?.Falls ?? [])
            if (f.Leaving == leavingId) return f.Artifact is null || npc.Household is null;
        return false;
    }

    // ---- quem vai ----

    /// <summary>Está no chão: quem viu decide, e de hora em hora se confere até alguém achar.</summary>
    internal static void Open(WorldState world, TickContext ctx, SkyFall fall, double seenKm)
    {
        Recruit(world, ctx, fall, seenKm);
        ScheduleWatch(ctx, fall);
    }

    private static void ScheduleWatch(TickContext ctx, SkyFall fall) =>
        ctx.ScheduleEventAtMs(ctx.CurrentMs + WorldMillis.PerHour, Source, string.Create(CultureInfo.InvariantCulture, $"{WatchKind}|{fall.Kind}|{fall.AtMs}|{fall.Id}|0"));

    /// <summary>A hora de quem está à espera: morreu? quem ia ainda vai? senão, alguém que esteja por perto repara e decide.</summary>
    internal static void Watch(WorldState world, TickContext ctx, string id)
    {
        if (Find(world, id) is not { Stage: SkyFallStage.Waiting or SkyFallStage.Carried } fall) return;
        if (fall.Npc is { } waits && world.FindNpc(new NpcId(waits)) is not { IsAlive: true })
        {
            Strangers.Lost(ctx, fall.Id, "died", fall.Event);
            Put(world, fall with { Stage = SkyFallStage.Done, Seeker = null });
            return;
        }
        if (fall.Npc is null && (world.Invention?.LeavingIndex(fall.Leaving ?? -1) ?? -1) < 0)
        {
            Close(world, fall); // a pedra já não está ali
            return;
        }
        if (fall.Seeker is { } seeker)
        {
            var who = world.FindNpc(new NpcId(seeker));
            if (who is { IsAlive: true } && Present(who)) Settle(world, ctx, who);
            fall = Find(world, id)!;
            if (fall.Stage == SkyFallStage.Done) return;
            // quem o jogador conduz leva o tempo que quiser
            if (who is not { IsAlive: true } || !Present(who) || who.ControllerId is null && ctx.CurrentMs - fall.SeekMs >= GiveUpHours * WorldMillis.PerHour)
            {
                if (fall is { Stage: SkyFallStage.Carried, Npc: { } carried } && who is not null) world.FindNpc(new NpcId(carried))!.MoveTo(who.CurrentLocation, ctx.CurrentTick);
                fall = Put(world, fall with { Stage = SkyFallStage.Waiting, Seeker = null });
            }
        }
        if (fall.Seeker is null) Recruit(world, ctx, fall, world.CosmosRules!.Events.Falling.NoticeKm);
        if (fall.Npc is null && fall.Seeker is null && ctx.CurrentMs - fall.AtMs > ForgetDays * world.Cosmos!.DayMs && Find(world, id)!.Seeker is null) return; // só quem passar por cima a acha
        ScheduleWatch(ctx, fall);
    }

    private static bool Present(Npc npc) => npc.DisappearedAtTick is null && !npc.IsAway;

    /// <summary>Cada um que viu decide; dos que querem ir, vai o de mais vontade.</summary>
    private static void Recruit(WorldState world, TickContext ctx, SkyFall fall, double km)
    {
        if (km <= 0 || PlaceOf(world, fall) is not { } place) return;
        var rules = world.CosmosRules!.Events.Falling;
        Npc? best = null;
        double most = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            double away = Strangers.Km(npc, place.X, place.Y);
            if (away > km || !Free(world, npc, ctx.CurrentTick) || fall.Artifact is not null && npc.Household is null) continue;
            double chance = Math.Clamp(rules.GoChance + rules.WillWeight * Will(npc.Personality), 0, 1) * (1 - away / km);
            if (npc.CurrentAction is ActionType.Work or ActionType.Eat or ActionType.Buy) chance *= rules.BusyShare;
            if (chance <= most || ctx.OneShot($"{fall.Id}-go-{npc.Id.Value}-{ctx.CurrentMs}").NextDouble() >= chance) continue;
            (best, most) = (npc, chance);
        }
        if (best is null) return;
        Put(world, fall with { Seeker = best.Id.Value, SeekMs = ctx.CurrentMs });
        Wake(world, best);
    }

    /// <summary>A vontade menos o medo, de −1 a 1: a curiosidade e a generosidade contra a cautela e os nervos.</summary>
    private static double Will(Personality p) => (p.Openness + p.Altruism - p.RiskAversion - (100 - p.EmotionalStability)) / 200.0;

    /// <summary>Pode decidir ir agora: crescido, acordado, de pé, dono do próprio corpo e do próprio tempo. O corpo que o jogador conduz só vai se ele for.</summary>
    /// <param name="onTheWay">Quem está a caminho de outra coisa também pode.</param>
    /// <param name="asleep">Quem dorme também: levanta para isso.</param>
    internal static bool Free(WorldState world, Npc npc, long now, bool onTheWay = false, bool asleep = false) =>
        npc.IsAlive && Present(npc) && npc.ControllerId is null && npc.ControlledAction is null && npc.BodyTask is null
        && (asleep || npc.CurrentAction != ActionType.Sleep) && (onTheWay || npc.CurrentAction != ActionType.Travel)
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) != LifeStage.Child
        && 100 - Math.Min(npc.HungerAt(now), npc.ThirstAt(now)) < world.NeedsRules.UrgencyThreshold
        && WaterFetch.CanFetch(world, npc)
        && world.Crime?.CaptivityOf(npc.Id.Value) is null
        && !Extraordinary.Realtime.PowerCombat.IsHeld(world, npc)
        && !(world.Careers is not null && Careers.CareerWork.IsAway(world, npc))
        && !Objects.Visits.Holds(world, npc) && !Objects.HomeHaulTrip.Holds(world, npc)
        && !Encounters.Carries(world, npc.Id.Value) && Of(world, npc.Id.Value) is null && StrandedChildren.Heading(world, npc) is null;

    private static void Wake(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds, at = world.FineTime ? now + 1 : (now / WorldMillis.PerHour + 1) * WorldMillis.PerHour;
        if (world.PendingWakeMsOf(npc.Id.Value) is not { } pending || pending > at) world.ReplaceNpcWakeAtMs(npc.Id.Value, at);
    }

    // ---- a ida ----

    /// <summary>A queda desta pessoa: a que ela vai buscar, a que leva nos braços ou, de quem veio nela, a própria.</summary>
    private static SkyFall? Of(WorldState world, long npc)
    {
        if (world.Sky?.Falls is not { } falls) return null;
        foreach (var f in falls)
            if (f.Stage is SkyFallStage.Waiting or SkyFallStage.Carried && (f.Seeker == npc || f.Npc == npc)) return f;
        return null;
    }

    private static CellCoord? PlaceOf(WorldState world, SkyFall fall) => fall.Npc is not { } id ? new CellCoord(fall.X, fall.Y)
        : world.FindNpc(new NpcId(id)) is { IsAlive: true } npc ? npc.CurrentLocation : null;

    /// <summary>#1191: quem leva esta pessoa nos braços, ou nulo; e quem esta pessoa leva.</summary>
    internal static Npc? CarrierOf(WorldState world, Npc npc) => Of(world, npc.Id.Value) is { Stage: SkyFallStage.Carried, Npc: { } carried, Seeker: { } by } && carried == npc.Id.Value
        ? world.FindNpc(new NpcId(by)) : null;

    internal static Npc? CarriedBy(WorldState world, Npc npc) => Of(world, npc.Id.Value) is { Stage: SkyFallStage.Carried, Npc: { } carried } && carried != npc.Id.Value
        ? world.FindNpc(new NpcId(carried)) : null;

    /// <summary>#1191: o que caiu do céu e ainda está ali, à espera de quem foi buscar.</summary>
    internal static bool Awaits(WorldState world, long leaving) => world.Sky?.Falls?.Any(f => f.Stage == SkyFallStage.Waiting && f.Leaving == leaving) == true;

    /// <summary>Para onde esta pessoa vai por causa de uma queda; nulo = nenhuma a leva a lugar nenhum.</summary>
    internal static CellCoord? Heading(WorldState world, Npc npc)
    {
        if (Of(world, npc.Id.Value) is not { } fall) return StrandedChildren.Heading(world, npc) ?? Multiverse.Guardians.Heading(world, npc); // #201: ou por causa de uma pequena que ficou só
        if (fall.Stage == SkyFallStage.Waiting) return fall.Seeker == npc.Id.Value ? PlaceOf(world, fall) : null;
        return fall.House is { } house ? world.FindHousehold(new HouseholdId(house))?.Location : null;
    }

    /// <summary>O alvo da ida, para a intenção que o cliente mostra: o que caiu, ou a casa.</summary>
    internal static string? Target(WorldState world, Npc npc) => Of(world, npc.Id.Value) is not { } fall ? StrandedChildren.Target(world, npc) ?? Multiverse.Guardians.Target(world, npc)
        : fall is { Stage: SkyFallStage.Carried, House: { } house } ? string.Create(CultureInfo.InvariantCulture, $"household:{house}")
        : fall.Leaving is { } leaving ? string.Create(CultureInfo.InvariantCulture, $"leaving:{leaving}")
        : string.Create(CultureInfo.InvariantCulture, $"site:{fall.X},{fall.Y}");

    /// <summary>Quem caiu e ainda não chegou a uma casa: fica onde está, com a fome, a sede e o frio correndo.</summary>
    internal static bool Holds(WorldState world, Npc npc) => Of(world, npc.Id.Value) is { } fall && fall.Npc == npc.Id.Value;

    /// <summary>Nos braços de quem o leva, quem foi achado anda junto: a mesma perna de viagem.</summary>
    internal static void Ride(WorldState world, TickContext ctx, Npc npc)
    {
        bool carried = Of(world, npc.Id.Value) is { Stage: SkyFallStage.Carried };
        if (carried && Of(world, npc.Id.Value) is { Seeker: { } by } && world.FindNpc(new NpcId(by)) is { CurrentAction: ActionType.Travel, TravelLegTo: { } to } walker
            && walker.CurrentLocation == npc.CurrentLocation)
        {
            if (npc.CurrentAction != ActionType.Travel) npc.SetCurrentActionAtMs(ActionType.Travel, walker.ActionStartedAtMs);
            npc.SetTravelLeg(to, walker.TravelLegEndMs);
        }
        else if (npc.CurrentAction != ActionType.Idle) npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, ctx.CurrentMs + (carried && world.FineTime ? WorldMillis.PerHour / 60 : WorldMillis.PerHour));
    }

    /// <summary>A cada chegada e a cada despertar de quem vai: se já está lá, acontece.</summary>
    internal static void Settle(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Stranded is not null) StrandedChildren.Settle(world, ctx, npc); // #201
        if (Of(world, npc.Id.Value) is not { } fall || fall.Seeker != npc.Id.Value) return;
        if (Heading(world, npc) is not { } to)
        {
            if (fall.Stage == SkyFallStage.Carried) Strangers.Found(world, ctx, fall, npc); // a casa acabou: escolhe outra
            return;
        }
        bool there = to == npc.CurrentLocation || fall.Stage == SkyFallStage.Carried && PlayerGround.BuildingIdAt(world, to) is { } home && PlayerGround.BuildingIdAt(world, npc.CurrentLocation) == home;
        if (!there) return;
        if (fall.Stage == SkyFallStage.Carried) Strangers.Deliver(world, ctx, fall, npc);
        else if (fall.Npc is not null) Strangers.Found(world, ctx, fall, npc);
        else if (fall.Leaving is { } leaving) Leavings.Collect(world, ctx, npc, leaving, "achado");
    }

    /// <summary>Achou quem caiu e o leva: vai até a casa a pé, com ele.</summary>
    internal static void Carry(WorldState world, TickContext ctx, SkyFall fall, Npc finder, Npc caregiver, string bond)
    {
        Put(world, fall with { Stage = SkyFallStage.Carried, Seeker = finder.Id.Value, SeekMs = ctx.CurrentMs, House = caregiver.Household!.Value.Value, Caregiver = caregiver.Id.Value, Bond = bond });
        Wake(world, finder);
        Wake(world, world.FindNpc(new NpcId(fall.Npc!.Value))!);
        Settle(world, ctx, finder);
    }

    internal static void Close(WorldState world, SkyFall fall) => Put(world, fall with { Stage = SkyFallStage.Done, Seeker = null });

    /// <summary>A pedra foi recolhida, por quem foi buscá-la ou por quem passou: de quem é agora, com a queda como causa.</summary>
    internal static void OnCollected(WorldState world, TickContext ctx, Npc npc, long leavingId, long itemId)
    {
        foreach (var fall in world.Sky?.Falls ?? [])
        {
            if (fall.Leaving != leavingId || fall.Artifact is not { } artifact) continue;
            Extraordinary.Realtime.PowerArrivals.Picked(world, ctx, npc, artifact, itemId, fall.Event);
            Close(world, fall);
            return;
        }
    }

    // ---- o jogador ----

    /// <summary>Quem caiu e está ao alcance da mão de <paramref name="npc"/>, se ele não leva já alguém.</summary>
    internal static SkyFall? Within(WorldState world, Npc npc, CellCoord at)
    {
        foreach (var f in world.Sky?.Falls ?? [])
            if (f is { Stage: SkyFallStage.Waiting, Npc: not null } && PlaceOf(world, f) is { } cell && Math.Max(Math.Abs(cell.X - at.X), Math.Abs(cell.Y - at.Y)) <= 1)
                return Of(world, npc.Id.Value) is null ? f : null;
        return null;
    }

    /// <summary>O jogador andou: quem ele leva nos braços vai junto, e à porta de casa entra.</summary>
    internal static void WalkedBy(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Stranded is not null) StrandedChildren.Settle(world, ctx, npc); // #201: a pequena que ele achou, que já foi com ele
        if (Of(world, npc.Id.Value) is not { Stage: SkyFallStage.Carried, Npc: { } carried } fall || fall.Seeker != npc.Id.Value) return;
        world.FindNpc(new NpcId(carried))!.MoveTo(npc.CurrentLocation, ctx.CurrentTick);
        Settle(world, ctx, npc);
    }

    // ---- quem olha de fora ----

    /// <summary>#1181: o que alguém deste mundo sabe do céu: quem vem de outro mundo ninguém espera; a chegada só se conhece depois da queda. O que
    /// se vê antes é a luz (<see cref="CraftSights"/>).</summary>
    public static IReadOnlyList<CosmosEvent> Known(IReadOnlyList<CosmosEvent> events, long nowMs) =>
        [.. events.Where(e => e.Kind != CosmosEventKind.Arrival || e.StartMs <= nowMs)];

    /// <summary>A mesma janela de <see cref="CosmosEvents.Window"/>, com o que só o mundo sabe: onde cai, o que ficou no chão e as pedras.</summary>
    public static IReadOnlyList<CosmosEvent> Window(WorldState world, long from, long to, Predicate<CosmosEventKind>? wanted)
    {
        var cosmos = world.Cosmos!;
        var events = cosmos.Events.Window(from, to, wanted, world.Sky?.Orders).ToList();
        for (int i = 0; i < events.Count; i++)
        {
            var e = events[i];
            if (e.Kind == CosmosEventKind.Arrival && (world.Sky?.Falls ?? []).Find(f => CosmosEvents.ArrivalId(f.Id) == e.Id) is { } came) events[i] = e with { Data = e.Data with { Cell = [came.X, came.Y], LeavingId = came.Leaving } };
            else if (e is { Kind: CosmosEventKind.Impact or CosmosEventKind.Arrival, Lat: { } lat, Lon: { } lon } && SkyDamage.CellOf(world, cosmos.World.RadiusKm, lat, lon) is { } hit)
                events[i] = e with { Data = e.Data with { Cell = [hit.X, hit.Y] } };
        }
        if (wanted is not null && !wanted(CosmosEventKind.Fall)) return events;
        foreach (var f in world.Sky?.Falls ?? [])
        {
            if (f.Kind != CosmosEventKind.Fall || f.AtMs < from || f.AtMs >= to) continue;
            var (azimuth, altitude) = cosmos.Events.Entry(f.Id);
            var (lat, lon) = SkyDamage.At(world, SkyDamage.Site(world), cosmos.World.RadiusKm, new CellCoord(f.X, f.Y));
            double? size = CosmosEvents.SizeM(world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == f.Artifact)?.Parts);
            events.Add(new CosmosEvent(f.Id, f.Kind, cosmos.WorldBodyId, f.AtMs, f.AtMs, lat, lon, 0, new CosmosEventData
            {
                PeakMs = f.AtMs,
                DiameterM = size,
                CraterKm = cosmos.Events.PitKm(size),
                EntryAzimuthDeg = azimuth,
                EntryAltitudeDeg = altitude,
                Cell = [f.X, f.Y],
                LeavingId = f.Stage == SkyFallStage.Done ? null : f.Leaving,
            }));
        }
        events.Sort((a, b) => a.StartMs != b.StartMs ? a.StartMs.CompareTo(b.StartMs) : string.CompareOrdinal(a.Id, b.Id));
        return events;
    }
}
