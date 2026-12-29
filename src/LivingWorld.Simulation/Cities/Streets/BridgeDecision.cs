using System.Globalization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Streets;

/// <summary>#184: a ponte nasce da volta que a água funda obriga a dar. Uma vez por mês a cidade soma as viagens do mês que deram essa volta, acha onde a
/// ponte serviria à mais andada e a faz se o tempo que ela poupa a todas paga a obra no mesmo horizonte do calçamento
/// (<see cref="StreetRules.PaybackYears"/>). Quem ainda não sabe fazer precisa de alguém hábil e gasta mais horas; pronta, a cidade aprendeu. A ponte é o
/// calçamento em cima d'água (<see cref="GroundLedger"/>): gasta, pede conserto e, sem ele, cai.</summary>
internal static class BridgeDecision
{
    /// <summary>A técnica no sistema de tecnologia; espalha-se por vínculo entre cidades, como a de calçar.</summary>
    public const string Category = "bridge";

    /// <summary>O tabuleiro de madeira anda e gasta como o cascalho.</summary>
    internal const GroundSurface Deck = GroundSurface.Gravel;

    internal readonly record struct Detour(CellCoord From, CellCoord To, int Trips);

    /// <summary>A viagem deu a volta na água funda (ou não chegaria sem uma ponte).</summary>
    internal static bool IsDetour(StreetRouteState state, StreetRoute route) => state.AnyDeep && !route.Internal && !route.Blocked && DeepWater.Cuts(state, route.A, route.B);

    internal static bool IsBridge(PavingWork work) => work.Bridge == true;

    internal static void Monthly(WorldState world, TickContext ctx, List<Detour> detours)
    {
        if (world.StreetRules.Crossing is not { } rules) return;
        var ground = world.Ground!;
        var state = StreetRoutes.StateOf(world);
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            if (ground.Works.Any(w => w.City == city.Id.Value)) continue; // uma obra por cidade por vez, como o calçamento
            if (BestSkill(world, city) < world.PavingRules.MinSkill) continue; // #1339: o saber é de quem sabe fazer; sem mão, nem ponte nova nem conserto
            if (state.AnyBridge && TryRepair(world, ctx, city, state, rules)) continue;
            if (detours.Count > 0) TryBuild(world, ctx, city, state, rules, detours);
        }
    }

    private static void TryBuild(WorldState world, TickContext ctx, City city, StreetRouteState state, RiverCrossingRules rules, List<Detour> detours)
    {
        bool knows = world.Technologies.Any(t => t.Category == Category && t.AdoptedBy.Contains(city.Id));
        if (!knows && !world.PavingRules.Enabled) return; // ninguém descobre técnica neste mundo
        var mine = detours.Where(d => Nearest(world, d.From) == city.Id)
            .OrderByDescending(d => d.Trips).ThenBy(d => (d.From.Y, d.From.X, d.To.Y, d.To.X)).ToList();
        if (mine.Count == 0) return;
        var span = SpanFor(world, state, rules, mine[0].From, mine[0].To);
        if (span is null || span.Count - 2 > rules.MaxCells) return;

        double saved = 0;
        foreach (var d in mine) saved += d.Trips * 12.0 * Math.Max(0, StreetRoutes.CostOf(world, d.From, d.To).Cost - Across(world, state, span, d.From, d.To));
        var (hours, material) = Job(world, city, rules, span.Count - 2, 1000);
        if (!knows) hours = hours * rules.FirstTrialPm / 1000;
        long day = PavingDecision.DayWage(world);
        double hourValue = (double)day / Math.Max(1, world.StreetRules.CrewHoursPerDay);
        if (saved * world.StreetRules.PaybackYears * hourValue < PavingDecision.CostOf(hours, day, world.StreetRules) + material.Units * material.Price) return;
        PavingDecision.Open(world, ctx, city, Deck, span, hours, repair: false, material, world.StreetRules.HouseMaterialResourceId, bridge: true);
    }

    /// <summary>Horas da obra de <paramref name="cells"/> células d'água e de onde vem a madeira: da banca que a vende, ou do corte na mata.</summary>
    private static (long Hours, PavingDecision.Material Material) Job(WorldState world, City city, RiverCrossingRules rules, int cells, int partPm)
    {
        long hours = Math.Max(1, (long)cells * rules.BridgeHoursPerCell * partPm / 1000);
        long units = ((long)cells * rules.MaterialUnitsPerCell * partPm + 999) / 1000;
        if (units > 0 && PavingDecision.Seller(world, city, new ResourceType(world.StreetRules.HouseMaterialResourceId), units) is { } sold) return (hours, sold);
        return (hours + (long)cells * rules.GatherHoursPerCell * partPm / 1000, new PavingDecision.Material(null, 0, 0));
    }

    /// <summary>As células da ponte que melhor serve a ida: a margem de cá, a água toda até a de lá, e a margem de lá. Nula sem margem dos dois lados.</summary>
    internal static List<int>? SpanFor(WorldState world, StreetRouteState state, RiverCrossingRules rules, CellCoord from, CellCoord to)
    {
        int a = from.Y * state.W + from.X, b = to.Y * state.W + to.X;
        // cada célula d'água pesa como três de chão: entre dois lugares parecidos, o vão mais curto
        if (DeepWater.WithBridge(state, a, b, state.Base * SpanWeight) is not { } path) return null;
        for (int i = 1; i < path.Count - 1; i++)
        {
            if (!state.Wade[path[i]]) continue;
            int last = i;
            bool deep = false;
            while (last < path.Count && state.Wade[path[last]]) deep |= state.Deep[path[last++]];
            if (deep) return last < path.Count ? path.GetRange(i - 1, last - i + 2) : null;
            i = last;
        }
        return null;
    }

    private const double SpanWeight = 2;

    /// <summary>O custo da ida pela ponte ainda por fazer: até uma cabeceira, o tabuleiro e dali em diante, no melhor sentido.</summary>
    private static double Across(WorldState world, StreetRouteState state, List<int> span, CellCoord from, CellCoord to)
    {
        var ground = world.Ground!;
        var (one, two) = (ground.CellOf(span[0]), ground.CellOf(span[^1]));
        double deck = state.Base * (span.Count - 1) * StreetRoutes.FactorOf(world.StreetRules, Deck);
        return deck + Math.Min(StreetRoutes.CostOf(world, from, one).Cost + StreetRoutes.CostOf(world, two, to).Cost,
            StreetRoutes.CostOf(world, from, two).Cost + StreetRoutes.CostOf(world, one, to).Cost);
    }

    private static bool TryRepair(WorldState world, TickContext ctx, City city, StreetRouteState state, RiverCrossingRules rules)
    {
        var ground = world.Ground!;
        for (int i = 0; i < ground.Count; i++)
        {
            if (!OnWater(state, ground, i) || ground.ConditionAt(i) >= world.StreetRules.RepairBelowPm || Nearest(world, ground.CellOf(i)) != city.Id) continue;
            var span = Whole(state, ground, i);
            var water = span.Where(c => state.Water[c]).ToList();
            int worn = (int)(water.Sum(c => 1000L - ground.ConditionAt(c)) / water.Count);
            var (hours, material) = Job(world, city, rules, water.Count, worn);
            return PavingDecision.Open(world, ctx, city, Deck, span, hours, repair: true, material, world.StreetRules.HouseMaterialResourceId, bridge: true);
        }
        return false;
    }

    internal static bool OnWater(StreetRouteState state, GroundLedger ground, int i) => ground.PavingAt(i) != GroundSurface.None && state.Water[i];

    /// <summary>A ponte inteira a partir de uma célula dela, com a cabeceira seca primeiro (é nela que a turma se junta).</summary>
    private static List<int> Whole(StreetRouteState state, GroundLedger ground, int cell)
    {
        var found = new SortedSet<int> { cell };
        var open = new Queue<int>([cell]);
        int bank = -1;
        while (open.TryDequeue(out int at))
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    int x = at % state.W + dx, y = at / state.W + dy;
                    if (!ground.InMap(x, y)) continue;
                    int n = y * state.W + x;
                    if (OnWater(state, ground, n)) { if (found.Add(n)) open.Enqueue(n); }
                    else if (!state.Water[n] && state.Owner[n] == 0 && (bank < 0 || n < bank)) bank = n;
                }
        return bank < 0 ? [.. found] : [bank, .. found];
    }

    /// <summary>A obra acabou: o tabuleiro vale já (não na revisão da superfície) e a cidade que não sabia passou a saber.</summary>
    internal static void Finish(WorldState world, TickContext ctx, PavingWork work)
    {
        Lay(world, work.Cells);
        var city = new CityId(work.City);
        if (work.Repair || world.Technologies.Any(t => t.Category == Category && t.AdoptedBy.Contains(city))) return;
        Learn(world, city, ctx.CurrentTick);
        ctx.LogEvent(LivingWorld.Domain.History.WorldEventKind.TechnologyDiscovered,
            $"{city.Value}|{world.Technologies[^1].Culture.Id.ToString(CultureInfo.InvariantCulture)}|{world.Technologies[^1].Vector.Key}|", sourceSystem: PavingTechniqueSystem.SystemName);
        Naming.Denominating.AtBirth(world, ctx, world.Technologies[^1]); // #61
    }

    private static void Learn(WorldState world, CityId city, long tick)
    {
        var culture = world.Npcs.Where(n => n.IsAlive && n.City == city).OrderBy(n => n.Id.Value).Select(n => n.Culture).FirstOrDefault();
        var axes = Enumerable.Repeat(world.PavingRules.AxisMax / 2, LivingWorld.Simulation.Emergence.KnownTechnologies.AxisCount).ToArray();
        world.AddTechnology(new Technology(culture, Category, new TechnologyVector(axes), tick, city, null, [city]));
    }

    private static void Lay(WorldState world, List<int> cells)
    {
        var ground = world.Ground!;
        var state = StreetRoutes.StateOf(world);
        foreach (int c in cells)
        {
            if (!state.Water[c] && ground.PavingAt(c) != GroundSurface.None) continue; // a cabeceira já calçada fica como está
            ground.SetPaving(c, Deck, 1000);
            ground.SetSurface(c, Deck);
        }
        ground.SurfaceVersion++;
    }

    /// <summary>O mundo começa no meio da história: o prédio que a cidade já tem do outro lado da água funda, sem volta a pé, tem a ponte de quem o ergueu.</summary>
    internal static void SeedHistory(WorldState world)
    {
        if (world.StreetRules.Crossing is not { } rules) return;
        var ground = world.Ground!;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            var places = world.Buildings.Where(b => b.City == city.Id && b.Position is not null).Select(b => (b.Id.Value, At: b.Position!.Value))
                .Concat(world.Workplaces.Where(w => w.City == city.Id && !w.Closed).Select(w => (w.Id.Value, At: w.Location)))
                .Concat(world.Households.Where(h => !h.IsEmpty && !h.IsHomeless && h.City == city.Id).Select(h => (h.Id.Value, At: h.Location)))
                .OrderBy(p => (p.At.Y, p.At.X, p.Value)).ToList();
            bool built = false;
            foreach (var (_, at) in places)
            {
                if (ground.IndexOf(at) < 0 || StreetRoutes.Reachable(world, city.Location, at)) continue;
                if (SpanFor(world, StreetRoutes.StateOf(world), rules, city.Location, at) is not { } span) continue;
                Lay(world, span);
                built = true;
            }
            if (built && !world.Technologies.Any(t => t.Category == Category && t.AdoptedBy.Contains(city.Id))) Learn(world, city.Id, world.CurrentDate.TotalHours);
        }
    }

    private static CityId? Nearest(WorldState world, CellCoord cell)
    {
        CityId? best = null;
        int least = int.MaxValue;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
        {
            int d = Math.Max(Math.Abs(city.Location.X - cell.X), Math.Abs(city.Location.Y - cell.Y));
            if (d < least) (least, best) = (d, city.Id);
        }
        return best;
    }

    private static double BestSkill(WorldState world, City city)
    {
        double best = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (npc.City == city.Id)
                best = Math.Max(best, npc.Skills.Best());
        return best;
    }
}
