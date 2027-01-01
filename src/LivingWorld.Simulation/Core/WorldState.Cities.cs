using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — operações sobre cidades, prédios e portais. O estado (campos e propriedades) fica em WorldState.cs.
public sealed partial class WorldState
{
    /// <summary>Cidades que ainda participam de decisões e projeções. Tombstones continuam em
    /// <see cref="Cities"/> para preservar referências históricas.</summary>
    public IEnumerable<City> ActiveCities() => _cities.Where(city => city.MergedIntoCityId is null);

    /// <summary>Edifício concluído — mesmo molde de <see cref="Cities"/>.</summary>
    [Canonical] public IReadOnlyList<Building> Buildings => _buildings;

    /// <summary><see cref="BuildingId"/> é monotônico como <see cref="WorkplaceId"/> — só este
    /// contador precisa sobreviver ao snapshot. <see cref="CityId"/>/<see cref="LocationId"/> não
    /// têm contador: nascem do stream de RNG dedicado (<see cref="NextCityId"/>), já coberto pelo
    /// snapshot de <see cref="RngStreams"/>.</summary>
    [Canonical] public long NextBuildingId => _nextBuildingId;

    internal BuildingId NextBuildingIdAndAdvance() => new(_nextBuildingId++);

    public void AddCity(City city)
    {
        _cities.Add(city);
        _cityById[city.Id] = city;
        // #115: quem funda leva o jeito de viver da cidade-mãe
        if (city.Culture.Values is null && city.FoundedFromCityId is { } from && FindCity(from)?.Culture is { Values: { } values } mother)
            city.SetCulture(mother with { Values = [.. values], YearsApart = 0 });
    }

    public void AddBuilding(Building building)
    {
        _buildings.Add(building);
        _buildingById[building.Id] = building;
        BuildingsStamp++;
    }

    /// <summary>#353: muda a cada prédio que entra ou sai do mundo (a origem guardada de um prédio vale enquanto ele não muda). Volátil.</summary>
    internal long BuildingsStamp { get; private set; }

    /// <summary>#186: o índice derivado das casas abertas.</summary>
    internal readonly LivingWorld.Simulation.Cities.Houses.OpenHouses.Index OpenHouseIndex = new();

    /// <summary>#496 (custo): a foto do índice de células de prédio (<see cref="LivingWorld.Simulation.Cities.BuildingGroundIndex"/>). Derivada, fora do estado canônico; trocada inteira (quem lê em paralelo não trava).</summary>
    internal LivingWorld.Simulation.Cities.BuildingGroundIndex.Snapshot? GroundCover;

    /// <summary>#296: de quem dirige à casa do carro (<see cref="LivingWorld.Simulation.Objects.DailyCar"/>); fora do estado salvo, refeito dos prédios.</summary>
    internal Dictionary<long, LivingWorld.Domain.Shared.BuildingId>? CarsOut;

    /// <summary>#1417: os carros largados fora de vaga (<see cref="LivingWorld.Simulation.Objects.CarWalk"/>); nulo quando algum mudou de lugar. Derivado dos prédios, fora do hash.</summary>
    internal LivingWorld.Simulation.Objects.CarWalk.Strays? CarsStray;

    /// <summary>#1433: os carros que um corpo dirige neste tick (<see cref="LivingWorld.Simulation.Objects.CarTraffic"/>). Derivado, fora do hash.</summary>
    internal (long Tick, List<(LivingWorld.Domain.Population.Npc Driver, LivingWorld.Domain.Cities.Buildings.Building Home)> Cars)? CarsDriven;

    /// <summary>#1059 (custo): os caminhos guardados de quem persegue um corpo possuído. Derivados, fora do estado canônico; nulo enquanto ninguém persegue.</summary>
    internal LivingWorld.Simulation.Players.PursuitPaths? PursuitPaths;

    private CityBuildings? _buildingsByCity;

    /// <summary>#921: os prédios da cidade, em ordem de id. Índice refeito quando o conjunto de prédios ou a cidade de algum muda (<see cref="BuildingsStamp"/>,
    /// <see cref="Building.LayoutVersion"/>). Volátil: sai do estado canônico.</summary>
    internal IReadOnlyList<Building> BuildingsIn(CityId city)
    {
        long stamp = BuildingsStamp, layout = Building.LayoutVersion; // lidos antes de montar: a mudança no meio da montagem refaz na próxima pergunta
        var index = _buildingsByCity;
        if (index is null || index.Stamp != stamp || index.Layout != layout)
        {
            var byCity = new Dictionary<CityId, List<Building>>();
            foreach (var building in _buildings.OrderBy(b => b.Id.Value))
            {
                if (!byCity.TryGetValue(building.City, out var list)) byCity[building.City] = list = [];
                list.Add(building);
            }
            _buildingsByCity = index = new CityBuildings(stamp, layout, byCity);
        }

        return index.ByCity.TryGetValue(city, out var found) ? found : [];
    }

    private sealed record CityBuildings(long Stamp, long Layout, Dictionary<CityId, List<Building>> ByCity);

    /// <summary>AD-184: o canteiro de uma obra abandonada sai do mundo (o lote volta a ser livre).</summary>
    internal void RemoveBuilding(Building building)
    {
        if (!_buildings.Remove(building)) return;
        _buildingById.Remove(building.Id);
        BuildingsStamp++;
        Building.TouchLayoutVersion();
        LivingWorld.Simulation.Cities.Wells.WellSources.HouseGone(this, building.Id.Value);
    }

    /// <summary>#186: o prédio cresceu: o de agora entra no lugar do de antes (mesmo id, mesma posição na lista).</summary>
    internal void ReplaceBuilding(Building old, Building grown)
    {
        int at = _buildings.IndexOf(old);
        if (at < 0) return;
        _buildings[at] = grown;
        _buildingById[grown.Id] = grown;
        BuildingsStamp++;
    }

    public City? FindCity(CityId id) => _cityById.GetValueOrDefault(id);
    public City? FindActiveCity(CityId id)
    {
        var city = FindCity(id);
        var visited = new HashSet<CityId>();
        while (city?.MergedIntoCityId is { } target && visited.Add(city.Id))
            city = FindCity(target);
        return city is { MergedIntoCityId: null } ? city : null;
    }

    /// <summary>Funde a filha na mãe. Devolve os índices das tecnologias que a mãe passou a adotar por herdar a adoção da
    /// filha (a fusão transfere o conhecimento, #114): o chamador emite <c>TechnologyAdopted</c> com a causa. A lápide nunca
    /// permanece em <c>AdoptedBy</c>; <c>OriginCity</c> segue apontando a filha (história).</summary>
    internal IReadOnlyList<int> MergeCityInto(City daughter, City mother)
    {
        History.Towns.TownHistory.BeforeMerge(this, daughter.Id);
        if (daughter.Culture.Values is { } theirs && mother.Culture.Values is { } ours) // #115: média pela população das duas
        {
            long a = Math.Max(1, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(this, mother.Id)), b = LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(this, daughter.Id);
            mother.SetCulture(mother.Culture with { Values = [.. ours.Select((v, i) => (int)((v * a + theirs[i] * b) / (a + b)))] });
        }
        foreach (var building in _buildings.Where(building => building.City == daughter.Id).OrderBy(building => building.Id.Value))
            building.JoinCity(mother.Id);
        ForgetWatchRounds(); // #1020
        foreach (var workplace in _workplaces.Where(workplace => workplace.City == daughter.Id).OrderBy(workplace => workplace.Id.Value))
            workplace.JoinCity(mother.Id);
        foreach (var household in _households.OrderBy(household => household.Id.Value))
            household.ReplaceCityReference(daughter.Id, mother.Id);
        foreach (var npc in _npcs.Where(npc => npc.City == daughter.Id).OrderBy(npc => npc.Id.Value))
            npc.JoinCity(mother.Id);

        foreach (var stock in daughter.ExtractEntireStock().OrderBy(entry => entry.Key.Id))
            mother.DepositStock(stock.Key, stock.Value);

        foreach (var project in daughter.ConstructionQueue.ToList())
        {
            daughter.RemoveConstructionProject(project);
            project.JoinCity(mother.Id);
            mother.EnqueueConstruction(project);
        }
        if (Ground is { } ground)
        {
            foreach (var work in ground.Builds) // AD-184: a obra encomendada segue a cidade
                if (work.City == daughter.Id.Value) work.City = mother.Id.Value;
            foreach (var well in ground.Wells ?? []) // #194: o poço também
                if (well.City == daughter.Id.Value) well.City = mother.Id.Value;
            ground.SiteIndex = null;
        }

        var daughterTreasury = daughter.Treasury;
        if (daughterTreasury.Amount > 0 && daughter.TryDebitTreasury(daughterTreasury).IsSuccess)
            mother.CreditTreasury(daughterTreasury);
        var (pool, poolNpcIds) = daughter.ExtractEntirePool();
        mother.AbsorbPool(pool, poolNpcIds);
        daughter.MarkMergedInto(mother.Id);
        return TransferTechnologyAdoption(daughter.Id, mother.Id);
    }

    private List<int> TransferTechnologyAdoption(CityId daughter, CityId mother)
    {
        var inherited = new List<int>();
        for (int index = 0; index < _technologies.Count; index++)
        {
            var tech = _technologies[index];
            if (!tech.AdoptedBy.Contains(daughter)) continue;

            bool motherKnew = tech.AdoptedBy.Contains(mother);
            var adopters = tech.AdoptedBy.Where(city => city != daughter).ToList();
            if (!motherKnew) adopters.Add(mother);
            ReplaceTechnology(index, tech with { AdoptedBy = adopters });
            if (!motherKnew) inherited.Add(index);
        }
        return inherited;
    }
    public Building? FindBuilding(BuildingId id) => _buildingById.GetValueOrDefault(id);

    /// <summary>Único ponto de autoria de <see cref="SpatialPortal"/> — só
    /// <c>ScenarioLoaderV2</c> chama, no mesmo momento em que autora <see cref="City"/>/
    /// <see cref="Building"/>. Sem <c>FindPortal</c>/remoção: portal é dado descritivo estático do
    /// cenário, nenhum sistema o edita depois de carregado.</summary>
    public void AddPortal(SpatialPortal portal)
    {
        _portals.Add(portal);
        // Portals is cold (not HotProperties): must invalidate fragment cache after mutation
        // or CanonicalHash after AddPortal stays stale.
        CanonicalHashCache.MarkPropertyDirty(nameof(Portals));
    }

    /// <summary>Deriva um <see cref="CityId"/> novo a partir do stream de RNG dedicado
    /// <c>"city-founding"</c> — <c>Guid.NewGuid()</c> é banido em Domain/Simulation
    /// (rules/simulation-determinism.md); mesma seed produz sempre o mesmo <see cref="CityId"/>
    /// na mesma posição do stream.</summary>
    public CityId NextCityId() => new(NextGuidFromRng());

    /// <summary>Espelha <see cref="NextCityId"/> para <see cref="LocationId"/> — mesmo stream
    /// dedicado, próximo par de sorteios.</summary>
    public LocationId NextLocationId() => new(NextGuidFromRng());
}
