using System.Buffers;
using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Snapshot;

/// <summary>#1303: o corpo do <see cref="PositionalTreeCodec"/> lido direto para o texto JSON, sem montar a árvore. Cada nó da árvore eram um ou mais objetos pequenos: num mundo de mil pessoas,
/// 200 MB que se jogavam fora logo depois, e a coleta deles parava o jogo. O texto vai em memória alugada, e a árvore que <see cref="Root"/> devolve só cria o nó que alguém abre. Vale enquanto isto não
/// for solto.</summary>
internal sealed class PositionalText : IDisposable
{
    private readonly PooledBufferWriter _json;
    private readonly JsonDocument _document;

    public PositionalText(byte[] body)
    {
        _json = new PooledBufferWriter(Math.Max(1 << 16, body.Length * 8), LooseBuffer.Pool); // o texto costuma ter seis a oito vezes o corpo: sem dobrar pelo caminho
        try
        {
            using (var writer = new Utf8JsonWriter(_json, WorldJsonCapture.WriterOptions)) PositionalTreeCodec.WriteText(body, writer);
            _document = JsonDocument.Parse(_json.WrittenMemory);
        }
        catch
        {
            _json.Dispose();
            throw;
        }
    }

    public JsonObject Root() => JsonObject.Create(_document.RootElement)!;

    /// <summary>As impressões do que foi gravado, mesmo que a árvore já tenha sido mexida.</summary>
    public SnapshotFingerprint Fingerprint() => SnapshotFingerprint.Of([.. _document.RootElement.EnumerateObject().Select(p => new KeyValuePair<string, JsonElement>(p.Name, p.Value))]);

    public void Dispose()
    {
        _document.Dispose();
        _json.Dispose();
    }
}

/// <summary>O último texto lido, guardado só até a próxima coleta: quem abre vários mundos seguidos reaproveita a memória, e um jogo que já abriu o seu não fica com ela presa (#1303).</summary>
internal sealed class LooseBuffer : ArrayPool<byte>
{
    public static LooseBuffer Pool { get; } = new();
    private WeakReference<byte[]>? _last;

    public override byte[] Rent(int minimumLength) =>
        Interlocked.Exchange(ref _last, null) is { } last && last.TryGetTarget(out byte[]? kept) && kept.Length >= minimumLength ? kept : GC.AllocateUninitializedArray<byte>(minimumLength);

    public override void Return(byte[] array, bool clearArray = false) => Volatile.Write(ref _last, new WeakReference<byte[]>(array));
}

/// <summary>A leitura para texto do codec posicional: as mesmas marcas de <see cref="Decode"/>, na mesma ordem.</summary>
internal static partial class PositionalTreeCodec
{
    /// <summary>Escreve em <paramref name="writer"/> o texto da árvore de <paramref name="data"/>, igual ao que <see cref="Decode"/> escreveria.</summary>
    public static void WriteText(ReadOnlySpan<byte> data, Utf8JsonWriter writer)
    {
        int pos = 0;
        var strings = new (int At, int Length)[(int)ReadVar(data, ref pos)];
        for (int i = 0; i < strings.Length; i++)
        {
            int length = (int)ReadVar(data, ref pos);
            strings[i] = (pos, length);
            pos += length;
        }

        WriteText(data, ref pos, strings, writer);
    }

    private static ReadOnlySpan<byte> Word(ReadOnlySpan<byte> data, ref int pos, (int At, int Length)[] strings)
    {
        var (at, length) = strings[(int)ReadVar(data, ref pos)];
        return data.Slice(at, length);
    }

    private static void WriteText(ReadOnlySpan<byte> data, ref int pos, (int At, int Length)[] strings, Utf8JsonWriter writer)
    {
        byte tag = data[pos++];
        switch (tag)
        {
            case TagNull: writer.WriteNullValue(); break;
            case TagFalse: writer.WriteBooleanValue(false); break;
            case TagTrue: writer.WriteBooleanValue(true); break;
            case TagInt: writer.WriteNumberValue(ReadZigzag(data, ref pos)); break;
            case TagUInt: writer.WriteNumberValue((ulong)ReadVar(data, ref pos)); break;
            case TagDouble:
                writer.WriteNumberValue(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(data.Slice(pos, 8))));
                pos += 8;
                break;
            case TagString: writer.WriteStringValue(Word(data, ref pos, strings)); break;
            case TagArray:
                int n = (int)ReadVar(data, ref pos);
                writer.WriteStartArray();
                for (int i = 0; i < n; i++) WriteText(data, ref pos, strings, writer);
                writer.WriteEndArray();
                break;
            case TagObject:
                int m = (int)ReadVar(data, ref pos);
                writer.WriteStartObject();
                for (int i = 0; i < m; i++)
                {
                    writer.WritePropertyName(Word(data, ref pos, strings));
                    WriteText(data, ref pos, strings, writer);
                }

                writer.WriteEndObject();
                break;
            case TagTable:
                int rows = (int)ReadVar(data, ref pos);
                var keys = new int[(int)ReadVar(data, ref pos)];
                for (int c = 0; c < keys.Length; c++) keys[c] = (int)ReadVar(data, ref pos);
                writer.WriteStartArray();
                for (int r = 0; r < rows; r++)
                {
                    writer.WriteStartObject();
                    foreach (int key in keys)
                    {
                        writer.WritePropertyName(data.Slice(strings[key].At, strings[key].Length));
                        WriteText(data, ref pos, strings, writer);
                    }

                    writer.WriteEndObject();
                }

                writer.WriteEndArray();
                break;
            case TagColumns:
                int lines = (int)ReadVar(data, ref pos);
                var columns = OpenColumns(data, ref pos, lines);
                writer.WriteStartArray();
                for (int r = 0; r < lines; r++) WriteLine(data, columns, strings, writer);
                writer.WriteEndArray();
                break;
            case TagRows: WriteRows(data, ref pos, writer); break;
            default: throw UnknownFormat("tag", tag);
        }
    }

    /// <summary>Uma coluna aberta: onde está a próxima célula dela. A tabela vai gravada coluna a coluna, e o texto sai linha a linha.</summary>
    private struct Column
    {
        public int Key, At;
        public byte Kind;
        public long Value;
        public Column[]? Inner;
    }

    private static Column[] OpenColumns(ReadOnlySpan<byte> data, ref int pos, int rows)
    {
        var columns = new Column[(int)ReadVar(data, ref pos)];
        for (int c = 0; c < columns.Length; c++) columns[c].Key = (int)ReadVar(data, ref pos);
        for (int c = 0; c < columns.Length; c++)
        {
            ref var column = ref columns[c];
            column.Kind = data[pos++];
            column.At = pos;
            switch (column.Kind)
            {
                case ColumnNodes:
                    for (int r = 0; r < rows; r++) Skip(data, ref pos);
                    break;
                case ColumnInts:
                    for (int r = 0; r < rows; r++) ReadVar(data, ref pos);
                    break;
                case ColumnObjects: column.Inner = OpenColumns(data, ref pos, rows); break;
                default: throw UnknownFormat("coluna", column.Kind);
            }
        }

        return columns;
    }

    private static void WriteLine(ReadOnlySpan<byte> data, Column[] columns, (int At, int Length)[] strings, Utf8JsonWriter writer)
    {
        writer.WriteStartObject();
        for (int c = 0; c < columns.Length; c++)
        {
            ref var column = ref columns[c];
            writer.WritePropertyName(data.Slice(strings[column.Key].At, strings[column.Key].Length));
            if (column.Kind == ColumnObjects) WriteLine(data, column.Inner!, strings, writer);
            else if (column.Kind == ColumnInts) writer.WriteNumberValue(column.Value = unchecked(column.Value + ReadZigzag(data, ref column.At)));
            else WriteText(data, ref column.At, strings, writer);
        }

        writer.WriteEndObject();
    }

    private static void WriteRows(ReadOnlySpan<byte> data, ref int pos, Utf8JsonWriter writer)
    {
        var (lengths, columns) = OpenRows(data, ref pos);
        writer.WriteStartArray();
        foreach (int length in lengths)
        {
            writer.WriteStartArray();
            for (int c = 0; c < length; c++) writer.WriteNumberValue(columns[c].Value = unchecked(columns[c].Value + ReadZigzag(data, ref columns[c].At)));
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
    }

    private static (int[] Lengths, Column[] Columns) OpenRows(ReadOnlySpan<byte> data, ref int pos)
    {
        var lengths = new int[(int)ReadVar(data, ref pos)];
        int width = 0;
        for (int r = 0; r < lengths.Length; r++) width = Math.Max(width, lengths[r] = (int)ReadVar(data, ref pos));
        var columns = new Column[width];
        for (int c = 0; c < width; c++)
        {
            columns[c].At = pos;
            foreach (int length in lengths)
                if (length > c) ReadVar(data, ref pos);
        }

        return (lengths, columns);
    }

    /// <summary>Passa por cima de um valor inteiro.</summary>
    private static void Skip(ReadOnlySpan<byte> data, ref int pos)
    {
        byte tag = data[pos++];
        switch (tag)
        {
            case TagNull or TagFalse or TagTrue: break;
            case TagInt or TagUInt or TagString: ReadVar(data, ref pos); break;
            case TagDouble: pos += 8; break;
            case TagArray:
                for (int n = (int)ReadVar(data, ref pos); n > 0; n--) Skip(data, ref pos);
                break;
            case TagObject:
                for (int n = (int)ReadVar(data, ref pos); n > 0; n--)
                {
                    ReadVar(data, ref pos);
                    Skip(data, ref pos);
                }

                break;
            case TagTable:
                int rows = (int)ReadVar(data, ref pos), keys = (int)ReadVar(data, ref pos);
                for (int c = 0; c < keys; c++) ReadVar(data, ref pos);
                for (long n = (long)rows * keys; n > 0; n--) Skip(data, ref pos);
                break;
            case TagColumns: OpenColumns(data, ref pos, (int)ReadVar(data, ref pos)); break;
            case TagRows: OpenRows(data, ref pos); break;
            default: throw UnknownFormat("tag", tag);
        }
    }
}
