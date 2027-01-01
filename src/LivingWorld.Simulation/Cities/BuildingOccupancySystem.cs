using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities;

/// <summary>Coloca o NPC dentro do prédio quando a ação e o lugar pedem: dormindo na célula do próprio
/// household (<see cref="Household.Dwelling"/>) ou trabalhando na célula do seu <see cref="Workplace"/>
/// (<see cref="Workplace.Building"/>). Quem acabou o turno e segue no lugar fica no posto (#354). Fora disso o NPC fica fora. Andar e célula são função
/// pura de <c>(NpcId, BuildingId)</c>, sem <c>Random</c>. Só lê a decisão já tomada; nunca move o NPC.
/// #638 (AD-412): no passo fino roda também dentro da hora, só para quem acordou agora e acabou de começar o turno fora do prédio (a chegada
/// é um despertar): entra no posto na chegada, não espera a hora cheia de pé na célula da porta (a turma da manhã empilhava 11–35 numa
/// célula até a virada). O resto (sair, dormir, ficar no posto depois do turno) segue na hora cheia, como antes.</summary>
[LivingCapability("BUILDING_OCCUPANCY", Consumers = ["interior.occupants"])]
[RunsAfter(typeof(BehaviorDecisionSystem))]
public sealed class BuildingOccupancySystem : IRunsBetweenHours
{
    public const string SystemName = "building-occupancy";

    private readonly Dictionary<CellCoord, int> _crowd = []; // reaproveitado a cada tick (a simulação é sequencial)

    // #469: por lista de postos, até onde já se sabe que todo posto tem gente (dentro de um tick): a turma da lavoura não relê os
    // canteiros ocupados a cada um que chega. Só vale enquanto a lotação só cresce: quem esvazia um posto zera a marca
    private readonly Dictionary<CellCoord[], int> _taken = [];

    private WorldState? _seenWorld;
    private long _seenBuildings;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        // #638: na hora cheia, todos; dentro da hora (passo fino), do lote de quem acordou agora (o mesmo que a decisão acabou de olhar) só
        // quem trabalha e ainda está fora: a chegada ao posto
        bool arrivalsOnly = world.CurrentDate.MillisecondOfHour != 0;
        var npcs = arrivalsOnly ? world.NpcWakeBatch : world.Npcs;
        Dictionary<CellCoord, int>? crowd = null; // quantos em cada célula do chão (mundo); só montado se alguém entra para trabalhar
        _taken.Clear();
        bool sameBuildings = ReferenceEquals(_seenWorld, world) && _seenBuildings == world.BuildingsStamp; // nenhum prédio mudou desde a última volta: quem está num segue num que existe
        (_seenWorld, _seenBuildings) = (world, world.BuildingsStamp);
        for (int i = 0; i < npcs.Count; i++)
        {
            var npc = npcs[i];
            if (arrivalsOnly && (npc.Interior is not null || npc.CurrentAction != ActionType.Work)) continue;
            // Só dormir e trabalhar põem alguém dentro: quem está fora fazendo outra coisa não tem o que resolver.
            if (npc.Interior is null && npc.CurrentAction is not (ActionType.Sleep or ActionType.Work)) continue;
            if (npc.IsAway) continue; // #63: fora do mundo, fica onde estava (volta ali)
            // AD-197j: o jogador que subiu a escada fica no andar em que andou (só sai pelos próprios pés)
            if (npc.ControllerId is not null && npc.ControlledAction == ActionType.Idle && npc.Interior is { Floor.Value: > 0 }
                && !LivingWorld.Simulation.Players.BodyCare.Underway(world, npc)) continue; // #908: quem se cuida sem ordem deita e sai como qualquer morador

            if (sameBuildings && AlreadyThere(world, npc)) continue; // #147 (custo): a noite inteira na mesma cama, o turno no mesmo posto
            var target = TargetBuilding(world, npc);
            if (target is null)
            {
                if (npc.Interior is { } inside)
                {
                    // #363: quem está no meio do uso de uma peça deste prédio (a TV da sala, a mesa) atravessa a hora cheia no lugar de uso; ninguém é levantado do sofá pelo relógio.
                    // Só o uso que ainda corre quando o mundo for olhado de novo (o próximo passo): o que acaba antes disso, ou já acabou e espera o evento, não segura ninguém no prédio
                    if (npc.IsAlive && npc.BodyTask is { Action: ObjectUsage.Action, Building: var used, UntilMs: var until } && used == inside.Building.Value
                        && until > world.CurrentDate.TotalMilliseconds + world.TickDeltaMs) continue;
                    if (LivingWorld.Simulation.Climate.Gales.KeepsInside(world, npc)) continue; // #317
                    if (LivingWorld.Simulation.Crime.CaptiveRoom.Keeps(world, npc)) continue; // #1123

                    Release(world, npc, crowd);
                    npc.ExitBuilding();
                }

                continue;
            }

            // #314: quem dorme em casa com a mobília do catálogo fica na peça de dormir (a cama com lugar, o sofá), não na célula do último uso nem no piso pela ordem do morador
            if (npc.CurrentAction == ActionType.Sleep && npc.ExtraNeeds is not null && target.Value.Workplace is null
                && (SleepPlace.Of(world, target.Value.Building, npc) is not null || SleepPlace.Settle(world, npc, ctx))) continue;

            // Andar e célula são puros em (NpcId, BuildingId): quem já está no prédio certo não muda de lugar.
            if (npc.Interior?.Building == target.Value.Building.Id) continue;
            if (npc.Interior is null && DailyCar.Drives(world, npc)) continue; // #296: num chamado longe com o carro da casa: a hora cheia não o põe no posto antes de ele voltar
            if (target.Value.Workplace is { } workplace && target.Value.Building.Position is not null)
            {
                if (npc.CurrentAction == ActionType.Work && WorkPosts.For(world, npc, target.Value.Building, workplace) is not null) // #1369: a mesa, o balcão ou a máquina dele
                {
                    Release(world, npc, crowd);
                    if (WorkPosts.Seat(world, npc, target.Value.Building, workplace)) continue;
                }

                // #223: o posto vem do ofício e do lugar, com lotação por célula
                crowd ??= CrowdOnGround(world);
                Release(world, npc, crowd);
                var cells = WorkStands.StandsOf(world, target.Value.Building, workplace);
                int from = _taken.GetValueOrDefault(cells);
                var picked = WorkStands.Pick(cells, crowd, WorkStands.LimitOf(world, workplace), ref from);
                _taken[cells] = from;
                if (picked is { } stand && InteriorEntry.TryStand(world, npc, target.Value.Building.Id, stand).IsSuccess)
                    crowd[stand] = crowd.GetValueOrDefault(stand) + 1;
                else if (npc.Interior is not null)
                    npc.ExitBuilding(); // sem vaga em nenhum posto: espera fora, não se empilha
                continue;
            }

            Release(world, npc, crowd);
            var (building, floor, cell) = !target.Value.GroundOnly && FamilyBeds.VacantSpotOf(world, npc, target.Value.Building) is { } own
                ? (target.Value.Building.Id, new FloorLevel(own.Floor), own.Cell) // #516: a cama de cada um
                : Place(npc.Id, target.Value.Building, target.Value.GroundOnly, world.ObjectCatalog, SleeperRank(world, npc, target.Value.Building, target.Value.GroundOnly));
            if (InteriorEntry.TryEnter(world, npc, building, floor, cell).IsSuccess && floor.Value == 0 && crowd is not null
                && building.Value == target.Value.Building.Id.Value && target.Value.Building.Position is { } origin)
            {
                var at = new CellCoord(origin.X + cell.X, origin.Y + cell.Y);
                crowd[at] = crowd.GetValueOrDefault(at) + 1;
            }
        }
    }

    /// <summary>Quantos NPCs vivos estão em cada célula do térreo (a pose dentro de prédio, em coordenadas do mundo).</summary>
    private Dictionary<CellCoord, int> CrowdOnGround(WorldState world) => CrowdOnGround(world, _crowd);

    /// <summary>A mesma conta em <paramref name="crowd"/>. #772: no passo fino, o posto guardado por quem está a caminho também conta.</summary>
    internal static Dictionary<CellCoord, int> CrowdOnGround(WorldState world, Dictionary<CellCoord, int> crowd)
    {
        crowd.Clear();
        foreach (var group in world.AliveNpcIndex.InteriorGroups()) // #525 (custo): por prédio com gente, não por pessoa do mundo
        {
            if (world.FindBuilding(new BuildingId(group.Building)) is not { Position: { } origin }) continue;
            foreach (var npc in group.People)
                if (npc.Interior is { Floor.Value: 0 } inside)
                {
                    var at = new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y);
                    crowd[at] = crowd.GetValueOrDefault(at) + 1;
                }
        }
        if (world.FineTime)
            foreach (var npc in world.AliveNpcIndex.Travellers())
                if (npc.TravelStand is { } held) crowd[held] = crowd.GetValueOrDefault(held) + 1;

        return crowd;
    }

    private void Release(WorldState world, Npc npc, Dictionary<CellCoord, int>? crowd)
    {
        if (crowd is null || npc.Interior is not { Floor.Value: 0 } inside || world.FindBuilding(inside.Building) is not { Position: { } origin }) return;
        var at = new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y);
        if (!crowd.TryGetValue(at, out int count)) return;
        crowd[at] = Math.Max(0, count - 1);
        if (count <= 1) _taken.Clear(); // um posto vagou: a marca de "todos ocupados até aqui" deixa de valer
    }

    /// <summary>Já está no prédio em que dorme ou trabalha: o mesmo que <see cref="TargetBuilding"/> diria, sem buscar o prédio.</summary>
    private static bool AlreadyThere(WorldState world, Npc npc)
    {
        if (npc.Interior is not { } inside || !npc.IsAlive) return false;
        return npc.CurrentAction switch
        {
            ActionType.Sleep => npc.ExtraNeeds is null && npc.Household is { } home && world.FindHousehold(home) is { Dwelling: { } dwelling } household
                && dwelling == inside.Building && npc.CurrentLocation == household.Location,
            ActionType.Work => npc.Employer is { } employer && world.FindWorkplace(employer) is { Building: { } building } workplace
                && building == inside.Building && npc.CurrentLocation == workplace.Location,
            _ => false,
        };
    }

    private static (Building Building, bool GroundOnly, Workplace? Workplace)? TargetBuilding(WorldState world, Npc npc)
    {
        if (!npc.IsAlive) return null;

        BuildingId? target = null;
        bool ground = false;
        Workplace? work = null;
        switch (npc.CurrentAction)
        {
            case ActionType.Sleep:
                if (world.Crime is { Captives: not null } crime && crime.CaptivityOf(npc.Id.Value) is not null) break; // #1050: o preso fica no cativeiro, mesmo no prédio em que mora
                if (npc.Household is { } householdId && world.FindHousehold(householdId) is { Dwelling: { } dwelling } household
                    && (npc.CurrentLocation == household.Location || InOwnHome(world, npc, household, dwelling))) // #284: o corpo que dorme na cama da própria casa (noutra célula do prédio) não é posto para fora a cada hora
                    target = dwelling;
                break;
            case ActionType.Work:
                ground = true;
                if (npc.Employer is { } employerId && world.FindWorkplace(employerId) is { Building: { } workplaceBuilding } workplace
                    && npc.CurrentLocation == workplace.Location)
                {
                    target = workplaceBuilding;
                    work = workplace;
                }
                break;
            default:
                // #354: o turno acabou e a pessoa segue no lugar de trabalho (conversa com a turma, come, descansa, sai a caminho):
                // fica no posto em que estava, não cai na célula única do lugar (o grupo do fim da tarde empilhava 20–31 num bloco)
                // #371: também o corpo do jogador que devolveu a escolha ao motor (sem ordem): com o passo à toa preso à planta do posto, só o NPC ficava nele e o gêmeo conduzido andava pela rua
                if (world.Players.LingerAtPost && (npc.ControllerId is null || npc.ControlledAction is null) && npc.Interior is { } inside && npc.Employer is { } lingerAt
                    && world.FindWorkplace(lingerAt) is { Building: { } lingerBuilding } lingerPlace
                    && inside.Building == lingerBuilding && npc.CurrentLocation == lingerPlace.Location)
                {
                    target = lingerBuilding;
                    ground = true;
                    work = lingerPlace;
                }
                break;
        }

        if (target is not { } buildingId || world.FindBuilding(buildingId) is not { } building) return null;
        return (building, ground, work);
    }

    /// <summary>#284: o corpo está dentro da própria casa, noutra célula do prédio em que a família dorme: dentro do <paramref name="dwelling"/> e
    /// com a célula de sono da casa (<see cref="LivingWorld.Domain.Population.Family.Household.Location"/>) nesse mesmo prédio. Depois da mudança
    /// de cidade (AD-190) a família dorme noutro lugar e o <c>Dwelling</c> antigo não é mais a casa: quem ficou lá segue para a casa nova.</summary>
    internal static bool InOwnHome(WorldState world, Npc npc, LivingWorld.Domain.Population.Family.Household household, BuildingId dwelling) =>
        npc.Interior is { } inside && inside.Building == dwelling
        && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) == dwelling.Value
        && world.FindBuilding(dwelling) is { Position: { } origin } home
        && BuildingLayoutCache.Of(home).CoversGround(new CellCoord(household.Location.X - origin.X, household.Location.Y - origin.Y));

    /// <summary>Andar (térreo quando <paramref name="groundOnly"/>) e célula caminhável, escolhidos só por hash
    /// estável de <c>(NpcId, BuildingId)</c>. #237: quem vai dormir (não <paramref name="groundOnly"/>) deita numa cama que o motor pôs na planta
    /// (<see cref="HomeFurniture"/>) ou, sem cama, em piso livre; nunca na porta nem na escada se houver piso (o corpo deitado atravessava a parede).</summary>
    internal static (BuildingId Building, FloorLevel Floor, CellCoord Cell) Place(NpcId npc, Building building, bool groundOnly, LivingWorld.Domain.Objects.ObjectCatalog? catalog = null,
        int? rank = null)
    {
        ulong hash = StableHash.Mix(npc.Value ^ (building.Id.Value << 20));
        if (!groundOnly && RestingSpots(building, catalog) is { Count: > 0 } spots)
        {
            // #242: cada morador da casa tem o seu lugar (a cama, depois o piso livre), em vez de todos no mesmo por sorteio de hash
            var spot = rank is { } r ? SpotForRank(building, catalog, spots, r) : spots[(int)(StableHash.Mix((long)hash) % (ulong)spots.Count)];
            return (building.Id, new FloorLevel(spot.Floor), spot.Cell);
        }

        var walkableByFloor = BuildingLayoutCache.Of(building).WalkableByFloor;
        int floorIndex = groundOnly ? 0 : (int)(hash % (ulong)walkableByFloor.Length);
        var walkable = walkableByFloor[floorIndex];
        var chosen = walkable[(int)(StableHash.Mix((long)hash) % (ulong)walkable.Length)];
        return (building.Id, new FloorLevel(floorIndex), chosen.Cell);
    }

    /// <summary>#242: a posição do NPC entre os moradores da casa (por id), a base de um lugar para cada um; nulo fora de casa ou no trabalho.</summary>
    internal static int? SleeperRank(WorldState world, Npc npc, Building building, bool groundOnly)
    {
        if (groundOnly || npc.Household is not { } id || world.FindHousehold(id) is not { } household) return null;
        // #516: com a cama de cada um, quem não tem a sua dorme no piso, não na cama de outro
        if (world.ObjectCatalog is { } catalog && catalog.FamilyBedsFor(building) is not null && household.Dwelling == building.Id)
            return FloorRank(world, npc, building, catalog, HomeFurniture.BedSpots(building, catalog).Count + (FamilyBeds.FloorTurnOf(world, npc, household, building) ?? 0));
        // #1367: sem a regra das camas, quem divide o prédio com outra família e não achou cama deita no piso livre, não na cama do vizinho
        if (npc.ExtraNeeds is not null && npc.CurrentAction == ActionType.Sleep && world.ObjectCatalog is { } shared && household.Dwelling == building.Id && world.HouseholdsIn(building.Id).Count > 1)
            return FloorRank(world, npc, building, shared, HomeFurniture.BedSpots(building, shared).Count);
        int rank = 0;
        var members = household.Members;
        for (int i = 0; i < members.Count; i++)
            if (members[i].Value < npc.Id.Value) rank++;
        return rank;
    }

    /// <summary>#894: o primeiro pedaço de chão a partir de <paramref name="rank"/> em que ninguém está deitado (a conta pode ter mudado com alguém dormindo).</summary>
    private static int FloorRank(WorldState world, Npc npc, Building building, LivingWorld.Domain.Objects.ObjectCatalog catalog, int rank)
    {
        var spots = RestingSpots(building, catalog);
        if (spots.Count == 0) return rank;
        int places = Math.Max(1, OverflowSpots(building, catalog).Count);
        for (int k = 0; k < places; k++)
            if (!Lying(SpotForRank(building, catalog, spots, rank + k))) return rank + k;
        return rank;

        bool Lying(FurnitureSpot spot)
        {
            var families = world.HouseholdsIn(building.Id);
            for (int f = 0; f < families.Count; f++)
            {
                var members = families[f].Members;
                for (int i = 0; i < members.Count; i++)
                    if (members[i] != npc.Id && world.FindNpc(members[i]) is { IsAlive: true, CurrentAction: ActionType.Sleep, Interior: { } inside } && inside.Building == building.Id
                        && inside.Floor.Value == spot.Floor && inside.LocalCell == spot.Cell) return true;
            }

            return false;
        }
    }

    /// <summary>O lugar do <paramref name="rank"/>-ésimo morador: as camas primeiro; passadas as camas, o piso livre da casa (distinto
    /// enquanto houver célula); sem piso livre, volta ao começo da lista.</summary>
    private static FurnitureSpot SpotForRank(Building building, LivingWorld.Domain.Objects.ObjectCatalog? catalog, List<FurnitureSpot> spots, int rank)
    {
        if (rank < spots.Count) return spots[rank];
        var overflow = OverflowSpots(building, catalog);
        return overflow.Count > 0 ? overflow[(rank - spots.Count) % overflow.Count] : spots[rank % spots.Count];
    }

    /// <summary>Piso livre (fora da mobília, da porta e da escada) além das camas, na ordem da planta.</summary>
    internal static List<FurnitureSpot> OverflowSpots(Building building, LivingWorld.Domain.Objects.ObjectCatalog? catalog)
    {
        var cached = BuildingLayoutCache.Of(building);
        if (OverflowCache.TryGetValue(building, out var known) && ReferenceEquals(known.Layout, cached) && ReferenceEquals(known.Catalog, catalog) && known.FamilyBeds == building.FamilyBeds) return known.Spots;
        var spots = ComputeOverflowSpots(building, catalog);
        OverflowCache.AddOrUpdate(building, new RestPlan(cached, catalog, building.FamilyBeds, spots));
        return spots;
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Building, RestPlan> OverflowCache = new();

    private static List<FurnitureSpot> ComputeOverflowSpots(Building building, LivingWorld.Domain.Objects.ObjectCatalog? catalog)
    {
        var layout = BuildingLayoutCache.Of(building).Layout;
        var furniture = catalog is null ? [] : HomeFurniture.Of(building, catalog);
        var taken = new HashSet<(int Floor, CellCoord Cell)>(); // #266: a pegada inteira de cada peça, não só a célula de origem
        if (catalog is not null)
            for (int level = 0; level < layout.FloorLayouts.Count; level++)
                foreach (var cell in HomeFurniture.CellsOf(furniture, catalog, level)) taken.Add((level, cell));
        var free = new List<FurnitureSpot>();
        for (int level = 0; level < layout.FloorLayouts.Count; level++)
        {
            var floor = layout.FloorLayouts[level];
            var entry = EntryOf(building, layout, level);
            foreach (var cell in RowMajor(floor.Cells))
                if (cell.Material == BuildingMaterial.Floor && entry != cell.Cell && !taken.Contains((floor.Level, cell.Cell)))
                    free.Add(new FurnitureSpot(floor.Level, cell.Cell, 0));
        }

        return free;
    }

    /// <summary>Onde dormir, do melhor ao pior: as camas do catálogo; senão piso livre (fora da entrada e da mobília); senão a entrada;
    /// senão piso com mobília; senão a escada; só por último a porta. Vazio só se a planta não tem célula andável (o chamador cai no sorteio de sempre).</summary>
    private static List<FurnitureSpot> RestingSpots(Building building, LivingWorld.Domain.Objects.ObjectCatalog? catalog)
    {
        // #242: com a viagem em metros todo dorminhoco e todo trabalhador entra no prédio na hora em que chega, e a lista dos lugares
        // (puro do prédio, do catálogo e da planta) era refeita a cada entrada: fica guardada enquanto a planta e o catálogo forem os mesmos
        var cached = BuildingLayoutCache.Of(building);
        if (RestCache.TryGetValue(building, out var known) && ReferenceEquals(known.Layout, cached) && ReferenceEquals(known.Catalog, catalog) && known.FamilyBeds == building.FamilyBeds)
            return known.Spots;
        var spots = ComputeRestingSpots(building, catalog);
        RestCache.AddOrUpdate(building, new RestPlan(cached, catalog, building.FamilyBeds, spots));
        return spots;
    }

    private sealed record RestPlan(object Layout, LivingWorld.Domain.Objects.ObjectCatalog? Catalog, int FamilyBeds, List<FurnitureSpot> Spots);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Building, RestPlan> RestCache = new();

    private static List<FurnitureSpot> ComputeRestingSpots(Building building, LivingWorld.Domain.Objects.ObjectCatalog? catalog)
    {
        var layout = BuildingLayoutCache.Of(building).Layout;
        var furniture = catalog is null ? [] : HomeFurniture.Of(building, catalog);
        if (catalog is not null && HomeFurniture.BedSpots(building, catalog) is { Count: > 0 } beds) return [.. beds];

        var taken = new HashSet<(int, CellCoord)>();
        foreach (var piece in furniture) if (piece.Spot is { } at) taken.Add((at.Floor, at.Cell));
        // do melhor ao pior: piso livre, entrada, piso com mobília, escada, porta; conta antes e só monta a lista da faixa escolhida (#147, custo)
        Span<int> count = stackalloc int[Tiers];
        count.Clear();
        for (int level = 0; level < layout.FloorLayouts.Count; level++)
        {
            var entry = EntryOf(building, layout, level);
            foreach (var cell in layout.FloorLayouts[level].Cells)
                if (TierOf(cell, layout.FloorLayouts[level].Level, entry, taken) is var tier and >= 0) count[tier]++;
        }
        int best = 0;
        while (best < Tiers && count[best] == 0) best++;
        if (best == Tiers) return [];
        var spots = new List<FurnitureSpot>(count[best]);
        for (int level = 0; level < layout.FloorLayouts.Count; level++)
        {
            var floor = layout.FloorLayouts[level];
            var entry = EntryOf(building, layout, level);
            foreach (var cell in RowMajor(floor.Cells))
                if (TierOf(cell, floor.Level, entry, taken) == best) spots.Add(new FurnitureSpot(floor.Level, cell.Cell, 0));
        }
        return spots;
    }

    private const int Tiers = 5;

    private static int TierOf(FootprintCell cell, int floor, CellCoord? entry, HashSet<(int, CellCoord)> taken) => cell.Material switch
    {
        BuildingMaterial.Floor when taken.Contains((floor, cell.Cell)) => 2,
        BuildingMaterial.Floor when entry == cell.Cell => 1,
        BuildingMaterial.Floor => 0,
        BuildingMaterial.Stair => 3,
        BuildingMaterial.Door => 4,
        _ => -1,
    };

    private static CellCoord? EntryOf(Building building, BuildingLayout layout, int level)
    {
        var materials = BuildingLayoutCache.Of(building).MaterialsOf(level);
        int floor = layout.FloorLayouts[level].Level;
        return FurniturePlanner.StartOf(materials, floor) is { } from ? FurniturePlanner.EntryOf(materials, from, floor) : null;
    }

    /// <summary>As células por linha e coluna; a planta que já vem assim passa direto.</summary>
    private static IEnumerable<FootprintCell> RowMajor(IReadOnlyList<FootprintCell> cells)
    {
        for (int i = 1; i < cells.Count; i++)
            if (cells[i].Cell.Y < cells[i - 1].Cell.Y || cells[i].Cell.Y == cells[i - 1].Cell.Y && cells[i].Cell.X < cells[i - 1].Cell.X)
                return cells.OrderBy(c => c.Cell.Y).ThenBy(c => c.Cell.X);
        return cells;
    }
}
