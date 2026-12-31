using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Snapshot;

/// <summary>O mundo serializado uma vez por gravação (#156): cada propriedade persistível (pública, sem
/// <see cref="EphemeralAttribute"/>, em ordem de nome) vai a UTF-8 num buffer do pool e é lida como documento. Daí saem o
/// bloco completo, o diff e os dois hashes, sem montar <c>JsonNode</c> nem serializar o mundo três vezes. Os bytes de cada
/// valor são os que o serializador escreve, os mesmos que a árvore de <see cref="WorldSnapshot.BuildPersistentTree"/> e os
/// hashes escreviam: o formato e os hashes não mudam. Propriedade canônica fria (regras, catálogos, o mapa) sai dos bytes
/// que o cache do hash canônico já guarda, com documento, trecho codificado e impressão também guardados.
/// Depois de <see cref="Freeze"/> nada mais é lido do mundo: o resto do trabalho pode correr noutra thread enquanto o mundo
/// segue, e sai do tick congelado.</summary>
internal sealed class WorldJsonCapture : IDisposable
{
    /// <summary>Compacto e com o codificador do serializador do snapshot: o texto que <c>ToJsonString</c> escreveria.</summary>
    internal static readonly JsonWriterOptions WriterOptions = new()
    {
        Encoder = WorldSnapshot.SnapshotJsonOptions.Encoder,
        SkipValidation = true,
    };

    private sealed record Meta(
        PropertyInfo Property, byte[] HashPrefix, bool Ephemeral, bool Canonical, bool Volatile, bool OmitsNull, bool Cacheable);

    private static readonly Meta[] Metas = WorldSnapshot.ReflectedProperties.Select(p => new Meta(
        p, Encoding.UTF8.GetBytes($"\"{p.Name}\":"),
        p.GetCustomAttribute<EphemeralAttribute>() is not null,
        p.GetCustomAttribute<CanonicalAttribute>() is not null,
        p.GetCustomAttribute<VolatileAttribute>() is not null,
        WorldSnapshot.OmitsNull(p),
        p.GetCustomAttribute<CanonicalAttribute>() is not null && IncrementalHasher.IsCacheable(p.Name))).ToArray();

    private static readonly int NpcsIndex = Array.FindIndex(Metas, static m => m.Property.Name == nameof(WorldState.Npcs));

    private const byte Absent = 0, InPersistent = 1, InExtra = 2, InCache = 3, Omitted = 4;

    private readonly WorldState _world;
    private readonly PooledBufferWriter _persistent = new(1 << 20);
    private readonly Utf8JsonWriter _writer;
    private PooledBufferWriter? _extra;
    private readonly byte[] _where = new byte[Metas.Length];
    private readonly int[] _start = new int[Metas.Length], _length = new int[Metas.Length];
    private readonly CachedProperty?[] _cached = new CachedProperty?[Metas.Length];
    private readonly JsonDocument?[] _documents = new JsonDocument?[Metas.Length];
    private readonly Npc[] _npcs;
    private readonly SnapshotWorkMeter? _meter;
    private KeyValuePair<string, JsonElement>[]? _properties;
    private CachedProperty?[]? _artifacts;
    private Dictionary<Npc, JsonElement>? _npcElements;

    private WorldJsonCapture(WorldState world, SnapshotWorkMeter? meter)
    {
        _world = world;
        _meter = meter;
        Tick = world.CurrentDate.TotalHours;
        _npcs = [.. world.Npcs];
        _writer = new Utf8JsonWriter(_persistent, WriterOptions);
        var cache = world.CanonicalHashCache;
        for (int i = 0; i < Metas.Length; i++)
        {
            var meta = Metas[i];
            if (meta.Ephemeral) continue;
            var value = meta.Property.GetValue(world);
            if (value is null && meta.OmitsNull) { _where[i] = Omitted; continue; }

            if (meta.Cacheable && cache.TryGetPropertyBytes(meta.Property.Name, out var bytes))
            {
                Cache(i, bytes);
                continue;
            }

            Serialize(i, value, _persistent, WorldSnapshot.SnapshotJsonOptions);
            _where[i] = InPersistent;
            if (meta.Cacheable)
            {
                bytes = ValueOf(i).ToArray();
                cache.StorePropertyBytes(meta.Property.Name, bytes);
                Cache(i, bytes);
            }
        }
    }

    private void Cache(int i, byte[] bytes)
    {
        string name = Metas[i].Property.Name;
        var cache = _world.CanonicalHashCache;
        if (!cache.TryGetPropertyArtifacts(name, out var cached) || !ReferenceEquals(cached.Bytes, bytes))
        {
            cached = new CachedProperty(bytes);
            cache.StorePropertyArtifacts(name, cached);
        }

        _cached[i] = cached;
        _where[i] = InCache;
    }

    public static WorldJsonCapture Of(WorldState world, SnapshotWorkMeter? meter = null) => new(world, meter);

    /// <summary>Lê do mundo o que ainda falta para os dois hashes (as propriedades efêmeras). Daqui em diante a captura não
    /// toca mais no mundo nem no cache dele.</summary>
    public WorldJsonCapture Freeze()
    {
        for (int i = 0; i < Metas.Length; i++)
            if (_where[i] == Absent && Metas[i].Canonical) SerializeExtra(i, WorldSnapshot.SnapshotJsonOptions);
        t_npcSource = this;
        try
        {
            for (int i = 0; i < Metas.Length; i++)
                if (_where[i] == Absent && Metas[i].Volatile) SerializeExtra(i, NpcReuseOptions);
        }
        finally
        {
            t_npcSource = null;
        }

        _npcElements = null; // só servia à serialização acima; solta as pessoas
        return this;
    }

    /// <summary>O tick congelado.</summary>
    public long Tick { get; }

    public WorldState World => _world;

    /// <summary>As propriedades persistíveis em ordem, cada valor lido como documento; valem enquanto a captura não for
    /// descartada. Propriedade fria reaproveita o documento do cache.</summary>
    public IReadOnlyList<KeyValuePair<string, JsonElement>> Properties
    {
        get
        {
            if (_properties is null) ParseProperties();
            return _properties!;
        }
    }

    /// <summary>Em paralelo a <see cref="Properties"/>: os derivados em cache de cada propriedade fria, nulo nas outras.</summary>
    public IReadOnlyList<CachedProperty?> Artifacts
    {
        get
        {
            if (_artifacts is null) ParseProperties();
            return _artifacts!;
        }
    }

    private void ParseProperties()
    {
        var properties = new List<KeyValuePair<string, JsonElement>>(Metas.Length);
        var artifacts = new List<CachedProperty?>(Metas.Length);
        for (int i = 0; i < Metas.Length; i++)
        {
            if (_where[i] is not (InPersistent or InCache)) continue;
            properties.Add(new(Metas[i].Property.Name, ElementOf(i)));
            artifacts.Add(_cached[i]);
        }

        _artifacts = [.. artifacts];
        _properties = [.. properties];
    }

    private JsonElement ElementOf(int i) => _cached[i] is { } cached
        ? cached.Element
        : (_documents[i] ??= JsonDocument.Parse(_persistent.WrittenMemory.Slice(_start[i], _length[i]))).RootElement;

    /// <summary>Hash canônico: SHA-256 do objeto <c>{"Nome":valor,...}</c> das propriedades canônicas, em ordem de nome.
    /// Exige a captura congelada (<see cref="Freeze"/>).</summary>
    public string CanonicalHash() => HashOf(static m => m.Canonical);

    /// <summary>Hash volátil. NPC que as propriedades efêmeras listam (<c>AliveNpcIndex</c>, <c>NpcWakeBatch</c>) foi copiado
    /// do texto dos NPCs persistidos em vez de serializado de novo.</summary>
    public string VolatileHash() => HashOf(static m => m.Volatile);

    /// <summary>Hash volátil sem captura: só as propriedades voláteis, serializadas uma a uma.</summary>
    public static string VolatileHashOf(WorldState world)
    {
        using var buffer = new PooledBufferWriter();
        using var writer = new Utf8JsonWriter(buffer, WriterOptions);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData("{"u8);
        bool first = true;
        foreach (var meta in Metas)
        {
            if (!meta.Volatile) continue;
            var value = meta.Property.GetValue(world);
            if (value is null && meta.OmitsNull) continue;
            if (!first) sha.AppendData(","u8);
            first = false;
            sha.AppendData(meta.HashPrefix);
            buffer.Clear();
            writer.Reset(buffer);
            JsonSerializer.Serialize(writer, value, meta.Property.PropertyType, WorldSnapshot.SnapshotJsonOptions);
            writer.Flush();
            sha.AppendData(buffer.WrittenSpan);
        }

        sha.AppendData("}"u8);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private string HashOf(Func<Meta, bool> filter)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        sha.AppendData("{"u8);
        bool first = true;
        for (int i = 0; i < Metas.Length; i++)
        {
            if (!filter(Metas[i])) continue;
            if (_where[i] == Absent) throw new InvalidOperationException($"{Metas[i].Property.Name}: hash de captura não congelada");
            if (_where[i] == Omitted) continue;
            if (!first) sha.AppendData(","u8);
            first = false;
            sha.AppendData(Metas[i].HashPrefix);
            sha.AppendData(ValueOf(i));
            _meter?.Add(Metas[i].Property.Name, ValueOf(i).Length);
        }

        sha.AppendData("}"u8);
        return Convert.ToHexStringLower(sha.GetHashAndReset());
    }

    private ReadOnlySpan<byte> ValueOf(int i) => _where[i] switch
    {
        InCache => _cached[i]!.Bytes,
        InPersistent => _persistent.WrittenSpan.Slice(_start[i], _length[i]),
        _ => _extra!.WrittenSpan.Slice(_start[i], _length[i]),
    };

    private void Serialize(int i, object? value, PooledBufferWriter target, JsonSerializerOptions options)
    {
        _writer.Reset(target);
        int start = target.WrittenCount;
        JsonSerializer.Serialize(_writer, value, Metas[i].Property.PropertyType, options);
        _writer.Flush();
        _start[i] = start;
        _length[i] = target.WrittenCount - start;
        _meter?.Add(Metas[i].Property.Name, _length[i]);
    }

    private void SerializeExtra(int i, JsonSerializerOptions options)
    {
        var meta = Metas[i];
        var value = meta.Property.GetValue(_world);
        if (value is null && meta.OmitsNull) { _where[i] = Omitted; return; }

        _extra ??= new PooledBufferWriter(1 << 16);
        Serialize(i, value, _extra, options);
        _where[i] = InExtra;
    }

    private bool TryGetNpcElement(Npc npc, out JsonElement element)
    {
        if (_npcElements is null)
        {
            _npcElements = new Dictionary<Npc, JsonElement>(_npcs.Length, ReferenceEqualityComparer.Instance);
            var array = _where[NpcsIndex] is InPersistent or InCache ? ElementOf(NpcsIndex) : default;
            if (array.ValueKind == JsonValueKind.Array && array.GetArrayLength() == _npcs.Length)
            {
                int k = 0;
                foreach (var item in array.EnumerateArray()) _npcElements[_npcs[k++]] = item;
            }
        }

        return _npcElements.TryGetValue(npc, out element);
    }

    [ThreadStatic] private static WorldJsonCapture? t_npcSource;

    private static readonly JsonSerializerOptions NpcReuseOptions = CreateNpcReuseOptions();

    private static JsonSerializerOptions CreateNpcReuseOptions()
    {
        var options = new JsonSerializerOptions(WorldSnapshot.SnapshotJsonOptions);
        options.Converters.Add(new NpcReuseConverter());
        return options;
    }

    /// <summary>NPC já presente nas propriedades persistidas sai com os bytes que o serializador escreveu lá; o resto (ou
    /// fora de uma captura) é serializado normalmente.</summary>
    private sealed class NpcReuseConverter : JsonConverter<Npc>
    {
        public override Npc Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException("só escrita");

        public override void Write(Utf8JsonWriter writer, Npc value, JsonSerializerOptions options)
        {
            if (t_npcSource is { } source && source.TryGetNpcElement(value, out var element))
                writer.WriteRawValue(JsonMarshal.GetRawUtf8Value(element), skipInputValidation: true);
            else
                JsonSerializer.Serialize(writer, value, WorldSnapshot.SnapshotJsonOptions);
        }
    }

    /// <summary>O texto do snapshot inteiro, dos bytes já copiados: não lê o mundo nem o que o cache dele guarda por derivar.</summary>
    public string Text()
    {
        using var text = new MemoryStream(_persistent.WrittenMemory.Length * 2);
        text.WriteByte((byte)'{');
        for (int i = 0; i < Metas.Length; i++)
        {
            if (_where[i] is not (InPersistent or InCache)) continue;
            if (text.Length > 1) text.WriteByte((byte)',');
            text.Write(Metas[i].HashPrefix);
            text.Write(_cached[i] is { } cached ? cached.Bytes : _persistent.WrittenMemory.Slice(_start[i], _length[i]).Span);
        }

        text.WriteByte((byte)'}');
        return Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length);
    }

    public void Dispose()
    {
        foreach (var document in _documents) document?.Dispose();
        Array.Clear(_documents);
        _properties = null;
        _artifacts = null;
        _npcElements = null;
        _writer.Dispose();
        _extra?.Dispose();
        _persistent.Dispose();
    }
}
