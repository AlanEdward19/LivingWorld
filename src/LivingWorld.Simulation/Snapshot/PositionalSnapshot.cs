using System.Buffers;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Snapshot;

/// <summary>Base de um encadeamento de snapshots: a árvore completa de um instante, contra a qual os diffs seguintes
/// são calculados. Quem persiste a guarda em memória entre uma gravação e outra.</summary>
public sealed class SnapshotBase
{
    internal SnapshotBase(SnapshotFingerprint fingerprint, long tick, WorldState world)
    {
        Fingerprint = fingerprint;
        Tick = tick;
        World = new WeakReference<WorldState>(world);
    }

    internal SnapshotFingerprint Fingerprint { get; }
    public long Tick { get; }
    internal WeakReference<WorldState> World { get; }

    /// <summary>Só vale para o mesmo mundo, em ponto estritamente posterior da linha do tempo (um diff no próprio tick
    /// da base sobrescreveria a base gravada).</summary>
    public bool Fits(WorldState world) =>
        World.TryGetTarget(out var w) && ReferenceEquals(w, world) && world.CurrentDate.TotalHours > Tick;

    /// <summary>A base é da linha-mãe (ADR-0068): um diff no próprio tick dela não a sobrescreve, porque vai para outro ramo.</summary>
    public bool FitsBranch(WorldState world) =>
        World.TryGetTarget(out var w) && ReferenceEquals(w, world) && world.CurrentDate.TotalHours >= Tick;
}

/// <summary>Uma gravação inteira: o bloco (completo ou diff), os dois hashes do mundo e, se o bloco é completo, a base
/// nova para os diffs seguintes.</summary>
public sealed record SnapshotWrite(byte[] Block, string CanonicalHash, string VolatileHash, SnapshotBase? NewBase);

/// <summary>Um mundo congelado num tick, à espera da parte cara da gravação (#156). Congelar roda na thread do relógio;
/// <see cref="Encode"/> trabalha só sobre a cópia, em qualquer thread, uma vez.</summary>
public sealed class FrozenSnapshot : IDisposable
{
    private readonly WorldJsonCapture _capture;
    private readonly SnapshotBase? _deltaBase;
    private readonly SnapshotWorkMeter? _meter;

    internal FrozenSnapshot(WorldJsonCapture capture, SnapshotBase? deltaBase, SnapshotWorkMeter? meter)
    {
        _capture = capture;
        _deltaBase = deltaBase;
        _meter = meter;
    }

    /// <summary>Horas de mundo do tick congelado.</summary>
    public long Tick => _capture.Tick;

    /// <summary>Bloco e hashes do tick congelado. Os hashes correm ao lado do bloco (leem os mesmos bytes, nenhum escreve);
    /// com <paramref name="parallel"/> falso tudo corre nesta thread, para medir.</summary>
    public SnapshotWrite Encode(bool parallel = true)
    {
        (string Canonical, string Volatile) Hashes() => (_capture.CanonicalHash(), _capture.VolatileHash());

        var hashing = parallel ? Task.Run(Hashes) : null;
        SnapshotBase? fresh = null;
        byte[] block;
        try
        {
            block = _deltaBase is null
                ? PositionalSnapshot.EncodeFull(_capture, out fresh, _meter)
                : PositionalSnapshot.EncodeDelta(_capture, _deltaBase, null, _meter);
        }
        catch
        {
            hashing?.ContinueWith(static t => _ = t.Exception, TaskScheduler.Default).Wait(); // não solta os buffers sob o hash
            throw;
        }

        var (canonical, vol) = hashing?.GetAwaiter().GetResult() ?? Hashes();
        return new SnapshotWrite(block, canonical, vol, fresh);
    }

    public void Dispose() => _capture.Dispose();
}

/// <summary>Formato binário posicional v2 do snapshot (door 1): <c>LWSNAP2\0</c>, um byte de tipo (0 base completa,
/// 1 diff sobre uma base) e o corpo do <see cref="PositionalTreeCodec"/>. O hash canônico do mundo não depende do
/// formato: ele é calculado sobre o mundo, nunca sobre os bytes.</summary>
public static class PositionalSnapshot
{
    private static readonly byte[] Magic = "LWSNAP2\0"u8.ToArray();
    private const byte KindFull = 0, KindDelta = 1;

    /// <summary>Bit do byte de tipo que marca corpo comprimido (Brotli). Bloco gravado antes da compressão não o tem e
    /// continua legível: a leitura decide pelo bit, nunca pela versão de quem gravou (AD-127).</summary>
    private const byte CompressedFlag = 0x80;
    private const int BrotliQuality = 4, BrotliWindow = 22;

    public static bool IsPositional(ReadOnlySpan<byte> data) => data.Length > Magic.Length && data[..Magic.Length].SequenceEqual(Magic);

    public static bool IsDelta(ReadOnlySpan<byte> data) => IsPositional(data) && (data[Magic.Length] & ~CompressedFlag) == KindDelta;

    public static byte[] EncodeFull(WorldState world, out SnapshotBase snapshotBase)
    {
        using var capture = WorldJsonCapture.Of(world);
        return EncodeFull(capture, out snapshotBase);
    }

    /// <summary>Diff do mundo atual sobre <paramref name="snapshotBase"/>; <paramref name="dirtyNpcIds"/>, quando dado,
    /// restringe a comparação de NPCs aos sujos (NPCs novos entram sempre).</summary>
    public static byte[] EncodeDelta(WorldState world, SnapshotBase snapshotBase, IReadOnlySet<long>? dirtyNpcIds = null)
    {
        using var capture = WorldJsonCapture.Of(world);
        return EncodeDelta(capture, snapshotBase, dirtyNpcIds);
    }

    /// <summary>Bloco e hashes de uma gravação com o mundo serializado uma vez só: completo quando
    /// <paramref name="deltaBase"/> é nulo, diff sobre ela senão. Mesmos bytes e hashes que <see cref="EncodeFull"/>,
    /// <see cref="EncodeDelta"/>, <see cref="WorldSnapshot.CanonicalHash"/> e <see cref="WorldSnapshot.VolatileHash"/>
    /// chamados um a um (#156).</summary>
    public static SnapshotWrite Write(WorldState world, SnapshotBase? deltaBase)
    {
        using var frozen = Freeze(world, deltaBase);
        return frozen.Encode();
    }

    /// <summary>Copia o mundo do tick atual (texto de cada propriedade) e devolve a gravação por terminar. A parte cara
    /// (<see cref="FrozenSnapshot.Encode"/>) não lê mais o mundo: pode correr noutra thread enquanto o relógio segue, e o
    /// bloco e os hashes são os deste tick.</summary>
    public static FrozenSnapshot Freeze(WorldState world, SnapshotBase? deltaBase) => Freeze(world, deltaBase, null);

    internal static FrozenSnapshot Freeze(WorldState world, SnapshotBase? deltaBase, SnapshotWorkMeter? meter) =>
        new(WorldJsonCapture.Of(world, meter).Freeze(), deltaBase, meter);

    internal static byte[] EncodeFull(WorldJsonCapture capture, out SnapshotBase snapshotBase, SnapshotWorkMeter? meter = null)
    {
        var root = capture.Properties;
        snapshotBase = new SnapshotBase(SnapshotFingerprint.Of(root, capture.Artifacts), capture.Tick, capture.World);
        using var body = new PooledBufferWriter(1 << 20);
        PositionalTreeCodec.EncodeTo(root, body, capture.Artifacts, meter);
        return Wrap(KindFull, body.WrittenSpan);
    }

    internal static byte[] EncodeDelta(
        WorldJsonCapture capture, SnapshotBase snapshotBase, IReadOnlySet<long>? dirtyNpcIds, SnapshotWorkMeter? meter = null)
    {
        using var deltaJson = new PooledBufferWriter();
        SnapshotTreeDiff.Diff(capture.Properties, snapshotBase.Fingerprint, dirtyNpcIds, deltaJson, capture.Artifacts, meter);
        using var delta = JsonDocument.Parse(deltaJson.WrittenMemory);
        using var body = new PooledBufferWriter();
        PositionalTreeCodec.EncodeTo(delta.RootElement, body);
        return Wrap(KindDelta, body.WrittenSpan);
    }

    /// <summary>Reconstrói o mundo de uma linha gravada: bloco completo, ou diff sobre a base que <paramref name="loadBase"/>
    /// entrega pelo tick. Devolve também a base em memória, para o próximo diff continuar a cadeia.</summary>
    public static WorldState Decode(
        byte[] data, long tick, long? baseTick, Func<long, byte[]?> loadBase, out SnapshotBase snapshotBase) =>
        Decode(data, tick, baseTick, loadBase, out snapshotBase, out _);

    /// <summary>O mesmo, e <paramref name="savedHash"/>: nulo, ou, se o mundo foi gravado com regras que já saíram (#175), o hash dele como
    /// estava gravado. O mundo devolvido já é o convertido e tem outro hash.</summary>
    public static WorldState Decode(
        byte[] data, long tick, long? baseTick, Func<long, byte[]?> loadBase, out SnapshotBase snapshotBase, out string? savedHash)
    {
        if (baseTick is null)
        {
            using var text = OpenText(data, KindFull);
            var tree = text.Root();
            savedHash = Scenarios.LegacyTechnology.SavedHashOf(tree);
            var full = WorldSnapshot.FromNode(tree);
            snapshotBase = new SnapshotBase(text.Fingerprint(), tick, full);
            return full;
        }

        var baseData = loadBase(baseTick.Value)
            ?? throw new InvalidDataException($"base do snapshot no tick {baseTick} não encontrada");
        using var baseText = OpenText(baseData, KindFull);
        using var delta = OpenText(data, KindDelta);
        var merged = SnapshotTreeDiff.Apply(baseText.Root(), delta.Root());
        savedHash = Scenarios.LegacyTechnology.SavedHashOf(merged);
        var world = WorldSnapshot.FromNode(merged);
        snapshotBase = new SnapshotBase(baseText.Fingerprint(), baseTick.Value, world);
        return world;
    }

    /// <summary>Abre uma linha derivada (ADR-0068): reconstrói o mundo gravado, com <paramref name="rewrite"/> trocando a identidade dele
    /// (ramo, seed, linhagem) antes de montar. A base devolvida é a <b>da mãe</b>: a primeira gravação da filha é um diff sobre ela, e o
    /// disco só paga pelo que divergiu. <paramref name="converted"/>: a mãe foi gravada com regras que já saíram (#175) e a filha nasce
    /// convertida; a base não serve para ela.</summary>
    public static WorldState DecodeFork(
        byte[] data, long tick, long? baseTick, Func<long, byte[]?> loadBase, Action<JsonObject> rewrite, out SnapshotBase snapshotBase, out bool converted)
    {
        var baseData = baseTick is { } at
            ? loadBase(at) ?? throw new InvalidDataException($"base do snapshot no tick {at} não encontrada")
            : data;
        using var baseText = OpenText(baseData, KindFull);
        using var delta = baseTick is null ? null : OpenText(data, KindDelta);
        var tree = delta is null ? baseText.Root() : SnapshotTreeDiff.Apply(baseText.Root(), delta.Root());
        converted = Scenarios.LegacyTechnology.SavedHashOf(tree) is not null;
        rewrite(tree);
        var world = WorldSnapshot.FromNode(tree);
        snapshotBase = new SnapshotBase(baseText.Fingerprint(), baseTick ?? tick, world);
        return world;
    }

    /// <summary>Uma propriedade do mundo gravado, sem montar o mundo (a linha do tempo de um universo dormente lê só os fatos).</summary>
    public static JsonNode? ReadProperty(byte[] data, long? baseTick, Func<long, byte[]?> loadBase, string name) => ReadTree(data, baseTick, loadBase)[name];

    /// <summary>O mundo gravado como árvore, sem montá-lo: abrir é o que custa, então quem quer mais de uma propriedade abre uma vez só.</summary>
    public static JsonObject ReadTree(byte[] data, long? baseTick, Func<long, byte[]?> loadBase)
    {
        if (baseTick is not { } at) return DecodeTree(data, KindFull);
        var baseData = loadBase(at) ?? throw new InvalidDataException($"base do snapshot no tick {at} não encontrada");
        return SnapshotTreeDiff.Apply(DecodeTree(baseData, KindFull), DecodeTree(data, KindDelta));
    }

    public static WorldState DecodeFull(byte[] data)
    {
        using var text = OpenText(data, KindFull);
        return WorldSnapshot.FromNode(text.Root());
    }

    public static WorldState DecodeDelta(byte[] data, byte[] baseData)
    {
        using var baseText = OpenText(baseData, KindFull);
        using var delta = OpenText(data, KindDelta);
        return WorldSnapshot.FromNode(SnapshotTreeDiff.Apply(baseText.Root(), delta.Root()));
    }

    /// <summary>Corpo do bloco (a árvore no codec posicional), já descomprimido se for o caso.</summary>
    internal static byte[] Body(byte[] data)
    {
        if (!IsPositional(data)) throw new InvalidDataException("magic inválido");
        var body = data.AsSpan(Magic.Length + 1);
        return (data[Magic.Length] & CompressedFlag) != 0 ? Decompress(body) : body.ToArray();
    }

    private static byte[] Body(byte[] data, byte expectedKind)
    {
        var body = Body(data);
        return (data[Magic.Length] & ~CompressedFlag) == expectedKind ? body : throw new InvalidDataException("tipo de snapshot inesperado");
    }

    private static JsonObject DecodeTree(byte[] data, byte expectedKind) => PositionalTreeCodec.Decode(Body(data, expectedKind))!.AsObject();

    /// <summary>A árvore para montar um mundo já (#1303): sem os nós que ninguém abre. Solta-se depois dele.</summary>
    private static PositionalText OpenText(byte[] data, byte expectedKind) => new(Body(data, expectedKind));

    private static byte[] Wrap(byte kind, ReadOnlySpan<byte> body)
    {
        int header = Magic.Length + 1;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(header + BrotliEncoder.GetMaxCompressedLength(body.Length));
        try
        {
            if (!BrotliEncoder.TryCompress(body, buffer.AsSpan(header), out int written, BrotliQuality, BrotliWindow))
                throw new InvalidOperationException("compressão do snapshot falhou");
            Magic.CopyTo(buffer, 0);
            buffer[Magic.Length] = (byte)(kind | CompressedFlag);
            return buffer.AsSpan(0, header + written).ToArray();
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static byte[] Decompress(ReadOnlySpan<byte> compressed)
    {
        using var input = new MemoryStream(compressed.ToArray(), writable: false);
        using var brotli = new BrotliStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream(compressed.Length * 4);
        brotli.CopyTo(output);
        return output.ToArray();
    }
}
