using System.Buffers;
using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Snapshot;

/// <summary>Codec binário posicional da árvore canônica do snapshot (formato v2): tabela de strings única (chaves e
/// valores aparecem uma vez), inteiros em varint com sinal zigzag, doubles em 8 bytes, array de objetos de mesmas chaves
/// vira tabela (as chaves uma vez, depois os valores coluna a coluna, #522) e array de listas de inteiros também vai por
/// coluna (#1338). Determinístico: mesma árvore, mesmos bytes; decodificar e recodificar devolve os mesmos bytes.</summary>
internal static partial class PositionalTreeCodec
{
    private const byte TagNull = 0, TagFalse = 1, TagTrue = 2, TagInt = 3, TagUInt = 4, TagDouble = 5, TagString = 6,
        TagArray = 7, TagObject = 8, TagTable = 9, TagColumns = 10, TagRows = 11;

    // #522: a tabela era gravada linha a linha (TagTable, que segue legível): a célula do mapa repetia a coordenada, o terreno e a altitude misturados, e o mapa da escala real
    // (265², contra 175²) levava 43% do bloco comprimido. Por coluna, o que se parece fica junto; o inteiro vai como a diferença para o de cima
    private const byte ColumnNodes = 0, ColumnInts = 1, ColumnObjects = 2;

    // #1338: a linha que é só uma lista de inteiros (o fogo de cada casa, a roupa de cada pessoa) também vai por coluna: um byte de tipo por número era metade dela.
    // Linha mais curta não tem as últimas colunas; acima desta largura a lista é gravada como as outras
    private const int MaxRowWidth = 64;

    /// <summary>Codifica uma árvore em memória: vai a texto compacto e é lida como documento (o mesmo caminho de
    /// <see cref="EncodeTo"/>, então os bytes são os mesmos).</summary>
    public static byte[] Encode(JsonNode? root)
    {
        using var json = new PooledBufferWriter();
        using (var writer = new Utf8JsonWriter(json, new JsonWriterOptions { SkipValidation = true }))
        {
            if (root is null) writer.WriteNullValue();
            else root.WriteTo(writer);
        }

        using var document = JsonDocument.Parse(json.WrittenMemory);
        return Encode(document.RootElement);
    }

    public static byte[] Encode(JsonElement root)
    {
        using var body = new PooledBufferWriter();
        EncodeTo(root, body);
        return body.WrittenSpan.ToArray();
    }

    /// <summary>Escreve o corpo codificado de <paramref name="root"/> em <paramref name="body"/>. O resultado depende só da
    /// árvore lógica (chaves, ordem, valores), não de como o texto JSON foi escrito.</summary>
    public static void EncodeTo(JsonElement root, PooledBufferWriter body) => EncodeTo(body, root, null, null);

    /// <summary>Como <see cref="EncodeTo(JsonElement, PooledBufferWriter)"/> para um objeto dado pelas suas propriedades
    /// (cada valor pode vir de um documento próprio): os mesmos bytes que o objeto inteiro daria. Propriedade com
    /// <paramref name="cached"/> não nulo (em paralelo) é codificada uma vez em trecho próprio e depois só emendada.</summary>
    public static void EncodeTo(
        IReadOnlyList<KeyValuePair<string, JsonElement>> rootObject, PooledBufferWriter body,
        IReadOnlyList<CachedProperty?>? cached = null, SnapshotWorkMeter? meter = null) =>
        EncodeTo(body, default, rootObject, cached, meter);

    private static void EncodeTo(
        PooledBufferWriter body, JsonElement root, IReadOnlyList<KeyValuePair<string, JsonElement>>? rootObject,
        IReadOnlyList<CachedProperty?>? cached, SnapshotWorkMeter? meter = null)
    {
        var encoder = new Encoder(rootObject is null ? KeysOf(root, 2) : rootObject.Sum(p => 1 + KeysOf(p.Value, 0)));
        try
        {
            if (rootObject is null) encoder.WriteNode(root);
            else encoder.WriteObject(rootObject, cached, meter);
            encoder.Finish(body);
        }
        finally
        {
            encoder.Dispose();
        }
    }

    /// <summary>Quantas chaves os objetos de fora da árvore têm (até <paramref name="depth"/> níveis abaixo da raiz): os objetos-dicionário,
    /// como Relationships, trazem quase toda string da tabela, e ela nasce desse tamanho em vez de dobrar pelo caminho.</summary>
    private static int KeysOf(JsonElement node, int depth)
    {
        if (node.ValueKind != JsonValueKind.Object) return 0;
        int keys = node.GetPropertyCount();
        if (depth > 0)
            foreach (var property in node.EnumerateObject()) keys += KeysOf(property.Value, depth - 1);
        return keys;
    }

    public static JsonNode? Decode(ReadOnlySpan<byte> data)
    {
        int pos = 0;
        int count = (int)ReadVar(data, ref pos);
        var strings = new string[count];
        for (int i = 0; i < count; i++)
        {
            int len = (int)ReadVar(data, ref pos);
            strings[i] = Encoding.UTF8.GetString(data.Slice(pos, len));
            pos += len;
        }

        return ReadNode(data, ref pos, strings);
    }

    /// <summary>Uma subárvore já codificada, com as referências apontando para a tabela de strings própria dela.</summary>
    internal sealed class Segment(byte[] tree, string[] strings)
    {
        public byte[] Tree { get; } = tree;
        public string[] Strings { get; } = strings;

        public static Segment Of(JsonElement value)
        {
            var encoder = new Encoder();
            try
            {
                encoder.WriteNode(value);
                return encoder.ToSegment();
            }
            finally
            {
                encoder.Dispose();
            }
        }
    }

    /// <summary>Escreve o corpo a partir do documento sem materializar string por chave nem por valor: a tabela de strings
    /// é consultada pelo texto UTF-8 cru (sem escape) convertido na pilha; só string nova vira <see cref="string"/> (#156).</summary>
    private sealed class Encoder : IDisposable
    {
        private readonly Dictionary<string, int> _index;
        private readonly Dictionary<string, int>.AlternateLookup<ReadOnlySpan<char>> _lookup;
        private readonly List<string> _table;
        private readonly PooledBufferWriter _tree = new(1 << 20);

        public Encoder(int expectedKeys = 0)
        {
            int capacity = expectedKeys + expectedKeys / 8; // folga para os valores em texto
            _index = new(capacity, StringComparer.Ordinal);
            _table = new(capacity);
            _lookup = _index.GetAlternateLookup<ReadOnlySpan<char>>();
        }

        public void Dispose() => _tree.Dispose();

        public void Finish(PooledBufferWriter output)
        {
            WriteVar(output, (ulong)_table.Count);
            foreach (var s in _table)
            {
                int len = Encoding.UTF8.GetByteCount(s);
                WriteVar(output, (ulong)len);
                Encoding.UTF8.GetBytes(s, output.GetSpan(len));
                output.Advance(len);
            }

            output.Write(_tree.WrittenSpan);
        }

        private int Intern(string s)
        {
            if (_index.TryGetValue(s, out int i)) return i;
            i = _table.Count;
            _index[s] = i;
            _table.Add(s);
            return i;
        }

        // Cache de mapeamento direto texto cru → índice, para chaves e valores curtos que se repetem (nomes de campo,
        // enums): evita converter para char e consultar o dicionário a cada objeto. Só guarda o que já está na tabela.
        private const int RecentSlots = 1024, RecentMaxLength = 48;
        private readonly byte[] _recentBytes = new byte[RecentSlots * RecentMaxLength];
        private readonly int[] _recentLength = new int[RecentSlots];
        private readonly int[] _recentId = new int[RecentSlots];

        private int InternUtf8(ReadOnlySpan<byte> utf8)
        {
            if (utf8.Length > RecentMaxLength || utf8.Length == 0) return InternUtf8Slow(utf8);

            uint h = 2166136261u;
            foreach (byte b in utf8) h = (h ^ b) * 16777619u;
            int slot = (int)(h & (RecentSlots - 1));
            var stored = _recentBytes.AsSpan(slot * RecentMaxLength, RecentMaxLength);
            if (_recentLength[slot] == utf8.Length && utf8.SequenceEqual(stored[..utf8.Length])) return _recentId[slot];

            int id = InternUtf8Slow(utf8);
            utf8.CopyTo(stored);
            _recentLength[slot] = utf8.Length;
            _recentId[slot] = id;
            return id;
        }

        private int InternUtf8Slow(ReadOnlySpan<byte> utf8)
        {
            char[]? rented = null;
            Span<char> chars = utf8.Length <= 256 ? stackalloc char[256] : (rented = ArrayPool<char>.Shared.Rent(utf8.Length));
            try
            {
                var text = chars[..Encoding.UTF8.GetChars(utf8, chars)];
                if (_lookup.TryGetValue(text, out int i)) return i;
                i = _table.Count;
                var s = new string(text);
                _index[s] = i;
                _table.Add(s);
                return i;
            }
            finally
            {
                if (rented is not null) ArrayPool<char>.Shared.Return(rented);
            }
        }

        public void WriteObject(
            IReadOnlyList<KeyValuePair<string, JsonElement>> properties, IReadOnlyList<CachedProperty?>? cached, SnapshotWorkMeter? meter)
        {
            _tree.WriteByte(TagObject);
            WriteVar(_tree, (ulong)properties.Count);
            for (int i = 0; i < properties.Count; i++)
            {
                var (name, value) = properties[i];
                int start = _tree.WrittenCount;
                WriteVar(_tree, (ulong)Intern(name));
                if (cached?[i] is { } artifacts) Splice(artifacts.Encoded);
                else WriteNode(value);
                meter?.Add(name, _tree.WrittenCount - start);
            }
        }

        /// <summary>Emenda um trecho codificado à parte: as strings dele entram na tabela na ordem em que o trecho as viu
        /// primeiro (a ordem em que <see cref="WriteNode"/> as internaria aqui), e cada referência é renumerada.</summary>
        private void Splice(Segment segment)
        {
            var map = ArrayPool<int>.Shared.Rent(Math.Max(1, segment.Strings.Length));
            try
            {
                for (int k = 0; k < segment.Strings.Length; k++) map[k] = Intern(segment.Strings[k]);
                int pos = 0;
                CopyNode(segment.Tree, ref pos, map);
            }
            finally
            {
                ArrayPool<int>.Shared.Return(map);
            }
        }

        private void CopyNode(ReadOnlySpan<byte> src, ref int pos, int[] map)
        {
            byte tag = src[pos++];
            _tree.WriteByte(tag);
            switch (tag)
            {
                case TagNull or TagFalse or TagTrue: return;
                case TagInt or TagUInt: CopyVar(src, ref pos); return;
                case TagDouble:
                    _tree.Write(src.Slice(pos, 8));
                    pos += 8;
                    return;
                case TagString: WriteVar(_tree, (ulong)map[ReadVar(src, ref pos)]); return;
                case TagArray:
                    {
                        long n = ReadVar(src, ref pos);
                        WriteVar(_tree, (ulong)n);
                        for (long i = 0; i < n; i++) CopyNode(src, ref pos, map);
                        return;
                    }
                case TagObject:
                    {
                        long m = ReadVar(src, ref pos);
                        WriteVar(_tree, (ulong)m);
                        for (long i = 0; i < m; i++)
                        {
                            WriteVar(_tree, (ulong)map[ReadVar(src, ref pos)]);
                            CopyNode(src, ref pos, map);
                        }

                        return;
                    }
                case TagTable:
                    {
                        long rows = ReadVar(src, ref pos), cols = ReadVar(src, ref pos);
                        WriteVar(_tree, (ulong)rows);
                        WriteVar(_tree, (ulong)cols);
                        for (long c = 0; c < cols; c++) WriteVar(_tree, (ulong)map[ReadVar(src, ref pos)]);
                        for (long cell = rows * cols; cell > 0; cell--) CopyNode(src, ref pos, map);
                        return;
                    }
                case TagColumns:
                    {
                        long rows = ReadVar(src, ref pos);
                        WriteVar(_tree, (ulong)rows);
                        CopyColumns(src, ref pos, map, rows);
                        return;
                    }
                case TagRows:
                    {
                        long rows = ReadVar(src, ref pos), numbers = 0;
                        WriteVar(_tree, (ulong)rows);
                        for (long i = 0; i < rows; i++)
                        {
                            long length = ReadVar(src, ref pos);
                            WriteVar(_tree, (ulong)length);
                            numbers += length;
                        }

                        for (; numbers > 0; numbers--) CopyVar(src, ref pos);
                        return;
                    }
                default:
                    throw UnknownFormat("tag", tag);
            }
        }

        private void CopyColumns(ReadOnlySpan<byte> src, ref int pos, int[] map, long rows)
        {
            long columns = ReadVar(src, ref pos);
            WriteVar(_tree, (ulong)columns);
            for (long c = 0; c < columns; c++) WriteVar(_tree, (ulong)map[ReadVar(src, ref pos)]);
            for (long c = 0; c < columns; c++)
            {
                byte kind = src[pos++];
                _tree.WriteByte(kind);
                switch (kind)
                {
                    case ColumnInts:
                        for (long i = 0; i < rows; i++) CopyVar(src, ref pos);
                        break;
                    case ColumnObjects: CopyColumns(src, ref pos, map, rows); break;
                    default:
                        for (long i = 0; i < rows; i++) CopyNode(src, ref pos, map);
                        break;
                }
            }
        }

        private void CopyVar(ReadOnlySpan<byte> src, ref int pos)
        {
            int start = pos;
            while ((src[pos++] & 0x80) != 0) { }
            _tree.Write(src[start..pos]);
        }

        /// <summary>Árvore codificada com tabela de strings própria (só o trecho), pronta para <see cref="Splice"/>.</summary>
        public Segment ToSegment() => new(_tree.WrittenSpan.ToArray(), [.. _table]);

        private int InternName(JsonProperty property)
        {
            var raw = JsonMarshal.GetRawUtf8PropertyName(property);
            return raw.IndexOf((byte)'\\') >= 0 ? Intern(property.Name) : InternUtf8(raw);
        }

        private int InternString(JsonElement value)
        {
            var raw = JsonMarshal.GetRawUtf8Value(value);
            raw = raw[1..^1]; // sem as aspas
            return raw.IndexOf((byte)'\\') >= 0 ? Intern(value.GetString()!) : InternUtf8(raw);
        }

        public void WriteNode(JsonElement node)
        {
            switch (node.ValueKind)
            {
                case JsonValueKind.Null or JsonValueKind.Undefined:
                    _tree.WriteByte(TagNull);
                    return;
                case JsonValueKind.Object:
                    _tree.WriteByte(TagObject);
                    WriteVar(_tree, (ulong)node.GetPropertyCount());
                    foreach (var property in node.EnumerateObject())
                    {
                        WriteVar(_tree, (ulong)InternName(property));
                        WriteNode(property.Value);
                    }

                    return;
                case JsonValueKind.Array:
                    if (IsTable(node)) WriteTable(node);
                    else if (!TryWriteRows(node))
                    {
                        _tree.WriteByte(TagArray);
                        WriteVar(_tree, (ulong)node.GetArrayLength());
                        foreach (var item in node.EnumerateArray()) WriteNode(item);
                    }

                    return;
                case JsonValueKind.True: _tree.WriteByte(TagTrue); return;
                case JsonValueKind.False: _tree.WriteByte(TagFalse); return;
                case JsonValueKind.String:
                    _tree.WriteByte(TagString);
                    WriteVar(_tree, (ulong)InternString(node));
                    return;
                case JsonValueKind.Number:
                    WriteNumber(node);
                    return;
                default:
                    throw new InvalidDataException($"valor JSON inesperado: {node.ValueKind}");
            }
        }

        /// <summary>Tabela: dois ou mais objetos com as mesmas chaves na mesma ordem.</summary>
        private static bool IsTable(JsonElement arr)
        {
            if (arr.GetArrayLength() < 2) return false;
            JsonElement first = default;
            bool hasFirst = false;
            foreach (var row in arr.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object) return false;
                if (!hasFirst) { first = row; hasFirst = true; }
                else if (!SameKeys(first, row)) return false;
            }

            return true;
        }

        private static bool SameKeys(JsonElement first, JsonElement row)
        {
            using var a = first.EnumerateObject().GetEnumerator();
            using var b = row.EnumerateObject().GetEnumerator();
            while (true)
            {
                bool moreA = a.MoveNext(), moreB = b.MoveNext();
                if (moreA != moreB) return false;
                if (!moreA) return true;
                if (!SameName(a.Current, b.Current)) return false;
            }
        }

        /// <summary>Mesmo nome: bytes crus iguais, ou (só se algum tem escape) o nome sem escape igual.</summary>
        private static bool SameName(JsonProperty a, JsonProperty b)
        {
            var ra = JsonMarshal.GetRawUtf8PropertyName(a);
            var rb = JsonMarshal.GetRawUtf8PropertyName(b);
            if (ra.SequenceEqual(rb)) return true;
            if (ra.IndexOf((byte)'\\') < 0 && rb.IndexOf((byte)'\\') < 0) return false;
            return b.NameEquals(a.Name);
        }

        private void WriteTable(JsonElement arr)
        {
            int rows = arr.GetArrayLength();
            var items = ArrayPool<JsonElement>.Shared.Rent(rows);
            try
            {
                int r = 0;
                foreach (var row in arr.EnumerateArray()) items[r++] = row;
                _tree.WriteByte(TagColumns);
                WriteVar(_tree, (ulong)rows);
                WriteColumns(items.AsSpan(0, rows));
            }
            finally
            {
                ArrayPool<JsonElement>.Shared.Return(items, clearArray: true);
            }
        }

        /// <summary>As colunas de objetos de mesmas chaves: quantas, os nomes, e cada uma inteira, de cima para baixo.</summary>
        private void WriteColumns(ReadOnlySpan<JsonElement> items)
        {
            int rows = items.Length, columns = items[0].GetPropertyCount();
            WriteVar(_tree, (ulong)columns);
            foreach (var property in items[0].EnumerateObject()) WriteVar(_tree, (ulong)InternName(property));
            var cells = ArrayPool<JsonElement>.Shared.Rent(rows * columns);
            try
            {
                for (int r = 0; r < rows; r++)
                {
                    int c = 0;
                    foreach (var property in items[r].EnumerateObject()) cells[c++ * rows + r] = property.Value;
                }

                for (int c = 0; c < columns; c++) WriteColumn(cells.AsSpan(c * rows, rows));
            }
            finally
            {
                ArrayPool<JsonElement>.Shared.Return(cells, clearArray: true);
            }
        }

        private void WriteColumn(ReadOnlySpan<JsonElement> cells)
        {
            if (TryWriteInts(cells)) return;
            if (AreObjects(cells))
            {
                _tree.WriteByte(ColumnObjects);
                WriteColumns(cells);
                return;
            }

            _tree.WriteByte(ColumnNodes);
            foreach (var cell in cells) WriteNode(cell);
        }

        private static bool AreObjects(ReadOnlySpan<JsonElement> cells)
        {
            foreach (var cell in cells)
                if (cell.ValueKind != JsonValueKind.Object) return false;
            for (int i = 1; i < cells.Length; i++)
                if (!SameKeys(cells[0], cells[i])) return false;
            return true;
        }

        /// <summary>A coluna só de inteiros: cada um como a diferença para o anterior (zigzag), sem tag. A diferença dá a volta em 64 bits, e a leitura a desfaz igual.</summary>
        private bool TryWriteInts(ReadOnlySpan<JsonElement> cells)
        {
            if (!TryInteger(cells[0], out _)) return false; // quase toda coluna que não é de inteiros sai aqui
            var values = ArrayPool<long>.Shared.Rent(cells.Length);
            try
            {
                for (int i = 0; i < cells.Length; i++)
                    if (!TryInteger(cells[i], out values[i])) return false;
                _tree.WriteByte(ColumnInts);
                long previous = 0;
                for (int i = 0; i < cells.Length; i++)
                {
                    WriteZigzag(unchecked(values[i] - previous));
                    previous = values[i];
                }

                return true;
            }
            finally
            {
                ArrayPool<long>.Shared.Return(values);
            }
        }

        /// <summary>Duas ou mais listas só de inteiros: quantas, o tamanho de cada uma e os números coluna a coluna, cada um como a diferença para o de cima.</summary>
        private bool TryWriteRows(JsonElement arr)
        {
            int rows = arr.GetArrayLength(), width = 0;
            if (rows < 2) return false;
            foreach (var row in arr.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Array) return false; // quase toda lista sai aqui, na primeira
                width = Math.Max(width, row.GetArrayLength());
            }

            if (width is 0 or > MaxRowWidth) return false;
            var values = ArrayPool<long>.Shared.Rent(rows * width);
            var lengths = ArrayPool<int>.Shared.Rent(rows);
            try
            {
                int r = 0;
                foreach (var row in arr.EnumerateArray())
                {
                    int c = 0;
                    foreach (var cell in row.EnumerateArray())
                        if (!TryInteger(cell, out values[c++ * rows + r])) return false;
                    lengths[r++] = c;
                }

                _tree.WriteByte(TagRows);
                WriteVar(_tree, (ulong)rows);
                for (r = 0; r < rows; r++) WriteVar(_tree, (ulong)lengths[r]);
                for (int c = 0; c < width; c++)
                {
                    long previous = 0;
                    for (r = 0; r < rows; r++)
                    {
                        if (lengths[r] <= c) continue;
                        long value = values[c * rows + r];
                        WriteZigzag(unchecked(value - previous));
                        previous = value;
                    }
                }

                return true;
            }
            finally
            {
                ArrayPool<long>.Shared.Return(values);
                ArrayPool<int>.Shared.Return(lengths);
            }
        }

        /// <summary>O número que <see cref="WriteNumber"/> grava como inteiro com sinal.</summary>
        private static bool TryInteger(JsonElement value, out long integer)
        {
            integer = 0;
            if (value.ValueKind != JsonValueKind.Number) return false;
            if (value.TryGetInt64(out integer)) return true;
            if (value.TryGetUInt64(out _)) return false;
            return IsInteger(value.GetDouble(), out integer);
        }

        private void WriteNumber(JsonElement value)
        {
            if (value.TryGetInt64(out long l)) { WriteInt(l); return; }
            if (value.TryGetUInt64(out ulong u)) { _tree.WriteByte(TagUInt); WriteVar(_tree, u); return; }
            WriteDouble(value.GetDouble());
        }

        private void WriteInt(long l)
        {
            _tree.WriteByte(TagInt);
            WriteZigzag(l);
        }

        private void WriteZigzag(long l) => WriteVar(_tree, (ulong)((l << 1) ^ (l >> 63)));

        // inteiro exato cabe em varint e é como o JSON o escreve ("5", não "5.0")
        private static bool IsInteger(double d, out long integer)
        {
            bool exact = d == Math.Floor(d) && Math.Abs(d) < 9e15;
            integer = exact ? (long)d : 0;
            return exact;
        }

        private void WriteDouble(double d)
        {
            if (IsInteger(d, out long integer)) { WriteInt(integer); return; }
            _tree.WriteByte(TagDouble);
            BinaryPrimitives.WriteInt64LittleEndian(_tree.GetSpan(8), BitConverter.DoubleToInt64Bits(d));
            _tree.Advance(8);
        }
    }

    private static void WriteVar(PooledBufferWriter s, ulong v)
    {
        while (v >= 0x80)
        {
            s.WriteByte((byte)(v | 0x80));
            v >>= 7;
        }

        s.WriteByte((byte)v);
    }

    private static long ReadVar(ReadOnlySpan<byte> data, ref int pos)
    {
        ulong result = 0;
        int shift = 0;
        while (true)
        {
            byte b = data[pos++];
            result |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return (long)result;
            shift += 7;
        }
    }

    private static JsonNode? ReadNode(ReadOnlySpan<byte> data, ref int pos, string[] strings)
    {
        byte tag = data[pos++];
        switch (tag)
        {
            case TagNull: return null;
            case TagFalse: return JsonValue.Create(false);
            case TagTrue: return JsonValue.Create(true);
            case TagInt: return JsonValue.Create(ReadZigzag(data, ref pos));
            case TagUInt: return JsonValue.Create((ulong)ReadVar(data, ref pos));
            case TagDouble:
                double d = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(data.Slice(pos, 8)));
                pos += 8;
                return JsonValue.Create(d);
            case TagString: return JsonValue.Create(strings[(int)ReadVar(data, ref pos)]);
            case TagArray:
                int n = (int)ReadVar(data, ref pos);
                var arr = new JsonArray();
                for (int i = 0; i < n; i++) arr.Add(ReadNode(data, ref pos, strings));
                return arr;
            case TagObject:
                int m = (int)ReadVar(data, ref pos);
                var obj = new JsonObject();
                for (int i = 0; i < m; i++)
                {
                    string key = strings[(int)ReadVar(data, ref pos)];
                    obj[key] = ReadNode(data, ref pos, strings);
                }

                return obj;
            case TagTable:
                int rows = (int)ReadVar(data, ref pos);
                int cols = (int)ReadVar(data, ref pos);
                var keys = new string[cols];
                for (int c = 0; c < cols; c++) keys[c] = strings[(int)ReadVar(data, ref pos)];
                var table = new JsonArray();
                for (int r = 0; r < rows; r++)
                {
                    var row = new JsonObject();
                    for (int c = 0; c < cols; c++) row[keys[c]] = ReadNode(data, ref pos, strings);
                    table.Add(row);
                }

                return table;
            case TagColumns:
                return new JsonArray(ReadColumns(data, ref pos, strings, (int)ReadVar(data, ref pos)));
            case TagRows:
                return ReadRows(data, ref pos);
            default:
                throw UnknownFormat("tag", tag);
        }
    }

    /// <summary>#522: o save tem uma forma que este programa não conhece. O caso comum é save novo em programa antigo: a mensagem diz o que fazer.</summary>
    private static InvalidDataException UnknownFormat(string what, int code) => new(
        $"este mundo foi salvo por uma versão mais nova do Living World (ou o arquivo está corrompido): atualize o programa para abri-lo ({what} binária desconhecida: {code})");

    private static long ReadZigzag(ReadOnlySpan<byte> data, ref int pos)
    {
        ulong z = (ulong)ReadVar(data, ref pos);
        return (long)(z >> 1) ^ -(long)(z & 1);
    }

    /// <summary>As listas de inteiros gravadas por coluna, cada uma do seu tamanho.</summary>
    private static JsonArray ReadRows(ReadOnlySpan<byte> data, ref int pos)
    {
        var lengths = new int[(int)ReadVar(data, ref pos)];
        for (int r = 0; r < lengths.Length; r++) lengths[r] = (int)ReadVar(data, ref pos);
        var rows = new JsonArray[lengths.Length];
        for (int r = 0; r < rows.Length; r++) rows[r] = [];
        int width = lengths.Length == 0 ? 0 : lengths.Max();
        for (int c = 0; c < width; c++)
        {
            long value = 0;
            for (int r = 0; r < rows.Length; r++)
            {
                if (lengths[r] <= c) continue;
                value = unchecked(value + ReadZigzag(data, ref pos));
                rows[r].Add(JsonValue.Create(value));
            }
        }

        return new JsonArray(rows);
    }

    /// <summary>Os objetos de uma tabela por coluna, na ordem das linhas e com as chaves na ordem das colunas.</summary>
    private static JsonNode?[] ReadColumns(ReadOnlySpan<byte> data, ref int pos, string[] strings, int rows)
    {
        int columns = (int)ReadVar(data, ref pos);
        var keys = new string[columns];
        for (int c = 0; c < columns; c++) keys[c] = strings[(int)ReadVar(data, ref pos)];
        var objects = new JsonNode?[rows];
        for (int r = 0; r < rows; r++) objects[r] = new JsonObject();
        for (int c = 0; c < columns; c++)
        {
            byte kind = data[pos++];
            switch (kind)
            {
                case ColumnNodes:
                    for (int r = 0; r < rows; r++) ((JsonObject)objects[r]!).Add(keys[c], ReadNode(data, ref pos, strings));
                    break;
                case ColumnInts:
                    long value = 0;
                    for (int r = 0; r < rows; r++)
                    {
                        value = unchecked(value + ReadZigzag(data, ref pos));
                        ((JsonObject)objects[r]!).Add(keys[c], JsonValue.Create(value));
                    }

                    break;
                case ColumnObjects:
                    var inner = ReadColumns(data, ref pos, strings, rows);
                    for (int r = 0; r < rows; r++) ((JsonObject)objects[r]!).Add(keys[c], inner[r]);
                    break;
                default:
                    throw UnknownFormat("coluna", kind);
            }
        }

        return objects;
    }
}
