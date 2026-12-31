using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs;

/// <summary>#106 (ADR-0070): um pacote de mundo lido de <c>pack.json</c>: só dado, nunca script. <see cref="Replaces"/> lista o que ele troca:
/// <c>Lista/id</c> troca o item inteiro, <c>Bloco.campo</c> troca o valor. <see cref="Menu"/> diz onde ele entra ao criar um mundo (#1435):
/// <see cref="Era"/> = uma época a escolher; nulo = um pacote como outro qualquer.</summary>
public sealed record WorldPack(
    string Id, int Version, string Name, string Description, IReadOnlyList<string> Requires, IReadOnlyList<string> Replaces, JsonObject Blocks, string? Menu = null)
{
    public const string Era = "era";

    /// <summary>#1373: as traduções que o pacote traz, por idioma: texto em português → texto traduzido. Só tela: nunca entra no mundo nem no hash.</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Translated { get; init; } = new Dictionary<string, IReadOnlyDictionary<string, string>>();

    public const int MaxLanguages = 8, MaxTranslations = 4000, MaxTranslationText = 1000;

    public const int CurrentFormat = 1;
    public const int MaxBytes = 1024 * 1024, MaxItems = 2000, MaxPacksPerWorld = 16, MaxFieldName = 100;
    public const int MaxReplaceText = 200, MaxReplacesText = 64 * 1024, MaxErrorText = 300, MaxLabelText = 100;

    private static readonly string[] Fields = ["format", "id", "version", "name", "description", "requires", "replaces", "blocks", "texts", "menu"];
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>Lê e confere o arquivo. <paramref name="label"/> é como o erro chama o pacote enquanto o id dele não é conhecido (o nome da pasta).</summary>
    public static Result<WorldPack> Parse(string json, PackBlockRegistry? registry = null, string label = "?")
    {
        registry ??= PackBlockRegistry.Default;
        var utf8 = System.Text.Encoding.UTF8.GetBytes(json);
        if (utf8.Length > MaxBytes) return Fail(label, $"maior que o limite de {MaxBytes / 1024} KiB");
        JsonObject root;
        try
        {
            if (BadText(utf8) is { } bad) return Fail(label, bad);
            if (JsonNode.Parse(json, documentOptions: Strict) is not JsonObject parsed) return Fail(label, "o arquivo precisa ser um objeto JSON");
            root = parsed;
        }
        catch (JsonException e)
        {
            return Fail(label, $"JSON inválido: {e.Message}");
        }

        if (Text(root["id"]) is { } id && PackIds.IsValid(id)) label = id;
        else return Fail(label, $"id: {PackIds.Rule}");
        if (root["format"] is not JsonValue fv || !fv.TryGetValue(out int format)) return Fail(label, "format: inteiro obrigatório");
        if (format != CurrentFormat) return Fail(label, $"format: versão {format} desconhecida (suportada: {CurrentFormat})");
        foreach (var (key, _) in root)
            if (Array.IndexOf(Fields, key) < 0) return Fail(label, $"{key}: campo desconhecido (use {string.Join(", ", Fields)})");
        if (root["version"] is not JsonValue vv || !vv.TryGetValue(out int version) || version < 1) return Fail(label, "version: inteiro maior ou igual a 1");
        if (Text(root["name"])?.Trim() is not { Length: >= 1 and <= 60 } name || name.Any(BreaksLine)) return Fail(label, "name: texto de 1 a 60 caracteres, numa linha só");
        string description = "";
        if (root["description"] is not null)
        {
            if (Text(root["description"])?.Trim() is not { Length: <= 300 } about) return Fail(label, "description: texto de até 300 caracteres");
            description = about;
        }

        if (root["menu"] is not null && Text(root["menu"]) != Era) return Fail(label, $"menu: só \"{Era}\" (o pacote é uma época a escolher ao criar o mundo)");
        if (!Texts(root["requires"], out var requires) || requires.Count >= MaxPacksPerWorld || requires.Any(r => !PackIds.IsValid(r)))
            return Fail(label, $"requires: lista de ids de pacote, sem repetir (até {MaxPacksPerWorld - 1})");
        if (requires.Contains(id)) return Fail(label, "requires: o pacote não pode exigir a si mesmo");
        if (!Texts(root["replaces"], out var replaces)) return Fail(label, "replaces: lista de textos (\"Lista/id\" ou \"Bloco.campo\"), sem repetir (até " + MaxItems + ")");
        if (replaces.Any(r => r.Length > MaxReplaceText) || replaces.Sum(r => r.Length) > MaxReplacesText)
            return Fail(label, $"replaces: textos de até {MaxReplaceText} caracteres, {MaxReplacesText / 1024} mil somados");
        if (root["blocks"] is not JsonObject { Count: > 0 } blocks) return Fail(label, "blocks: objeto com ao menos um bloco");

        foreach (var (key, value) in blocks)
        {
            if (registry.Find(key) is null) return Fail(label, $"blocks.{key}: bloco não suportado ({ScenarioPackBlocks.NotForPacks.GetValueOrDefault(key, "a lista está em docs/domain/packs.md")})");
            if (value is null) return Fail(label, $"blocks.{key}: vazio");
        }

        foreach (var token in replaces)
        {
            var block = registry.Find(token.Split('.', '/')[0]);
            if (block is null || !blocks.ContainsKey(block.Id)) return Fail(label, $"replaces: '{token}' não está em blocks");
            if (!block.Shape.Replaceable) return Fail(label, $"replaces: '{token}': {block.Id} só aceita acréscimo");
        }

        int items = blocks.Sum(b => Count(b.Value));
        if (items > MaxItems) return Fail(label, $"blocks: {items} itens (limite: {MaxItems})");
        if (!Translations(root["texts"], out var texts))
            return Fail(label, $"texts: objeto de idioma (como en_US) para lista de pares [português, tradução], sem repetir (até {MaxLanguages} idiomas, {MaxTranslations} textos de até {MaxTranslationText} caracteres)");
        return Result<WorldPack>.Ok(new WorldPack(id, version, name, description, requires, replaces, blocks, Text(root["menu"])) { Translated = texts });
    }

    private static bool Translations(JsonNode? node, out Dictionary<string, IReadOnlyDictionary<string, string>> texts)
    {
        texts = new(StringComparer.Ordinal);
        if (node is null) return true;
        if (node is not JsonObject { Count: <= MaxLanguages } languages) return false;
        foreach (var (language, value) in languages)
        {
            if (language.Length is < 2 or > 10 || !language.All(c => char.IsAsciiLetter(c) || c == '_')) return false;
            if (value is not JsonArray { Count: <= MaxTranslations } said) return false;
            var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in said)
            {
                if (item is not JsonArray { Count: 2 } pair || Text(pair[0]) is not { Length: > 0 and <= MaxTranslationText } text
                    || Text(pair[1]) is not { Length: > 0 and <= MaxTranslationText } translated || !pairs.TryAdd(text, translated)) return false;
            }

            texts[language] = pairs;
        }

        return true;
    }

    /// <summary>O System.Text.Json só decodifica um texto quando alguém o lê, e aí lança se há meio par substituto solto (<c>"\ud800"</c>). Aqui todos são
    /// lidos uma vez, nomes e valores de qualquer campo: daí para a frente nenhum lança.</summary>
    private static string? BadText(byte[] utf8)
    {
        var reader = new Utf8JsonReader(utf8);
        while (reader.Read())
        {
            if (reader.TokenType is not (JsonTokenType.String or JsonTokenType.PropertyName)) continue;
            try
            {
                if (reader.GetString()!.Length > MaxFieldName && reader.TokenType == JsonTokenType.PropertyName) return $"nome de campo com mais de {MaxFieldName} caracteres";
            }
            catch (InvalidOperationException)
            {
                return $"JSON inválido: texto com caractere Unicode incompleto (byte {reader.TokenStartIndex})";
            }
        }

        return null;
    }

    /// <summary>Um item é cada elemento de lista ou valor solto do pacote, sem entrar nos itens das listas.</summary>
    private static int Count(JsonNode? node) => node switch
    {
        JsonArray array => array.Count,
        JsonObject o => o.Sum(p => Count(p.Value)),
        _ => 1,
    };

    private static string? Text(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static bool Texts(JsonNode? node, out List<string> list)
    {
        list = [];
        if (node is null) return true;
        if (node is not JsonArray { Count: <= MaxItems } array) return false;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in array)
            if (Text(item) is { Length: > 0 } text && seen.Add(text)) list.Add(text);
            else return false;
        return true;
    }

    internal static Result<WorldPack> Fail(string label, string error) => Result<WorldPack>.Fail(Error(label, error));

    /// <summary>A recusa como o jogador a lê: uma linha, com tamanho máximo. O motivo pode citar um texto do próprio arquivo, que não tem por que caber na tela.</summary>
    internal static string Error(string label, string error)
    {
        return $"pacote '{Line(label, MaxLabelText)}': {Line(error, MaxErrorText)}";
    }

    /// <summary>Um texto de fora numa linha só, cortado em <paramref name="max"/> caracteres.</summary>
    internal static string Line(string text, int max = MaxErrorText)
    {
        bool cut = text.Length > max;
        if (cut) text = text[..(max - (char.IsHighSurrogate(text[max - 2]) ? 2 : 1))];
        if (text.Any(BreaksLine)) text = string.Concat(text.Select(c => BreaksLine(c) ? ' ' : c));
        return cut ? text + "…" : text;
    }

    private static bool BreaksLine(char c) => char.IsControl(c) || c is '\u2028' or '\u2029';
}

/// <summary>Um pacote aplicado ao mundo, como fica no mundo salvo: só o rótulo. O conteúdo já está nas regras e nos catálogos do próprio mundo.</summary>
public sealed record AppliedPack(string Id, int Version, string Name);
