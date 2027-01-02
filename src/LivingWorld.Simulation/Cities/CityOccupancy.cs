using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Cities.Layout;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

// SPEC_DEVIATION (dynamic-city-growth): design.md declara este tipo em
// src/LivingWorld.Domain/Cities/ — mas LivingWorld.Domain não referencia LivingWorld.Simulation
// (é o inverso: Simulation -> Domain, ver os .csproj), e WorldState só existe em Simulation.
// Mesmo motivo/precedente já documentado em CityPopulationQuery.cs. Vive aqui, mesmo pacote.

/// <summary>Ocupação real de uma cidade (dynamic-city-growth): responde "esta célula/este
/// footprint está livre?" varrendo <see cref="WorldState.Buildings"/> filtrado por
/// <see cref="Building.City"/> — nenhum grid próprio persistido, mesma filosofia "bounds/posição
/// são sempre derivados" de <see cref="CityBoundsResolver"/>.</summary>
public static class CityOccupancy
{
    private const int LegacyRingRadius = 3;

    /// <summary>Células livres exigidas entre o footprint de um prédio derivado e qualquer outro
    /// (city-building-separation): sem isso as casas se fundem num bloco só.</summary>
    public const int MinGap = 1;

    /// <summary>True quando nenhum prédio já existente na mesma cidade ocupa alguma célula do
    /// footprint candidato (já traduzido para coordenadas absolutas). <paramref name="placingId"/>
    /// é o <see cref="BuildingId"/> do prédio sendo posicionado agora, se houver um —
    /// sem ele, um vizinho ainda sem posição autorada seria contado pelo anel-hash legado em vez
    /// da posição real que <see cref="BuildingPlacementResolver.Resolve"/> escolheria pra ele,
    /// deixando dois prédios "derivados" na mesma cidade livres pra colidir entre si (bug real,
    /// pego pelo teste de não-colisão).</summary>
    public static bool IsFree(
        WorldState world, City city, CityBounds bounds, IReadOnlyList<CellCoord> candidateFootprint, BuildingId? placingId = null)
    {
        // Só sobreposição (regra antiga): quem pergunta aqui é a autoria, que tem precedência sobre folga e água.
        var occupied = Wells.WellGround.With(world, GroundOfCity(world, city, bounds, placingId)).Occupied; // #194: nem sobre um poço
        var policy = PlacementPolicy.None;
        return policy.Allows(candidateFootprint, policy.HaloOf(candidateFootprint), new CellCoord(0, 0), occupied);
    }

    /// <summary>Primeira origem livre dentro de <paramref name="bounds"/>, varrida em ordem
    /// determinística (linha a linha, sem RNG) — mesmo <see cref="Building.Id"/> e mesmo estado
    /// do mundo sempre produzem a mesma origem. <c>null</c> quando os bounds estão totalmente
    /// ocupados.</summary>
    public static CellCoord? FindFreeCellInBounds(
        WorldState world, City city, CityBounds bounds, IReadOnlyList<CellCoord> footprintShape, BuildingId? placingId = null,
        int level = 0)
    {
        var ground = GroundOfCity(world, city, bounds, placingId);
        var occupied = ground.Occupied;
        var network = CityStreets.Of(world, city);
        var guard = GroundGuard.WithMines(level < 2 && network.Count > 0 ? new GroundGuard(network.Set, ground.Passages, null, clearance: level == 0 ? ground.Clearance : null) : null, world);
        // Só lê os marcos do passe (gravados com ocupação que é subconjunto desta): pular origens que já
        // falharam antes não muda o resultado, só evita varrer de novo bounds já cheios.
        int from = 0;
        if (placingId is { } id && Plans.TryGetValue(world, out var byCity) && byCity.TryGetValue(city.Id, out var plan)
            && plan.Bounds == bounds && plan.MapWidth == world.Map.Width && plan.MapHeight == world.Map.Height)
            from = plan.ScanStartFor(ShapeHash(footprintShape, level + PlacementPolicy.StreetLevels), id.Value);
        return ScanForFreeOriginFrom(occupied, bounds, footprintShape, PlacementPolicy.For(world.Map, level), from, out _, guard);
    }

    /// <summary>True somente quando uma varredura do mapa inteiro (não só desta cidade — um
    /// prédio de outra cidade também ocupa a célula pra qualquer um) não encontra nenhuma célula
    /// livre para o footprint informado. Sem contexto de "quem está sendo posicionado" (não há um
    /// prédio específico aqui, é uma pergunta ambiental sobre o mapa) — usa o anel-hash legado
    /// pra vizinhos sem posição autorada, uma aproximação aceitável pra um sinal booleano de
    /// escassez (ao contrário de <see cref="IsFree"/>/<see cref="FindFreeCellInBounds"/>, que
    /// decidem a posição real de um prédio e por isso precisam de precisão).
    /// #251 (custo): a resposta é do mapa inteiro (não da cidade) e só muda quando muda o conjunto de prédios
    /// (<see cref="WorldState.BuildingsStamp"/>), a planta de algum (<see cref="Building.LayoutVersion"/>), as cidades ou a forma
    /// sondada; então vale de um dia para o outro e entre as cidades do mesmo dia. Derivada, fora do hash.</summary>
    public static bool IsLandScarce(WorldState world, City city, IReadOnlyList<CellCoord> footprintShape)
    {
        var known = Scarcity.GetOrCreateValue(world);
        long stamp = world.BuildingsStamp, layout = Building.LayoutVersion;
        if (known.Shape is { } shape && ReferenceEquals(known.Buildings, world.Buildings) && known.Stamp == stamp && known.Layout == layout
            && known.Cities == world.Cities.Count && shape.SequenceEqual(footprintShape))
            return known.Scarce;
        var mapBounds = new CityBounds(new CellCoord(0, 0), world.Map.Width, world.Map.Height);
        var occupied = OccupiedCellsLegacy(world.Buildings, world);
        bool scarce = ScanForFreeOrigin(occupied, mapBounds, footprintShape, PlacementPolicy.For(world.Map, PlacementPolicy.LevelCount - PlacementPolicy.StreetLevels - 1)) is null;
        (known.Shape, known.Buildings, known.Stamp, known.Layout, known.Cities, known.Scarce) = (footprintShape.ToArray(), world.Buildings, stamp, layout, world.Cities.Count, scarce);
        return scarce;
    }

    private sealed class ScarcityMemo
    {
        public CellCoord[]? Shape;
        public IReadOnlyList<Building>? Buildings;
        public long Stamp, Layout;
        public int Cities;
        public bool Scarce;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldState, ScarcityMemo> Scarcity = new();

    // ponytail: varredura O(área dos bounds), sem otimização de grid espacial — bounds de cidade
    // hoje são no máximo ~map/2 de lado (CityBoundsResolver), e IsLandScarce só roda quando a
    // cidade já esgotou seu próprio scan; adicionar índice espacial só se isso aparecer no
    // profiling em mapas grandes de verdade.
    internal static CellCoord? ScanForFreeOrigin(
        HashSet<CellCoord> occupied, CityBounds bounds, IReadOnlyList<CellCoord> footprintShape, PlacementPolicy policy) =>
        ScanForFreeOriginFrom(occupied, bounds, footprintShape, policy, 0, out _);

    /// <summary>Varredura linha a linha a partir do índice <paramref name="startIndex"/> (linha * largura + coluna).
    /// <paramref name="foundIndex"/> é o índice achado, ou a área dos bounds quando nenhuma origem serve.</summary>
    internal static CellCoord? ScanForFreeOriginFrom(
        HashSet<CellCoord> occupied, CityBounds bounds, IReadOnlyList<CellCoord> footprintShape, PlacementPolicy policy,
        int startIndex, out int foundIndex, GroundGuard? guard = null)
    {
        var halo = policy.HaloOf(footprintShape);
        int area = bounds.Width * bounds.Height;
        for (int index = Math.Max(0, startIndex); index < area; index++)
        {
            int x = bounds.Origin.X + index % bounds.Width;
            int y = bounds.Origin.Y + index / bounds.Width;
            bool inside = true;
            for (int i = 0; i < footprintShape.Count && inside; i++)
                inside = bounds.Contains(new CellCoord(footprintShape[i].X + x, footprintShape[i].Y + y));
            var origin = new CellCoord(x, y);
            if (inside && policy.Allows(footprintShape, halo, origin, occupied, guard))
            {
                foundIndex = index;
                return origin;
            }
        }
        foundIndex = area;
        return null;
    }

    /// <summary>Identidade da forma (células) para os marcos de varredura; independe de tipo e orientação.</summary>
    internal static ulong ShapeHash(IReadOnlyList<CellCoord> shape, int level)
    {
        ulong hash = 1469598103934665603UL ^ ((ulong)level * 0x9E3779B97F4A7C15UL);
        foreach (var cell in shape)
        {
            hash = (hash ^ (uint)cell.X) * 1099511628211UL;
            hash = (hash ^ (uint)cell.Y) * 1099511628211UL;
        }
        return hash;
    }

    internal static List<CellCoord> Translate(IReadOnlyList<CellCoord> shape, CellCoord origin) =>
        shape.Select(c => new CellCoord(c.X + origin.X, c.Y + origin.Y)).ToList();

    /// <summary>Uma <see cref="CityBounds"/> por
    /// prédio da cidade — sua posição real (<see cref="Building.Position"/>) quando autorada,
    /// senão re-derivada via <see cref="BuildingPlacementResolver.Resolve"/> (nunca persistida,
    /// mesma convenção de <see cref="Building"/>). É o insumo que <see cref="CityBoundsResolver.Resolve"/>
    /// precisa em <paramref name="populationBounds"/>'s caller pra crescer os bounds pra além do
    /// teto de população — sem isso, o parâmetro `ownedBuildingFootprintBoxes` só era exercitado
    /// por teste unitário, nunca pelo tick/API reais.</summary>
    public static IReadOnlyList<CityBounds> OwnedBuildingFootprintBoxes(WorldState world, City city, CityBounds populationBounds)
    {
        var owned = OwnedBuildingFootprintBoxesWithOwners(world, city, populationBounds);
        // #153: a mesma lista de caixas enquanto a lista com os prédios for a mesma (era refeita uma vez por hora e cidade)
        var plan = Plans.GetOrCreateValue(world).TryGetValue(city.Id, out var known) && ReferenceEquals(known.Boxes, owned) ? known : null;
        if (plan?.BoxesAlone is { } alone && ReferenceEquals(plan.BoxesAloneOf, owned)) return alone;
        var boxes = new CityBounds[owned.Count];
        for (int i = 0; i < boxes.Length; i++) boxes[i] = owned[i].Box;
        if (plan is not null) (plan.BoxesAlone, plan.BoxesAloneOf) = (boxes, plan.Boxes);
        return boxes;
    }

    /// <summary>dynamic-city-growth: mesma coisa que <see cref="OwnedBuildingFootprintBoxes"/>,
    /// mas emparelhada com o <see cref="Building"/> de origem — <see cref="OverflowClusterFinder"/>
    /// precisa do prédio em si (pra marcar/reatribuir), não só do box.</summary>
    public static IReadOnlyList<(Building Building, CityBounds Box)> OwnedBuildingFootprintBoxesWithOwners(
        WorldState world, City city, CityBounds populationBounds)
    {
        // As caixas só dependem dos prédios da cidade e dos bounds por população — exatamente o que o
        // plano memoizado valida. Enquanto o plano não muda, a lista pronta vale.
        // Atalho exato: nenhum prédio criado ou trocado de cidade desde que as caixas foram calculadas para
        // estes mesmos bounds ⇒ o mesmo conjunto de prédios ⇒ o mesmo plano. Evita filtrar e ordenar todos os
        // prédios do mundo a cada chamada (uma por tick e cidade).
        if (Plans.GetOrCreateValue(world).TryGetValue(city.Id, out var known)
            && known.Boxes is { } fast && known.BoxesLayoutVersion == Building.LayoutVersion
            && known.Bounds == populationBounds
            && known.MapWidth == world.Map.Width && known.MapHeight == world.Map.Height)
            return fast;

        long layoutVersion = Building.LayoutVersion;
        var siblings = SiblingsOf(world, city);

        // Caixas anteriores, se o plano continuar o mesmo objeto (só entraram prédios no fim) e todos os
        // prédios do plano tiverem posição autorada: a caixa de cada um depende só da própria posição e
        // forma, então as já calculadas continuam valendo e só os acrescentados no mundo são medidos.
        var previous = Plans.GetOrCreateValue(world).TryGetValue(city.Id, out var before) ? before : null;
        var previousBoxes = previous?.Boxes;
        int previousWorldCount = previous?.BoxesWorldCount ?? 0;
        long previousVersion = previous?.BoxesLayoutVersion ?? -1;

        var plan = PlanFor(world, city, populationBounds, siblings);
        if (plan.Boxes is { } cached)
        {
            plan.BoxesLayoutVersion = layoutVersion;
            plan.BoxesWorldCount = world.Buildings.Count;
            return cached;
        }

        var all = world.Buildings;
        bool incremental = previousBoxes is not null && ReferenceEquals(plan, previous) && !plan.HasDerived
            && previousWorldCount <= all.Count && layoutVersion - previousVersion == all.Count - previousWorldCount;

        var result = incremental ? new List<(Building Building, CityBounds Box)>(previousBoxes!) : new List<(Building Building, CityBounds Box)>();
        for (int index = incremental ? previousWorldCount : 0; index < all.Count; index++)
        {
            var building = all[index];
            if (building.City != city.Id) continue;

            // null = escassez de terra pra este prédio -- excluído da lista de
            // footprints em vez de derrubar a resolução inteira dos outros prédios da cidade.
            CellCoord? position = building.Position
                ?? BuildingPlacementResolver.Resolve(building, city, world, populationBounds)?.Position;
            if (position is null) continue;

            var footprint = BuildingFootprintGenerator.Generate(building);
            if (footprint.Count == 0) continue;

            int minX = int.MaxValue, minY = int.MaxValue, maxX = int.MinValue, maxY = int.MinValue;
            foreach (var footprintCell in footprint)
            {
                int x = footprintCell.Cell.X + position.Value.X, y = footprintCell.Cell.Y + position.Value.Y;
                if (x < minX) minX = x;
                if (x > maxX) maxX = x;
                if (y < minY) minY = y;
                if (y > maxY) maxY = y;
            }

            result.Add((building, new CityBounds(new CellCoord(minX, minY), maxX - minX + 1, maxY - minY + 1)));
        }

        plan.Boxes = result;
        plan.BoxesLayoutVersion = layoutVersion;
        plan.BoxesWorldCount = all.Count;
        return result;
    }

    /// <summary>dynamic-city-growth, T4b: o padrão de duas chamadas que todo call site real de
    /// <see cref="SpatialBoundsResolver.ResolveCity"/> precisa agora — primeiro os bounds
    /// puramente por população (pra dar às buildings ainda sem posição autorada uma área de
    /// busca de célula livre), depois os boxes de <see cref="OwnedBuildingFootprintBoxes"/>
    /// alimentados de volta pra resolução final (potencialmente maior). Um único lugar em vez de
    /// duplicar as duas chamadas nos 6 call sites (mesmo conceito, per tasks.md).</summary>
    public static (CityBounds Bounds, bool IsDerived) ResolveGrownBounds(WorldState world, City city, long population) =>
        ResolveGrownBounds(world, city, population, AbsorbAll(world, city));

    /// <summary>AD-192: o miolo crescido da cidade — o limite pela cadeia a partir do miolo, sem ir até a casa de lote longe. É até onde
    /// vai o passeio à toa (quem passeia anda pela vila, não até a última casa dela).</summary>
    public static CityBounds ResolveCoreBounds(WorldState world, City city, long population) =>
        ResolveGrownBounds(world, city, population, absorbAll: false).Bounds;

    /// <summary>#46: o limite da cidade, contado com o prédio de <paramref name="cells"/>, chega até ele? Fora do limite o prédio não entra no escopo da
    /// cidade: existe no motor e ninguém o vê.</summary>
    internal static bool Holds(WorldState world, City city, long population, IReadOnlyCollection<CellCoord> cells)
    {
        int x = cells.Min(c => c.X), y = cells.Min(c => c.Y);
        var box = new CityBounds(new CellCoord(x, y), cells.Max(c => c.X) - x + 1, cells.Max(c => c.Y) - y + 1);
        var bounds = ResolveGrownBounds(world, city, population, AbsorbAll(world, city), box).Bounds;
        return cells.All(bounds.Contains);
    }

    private static (CityBounds Bounds, bool IsDerived) ResolveGrownBounds(
        WorldState world, City city, long population, bool absorbAll, CityBounds? newcomer = null)
    {
        var (populationBounds, _) = SpatialBoundsResolver.ResolveCity(city, population, world.Map.Width, world.Map.Height);
        var boxes = OwnedBuildingFootprintBoxes(world, city, populationBounds);
        // #1504: a cidade desenhada é dona de todos os seus prédios, mesmo colados na vizinha: barrados por ela, existiam no motor e sumiam da tela
        bool alone = IsOnlyCity(world, city) || (absorbAll && StreetReach(world, city) > 0);
        if (newcomer is { } box) boxes = [.. boxes, box];
        else if (alone) return GrowthAlone(world, city, population, boxes, absorbAll); // sem vizinha que a aperte, a conta guardada (o passeio a pede a cada hora)

        // Post-ship fix (cross-city bounds clamp): each other city's OWN un-clamped growth
        // (population box unioned with ITS OWN overflow boxes only, via OwnGrowthBoundsIgnoringOtherCities
        // below) -- deliberately NOT this same ResolveGrownBounds for the other city, which would
        // recurse into every OTHER other city's ResolveGrownBounds and reintroduce the exact
        // O(2^N) recursive blocker already fixed once in this feature (see the "blocker" doc
        // comment on OccupiedCellsOfCity above). One level of "how far has this neighbor grown
        // from its own buildings" is a cheap, non-recursive, still-correct-enough approximation to
        // stop THIS city's growth at the gap boundary -- it doesn't need to also know whether that
        // neighbor is itself being clamped by a third city.
        List<CityBounds> otherCityBounds = alone ? [] : world.ActiveCities()
            .Where(c => c.Id != city.Id)
            .Select(other => OwnGrowthBoundsIgnoringOtherCities(world, other).Bounds)
            .ToList();

        return SpatialBoundsResolver.ResolveCity(
            city, population, world.Map.Width, world.Map.Height, boxes, Ring(world), otherCityBounds,
            chainReachCells: ChainReach(world, population, city), anchorLoneBuilding: AnchorLone(world, city), absorbAll: absorbAll);
    }

    /// <summary>#173: a folga que ficaria entre a cidade e uma filha fundada em <paramref name="at"/> com os prédios <paramref name="leaving"/>
    /// e <paramref name="people"/> moradores: a conta de <see cref="ResolveGrownBounds(WorldState, City, long)"/> das duas, antes de fundar.</summary>
    internal static int GapAfterLeaving(WorldState world, City mother, CellCoord at, IReadOnlyList<Building> leaving, long people)
    {
        long population = CityPopulationQuery.Population(world, mother.Id), left = Math.Max(0, population - people);
        var ids = leaving.Select(b => b.Id).ToHashSet();
        var boxes = OwnedBuildingFootprintBoxesWithOwners(
            world, mother, SpatialBoundsResolver.ResolveCity(mother, population, world.Map.Width, world.Map.Height).Bounds);
        var going = boxes.Where(p => ids.Contains(p.Building.Id)).Select(p => p.Box).ToList();
        var staying = boxes.Where(p => !ids.Contains(p.Building.Id)).Select(p => p.Box).ToList();
        var daughter = new City(default, at, 0, mother.Id, AggregatePopulationPool.Empty);
        var others = world.ActiveCities().Where(c => c.Id != mother.Id).Select(c => OwnGrowthBoundsIgnoringOtherCities(world, c).Bounds).ToList();

        CityBounds Grown(City city, long count, List<CityBounds> own, List<CityBounds> avoid) => SpatialBoundsResolver.ResolveCity(
            city, count, world.Map.Width, world.Map.Height, own, Ring(world), avoid,
            chainReachCells: ChainReach(world, count), anchorLoneBuilding: AnchorLone(world, city), absorbAll: AbsorbAll(world)).Bounds;
        return OverflowClusterFinder.ChebyshevGap(
            Grown(mother, left, staying, [.. others, Grown(daughter, people, going, [])]),
            Grown(daughter, people, going, [.. others, Grown(mother, left, staying, [])]));
    }

    /// <summary>dynamic-city-growth post-ship fix: one non-recursive level of a city's own growth
    /// (population box ∪ its own overflow boxes), with no cross-city clamp applied -- the building
    /// block <see cref="ResolveGrownBounds"/> uses to approximate a NEIGHBOR's extent without
    /// calling back into the full cross-clamped resolution (which would recurse across every
    /// city).</summary>
    private static (CityBounds Bounds, bool IsDerived) OwnGrowthBoundsIgnoringOtherCities(WorldState world, City city)
    {
        long population = CityPopulationQuery.Population(world, city.Id);
        var (populationBounds, _) = SpatialBoundsResolver.ResolveCity(city, population, world.Map.Width, world.Map.Height);
        var boxes = OwnedBuildingFootprintBoxes(world, city, populationBounds);
        return GrowthAlone(world, city, population, boxes, AbsorbAll(world, city));
    }

    private static bool IsOnlyCity(WorldState world, City city)
    {
        for (int i = 0; i < world.Cities.Count; i++)
            if (world.Cities[i] is { MergedIntoCityId: null } other && other.Id != city.Id) return false;
        return true;
    }

    /// <summary>O limite da cidade sem olhar as outras, guardado enquanto nada de que ele depende muda.</summary>
    private static (CityBounds Bounds, bool IsDerived) GrowthAlone(WorldState world, City city, long population, IReadOnlyList<CityBounds> boxes, bool absorbAll)
    {
        int ring = Ring(world), reach = ChainReach(world, population, city);
        bool anchor = AnchorLone(world, city);
        // #921: a conta só depende disto, e as caixas são a mesma lista enquanto nenhum prédio da cidade muda
        var plan = Plans.GetOrCreateValue(world).TryGetValue(city.Id, out var known) && ReferenceEquals(known.BoxesAlone, boxes) ? known : null;
        var key = (city.Location, population, world.Map.Width, world.Map.Height, ring, reach, anchor, absorbAll);
        if ((absorbAll ? plan?.WholeGrowth : plan?.OwnGrowth) is { } same && ReferenceEquals(same.Boxes, boxes) && same.Key == key) return same.Grown;
        var grown = SpatialBoundsResolver.ResolveCity(
            city, population, world.Map.Width, world.Map.Height, boxes, ring, chainReachCells: reach, anchorLoneBuilding: anchor, absorbAll: absorbAll);
        if (plan is not null && absorbAll) plan.WholeGrowth = new GrowthMemo(boxes, key, grown);
        else if (plan is not null) plan.OwnGrowth = new GrowthMemo(boxes, key, grown);
        return grown;
    }

    /// <summary>AD-192: sem regras de cidade (nenhum aglomerado funda filha), o limite da cidade vai até todo prédio dela (a casa de
    /// lote longe continua da cidade e no escopo dela).
    /// #1371: onde há lugar escondido (<c>Extraordinary.Study.Hidden</c>) o limite também vai até todo prédio: a rua e a escola ficam longe da vila de propósito, e o que
    /// fica fora do limite não entra em cena nem para quem está na porta.</summary>
    private static bool AbsorbAll(WorldState world) =>
        world.StreetRules.CityHoldsItsBuildings && (!world.CityRules.Enabled || Extraordinary.Study.StudyVeil.Any(world));

    /// <summary>#1369: a cidade desenhada também: o bairro do outro lado do rio é dela.</summary>
    private static bool AbsorbAll(WorldState world, City city) => AbsorbAll(world) || StreetReach(world, city) > 0;

    /// <summary>#1369: até onde vai a rua desenhada da cidade, se passa do alcance do limite; 0 = a cidade cresce sozinha.</summary>
    private static int StreetReach(WorldState world, City city)
    {
        if (world.CityRules.EffectiveLayout() is not { Enabled: true, ChainedBoundsReachCells: > 0 and var chain }) return 0;
        foreach (var settlement in world.Map.Settlements)
            if (settlement.StreetReach > chain && settlement.Cell == city.Location) return settlement.StreetReach;
        return 0;
    }

    /// <summary>AD-192 (08d 165): com o traçado ligado, a cidade-filha (a nova) sem prédio perto do miolo encadeia o limite a partir do
    /// mais perto. A mãe não: o prédio dela longe do miolo é aglomerado à parte, que pode fundar outra filha.</summary>
    private static bool AnchorLone(WorldState world, City city) =>
        ChainReach(world) > 0 && world.StreetRules.AnchorLoneHouse && city.FoundedFromCityId is not null;

    /// <summary>Posição de um prédio sem posição autorada, para fins só de cálculo de ocupação —
    /// mesma fórmula de anel/hash que existia sozinha em
    /// <c>BuildingPlacementResolver.DerivedPosition</c> antes desta feature. Único fallback
    /// disponível quando não há um <paramref name="placingId"/> de contexto (<see
    /// cref="IsLandScarce"/>) — sem isso, "onde esse vizinho estaria" ficaria indefinido.</summary>
    internal static CellCoord LegacyRingFallback(BuildingId id, CellCoord cityLocation)
    {
        ulong h = StableHash.Mix(id.Value);
        double turns = h % 3600 / 3600.0;
        int dx = (int)Math.Round(DeterministicMath.CosTurns(turns) * LegacyRingRadius);
        int dy = (int)Math.Round(DeterministicMath.SinTurns(turns) * LegacyRingRadius);
        return new CellCoord(cityLocation.X + dx, cityLocation.Y + dy);
    }

    /// <summary>Ocupação de uma única cidade, coerente com a decisão real de posicionamento:
    /// cada vizinho sem posição autorada é resolvido na mesma ordem causal que <see
    /// cref="BuildingPlacementResolver.Resolve"/> usaria (livre nos bounds, senão anel de
    /// overflow) — nunca o anel-hash legado sozinho, que ignoraria a busca por célula livre e
    /// deixaria dois prédios derivados colidirem.
    ///
    /// dynamic-city-growth, fix (blocker): antes, cada vizinho era resolvido chamando de volta
    /// <see cref="BuildingPlacementResolver.Resolve"/>, que por sua vez chamava este método outra
    /// vez pra CADA vizinho menor -- T(k) = soma de T(1..k-1), ou seja 2^(k-1) resoluções sem
    /// nenhuma memoização (187s medidos com 6 prédios). Agora é um único passe ascendente por
    /// <see cref="BuildingId"/>: o conjunto <c>occupied</c> é construído incrementalmente, e cada
    /// vizinho sem posição autorada é resolvido direto contra ele (nunca reentrando em
    /// <see cref="BuildingPlacementResolver.Resolve"/> nem em <see cref="IsFree"/>/<see
    /// cref="FindFreeCellInBounds"/>) -- por isso a ordem ascendente é obrigatória: ao chegar no
    /// prédio k, <c>occupied</c> já contém exatamente as células dos prédios com id menor, a
    /// mesma causalidade que a versão recursiva original pretendia.
    ///
    /// O filtro por <paramref name="placingId"/> é preservado exatamente como antes: exclui o
    /// próprio prédio sendo posicionado (evitaria recursão infinita nele mesmo, comum quando o
    /// prédio já está em <c>world.Buildings</c>, ex. <c>CityProjector</c> iterando a própria
    /// lista) e ignora prédios "futuros" sem posição autorada (id maior, que não existiam ainda
    /// quando <paramref name="placingId"/> foi posicionado). Sem <paramref name="placingId"/>
    /// (chamada fora de uma resolução em curso), cai no anel-hash legado pra todos.
    ///
    /// <c>internal</c> (era <c>private</c>) só pra <see cref="OverflowPlacer.ResolveOverflowPosition"/>
    /// poder computar o conjunto ocupado uma única vez em vez de reconstruí-lo por candidato de
    /// anel (a outra metade do mesmo bug).</summary>
    internal static HashSet<CellCoord> OccupiedCellsOfCity(WorldState world, City city, CityBounds bounds, BuildingId? placingId) =>
        GroundOfCity(world, city, bounds, placingId).Occupied;

    /// <summary>AD-173: o chão inteiro (plantas, passagens de porta, quintais) na mesma ordem causal de
    /// <see cref="OccupiedCellsOfCity"/>.</summary>
    internal static CityGround GroundOfCity(WorldState world, City city, CityBounds bounds, BuildingId? placingId)
    {
        var siblings = SiblingsOf(world, city);
        var network = CityStreets.Of(world, city);
        var layout = world.CityRules.EffectiveLayout();

        if (placingId is not { } selfId)
        {
            // Sem prédio em posicionamento: anel-hash legado para todos os que não têm posição autorada.
            var legacy = new CityGround { Wells = [.. Wells.WellGround.CellsOf(world)] };
            foreach (var building in siblings)
                legacy.Add(BuildingFootprintGenerator.Generate(building), building.Position ?? LegacyRingFallback(building.Id, city.Location),
                    building.CroftCells ?? 0, network, world.Map, layout);
            return legacy;
        }

        // A posição derivada de um prédio depende só dos de Id menor (passe ascendente) e dos bounds,
        // nunca de qual prédio está sendo posicionado agora — então o passe é memoizado por cidade e
        // só estendido quando entram prédios novos no fim. O chão devolvido é montado a partir das
        // posições já derivadas, sem repetir busca de lote / célula livre / anel de overflow por vizinho.
        var plan = PlanFor(world, city, bounds, siblings);

        // Nenhum vizinho excluído (o prédio ainda não está na lista e não há "futuro" sem posição):
        // o chão é exatamente o do plano. Devolvido sem cópia — todo chamador só lê, e usa
        // antes de qualquer nova chamada que possa estender o plano.
        bool anyExcluded = false;
        foreach (var building in siblings)
        {
            if (building.Id.Value == selfId.Value || (building.Position is null && building.Id.Value > selfId.Value))
            {
                anyExcluded = true;
                break;
            }
        }

        if (!anyExcluded)
            return plan.Ground;

        var ground = new CityGround { Wells = plan.Ground.Wells };
        for (int i = 0; i < siblings.Length; i++)
        {
            var building = siblings[i];
            if (building.Id.Value == selfId.Value) continue; // nunca o próprio prédio sendo posicionado
            if (building.Position is null && building.Id.Value > selfId.Value) continue; // "futuro" sem posição autorada

            // Escassez de terra pra este vizinho: não entra no conjunto (nunca um crash).
            if ((building.Position ?? plan.Derived[i]) is not { } position) continue;
            ground.Add(BuildingFootprintGenerator.Generate(building), position, building.CroftCells ?? plan.DerivedCroft[i], network, world.Map, layout);
        }
        return ground;
    }

    /// <summary>AD-173: até onde (células da caixa por população) o limite crescido encadeia a absorção; 0 = não encadeia.
    /// Ver <see cref="CityLayoutRules.ChainedBoundsReachCells"/>.</summary>
    internal static int ChainReach(WorldState world, long population = 0, City? city = null)
    {
        if (world.CityRules.EffectiveLayout() is not { Enabled: true } layout) return 0;
        int chain = Math.Max(0, layout.ChainedBoundsReachCells);
        if (city is not null) chain = Math.Max(chain, StreetReach(world, city)); // #1369: a cidade desenhada vai até onde a rua dela vai
        // #214: com os prédios em metros, a vila de lotes de verdade se estende pela raiz da população a partir do miolo
        if (chain > 0 && layout.Sizes is { } sizes)
            chain = Math.Max(chain, (int)Math.Ceiling(sizes.ChainCellsPerSqrtPerson * Math.Sqrt(Math.Max(0, population))));
        return chain;
    }

    /// <summary>#214: a folga em volta do limite da cidade (<see cref="CityRules.AbsorptionRingCells"/>); com os prédios em metros, ao menos
    /// a rua mais os quintais (<see cref="BuildingSizeRules.CityRingCells"/>).</summary>
    internal static int Ring(WorldState world) =>
        world.CityRules.EffectiveLayout().Sizes is { } sizes ? Math.Max(world.CityRules.AbsorptionRingCells, sizes.CityRingCells) : world.CityRules.AbsorptionRingCells;

    /// <summary>Alcance da porta até a rua: o maior quintal da frente mais a própria célula de rua.</summary>
    internal static int Reach(WorldState world) => world.CityRules.EffectiveLayout().MaxFrontYardCells() + 1;

    /// <summary>Casa (abriga família, sem ser local de trabalho) ou não: decide o lote que o motor escolhe quando não há
    /// família conhecida.</summary>
    internal static bool IsDwelling(WorldState world, int buildingTypeId) =>
        buildingTypeId == LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId
        || (world.CityCatalog.BuildingRecipes.TryGetValue(buildingTypeId, out var recipe) && recipe.HousingCapacityProvided > 0 && recipe.Workplace is null);

    internal static LotProfile DerivedProfile(WorldState world, int buildingTypeId) =>
        IsDwelling(world, buildingTypeId) ? LotProfile.UnknownHousehold : LotProfile.Workshop;

    /// <summary>A colocação de um prédio novo (AD-173): do degrau <paramref name="firstLevel"/> ao <paramref name="lastLevel"/>,
    /// contra o chão de quem tem Id menor (e os autorados). Devolve a origem e o quintal escolhido.</summary>
    internal static (CellCoord Origin, int Croft, int Orientation)? FindPlacement(
        WorldState world, City city, CityBounds bounds, BuildingId id, int buildingTypeId, int orientation, LotProfile profile,
        int firstLevel, int lastLevel, bool chooseOrientation = false, BuildingShape? shape = null, long seedingPopulation = 0)
    {
        var ground = GroundOfCity(world, city, bounds, id);
        PlacementPlan? plan = null;
        if (Plans.TryGetValue(world, out var byCity) && byCity.TryGetValue(city.Id, out var cached)
            && cached.Bounds == bounds && cached.MapWidth == world.Map.Width && cached.MapHeight == world.Map.Height)
            plan = cached;
        return PlaceAcrossLevels(world, city, bounds, ground, plan, id, buildingTypeId, orientation, profile, firstLevel, lastLevel,
            writeScanMarks: false, chooseOrientation, shape, seedingPopulation);
    }

    /// <summary>AD-184: até <paramref name="max"/> lotes de rua possíveis no degrau <paramref name="level"/>, do mais perto do largo
    /// para fora (a mesma ordem de <see cref="FindPlacement"/>), para quem constrói escolher entre eles pelo que pesa para ela
    /// (água, mercado, trabalho, foro). Só lê o chão: não marca o passe, então a busca de sempre não muda.
    /// <paramref name="barren"/> guarda, de uma família para a seguinte, as plantas para as quais não há lote nenhum: a cidade cheia responde a todas as que se apertam nela com
    /// uma varredura só (#691). Quem chama o esvazia quando o chão muda.</summary>
    internal static List<(CellCoord Origin, int Croft, int Orientation)> CandidateLots(
        WorldState world, City city, CityBounds bounds, BuildingId id, int buildingTypeId, int orientation, LotProfile profile,
        int level, int max, IReadOnlyList<CellCoord>? anchors = null, BuildingShape? shape = null, HashSet<(CityId City, ulong Plan)>? barren = null)
    {
        var found = new List<(CellCoord Origin, int Croft, int Orientation)>();
        var network = CityStreets.Of(world, city);
        if (network.Count == 0 || level >= PlacementPolicy.StreetLevels) return found;
        var options = OptionsOf(id, buildingTypeId, orientation, choose: true, shape);
        var layout = world.CityRules.EffectiveLayout();
        var plan = (city.Id, LotPlanner.Key(options, layout, profile, level));
        if (barren?.Contains(plan) == true) return found;
        var ground = Barred(world, city, network, GroundOfCity(world, city, bounds, id));
        // um candidato por trecho da rede, espalhados do largo para fora (o primeiro é o lote de sempre)
        int perStreet = (layout.MaxFrontYardCells() + 1) * options.Length;
        int total = network.Count * perStreet;
        int stride = Math.Max(1, network.Count / Math.Max(1, max)) * perStreet;
        int ring = Ring(world); // a borda que a cidade absorve ao crescer (não vira aglomerado à parte)
        bool founds = world.CityRules.Enabled; // só onde aglomerado de fora funda cidade-filha
        void Sample(int[]? order, int limit)
        {
            for (int start = 0, taken = 0; start < total && taken < limit;)
            {
                if (LotPlanner.Find(ground, network, world.Map, layout, options, profile, level, start, out int at, order) is not { } lot) break;
                // só dentro da cidade de agora (e da borda que ela absorve): lote além vira aglomerado e funda cidade-filha
                if (founds && !NearBounds(bounds, lot.Origin, ring)) { start = Math.Max(at + 1, start + (order is null ? stride : perStreet)); continue; }
                if (!found.Exists(l => Math.Max(Math.Abs(l.Origin.X - lot.Origin.X), Math.Abs(l.Origin.Y - lot.Origin.Y)) < 3)) { found.Add(lot); taken++; }
                start = Math.Max(at + 1, start + (order is null ? stride : perStreet));
            }
        }
        if (LotPlanner.Find(ground, network, world.Map, layout, options, profile, level, 0, out _) is null)
        {
            barren?.Add(plan);
            return found; // nenhum candidato da rede inteira serve: procurar de novo a partir de cada lugar que pesa daria o mesmo
        }
        Sample(null, max);
        // perto de cada lugar que pesa para quem constrói (o trabalho, a fonte): os lotes de rua mais perto dele primeiro
        foreach (var anchor in anchors ?? [])
        {
            var near = Enumerable.Range(0, network.Count)
                .OrderBy(i => Math.Max(Math.Abs(network.Cells[i].X - anchor.X), Math.Abs(network.Cells[i].Y - anchor.Y))).ThenBy(i => i).ToArray();
            Sample(near, Math.Max(1, max / 2));
        }
        return found;
    }

    /// <summary>AD-192 (08d 166, 182): o chão de quem grava a posição de um prédio novo, com o que ele não pode cobrir: o caminho
    /// pisado (trilha ou mais, passagem de todos) e o chão de outra cidade (o limite dela; a rua do traçado que cai ali fica cortada).
    /// O mesmo chão de sempre sem as chaves ou sem nada a barrar.</summary>
    internal static CityGround Barred(WorldState world, City city, StreetNetwork network, CityGround ground, long seedingPopulation = 0, bool dwelling = false)
    {
        _ = network;
        ground = Wells.WellGround.With(world, ground); // #194: ninguém constrói sobre um poço
        var rules = world.StreetRules;
        var trodden = rules.LotsAvoidTrodden && world.StreetsOn ? world.Ground : null;
        List<CityBounds>? boxes = null;
        if (rules.CutAtNeighbourCity)
            foreach (var other in world.ActiveCities())
                if (other.Id != city.Id) (boxes ??= []).Add(OwnGrowthBoundsIgnoringOtherCities(world, other).Bounds);
        // AD-192: com cidade-filha possível, o lote novo fica onde o limite da cidade o alcança (a até o anel do limite de agora e a
        // até a cadeia do miolo); além disso nasceria aglomerado à parte, fora da cidade e do escopo dela
        CityBounds? reach = null;
        if (rules.CityHoldsItsBuildings && world.CityRules.Enabled && ChainReach(world) > 0)
        {
            // #251 (AD-368): na semeadura a gente ainda não está no mundo; o alcance é o da população que está nascendo
            long population = Math.Max(Queries.CityPopulationQuery.Population(world, city.Id), seedingPopulation);
            var grown = ResolveGrownBounds(world, city, population).Bounds;
            var core = SpatialBoundsResolver.ResolveCity(city, population, world.Map.Width, world.Map.Height).Bounds;
            int ring = Ring(world), chain = ChainReach(world, population);
            int x0 = Math.Max(grown.Origin.X - ring, core.Origin.X - chain), y0 = Math.Max(grown.Origin.Y - ring, core.Origin.Y - chain);
            int x1 = Math.Min(grown.Origin.X + grown.Width + ring, core.Origin.X + core.Width + chain);
            int y1 = Math.Min(grown.Origin.Y + grown.Height + ring, core.Origin.Y + core.Height + chain);
            reach = new CityBounds(new CellCoord(x0, y0), Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }
        var mines = world.Mines; // #308: o poço e o monte de rejeito
        Func<CellCoord, bool>? across = world.StreetsOn && rules.Crossing is not null // #184: ninguém ergue casa aonde não se chega a pé
            ? cell => !Streets.StreetRoutes.Reachable(world, city.Location, cell) : null;
        if (dwelling && HiddenOf(world) is { } secret) // #1371
        {
            var before = across;
            across = cell => Secret(secret, cell) || before?.Invoke(cell) == true;
        }
        return trodden is null && boxes is null && reach is null && mines is null && across is null
            ? ground : ground.WithBar(new LotBar(trodden, boxes?.ToArray() ?? [], reach, mines, across));
    }

    /// <summary>#1371: o chão que o estudo do poder esconde: a cidade não ergue casa sua em cima do que ela nem sabe que existe.</summary>
    internal static IReadOnlyList<LivingWorld.Domain.Extraordinary.StudyHidden>? HiddenOf(WorldState world) => world.Extraordinary is { Enabled: true, Study.Hidden: { Count: > 0 } hidden } ? hidden : null;

    internal static bool Secret(IReadOnlyList<LivingWorld.Domain.Extraordinary.StudyHidden> hidden, CellCoord cell)
    {
        for (int i = 0; i < hidden.Count; i++)
            if (hidden[i].Has(cell)) return true;
        return false;
    }

    private static bool NearBounds(CityBounds bounds, CellCoord cell, int ring) =>
        cell.X >= bounds.Origin.X - ring && cell.Y >= bounds.Origin.Y - ring
        && cell.X < bounds.Origin.X + bounds.Width + ring && cell.Y < bounds.Origin.Y + bounds.Height + ring;

    /// <summary>As plantas que quem constrói pode escolher: a da identidade primeiro, depois as outras três rotações em
    /// ordem; só a da identidade quando a orientação não será gravada (prédio derivado).</summary>
    private static LotPlanner.Option[] OptionsOf(BuildingId id, int buildingTypeId, int orientation, bool choose, BuildingShape? shape = null)
    {
        if (!choose) return [new LotPlanner.Option(orientation, BuildingFootprintGenerator.Generate(id, buildingTypeId, orientation, shape))];
        var options = new LotPlanner.Option[4];
        for (int r = 0; r < 4; r++)
        {
            int o = (orientation + r * 90) % 360;
            options[r] = new LotPlanner.Option(o, BuildingFootprintGenerator.Generate(id, buildingTypeId, o, shape));
        }
        return options;
    }

    private static (CellCoord Origin, int Croft, int Orientation)? FindLot(
        WorldState world, CityGround ground, PlacementPlan? plan, StreetNetwork network, CityLayoutRules layout,
        LotPlanner.Option[] options, LotProfile profile, BuildingId id, int level, out int depth)
    {
        // De frente para a rua, ou mais perto do largo com um caminho a pé curto até ela: fica o mais perto do largo
        // (empate: o de frente para a rua). A distância é Chebyshev da origem do lote ao ponto de fundação.
        ulong key = LotPlanner.Key(options, layout, profile, level);
        // #525: a busca de quem grava a posição tem marcos à parte. O que barra o lote muda, o chão só cresce: o marco para no primeiro
        // candidato que só foi barrado (ver LotPlanner.Find), e as famílias seguintes não varrem de novo o que já está tomado.
        if (ground.Bar is not null) key = (key ^ 0x6A09E667F3BCC909UL) * 1099511628211UL;
        int start = plan?.LotStartFor(key, id.Value) ?? 0;
        var lot = LotPlanner.Find(ground, network, world.Map, layout, options, profile, level, start, out _, out int firm);
        plan?.MarkLot(key, id.Value, firm);
        ulong pathKey = key * 0x9E3779B97F4A7C15UL + 1;
        int pathStart = plan?.LotStartFor(pathKey, id.Value) ?? 0;
        var viaPath = LotPlanner.FindViaPath(ground, network, world.Map, layout, options, profile, level, pathStart, Distance(lot), out _, out int pathFirm);
        plan?.MarkLot(pathKey, id.Value, pathFirm);
        int Distance((CellCoord Origin, int Croft, int Orientation)? l) =>
            l is { } v ? Math.Max(Math.Abs(v.Origin.X - network.Center.X), Math.Abs(v.Origin.Y - network.Center.Y)) : int.MaxValue;
        if (Distance(viaPath) < Distance(lot)) lot = viaPath;
        depth = Distance(lot);
        return lot;
    }

    private static (CellCoord Origin, int Croft, int Orientation)? PlaceAcrossLevels(
        WorldState world, City city, CityBounds bounds, CityGround ground, PlacementPlan? plan, BuildingId id, int buildingTypeId,
        int orientation, LotProfile profile, int firstLevel, int lastLevel, bool writeScanMarks, bool chooseOrientation = false, BuildingShape? declared = null,
        long seedingPopulation = 0)
    {
        var lotPlan = plan;
        var options = OptionsOf(id, buildingTypeId, orientation, chooseOrientation, declared);
        var footprint = options[0].Footprint;
        var layout = world.CityRules.EffectiveLayout();
        var network = CityStreets.Of(world, city);
        if (chooseOrientation)
        {
            // AD-192: quem grava a posição não cobre caminho pisado nem chão de outra cidade; nos degraus sem rua essa busca não marca o
            // passe (os marcos valem só para o chão que só cresce, o das posições derivadas); nos de rua tem marcos próprios (#525)
            var barred = Barred(world, city, network, ground, seedingPopulation, buildingTypeId == LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId);
            if (!ReferenceEquals(barred, ground)) { ground = barred; plan = null; }
        }
        List<CellCoord>? shape = null;
        CellCoord? doorstep = null;
        CellCoord[]? rows = null;
        for (int level = Math.Max(0, firstLevel); level <= Math.Min(lastLevel, PlacementPolicy.LevelCount - 1); level++)
        {
            if (level < PlacementPolicy.StreetLevels)
            {
                if (network.Count == 0) continue;
                var lot = FindLot(world, ground, lotPlan, network, layout, options, profile, id, level, out int depth);
                // O quintal é escolha, não exigência: a família só se afasta CroftDetourCells células a mais do largo por ele.
                if (lot is { Croft: > 0 } && level == 0 && lastLevel >= 1
                    && FindLot(world, ground, lotPlan, network, layout, options, profile, id, 1, out int bareDepth) is { } bare
                    && bareDepth + layout.CroftDetourCells < depth)
                    return bare;
                if (lot is not null) return lot;
                continue;
            }

            shape ??= footprint.Select(c => c.Cell).ToList();
            if (doorstep is null && network.Count > 0)
            {
                var (door, facing) = LotGeometry.DoorOf(footprint);
                doorstep = new CellCoord(door.X + facing.X, door.Y + facing.Y);
                rows = LotGeometry.RowStrips([.. shape], [.. shape], facing, layout.EffectiveRowGap());
            }
            int loose = level - PlacementPolicy.StreetLevels;
            var policy = PlacementPolicy.For(world.Map, loose);
            var guard = loose < 2 && network.Count > 0 ? new GroundGuard(network.Set, ground.Passages, doorstep, world.Map.Width, world.Map.Height,
                    clearance: loose == 0 ? ground.Clearance : null, rows: loose == 0 ? rows : null) // #659: o vão entre fileiras só no degrau com folga
                : doorstep is { } step && world.StreetsOn ? GroundGuard.DoorOnMap(step, world.Map.Width, world.Map.Height) : null;
            guard = GroundGuard.WithMines(guard, world, buildingTypeId == LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId);
            ulong shapeHash = ShapeHash(shape, level);
            var position = ScanForFreeOriginFrom(
                ground.Occupied, bounds, shape, policy, plan?.ScanStartFor(shapeHash, id.Value) ?? 0, out int scanIndex, guard);
            if (writeScanMarks) plan?.MarkScan(shapeHash, id.Value, scanIndex);
            if (position is null)
            {
                var shapeKey = (buildingTypeId, orientation, level);
                position = OverflowPlacer.ResolveOverflowPositionGiven(
                    ground.Occupied, bounds, id, shape, world.Map.Width, world.Map.Height,
                    plan?.StartRadiusFor(shapeKey, id.Value) ?? 1, out int foundRadius, policy, guard);
                plan?.Mark(shapeKey, id.Value, foundRadius);
            }
            if (position is { } p) return (p, 0, orientation);
        }
        return null;
    }

    /// <summary>#921: o limite de uma cidade vizinha (<see cref="OwnGrowthBoundsIgnoringOtherCities"/>) e de que ele saiu.</summary>
    private sealed record GrowthMemo(
        IReadOnlyList<CityBounds> Boxes, (CellCoord At, long Population, int MapWidth, int MapHeight, int Ring, int Reach, bool Anchor, bool AbsorbAll) Key,
        (CityBounds Bounds, bool IsDerived) Grown);

    private sealed class PlacementPlan
    {
        public GrowthMemo? OwnGrowth, WholeGrowth; // só o miolo; até todo prédio dela (AbsorbAll)
        public CityBounds Bounds;
        public int MapWidth, MapHeight;
        public long[] Ids = [];
        public CellCoord?[] Derived = [];
        /// <summary>Quintal escolhido por cada prédio derivado (AD-173); 0 para os autorados (vale o deles).</summary>
        public int[] DerivedCroft = [];
        public CityGround Ground = new();
        public HashSet<CellCoord> Occupied => Ground.Occupied;
        /// <summary>Caixas de footprint dos prédios da cidade para estes bounds; descartadas quando o plano muda.</summary>
        public List<(Building Building, CityBounds Box)>? Boxes;

        /// <summary>#153: só as caixas de <see cref="BoxesAloneOf"/>, na mesma ordem.</summary>
        public CityBounds[]? BoxesAlone;
        public List<(Building Building, CityBounds Box)>? BoxesAloneOf;
        /// <summary><see cref="Building.LayoutVersion"/> em que <see cref="Boxes"/> foi calculado.</summary>
        public long BoxesLayoutVersion;
        /// <summary>Quantos prédios o mundo tinha quando <see cref="Boxes"/> foi calculado.</summary>
        public int BoxesWorldCount;
        /// <summary>Algum prédio do plano não tinha posição autorada (a posição vem da busca, não do dado).</summary>
        public bool HasDerived;
        /// <summary>Por forma de prédio (tipo, orientação): marcos (id do passo, raio) — no passo desse id
        /// todo anel de raio menor já estava inteiramente ocupado para a forma. A ocupação só cresce ao
        /// longo do passe, então o marco continua valendo para qualquer resolução de id maior ou igual
        /// (cuja ocupação é superconjunto da do passo). Raios crescem junto com os ids.</summary>
        public readonly Dictionary<(int Type, int Orientation, int Level), List<(long Id, int Radius)>> OverflowMarks = new();

        /// <summary>Por forma: marcos (id do passo, índice de varredura) — todo índice menor já falhou para a forma
        /// naquele passo, e a ocupação só cresce ao longo do passe, então continua falhando para ids maiores.
        /// Índice == área dos bounds significa varredura esgotada (cai direto no overflow).</summary>
        private readonly Dictionary<ulong, List<(long Id, int Index)>> _scanMarks = new();

        /// <summary>AD-173: marcos da busca de lote na rua, mesma lógica dos de varredura (o chão só cresce no passe), por
        /// planta, termos do lote e degrau. Não dependem dos bounds.</summary>
        private readonly Dictionary<ulong, List<(long Id, int Index)>> _lotMarks = new();

        public int LotStartFor(ulong key, long id)
        {
            if (!_lotMarks.TryGetValue(key, out var marks)) return 0;
            for (int i = marks.Count - 1; i >= 0; i--)
                if (marks[i].Id <= id) return marks[i].Index;
            return 0;
        }

        public void MarkLot(ulong key, long id, int index)
        {
            if (!_lotMarks.TryGetValue(key, out var marks))
                _lotMarks[key] = marks = new();
            if (marks.Count > 0 && index <= marks[^1].Index) return;
            if (marks.Count > 0 && marks[^1].Id == id) marks[^1] = (id, index); // o mesmo passo: vale o marco mais fundo
            else marks.Add((id, index));
        }

        public int ScanStartFor(ulong shape, long id)
        {
            if (!_scanMarks.TryGetValue(shape, out var marks)) return 0;
            for (int i = marks.Count - 1; i >= 0; i--)
                if (marks[i].Id <= id) return marks[i].Index;
            return 0;
        }

        public void MarkScan(ulong shape, long id, int index)
        {
            if (!_scanMarks.TryGetValue(shape, out var marks))
                _scanMarks[shape] = marks = new();
            if (marks.Count == 0 || index > marks[^1].Index)
                marks.Add((id, index));
        }

        /// <summary>Bounds novos: os marcos de varredura (índices dos bounds antigos) caem, mas os de anel
        /// sobrevivem encolhidos. Um anel de raio r' em torno dos bounds novos fica a no máximo r' + E de
        /// distância dos bounds antigos (E = quanto os novos passam dos antigos em algum lado), então todo
        /// anel de raio menor que (r − E) continua inteiramente ocupado.</summary>
        public void ShiftMarksToBounds(CityBounds oldBounds, CityBounds newBounds)
        {
            _scanMarks.Clear();
            int exceed = Math.Max(0, Math.Max(
                Math.Max(oldBounds.Origin.X - newBounds.Origin.X, oldBounds.Origin.Y - newBounds.Origin.Y),
                Math.Max(
                    newBounds.Origin.X + newBounds.Width - (oldBounds.Origin.X + oldBounds.Width),
                    newBounds.Origin.Y + newBounds.Height - (oldBounds.Origin.Y + oldBounds.Height))));
            foreach (var key in OverflowMarks.Keys.ToList())
            {
                var shifted = new List<(long Id, int Radius)>();
                foreach (var (id, radius) in OverflowMarks[key])
                {
                    int next = Math.Max(1, radius - exceed);
                    if (shifted.Count == 0 || next > shifted[^1].Radius) shifted.Add((id, next));
                }
                OverflowMarks[key] = shifted;
            }
        }

        public int StartRadiusFor((int Type, int Orientation, int Level) shapeKey, long id)
        {
            if (!OverflowMarks.TryGetValue(shapeKey, out var marks)) return 1;
            for (int i = marks.Count - 1; i >= 0; i--)
                if (marks[i].Id <= id) return marks[i].Radius;
            return 1;
        }

        public void Mark((int Type, int Orientation, int Level) shapeKey, long id, int radius)
        {
            if (!OverflowMarks.TryGetValue(shapeKey, out var marks))
                OverflowMarks[shapeKey] = marks = new();
            if (marks.Count == 0 || radius > marks[^1].Radius)
                marks.Add((id, radius));
        }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        WorldState, Dictionary<CityId, PlacementPlan>> Plans = new();

    /// <summary>#1461: o chão ganhou células livres sem mudar prédio (um túmulo que se perdeu): os marcos da varredura não valem mais.</summary>
    internal static void ForgetPlans(WorldState world) => Plans.Remove(world);

    private sealed class SiblingCache
    {
        public Building[] Siblings = [];
        public int WorldCount;
        public long LayoutVersion = -1;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<
        WorldState, Dictionary<CityId, SiblingCache>> SiblingCaches = new();

    /// <summary>Prédios da cidade ordenados por Id. Os prédios só são acrescentados ao mundo, e qualquer
    /// troca de cidade ou prédio de outro mundo move <see cref="Building.LayoutVersion"/> além do número
    /// de acréscimos; então, quando a versão andou exatamente o que a lista cresceu e os novos têm Id
    /// maior que o último, basta anexar os novos da cidade. Qualquer outro caso refaz a ordenação.</summary>
    private static Building[] SiblingsOf(WorldState world, City city)
    {
        var byCity = SiblingCaches.GetOrCreateValue(world);
        if (!byCity.TryGetValue(city.Id, out var cache))
            byCity[city.Id] = cache = new SiblingCache();

        var all = world.Buildings;
        long version = Building.LayoutVersion;
        if (cache.LayoutVersion == version && cache.WorldCount == all.Count)
            return cache.Siblings;

        int added = all.Count - cache.WorldCount;
        if (cache.LayoutVersion >= 0 && added > 0 && version - cache.LayoutVersion == added)
        {
            long lastId = cache.Siblings.Length == 0 ? long.MinValue : cache.Siblings[^1].Id.Value;
            var extra = new List<Building>();
            bool ordered = true;
            for (int i = cache.WorldCount; i < all.Count; i++)
            {
                var building = all[i];
                if (building.City != city.Id) continue;
                if (building.Id.Value <= lastId) { ordered = false; break; }
                lastId = building.Id.Value;
                extra.Add(building);
            }

            if (ordered)
            {
                var merged = new Building[cache.Siblings.Length + extra.Count];
                cache.Siblings.CopyTo(merged, 0);
                extra.CopyTo(merged, cache.Siblings.Length);
                cache.Siblings = merged;
                cache.WorldCount = all.Count;
                cache.LayoutVersion = version;
                return merged;
            }
        }

        cache.Siblings = all.Where(b => b.City == city.Id).OrderBy(b => b.Id.Value).ToArray();
        cache.WorldCount = all.Count;
        cache.LayoutVersion = version;
        return cache.Siblings;
    }

    /// <summary>Passe ascendente por Id sobre os prédios da cidade: cada prédio sem posição autorada
    /// ocupa a primeira célula livre dos bounds, senão a do anel de overflow, contra o que os de Id
    /// menor já ocupam. Reaproveita o passe anterior quando só entraram prédios no fim da lista.</summary>
    private static PlacementPlan PlanFor(WorldState world, City city, CityBounds bounds, Building[] siblings)
    {
        var byCity = Plans.GetOrCreateValue(world);
        byCity.TryGetValue(city.Id, out var plan);

        int reusable = 0;
        // Com todos os prédios do plano autorados, a ocupação não depende dos bounds (só as posições
        // derivadas dependem): o plano é reaproveitado sob bounds novos, só descartando os marcos de anel,
        // que valem para uns bounds específicos. Sem isso, alternar entre os bounds por população e os
        // bounds crescidos refazia o passe inteiro a cada chamada.
        if (plan is not null && plan.MapWidth == world.Map.Width && plan.MapHeight == world.Map.Height
            && (plan.Bounds == bounds || !plan.HasDerived) && Wells.WellGround.Same(world, plan.Ground.Wells))
        {
            if (plan.Bounds != bounds)
            {
                plan.ShiftMarksToBounds(plan.Bounds, bounds);
                plan.Bounds = bounds;
            }

            while (reusable < plan.Ids.Length && reusable < siblings.Length && plan.Ids[reusable] == siblings[reusable].Id.Value)
                reusable++;
            // Só vale se TODO o passe anterior continua válido (prédios novos apenas no fim).
            if (reusable != plan.Ids.Length)
                plan = null;
        }
        else
        {
            plan = null;
        }

        int start = 0;
        if (plan is null)
        {
            plan = new PlacementPlan { Bounds = bounds, MapWidth = world.Map.Width, MapHeight = world.Map.Height, Ground = new CityGround { Wells = [.. Wells.WellGround.CellsOf(world)] } };
            byCity[city.Id] = plan;
        }
        else
        {
            start = plan.Ids.Length;
        }

        if (start == siblings.Length && plan.Ids.Length == siblings.Length)
            return plan;

        plan.Boxes = null;

        var ids = new long[siblings.Length];
        var derived = new CellCoord?[siblings.Length];
        var derivedCroft = new int[siblings.Length];
        Array.Copy(plan.Ids, ids, start);
        Array.Copy(plan.Derived, derived, start);
        Array.Copy(plan.DerivedCroft, derivedCroft, start);

        for (int i = start; i < siblings.Length; i++)
        {
            var building = siblings[i];
            ids[i] = building.Id.Value;
            CellCoord? position;
            int croft = building.CroftCells ?? 0;
            var footprint = BuildingFootprintGenerator.Generate(building);
            if (building.Position is { } authored)
                position = authored;
            else
            {
                // Degraus de relaxamento (ver PlacementPolicy.LevelCount): só desce quando o degrau
                // anterior não achou terra em lugar nenhum do mapa.
                int orientation = building.Orientation ?? BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId);
                var lot = PlaceAcrossLevels(world, city, bounds, plan.Ground, plan, building.Id, building.BuildingTypeId, orientation,
                    DerivedProfile(world, building.BuildingTypeId), 0, PlacementPolicy.LevelCount - 1, writeScanMarks: true, declared: building.Shape);
                position = lot?.Origin;
                croft = lot?.Croft ?? 0;
                derived[i] = position;
                derivedCroft[i] = croft;
                plan.HasDerived = true;
            }

            if (position is { } resolved)
                plan.Ground.Add(footprint, resolved, croft, CityStreets.Of(world, city), world.Map, world.CityRules.EffectiveLayout());
        }

        plan.Ids = ids;
        plan.Derived = derived;
        plan.DerivedCroft = derivedCroft;
        return plan;
    }

    private static HashSet<CellCoord> OccupiedCellsLegacy(IEnumerable<Building> buildings, WorldState world)
    {
        var occupied = new HashSet<CellCoord>();
        foreach (var building in buildings)
        {
            var ownerCity = world.FindCity(building.City);
            if (ownerCity is null) continue;

            var position = building.Position ?? LegacyRingFallback(building.Id, ownerCity.Location);
            var shape = BuildingFootprintGenerator.Generate(building).Select(c => c.Cell).ToList();
            foreach (var cell in Translate(shape, position))
                occupied.Add(cell);
        }
        return occupied;
    }
}
