using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

/// <summary>#195: o lugar de uma oficina ou lavoura nova. Quem abre olha alguns lotes de rua da cidade e fica com o que custa menos por
/// ano, na mesma moeda da escolha da casa (<see cref="Works.HomePlaces"/>: horas pela rota × o valor da hora): a ida de quem vai
/// trabalhar, a de quem compra ou vende para ela, a queixa de quem mora ao lado do que incomoda e, na lavoura, a terra livre em volta.
/// Só lê o mundo; sem sorteio. Um ofício que incomoda onde já há outro igual custa menos (a vizinhança já perdeu o sossego); nenhum lugar
/// é marcado.</summary>
internal static class WorkPlaces
{
    /// <summary>Só onde as idas de cada dia são de verdade: a rua e a busca de água (sem fonte no mapa, a vila é a de antes).</summary>
    internal static bool On(WorldState world) =>
        world.StreetsOn && world.StreetRules.Places is not null && Economy.Supply.WaterFetch.On(world) && Wet(world.Map);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LivingWorld.Domain.Geography.Map.WorldMap, object> Water = new();

    /// <summary>O mapa tem alguma célula de água (o mapa não muda: contado uma vez).</summary>
    private static bool Wet(LivingWorld.Domain.Geography.Map.WorldMap map) => (bool)Water.GetValue(map, static m =>
    {
        for (int y = 0; y < m.Height; y++)
            for (int x = 0; x < m.Width; x++)
                if (m.TryGetCell(new CellCoord(x, y), out var cell) && cell.HasWater) return true;
        return false;
    });

    /// <summary>O lote da obra nova: o de menor custo entre o de sempre e os outros que se comparam; sem regra, o de sempre
    /// (<see cref="BuildingPlacementResolver.ResolveSized"/>).</summary>
    internal static ((CellCoord Position, int Orientation, bool IsDerived, int Croft) Lot, BuildingShape? Shape)? Resolve(
        Building candidate, City city, WorldState world, CityBounds bounds, int? locationType, int crew, Npc? founder)
    {
        var usual = BuildingPlacementResolver.ResolveSized(candidate, city, world, bounds, chooseOrientation: true);
        return locationType is { } type && candidate.Position is null && On(world) && Choose(candidate, city, world, bounds, type, crew, founder, usual?.Lot.Position) is { } lot
            ? (lot, candidate.Shape)
            : usual;
    }

    private static (CellCoord Position, int Orientation, bool IsDerived, int Croft)? Choose(
        Building candidate, City city, WorldState world, CityBounds bounds, int locationType, int crew, Npc? founder, CellCoord? usual)
    {
        var rules = world.StreetRules.Places!;
        var needs = Needs.Of(world, city, bounds, locationType, Math.Max(1, crew), founder);
        (CellCoord, int, bool, int)? best = null; // nulo no fim: nenhum dos outros sai mais barato que o lote de sempre
        double bestCost = usual is { } square ? needs.YearlyCost(world, square) : double.MaxValue;
        foreach (var lot in CityOccupancy.CandidateLots(world, city, bounds, candidate.Id, candidate.BuildingTypeId, 0,
                     Layout.LotProfile.Workshop, 0, rules.LotChoices, needs.Anchors, candidate.Shape))
        {
            double cost = needs.YearlyCost(world, lot.Origin);
            if (cost >= bestCost) continue; // empate: o de sempre, ou o primeiro (o mais perto do largo)
            bestCost = cost;
            best = (lot.Origin, lot.Orientation, true, lot.Croft);
        }
        return best;
    }

    /// <summary>O que o ofício em <paramref name="cell"/> tira de quem mora em volta, por ano, em moeda. A casa que já ouve um ofício tão
    /// incômodo quanto não perde de novo.</summary>
    internal static double NuisanceTo(PlaceRules rules, double strength, int distance) =>
        distance >= rules.NuisanceRadiusCells ? 0 : strength * (rules.NuisanceRadiusCells - distance) / rules.NuisanceRadiusCells;

    /// <summary>O pior incômodo que chega a uma célula, dos ofícios que já existem (0 a 1).</summary>
    internal static double NuisanceAt(WorldState world, CellCoord cell)
    {
        if (!On(world)) return 0;
        var rules = world.StreetRules.Places!;
        double worst = 0;
        foreach (var w in world.Workplaces)
            if (!w.Closed && rules.NuisanceByLocationType.TryGetValue(w.LocationType.Id, out double strength))
                worst = Math.Max(worst, NuisanceTo(rules, strength, Apart(w.Location, cell)));
        return worst;
    }

    /// <summary>O que esse incômodo custa a uma família por ano, em moeda (entra na escolha do lote da casa).</summary>
    internal static double NuisanceYearly(WorldState world, CellCoord cell) =>
        NuisanceAt(world, cell) is > 0 and var n ? n * world.StreetRules.Places!.NuisanceDaysPerYear * PavingDecision.DayWage(world) : 0;

    private static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>De quem e do que a obra nova depende: contado uma vez por escolha, e cada lote é medido contra isto.</summary>
    private sealed class Needs
    {
        private readonly List<(CellCoord Home, int Workers)> _workers = [];
        private readonly List<(CellCoord Place, double Trips)> _trade = [];
        private readonly List<(CellCoord Home, double Already)> _neighbours = [];
        private int _crew;
        private double _strength;
        private ShopCustom? _custom;
        private bool _field;
        private bool[]? _taken;
        private long[] _nearest = [];
        private CityBounds _bounds;

        public List<CellCoord> Anchors { get; } = [];

        public static Needs Of(WorldState world, City city, CityBounds bounds, int locationType, int crew, Npc? founder)
        {
            var rules = world.StreetRules.Places!;
            var needs = new Needs { _crew = crew, _bounds = bounds, _field = locationType == Economy.Production.CropSystem.DefaultFarmLocationTypeId };
            rules.NuisanceByLocationType.TryGetValue(locationType, out needs._strength);
            needs.FindWorkers(world, city, locationType, founder);
            needs.FindTrade(world, city, locationType, crew);
            if (needs._strength > 0)
                foreach (var h in world.Households)
                    if (h.City == city.Id && !h.IsEmpty && h.Dwelling is not null) needs._neighbours.Add((h.Location, NuisanceAt(world, h.Location)));
            if (needs._field) needs._taken = Taken(world, city, bounds);
            else needs._custom = ShopCustom.Of(world, city, locationType);

            if (founder?.Household is { } own && world.FindHousehold(own) is { } home) needs.Anchors.Add(home.Location);
            if (needs._workers.Count > 0) needs.AddAnchor(Middle(needs._workers));
            foreach (var (place, _) in needs._trade.OrderByDescending(t => t.Trips).ThenBy(t => t.Place.Y).ThenBy(t => t.Place.X).Take(1)) needs.AddAnchor(place);
            // junto de outro do mesmo ofício: onde a vizinhança já ouve o martelo
            if (needs._custom is { } custom) needs.AddAnchor(custom.Busiest); // #900: onde a freguesia compara
            else foreach (var w in world.Workplaces)
                if (w.City == city.Id && !w.Closed && w.LocationType.Id == locationType) { needs.AddAnchor(w.Location); break; }
            return needs;
        }

        private void AddAnchor(CellCoord cell)
        {
            if (!Anchors.Contains(cell)) Anchors.Add(cell);
        }

        private static CellCoord Middle(List<(CellCoord Home, int Workers)> homes)
        {
            long x = 0, y = 0, n = 0;
            foreach (var (home, workers) in homes) { x += (long)home.X * workers; y += (long)home.Y * workers; n += workers; }
            return new CellCoord((int)(x / n), (int)(y / n));
        }

        /// <summary>Quem pode vir a trabalhar: quem abre e, por casa, os adultos sem emprego ou do ofício (sem nenhum, todos os adultos).</summary>
        private void FindWorkers(WorldState world, City city, int locationType, Npc? founder)
        {
            int trade = -1;
            foreach (var (profession, type) in world.EconomyCatalog.LocationTypeByProfession.OrderBy(p => p.Key))
                if (type == locationType) { trade = profession; break; }
            void Gather(bool anyone)
            {
                foreach (var h in world.Households)
                {
                    if (h.City != city.Id || h.IsEmpty) continue;
                    int count = 0;
                    foreach (var id in h.Members)
                        if (world.FindNpc(id) is { IsAlive: true } npc && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult
                            && (anyone || npc.Id == founder?.Id || npc.Employer is null || LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, npc, trade))) count++;
                    if (count > 0) _workers.Add((h.Location, count));
                }
            }
            Gather(anyone: false);
            if (_workers.Count == 0) Gather(anyone: true);
            var ordered = _workers.OrderBy(w => w.Home.Y).ThenBy(w => w.Home.X).ToList(); // estável: no empate, a ordem das casas
            _workers.Clear();
            _workers.AddRange(ordered);
        }

        /// <summary>As viagens por ano entre ela e quem compra o que ela faz (outro local que usa isso de insumo ou de ferramenta; as casas,
        /// se é comida) e quem faz o que ela consome.</summary>
        private void FindTrade(WorldState world, City city, int locationType, int crew)
        {
            if (!world.EconomyCatalog.Recipes.TryGetValue(locationType, out var recipe)) return;
            var rules = world.StreetRules;
            double days = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
            double load = Math.Max(1, rules.Places!.UnitsPerTrip);
            var peers = world.Workplaces.Where(w => w.City == city.Id && !w.Closed).OrderBy(w => w.Id.Value).ToList();
            int rivals = 1 + peers.Count(w => w.LocationType.Id == locationType); // a freguesia se reparte
            foreach (var peer in peers)
            {
                if (!world.EconomyCatalog.Recipes.TryGetValue(peer.LocationType.Id, out var other)) continue;
                int hands = Math.Max(1, peer.Employees.Count);
                double units = 0;
                foreach (int resource in recipe.Outputs.Keys)
                {
                    if (other.Inputs.TryGetValue(resource, out long used)) units += used * hands * days / rivals;
                    if (other.Tool is { } tool && tool.ResourceId == resource) units += tool.WearPerWorkerYear * hands / rivals;
                }
                foreach (var (resource, used) in recipe.Inputs)
                    if (other.Outputs.ContainsKey(resource)) units += used * crew * days / Math.Max(1, peers.Count(w => w.LocationType.Id == peer.LocationType.Id));
                if (units > 0) _trade.Add((peer.Location, units / load));
            }
            if (!recipe.Outputs.ContainsKey(world.EconomyRules.FoodResourceId)) return;
            foreach (var h in world.Households)
                if (h.City == city.Id && !h.IsEmpty) _trade.Add((h.Location, h.Members.Count * rules.MarketTripsPerMemberDay * days / rivals));
        }

        /// <summary>O chão que não pode virar campo: prédio, rua, quintal e caminho de porta, e o campo de outra lavoura.</summary>
        private static bool[] Taken(WorldState world, City city, CityBounds bounds)
        {
            int width = world.Map.Width, height = world.Map.Height;
            var taken = new bool[width * height]; // uma marca por célula do mapa: a cidade grande tem milhares de células ocupadas
            void Mark(int x, int y)
            {
                if (x >= 0 && y >= 0 && x < width && y < height) taken[y * width + x] = true;
            }
            var known = WorkStands.KnownBlockedCells(world);
            foreach (var cell in known.Closed) Mark(cell.X, cell.Y);
            foreach (var cell in known.Paths) Mark(cell.X, cell.Y);
            foreach (var cell in CityStreets.Of(world, city).Set) Mark(cell.X, cell.Y);
            var ground = CityOccupancy.GroundOfCity(world, city, bounds, new BuildingId(world.NextBuildingId));
            foreach (var cell in ground.Crofts) Mark(cell.X, cell.Y);
            foreach (var cell in ground.Passages) Mark(cell.X, cell.Y);
            foreach (var w in world.Workplaces)
            {
                if (w.City != city.Id || w.Closed || !WorkStands.IsField(w) || w.Building is not { } id || world.FindBuilding(id) is not { Position: not null } barn) continue;
                int plot = Math.Max(1, world.Players.FieldPlotCells);
                foreach (var stand in WorkStands.StandsOf(world, barn, w))
                    for (int y = 0; y < plot; y++)
                        for (int x = 0; x < plot; x++) Mark(stand.X + x, stand.Y + y);
            }
            return taken;
        }

        public double YearlyCost(WorldState world, CellCoord cell)
        {
            double days = world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
            double dayWage = PavingDecision.DayWage(world);
            double hourValue = dayWage / Math.Max(1, world.StreetRules.CrewHoursPerDay);

            // a turma: quem mora mais perto é quem vem (a contratação procura a vaga mais perto de casa)
            double hours = 0;
            int left = _crew;
            foreach (long key in Nearest(cell))
            {
                if (left <= 0) break;
                var (home, workers) = _workers[(int)(key & int.MaxValue)];
                int come = Math.Min(left, workers);
                hours += 2 * come * days * StreetRoutes.CostOf(world, home, cell).Cost;
                left -= come;
            }
            foreach (var (place, trips) in _trade) hours += 2 * trips * StreetRoutes.CostOf(world, place, cell).Cost;
            double cost = hours * hourValue;

            var rules = world.StreetRules.Places!;
            foreach (var (home, already) in _neighbours)
                cost += Math.Max(0, NuisanceTo(rules, _strength, Apart(home, cell)) - already) * rules.NuisanceDaysPerYear * dayWage;
            if (_custom is { } custom) cost += custom.LostAt(cell);
            return _field ? cost + Land(world, cell, days, hourValue, dayWage) : cost;
        }

        /// <summary>As casas de quem pode vir, da mais perto do lote à mais longe: a distância na metade de cima da chave, e na de baixo o lugar na lista,
        /// que já está por linha e coluna (<see cref="Of"/>). A mesma folha serve a todos os lotes da escolha.</summary>
        private ReadOnlySpan<long> Nearest(CellCoord cell)
        {
            if (_nearest.Length != _workers.Count) _nearest = new long[_workers.Count];
            for (int i = 0; i < _nearest.Length; i++) _nearest[i] = ((long)Apart(_workers[i].Home, cell) << 32) | (uint)i;
            Array.Sort(_nearest);
            return _nearest;
        }

        /// <summary>A lavoura: a caminhada de cada dia do celeiro ao canteiro (a terra livre mais perto), o dia perdido de quem fica sem
        /// terra ao alcance e o chão de dentro da cidade que ela tira das casas, pelo foro que a cidade cobra dele. No meio das casas o
        /// campo é caro e espalhado; na borda, é só o que está do lado de fora.</summary>
        private double Land(WorldState world, CellCoord cell, double days, double hourValue, double dayWage)
        {
            int plot = Math.Max(1, world.Players.FieldPlotCells);
            int wanted = _crew * plot * plot * 4; // o campo e a faixa entre campos (WorkStands: um quarto do chão tem canteiro)
            int have = 0;
            double walked = 0, urban = 0;
            for (int ring = 1; ring <= WorkStands.MaxFieldRing && have < wanted; ring++)
            {
                int free = 0, inside = 0;
                for (int d = -ring; d <= ring; d++)
                {
                    free += Free(cell.X + d, cell.Y - ring, ref inside) + Free(cell.X + d, cell.Y + ring, ref inside);
                    if (d > -ring && d < ring) free += Free(cell.X - ring, cell.Y + d, ref inside) + Free(cell.X + ring, cell.Y + d, ref inside);
                }
                int used = Math.Min(free, wanted - have);
                urban += free == 0 ? 0 : inside * (used / (double)free);
                free = used;
                have += free;
                walked += (double)free * ring;
            }
            double perWorker = have == 0 ? 0 : walked / have * world.Map.Cost.Base;
            double landless = _crew * (1 - have / (double)wanted);
            double rent = urban * world.StreetRules.CroftFeeDaysPerCell * dayWage / Math.Max(1, world.StreetRules.PaybackYears);
            return 2 * _crew * days * perWorker * hourValue + landless * days * dayWage + rent;

            int Free(int x, int y, ref int inside)
            {
                var at = new CellCoord(x, y);
                if (!world.Map.TryGetCell(at, out var ground) || _taken![y * world.Map.Width + x] || ground.HasWater) return 0;
                if (_bounds.Contains(at)) inside++;
                return 1;
            }
        }
    }
}
