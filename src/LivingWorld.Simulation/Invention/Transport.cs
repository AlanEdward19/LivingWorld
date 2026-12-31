using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;

namespace LivingWorld.Simulation.Invention;

/// <summary>Com que se leva a carga (#179): as costas (tudo zero), o veículo puxado por gente, o animal de carga ou o veículo com animal.</summary>
internal readonly record struct Means(PullProfile Cart, int CartQualityPm, long ItemId, DraftSpecies? Animal, int TrainedPm, long AnimalId)
{
    public bool HasCart => ItemId != 0;
    public bool Any => ItemId != 0 || AnimalId != 0;
}

/// <summary>Levar carga por um caminho de verdade (#179, <see cref="HaulRules"/>): o piso da rota, a chuva, a neve, a subida e a fundura do vau
/// dizem quanto cada meio leva e a que passo; quem sai para buscar carga escolhe o meio que gasta menos tempo no total (idas e voltas
/// inteiras). Tudo é função do estado, sem sorteio.</summary>
internal static partial class Transport
{
    /// <summary>Quanto alguém sobe em uma hora a pé (m; regra de Naismith): é o que traduz o custo de altitude do mapa em metros.</summary>
    private const double ClimbMetresPerHour = 600;

    /// <summary>Quilômetros de uma hora de caminhada (<see cref="WorldScale.ReferenceWalkMps"/>).</summary>
    private const double WalkKmPerHour = WorldScale.ReferenceWalkMps * 3.6;

    internal static bool On(WorldState world) => world.InventionOn && world.InventionRules!.Haul is not null;

    /// <summary>A pessoa tem com ela uma peça, um animal ou o peso da compra. O caso comum é não (só o lanche: vale a conta de sempre).</summary>
    internal static bool Laden(WorldState world, long npcId) =>
        On(world) && (world.Invention!.Leads(npcId) || world.Invention.HeldBy(npcId) != 0);

    /// <summary>O caminho para quem puxa: células por piso, o multiplicador do rolar e do deslizar em cada um (‰, com o tempo de hoje), a
    /// subida (‰) e a fundura do vau. <see cref="SoftWalk"/> e <see cref="HardWalk"/>: quanto o tempo já atrasa quem vai a pé no piso mole e no
    /// calçado (a viagem aplica isso a todos; o meio só soma o que passa daí).</summary>
    internal readonly record struct Way(RouteGround Ground, int WeatherRollPm, int SnowRollPm, int SlidePm, int ClimbPm, double Km, double SoftWalk = 1, double HardWalk = 1,
        RouteSlope? Slope = null, GentleRoute[]? Gentle = null, int OffRoad = 0)
    {
        public long RollPm(HaulRules r, int kind)
        {
            long roll = kind switch
            {
                1 => r.TrailRollPm,
                2 => r.DirtRollPm,
                3 => r.GravelRollPm,
                4 => r.StoneRollPm,
                _ => (long)r.OpenRollPm * Ground.RoughPm / 1000,
            };
            if (kind < 3) roll = roll * WeatherRollPm / 1000;
            return roll * SnowRollPm / 1000;
        }
    }

    internal static Way WayOf(WorldState world, CellCoord from, CellCoord to)
    {
        var haul = world.InventionRules!.Haul!;
        var ground = StreetRoutes.GroundOf(world, from, to);
        int soft = 1000, snow = 1000, slide = 1000;
        double softWalk = 1, hardWalk = 1;
        if (WeatherNow.SlowsTravel(world, from, out var slow))
            (softWalk, hardWalk) = (WeatherNow.TravelFactor(world, slow, 1000), WeatherNow.TravelFactor(world, slow, 0));
        if (WeatherNow.RowAt(world, from) is { } row)
            switch (WeatherNow.Ground(world.ClimateRules.Weather!, row))
            {
                case GroundWeather.Wet: soft = haul.WetRollPm; break;
                case GroundWeather.Mud: soft = haul.MudRollPm; break;
                case GroundWeather.HeavyMud: soft = haul.HeavyMudRollPm; break;
                case GroundWeather.Snow: snow = haul.SnowRollPm; slide = haul.SnowSlidePm; break;
            }
        double km = KmOf(world, ground, from, to);
        int climb = 0;
        if (km > 0 && world.Map.TryGetCell(from, out var a) && world.Map.TryGetCell(to, out var b) && b.Altitude > a.Altitude)
            climb = (int)Math.Min(1000, (b.Altitude - a.Altitude) * world.Map.Cost.AltitudeWeight * ClimbMetresPerHour / km);
        return new Way(ground, soft, snow, slide, climb, km, softWalk, hardWalk, StreetRoutes.SlopeOf(world, from, to), StreetRoutes.GentleOf(world, from, to), world.StreetRules.HaulerOffRoadCells);
    }

    /// <summary>O comprimento da rota (km): as células dela na escala do mapa (o custo base de uma célula é o tempo de atravessá-la a pé).</summary>
    private static double KmOf(WorldState world, RouteGround ground, CellCoord from, CellCoord to)
    {
        double dx = to.X - from.X, dy = to.Y - from.Y;
        double cells = Math.Max(Math.Sqrt(dx * dx + dy * dy), world.StreetsOn && from != to ? ground.Total - 1 : 0);
        return cells * world.Map.Cost.Base * WalkKmPerHour;
    }

    private static int PullN(InventionRules rules, in Means m) =>
        m.Animal is { PullPm: > 0 } a ? (int)((long)a.PullN(rules.GravityMmS2) * m.TrainedPm / 1000) : rules.HumanPullN;

    private static int PullSpeed(InventionRules rules, in Means m) => m.Animal is { PullPm: > 0 } a ? a.PullSpeedMmS : rules.Haul!.HumanPullSpeedMmS;

    /// <summary>O passo sem carga: o do animal, se ele vai, nunca acima do de quem o leva.</summary>
    private static double FreeMmS(in Means m) => Math.Min(WorldScale.ReferenceWalkMps * 1000, m.Animal?.WalkSpeedMmS ?? int.MaxValue);

    /// <summary>A força (N) que move <paramref name="grams"/> (peça e carga) num piso.</summary>
    private static double ForceN(InventionRules rules, in Way way, in PullProfile cart, int kind, double grams) =>
        (cart.ResistancePpm(way.RollPm(rules.Haul!, kind), way.SlidePm) / 1_000_000.0 + way.ClimbPm / 1000.0) * grams / 1000.0 * rules.GravityMmS2 / 1000.0;

    /// <summary>O meio passa por este caminho: o vau não é fundo demais e o terreno e o tempo comportam o veículo.</summary>
    internal static bool Passes(WorldState world, in Means m, in Way way, CellCoord from, CellCoord to)
    {
        var haul = world.InventionRules!.Haul!;
        if (m.HasCart && way.Ground.DepthMm > haul.CartFordMm) return false;
        if (m.AnimalId != 0 && way.Ground.DepthMm > haul.AnimalFordMm) return false;
        return !m.HasCart || (StreetRoutes.CartFits(world, from, to) && WeatherNow.CartPasses(world, from));
    }

    /// <summary>Quanto (g) o meio leva nesta rota, além do corpo de quem vai: o que se puxa no pior piso (num trecho curto, com o esforço de
    /// um momento), no que a peça aguenta; ou o lombo do animal.</summary>
    internal static long CapacityG(InventionRules rules, in Means m, in Way way)
    {
        if (way.Slope is not null) return HillCapacityG(rules, m, way);
        if (!m.HasCart) return m.Animal is { } pack ? pack.PackKg * 1000L * m.TrainedPm / 1000 : 0;
        var haul = rules.Haul!;
        double best = m.Cart.HoldsG;
        double pull = PullN(rules, m);
        for (int kind = 0; kind < way.Ground.Cells.Length; kind++)
        {
            int cells = way.Ground.Cells[kind];
            if (cells == 0) continue;
            double effort = cells * 1000L <= (long)haul.ShortSharePm * way.Ground.Total ? pull * haul.ShortEffortPm / 1000.0 : pull;
            best = Math.Min(best, effort / Math.Max(1e-9, ForceN(rules, way, m.Cart, kind, 1)) - m.Cart.MassG);
        }
        return (long)Math.Max(0, best * m.CartQualityPm / 1000);
    }

    /// <summary>Quanto o meio alonga a caminhada com <paramref name="grams"/> de carga: a potência de quem puxa (força × passo) dividida pela
    /// força que o piso pede, até o passo folgado; o que não coube no meio pesa nas costas. Sem meio, só as costas.</summary>
    internal static double PaceFactor(WorldState world, in Means m, in Way way, long grams)
    {
        var rules = world.InventionRules!;
        if (!m.Any) return world.StreetsOn ? Mobility.LoadFactorOfKg(world.StreetRules, grams / 1000.0) : 1.0;
        if (way.Slope is not null) return HillPace(world, m, way, grams);
        long on = Math.Min(grams, CapacityG(rules, m, way));
        double back = world.StreetsOn ? Mobility.LoadFactorOfKg(world.StreetRules, (grams - on) / 1000.0) : 1.0;
        double walk = WorldScale.ReferenceWalkMps * 1000, free = FreeMmS(m);
        if (!m.HasCart) return Math.Max(back, walk / free);
        double power = (double)PullN(rules, m) * PullSpeed(rules, m), time = 0, plain = 0;
        for (int kind = 0; kind < way.Ground.Cells.Length; kind++)
        {
            int cells = way.Ground.Cells[kind];
            if (cells == 0) continue;
            double factor = StreetRoutes.FactorOf(world.StreetRules, SurfaceOf(kind)) * (kind < 3 ? way.SoftWalk : way.HardWalk); // quem anda neste piso, com este tempo
            double speed = power / Math.Max(1e-9, ForceN(rules, way, m.Cart, kind, m.Cart.MassG + on)); // o que a força deixa; o piso bom já limita quem anda
            plain += cells * factor;
            time += cells * Math.Max(factor * walk / free, walk / speed);
        }
        return Math.Max(back, plain <= 0 ? 1.0 : Math.Max(1.0, time / plain));
    }

    private static GroundSurface SurfaceOf(int kind) => kind switch
    {
        1 => GroundSurface.Trail,
        2 => GroundSurface.Dirt,
        3 => GroundSurface.Gravel,
        4 => GroundSurface.Stone,
        _ => GroundSurface.None,
    };

    /// <summary>O que a pessoa leva consigo agora: o veículo que puxa e o animal que conduz.</summary>
    internal static Means HeldBy(WorldState world, Npc npc)
    {
        var ledger = world.Invention!;
        var rules = world.InventionRules!;
        var led = ledger.LedBy(npc.Id.Value);
        CraftedItem item = default;
        PullProfile pull = default;
        if (ledger.HeldBy(npc.Id.Value) != 0)
            foreach (var (candidate, profile) in ledger.VehiclesFor(npc.Id.Value, npc.Household?.Value ?? -1, rules, atHome: false))
                if (item.Id == 0 || profile.HoldsG * candidate.QualityPm > pull.HoldsG * item.QualityPm) (item, pull) = (candidate, profile);
        return new Means(pull, item.QualityPm, item.Id, led is { } a ? rules.Haul!.SpeciesOf(a.Species) : null, led?.TrainedPm ?? 0, led?.Id ?? 0);
    }

    /// <summary>Tudo o que pesa: o que leva no corpo e nas mãos e a compra que vem na volta.</summary>
    internal static long LoadGrams(WorldState world, Npc npc)
    {
        var rules = world.InventionRules!;
        long grams = world.Invention!.CarriedGrams(npc.Id.Value, rules) + world.Invention.TripGrams(npc.Id.Value);
        if (npc.CarriedQuantity > 0) grams += npc.CarriedQuantity * rules.UnitGramsOf(npc.CarriedResourceId);
        return grams;
    }

    /// <summary>O fator de passo desta pessoa nesta viagem (o lugar de <see cref="Mobility.LoadFactor"/> com a regra ligada).</summary>
    internal static double PaceFactor(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (!Laden(world, npc.Id.Value)) return Mobility.LoadFactor(world, npc);
        var held = HeldBy(world, npc);
        long grams = LoadGrams(world, npc);
        return held.Any ? PaceFactor(world, held, WayOf(world, from, to), grams) // #1221: no relevo, pela rota que ele toma (PathFor)
            : world.StreetsOn ? Mobility.LoadFactorOfKg(world.StreetRules, grams / 1000.0) : 1.0;
    }

    /// <summary>Quanto (g) a pessoa traz de <paramref name="from"/> até <paramref name="to"/>, com o corpo levando <paramref name="bodyG"/>:
    /// o que tem consigo, se passa por ali.</summary>
    internal static long CapacityG(WorldState world, Npc npc, CellCoord from, CellCoord to, long bodyG)
    {
        if (!Laden(world, npc.Id.Value)) return bodyG;
        var held = HeldBy(world, npc);
        if (!held.Any) return bodyG;
        var way = WayOf(world, from, to);
        if (!Passes(world, held, way, from, to)) { world.InventionTally.HaulerRouteBlocked++; return bodyG; }
        long carries = CapacityG(world.InventionRules!, held, way);
        return held.HasCart ? Math.Max(bodyG, carries) : bodyG + carries; // quem puxa tem as mãos no varal; quem leva o animal, livres
    }

    /// <summary>Quanto (g) os da casa que foram junto levam nos braços: a carga se divide com quem está ali.</summary>
    internal static long CompanionsG(WorldState world, Household home, Npc buyer, CellCoord market) =>
        Companions(world, home, buyer, market).Count * world.InventionRules!.FootCarryKg * 1000L;

    private static List<Npc> Companions(WorldState world, Household home, Npc buyer, CellCoord market)
    {
        var with = new List<Npc>();
        foreach (var id in home.Members)
            if (id != buyer.Id && world.FindNpc(id) is { IsAlive: true } n && n.CurrentLocation == market && n.CurrentAction != ActionType.Sleep
                && n.AgeYears(world.CurrentDate) >= world.NaturalWaterRules.Fetch.MinAgeYears) with.Add(n);
        return with;
    }

    /// <summary>A compra pesa em quem a leva para casa: em quem foi junto até o que os braços aguentam, e o resto em quem comprou.</summary>
    internal static void Bought(WorldState world, Npc buyer, Household home, CellCoord market, long grams)
    {
        if (!On(world) || grams <= 0 || home.IsHomeless || home.Location == market) return;
        long arms = world.InventionRules!.FootCarryKg * 1000L;
        foreach (var other in Companions(world, home, buyer, market))
        {
            long share = Math.Min(arms, grams / 2);
            world.Invention!.AddTripGrams(other.Id.Value, share);
            grams -= share;
        }
        world.Invention!.AddTripGrams(buyer.Id.Value, grams);
    }

    /// <summary>O que o meio leva (g) para quem busca material de obra: o que tem consigo ou, em casa, o melhor que pode levar dela.</summary>
    internal static long WorkCapacityG(WorldState world, Npc npc, CellCoord? to)
    {
        if (!On(world) || npc.Household is not { } h || world.FindHousehold(h) is not { } home || to is not { } site) return 0;
        var ledger = world.Invention!;
        if (Laden(world, npc.Id.Value) && HeldBy(world, npc) is { Any: true } held)
        {
            var way = WayOf(world, npc.CurrentLocation, site);
            return Passes(world, held, way, npc.CurrentLocation, site) ? CapacityG(world.InventionRules!, held, way) : 0;
        }
        if (!Gear.IsHome(world, npc, home) || (!ledger.BestHauler(h.Value, world.InventionRules!).Exists && ledger.HerdOf(h.Value) is null)) return 0;
        var there = WayOf(world, home.Location, site);
        long most = 0;
        foreach (var option in OptionsAtHome(world, npc, home))
            if (option.Any && Passes(world, option, there, home.Location, site)) most = Math.Max(most, CapacityG(world.InventionRules!, option, there));
        return most;
    }

    /// <summary>Os meios que a pessoa pode levar saindo de casa: as costas, cada veículo livre, cada animal que obedece e os dois juntos.</summary>
    private static List<Means> OptionsAtHome(WorldState world, Npc npc, Household home)
    {
        var ledger = world.Invention!;
        var rules = world.InventionRules!;
        List<Means> options = [default];
        var carts = ledger.VehiclesFor(npc.Id.Value, home.Id.Value, rules, atHome: true);
        foreach (var (item, pull) in carts) options.Add(new Means(pull, item.QualityPm, item.Id, null, 0, 0));
        if (ledger.HerdOf(home.Id.Value) is { } herd)
            foreach (int i in herd)
            {
                var a = ledger.Herd![i];
                if ((a.HolderId >= 0 && a.HolderId != npc.Id.Value) || !DraftHerd.Works(world, a) || rules.Haul!.SpeciesOf(a.Species) is not { } species) continue;
                if (species.PackKg > 0) options.Add(new Means(default, 0, 0, species, a.TrainedPm, a.Id));
                if (species.PullPm > 0) foreach (var (item, pull) in carts) options.Add(new Means(pull, item.QualityPm, item.Id, species, a.TrainedPm, a.Id));
            }
        return options;
    }

    /// <summary>O tempo (horas de caminhada) de trazer <paramref name="wantG"/>: as idas inteiras que o meio pede × a ida vazia, a volta
    /// carregada e o arreio.</summary>
    internal static double HoursFor(WorldState world, in Means m, in Way outward, in Way back, long wantG, long bodyG, double walkHours)
    {
        long carries = CapacityG(world.InventionRules!, m, back);
        long perTrip = Math.Max(1, m.HasCart ? Math.Max(bodyG, carries) : bodyG + carries);
        long trips = Math.Max(1, (wantG + perTrip - 1) / perTrip);
        double empty = PaceFactor(world, m, outward, 0), full = PaceFactor(world, m, back, Math.Min(wantG, perTrip));
        return trips * (walkHours * (empty + full) + ((m.Animal?.HarnessMinutes ?? 0) + (m.HasCart ? world.InventionRules!.Haul!.CartMinutes : 0)) / 60.0);
    }

    /// <summary>Ao sair de casa para buscar <paramref name="wantG"/>: leva o meio que termina antes; no empate, o mais simples.</summary>
    internal static void TakeBest(WorldState world, Npc npc, Household home, CellCoord destination, long wantG)
    {
        var ledger = world.Invention!;
        var rules = world.InventionRules!;
        if (wantG <= 0 || npc.CurrentLocation == destination
            || (!ledger.BestHauler(home.Id.Value, rules).Exists && ledger.HerdOf(home.Id.Value) is null)) return;
        var best = Choose(world, npc, home, destination, wantG);
        if (!best.Any) return;
        if (best.ItemId != 0) ledger.HoldAlso(npc.Id.Value, best.ItemId);
        if (best.AnimalId != 0) ledger.Lead(npc.Id.Value, best.AnimalId);
        var tally = world.InventionTally;
        if (best.HasCart && best.AnimalId != 0) tally.TeamTrips++;
        else if (best.HasCart) tally.HandcartTrips++;
        else tally.PackAnimalTrips++;
    }

    internal static Means Choose(WorldState world, Npc npc, Household home, CellCoord destination, long wantG)
    {
        var rules = world.InventionRules!;
        long body = Math.Max(rules.FootCarryKg * 1000L, PersonalCarry.RoomOf(world, npc).WeightG);
        var outward = WayOf(world, home.Location, destination);
        var back = WayOf(world, destination, home.Location);
        double walk = StreetRoutes.CostOf(world, home.Location, destination).Cost;
        Means best = default;
        double least = HoursFor(world, best, outward, back, wantG, body, walk);
        foreach (var option in OptionsAtHome(world, npc, home))
        {
            if (!option.Any || !Passes(world, option, outward, home.Location, destination)) continue;
            double hours = HoursFor(world, option, outward, back, wantG, body, walk);
            if (hours < least - 1e-9) (best, least) = (option, hours);
        }
        return best;
    }

    /// <summary>Quanto (g) alguém que sai de casa para <paramref name="purpose"/> tem a buscar.</summary>
    internal static long WantedGrams(WorldState world, Npc npc, Household home, CellCoord destination)
    {
        var rules = world.InventionRules!;
        var econ = world.EconomyRules;
        long members = Math.Max(1, home.Members.Count);
        if (Economy.Supply.WaterFetch.Outbound(world, npc)) return members * world.NaturalWaterRules.DaysOfSupply * rules.UnitGramsOf(econ.WaterResourceId);
        if (Leavings.ErrandDestination(world, npc) is not null) return rules.FootCarryKg * 2000L;
        if (npc.TravelPurpose == ActionType.Buy)
        {
            int days = Behavior.Decision.BehaviorDecisionSystem.PurchaseDaysFor(
                Mobility.HouseholdTicks(world, home, home.Location, destination), world.CurrentDate.Calendar.HoursPerDay);
            bool water = !Economy.Supply.WaterFetch.On(world);
            return members * days * (rules.UnitGramsOf(econ.FoodResourceId) + (water ? rules.UnitGramsOf(econ.WaterResourceId) : 0));
        }
        if (npc.TravelPurpose != ActionType.Work) return 0;
        if (Economy.Supply.Freight.OrderOf(world, npc.Id.Value) is { Loaded: false } order && Economy.Supply.Freight.TargetOf(world, npc) == destination)
            return order.Units * rules.UnitGramsOf(order.ResourceId);
        return SiteWork.HaulGrams(world, npc, destination);
    }

    /// <summary>A chegada: o veículo gastou o que andou × o que levou, e quem trouxe a carga numa rua cheia ensina a decisão de calçar.</summary>
    internal static void OnArrived(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (!Laden(world, npc.Id.Value) || from == to) return;
        var held = HeldBy(world, npc);
        if (!held.Any) return;
        var rules = world.InventionRules!;
        long grams = LoadGrams(world, npc);
        var way = Taken(world, held, WayOf(world, from, to), grams);
        world.InventionTally.MeansKmGrams += (long)(way.Km * grams);
        if (!held.HasCart) return;
        foreach (var item in world.Invention!.Items) // laço, e não Find: a função anônima alocaria a cada chegada do mundo, com a regra ligada ou não
            if (item.Id == held.ItemId) { world.Invention.Wear(held.ItemId, WearTicks(world, held, way, item, grams)); return; }
    }

    /// <summary>A vida (ticks) que uma viagem gasta: toneladas × quilômetros × o quanto o piso é mais áspero que a terra, na proporção da vida
    /// inteira da peça.</summary>
    internal static long WearTicks(WorldState world, in Means m, in Way way, in CraftedItem item, long grams)
    {
        var rules = world.InventionRules!;
        if (world.Invention!.FindDesign(item.DesignId) is not { } design) return 0;
        long rough = 0;
        for (int kind = 0; kind < way.Ground.Cells.Length; kind++) rough += way.Ground.Cells[kind] * way.RollPm(rules.Haul!, kind);
        double tonKm = way.Km * (m.Cart.MassG + Math.Min(grams, CapacityG(rules, m, way))) / 1_000_000.0 * rough / Math.Max(1, way.Ground.Total) / 1000.0;
        return (long)Math.Ceiling(tonKm / rules.Haul!.WearTonKm * InventionSystem.FullLifeTicks(world, design));
    }

    /// <summary>Que fração do trabalho resta a uma casa cujo meio encurta a parte de levar a carga (ceifa, material): 1 sem meio.</summary>
    internal static double CartingWork(WorldState world, long householdId, CellCoord from, CellCoord to)
    {
        if (!On(world)) return 1.0;
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        if (!ledger.BestHauler(householdId, rules).Exists && ledger.HerdOf(householdId) is null) return 1.0;
        var way = WayOf(world, from, to);
        long body = rules.FootCarryKg * 1000L;
        double byHand = 1.0 / body * (1 + PaceFactor(world, default(Means), way, body)), best = byHand;
        void Try(in Means m)
        {
            long carries = CapacityG(rules, m, way);
            if (carries > 0) best = Math.Min(best, (PaceFactor(world, m, way, 0) + PaceFactor(world, m, way, carries)) / carries);
        }
        var carts = ledger.VehiclesFor(-1, householdId, rules, atHome: true);
        foreach (var (item, pull) in carts) Try(new Means(pull, item.QualityPm, item.Id, null, 0, 0));
        if (ledger.HerdOf(householdId) is { } herd)
            foreach (int i in herd)
            {
                var a = ledger.Herd![i];
                if (a.HolderId >= 0 || !DraftHerd.Works(world, a) || rules.Haul!.SpeciesOf(a.Species) is not { } species) continue;
                if (species.PackKg > 0) Try(new Means(default, 0, 0, species, a.TrainedPm, a.Id));
                if (species.PullPm > 0) foreach (var (item, pull) in carts) Try(new Means(pull, item.QualityPm, item.Id, species, a.TrainedPm, a.Id));
            }
        return 1.0 - rules.Haul!.CartingPm / 1000.0 * (1.0 - best / byHand);
    }

    /// <summary>Quanto rende a mais na ceifa quem trouxe o carro ou o animal da casa (cada casa conta uma vez): 1 sem meio.</summary>
    internal static double ReapingGain(WorldState world, IReadOnlyList<Npc> workers, Npc npc, CellCoord farm)
    {
        if (!On(world) || npc.Household is not { } home) return 1.0;
        foreach (var other in workers)
        {
            if (other.Id == npc.Id) break;
            if (other.Household == home) return 1.0;
        }
        return 1.0 / CartingWork(world, home.Value, farm, farm);
    }

    /// <summary>Quanto o calçamento poupa a mais por passagem numa cidade com veículos: a parte das casas que tem um × o quanto a carga
    /// anda mais depressa no piso novo que na terra (em caminhadas de uma célula).</summary>
    internal static double PavingGain(WorldState world, Domain.Shared.CityId city, GroundSurface surface)
    {
        if (!On(world)) return 0;
        var rules = world.InventionRules!;
        int homes = 0;
        double saved = 0;
        foreach (var home in world.Households)
        {
            if (home.City != city || home.IsEmpty) continue;
            homes++;
            if (!world.Invention!.BestHauler(home.Id.Value, rules).Exists) continue;
            var carts = world.Invention.VehiclesFor(-1, home.Id.Value, rules, atHome: true);
            if (carts.Count == 0) continue;
            var m = new Means(carts[0].Pull, carts[0].Item.QualityPm, carts[0].Item.Id, null, 0, 0);
            Way dirt = Plain(GroundSurface.Dirt), paved = Plain(surface);
            long load = CapacityG(rules, m, dirt);
            saved += PaceFactor(world, m, dirt, load) * StreetRoutes.FactorOf(world.StreetRules, GroundSurface.Dirt)
                - PaceFactor(world, m, paved, load) * StreetRoutes.FactorOf(world.StreetRules, surface);
        }
        return homes == 0 ? 0 : Math.Max(0, saved / homes);
    }

    /// <summary>Um caminho seco e plano de um piso só.</summary>
    internal static Way Plain(GroundSurface surface, int weatherRollPm = 1000, int climbPm = 0, double km = 1)
    {
        var ground = new RouteGround { Total = 1 };
        ground.Cells[surface switch { GroundSurface.Trail => 1, GroundSurface.Dirt => 2, GroundSurface.Gravel => 3, GroundSurface.Stone => 4, _ => 0 }] = 1;
        return new Way(ground, weatherRollPm, 1000, 1000, climbPm, km);
    }
}
