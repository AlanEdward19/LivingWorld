using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Founding;

/// <summary>Checa mensalmente se algum cluster de prédios de overflow de uma cidade já reúne
/// população materializada suficiente pra fundar uma cidade nova — a
/// MESMA fórmula/limiar que <see cref="SettlementFoundingSystem"/> já usa pra fundação normal
/// (<c>população / (população + 1) &gt;= CityRules.FoundingConcentrationThreshold</c>), nunca um
/// limiar mais fraco por contagem de prédios (spec: "1 casa não funda uma cidade, 1 pessoa não
/// funda uma cidade, uma sociedade funda"). Ao bater o limiar, agenda um evento único em
/// <c>now + CityRules.OrganizationTicks</c> (mesmo padrão de <see cref="SettlementFoundingSystem"/>),
/// guardado pelo marcador <see cref="Building.ClusterFoundingScheduledAtTick"/> em cada prédio do
/// cluster capturado. Ao disparar, reverifica o limiar (o cluster pode ter esvaziado durante a
/// espera) e, se ainda válido, funda a <see cref="City"/> no centroide do cluster, reatribuindo
/// prédios e households/Npcs geometricamente dentro dos bounds iniciais da cidade nova.</summary>
[LivingCapability("FOUNDING")]
public sealed class SpatialSettlementFoundingSystem : ISimulationSystem
{
    public const string SystemName = "cities-spatial-settlement-founding";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.CityRules.Enabled) return;
        var rules = world.CityRules;

        ScheduleAdjacentDaughterMerges(world, ctx, rules);

        foreach (var city in world.ActiveCities().OrderBy(city => city.Id.Value))
        {
            foreach (var cluster in OverflowClusterFinder.FindClusters(world, city))
            {
                if (cluster.Buildings.Any(b => b.ClusterFoundingScheduledAtTick is not null))
                    continue; // já agendado (mesmo cluster ou um que o sobrepõe), não reagenda
                // #173: com a regra conta quem mora no aglomerado, não quem está de passagem na hora da conta
                var settled = world.FamilyRules.Kin is null ? null
                    : FoundingParty.Settled(world, city.Id, cluster.Buildings.Select(b => b.Id).ToHashSet(), cluster.Bounds);
                if (!FoundingConcentration.ClearsThreshold(settled is null ? cluster.Population : PeopleOf(world, settled).Count, rules))
                    continue; // prédios sem (ou com poucos) residentes reais nunca fundam nada
                if (settled is not null && !FoundingParty.Sustains(world, settled, world.FamilyRules.Kin!))
                    continue; // #173: gente solta não funda; o aglomerado espera juntar famílias
                if (!FarByRoad(world, city, cluster, settled))
                    continue; // AD-176: perto pelo caminho do trabalho e do mercado, o aglomerado continua parte da mãe

                string payload = $"{city.Id.Value}|{string.Join(",", cluster.Buildings.Select(b => b.Id.Value))}";
                ctx.ScheduleEvent(ctx.CurrentTick + rules.OrganizationTicks, SystemName, payload);
                foreach (var building in cluster.Buildings)
                    building.MarkClusterFoundingScheduled(ctx.CurrentTick);
            }
        }
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload!.StartsWith("merge|", StringComparison.Ordinal))
        {
            HandleMergeEvent(world, ctx, evt.Payload);
            return;
        }

        var parts = evt.Payload!.Split('|');
        var motherCityId = new CityId(Guid.Parse(parts[0]));
        var capturedBuildingIds = parts[1].Split(',').Select(long.Parse).ToHashSet();

        // #173: a tentativa acabou: se a cidade não nascer agora, o mesmo aglomerado pode tentar de novo quando juntar gente
        if (world.FamilyRules.Kin is not null)
            foreach (var building in world.Buildings)
                if (capturedBuildingIds.Contains(building.Id.Value)) building.ClearClusterFoundingScheduled();

        var motherCity = world.FindCity(motherCityId);
        if (motherCity is null || motherCity.MergedIntoCityId is not null) return;

        var buildings = world.Buildings
            .Where(b => capturedBuildingIds.Contains(b.Id.Value) && b.City == motherCityId)
            .ToList();
        if (buildings.Count == 0) return; // cluster inteiro já reatribuído/removido nesse meio tempo

        long motherPopulation = CityPopulationQuery.Population(world, motherCityId);
        var (motherPopulationBounds, _) =
            SpatialBoundsResolver.ResolveCity(motherCity, motherPopulation, world.Map.Width, world.Map.Height);
        var ownedBoxes = CityOccupancy.OwnedBuildingFootprintBoxesWithOwners(world, motherCity, motherPopulationBounds)
            .Where(p => capturedBuildingIds.Contains(p.Building.Id.Value))
            .Select(p => p.Box)
            .ToList();
        if (ownedBoxes.Count == 0) return;

        var clusterBounds = OverflowClusterFinder.UnionBounds(ownedBoxes);
        List<Household>? settled = null;
        if (world.FamilyRules.Kin is not null)
        {
            settled = FoundingParty.Settled(world, motherCityId, capturedBuildingIds.Select(id => new BuildingId(id)).ToHashSet(), clusterBounds);
        }
        long population = settled is not null ? PeopleOf(world, settled).Count
            : world.Npcs.Count(npc => npc.IsAlive && clusterBounds.Contains(npc.CurrentLocation));
        if (!FoundingConcentration.ClearsThreshold(population, world.CityRules))
            return; // cluster esvaziou durante a espera — dropado silenciosamente, nunca força uma cidade injustificada

        // #173: cada casa decide se vai; se as que vão não se sustentam, a cidade não nasce
        List<Household>? going = null;
        if (settled is not null)
        {
            going = FoundingParty.Willing(world, ctx, settled);
            if (!FoundingParty.Sustains(world, going, world.FamilyRules.Kin!)) return;
        }

        // Post-ship fix (Fix 2, 2026-08-23): a distância de absorção só era checada no AGENDAMENTO
        // (Tick, via OverflowClusterFinder), nunca reverificada aqui no disparo -- se outra cidade
        // cresceu (absorveu mais overflow) durante a espera de OrganizationTicks e passou a ficar
        // dentro do alcance de absorção deste cluster, fundar mesmo assim produziria uma cidade
        // nova colada na vizinha (o próprio bug relatado). Mesmo padrão da reverificação de
        // concentração acima: dropa silenciosamente em vez de forçar uma fundação injustificada.
        if (OverflowClusterFinder.IsWithinAbsorptionRangeOfAnyOtherCity(world, motherCityId, clusterBounds, CityOccupancy.Ring(world)))
            return; // absorção por uma cidade vizinha tem precedência sobre fundar uma nova (spec Edge Cases)

        var centroid = new CellCoord(
            clusterBounds.Origin.X + clusterBounds.Width / 2,
            clusterBounds.Origin.Y + clusterBounds.Height / 2);

        // Post-ship fix (user-reported, 2026-08-23, "MorNorHol" founded off-map): unlike
        // FoundingSitePicker.Pick (which validates every candidate against world.Map.Width/Height
        // before returning it), this centroid came straight from OverflowClusterFinder.UnionBounds
        // with no map-bounds check at all -- an authored building placed off-map (separate,
        // pre-existing gap, not fixed here) could feed an off-map cluster into a real founding.
        // Same silent-drop convention as the two checks above: an overflow cluster that only
        // exists because of an off-map building is a symptom of THAT gap, not something to paper
        // over by clamping a nonsensical centroid into a random on-map cell.
        if (centroid.X < 0 || centroid.Y < 0 || centroid.X >= world.Map.Width || centroid.Y >= world.Map.Height)
            return; // centroide fora do mapa -- dropado silenciosamente, nunca força uma cidade fora do mundo

        // AD-183: quem lidera a saída funda; o costume da cultura decide se a cidade leva o nome dele
        var founder = world.FamilyRules.Names.FounderHonor
            ? Population.Naming.Founders.Pick(world, going ?? Population.Naming.Founders.Leaving(world, motherCityId, clusterBounds), ctx.CurrentTick) : null;
        var (cityName, nameCustom) = world.FamilyRules.Names.FounderHonor
            ? CityNameGenerator.GenerateDaughter(world, CityNameGenerator.FoundingCulture(world, motherCity), motherCity, founder)
            : (CityNameGenerator.Generate(world, CityNameGenerator.FoundingCulture(world, motherCity), motherCity), "");
        // #195: o largo se abre na porta de quem funda, se houver chão para ele ali
        var founderHouse = FounderHouse.Of(world, buildings, founder);
        var center = founderHouse is null ? centroid : FounderHouse.SquareAt(world, motherCity, founderHouse, centroid) ?? centroid;
        // #173: a casa de quem fica segue da mãe
        var leaving = buildings.Where(b => going is null || !world.Households.Any(h => h.Dwelling == b.Id && !going.Contains(h))).ToList();
        // #173: encostada na mãe, a vila seria unida a ela no mês seguinte (ScheduleAdjacentDaughterMerges): o aglomerado continua parte dela
        if (going is not null && CityOccupancy.GapAfterLeaving(world, motherCity, center, leaving, PeopleOf(world, going).Count) <= CityOccupancy.Ring(world))
            return;
        var newCity = new City(
            world.NextCityId(), center, ctx.CurrentTick, motherCityId, AggregatePopulationPool.Empty,
            name: cityName, founderId: founder?.Id.Value, founderHouse: founderHouse?.Id.Value);
        world.AddCity(newCity);
        foreach (var building in leaving)
            building.JoinCity(newCity.Id);

        // Locais de trabalho fisicamente contidos no cluster passam a pertencer ao novo
        // assentamento junto com seus prédios. Sem isto, fundadores continuavam empregados na
        // cidade-mãe e atravessavam o mapa de volta no próximo turno de trabalho.
        foreach (var workplace in world.Workplaces
                     .Where(workplace => (workplace.City == motherCityId || workplace.City == default)
                                           && clusterBounds.Contains(workplace.Location))
                     .OrderBy(workplace => workplace.Id.Value))
            workplace.JoinCity(newCity.Id);
        world.ForgetWatchRounds(); // #1020

        // dynamic-city-growth: "bounds iniciais da cidade nova" = a própria caixa do cluster
        // (não um box só-população, que pode ficar menor que o cluster que a fundou e nem conter
        // os prédios/households que a fundaram) — mesmo espírito de bounds.Contains(location) de
        // NpcScopeResolver, aplicado aqui à geometria real que já existe.
        //
        // Household.Location representa a residência estável anterior; para descobrir quem
        // realmente formou um cluster novo, usamos a posição corrente do chefe no instante da
        // fundação. Depois da reatribuição, essa posição passa a ser a nova residência estável.
        // Post-ship fix (round 2, 2026-08-23, "population jumping between two adjacent cities"):
        // this loop swept up ANY household in the world whose head currently stands inside
        // clusterBounds, with no check that the household actually belonged to the founding
        // cluster's own mother city -- a household already settled in a NEIGHBORING city (which
        // is expected to be geometrically close, since it took Fix 1's cross-city bounds clamp to
        // even let two cities coexist this near each other) got poached back and forth every
        // monthly re-scan just because its head happened to be standing in this cluster's
        // footprint at this exact tick. Only households that were genuinely part of motherCityId
        // (the cluster's real origin) may be reassigned.
        foreach (var household in going ?? (IEnumerable<Household>)world.Households.OrderBy(household => household.Id.Value))
        {
            if (household.City != motherCityId) continue;
            if (world.FindNpc(household.Head) is not { IsAlive: true } head) continue;
            if (going is null && !clusterBounds.Contains(head.CurrentLocation)) continue;
            if (going is not null) Population.Family.ServiceSystem.Dismiss(world, ctx, household, "mudanca"); // #192: o criado não vai com a casa

            // CurrentLocation identifica quem fundou o cluster; a partir daqui ela se torna a
            // residência estável usada por sono e pelas próximas avaliações de migração. Quem já mora ali (#173) segue na sua casa.
            var place = going is null ? head.CurrentLocation : FoundingParty.PlaceOf(world, household);
            LivingWorld.Simulation.Invention.Hands.HouseMoves(world, household, place); // #1228
            household.JoinCity(newCity.Id, place);
            foreach (var memberId in household.Members.OrderBy(id => id.Value))
            {
                var member = world.FindNpc(memberId);
                if (member is null) continue;
                member.JoinCity(newCity.Id);
            }
        }
        // #659 (AD-421): a parte de quem saiu do caixa comum, contada depois que as casas mudaram de cidade
        long left = CityPopulationQuery.Population(world, newCity.Id);
        FoundingDotation.Transfer(motherCity, newCity, left, left + CityPopulationQuery.Population(world, motherCityId));
        if (world.FamilyRules.Names.FounderHonor) Population.Naming.Founders.Record(world, ctx, newCity, motherCity, founder, nameCustom);
        else History.Towns.TownHistory.Founded(world, ctx, newCity); // #827: sem o feito do fundador, a fundação não vai ao log
    }

    /// <summary>AD-176: a causa da fundação é o caminho, não a geometria. O aglomerado que nasceu longe por falta de lote perto só
    /// vira cidade-filha se, pela rota real, quem está nele (os vivos dentro da caixa, os mesmos da concentração) gasta em média ao
    /// menos <see cref="StreetRules.FoundingCommuteHours"/> para chegar ao que a mãe dá — o largo (feira, poço, igreja) ou o
    /// mercado mais perto, o que for mais perto — mais o trabalho, se ele fica fora do aglomerado. Sem a rua de verdade, vale só a
    /// geometria de antes.</summary>
    internal static bool FarByRoad(WorldState world, City mother, OverflowClusterFinder.Cluster cluster, IReadOnlyList<Household>? settled = null)
    {
        if (!world.StreetsOn) return true;
        var markets = Economy.Market.MarketIndex.BuildForTick(world);
        var food = new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId);
        var water = new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.WaterResourceId);
        double total = 0;
        int people = 0;
        // quem está no aglomerado agora (a casa gravada pode ser a de antes); com a #173, quem mora nele, a partir da casa
        var from = settled is not null ? PeopleOf(world, settled) : world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value)
            .Where(n => cluster.Bounds.Contains(n.CurrentLocation)).Select(n => (Npc: n, At: n.CurrentLocation)).ToList();
        foreach (var (npc, at) in from)
        {
            double services = Streets.StreetRoutes.CostOf(world, at, mother.Location).Cost;
            if (markets.NearestSelling(at, food, water) is { } market && !cluster.Bounds.Contains(market.Location))
                services = Math.Min(services, Streets.StreetRoutes.CostOf(world, at, market.Location).Cost);
            double work = npc.Employer is { } e && world.FindWorkplace(e) is { } place && !cluster.Bounds.Contains(place.Location)
                ? Streets.StreetRoutes.CostOf(world, at, place.Location).Cost : 0;
            total += services + work;
            people++;
        }
        return people > 0 && total / people >= world.StreetRules.FoundingCommuteHours;
    }

    /// <summary>Os vivos destas casas, cada um a partir de onde a casa vive.</summary>
    private static List<(LivingWorld.Domain.Population.Npc Npc, CellCoord At)> PeopleOf(WorldState world, IReadOnlyList<Household> homes)
    {
        var people = new List<(LivingWorld.Domain.Population.Npc, CellCoord)>();
        foreach (var home in homes)
        {
            var at = FoundingParty.PlaceOf(world, home);
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } npc) people.Add((npc, at));
        }
        return people;
    }

    private static void ScheduleAdjacentDaughterMerges(WorldState world, TickContext ctx, CityRules rules)
    {
        foreach (var daughter in world.ActiveCities()
                     .Where(city => city.FoundedFromCityId is not null)
                     .OrderBy(city => city.Id.Value))
        {
            if (daughter.MergeScheduledAtTick is not null) continue;
            var mother = world.FindActiveCity(daughter.FoundedFromCityId!.Value);
            if (mother is null || mother.Id == daughter.Id || !AreAdjacent(world, mother, daughter, CityOccupancy.Ring(world)))
                continue;

            ctx.ScheduleEvent(
                ctx.CurrentTick + rules.OrganizationTicks,
                SystemName,
                $"merge|{daughter.Id.Value}|{mother.Id.Value}");
            daughter.MarkMergeScheduled(ctx.CurrentTick);
        }
    }

    private static void HandleMergeEvent(WorldState world, TickContext ctx, string payload)
    {
        var parts = payload.Split('|');
        var daughter = world.FindCity(new CityId(Guid.Parse(parts[1])));
        if (daughter is null || daughter.MergedIntoCityId is not null) return;

        var mother = world.FindActiveCity(new CityId(Guid.Parse(parts[2])));
        if (mother is null || !AreAdjacent(world, mother, daughter, CityOccupancy.Ring(world)))
        {
            daughter.ClearMergeScheduled();
            return;
        }

        var inherited = world.MergeCityInto(daughter, mother);
        long mergedId = ctx.LogEvent(
            WorldEventKind.CityMerged, $"{daughter.Id.Value}|{mother.Id.Value}", sourceSystem: "SpatialSettlementFoundingSystem");
        foreach (int index in inherited)
        {
            var tech = world.Technologies[index];
            ctx.LogEvent(
                WorldEventKind.TechnologyAdopted, $"{mother.Id.Value}|{tech.Culture.Id}|{tech.Vector.Key}",
                sourceSystem: "SpatialSettlementFoundingSystem", causeEventId: mergedId);
        }
    }

    private static bool AreAdjacent(WorldState world, City mother, City daughter, int ring)
    {
        var motherBounds = CityOccupancy.ResolveGrownBounds(
            world, mother, CityPopulationQuery.Population(world, mother.Id)).Bounds;
        var daughterBounds = CityOccupancy.ResolveGrownBounds(
            world, daughter, CityPopulationQuery.Population(world, daughter.Id)).Bounds;
        return OverflowClusterFinder.ChebyshevGap(motherBounds, daughterBounds) <= ring;
    }
}
