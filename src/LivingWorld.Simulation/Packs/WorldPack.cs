using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs;

/// <summary>#106 (ADR-0070): um pacote de mundo lido de <c>pack.json</c>: só dado, nunca script. <see cref="Replaces"/> lista o que ele troca:
/// <c>Lista/id</c> troca o item inteiro, <c>Bloco.campo</c> troca o valor.</summary>
public sealed record WorldPack(
    string Id, int Version, string Name, string Description, IReadOnlyList<string> Requires, IReadOnlyList<string> Replaces, JsonObject Blocks)
{
    public const int CurrentFormat = 1;
    public const int MaxBytes = 1024 * 1024, MaxItems = 2000, MaxPacksPerWorld = 16;

    private static readonly string[] Fields = ["format", "id", "version", "name", "description", "requires", "replaces", "blocks"];
    private static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };

    /// <summary>Lê e confere o arquivo. <paramref name="label"/> é como o erro chama o pacote enquanto o id dele não é conhecido (o nome da pasta).</summary>
    public static Result<WorldPack> Parse(string json, PackBlockRegistry? registry = null, string label = "?")
    {
        registry ??= PackBlockRegistry.Default;
        if (System.Text.Encoding.UTF8.GetByteCount(json) > MaxBytes) return Fail(label, $"maior que o limite de {MaxBytes / 1024} KiB");
        JsonObject root;
        try
        {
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
        if (Text(root["name"])?.Trim() is not { Length: >= 1 and <= 60 } name) return Fail(label, "name: texto de 1 a 60 caracteres");
        string description = "";
        if (root["description"] is not null)
        {
            if (Text(root["description"])?.Trim() is not { Length: <= 300 } about) return Fail(label, "description: texto de até 300 caracteres");
            description = about;
        }

        if (!Texts(root["requires"], out var requires) || requires.Any(r => !PackIds.IsValid(r))) return Fail(label, "requires: lista de ids de pacote, sem repetir");
        if (requires.Contains(id)) return Fail(label, "requires: o pacote não pode exigir a si mesmo");
        if (!Texts(root["replaces"], out var replaces)) return Fail(label, "replaces: lista de textos (\"Lista/id\" ou \"Bloco.campo\"), sem repetir");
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
        return Result<WorldPack>.Ok(new WorldPack(id, version, name, description, requires, replaces, blocks));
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
        if (node is not JsonArray array) return false;
        foreach (var item in array)
            if (Text(item) is { Length: > 0 } text && !list.Contains(text)) list.Add(text);
            else return false;
        return true;
    }

    internal static Result<WorldPack> Fail(string label, string error) => Result<WorldPack>.Fail(Error(label, error));

    internal static string Error(string label, string error) => $"pacote '{label}': {error}";
}

/// <summary>Um pacote aplicado ao mundo, como fica no mundo salvo: só o rótulo. O conteúdo já está nas regras e nos catálogos do próprio mundo.</summary>
public sealed record AppliedPack(string Id, int Version, string Name);
