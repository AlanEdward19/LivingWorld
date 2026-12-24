using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;

namespace LivingWorld.Simulation.Cities.Layout;

/// <summary>O chão de <see cref="CityGround"/> em grade densa (um byte por célula) para a busca de lote (#525): cada candidato pergunta
/// célula a célula se ela é água, rua, planta, passagem ou quintal, e cinco consultas a conjunto por célula eram 97% da criação de um
/// mundo de 5 mil. Cobre a janela em volta das ruas da cidade, não o mapa (o custo não cresce com o mundo); fora dela responde pelos
/// conjuntos. Derivada, nunca persistida: sempre a mesma resposta dos conjuntos.</summary>
internal sealed class LotGrid
{
    public const byte Outside = 1, Wet = 2, Street = 4, Occupied = 8, Passage = 16, Croft = 32, Clearance = 64;

    /// <summary>Folga da janela além das ruas: a maior planta com quintal e recuo.</summary>
    private const int Margin = 24;

    private readonly byte[] _flags;
    private readonly int _x0, _y0, _width, _height;
    private readonly CityGround _ground;

    public WorldMap Map { get; }
    public StreetNetwork Network { get; }

    public LotGrid(CityGround ground, StreetNetwork network, WorldMap map)
    {
        (_ground, Network, Map) = (ground, network, map);
        var (min, max) = network.Extent;
        (_x0, _y0) = (min.X - Margin, min.Y - Margin);
        (_width, _height) = (max.X - min.X + 1 + 2 * Margin, max.Y - min.Y + 1 + 2 * Margin);
        _flags = new byte[_width * _height];
        for (int y = 0, i = 0; y < _height; y++)
            for (int x = 0; x < _width; x++, i++)
                _flags[i] = Terrain(new CellCoord(_x0 + x, _y0 + y));
        foreach (var cell in network.Cells) Mark(cell, Street);
        foreach (var cell in ground.Occupied) Mark(cell, Occupied);
        foreach (var cell in ground.Passages) Mark(cell, Passage);
        foreach (var cell in ground.Crofts) Mark(cell, Croft);
        foreach (var cell in ground.Clearance) Mark(cell, Clearance);
    }

    /// <summary>Tudo o que há na célula (<see cref="Outside"/> = fora do mapa).</summary>
    public byte At(int x, int y)
    {
        int column = x - _x0, row = y - _y0;
        return (uint)column < (uint)_width && (uint)row < (uint)_height ? _flags[row * _width + column] : Beyond(new CellCoord(x, y));
    }

    public void Mark(CellCoord cell, byte flag)
    {
        int column = cell.X - _x0, row = cell.Y - _y0;
        if ((uint)column < (uint)_width && (uint)row < (uint)_height) _flags[row * _width + column] |= flag;
    }

    private byte Terrain(CellCoord cell) =>
        cell.X < 0 || cell.Y < 0 || cell.X >= Map.Width || cell.Y >= Map.Height ? Outside
        : Map.TryGetCell(cell, out var m) && Map.IsBuildable(m) ? (byte)0 : Wet; // #308: encosta em que não se constrói conta como água

    private byte Beyond(CellCoord cell) => (byte)(Terrain(cell)
        | (Network.Contains(cell) ? Street : 0) | (_ground.Occupied.Contains(cell) ? Occupied : 0)
        | (_ground.Passages.Contains(cell) ? Passage : 0) | (_ground.Crofts.Contains(cell) ? Croft : 0)
        | (_ground.Clearance.Contains(cell) ? Clearance : 0));
}
