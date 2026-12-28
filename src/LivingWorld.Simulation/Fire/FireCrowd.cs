using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: a foto de um passo do incêndio, montada uma vez para todos os focos e só com fogo aceso: quem está onde (por quadro de
/// células e por prédio), quem já atende, os prédios e as lavouras maduras por quadro. Sem ela cada foco percorria a cidade inteira.</summary>
internal sealed class FireCrowd
{
    internal readonly record struct Body(Npc Npc, CellCoord At, long? Inside);

    private const int Side = 32;
    private readonly WorldState _world;
    private readonly List<Body> _all = [];
    private readonly Dictionary<(int, int), List<int>> _near = [];
    private readonly Dictionary<long, List<int>> _inside = [];
    private readonly List<int> _found = [];
    private Dictionary<long, List<Household>>? _homes;
    private Dictionary<(int, int), List<int>>? _buildings, _crops;
    private List<CropBatch>? _ripe;
    private readonly List<Building> _standing = [];

    /// <summary>Quem já atende algum foco, e os corpos de jogador.</summary>
    public List<Npc> Held { get; } = [];
    public List<Npc> Players { get; } = [];

    public FireCrowd(WorldState world)
    {
        _world = world;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (CareerWork.IsAway(world, npc)) continue; // fora do mapa
            if (Fires.Holds(npc)) Held.Add(npc);
            if (npc.ControllerId is not null) Players.Add(npc);
            bool walking = npc.CurrentAction == ActionType.Travel; // já saiu de onde a posição guardada diz
            _all.Add(new Body(npc, PlayerGround.PoseOf(world, npc), walking ? null : PlayerGround.InsideBuilding(world, npc)));
        }

        _all.Sort(static (a, b) => a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        for (int i = 0; i < _all.Count; i++)
        {
            Put(_near, _all[i].At, i);
            if (_all[i].Inside is { } building) (_inside.TryGetValue(building, out var list) ? list : _inside[building] = []).Add(i);
        }
    }

    /// <summary>Quem está a até <paramref name="cells"/> do retângulo (o quadro inteiro: quem chama mede a distância), em ordem de id.</summary>
    public IEnumerable<Body> Near((int X0, int Y0, int X1, int Y1) box, double cells) => Take(_near, box, cells).Select(i => _all[i]);

    public IEnumerable<Body> InsideOf(long building) =>
        _inside.TryGetValue(building, out var list) ? list.Select(i => _all[i]).Where(b => b.Inside == building) : [];

    /// <summary>Passou a atender um foco neste passo: já não está parado dentro de casa.</summary>
    public void Left(Npc npc)
    {
        Held.Add(npc);
        Away(npc);
    }

    public void Away(Npc npc)
    {
        int low = 0, high = _all.Count - 1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            long id = _all[mid].Npc.Id.Value;
            if (id == npc.Id.Value) { _all[mid] = _all[mid] with { Inside = null }; return; }
            if (id < npc.Id.Value) low = mid + 1; else high = mid - 1;
        }
    }

    public List<Household> HomesOf(Building building)
    {
        if (_homes is null)
        {
            _homes = [];
            foreach (var household in _world.Households)
                if (household.Dwelling is { } d) (_homes.TryGetValue(d.Value, out var list) ? list : _homes[d.Value] = []).Add(household);
        }

        return _homes.GetValueOrDefault(building.Id.Value) ?? [];
    }

    /// <summary>Os prédios de pé cujo canto está a até <paramref name="cells"/>, na ordem do mundo.</summary>
    public IEnumerable<Building> BuildingsNear((int X0, int Y0, int X1, int Y1) box, double cells)
    {
        if (_buildings is null)
        {
            _buildings = [];
            foreach (var building in _world.Buildings)
            {
                if (building is not { Position: { } at, UnderWork: null }) continue;
                Put(_buildings, at, _standing.Count);
                _standing.Add(building);
            }
        }

        return Take(_buildings, box, cells).Select(i => _standing[i]).Where(b => b.UnderWork is null && _world.FindBuilding(b.Id) is not null); // o que caiu neste mesmo passo já não está lá
    }

    /// <summary>As lavouras que pegam fogo a até <paramref name="cells"/>, na ordem do mundo.</summary>
    public IEnumerable<CropBatch> CropsNear((int X0, int Y0, int X1, int Y1) box, double cells)
    {
        if (_crops is null)
        {
            _crops = [];
            _ripe = [];
            foreach (var crop in _world.ActiveCropBatches)
            {
                if (Fires.FuelOf(_world, crop) <= 0) continue;
                Put(_crops, crop.Plot, _ripe.Count);
                _ripe.Add(crop);
            }
        }

        return Take(_crops, box, cells).Select(i => _ripe![i]);
    }

    private static void Put(Dictionary<(int, int), List<int>> grid, CellCoord at, int index)
    {
        var key = (at.X / Side, at.Y / Side);
        (grid.TryGetValue(key, out var list) ? list : grid[key] = []).Add(index);
    }

    /// <summary>Os índices dos quadros que o alcance toca, do menor para o maior (a ordem dos sorteios).</summary>
    private int[] Take(Dictionary<(int, int), List<int>> grid, (int X0, int Y0, int X1, int Y1) box, double cells)
    {
        int reach = (int)Math.Ceiling(cells);
        _found.Clear();
        for (int y = (box.Y0 - reach) / Side - 1; y <= (box.Y1 + reach) / Side; y++)
            for (int x = (box.X0 - reach) / Side - 1; x <= (box.X1 + reach) / Side; x++)
                if (grid.TryGetValue((x, y), out var list)) _found.AddRange(list);
        _found.Sort();
        return [.. _found];
    }
}
