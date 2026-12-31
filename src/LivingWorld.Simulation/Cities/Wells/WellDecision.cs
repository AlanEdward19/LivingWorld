using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Relief;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Wells;

/// <summary>A água de uma casa hoje: idas por ano, a fonte e as horas de cada ida (caminho, encher e fila).</summary>
internal readonly record struct WaterUse(Household Home, double TripsPerYear, WaterSource Source, double HoursPerTrip)
{
    public double HoursPerYear => TripsPerYear * HoursPerTrip;
}

/// <summary>Uma obra de água possível: o que é, onde, para quem, as horas e o material dela, e o que ela vale (horas poupadas no horizonte
/// menos o custo, em moeda).</summary>
internal readonly record struct WellPlan(WellKind Kind, CellCoord Cell, Household? Home, int DepthM, long Hours, int Material, double SavedHoursPerYear,
    long Cost, double Net);

/// <summary>#194: a decisão. Uma vez por mês, em cada cidade em que alguém sabe cavar, a obra de água que mais vale: a do quintal de uma casa
/// (ela paga e trabalha) ou a da cidade (o tesouro paga), quando as horas que deixam de ir em buscar água em
/// <see cref="StreetRules.PaybackYears"/> anos passam do que a obra custa. Uma por vez: quem sabe cavar é um.</summary>
internal static class WellDecision
{
    /// <summary>Lugares comparados para a obra da cidade.</summary>
    private const int PublicSpots = 12;

    public static void Monthly(WorldState world, TickContext ctx)
    {
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            if (Busy(world, city) || !WellTechnique.Knows(world, city.Id)) continue; // Best pula quem espera e a obra que ninguém faria
            if (Best(world, city) is { } plan) WellWorks.Open(world, ctx, city, plan);
        }
    }

    public static bool Busy(WorldState world, City city)
    {
        foreach (var work in world.Ground!.Builds)
            if (work.IsWater && work.City == city.Id.Value) return true;
        return false;
    }

    /// <summary>A água de cada casa da cidade agora, com a fila de quem divide a fonte. A casa longe de toda água conta com a ida que teria de
    /// fazer: é a que mais precisa do poço.</summary>
    public static List<WaterUse> UsesOf(WorldState world, CityId city)
    {
        var uses = new List<WaterUse>();
        var sharing = new Dictionary<CellCoord, int>();
        double tripsPerMember = world.Calendar.DaysPerMonth * (double)world.Calendar.MonthsPerYear / WellSources.TripUnits(world);
        foreach (var home in world.Households)
        {
            if (home.City != city || home.IsEmpty || home.IsHomeless) continue;
            var source = SourceOf(world, home);
            uses.Add(new(home, home.Members.Count * tripsPerMember, source, 0));
            sharing[source.Cell] = sharing.GetValueOrDefault(source.Cell) + 1;
        }
        for (int i = 0; i < uses.Count; i++)
            uses[i] = uses[i] with { HoursPerTrip = TripHours(world, uses[i].Source, sharing[uses[i].Source.Cell]) };
        return uses;
    }

    /// <summary>A fonte da casa; sem nenhuma ao alcance, a água da natureza por mais longe que esteja (<see cref="Nature"/>).</summary>
    public static WaterSource SourceOf(WorldState world, Household home) =>
        LivingWorld.Simulation.Economy.Supply.WaterFetch.SourceOf(world, home) ?? Nature(world, home);

    /// <summary>A água da natureza mais perto da casa, com as horas de verdade mesmo além do que alguém anda por dia; sem nenhuma no raio, o
    /// fim do alcance.</summary>
    public static WaterSource Nature(WorldState world, Household home)
    {
        var fetch = world.NaturalWaterRules.Fetch;
        return LivingWorld.Simulation.Economy.Supply.NaturalWaterSystem.NearestWater(world, home.Location, fetch.RadiusCells) is { } spring
            ? new(spring.Cell, StreetRoutes.CostOf(world, home.Location, spring.Cell).Cost, spring.Ticks, null, false)
            : new(home.Location, fetch.MaxWalkHours, fetch.MaxWalkHours, null, false);
    }

    private static double TripHours(WorldState world, WaterSource source, int sharing)
    {
        var rules = world.StreetRules.Wells!;
        if (source.Own) return rules.WellDrawHours;
        double draw = source.Well is null ? rules.SpringDrawHours : source.Well.Kind == WellKind.Fountain ? rules.SpoutDrawHours : rules.WellDrawHours;
        return Walk(world, source.Hours) + draw + rules.QueueHoursPerHouse * sharing;
    }

    /// <summary>Ida de mãos vazias e volta com o cântaro cheio.</summary>
    private static double Walk(WorldState world, double oneWay)
    {
        double kg = world.NaturalWaterRules.Fetch.VesselMl / 1000.0;
        return oneWay * (1 + LivingWorld.Simulation.Emergence.Mobility.LoadFactorOfKg(world.StreetRules, kg));
    }

    /// <summary>A obra que mais vale agora entre as que alguém faria; nula se nenhuma paga ou ninguém quer nenhuma.</summary>
    public static WellPlan? Best(WorldState world, City city)
    {
        var uses = UsesOf(world, city.Id);
        if (uses.Count == 0) return null;
        var ground = new WellGround(world);
        var plans = PublicPlans(world, city, uses, ground);
        var bounds = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
        foreach (var use in uses)
            if (Private(world, city, ground, bounds, use) is { } plan) plans.Add(plan);
        return FirstDoable(world, city, plans);
    }

    /// <summary>Das obras que pagam, a que mais vale entre as que têm quem as faça (<see cref="WellWorks.HasHands"/>).</summary>
    private static WellPlan? FirstDoable(WorldState world, City city, List<WellPlan> plans)
    {
        foreach (var plan in plans.OrderByDescending(p => p.Net)) // estável: no empate, a primeira achada
            if (WellWorks.HasHands(world, WellWorks.Draft(city, plan))) return plan;
        return null;
    }

    // ---------------------------------------------------------------- o do quintal

    /// <summary>O poço no quintal desta casa, se ela tem quintal, não tem poço nem outra obra, e o que ele dá paga a obra (as horas dela contam
    /// pelo valor da hora: quem cava o próprio poço deixa de fazer outra coisa). Ele dá as horas que ninguém mais gasta na água e a água limpa
    /// em casa, pelo mesmo peso que a sujeira do lugar tem quando a família escolhe onde morar (<c>BuildWorks.QuarterYearly</c>).</summary>
    public static WellPlan? Private(WorldState world, City city, WellGround ground, LivingWorld.Domain.Cities.Spatial.CityBounds bounds, WaterUse use)
    {
        var rules = world.StreetRules.Wells!;
        if (use.Source.Own || use.Home.Dwelling is not { } dwelling || WellSources.OfBuilding(world, dwelling.Value) is not null) return null;
        if (!BuildWorks.CanOrder(world, use.Home)) return null; // só crianças em casa: ninguém encomenda
        double saved = use.TripsPerYear * (use.HoursPerTrip - rules.WellDrawHours);
        foreach (var other in world.Ground!.Builds) if (other.Household == use.Home.Id.Value) return null;
        if (WellWorks.Waiting(world, city.Id.Value, dwelling.Value)) return null;
        if (world.FindBuilding(dwelling) is not { UnderWork: null } house || YardCell(ground, house) is not { } cell) return null;
        var members = new List<Npc>();
        bool adult = false;
        foreach (var id in use.Home.Members)
            if (world.FindNpc(id) is { IsAlive: true } npc)
            {
                members.Add(npc);
                adult |= world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult;
            }
        if (!adult) return null;
        if (DepthAt(world, cell) is not { } depth) return null; // a água fica fundo demais para cavar à mão
        long hours = WellWorks.HoursLeftAt(world, cell, DigHours(world, cell, depth));
        int material = depth * rules.MaterialPerMeter;
        long cost = CostOf(world, hours, material);
        double clean = BuildWorks.QuarterYearly(world, city, bounds, members) * Quarter.YardWellRelief(world, house, cell) * world.StreetRules.PaybackYears;
        double net = Worth(world, saved) + clean - cost;
        return net > 0 ? new WellPlan(WellKind.Well, cell, use.Home, depth, hours, material, saved, cost, net) : null;
    }

    /// <summary>A célula do quintal mais longe da parede (menos sujeira de casa), livre (<see cref="WellGround.Free"/>) e só deste quintal; nula
    /// se não há nenhuma.</summary>
    private static CellCoord? YardCell(WellGround ground, Building house)
    {
        if (house.Position is not { } origin || house.CroftCells is not { } croft || croft <= 0) return null;
        var walls = BuildingFootprintGenerator.Generate(house).Select(c => new CellCoord(origin.X + c.Cell.X, origin.Y + c.Cell.Y)).ToArray();
        CellCoord? best = null;
        int far = -1;
        foreach (var at in WellGround.CroftOf(house, origin, croft))
        {
            if (!ground.Free(at, yards: 1)) continue;
            int d = int.MaxValue;
            foreach (var wall in walls) d = Math.Min(d, Math.Abs(wall.X - at.X) + Math.Abs(wall.Y - at.Y));
            if (d > far || (d == far && best is { } b && (at.Y < b.Y || (at.Y == b.Y && at.X < b.X)))) { best = at; far = d; }
        }
        return best;
    }

    // ---------------------------------------------------------------- o da cidade

    /// <summary>O poço ou o chafariz da cidade: o lugar, entre os que ficam perto de quem mais gasta com água, que mais tempo poupa a todos; o
    /// tesouro tem de poder pagar. O chafariz (água da nascente por cano) quando a técnica dá e ele vale mais que o poço.</summary>
    public static WellPlan? Public(WorldState world, City city, List<WaterUse> uses) =>
        FirstDoable(world, city, PublicPlans(world, city, uses, new WellGround(world)));

    /// <summary>As obras da cidade que pagam, uma por lugar e tipo.</summary>
    private static List<WellPlan> PublicPlans(WorldState world, City city, List<WaterUse> uses, WellGround ground)
    {
        var plans = new List<WellPlan>();
        var rules = world.StreetRules.Wells!;
        var fetching = uses.Where(u => !u.Source.Own).ToList();
        if (fetching.Count == 0 || WellWorks.Waiting(world, city.Id.Value, BuildWork.CityPays)) return plans;
        double upper = 0;
        foreach (var u in fetching) upper += u.HoursPerYear;
        if (Worth(world, upper) <= CostOf(world, (long)rules.BaseDepthM * rules.HoursPerMeter, 0)) return plans; // nem poupando tudo pagaria
        bool pipes = WellTechnique.KnowsPipes(world, city.Id);
        foreach (var cell in Spots(world, city, ground, fetching))
        {
            Consider(WellKind.Well, cell);
            if (pipes) Consider(WellKind.Fountain, cell);
        }
        return plans;

        void Consider(WellKind kind, CellCoord cell)
        {
            int depth = 0;
            long hours;
            int material;
            if (kind == WellKind.Well)
            {
                if (DepthAt(world, cell) is not { } reach) return;
                (depth, hours, material) = (reach, WellWorks.HoursLeftAt(world, cell, DigHours(world, cell, reach)), reach * rules.MaterialPerMeter);
            }
            else
            {
                if (SpringOf(world, cell) is not { } spring || !RunsDownTo(world, spring, cell)) return;
                int run = Math.Max(Math.Abs(spring.X - cell.X), Math.Abs(spring.Y - cell.Y));
                hours = rules.FountainHours + (long)run * rules.ConduitHoursPerCell;
                material = rules.FountainMaterial + (run * rules.ConduitMaterialPer10Cells + 9) / 10;
            }
            long cost = CostOf(world, hours, material);
            if (city.Treasury.Amount < cost) return;
            double draw = kind == WellKind.Well ? rules.WellDrawHours : rules.SpoutDrawHours;
            // quem passaria a tirar aqui: a casa para quem a ida fica mais curta; a fila de lá some e a daqui é a deles
            // #1466 (custo): quem já fica mais longe pelo piso do caminho não muda de fonte, e a rota dele até aqui nem é buscada
            double trips = 0, saved = 0;
            int gaining = 0;
            foreach (var use in fetching)
            {
                if (StreetRoutes.CostFloor(world, use.Home.Location, cell) >= use.Source.Hours) continue;
                double walk = StreetRoutes.CostOf(world, use.Home.Location, cell).Cost;
                if (walk >= use.Source.Hours) continue;
                saved += use.TripsPerYear * (use.HoursPerTrip - Walk(world, walk) - draw);
                trips += use.TripsPerYear;
                gaining++;
            }
            saved -= trips * rules.QueueHoursPerHouse * gaining;
            double net = Worth(world, saved) - cost;
            if (net > 0) plans.Add(new WellPlan(kind, cell, null, depth, hours, material, saved, cost, net));
        }
    }

    /// <summary>Lugares livres à beira da rua perto das casas que mais gastam com água, um por casa, das que mais gastam para as que menos.</summary>
    private static List<CellCoord> Spots(WorldState world, City city, WellGround ground, List<WaterUse> fetching)
    {
        var network = CityStreets.Of(world, city);
        var spots = new List<CellCoord>();
        int step = Math.Max(1, fetching.Count / PublicSpots);
        var ordered = fetching.OrderByDescending(u => u.HoursPerYear).ThenBy(u => u.Home.Id.Value).ToList();
        AddNear(city.Location); // o largo, onde todos passam
        for (int i = 0; i < ordered.Count && spots.Count < PublicSpots; i += step) AddNear(ordered[i].Home.Location);
        return spots;

        void AddNear(CellCoord from)
        {
            for (int r = 1; r <= 8; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        var at = new CellCoord(from.X + dx, from.Y + dy);
                        if (!BesideStreet(network, at) || !ground.Free(at, yards: 0)) continue;
                        if (!spots.Contains(at)) spots.Add(at);
                        return;
                    }
        }
    }

    private static bool BesideStreet(StreetNetwork network, CellCoord at) =>
        network.Contains(new(at.X + 1, at.Y)) || network.Contains(new(at.X - 1, at.Y))
        || network.Contains(new(at.X, at.Y + 1)) || network.Contains(new(at.X, at.Y - 1));

    // ---------------------------------------------------------------- contas

    /// <summary>Metros até a água e a coluna de água que o poço guarda (<see cref="WellRules.BaseDepthM"/>). Com relevo contínuo (#308), a terra
    /// seca de cima é a do lençol daquela célula, e nulo onde ele fica fundo demais para cavar à mão. Sem relevo, o nível da nascente mais perto, e
    /// mais fundo quanto mais alto o lugar está acima dela.</summary>
    public static int? DepthAt(WorldState world, CellCoord cell)
    {
        var rules = world.StreetRules.Wells!;
        if (world.Map.Geology is { } g)
            return rules.BaseDepthM + (int)Math.Ceiling(g.WaterTableM(cell)) is var deep && deep <= rules.MaxDepthM ? deep : null;
        int above = 0;
        if (SpringOf(world, cell) is { } spring && world.Map.TryGetCell(cell, out var here) && world.Map.TryGetCell(spring, out var there))
            above = Math.Max(0, here.Altitude - there.Altitude);
        return Math.Min(rules.MaxDepthM, rules.BaseDepthM + above * rules.DepthPerAltitudeM);
    }

    /// <summary>Horas de cavar até <paramref name="depth"/> metros: as da terra, e as da rocha tantas vezes mais quanto ela é mais dura que a
    /// terra, metro por metro, onde o mapa tem subsolo (#308).</summary>
    public static long DigHours(WorldState world, CellCoord cell, int depth)
    {
        int perMeter = world.StreetRules.Wells!.HoursPerMeter;
        if (world.Map.Geology is not { HasSubsoil: true } g) return (long)depth * perMeter;
        var ground = g.Spec.Rules.Subsoil!;
        double soil = ground.HardnessOf(RockKind.None), hours = 0;
        for (int m = 0; m < depth; m++) hours += perMeter * ground.HardnessOf(g.RockAt(cell, m + 0.5)) / soil;
        return (long)Math.Ceiling(hours);
    }

    /// <summary>A água da nascente chega ali pelo cano sem subir morro. Sem relevo contínuo, sempre.</summary>
    internal static bool RunsDownTo(WorldState world, CellCoord spring, CellCoord cell) =>
        world.Map.Geology is not { } g || g.HeightM(spring) >= g.HeightM(cell);

    private static CellCoord? SpringOf(WorldState world, CellCoord cell) =>
        LivingWorld.Simulation.Economy.Supply.NaturalWaterSystem.NearestWater(world, cell, world.NaturalWaterRules.Fetch.RadiusCells)?.Cell;

    /// <summary>O que as horas poupadas por ano valem no horizonte da obra, em moeda.</summary>
    public static double Worth(WorldState world, double savedPerYear) =>
        savedPerYear * world.StreetRules.PaybackYears * WellSources.HourValue(world);

    /// <summary>O que a obra custa: as horas dela e as de buscar o material (ninguém o dá de graça), no valor da hora.</summary>
    public static long CostOf(WorldState world, long hours, int material)
    {
        var rules = world.StreetRules;
        long gather = (long)rules.HouseGatherHours * material / Math.Max(1, rules.HouseMaterialUnits);
        return PavingDecision.CostOf(hours + gather, PavingDecision.DayWage(world), rules);
    }
}
