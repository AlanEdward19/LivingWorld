using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#674: gente dentro do quintal cercado dos outros, lida do mesmo lote que o cliente desenha (<see cref="CityStreets.LotOf"/>):
/// lavradores com posto no quintal ou no caminho da porta de outra casa, células de quintal que são trilha e caminhos de quem viaja que
/// atravessam o quintal de onde não saem nem aonde vão.</summary>
public sealed class YardStats
{
    /// <summary>Célula de quintal cercado -> prédio dono.</summary>
    public Dictionary<CellCoord, long> Yards { get; } = [];
    /// <summary>Célula do caminho da porta à rua -> prédio dono.</summary>
    public Dictionary<CellCoord, long> FrontPaths { get; } = [];

    public int FarmHands, HandsInYards, HandsOnFrontPaths, TrailCells, Travellers, CrossingTravellers, StandingInYards;
    public HashSet<long> YardsWorked { get; } = [];

    public static YardStats Of(WorldState world)
    {
        var stats = new YardStats();
        foreach (var city in world.ActiveCities())
            foreach (var (building, origin, croft) in CityStreets.Placed(world, city))
            {
                var lot = CityStreets.LotOf(world, city, building, origin, croft);
                foreach (var cell in lot.Croft) stats.Yards.TryAdd(cell, building.Id.Value);
                foreach (var cell in lot.FrontPath) stats.FrontPaths.TryAdd(cell, building.Id.Value);
            }
        return stats;
    }

    /// <summary>Soma o retrato de agora: quem lavra, quem viaja e quem está parado no quintal dos outros; as trilhas contam as de agora.</summary>
    public YardStats Sample(WorldState world)
    {
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive) continue;
            long home = npc.Household is { } h && world.FindHousehold(h) is { Dwelling: { } d } ? d.Value : -1;
            if (npc.CurrentAction == ActionType.Work && npc.Interior is { Floor.Value: 0 } inside && npc.Employer is { } e
                && world.FindWorkplace(e) is { } place && WorkStands.IsField(place) && inside.Building == place.Building)
            {
                FarmHands++;
                var at = PlayerGround.PoseOf(world, npc);
                if (Yards.TryGetValue(at, out long yard) && yard != home && yard != inside.Building.Value) { HandsInYards++; YardsWorked.Add(yard); }
                if (FrontPaths.TryGetValue(at, out long path) && path != home && path != inside.Building.Value) HandsOnFrontPaths++;
            }
            else if (npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is { } to && to != npc.CurrentLocation)
            {
                Travellers++;
                if (Crosses(StreetRoutes.PathOf(world, npc.CurrentLocation, to))) CrossingTravellers++;
            }
            else if (npc.Interior is null && Yards.TryGetValue(npc.CurrentLocation, out long where) && where != home) StandingInYards++;
        }
        TrailCells = world.ActiveCities().SelectMany(c => CityStreets.RoadsOf(world, c)).Select(r => r.Cell).Distinct().Count(Yards.ContainsKey);
        return this;
    }

    /// <summary>O caminho passa por um quintal em que não começa nem termina.</summary>
    public bool Crosses(IReadOnlyList<CellCoord> path)
    {
        long from = Yards.GetValueOrDefault(path[0], -1), to = Yards.GetValueOrDefault(path[^1], -1);
        foreach (var cell in path)
            if (Yards.TryGetValue(cell, out long yard) && yard != from && yard != to) return true;
        return false;
    }

    /// <summary>As idas de todo dia (casa ao trabalho, à água e às lojas, ida e volta): quantas são, quantas atravessam quintal alheio, a soma
    /// das horas e a mais longa.</summary>
    public (int Routes, int Crossing, double Cost, double Longest) DailyRoutes(WorldState world)
    {
        int routes = 0, crossing = 0;
        double cost = 0, longest = 0;
        void Add(CellCoord from, CellCoord to)
        {
            if (from == to) return;
            routes++;
            if (Crosses(StreetRoutes.PathOf(world, from, to))) crossing++;
            double c = StreetRoutes.CostOf(world, from, to).Cost;
            cost += c;
            longest = Math.Max(longest, c);
        }
        foreach (var home in world.Households.OrderBy(h => h.Id.Value))
        {
            if (home.IsEmpty || home.IsHomeless) continue;
            foreach (var place in world.Workplaces)
                if (!place.Closed && place.City == home.City) { Add(home.Location, place.Location); Add(place.Location, home.Location); }
            if (LivingWorld.Simulation.Economy.Supply.NaturalWaterSystem.NearestWater(world, home.Location, 80) is { } water)
            {
                Add(home.Location, water.Cell);
                Add(water.Cell, home.Location);
            }
        }
        return (routes, crossing, cost, longest);
    }

    public string Line(string label) => string.Create(CultureInfo.InvariantCulture,
        $"{label} quintais={Yards.Count} lavradores={FarmHands} noQuintal={HandsInYards} quintaisLavrados={YardsWorked.Count} noCaminhoDaPorta={HandsOnFrontPaths} trilhaNoQuintal={TrailCells} viagens={Travellers} atravessam={CrossingTravellers} paradosNoQuintal={StandingInYards}");
}
