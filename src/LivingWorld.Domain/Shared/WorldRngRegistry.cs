namespace LivingWorld.Domain.Shared;

/// <summary>Um stream de <see cref="WorldRng"/> por chave, derivado uma única vez da seed raiz.
/// O stream persiste e avança ao longo da run; a raiz nunca é consumida
/// diretamente (só serve de fonte para <see cref="WorldRng.Derive"/>), então adicionar um
/// stream novo não desloca a sequência dos streams já existentes.</summary>
public sealed class WorldRngRegistry
{
    private readonly WorldRng _root;
    private readonly WorldRng? _fortune; // ADR-0068: só numa linha derivada; nula no universo raiz (tudo sai de _root, como sempre)
    private readonly SortedDictionary<string, WorldRng> _streams = new(StringComparer.Ordinal);

    public WorldRngRegistry(ulong seed) => _root = new WorldRng(seed);

    /// <summary>Reconstrói um registry a partir de um snapshot (rehidratação).</summary>
    public WorldRngRegistry(ulong seed, IEnumerable<RngStreamState> streams) : this(seed)
    {
        foreach (var s in streams)
            _streams[s.Key] = new WorldRng(s.State);
    }

    /// <summary>Numa linha derivada (ADR-0068): os streams guardados seguem de onde estavam, a sorte nova sai da seed da linha e o
    /// que é da pessoa sai da seed de origem (<see cref="LivingWorld.Domain.Multiverse.BranchFortune"/>).</summary>
    public WorldRngRegistry(ulong originSeed, ulong branchSeed, IEnumerable<RngStreamState> streams) : this(originSeed, streams) =>
        _fortune = new WorldRng(branchSeed);

    private WorldRng RootFor(string purposeOrKey) =>
        _fortune is not null && LivingWorld.Domain.Multiverse.BranchFortune.Covers(purposeOrKey) ? _fortune : _root;

    public WorldRng Stream(string key)
    {
        if (_streams.TryGetValue(key, out var existing))
            return existing;

        var derived = RootFor(key).Derive(StableHash(key));
        _streams[key] = derived;
        return derived;
    }

    /// <summary>Mesma derivação de <see cref="Stream"/> para uma chave nova, sem guardar o stream: para chaves que nunca
    /// se repetem (trazem o tick, o dia ou o id do evento), em que guardar só fazia o snapshot crescer com a idade do mundo.</summary>
    public WorldRng OneShot(string uniqueKey) => RootFor(uniqueKey).Derive(StableHash(uniqueKey));

    /// <summary>Stream de rolagem única derivado de <c>(seed, purpose, id)</c> sem persistir no
    /// snapshot — mesma sequência inicial que <see cref="Stream"/> produziria.</summary>
    public WorldRng StreamFor(string purpose, long id) =>
        RootFor(purpose).Derive(StableHashOfPurposeAndId(purpose, id));

    /// <summary>O primeiro sorteio do stream de <see cref="StreamFor"/>, sem criar o objeto (AD-167: sorteio único no caminho quente).</summary>
    public double DrawFor(string purpose, long id)
    {
        ulong state = StreamStateFor(purpose, id);
        return WorldRng.NextDouble(ref state);
    }

    /// <summary>Estado inicial do mesmo stream de <see cref="StreamFor"/>, sem alocar (sorteio fixo lido no caminho quente);
    /// avance com <see cref="WorldRng.NextDouble(ref ulong)"/>.</summary>
    public ulong StreamStateFor(string purpose, long id) =>
        RootFor(purpose).DeriveState(StableHashOfPurposeAndId(purpose, id));

    /// <summary>Mesmo valor de <c>StableHash($"{purpose}-{id}")</c>, sem montar a string nem o array de bytes
    /// (chamado por rolagem, em laços quentes). Só o caso ASCII com id não negativo é acelerado; o resto
    /// cai na definição original, que depende da cultura corrente para o sinal.</summary>
    internal static long StableHashOfPurposeAndId(string purpose, long id)
    {
        if (id < 0 || !IsAscii(purpose))
            return StableHash($"{purpose}-{id}");

        ulong hash = 14695981039346656037UL;
        foreach (char c in purpose)
        {
            hash ^= c;
            hash *= 1099511628211UL;
        }

        hash ^= '-';
        hash *= 1099511628211UL;

        Span<char> digits = stackalloc char[20];
        int length = 0;
        ulong value = (ulong)id;
        do
        {
            digits[length++] = (char)('0' + (int)(value % 10));
            value /= 10;
        }
        while (value != 0);

        for (int i = length - 1; i >= 0; i--)
        {
            hash ^= digits[i];
            hash *= 1099511628211UL;
        }

        return unchecked((long)hash);
    }

    private static bool IsAscii(string text)
    {
        foreach (char c in text)
            if (c >= 0x80) return false;
        return true;
    }

    /// <summary>Ordenado por chave — nunca por ordem de inserção/hash de dicionário.</summary>
    public IReadOnlyList<RngStreamState> Snapshot() =>
        _streams.Select(kv => new RngStreamState(kv.Key, kv.Value.State)).ToList();

    /// <summary>Hash FNV-1a de 64 bits: estável entre processos, ao contrário de
    /// <see cref="string.GetHashCode()"/>, que .NET randomiza por processo. Exposto como
    /// <c>internal</c> para código Domain puro sem <see cref="WorldRngRegistry"/> à
    /// mão (ex.: <c>PopulationGenerator</c>, que só recebe um <see cref="WorldRng"/> já
    /// derivado) montar sub-streams nomeados a partir dele, mesma convenção de chave usada
    /// aqui.</summary>
    internal static long StableHash(string key)
    {
        ulong hash = 14695981039346656037UL;
        foreach (byte b in System.Text.Encoding.UTF8.GetBytes(key))
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return unchecked((long)hash);
    }
}
