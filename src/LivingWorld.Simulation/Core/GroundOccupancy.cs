using System.Collections;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Core;

/// <summary>As células tidas por ocupadas durante um passo do relógio (#153): as que tinham gente no começo dele, lidas de <see cref="AliveNpcIndex.OccupiedAtMark"/>, com o que os passos
/// deste tick mudaram por cima. Responde o mesmo que o conjunto com a posição de todos os vivos que a decisão montava a cada hora, sem percorrer quem não acordou.</summary>
public sealed class GroundOccupancy : IEnumerable<CellCoord>
{
    private readonly Dictionary<CellCoord, bool> _changed = [];
    private AliveNpcIndex? _people;

    /// <summary>Começa outro tick com quem está em <paramref name="people"/> (depois de <see cref="AliveNpcIndex.MarkOccupancy"/>).</summary>
    internal void Restart(AliveNpcIndex people)
    {
        _changed.Clear();
        _people = people;
    }

    public bool Contains(CellCoord cell) =>
        _changed.TryGetValue(cell, out bool occupied) ? occupied : _people is not null && _people.OccupiedAtMark(cell);

    public void Add(CellCoord cell) => _changed[cell] = true;

    /// <summary>Quem estava em <paramref name="cell"/> saiu: ela conta como livre, mesmo com mais gente nela (como sempre foi).</summary>
    public void Remove(CellCoord cell) => _changed[cell] = false;

    /// <summary>As células que os passos do tick ocuparam (para o literal de coleção; as do começo do tick não entram).</summary>
    public IEnumerator<CellCoord> GetEnumerator() => _changed.Where(c => c.Value).Select(c => c.Key).GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
