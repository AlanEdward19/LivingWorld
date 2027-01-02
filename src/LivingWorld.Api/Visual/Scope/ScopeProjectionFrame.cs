using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Production;

namespace LivingWorld.Api.Visual.Scope;

/// <summary>AD-172: leitura do mundo num tick, montada uma vez e partilhada por todos os escopos assinados (Cidade e Mundo). Junta o
/// que cada escopo refazia sozinho: limites e população das cidades, o destino de mudança de cada casa (antes uma busca linear por
/// NPC), em que escopo cada NPC está, os índices do observável e as listas de processo que não dependem do escopo. Só leitura, nunca
/// guardada no mundo.</summary>
public sealed class ScopeProjectionFrame
{
    public WorldState World { get; }
    public long Tick { get; }
    public ObservableContext Observable { get; }

    private readonly Dictionary<CityId, CityBounds> _bounds = new();
    private readonly Dictionary<CityId, long> _population = new();
    private bool _allBounds;
    private List<ScopedNpc>? _npcs;
    private readonly HashSet<long> _deliveringWater = new();
    private readonly Dictionary<long, NpcVisual> _npcVisuals = new();
    private readonly Dictionary<long, NpcVisual>? _previousVisuals;
    private readonly Dictionary<long, BuildingStateVisual> _buildingStates = new();
    private readonly Dictionary<long, BuildingStateVisual>? _previousBuildingStates;
    private List<ProcessVisual>? _resourceProcesses;
    private List<ProcessVisual>? _cropProcesses;
    private Dictionary<CityId, CityDensityVisual>? _densities;
    private IReadOnlyList<FaunaGroupVisual>? _faunaGroups;
    private LivingWorld.Simulation.Economy.Market.MarketIndex? _markets;

    /// <summary>AD-176: índice de mercados do tick, montado só se alguém viaja (o destino da rota de quem vai comprar).</summary>
    internal LivingWorld.Simulation.Economy.Market.MarketIndex Markets =>
        _markets ??= LivingWorld.Simulation.Economy.Market.MarketIndex.BuildForTick(World);

    /// <param name="previous">A leitura do tick anterior (AD-172): o NPC que não mudou nada visível reaproveita o registro de lá,
    /// sem alocar, e o diff o reconhece por referência. Só a API guarda isso; o mundo não sabe.</param>
    /// <summary>AD-180: o dia do tempo da leitura; com o tempo mudado, a chegada de quem viaja (lama, neve) é refeita.</summary>
    public long WeatherDay { get; }

    /// <summary>AD-180: o tempo é o mesmo da leitura anterior (a chegada guardada ainda vale).</summary>
    public bool WeatherAsBefore { get; }

    public ScopeProjectionFrame(WorldState world, PresentationNames? names = null, ScopeProjectionFrame? previous = null)
    {
        _previousVisuals = previous?._npcVisuals;
        _previousBuildingStates = previous?._buildingStates;
        World = world;
        WeatherDay = world.Weather?.Day ?? -1;
        WeatherAsBefore = previous is null || previous.WeatherDay == WeatherDay;
        Tick = world.CurrentDate.TotalHours;
        Observable = new ObservableContext(world, names);
        foreach (var process in world.ResourceProcesses)
            if (process.Status == ProcessStatus.InProgress && process.Kind == ProcessKind.DeliverWater)
                _deliveringWater.Add(process.ActorId.Value);
    }

    /// <summary>Os limites de todas as cidades ativas (o escopo do Mundo precisa de todas). #921: o escopo de uma cidade pergunta só os dela, por <see cref="BoundsOf"/>.</summary>
    public IReadOnlyDictionary<CityId, CityBounds> CityBounds
    {
        get
        {
            if (_allBounds) return _bounds;
            foreach (var city in World.ActiveCities()) BoundsOf(city.Id);
            _allBounds = true;
            return _bounds;
        }
    }

    /// <summary>Os limites de uma cidade ativa; nulo se ela não existe mais. ResolveGrownBounds alimenta os boxes de overflow dos prédios da própria cidade de volta para Resolve.</summary>
    public CityBounds? BoundsOf(CityId id)
    {
        if (_bounds.TryGetValue(id, out var known)) return known;
        if (World.FindActiveCity(id) is not { } city) return null;
        return _bounds[id] = CityOccupancy.ResolveGrownBounds(World, city, PopulationOf(id)).Bounds;
    }

    /// <summary>Todos os vivos à vista, por id (o escopo do Mundo).</summary>
    public IReadOnlyList<ScopedNpc> Npcs
    {
        get
        {
            if (_npcs is null) { _ = CityBounds; _npcs = Scoped(null); }
            return _npcs;
        }
    }

    /// <summary>#921: os vivos à vista dentro dos limites de uma cidade, por id, sem montar os das outras. #956: e quem está perto de <paramref name="bodies"/>
    /// (<see cref="BodiesIn"/>): os moradores já estão à mão; os de fora só são olhados se há alguém de outra cidade no mundo.</summary>
    public IEnumerable<ScopedNpc> NpcsIn(CityId city, IReadOnlyList<CellCoord> bodies)
    {
        if (bodies.Count == 0) return (_npcs ?? Scoped(city)).Where(npc => npc.InCity(city));
        if (_npcs is not null) return _npcs.Where(npc => npc.InCity(city) || BodyReach.Near(bodies, npc.Npc.CurrentLocation));
        var seen = Scoped(city);
        seen.RemoveAll(npc => !npc.InCity(city) && !BodyReach.Near(bodies, npc.Npc.CurrentLocation));
        var alive = World.AliveNpcIndex.Alive;
        if (alive.Count == World.AliveNpcIndex.LivingIn(city).Count) return seen;
        int residents = seen.Count;
        for (int i = 0; i < alive.Count; i++)
            if (alive[i].City != city && BodyReach.Near(bodies, alive[i].CurrentLocation) && InSight(alive[i])) seen.Add(ScopedOf(alive[i]));
        if (seen.Count > residents) seen.Sort((a, b) => a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        return seen;
    }

    /// <summary>#921: os vivos do escopo do Mundo: de mudança ou fora dos limites da cidade deles. #956: e o corpo conduzido, sempre, e quem está perto de <paramref name="bodies"/>.</summary>
    public IEnumerable<ScopedNpc> NpcsInWorld(IReadOnlyList<CellCoord> bodies) => World.AliveNpcIndex.Driven.Count == 0
        ? Npcs.Where(npc => npc.InWorld)
        : Npcs.Where(npc => npc.InWorld || npc.Npc.ControllerId is not null || BodyReach.Near(bodies, npc.Npc.CurrentLocation));

    /// <summary>#956: onde estão os corpos conduzidos cuja vizinhança o escopo mostra (ver <see cref="BodyReach"/>): no Mundo, os que estão
    /// no campo, longe das cidades (dentro ou perto de uma, a gente em volta vem no retrato dela, e o do Mundo leva só o próprio corpo); na
    /// Cidade, quem está dentro ou perto do limite e o morador dela que está no campo (dentro de outra cidade, ele é do retrato da outra). O laço monta um quadro por escopo para todos os que o assinam, então
    /// ele leva a vizinhança de cada jogador. Sem ninguém conduzindo, vazio e sem conta nenhuma: o retrato é o de sempre. Quem está fora do mapa (turno,
    /// mercado) não conta: a figura some de propósito (#263).</summary>
    public IReadOnlyList<CellCoord> BodiesIn(CityId? city)
    {
        var driven = World.AliveNpcIndex.Driven;
        if (driven.Count == 0) return [];
        var cells = new List<CellCoord>(driven.Count);
        foreach (var npc in driven)
        {
            var cell = npc.CurrentLocation;
            // na Cidade, os limites das outras só são pedidos para o morador que está longe dela
            bool shown = city is not { } id ? !NearAnyCity(cell, BodyReach.Cells - BodyReach.Handover)
                : BoundsOf(id) is { } bounds && Near(bounds, cell, BodyReach.Cells + BodyReach.Handover) || npc.City == id && !NearAnyCity(cell, 0);
            if (shown && InSight(npc)) cells.Add(cell);
        }
        return cells;
    }

    private bool NearAnyCity(CellCoord cell, int reach)
    {
        foreach (var bounds in CityBounds.Values)
            if (Near(bounds, cell, reach)) return true;
        return false;
    }

    /// <summary>A célula está dentro do limite ou a até <paramref name="reach"/> células dele.</summary>
    private static bool Near(CityBounds bounds, CellCoord cell, int reach) =>
        cell.X >= bounds.Origin.X - reach && cell.X < bounds.Origin.X + bounds.Width + reach
        && cell.Y >= bounds.Origin.Y - reach && cell.Y < bounds.Origin.Y + bounds.Height + reach;

    /// <summary>#263: quem está no turno de trabalho (fora do mapa) não é desenhado; #788: na barraca da feira, sim; #296: a pé até o carro ou ao volante na rota, também.</summary>
    private bool InSight(Npc npc) => npc.IsAlive && (World.Careers is null || !LivingWorld.Simulation.Objects.FairGround.OutOfSight(World, npc) || LivingWorld.Simulation.Objects.DailyCar.OnRoad(World, npc) || LivingWorld.Simulation.Transit.TransitRides.OnMap(World, npc));

    private ScopedNpc ScopedOf(Npc npc)
    {
        CellCoord? relocation = npc.Household is { } home && World.FindHousehold(home)?.PendingRelocationCity is { } destination
            ? World.FindCity(destination)?.Location : null;
        var bounds = BoundsOf(npc.City);
        // #468: quem está numa barraca da feira está no largo, ainda que o motor o tenha posto na saída do mapa, além do limite da cidade
        bool insideCity = bounds is { } known && (NpcScopeResolver.Resolve(npc, known).Kind == NpcScopeKind.City
            || LivingWorld.Simulation.Objects.FairGround.StallOf(World, npc) is not null || LivingWorld.Simulation.Objects.DailyCar.OnRoad(World, npc) || LivingWorld.Simulation.Transit.TransitRides.OnMap(World, npc)); // #1418: ao volante, até a borda do mapa
        return new ScopedNpc(npc, relocation, bounds is not null, insideCity);
    }

    private List<ScopedNpc> Scoped(CityId? only)
    {
        var scoped = new List<ScopedNpc>();
        var npcs = only is { } city ? World.AliveNpcIndex.LivingIn(city) : World.Npcs;
        for (int i = 0; i < npcs.Count; i++)
            if (InSight(npcs[i])) scoped.Add(ScopedOf(npcs[i]));

        // Mesma ordem da projeção anterior (por id); a lista do motor já vem assim, ordenar só quando não vier.
        for (int i = 1; i < scoped.Count; i++)
            if (scoped[i - 1].Npc.Id.Value > scoped[i].Npc.Id.Value)
            {
                scoped.Sort((a, b) => a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
                break;
            }
        return scoped;
    }

    public long PopulationOf(CityId city)
    {
        World.AliveNpcIndex.LivingIn(city); // liga o índice por cidade: a conta passa a ser dos moradores dela, não dos vivos do mundo
        if (!_population.TryGetValue(city, out long population)) _population[city] = population = CityPopulationQuery.Population(World, city);
        return population;
    }

    public bool IsDeliveringWater(NpcId npc) => _deliveringWater.Contains(npc.Value);

    /// <summary>O visual do NPC, montado uma vez por tick mesmo quando ele aparece em dois escopos (quem muda de cidade).</summary>
    public NpcVisual NpcVisualOf(in ScopedNpc scoped, Func<ScopeProjectionFrame, ScopedNpc, NpcVisual?, NpcVisual> build)
    {
        long id = scoped.Npc.Id.Value;
        if (_npcVisuals.TryGetValue(id, out var cached)) return cached;
        var visual = build(this, scoped, _previousVisuals?.GetValueOrDefault(id));
        _npcVisuals[id] = visual;
        return visual;
    }

    /// <summary>Estado dos prédios visíveis do escopo, reaproveitando o do tick anterior quando nada mudou (AD-172).</summary>
    public IReadOnlyList<BuildingStateVisual> BuildingStates(IReadOnlyList<Building> visible)
    {
        var states = ObservableProjector.BuildingStates(
            Observable, visible, _previousBuildingStates is { } previous ? id => previous.GetValueOrDefault(id) : null);
        foreach (var state in states) _buildingStates[state.BuildingId] = state;
        return states;
    }

    /// <summary>Processos de material em andamento: não dependem do escopo, montados uma vez.</summary>
    public List<ProcessVisual> ResourceProcesses => _resourceProcesses ??= World.ResourceProcesses
        .Where(process => process.Status == ProcessStatus.InProgress)
        .OrderBy(process => process.Id.Value)
        .Select(process =>
        {
            var snapshot = ResourceProcessPresentation.ToProcess(World, process);
            return new ProcessVisual(
                snapshot.Id, snapshot.Kind, snapshot.TargetId, snapshot.Progress, snapshot.DescriptorKey,
                Quality: null, snapshot.RemainingHours, snapshot.Location)
            { ResourceId = process.Output.Id, ResourceName = Observable.Names.Resource(process.Output.Id) };
        }).ToList();

    /// <summary>Lavouras como processo: não dependem do escopo, montadas uma vez.</summary>
    public List<ProcessVisual> CropProcesses => _cropProcesses ??= World.CropBatches
        .Where(crop => crop.Status != CropStatus.Harvested)
        .OrderBy(crop => crop.Id.Value)
        .Select(crop =>
        {
            var snapshot = ResourceProcessPresentation.ToCrop(World, crop);
            return new ProcessVisual(
                snapshot.Id, snapshot.Kind, snapshot.TargetId, snapshot.Progress, snapshot.DescriptorKey,
                Quality: null, snapshot.RemainingHours, snapshot.Location)
            { ResourceId = crop.CropResourceId, ResourceName = Observable.Names.Resource(crop.CropResourceId) };
        }).ToList();

    public Dictionary<CityId, CityDensityVisual> Densities => _densities ??= ObservableProjector.Densities(World, Npcs);

    public IReadOnlyList<FaunaGroupVisual> FaunaGroups => _faunaGroups ??= ObservableProjector.FaunaGroups(World);
}

/// <summary>Um NPC vivo e onde ele está: destino de mudança da casa (se houver), se a cidade dele tem limites e se está dentro deles.</summary>
public readonly record struct ScopedNpc(Npc Npc, CellCoord? Relocation, bool HasCityBounds, bool InsideCity)
{
    public bool InCity(CityId city) => HasCityBounds && InsideCity && Npc.City == city;

    public bool InWorld => Relocation is not null || (HasCityBounds && !InsideCity);
}
