using System.Globalization;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Relief;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Climate;

/// <summary>#317: o vendaval hora a hora, tirado do caminho da tempestade (nada vai ao snapshot), e o que ele faz com quem está na rua. A decisão de
/// cada pessoa pergunta <see cref="Cover"/>; sem a regra, tudo sai na primeira linha.</summary>
internal static class Gales
{
    /// <summary>O vento da tempestade em cada hora do dia; a posição 0 é a última hora da véspera, e no fim vão as horas de amanhã que o aviso alcança
    /// (<see cref="GaleRules.WarningHours"/>). Nulo num dia sem vendaval.</summary>
    internal sealed record DayWind(long Day, double[]? Winds);

    public static GaleRules? RulesOf(WorldState world) =>
        world.WeatherOn ? world.ClimateRules.Weather!.Planet?.Atmosphere?.Storms?.Gale : null;

    /// <summary>O vento do vendaval nesta hora (m/s), ou 0 se não há vendaval agora.</summary>
    public static double WindNow(WorldState world) => WindAt(world, 0);

    /// <summary>O vendaval chegou nesta hora: na anterior ainda não soprava.</summary>
    public static bool BeginsNow(WorldState world) => WindNow(world) > 0 && WindAt(world, -1) == 0;

    /// <summary>O vento de que as pessoas se guardam: o do vendaval que sopra ou, com aviso, o do que chega na próxima hora (#966); 0 sem perigo.</summary>
    public static double Threat(WorldState world) =>
        Today(world) is not { } winds ? 0 : WindAt(world, winds, 0) is > 0 and var wind ? wind : RulesOf(world)!.WarningHours is null ? 0 : WindAt(world, winds, 1);

    /// <summary>Há vendaval de que se guardar, ou ele acabou nesta hora: quem está a caminho larga a ida e decide de novo de onde o corpo está.</summary>
    public static bool Unsettled(WorldState world) => Today(world) is not null && (Threat(world) > 0 || WindAt(world, -1) > 0);

    /// <summary>#966: ninguém muda de cidade com o vendaval soprando ou já avisado: a partida fica para outro dia.</summary>
    public static bool HoldsDepartures(WorldState world) =>
        WindNow(world) > 0 || RulesOf(world)?.WarningHours is { } hours && BlowsWithin(world, hours);

    /// <summary>O vento da hora <paramref name="hour"/> do mundo (de hoje ou de ontem) fere quem está na rua? A resposta é da hora, não de quando se pergunta.</summary>
    internal static bool Hurts(WorldState world, long hour)
    {
        if (RulesOf(world) is not { } rules || world.Weather is null) return false;
        long day = hour / world.Calendar.HoursPerDay;
        int at = (int)(hour % world.Calendar.HoursPerDay) + 1;
        var winds = world.GaleDay is not { } known ? OfDay(world, rules, day)
            : known.Day == day ? known.Winds
            : known.Day == day + 1 && at == world.Calendar.HoursPerDay ? known.Winds is { } next ? [.. new double[at], next[0]] : null
            : OfDay(world, rules, day);
        return winds is not null && winds[at] >= Math.Max(rules.WindMs, rules.HurtMs);
    }

    private static double WindAt(WorldState world, int offset) =>
        Today(world) is { } winds ? WindAt(world, winds, offset) : 0;

    private static double WindAt(WorldState world, double[] winds, int offset) =>
        winds[world.CurrentDate.TotalHours % world.Calendar.HoursPerDay + 1 + offset] is var wind && wind >= RulesOf(world)!.WindMs ? wind : 0;

    /// <summary>As horas de hoje, se em alguma delas (ou na última de ontem) sopra vendaval; nulo nos outros dias, e antes de o tempo do dia sair.</summary>
    private static double[]? Today(WorldState world)
    {
        if (RulesOf(world) is not { } rules || world.Weather is not { } ledger) return null;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        if (ledger.Day != day) return null;
        if (world.GaleDay is not { } known || known.Day != day) world.GaleDay = known = new DayWind(day, OfDay(world, rules, day));
        return known.Winds;
    }

    private static double[]? OfDay(WorldState world, GaleRules rules, long day) =>
        world.ClimateRules.Weather!.Site is { } site && PlanetClimates.Of(world) is { } planet
            ? PlanetStorms.WindsFrom(planet.WeatherFor(world.Calendar), site, day * world.Calendar.HoursPerDay - 1, world.Calendar.HoursPerDay + 1 + (rules.WarningHours ?? 0), rules.WindMs) : null;

    /// <summary>Está na rua: em viagem, na lida do campo (ou ainda nele depois do turno) ou numa célula sem prédio. Quem saiu do mapa (no turno, na loja) não conta.</summary>
    public static bool InTheOpen(WorldState world, Npc npc)
    {
        if (npc.IsAway || world.Careers is not null && Careers.CareerWork.IsAway(world, npc)) return false;
        if (npc.CarriedBy is not null && Population.Family.ChildCare.OnTheWayWith(world, npc) is not null) return true; // #201: na rua com quem a leva
        return npc.CurrentAction == ActionType.Travel || !BuildingGroundIndex.Covered(world, npc.CurrentLocation) || AtOpenPost(world, npc)
            || npc.CurrentAction == ActionType.Work && WorksInTheOpen(world, npc);
    }

    /// <summary>O lugar é o prédio da oficina, mas o corpo está no posto fora da planta dele: o canteiro da lavoura.</summary>
    public static bool AtOpenPost(WorldState world, Npc npc) =>
        npc.Interior is { Floor.Value: 0 } && npc.CurrentAction != ActionType.Travel && PlayerGround.InsideBuilding(world, npc) is null;

    private static bool WorksInTheOpen(WorldState world, Npc npc) =>
        npc.Employer is not { } id || world.FindWorkplace(id) is not { } place || place.Location != npc.CurrentLocation || WorkStands.IsField(place);

    /// <summary>O que a pessoa faz no lugar de <paramref name="chosen"/> por causa do vendaval; nulo se ele não muda nada. Quem está na rua corre para o
    /// abrigo; quem trabalha debaixo de teto segue; os outros voltam para casa enquanto o vento não fere e, depois, não saem de onde estão (quem quer
    /// a cama dorme ali mesmo). Só quem está à beira de morrer de fome ou de sede enfrenta o vento.</summary>
    public static ActionType? Cover(WorldState world, Npc npc, ActionType wanted, ActionType chosen, long now)
    {
        double wind = Threat(world);
        if (wind == 0 || !Shelters(world, npc, now)) return null;
        bool outdoorWork = chosen == ActionType.Work && WorksInTheOpen(world, npc);
        if (chosen == ActionType.Work && !outdoorWork) return null;
        if (RefugeOf(world, npc, wind) is not null) return ActionType.Travel;
        bool leaves = chosen == ActionType.Travel || outdoorWork;
        return !leaves || !BuildingGroundIndex.Covered(world, npc.CurrentLocation) ? null : wanted == ActionType.Sleep ? ActionType.Sleep : ActionType.Idle;
    }

    /// <summary>Para onde corre quem viaja no vendaval; nulo sem vendaval, já abrigado ou sem abrigo a que se chegue a pé. A ida em curso não muda de
    /// destino no meio (quem muda para e parte de onde está: <see cref="Unsettled"/>).</summary>
    public static CellCoord? RefugeFor(WorldState world, Npc npc)
    {
        if (!Unsettled(world) || !DecidesAlone(npc)) return null;
        if (npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } heading && heading != npc.CurrentLocation) return heading;
        return Threat(world) is > 0 and var wind && Shelters(world, npc, world.CurrentDate.TotalHours) ? RefugeOf(world, npc, wind) : null;
    }

    private static bool DecidesAlone(Npc npc) => npc.ControllerId is null && npc.ControlledAction is null;

    /// <summary>Quem obedece ao vendaval: todos, menos quem está à beira de morrer de fome ou de sede e quem sai por alguém da casa que está. A criança
    /// ou o doente de cama por quem alguém sai espera em casa.</summary>
    public static bool Shelters(WorldState world, Npc npc, long now)
    {
        if (!DecidesAlone(npc)) return false;
        var goes = Provider(world, npc, now);
        return goes != npc && (goes is not null && NeedsCare(world, npc) || !Dying(npc.HungerAt(now)) && !Dying(npc.ThirstAt(now)));
    }

    private static bool Dying(int level) => 100 - level >= WaterFetch.StarvingDeficit;

    /// <summary>Uma criança ou um doente de cama da casa está à beira de morrer do que a despensa não tem: quem vai buscar é o morador de menor id que
    /// pode sair (e, para a comida, pagar ou, na carestia, comer da cozinha do celeiro); nulo se ninguém precisa ou ninguém pode.</summary>
    private static Npc? Provider(WorldState world, Npc npc, long now)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home || home.Members.Count < 2) return null;
        bool noFood = home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)) < 1;
        bool noWater = home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.WaterResourceId)) < 1;
        if (!noFood && !noWater) return null;
        bool hungry = false, thirsty = false;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true, IsAway: false } member && NeedsCare(world, member))
            {
                hungry |= noFood && Dying(member.HungerAt(now));
                thirsty |= noWater && Dying(member.ThirstAt(now));
            }
        if (!hungry && !thirsty) return null;
        Npc? goes = null;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true, IsAway: false } member && DecidesAlone(member) && !NeedsCare(world, member) && !world.IsHeld(id) // #165: o preso não sai
                && (thirsty || member.Wallet.Amount >= 1 || DearthKitchen.Calls(world, member, now) is not null) && (goes is null || member.Id.Value < goes.Id.Value))
                goes = member;
        return goes;
    }

    private static bool NeedsCare(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == Domain.Population.Body.LifeStage.Child || Health.SickBehavior.IsBedridden(world, npc.Id);

    /// <summary>Quem chega ao abrigo que não é a sua casa fica no piso livre menos cheio do prédio, não na célula da porta com todos os outros.</summary>
    public static void OnArrived(WorldState world, Npc npc, CellCoord at)
    {
        if (Threat(world) == 0 || npc.ControllerId is not null || npc.Interior is not null || HomeLocation(world, npc) == at
            || BuildingGroundIndex.Covering(world, at) is not { } building) return;
        SpreadOut(world, npc, at, building);
    }

    // à parte de OnArrived: a lambda aloca ao entrar no método, e toda chegada passa por lá, com ou sem vendaval
    private static void SpreadOut(WorldState world, Npc npc, CellCoord at, Building building)
    {
        var free = BuildingOccupancySystem.OverflowSpots(building, world.ObjectCatalog);
        if (free.Count == 0) return;
        var taken = new Dictionary<(int, CellCoord), int>();
        foreach (var other in world.AliveNpcIndex.LocatedAt(at))
            if (other.Interior is { } inside && inside.Building == building.Id)
                taken[(inside.Floor.Value, inside.LocalCell)] = taken.GetValueOrDefault((inside.Floor.Value, inside.LocalCell)) + 1;
        var spot = free.MinBy(s => taken.GetValueOrDefault((s.Floor, s.Cell)));
        InteriorEntry.TryEnter(world, npc, building.Id, new FloorLevel(spot.Floor), spot.Cell);
    }

    /// <summary>No vendaval, quem está dentro de um prédio e não saiu a caminho fica nele, no lugar em que está.</summary>
    public static bool KeepsInside(WorldState world, Npc npc) =>
        Threat(world) > 0 && npc.IsAlive && npc.CurrentAction != ActionType.Travel && !AtOpenPost(world, npc) && BuildingGroundIndex.Covered(world, npc.CurrentLocation);

    private static CellCoord? HomeLocation(WorldState world, Npc npc) =>
        npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home ? home.Location : null;

    /// <summary>A própria casa, se fica a poucos minutos (<see cref="GaleRules.HomeWalkMinutes"/>); senão, para quem está na rua, o teto mais perto:
    /// ela ou a oficina com prédio mais perto (empate: a casa, depois a de menor id).</summary>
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
        Today(world) is { } winds && winds.Skip(1).Take(world.Calendar.HoursPerDay).Max() >= RulesOf(world)!.WindMs ? RulesOf(world)!.CropLoss : 0;

    /// <summary>A hora do vendaval: antes dele, o aviso; quando chega (ou na hora anterior, com aviso), acorda quem está na rua; nas seguintes, fere
    /// parte de quem ficou.</summary>
    public static void Hour(WorldState world, TickContext ctx, GaleRules rules)
    {
        double wind = WindNow(world);
        if (rules.WarningHours is { } warning && wind == 0 && WindAt(world, warning) is > 0 and var coming && !BlowsWithin(world, warning - 1))
            ctx.LogEvent(WorldEventKind.GaleWarning, string.Create(CultureInfo.InvariantCulture, $"{Math.Round(coming * 10)}|{warning}"), GaleSystem.SystemName);
        if (!Unsettled(world)) return;
        var alive = world.AliveNpcIndex.Alive;
        if (wind == 0 && Threat(world) > 0) // chega na próxima hora: quem está na rua se recolhe
        {
            Wake(world, alive.Where(n => n.IsAlive && InTheOpen(world, n)));
            return;
        }

        if (wind == 0) // acabou agora: quem ainda corria para o abrigo decide de novo
        {
            if (rules.WarningHours is { } ahead && !BlowsWithin(world, ahead)) LogPassed(world, ctx, rules);
            Wake(world, alive.Where(n => n.IsAlive && n.CurrentAction == ActionType.Travel));
            return;
        }

        if (BeginsNow(world))
        {
            var caught = alive.Where(n => n.IsAlive && InTheOpen(world, n)).ToList();
            Wake(world, caught);
            ctx.LogEvent(WorldEventKind.GaleBegan, string.Create(CultureInfo.InvariantCulture, $"{Math.Round(wind * 10)}|{caught.Count}"), GaleSystem.SystemName);
            return;
        }

        double chance = rules.HurtChance(wind);
        if (chance <= 0) return;
        List<Npc>? dying = null, blown = null;
        foreach (var npc in alive)
        {
            if (!npc.IsAlive || !InTheOpen(world, npc) || world.Rng.DrawFor("gale-hurt", unchecked(npc.Id.Value * 1_000_003L + ctx.CurrentTick)) >= chance) continue;
            ctx.LogEvent(WorldEventKind.GaleInjury, string.Create(CultureInfo.InvariantCulture, $"{npc.Id.Value}|{Math.Round(wind * 10)}|{rules.HurtHealth}"), GaleSystem.SystemName);
            if (npc.Health <= rules.HurtHealth) (dying ??= []).Add(npc);
            else
            {
                npc.SetHealth(npc.Health - rules.HurtHealth);
                if (world.Players.Impact is not null) (blown ??= []).Add(npc);
            }
        }
        if (blown is not null) foreach (var npc in blown) LivingWorld.Simulation.Players.Impacts.Gust(world, ctx, npc, wind); // #1191: a rajada que feriu foi a que derrubou
        if (dying is null) return;
        foreach (var npc in dying) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "vendaval");
    }

    private static bool BlowsWithin(WorldState world, int hours)
    {
        for (int h = 1; h <= hours; h++) if (WindAt(world, h) > 0) return true;
        return false;
    }

    /// <summary>#966: a notícia do fim: quantas horas soprou e o maior vento, contados para trás no caminho da tempestade (até três dias).</summary>
    private static void LogPassed(WorldState world, TickContext ctx, GaleRules rules)
    {
        const int Back = 72;
        var winds = PlanetStorms.WindsFrom(PlanetClimates.Of(world)!.WeatherFor(world.Calendar), world.ClimateRules.Weather!.Site!, world.CurrentDate.TotalHours - Back, Back, rules.WindMs)!;
        int hours = 0;
        double peak = 0;
        while (hours < Back && winds[Back - 1 - hours] >= rules.WindMs) peak = Math.Max(peak, winds[Back - 1 - hours++]);
        ctx.LogEvent(WorldEventKind.GalePassed, string.Create(CultureInfo.InvariantCulture, $"{Math.Round(peak * 10)}|{hours}"), GaleSystem.SystemName);
    }

    private static void Wake(WorldState world, IEnumerable<Npc> people)
    {
        var awake = new HashSet<long>(world.NpcWakeBatch.Select(n => n.Id.Value));
        foreach (var npc in people)
            if (npc.ControllerId is null && awake.Add(npc.Id.Value)) world.AddNpcWake(npc);
    }
}

/// <summary>#317: a hora do vendaval, antes da decisão das pessoas. Sem a regra (<see cref="GaleRules"/>), sai na primeira linha.</summary>
[LivingCapability("WEATHER", Events = [WorldEventKind.GaleBegan, WorldEventKind.GaleInjury, WorldEventKind.GaleWarning, WorldEventKind.GalePassed], Consumers = ["behavior.decision", "health", "economy.crop"])]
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
