using System.Collections;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Core;

/// <summary>#147 (custo): as células ocupadas no começo do tick, com o que a decisão moveu desde então. Antes era um conjunto refeito todo tick lendo
/// todos os vivos; aqui o que ninguém mexeu sai de <see cref="AliveNpcIndex"/>, e só a célula que mudou no tick tem entrada (<see cref="AliveNpcIndex.OccupancyLog"/>).
/// A resposta é a do conjunto: quem sai libera a célula mesmo que fique alguém nela, e a mudança feita por fora da decisão não aparece no mesmo tick.</summary>
public sealed class TickOccupancy : IEnumerable<CellCoord>
{
    private readonly Dictionary<CellCoord, bool> _changed = [];
    private AliveNpcIndex? _index;

    /// <summary>Começa o tick: a foto é a das células de agora.</summary>
    public void Begin(AliveNpcIndex index)
    {
        _changed.Clear();
        _index = index;
        index.OccupancyLog = _changed;
    }

    /// <summary>Fim do tick: o índice deixa de anotar.</summary>
    public void End()
    {
        if (_index is { } index && ReferenceEquals(index.OccupancyLog, _changed)) index.OccupancyLog = null;
        _index = null;
    }

    public bool Contains(CellCoord cell) => _changed.TryGetValue(cell, out bool occupied) ? occupied : _index?.IsOccupied(cell) ?? false;

    public void Add(CellCoord cell) => _changed[cell] = true;

    public void Remove(CellCoord cell) => _changed[cell] = false;

    /// <summary>As células que a decisão ocupou desde o começo do tick, sem ordem.</summary>
    public IEnumerator<CellCoord> GetEnumerator()
    {
        foreach (var (cell, occupied) in _changed)
            if (occupied) yield return cell;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
