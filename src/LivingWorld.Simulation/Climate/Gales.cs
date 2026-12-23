using System.Globalization;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Climate;

/// <summary>#317: o vendaval hora a hora, tirado do caminho da tempestade (nada vai ao snapshot), e o que ele faz com quem está na rua. A decisão de
/// cada pessoa pergunta <see cref="Cover"/>; sem a regra, tudo sai na primeira linha.</summary>
internal static class Gales
{
    /// <summary>O vento da tempestade em cada hora do dia; a posição 0 é a última hora da véspera. Nulo num dia sem vendaval.</summary>
    private sealed record DayWind(long Day, double[]? Winds);

    private static readonly ConditionalWeakTable<WorldState, DayWind> Days = new();

    public static GaleRules? RulesOf(WorldState world) =>
        world.WeatherOn ? world.ClimateRules.Weather!.Planet?.Atmosphere?.Storms?.Gale : null;

    /// <summary>O vento do vendaval nesta hora (m/s), ou 0 se não há vendaval agora.</summary>
    public static double WindNow(WorldState world) => WindAt(world, 0);

    /// <summary>O vendaval chegou nesta hora: na anterior ainda não soprava.</summary>
    public static bool BeginsNow(WorldState world) => WindNow(world) > 0 && WindAt(world, -1) == 0;

    private static double WindAt(WorldState world, int offset) =>
        Today(world) is { } winds && winds[world.CurrentDate.TotalHours % world.Calendar.HoursPerDay + 1 + offset] is var wind && wind >= RulesOf(world)!.WindMs ? wind : 0;

    /// <summary>As horas de hoje, se em alguma delas (ou na última de ontem) sopra vendaval; nulo nos outros dias, e antes de o tempo do dia sair.</summary>
    private static double[]? Today(WorldState world)
    {
        if (RulesOf(world) is not { } rules || world.Weather is not { } ledger) return null;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        if (ledger.Day != day) return null;
        if (!Days.TryGetValue(world, out var known) || known.Day != day) Days.AddOrUpdate(world, known = new DayWind(day, OfDay(world, rules, day)));
        return known.Winds;
    }

    private static double[]? OfDay(WorldState world, GaleRules rules, long day)
    {
        if (world.ClimateRules.Weather!.Site is not { } site || PlanetClimates.Of(world) is not { } planet) return null;
        var weather = planet.WeatherFor(world.Calendar);
        var winds = new double[world.Calendar.HoursPerDay + 1];
        double strongest = 0;
        for (int h = 0; h < winds.Length; h++)
            strongest = Math.Max(strongest, winds[h] = PlanetStorms.WindAt(weather, site, day * world.Calendar.HoursPerDay + h - 1));
        return strongest >= rules.WindMs ? winds : null;
    }

    /// <summary>Está na rua: em viagem, na lida do campo ou numa célula sem prédio. Quem saiu do mapa (no turno, na loja) não conta.</summary>
    public static bool InTheOpen(WorldState world, Npc npc)
    {
        if (npc.IsAway || world.Careers is not null && Careers.CareerWork.IsAway(world, npc)) return false;
        return npc.CurrentAction == ActionType.Travel || !BuildingGroundIndex.Covered(world, npc.CurrentLocation)
            || npc.CurrentAction == ActionType.Work && WorksInTheOpen(world, npc);
    }

    private static bool WorksInTheOpen(WorldState world, Npc npc) =>
        npc.Employer is not { } id || world.FindWorkplace(id) is not { } place || place.Location != npc.CurrentLocation || WorkStands.IsField(place);

    /// <summary>O que a pessoa faz no lugar de <paramref name="chosen"/> por causa do vendaval; nulo se ele não muda nada. Quem está na rua corre para o
    /// abrigo; quem trabalha debaixo de teto segue; os outros voltam para casa enquanto o vento não fere e, depois, não saem de onde estão (quem quer
    /// a cama dorme ali mesmo). Só quem está à beira de morrer de fome ou de sede enfrenta o vento.</summary>
    public static ActionType? Cover(WorldState world, Npc npc, ActionType wanted, ActionType chosen, long now)
    {
        double wind = WindNow(world);
        if (wind == 0 || !Shelters(world, npc, now)) return null;
        bool outdoorWork = chosen == ActionType.Work && WorksInTheOpen(world, npc);
        if (chosen == ActionType.Work && !outdoorWork) return null;
        if (RefugeOf(world, npc, wind) is not null) return ActionType.Travel;
        bool leaves = chosen == ActionType.Travel || outdoorWork;
        return !leaves || !BuildingGroundIndex.Covered(world, npc.CurrentLocation) ? null : wanted == ActionType.Sleep ? ActionType.Sleep : ActionType.Idle;
    }

    /// <summary>Para onde corre quem viaja no vendaval; nulo sem vendaval, já abrigado ou sem abrigo a que se chegue a pé.</summary>
    public static CellCoord? RefugeFor(WorldState world, Npc npc) =>
        WindNow(world) is > 0 and var wind && Shelters(world, npc, world.CurrentDate.TotalHours) ? RefugeOf(world, npc, wind) : null;

    private static bool Shelters(WorldState world, Npc npc, long now) =>
        npc.ControllerId is null && npc.ControlledAction is null && 100 - Math.Min(npc.HungerAt(now), npc.ThirstAt(now)) < WaterFetch.StarvingDeficit;

    /// <summary>A própria casa, se fica a poucos minutos (<see cref="GaleRules.HomeWalkMinutes"/>); senão, para quem está na rua, o teto mais perto:
    /// ela ou qualquer oficina com prédio (empate: a casa, depois a de menor id).</summary>
    private static CellCoord? RefugeOf(WorldState world, Npc npc, double wind)
    {
        var rules = RulesOf(world)!;
        var from = npc.CurrentLocation;
        bool covered = BuildingGroundIndex.Covered(world, from);
        if (covered && wind >= rules.HurtMs) return null;
        CellCoord? best = null;
        long bestDistance = long.MaxValue;
        void Consider(CellCoord cell)
        {
            long dx = cell.X - from.X, dy = cell.Y - from.Y, distance = dx * dx + dy * dy;
            if (distance < bestDistance && BuildingGroundIndex.Covered(world, cell) && RestPlaceResolver.IsReachable(world.Map, from, cell))
                (best, bestDistance) = (cell, distance);
        }
        if (npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home)
        {
            if (covered && home.Location == from) return null;
            Consider(home.Location);
            if (best is { } own && Mobility.TravelMs(world, npc, from, own, BodyMechanic.MovementCostMultiplier(world, npc)) <= rules.HomeWalkMinutes * WorldMillis.PerHour / 60) return own;
        }
        if (covered) return null;
        foreach (var place in world.Workplaces) if (place.Building is not null) Consider(place.Location);
        return best;
    }

    /// <summary>A parte do grão em pé que o vendaval de hoje deita (0 num dia sem ele).</summary>
    public static double CropLoss(WorldState world) =>
        Today(world) is { } winds && winds.Skip(1).Max() >= RulesOf(world)!.WindMs ? RulesOf(world)!.CropLoss : 0;

    /// <summary>A hora do vendaval: quando chega, avisa e acorda quem está na rua; nas seguintes, fere parte de quem ficou.</summary>
    public static void Hour(WorldState world, TickContext ctx, GaleRules rules)
    {
        double wind = WindNow(world);
        if (wind == 0) return;
        var alive = world.AliveNpcIndex.Alive;
        if (BeginsNow(world))
        {
            var awake = new HashSet<long>(world.NpcWakeBatch.Select(n => n.Id.Value));
            int caught = 0;
            foreach (var npc in alive)
            {
                if (!npc.IsAlive || !InTheOpen(world, npc)) continue;
                caught++;
                if (npc.ControllerId is null && awake.Add(npc.Id.Value)) world.AddNpcWake(npc);
            }
            ctx.LogEvent(WorldEventKind.GaleBegan, string.Create(CultureInfo.InvariantCulture, $"{Math.Round(wind * 10)}|{caught}"), GaleSystem.SystemName);
            return;
        }

        double chance = rules.HurtChance(wind);
        if (chance <= 0) return;
        List<Npc>? dying = null;
        foreach (var npc in alive)
        {
            if (!npc.IsAlive || !InTheOpen(world, npc) || world.Rng.DrawFor("gale-hurt", unchecked(npc.Id.Value * 1_000_003L + ctx.CurrentTick)) >= chance) continue;
            ctx.LogEvent(WorldEventKind.GaleInjury, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{Math.Round(wind * 10)}|{rules.HurtHealth}"), GaleSystem.SystemName);
            if (npc.Health <= rules.HurtHealth) (dying ??= []).Add(npc);
            else npc.SetHealth(npc.Health - rules.HurtHealth);
        }
        if (dying is null) return;
        foreach (var npc in dying) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "vendaval");
    }
}

/// <summary>#317: a hora do vendaval, antes da decisão das pessoas. Sem a regra (<see cref="GaleRules"/>), sai na primeira linha.</summary>
[LivingCapability("WEATHER", Events = [WorldEventKind.GaleBegan, WorldEventKind.GaleInjury], Consumers = ["behavior.decision", "health", "economy.crop"])]
public sealed class GaleSystem : ISimulationSystem
{
    public const string SystemName = "gale";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (Gales.RulesOf(world) is { } rules) Gales.Hour(world, ctx, rules);
    }
}
