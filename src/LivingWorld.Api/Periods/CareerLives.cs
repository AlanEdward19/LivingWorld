using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Api.Periods;

/// <summary>#1435: uma vida que se pode jogar num período de Modo carreira: quem é (o <c>Name</c> de um membro de <c>AuthoredHouseholds</c>), em que
/// fase, e o que só ela sabe. É texto e ponto de partida; o que acontece depois sai da simulação.</summary>
public sealed record CareerLife(string Id, string Person, string Phase, string Text, string Secret, IReadOnlyList<string> Dilemmas);

/// <summary>O bloco <c>Presentation.Lives</c> do período. <c>Members</c> diz o que muda nos membros nesta fase da vida (a idade, o ofício…), pelo nome
/// deles: assim a infância e a vida adulta usam o mesmo mapa. Formato em <c>docs/domain/campaigns.md</c>.</summary>
public static class CareerLives
{
    public static IReadOnlyList<CareerLife>? Of(JsonObject? presentation)
    {
        if (presentation?["Lives"] is not JsonArray lives) return null;
        var read = lives.OfType<JsonObject>().Select(l => new CareerLife(Text(l, "Id"), Text(l, "Person"), Text(l, "Phase"), Text(l, "Text"), Text(l, "Secret"),
            [.. (l["Dilemmas"] as JsonArray ?? []).OfType<JsonValue>().Select(d => d.TryGetValue(out string? text) ? text : "").Where(d => d != "")])).ToList();
        return read.Count > 0 ? read : null;
    }

    /// <summary>Por que o bloco não serve, dizendo o campo; ou nulo.</summary>
    public static string? Problem(string scenarioJson)
    {
        if (!scenarioJson.Contains("\"Lives\"", StringComparison.Ordinal) || JsonNode.Parse(scenarioJson) is not JsonObject root || root["Presentation"] is not JsonObject shown
            || shown["Lives"] is not { } node) return null;
        const string At = "Presentation.Lives";
        if (node is not JsonArray { Count: > 0 } lives) return $"{At}: deve ser uma lista não vazia";
        var names = Members(root).Select(m => Text(m, "Name")).ToList();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < lives.Count; i++)
        {
            if (lives[i] is not JsonObject life) return $"{At}[{i}]: deve ser um objeto";
            if (Text(life, "Id") is not { Length: > 0 } id || !ids.Add(id)) return $"{At}[{i}].Id: obrigatório e sem repetir";
            if (names.Count(n => n == Text(life, "Person")) != 1) return $"{At}[{i}].Person: '{Text(life, "Person")}' tem de ser o nome de um só membro de AuthoredHouseholds";
            if (life["Members"] is null) continue;
            if (life["Members"] is not JsonObject changes) return $"{At}[{i}].Members: deve ser um objeto por nome de membro";
            foreach (var (name, change) in changes)
            {
                if (names.Count(n => n == name) != 1) return $"{At}[{i}].Members: '{name}' tem de ser o nome de um só membro de AuthoredHouseholds";
                if (change is not JsonObject fields) return $"{At}[{i}].Members.{name}: deve ser um objeto";
                if (fields.ContainsKey("Name") || fields.ContainsKey("Spouse")) return $"{At}[{i}].Members.{name}: o nome e o casamento não mudam com a fase da vida";
            }
        }
        return null;
    }

    /// <summary>O cenário com as mudanças da vida escolhida; o mesmo texto quando ela não muda ninguém. Vida desconhecida é erro.</summary>
    public static (string Json, string? Error) Apply(string scenarioJson, string? lifeId)
    {
        if (Problem(scenarioJson) is { } problem) return (scenarioJson, problem);
        if (string.IsNullOrEmpty(lifeId)) return (scenarioJson, null);
        var root = JsonNode.Parse(scenarioJson)!.AsObject();
        if (Find(root, lifeId) is not { } life) return (scenarioJson, $"lifeId: este mundo não tem a vida '{lifeId}'");
        if (life["Members"] is not JsonObject { Count: > 0 } changes) return (scenarioJson, null);
        foreach (var (name, change) in changes)
        {
            var member = Members(root).First(m => Text(m, "Name") == name);
            foreach (var (field, value) in change!.AsObject())
                if (value is null) member.Remove(field);
                else member[field] = value.DeepClone();
        }
        return (root.ToJsonString(), null);
    }

    /// <summary>A pessoa em quem o jogador entra: a da vida escolhida ou, sem escolha, a da primeira vida; sem o bloco, a primeira da primeira família.
    /// <paramref name="world"/> acabou de ser montado e ainda não andou.</summary>
    public static long? StartOf(WorldState world, string scenarioJson, string? lifeId)
    {
        var root = JsonNode.Parse(scenarioJson)?.AsObject();
        string? name = root is null ? null : Text(Find(root, lifeId), "Person") is { Length: > 0 } chosen ? chosen : Members(root).Select(m => Text(m, "Name")).FirstOrDefault();
        if (string.IsNullOrEmpty(name)) return null;
        // As famílias declaradas nascem por último, na ordem em que o cenário as escreve: a pessoa é a daquele lugar, e nunca um sorteado de mesmo nome.
        var members = Members(root!).ToList();
        long id = world.NextNpcId - members.Count + members.FindIndex(m => Text(m, "Name") == name);
        return world.FindNpc(new(id)) is { } person && (person.Name == name || person.Name.StartsWith(name + " ", StringComparison.Ordinal)) ? id : null; // o motor pode juntar o sobrenome
    }

    /// <summary>#1442: quem é a pessoa da vida com que este mundo começou? Vale também no mundo já andado e salvo antes: a família declarada nasce junta e em ordem,
    /// e um morador sorteado de mesmo nome não tem os parentes nos números vizinhos. Mais de um só quando o nome não basta para distinguir.</summary>
    public static IReadOnlyList<long> LivesIn(WorldState world, string scenarioJson, string? lifeId)
    {
        if (JsonNode.Parse(scenarioJson) is not JsonObject root) return [];
        string name = Text(Find(root, lifeId), "Person") is { Length: > 0 } person ? person : Members(root).Select(m => Text(m, "Name")).FirstOrDefault() ?? "";
        var names = (root["AuthoredHouseholds"] as JsonArray ?? []).OfType<JsonObject>().Select(h => (h["Members"] as JsonArray ?? []).OfType<JsonObject>().Select(m => Text(m, "Name")).ToList())
            .FirstOrDefault(h => h.Contains(name));
        if (names is null || name == "") return [];
        int at = names.IndexOf(name);
        bool Named(Npc npc, string? as_) => npc.Name == as_ || npc.Name.StartsWith(as_ + " ", StringComparison.Ordinal); // o motor pode juntar o sobrenome
        return world.Npcs.Where(n => Named(n, name) && n.Id.Value - at is var first && first >= 0 && first + names.Count <= world.NextNpcId // um parente que faltaria nos números não morreu: nunca nasceu
            && Enumerable.Range(0, names.Count).All(i => world.FindNpc(new(first + i)) is not { } member || Named(member, names[i]))).Select(n => n.Id.Value).ToList();
    }

    /// <summary>A vida com que o mundo começa: a pedida ou, sem escolha, a primeira; nulo se o cenário não declara vidas.</summary>
    public static string? IdOf(string scenarioJson, string? lifeId) =>
        JsonNode.Parse(scenarioJson) is JsonObject root && Text(Find(root, lifeId), "Id") is { Length: > 0 } id ? id : null;

    private static JsonObject? Find(JsonObject root, string? lifeId)
    {
        var lives = ((root["Presentation"] as JsonObject)?["Lives"] as JsonArray ?? []).OfType<JsonObject>();
        return string.IsNullOrEmpty(lifeId) ? lives.FirstOrDefault() : lives.FirstOrDefault(l => Text(l, "Id") == lifeId);
    }

    private static IEnumerable<JsonObject> Members(JsonObject root) =>
        (root["AuthoredHouseholds"] as JsonArray ?? []).OfType<JsonObject>().SelectMany(h => (h["Members"] as JsonArray ?? []).OfType<JsonObject>());

    private static string Text(JsonObject? block, string key) => block?[key] is JsonValue value && value.TryGetValue(out string? text) ? text.Trim() : "";
}
