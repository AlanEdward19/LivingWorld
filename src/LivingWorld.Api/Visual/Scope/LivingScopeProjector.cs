using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Events;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Api.Visual.Scope;

public static class LivingScopeProjector
{
    /// <summary>#1427: até quantas células além da borda da cidade o retrato dela mostra os bichos (96 m), o alcance da vista.</summary>
    public const int NatureReach = 64;

    public static LivingScopeState Build(
        WorldState world,
        VisualScope scope,
        IReadOnlyList<WorldEvent>? events = null,
        PresentationNames? names = null) =>
        Build(new ScopeProjectionFrame(world, names), scope, events);

    /// <summary>AD-172: projeta um escopo a partir da leitura partilhada do tick (o laço monta uma só para todos os escopos).</summary>
    public static LivingScopeState Build(ScopeProjectionFrame frame, VisualScope scope, IReadOnlyList<WorldEvent>? events = null)
    {
        var world = frame.World;
        var observable = frame.Observable;
        CityId? focusedCity = scope.Kind == VisualScopeKind.City && Guid.TryParse(scope.RefId, out var cityGuid)
            ? new CityId(cityGuid)
            : null;
        bool isWorld = scope.Kind == VisualScopeKind.World;
        // #921: o escopo de uma cidade não monta os limites nem as pessoas das outras
        var focusedBounds = focusedCity is { } focus ? frame.BoundsOf(focus) : null;
        var cityBounds = isWorld ? frame.CityBounds : null;

        var bodies = focusedCity is not null || isWorld ? frame.BodiesIn(focusedCity) : [];
        var npcs = new List<NpcVisual>();
        var rest = new List<ProcessVisual>();
        var eat = new List<ProcessVisual>();
        var carry = new List<ProcessVisual>();
        foreach (var scoped in focusedCity is { } id ? frame.NpcsIn(id, bodies) : isWorld ? frame.NpcsInWorld(bodies) : []) // #956: e quem está perto dos corpos conduzidos
        {
            var npc = scoped.Npc;
            npcs.Add(frame.NpcVisualOf(scoped, NpcVisualOf));
            if (npc.CurrentAction == ActionType.Sleep)
            {
                var snapshot = RestPresentation.ToProcess(world, npc);
                rest.Add(new ProcessVisual(
                    snapshot.Id, "rest", snapshot.ActorId, snapshot.Progress, snapshot.DescriptorKey,
                    snapshot.Status.Quality, snapshot.Status.RemainingHours, snapshot.Status.Location));
            }
            else if (npc.CurrentAction == ActionType.Eat)
            {
                var snapshot = FoodPresentation.ToProcess(world, npc);
                eat.Add(new ProcessVisual(
                    snapshot.Id, "food", snapshot.ActorId, snapshot.Progress, snapshot.DescriptorKey,
                    Quality: null, snapshot.Status.RemainingHours, npc.CurrentLocation));
            }

            if (LivingWorld.Simulation.Invention.Hands.Of(world, npc) is { Quantity: > 0 } hands && !frame.IsDeliveringWater(npc.Id))
            {
                var snapshot = ResourceProcessPresentation.CarryOf(world, npc)!;
                carry.Add(new ProcessVisual(
                    snapshot.Id, snapshot.Kind, snapshot.TargetId, snapshot.Progress, snapshot.DescriptorKey,
                    Quality: null, snapshot.RemainingHours, snapshot.Location)
                { ResourceId = hands.ResourceId, ResourceName = observable.Names.Resource(hands.ResourceId) });
            }
        }

        if (focusedCity is { } crowded && world.FindCity(crowded) is { Background: not null } busy) // #257: a rua cheia
        {
            npcs.AddRange(BackgroundProjector.Walkers(observable, busy));
            npcs.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        }

        var cities = new List<CityVisual>();
        if (isWorld)
        {
            var densities = frame.Densities;
            foreach (var city in world.ActiveCities().OrderBy(city => city.Id.Value))
            {
                var bounds = cityBounds![city.Id];
                cities.Add(new CityVisual(
                    city.Id, city.Name, city.Location, frame.PopulationOf(city.Id) + (city.Background?.Alive ?? 0), // #257
                    new CellBounds(bounds.Origin.X, bounds.Origin.Y, bounds.Width, bounds.Height),
                    city.FoundedFromCityId)
                { Density = densities.GetValueOrDefault(city.Id) });
            }
        }

        var visibleBuildings = new List<Building>();
        var seenCities = focusedCity is { } cityId ? SeenCities.From(frame, cityId) : [];
        var buildings = seenCities.SelectMany(city => Buildings(frame, city.Id, visibleBuildings)).ToList();
        if (seenCities.Count > 1) buildings.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));

        var processes = new List<ProcessVisual>(rest.Count + eat.Count + carry.Count + frame.ResourceProcesses.Count + frame.CropProcesses.Count);
        processes.AddRange(rest);
        processes.AddRange(eat);
        processes.AddRange(frame.ResourceProcesses);
        processes.AddRange(carry);
        processes.AddRange(frame.CropProcesses);
        if (focusedCity is { } processCityId && world.FindCity(processCityId) is { } processCity)
            for (int index = 0; index < processCity.ConstructionQueue.Count; index++)
            {
                var project = processCity.ConstructionQueue[index];
                long totalTicks = world.CityCatalog.BuildingRecipes.TryGetValue(project.BuildingTypeId, out var recipe)
                    ? recipe.TicksToBuild
                    : Math.Max(1, project.TicksRemaining);
                double progress = 1.0 - project.TicksRemaining / (double)totalTicks;
                // AD-184: a obra com lote escolhido está no lote dela (antes, o anel fixo de sempre)
                var site = project.SiteX >= 0 ? new CellCoord(project.SiteX, project.SiteY) : BuildingPlacementResolver.ResolveQueuedSite(processCity, index);
                processes.Add(new ProcessVisual(index, "construction", project.BuildingTypeId, progress, "construction", Location: site));
            }
        if (focusedCity is { } worksCity) // AD-184: casa e oficina em obra, no lote, com o id da obra
            foreach (var work in LivingWorld.Simulation.Cities.Works.WorkView.InCity(world, worksCity))
                processes.Add(new ProcessVisual(-1_000_000 - work.Id, "build-work", work.Id, work.Progress, work.Kind, Location: work.Location));

        foreach (var construct in world.ExtraordinaryConstructs
            .Where(construct => InScope(construct.Origin))
            .OrderBy(construct => construct.Id))
            processes.Add(new ProcessVisual(
                -construct.Id - 1,
                "extraordinary-construct",
                construct.CreatorId.Value,
                construct.Durability / (double)construct.MaxDurability,
                construct.AppearanceToken,
                Quality: construct.Durability / (double)construct.MaxDurability,
                RemainingHours: Math.Max(0, construct.ExpiresAtTick - world.CurrentDate.TotalHours),
                Location: construct.Origin,
                Footprint: construct.Footprint,
                AppearanceToken: construct.AppearanceToken));

        IReadOnlyList<IndicatorUpdate> indicators = focusedCity is { } indicatorCity
            ? BuildIndicators(CityPopulationQuery.Indicators(world, indicatorCity) with { Population = CityPopulationQuery.Residents(world, indicatorCity) })
            : [];

        // a cidade: dentro dos limites dela; o Mundo: fora dos de todas; e, nos dois, o que está perto de um corpo conduzido (#956)
        bool InScope(CellCoord cell) => (focusedBounds is { } mine ? mine.Contains(cell) : cityBounds is not null && !cityBounds.Values.Any(bounds => bounds.Contains(cell)))
            || BodyReach.Near(bodies, cell);
        // #1427: o bicho vive fora da rua: a cidade vê também os da mata e da água em volta
        bool InNature(CellCoord cell) => InScope(cell) || (focusedBounds is { } mine
            && cell.X >= mine.Origin.X - NatureReach && cell.X < mine.Origin.X + mine.Width + NatureReach
            && cell.Y >= mine.Origin.Y - NatureReach && cell.Y < mine.Origin.Y + mine.Height + NatureReach);
        var climateCell = focusedCity is { } climateCity && world.FindCity(climateCity) is { } focused
            ? focused.Location
            : new CellCoord(world.Map.Width / 2, world.Map.Height / 2);
        return new LivingScopeState(npcs, cities, buildings, processes, indicators, Events(world, events, observable.Names))
        {
            BodyReach = BodyReach.Cells,
            BuildingStates = frame.BuildingStates(visibleBuildings),
            Crops = ObservableProjector.Crops(observable, InScope),
            Animals = focusedCity is not null ? ObservableProjector.Animals(observable, InNature) : [],
            FaunaGroups = isWorld ? frame.FaunaGroups : [],
            Leavings = ObservableProjector.Leavings(observable, InScope),
            Lying = LivingWorld.Api.Visual.Observable.LyingVisual.In(observable, InScope),
            Objects = focusedCity is { } objectCity ? ObservableProjector.Objects(observable, objectCity) : [],
            Climate = ObservableProjector.Climate(world, climateCell),
            Roads = RoadsOf(world, seenCities, isWorld),
            Avenues = focusedCity is not null ? AvenueRows.In(world, seenCities) : isWorld ? AvenueRows.In(world, world.ActiveCities()) : null,
            Wells = focusedCity is { } wellCity ? WellProjector.InCity(world, wellCity) : [],
            Works = focusedCity is { } workCity ? WorkSiteProjector.InCity(world, workCity, observable.Names) : [],
            Cars = focusedCity is { } carCity ? [.. CarProjector.InCity(world, carCity), .. BackgroundProjector.Cars(world, world.FindCity(carCity))] : [],
            VehicleModels = focusedCity is not null ? CarProjector.Models(world) : [],
            Emergencies = focusedCity is { } alarmed ? EmergencyProjector.InCity(world, alarmed) : [], // #1369
            Fairs = focusedCity is { } fairCity ? FairProjector.InCity(world, fairCity, observable.Names) : [],
            Fires = FireProjector.InScope(world, InScope),
            Tick = frame.Tick,
        };
    }

    private static NpcVisual NpcVisualOf(ScopeProjectionFrame frame, ScopedNpc scoped, NpcVisual? previous)
    {
        var npc = scoped.Npc;
        var shown = LivingWorld.Simulation.Players.Talks.ShownAction(frame.World, npc); // #1450: «Conversando» só com alguém ali
        var observable = ObservableProjector.Npc(frame.Observable, npc, previous?.Observable);
        var target = TargetOf(frame.World, npc, previous);
        var extraordinary = ExtraordinaryNpcVisualProjector.Build(frame.World, npc.Id);
        var power = PowerVisual.Of(frame.World, npc.Id);
        var stand = StandOf(frame.World, npc);
        var postRoute = PostRouteOf(frame.World, npc, stand);
        var carrier = npc.CarriedBy is null ? LivingWorld.Simulation.Fire.FireRescue.BearerOf(frame.World, npc) : LivingWorld.Simulation.Population.Family.ChildCare.OnTheWayWith(frame.World, npc); // #201: no colo, faz o caminho de quem a leva
        if (postRoute is { Count: 0 }) postRoute = null; // #653: sem caminho a pé (o posto assim já fica na entrada: BodyPoint.StandOf)
        if (previous is not null && frame.WeatherAsBefore && ReferenceEquals(previous.Observable, observable) && ReferenceEquals(previous.ActionTarget, target)
            && previous.Location == stand && ReferenceEquals(previous.PostRoute, postRoute) && previous.CurrentAction == shown && previous.City == npc.City
            && previous.RelocationDestination == scoped.Relocation && Equals(previous.Extraordinary, extraordinary) && Equals(previous.Power, power)
            && Equals(previous.Appearance, npc.Appearance) && previous.ActionStartedAtTick == npc.ActionStartedAtTick
            && previous.Intent == npc.CurrentIntent && previous.IntentKey == npc.IntentTarget
            && (npc.CurrentAction == ActionType.Travel || previous.RouteDepartedAtMs == carrier?.ActionStartedAtMs))
            return previous; // AD-172: nada visível mudou desde o tick anterior
        var (route, arrival, over, intentTarget) = RouteOf(frame, carrier ?? npc, carrier is null ? previous : null);
        return new NpcVisual(
            npc.Id, stand, shown, npc.City, scoped.Relocation, extraordinary, npc.Appearance)
        {
            Route = route,
            RouteArrivalAtMs = arrival,
            RouteDepartedAtMs = route is null ? null : (carrier ?? npc).ActionStartedAtMs, // AD-185: a saída da viagem, explícita (#597: com a fase da hora)
            RouteOver = over,
            PostRoute = postRoute,
            Observable = observable,
            Power = power,
            ActionStartedAtTick = npc.ActionStartedAtTick,
            ActionTarget = target,
            Intent = npc.CurrentIntent,
            IntentTarget = intentTarget, // #201: o da pequena no colo é o de quem a leva: onde a rota acaba
            IntentKey = npc.IntentTarget,
        };
    }

    /// <summary>#653: o caminho a pé da entrada do lugar (onde a rota da viagem acaba) até o posto em que a pessoa trabalha: na lavoura ele fica
    /// até 48 células fora do prédio. É o das ruas (<see cref="LivingWorld.Simulation.Behavior.Decision.TravelPose.PathOf"/>), com a volta nos prédios de
    /// pé agora que ela cruza, guardado por par de lugares até o chão, as ruas ou os prédios mudarem, e só os cantos vão ao fio. Nulo a até
    /// uma célula e meia da entrada; vazio sem caminho a pé.</summary>
    private static IReadOnlyList<CellCoord>? PostRouteOf(WorldState world, Npc npc, CellCoord stand)
    {
        if (LivingWorld.Simulation.Players.BodyPoint.Beside(npc.CurrentLocation, stand)) return null;
        return CornersOf.GetValue(LivingWorld.Simulation.Players.BodyPoint.PostPath(world, npc, stand), Corners);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyList<CellCoord>, IReadOnlyList<CellCoord>> CornersOf = new();

    /// <summary>As pontas do caminho e as células em que ele muda de rumo: entre duas seguidas anda-se reto (ou na diagonal), célula a célula.</summary>
    public static IReadOnlyList<CellCoord> Corners(IReadOnlyList<CellCoord> cells)
    {
        var corners = new List<CellCoord>();
        for (int i = 0; i < cells.Count; i++)
            if (i == 0 || i == cells.Count - 1 || cells[i].X - cells[i - 1].X != cells[i + 1].X - cells[i].X || cells[i].Y - cells[i - 1].Y != cells[i + 1].Y - cells[i].Y)
                corners.Add(cells[i]);
        return ValueList<CellCoord>.Of(corners);
    }

    /// <summary>AD-176: a rota real de quem viaja, da célula onde está até a chegada, e o instante (ms) da chegada; o mesmo registro da
    /// viagem do tick anterior se ela não mudou (mesma ação, mesmo início, mesmo lugar).
    /// AD-189: e o alvo da viagem ("tipo:id", a mesma decisão do destino), calculado junto e guardado com a rota.
    /// #597 (AD-406): a chegada é a do motor ao milissegundo (a perna gravada na saída; sem ela, a mesma conta da pose,
    /// <see cref="LivingWorld.Simulation.Behavior.Decision.TravelPose"/>): o boneco anda no passo real de quem viaja.</summary>
    private static (IReadOnlyList<CellCoord>? Route, long? Arrival, IReadOnlyList<int>? Over, string? IntentTarget) RouteOf(
        ScopeProjectionFrame frame, Npc npc, NpcVisual? previous)
    {
        if (npc.CurrentAction != ActionType.Travel) return (null, null, null, null);
        if (previous is { Route: not null } && frame.WeatherAsBefore && previous.CurrentAction == ActionType.Travel
            && previous.RouteDepartedAtMs == npc.ActionStartedAtMs && previous.Location == npc.CurrentLocation
            && previous.IntentKey == npc.IntentTarget)
            return (previous.Route, previous.RouteArrivalAtMs, previous.RouteOver, previous.IntentTarget);
        var world = frame.World;
        var leg = npc.TravelLegTo is { } planned && planned != npc.CurrentLocation && npc.TravelLegEndMs > npc.ActionStartedAtMs
            ? (planned, npc.TravelLegEndMs) : ((CellCoord, long)?)null;
        if ((leg?.Item1 ?? LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TravelDestinationFor(world, npc, frame.Markets)) is not { } to
            || to == npc.CurrentLocation)
            return (null, null, null, null);
        string? intentTarget = LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TravelIntentTargetFor(world, npc, frame.Markets);
        var cells = LivingWorld.Simulation.Fire.FireExit.RouteOf(world, npc, to) // #210: quem foge do fogo sai pela porta
            ?? LivingWorld.Simulation.Cities.Streets.StreetRoutes.PathOf(world, npc.TravelOrigin, to,
            stairs: leg is not null && LivingWorld.Simulation.Behavior.Decision.TravelPose.HourlyLeg(npc)); // a mesma da pose
        if (leg is not null && npc.TravelStand == to) cells = LivingWorld.Simulation.Cities.StandReservation.WayTo(world, cells); // #772: contorna os prédios de pé, como a pose e o tempo
        cells = LivingWorld.Simulation.Objects.CarWalk.Round(world, cells); // #1417: e os carros parados, como a pose
        long? arrival = leg?.Item2 ?? (world.FineTime
            ? LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TravelArrivalMs(world, npc, frame.Markets)
            : LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TravelArrivalTick(world, npc, frame.Markets) is { } hour
                ? hour * LivingWorld.Domain.Shared.WorldMillis.PerHour + npc.ActionPhaseMs : null);
        // AD-185: as células "por cima" (escada, laje, telhado de casa colada), por índice na rota; nulo quando nenhuma
        var over = LivingWorld.Simulation.Cities.Streets.StreetRoutes.OverIndicesOf(world, cells);
        return (ValueList<CellCoord>.Of(cells), arrival, over.Count == 0 ? null : ValueList<int>.Of(over), intentTarget);
    }

    /// <summary>AD-176: as ruas do escopo, em ordem de célula (linha, coluna).</summary>
    private static IReadOnlyList<StreetCellView> RoadsOf(WorldState world, IReadOnlyList<LivingWorld.Domain.Cities.City> seen, bool isWorld)
    {
        if (seen.Count == 1) return Weathered(world, AvenueRows.RestOf(world, seen[0]));
        return Weathered(world, (isWorld ? world.ActiveCities() : seen).SelectMany(c => AvenueRows.RestOf(world, c)).OrderBy(r => r.Cell.Y).ThenBy(r => r.Cell.X).ToList());
    }

    /// <summary>AD-180: cada célula de rua com o chão do dia (molhado, lama, neve); sem o tempo, a lista como está.</summary>
    private static IReadOnlyList<StreetCellView> Weathered(WorldState world, IReadOnlyList<StreetCellView> roads)
    {
        if (world.Weather is null || roads.Count == 0) return roads;
        var result = new List<StreetCellView>(roads.Count);
        foreach (var road in roads) result.Add(road.WithWeather(world));
        return result;
    }

    /// <summary>O alvo do tick anterior ainda vale (mesmo tipo e id), sem montar o texto do id de novo. Espelha
    /// <c>NpcInspectionQuery.TargetOf</c>; o teste de cadência confere contra a projeção sem memória a cada tick.</summary>
    /// <summary>Alvo da ação. AD-193: quem trabalha no lote de uma obra (diarista ou ajudante, mesmo com emprego nas horas livres) tem a
    /// obra como alvo (<c>work:id</c>); senão o alvo de sempre. O registro anterior é reaproveitado quando o alvo não mudou.</summary>
    /// <summary>#223: onde o corpo fica desenhado. Quem trabalha no prédio do ofício fica no posto que o motor lhe deu (a célula do campo
    /// ou do piso, com lotação por célula) em vez de no ladrilho do prédio inteiro; o resto, no lugar de sempre.</summary>
    private static CellCoord StandOf(WorldState world, Npc npc) =>
        npc.CarriedBy is not null && LivingWorld.Simulation.Population.Family.ChildCare.BearerOf(world, npc) is { } bearer ? StandOf(world, bearer) // #201: a pequena fica com quem a tem
        : LivingWorld.Simulation.Players.BodyPoint.StandOf(world, npc);

    private static NpcActionTargetDto? TargetOf(WorldState world, Npc npc, NpcVisual? previous)
    {
        if (WorkSiteProjector.SiteTargetOf(world, npc) is { } workId)
            return previous?.ActionTarget is { Kind: "work" } same && IsId(same.Id, workId)
                ? same
                : new NpcActionTargetDto("work", workId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (LivingWorld.Simulation.Objects.FairGround.StallOf(world, npc) is { } stall) // #788: vira-se para a mesa da barraca (a célula do lado em que ela se encosta)
        {
            string table = LivingWorld.Simulation.Objects.FairGround.TableOf(stall);
            return previous?.ActionTarget is { Kind: "stall" } kept && kept.Id == table ? kept : new NpcActionTargetDto("stall", table);
        }

        return previous is not null && previous.ActionTarget is not { Kind: "work" or "stall" } && SameTarget(previous.ActionTarget, npc)
            ? previous.ActionTarget
            : NpcInspectionQuery.TargetOf(npc);
    }

    private static bool SameTarget(NpcActionTargetDto? previous, Npc npc) => (npc.CurrentAction, previous) switch
    {
        (ActionType.Work, null) => npc.Employer is null,
        (ActionType.Sleep, null) => npc.Household is null,
        (ActionType.Socialize, null) => NpcInspectionQuery.TalkPartnerOf(npc) is null,
        (_, null) => true,
        (ActionType.Work, { Kind: "workplace" }) when npc.Employer is { } workplace => IsId(previous.Id, workplace.Value),
        (ActionType.Sleep, { Kind: "household" }) when npc.Household is { } household => IsId(previous.Id, household.Value),
        (ActionType.Socialize, { Kind: "npc" }) when NpcInspectionQuery.TalkPartnerOf(npc) is { } partner => IsId(previous.Id, partner.Value),
        _ => false,
    };

    private static bool IsId(string text, long id) => long.TryParse(text, out long parsed) && parsed == id;

    private static List<BuildingVisual> Buildings(ScopeProjectionFrame frame, CityId cityId, List<Building> visible)
    {
        var world = frame.World;
        var result = new List<BuildingVisual>();
        var city = world.FindActiveCity(cityId);
        if (city is null || frame.BoundsOf(cityId) is not { } bounds) return result;
        var recipes = world.CityCatalog.BuildingRecipes;
        bool pricesBuildings = recipes.Values.Any(r => r.Pricing is not null || r.Lodging is not null);
        var valuation = pricesBuildings ? new ValuationContext(world, city) : null;
        foreach (var building in world.BuildingsIn(cityId)) // por id; #921
        {
            // null = escassez de terra pra este prédio agora — excluído desta resposta em vez de derrubar o escopo; nunca persistido.
            if (BuildingPlacementResolver.ResolveLot(building, city, world, bounds) is not { } resolved) continue;
            if (!FitsInside(building, resolved.Position, resolved.Orientation, bounds)) continue;
            var plan = ObservableProjector.Plan(building, resolved.Orientation);
            visible.Add(building);
            long value = 0;
            LodgingMarker? lodging = null;
            if (valuation is not null && recipes.TryGetValue(building.BuildingTypeId, out var recipe))
            {
                value = BuildingValuation.ValueOf(valuation, building, recipe);
                if (recipe.Lodging is not null)
                    lodging = new LodgingMarker(
                        DwellingCapacity.Of(world, building), world.HouseholdsIn(building.Id).Count,
                        BuildingValuation.RentOf(valuation, building, recipe), BuildingValuation.NightlyOf(valuation, building, recipe));
            }

            result.Add(new BuildingVisual(building.Id, building.City, building.BuildingTypeId, resolved.Position, resolved.Orientation)
            {
                Floors = plan.Floors,
                GroundFootprint = plan.GroundFootprint,
                GroundWalls = plan.GroundWalls ?? [],
                GroundDoors = plan.GroundDoors ?? [],
                Value = value,
                Lodging = lodging,
                // AD-173: o lote de verdade (quintal, passagem da porta à rua, rua da frente)
                Lot = LotOf(world, city, building, resolved.Position, resolved.Croft),
                Work = LivingWorld.Simulation.Cities.Works.WorkView.Of(world, building), // AD-184: canteiro
                HouseOfFounderId = city.FounderHouse == building.Id.Value ? city.FounderId : null, // #195
                DamagePm = building.DamagePm, // ADR-0073
            });
        }

        return result;
    }

    private static bool FitsInside(Building building, CellCoord position, int orientation, CityBounds bounds)
    {
        var footprint = BuildingFootprintGenerator.Generate(building.Id, building.BuildingTypeId, orientation, building.Shape);
        for (int i = 0; i < footprint.Count; i++)
            if (!bounds.Contains(new CellCoord(position.X + footprint[i].Cell.X, position.Y + footprint[i].Cell.Y)))
                return false;
        return true;
    }

    private static List<NotableVisualEvent> Events(WorldState world, IReadOnlyList<WorldEvent>? events, PresentationNames names)
    {
        var logged = (events ?? [])
            .OrderBy(evt => evt.Tick).ThenBy(evt => evt.Kind).ThenBy(evt => evt.Payload, StringComparer.Ordinal)
            .Select(evt =>
            {
                var involved = EventInvolvementReader.Read(world, evt);
                return new NotableVisualEvent(
                    evt.Tick, evt.Kind, CrimeEventNarrator.Describe(world, evt) ?? WildlifeEventNarrator.Describe(world, evt) ?? LivingEventPresentationCatalog.Describe(evt),
                    EventInvolvementReader.LocationOf(world, evt, involved))
                { Involved = involved, EventId = evt.EventId, Told = EventTeller.Tell(world, evt, involved, names) };
            });
        var founding = world.ActiveCities()
            .Where(city => city.FoundedFromCityId is not null)
            .Select(city =>
            {
                var involved = new EventInvolved(SubjectId: city.FounderId, CityId: city.Id.ToString(), Motive: city.FounderId is null ? null : "fundador");
                var evt = new WorldEvent(city.FoundedAtTick, WorldEventKind.SettlementFounded, $"{city.Id.Value}|{city.FoundedFromCityId}|{city.FounderId ?? -1}|");
                return new NotableVisualEvent(evt.Tick, evt.Kind, LivingEventPresentationCatalog.Describe(evt.Kind), city.Location)
                { Involved = involved, Told = EventTeller.Tell(world, evt, involved, names) };
            });
        return logged
            .Concat(founding)
            // #1465: dois nascimentos na mesma hora são dois; a miudeza igual da mesma hora segue numa linha só, agora com a conta
            .GroupBy(evt => (evt.Tick, evt.Kind, evt.Label, Own: evt.Told is { Small: false } && evt.EventId > 0 ? evt.EventId : 0, evt.Told!.Group))
            .Select(same => same.Skip(1).Any() && same.MinBy(evt => evt.EventId) is { EventId: > 0, Told: { } told } first ? first with { Told = told with { Count = same.Count() } } : same.First()) // o menor número não muda quando chega mais um: o cliente troca a linha, não soma outra
            .OrderBy(evt => evt.Tick).ThenBy(evt => evt.Kind)
            .ToList();
    }

    private static IReadOnlyList<IndicatorUpdate> BuildIndicators(CityIndicatorValues values) =>
    [
        new("population", values.Population),
        new("wealth", values.Wealth),
        new("health", values.Health),
        new("inequality", values.Inequality),
        new("economy", values.Economy),
        new("housing", values.Housing),
    ];

    /// <summary>AD-173: o lote com listas de igualdade por conteúdo, para o diff de escopo não reenviar o prédio a cada tick.</summary>
    private static LotView? LotOf(WorldState world, LivingWorld.Domain.Cities.City city, Building building, CellCoord position, int croft) =>
        CityStreets.LotOf(world, city, building, position, croft) is { } lot
            ? lot with { Croft = ValueList<CellCoord>.Of(lot.Croft), FrontPath = ValueList<CellCoord>.Of(lot.FrontPath), AccessCells = ValueList<CellCoord>.Of(lot.AccessCells), Gates = ValueList<LotGate>.Of(lot.Gates) }
            : null;
}
