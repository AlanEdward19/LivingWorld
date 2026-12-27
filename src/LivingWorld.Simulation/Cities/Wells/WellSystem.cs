using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>#194: o poço vive, <c>Daily</c>: a água mina conforme a condição dele e a água da região (a estiagem seca o raso antes do fundo), a
/// escora e a borda se gastam, quem é dono conserta se vale, e o que ninguém cuida perde vazão até sumir. Uma vez por mês o dono decide quem
/// pode tirar água e cada cidade que sabe cavar decide a próxima obra (<see cref="WellDecision"/>). Sem poço e sem técnica, não faz nada.</summary>
[LivingCapability("WELLS", Events = [WorldEventKind.WellDried, WorldEventKind.WellRefilled, WorldEventKind.WellAbandoned],
    Consumers = ["behavior.water-fetch", "health.environment", "economy.wallet"])]
public sealed class WellSystem : ISimulationSystem
{
    public const string SystemName = "wells";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    /// <summary>A regra vale neste mundo: poço ligado, rua de verdade e a ida de verdade à água.</summary>
    internal static bool On(WorldState world) =>
        world.StreetsOn && world.StreetRules.Wells is not null && LivingWorld.Simulation.Economy.Supply.WaterFetch.On(world);

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!On(world)) return;
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        bool month = day % world.Calendar.DaysPerMonth == 0;
        if (WellSources.Any(world))
        {
            Water(world, ctx);
            if (month && WellSources.Any(world)) Care(world, ctx); // o último pode ter caído agora mesmo
        }
        if (month && world.Technologies.Count > 0) WellDecision.Monthly(world, ctx);
    }

    /// <summary>A água e o desgaste de um dia, em ordem de id.</summary>
    private static void Water(WorldState world, TickContext ctx)
    {
        var rules = world.StreetRules.Wells!;
        var wells = world.Ground!.Wells!;
        int perYear = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
        int trip = WellSources.TripUnits(world);
        bool changed = false;
        for (int i = 0; i < wells.Count; i++)
        {
            var well = wells[i];
            bool fountain = well.Kind == WellKind.Fountain;
            well.DecayRest += fountain ? rules.FountainDecayPmPerYear : rules.WellDecayPmPerYear;
            well.Condition = Math.Max(0, well.Condition - well.DecayRest / perYear);
            well.DecayRest %= perYear;
            if (well.Condition == 0)
            {
                Event(ctx, WorldEventKind.WellAbandoned, well, "sem-cuidado");
                wells.RemoveAt(i--);
                changed = true;
                continue;
            }
            well.Level = Math.Min(fountain ? rules.FountainCapacity : rules.WellCapacity, well.Level + InflowPerDay(world, well));
            // seca (e o evento) sem um cântaro; volta quando enche dois: ninguém vai e volta de um poço que pinga
            if (well.Level < trip)
            {
                if (well.Dry && well.DriedLogged) continue;
                changed |= !well.Dry;
                well.Dry = well.DriedLogged = true;
                Event(ctx, WorldEventKind.WellDried, well, SpringShare(world, well) < 1 ? "estiagem" : well.Condition < rules.RepairBelowPm ? "sem-cuidado" : "uso");
            }
            else if (well.Dry && well.Level >= 2L * trip)
            {
                well.Dry = false;
                changed = true;
                if (well.DriedLogged) Event(ctx, WorldEventKind.WellRefilled, well, "");
                well.DriedLogged = false;
            }
        }
        if (wells.Count == 0) world.Ground.Wells = null;
        if (changed) WellSources.Changed(world);
        else world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    /// <summary>Quanto mina num dia: a vazão cheia × a condição × a água da região.</summary>
    internal static long InflowPerDay(WorldState world, Well well)
    {
        var rules = world.StreetRules.Wells!;
        int full = well.Kind == WellKind.Fountain ? rules.FountainUnitsPerDay : rules.WellUnitsPerDay;
        return (long)(full * (well.Condition / 1000.0) * SpringShare(world, well));
    }

    /// <summary>A parte da água da região que chega ao fundo dele (0–1): o chafariz corre com a nascente; o poço seca abaixo do ponto da
    /// profundidade dele.</summary>
    private static double SpringShare(WorldState world, Well well)
    {
        double yield = WeatherNow.SpringYield(world, well.Cell);
        if (well.Kind == WellKind.Fountain) return yield;
        double dryAt = DryPoint(world, well);
        return Math.Clamp((yield - dryAt) / Math.Max(0.01, 1 - dryAt), 0, 1);
    }

    /// <summary>A parte da água da região abaixo da qual este poço seca: quanto mais fundo, menor. Com relevo contínuo (#308) só conta o que ele tem
    /// abaixo do lençol: a terra seca que se cava no alto não guarda água.</summary>
    internal static double DryPoint(WorldState world, Well well)
    {
        var rules = world.StreetRules.Wells!;
        double below = world.Map.Geology is { } g ? Math.Max(0, well.DepthM - g.WaterTableM(well.Cell)) : well.DepthM;
        return Math.Max(0, rules.DryAtSurface - rules.DryPerMeter * below);
    }

    /// <summary>O mês do dono: quem pode tirar água e o conserto do que gastou.</summary>
    private static void Care(WorldState world, TickContext ctx)
    {
        var rules = world.StreetRules.Wells!;
        bool changed = false;
        Dictionary<Guid, List<WaterUse>>? uses = null;
        foreach (var well in world.Ground!.Wells!.ToList())
        {
            changed |= Decide(world, well);
            if (well.Condition >= rules.RepairBelowPm || world.FindActiveCity(new CityId(well.City)) is not { } city || WellDecision.Busy(world, city)) continue;
            uses ??= [];
            if (!uses.TryGetValue(well.City, out var here)) uses[well.City] = here = WellDecision.UsesOf(world, city.Id);
            WellWorks.TryRepair(world, ctx, city, well, here);
        }
        if (changed) WellSources.Changed(world);
    }

    /// <summary>Quem pode tirar: o da cidade é de todos; o do quintal é o dono que decide pela generosidade dele e pela água que tem (com o
    /// poço baixo, só a casa). Casa vazia: ninguém para dizer não. Verdadeiro se mudou.</summary>
    internal static bool Decide(WorldState world, Well well)
    {
        var rules = world.StreetRules.Wells!;
        var (access, price) = (WellAccess.Free, 0L);
        if (WellSources.Owner(world, well) is { } home && world.FindNpc(home.Head) is { IsAlive: true } head)
        {
            int giving = head.Personality.Altruism;
            bool low = well.Level < Math.Max(2L * WellSources.TripUnits(world), (long)home.Members.Count * world.NaturalWaterRules.DaysOfSupply)
                && InflowPerDay(world, well) < 2L * WellSources.TripUnits(world);
            access = giving < rules.PrivateAltruism || low ? WellAccess.Private : giving < rules.FreeAltruism ? WellAccess.Paid : WellAccess.Free;
            if (access == WellAccess.Paid)
                price = Math.Max(1, Streets.PavingDecision.DayWage(world) * rules.PricePmOfDayWage / 1000);
        }
        if (well.Access == access && well.Price == price) return false;
        (well.Access, well.Price) = (access, price);
        return true;
    }

    private static void Event(TickContext ctx, WorldEventKind kind, Well well, string reason) =>
        ctx.LogEvent(kind, $"{well.Id}|{well.City}|{(well.Kind == WellKind.Fountain ? "chafariz" : "poco")}|{well.X}|{well.Y}|{reason}",
            sourceSystem: SystemName, causeEventId: well.EventId > 0 ? well.EventId : null);
}
