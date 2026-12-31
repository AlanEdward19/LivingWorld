using System.Globalization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Crafts;

/// <summary>#218: a casa muda com o que se inventa, <c>Monthly</c>. Cada família dona da casa faz a conta do que cada parte refeita com a
/// técnica da cidade vale para ela contra o que custa, e a que vê vantagem encomenda a reforma (obra paga, dentro da casa em uso). Uma
/// vez por ano, a cidade em que alguém hábil mora tenta o que ninguém sabe ainda: a primeira obra custa mais, e é dela pronta que nasce
/// a tecnologia, que se espalha entre cidades pelo caminho das outras (<see cref="PavingTechniqueSystem"/>). Só faz quem ainda tem alguém com mão para isso.</summary>
[LivingCapability("BUILDING_CRAFTS", Events = [WorldEventKind.BuildingImproved], Consumers = ["population.mortality", "cities.squalor", "population.dwelling", "inspector.building"])]
[RunsAfter(typeof(OpenHouseSystem))]
public sealed class BuildingCraftSystem : ISimulationSystem
{
    public const string SystemName = "cities-building-crafts";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    /// <summary>A reforma que uma família faria: a parte, o nível, quanto sobra depois de pagar e o que muda na planta.</summary>
    internal readonly record struct Plan(BuildingPart Part, int Level, string Tech, double Net, double Cost, long Hours, long Units, int Floors);

    /// <summary>Uma casa e o que ela sente: gente, lugar e sujeira de agora (lida uma vez por casa).</summary>
    internal readonly record struct Home(Household Household, Building Building, int People, int Floors, double Harshness, double Squalor);

    public void Tick(WorldState world, TickContext ctx)
    {
        if (BuildingCraft.RulesOf(world) is not { } rules) return;
        long month = ctx.CurrentTick / world.Calendar.HoursPerMonth;
        bool newYear = month % world.Calendar.MonthsPerYear == 0;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            double hand = BuildingCraft.HandOf(world, city.Id);
            bool knows = rules.Parts.Any(p => BuildingCraft.Known(world, rules, city.Id, p, hand).Level > 0);
            if (!knows && !newYear) continue;
            var homes = HomesOf(world, rules, city);
            if (homes.Count == 0) continue;
            if (newYear) Try(world, ctx, rules, city, homes, hand);
            if (knows) Renew(world, ctx, rules, city, homes, month, hand);
        }
    }

    internal static List<Home> HomesOf(WorldState world, BuildingCraftRules rules, City city)
    {
        var people = new Dictionary<BuildingId, (int Count, Household First)>();
        foreach (var h in world.Households)
        {
            if (h.IsEmpty || h.Dwelling is not { } d) continue;
            var had = people.GetValueOrDefault(d);
            people[d] = (had.Count + h.Members.Count, had.First is null || h.Id.Value < had.First.Id.Value ? h : had.First);
        }
        var busy = new HashSet<long>();
        foreach (var work in world.Ground!.Builds)
        {
            busy.Add(-1 - work.Household);
            busy.Add(work.Building);
        }
        var homes = new List<Home>();
        foreach (var (id, (count, host)) in people.OrderBy(p => p.Key.Value))
        {
            if (host.City != city.Id || host.PendingRelocationCity is not null || busy.Contains(-1 - host.Id.Value) || busy.Contains(id.Value)
                || world.FindBuilding(id) is not { UnderWork: null, Position: { } at } building || !CityOccupancy.IsDwelling(world, building.BuildingTypeId)
                || !HouseConsent.May(world, host, building)) continue;
            homes.Add(new Home(host, building, count, DwellingCapacity.FloorsOf(building), BuildingCraft.Harshness(world, rules, at),
                Math.Min(1, Quarter.HomeSqualor(world, host))));
        }
        return homes;
    }

    /// <summary>O que levar a parte ao nível daria a esta casa. Andar novo só entra na conta de quem está apertado e com parede que aguente.</summary>
    internal static Plan Weigh(WorldState world, BuildingCraftRules rules, Home home, BuildingPart part, int level, string tech, int extraPm = 0)
    {
        double now = home.Building.Fabric?.Of(part.Key) is { } made ? made.Level * BuildingCraft.Soundness(world, rules, made) : 0;
        var (hours, units, _) = BuildingCraft.CostOf(world, part, level);
        bool grows = part.Floors > 0 && home.Building.Shape is not null && home.Floors < BuildingShape.MaxFloors && home.Floors <= level * part.Floors
            && home.People > rules.CrowdPerFloor * home.Floors;
        double value = BuildingCraft.YearlyValue(world, rules, part with { Floors = grows ? part.Floors : 0 }, now, level, home.People, home.Floors, home.Harshness, home.Squalor);
        if (grows) (hours, units) = (hours + world.StreetRules.HouseHours / 2, units + world.StreetRules.HouseMaterialUnits / 2);
        hours = hours * (1000 + extraPm) / 1000;
        double gather = world.StreetRules.HouseMaterialUnits <= 0 ? 0 : units * (double)world.StreetRules.HouseGatherHours / world.StreetRules.HouseMaterialUnits;
        double cost = (hours + gather) * PavingDecision.DayWage(world) / Math.Max(1, world.StreetRules.CrewHoursPerDay);
        return new Plan(part, level, tech, value * world.StreetRules.PaybackYears - cost, cost, hours, units, grows ? 1 : 0);
    }

    /// <summary>A família tem com que começar: metade da obra a jornal, como na casa aberta (o resto é braço dela e de quem ajuda).</summary>
    private static bool CanPay(WorldState world, Household home, double cost) => PavingDecision.MeansOf(world, home.Id.Value) >= cost / 2;

    private static void Renew(WorldState world, TickContext ctx, BuildingCraftRules rules, City city, List<Home> homes, long month, double hand)
    {
        int room = 1 + homes.Count / 30; // quantas obras a cidade abre no mês: a mão de obra é a de todos
        foreach (var home in homes)
        {
            if (room == 0) return;
            if (world.FindNpc(home.Household.Head) is not { IsAlive: true } head || HasWork(world, home)) continue;
            Plan? best = null;
            foreach (var part in rules.Parts)
            {
                var (level, tech) = BuildingCraft.Known(world, rules, city.Id, part, hand);
                if (level == 0) continue;
                if (home.Building.Fabric?.Of(part.Key) is { } made && made.Level >= level
                    && BuildingCraft.Soundness(world, rules, made) * 1000 >= rules.RepairBelowPm) continue; // ainda boa
                var plan = Weigh(world, rules, home, part, level, tech);
                if (plan.Net > 0 && (best is not { } b || plan.Net > b.Net) && CanPay(world, home.Household, plan.Cost)) best = plan;
            }
            if (best is not { } pick) continue;
            double chance = rules.MonthlyChance * pick.Net / (pick.Net + pick.Cost) * (1 - head.Personality.RiskAversion / 200.0);
            if (ctx.DrawFor("building-craft", unchecked(home.Household.Id.Value * 1_000_003L + month)) >= chance) continue;
            Open(world, ctx, city, home, pick, null);
            room--;
        }
    }

    private static bool HasWork(WorldState world, Home home)
    {
        foreach (var work in world.Ground!.Builds)
            if (work.Household == home.Household.Id.Value || work.Building == home.Building.Id.Value) return true;
        return false;
    }

    /// <summary>Um nível acima do que a cidade sabe, na casa em que mais vale, se vale mesmo com a tentativa e o erro.</summary>
    private static void Try(WorldState world, TickContext ctx, BuildingCraftRules rules, City city, List<Home> homes, double hand)
    {
        foreach (var work in world.Ground!.Builds)
            if (work.City == city.Id.Value && work.Fit?.Trial is not null) return; // uma tentativa por vez
        CultureId? culture = null; // a de quem tem mais mão: é quem teria a ideia
        double top = -1;
        long inventor = long.MaxValue;
        var masters = new int[rules.Levels + 1]; // quantos têm habilidade para cada nível
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (!BuildingCraft.Able(world, npc, city.Id)) continue;
            double own = Math.Max(0, npc.Skills.Best());
            if (own > top || own == top && npc.Id.Value < inventor) (top, inventor, culture) = (own, npc.Id.Value, npc.Culture);
            for (int level = 1; level <= rules.Levels && own >= BuildingCraft.SkillFor(world, rules, level); level++) masters[level]++;
        }
        if (culture is not { } people) return;

        (Home Home, Plan Plan)? best = null;
        foreach (var part in rules.Parts)
        {
            int next = BuildingCraft.Known(world, rules, city.Id, part, hand).Level + 1;
            if (next > rules.Levels || masters[next] == 0) continue;
            foreach (var home in homes)
            {
                var plan = Weigh(world, rules, home, part, next, "", rules.TrialExtraPm);
                if (plan.Net <= 0 || (best is { } b && plan.Net <= b.Plan.Net) || !CanPay(world, home.Household, plan.Cost)) continue;
                best = (home, plan);
            }
        }
        if (best is not { } pick) return;

        int max = world.PavingRules.AxisMax;
        long year = ctx.CurrentTick / world.Calendar.HoursPerYear;
        var rng = ctx.OneShot($"building-{city.Id.Value}-{year}");
        int wanted = pick.Plan.Level;
        double chance = rules.IdeaPerMasterYear * masters[wanted] / (wanted * wanted) * pick.Plan.Net / (pick.Plan.Net + pick.Plan.Cost);
        if (rng.NextDouble() >= chance) return; // ninguém teve a ideia este ano
        int[] levels = [(int)Math.Min(max, pick.Plan.Net * max / (4 * Math.Max(1, pick.Plan.Cost))), 0, (int)Math.Min(max, hand * max / 100.0)];
        var axes = new int[levels.Length];
        for (int i = 0; i < axes.Length; i++)
            axes[i] = Math.Clamp(levels[i] + (int)Math.Floor(rng.NextDouble() * 5) - 2, 0, max);
        // o segundo eixo é o nível alcançado: a faixa dele começa em (nível − 1) · (máximo + 1) / níveis
        int low = ((pick.Plan.Level - 1) * (max + 1) + rules.Levels - 1) / rules.Levels;
        if (axes.Length > 1) axes[1] = Math.Clamp(low + (int)(rng.NextDouble() * 2), low, Math.Max(low, (pick.Plan.Level * (max + 1) - 1) / rules.Levels));
        string key = string.Join('.', axes);
        Open(world, ctx, city, pick.Home, pick.Plan with { Tech = key }, $"{people.Id.ToString(CultureInfo.InvariantCulture)}|{key}");
    }

    private static void Open(WorldState world, TickContext ctx, City city, Home home, Plan plan, string? trial)
    {
        var fit = new HouseFit { Why = trial is null ? "tecnica" : "tentativa", Part = plan.Part.Key, Level = plan.Level, Tech = plan.Tech, Trial = trial, Floors = plan.Floors };
        BuildWorks.OpenInside(world, ctx, city, home.Building, home.Household.Location, home.Household.Id.Value, home.Household.Head.Value, plan.Hours, plan.Units,
            fit, $"{home.Building.Id.Value}|{fit.Why}|{plan.Part.Key}|{plan.Level}|{plan.Tech}|{plan.Floors}");
    }
}
