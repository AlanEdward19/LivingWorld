using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>#162: o bloco opcional <c>Rules</c> do cenário, que alcança toda regra do mundo. A chave é a regra do <see cref="WorldState"/> sem o
/// sufixo (<c>FamilyRules</c> → <c>Family</c>), então regra nova já nasce com leitor. Vale por cima dos blocos próprios do cenário (economia,
/// doença, clima…); ausente, nada muda. Ver <c>docs/domain/scenario-rules.md</c>.</summary>
public sealed class ScenarioRules
{
    public const string BlockId = "Rules";

    /// <summary>As regras que o cenário alcança e o tipo de cada uma.</summary>
    public static readonly IReadOnlyDictionary<string, Type> Known = typeof(WorldState).GetProperties()
        .Where(p => p.Name.EndsWith(BlockId, StringComparison.Ordinal) && p.Name.Length > BlockId.Length)
        .ToDictionary(p => p.Name[..^BlockId.Length], p => p.PropertyType, StringComparer.Ordinal);

    private readonly IReadOnlyDictionary<string, JsonNode> _given;
    private readonly IReadOnlyDictionary<string, object> _code;

    private ScenarioRules(IReadOnlyDictionary<string, JsonNode> given, IReadOnlyDictionary<string, object> code) => (_given, _code) = (given, code);

    /// <summary>Regras prontas em código no lugar das do JSON (o braço de comparação do teste de paridade).</summary>
    internal static ScenarioRules FromCode(IReadOnlyDictionary<string, object> rules) => new(new Dictionary<string, JsonNode>(), rules);

    /// <summary>A regra veio pronta do código: já é inteira, e o que nela é nulo está desligado.</summary>
    internal bool Ready(string rule) => _code.ContainsKey(rule[..^BlockId.Length]);

    /// <summary>O primeiro erro de <see cref="Over{T}"/>, com o caminho do campo.</summary>
    public string? Error { get; private set; }

    public static Result<ScenarioRules> Load(string json)
    {
        JsonNode? block;
        try
        {
            block = JsonNode.Parse(json)?[BlockId];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return Result<ScenarioRules>.Fail($"json: {e.Message}");
        }

        var given = new Dictionary<string, JsonNode>(StringComparer.Ordinal);
        if (block is null) return Result<ScenarioRules>.Ok(new ScenarioRules(given, new Dictionary<string, object>()));
        if (block is not JsonObject rules) return Result<ScenarioRules>.Fail($"{BlockId}: objeto inválido");
        foreach (var (name, value) in rules)
        {
            if (name.StartsWith('_')) continue;
            if (!Known.ContainsKey(name)) return Result<ScenarioRules>.Fail($"{BlockId}.{name}: regra desconhecida");
            if (value is null) return Result<ScenarioRules>.Fail($"{BlockId}.{name}: valor inválido");
            given[name] = value;
        }

        return Result<ScenarioRules>.Ok(new ScenarioRules(given, new Dictionary<string, object>()));
    }

    /// <summary>A regra em vigor: <paramref name="current"/> com o que o cenário declarou por cima. <paramref name="offBy"/> = o bloco que, nulo o
    /// atual, desligou a regra de propósito: mexer nela então é erro, não um jeito de ligar.</summary>
    /// <param name="rule">A propriedade do <see cref="WorldState"/>, com o sufixo.</param>
    public T Over<T>(string rule, T current, string? offBy = null)
    {
        string name = rule[..^BlockId.Length];
        if (_code.TryGetValue(name, out var ready)) return (T)ready;
        if (Error is not null || !_given.TryGetValue(name, out var value)) return current;
        string path = $"{BlockId}.{name}";
        if (current is null && offBy is not null)
        {
            Error = $"{path}: a regra está desligada pelo bloco {offBy}";
            return current;
        }

        object? merged = null;
        Error = !RuleReader.IsPart(typeof(T)) ? RuleReader.Parse(typeof(T), value, path, out merged)
            : value is JsonObject block ? RuleReader.Merge(typeof(T), current, block, path, out merged)
            : $"{path}: objeto inválido";
        return Error is null ? (T)merged! : current;
    }
}
