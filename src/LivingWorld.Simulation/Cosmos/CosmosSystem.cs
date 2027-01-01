using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cosmos;

/// <summary>#688 (ADR-0067): o que o céu faz no mundo. Uma vez por ano calcula a janela seguinte (<see cref="CosmosEvents.Window"/>) e anota só
/// o que se vê ou se sente daqui; no dia, agenda e aplica. Mundo sem o bloco sai na primeira linha; com o bloco e o céu calmo, a conta é uma por ano.</summary>
[LivingCapability("COSMOS", Events = [WorldEventKind.SkySign, WorldEventKind.AsteroidImpact, WorldEventKind.HouseDestroyed, WorldEventKind.BuildingWrecked, WorldEventKind.GridFailure, WorldEventKind.WorldEnded,
    WorldEventKind.DistantWorldEnded, WorldEventKind.StrangerFell, WorldEventKind.StrangerFound, WorldEventKind.StrangerRaised, WorldEventKind.StrangerLost],
    Consumers = ["climate.temperature", "population.mortality", "population.psyche", "cities.construction", "objects.lighting", "history.facts",
        "population.family", "population.body"])]
public sealed class CosmosSystem : ISimulationSystem
{
    public const string SystemName = "cosmos";
    private const string Sign = "sign", Strike = "strike", Storm = "storm", Rays = "rays", End = "end", Clear = "clear";
    internal const string Ended = "ended", Fall = "fall";

    /// <summary>Quanto do futuro cada conta agenda.</summary>
    private const long HorizonMs = (long)(360 * CosmosEvents.DayMs);

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.Cosmos is not { } cosmos) return;
        long now = ctx.CurrentMs, day = cosmos.DayMs;
        if (world.Sky?.Ozone is not null) SkyDamage.Sunburn(world, ctx); // #739
        if (world.Sky is not { } known || known.ScannedToMs <= now + day * (cosmos.Rules.Events.Exodus is null ? 1 : Landings.AheadDays)) // #697: o lugar da queda se sabe antes também na virada
        {
            bool first = world.Sky is null;
            // a primeira conta pega também o dia em que o mundo nasceu
            long from = world.Sky?.ScannedToMs ?? (now <= day ? 0 : now), to = Math.Max(from, now) + HorizonMs;
            world.SkyBook().ScannedToMs = to;
            Plan(world, cosmos, from, to, first);
        }

        // #697: o lugar da queda fica certo antes dela
        foreach (var date in world.Sky!.Agenda?.TakeWhile(d => d.AtMs < now + Landings.AheadDays * day).Where(d => d.Payload.StartsWith(Fall + "|", StringComparison.Ordinal)).ToList() ?? [])
            if (date.Payload.Split('|') is var due && Landings.Find(world, due[3]) is null && Coming(world, cosmos, due) is { } who) Strangers.Aim(world, ctx, cosmos, who);

        // só o que é de hoje entra no agendador do mundo
        while (world.Sky!.Agenda is [var next, ..] && next.AtMs < now + day)
        {
            ctx.ScheduleEventAtMs(Math.Max(now, next.AtMs), SystemName, next.Payload);
            var sky = world.SkyBook();
            sky.Agenda!.RemoveAt(0);
            if (sky.Agenda.Count == 0) sky.Agenda = null;
        }
    }

    /// <summary>#697: marca na agenda o que ainda vai acontecer a quem já chegou.</summary>
    internal static void Later(WorldState world, long atMs, string what, Castaway who)
    {
        var agenda = world.SkyBook().Agenda ??= [];
        agenda.Add(Date(atMs, what, who));
        world.SkyBook().Agenda = [.. agenda.OrderBy(d => d.AtMs).ThenBy(d => d.Payload, StringComparer.Ordinal)];
    }

    private static SkyDate Date(long atMs, string what, Castaway who) => new(atMs, Payload(what, who));
    private static string Payload(string what, Castaway who) => $"{what}|{CosmosEventKind.Arrival}|{who.EndMs}|{who.Id}|0";

    /// <summary>Quem a data anuncia; nulo quando uma ordem mudou a viagem depois dela marcada.</summary>
    private static Castaway? Coming(WorldState world, CosmosWorld cosmos, string[] p) =>
        long.Parse(p[2], CultureInfo.InvariantCulture) is var at ? cosmos.Events.Castaways(at, at + 1, world.Sky?.Orders).FirstOrDefault(c => c.Id == p[3]) : null;

    /// <summary>#1179: uma ordem mudou a viagem: sai a chegada que se esperava e entra a nova, se cai no que já foi agendado.</summary>
    internal static void Reschedule(WorldState world, TickContext ctx, CosmosWorld cosmos, Castaway who)
    {
        var sky = world.SkyBook();
        sky.Falls?.RemoveAll(f => f.Id == who.Id && f.Stage == SkyFallStage.Coming);
        if (sky.Falls is { Count: 0 }) sky.Falls = null;
        sky.Agenda?.RemoveAll(d => d.Payload.Split('|') is var p && p[0] == Fall && p[3] == who.Id);
        if (sky.Agenda is { Count: 0 }) sky.Agenda = null;
        if (!who.Arrives || who.EndMs >= sky.ScannedToMs) return;
        // a conta do dia já passou: o que chega antes da próxima vai direto ao agendador, se já não está lá (a ordem pode não mudar a hora)
        if (who.EndMs < ctx.CurrentMs + cosmos.DayMs)
        {
            string fall = Payload(Fall, who);
            if (world.Scheduler.Snapshot().All(e => e.Payload != fall)) ctx.ScheduleEventAtMs(who.EndMs, SystemName, fall);
        }
        else Later(world, who.EndMs, Fall, who);
    }

    private static string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);

    private static void Plan(WorldState world, CosmosWorld cosmos, long from, long to, bool first)
    {
        var rules = cosmos.Rules.Events;
        var (lat, lon) = SkyDamage.Site(world);
        var dates = new List<SkyDate>(world.Sky!.Agenda ?? []);
        void At(long ms, string what, CosmosEvent e, double strength) => dates.Add(new SkyDate(ms, $"{what}|{e.Kind}|{e.StartMs}|{e.Id}|{Num(strength)}"));

        foreach (var e in cosmos.Events.Window(from, to, k => k is not (CosmosEventKind.MeteorShower or CosmosEventKind.Arrival or CosmosEventKind.Impact or CosmosEventKind.WorldEnd)))
        {
            var (at, strength) = Seen(cosmos, e, lat, lon);
            if (strength > 0 && at >= from && at < to) At(at, Sign, e, strength);
            if (e.Kind == CosmosEventKind.SolarStorm && e.StartMs >= from && e.Magnitude >= rules.Storms.BlackoutNt && Math.Abs(lat) >= rules.Storms.BlackoutMinLatDeg)
                At(e.StartMs, Storm, e, 0);
            if (e.Kind == CosmosEventKind.Supernova && e.StartMs >= from && e.StartMs < to && Radiation(rules, e) > 0) At(e.StartMs, Rays, e, 0); // #739
        }

        // quem avisa antes se procura mais longe: o aviso pode cair nesta janela e a queda, anos depois
        foreach (var e in cosmos.Events.Window(from, to + cosmos.Events.LongestWarningMs, k => k is CosmosEventKind.Impact or CosmosEventKind.WorldEnd))
        {
            bool doom = e.Kind == CosmosEventKind.WorldEnd;
            if (doom && e.BodyId != cosmos.WorldBodyId && e.BodyId != cosmos.Home.Id) continue; // longe daqui: não muda o mundo
            // o que já se via quando a conta começou é visto agora
            long seen = Math.Max(first ? from : 0, e.Data.WarningMs ?? e.StartMs);
            if (seen >= from && seen < to && e.StartMs - seen >= cosmos.DayMs && (doom || e.Data.CoolingC > 0 || e.Magnitude >= 1)) At(seen, Sign, e, rules.Omens.Approaching);
            if (e.StartMs >= from && e.StartMs < to) At(e.StartMs, doom ? End : Strike, e, 0);
        }

        // #697: quem foge de um mundo que acaba e vem parar neste
        foreach (var c in cosmos.Events.Castaways(from, to, world.Sky.Orders)) dates.Add(Date(c.EndMs, Fall, c));

        if (dates.Count > 0) world.SkyBook().Agenda = [.. dates.OrderBy(d => d.AtMs).ThenBy(d => d.Payload, StringComparer.Ordinal)];
    }

    /// <summary>#739: quanto do ozônio uma supernova leva daqui.</summary>
    private static double Radiation(CosmosEventRules rules, CosmosEvent e) =>
        e.Data.DistanceLy is { } far ? (rules.Supernovae.Radiation ?? NovaRadiation.Usual).LossAt(far) : 0;

    /// <summary>Quando e com que força o evento marca quem vive no lugar do mundo; força 0 = dali não se vê, ou ninguém repara.</summary>
    private static (long AtMs, double Strength) Seen(CosmosWorld cosmos, CosmosEvent e, double lat, double lon)
    {
        var o = cosmos.Rules.Events.Omens;
        switch (e.Kind)
        {
            case CosmosEventKind.SolarEclipse when e.Data.Type != "partial" || e.Magnitude >= o.MinSunCovered:
                {
                    var (at, covered) = Eclipses.SeenFrom(cosmos.Home, cosmos.World, e, lat, lon);
                    return (at, covered < o.MinSunCovered || o.MinSunCovered >= 1 && covered < 1 ? 0
                        : o.SolarEclipse * (covered >= 1 ? 1 : 0.5 * (covered - o.MinSunCovered) / Math.Max(1e-9, 1 - o.MinSunCovered)));
                }
            case CosmosEventKind.LunarEclipse when e.Data.Type == "total" && cosmos.Home.Find(e.Data.SourceId!) is { } moon:
                {
                    var up = HomePlanet.SurfaceNormal(cosmos.World.Spin, lat, lon, e.Data.PeakMs);
                    return (e.Data.PeakMs, up.Dot(moon.Orbit.PositionKm(e.Data.PeakMs)) > 0 ? o.LunarEclipse : 0);
                }
            case CosmosEventKind.Comet: return (e.Data.PeakMs, e.Magnitude <= o.BrightMagnitude ? o.Comet : 0);
            case CosmosEventKind.Supernova: return (e.StartMs, e.Magnitude <= o.BrightMagnitude ? o.Supernova : 0);
            case CosmosEventKind.SolarStorm: return (e.Data.PeakMs, Math.Abs(lat) >= e.Data.AuroraLatDeg ? o.Aurora : 0);
            default: return (e.StartMs, 0);
        }
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.Cosmos is not { } cosmos || evt.Payload?.Split('|') is not { Length: 5 } p) return;
        if (p[0] == Clear)
        {
            SkyDamage.ClearDust(world);
            return;
        }
        if (!Enum.TryParse<CosmosEventKind>(p[1], out var kind)) return;
        long start = long.Parse(p[2], CultureInfo.InvariantCulture);
        if (p[0] == Landings.WatchKind)
        {
            Landings.Watch(world, ctx, p[3]);
            return;
        }
        if (p[0] is Fall or Ended)
        {
            if (Coming(world, cosmos, p) is not { } who) return;
            if (p[0] == Ended) Strangers.End(world, ctx, who);
            else if (Landings.Find(world, who.Id) is null or { Stage: SkyFallStage.Coming, Event: null }) Strangers.Fall(world, ctx, cosmos, who);
            return;
        }
        // o evento não se guarda: a mesma janela o devolve igual
        if (cosmos.Events.Window(start, start + 1, k => k == kind).FirstOrDefault(e => e.Id == p[3]) is not { } e) return;
        var rules = cosmos.Rules.Events;
        switch (p[0])
        {
            case Sign:
                double strength = double.Parse(p[4], CultureInfo.InvariantCulture);
                ctx.LogEvent(WorldEventKind.SkySign, $"{e.Id}|{kind}|{(int)Math.Round(strength * 1000)}", SystemName);
                SkyDamage.Feel(world, ctx.CurrentTick, LifeEventKind.SkySign, rules.Omens.Sign, rules.Omens, _ => strength);
                break;
            case Strike:
                if (SkyDamage.Strike(world, ctx, cosmos, e) is { } clean) ctx.ScheduleEventAtMs(clean, SystemName, $"{Clear}||||");
                break;
            case Rays:
                SkyDamage.Irradiate(world, e, Radiation(rules, e));
                break;
            case End:
                SkyDamage.Doom(world, ctx, e);
                break;
            case Storm:
                double share = e.Magnitude / rules.Storms.BlackoutNt, hours = rules.Storms.BlackoutHours * share * share;
                if (SkyDamage.Blackout(world, ctx.CurrentMs, hours)) ctx.LogEvent(WorldEventKind.GridFailure, $"{e.Id}|{Num(e.Magnitude)}|{Num(hours)}", SystemName);
                break;
        }
    }
}
