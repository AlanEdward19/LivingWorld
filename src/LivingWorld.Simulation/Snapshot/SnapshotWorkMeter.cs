namespace LivingWorld.Simulation.Snapshot;

/// <summary>Trabalho de uma gravação de snapshot por seção do mundo, em bytes que passaram por cada etapa: serializar,
/// resumir (hash), comparar com a base e codificar (#156). Só o sensor passa um medidor; a gravação normal não conta nada.
/// É determinístico, ao contrário do relógio: a mesma gravação do mesmo mundo dá os mesmos números em qualquer máquina.</summary>
internal sealed class SnapshotWorkMeter
{
    private readonly SortedDictionary<string, long> _bytes = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, long> BySection => _bytes;

    public long Total => _bytes.Values.Sum();

    public void Add(string section, long bytes)
    {
        if (bytes == 0) return;
        lock (_bytes) _bytes[section] = _bytes.GetValueOrDefault(section) + bytes; // hash e bloco contam em paralelo
    }
}
