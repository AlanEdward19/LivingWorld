using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#258: fome, sede, sono e social declarados no mesmo bloco <c>Needs</c> das outras necessidades. O corpo as guarda em <c>Npc.*Need</c> e as regras em
/// <see cref="LivingWorld.Domain.Behavior.NeedsRules"/>, como sempre; aqui cada campo da entrada vai para o campo de cenário que essas regras leem. As duas formas dão o mesmo mundo (o mesmo hash)
/// e o cenário usa uma ou outra: o mesmo valor nos dois lugares é recusado.</summary>
public sealed class BuiltinNeeds
{
    /// <summary>Campo da entrada de cada necessidade → campo de raiz que o motor lê.</summary>
    private static readonly (string Need, string Field, string Root)[] Fields =
    [
        ("hunger", "decayPerHour", "HungerDecayPerHour"),
        ("hunger", "mealDeficit", "MealTimeDeficit"),
        ("hunger", "survivalHours", "StarvationSurvivalHours"),
        ("hunger", "sleepFactor", "SleepHungerFactor"),
        ("thirst", "decayPerHour", "ThirstDecayPerHour"),
        ("thirst", "sleepFactor", "SleepThirstFactor"),
        ("sleep", "decayPerHour", "SleepDecayPerHour"),
        ("sleep", "recoverPerHour", "SleepRecoverPerHour"),
        ("sleep", "nightHours", "SleepNightHours"),
        ("social", "decayPerHour", "SocialDecayPerHour"),
    ];

    private readonly List<(string Root, string Path)> _paths = [];
    private readonly List<(string Table, string Need, JsonNode Value)> _start = [];

    /// <summary>Uma entrada que <see cref="Take"/> já leu (só o id sobrou): quem lê o resto do bloco a pula.</summary>
    internal static bool IsTaken(JsonNode? entry) => entry is JsonObject { Count: 1 } o && o["id"] is JsonValue v && v.TryGetValue(out string? id) && NeedIds.IsBuiltin(id);

    /// <summary>Escreve as entradas das quatro de sempre nos campos de raiz de <paramref name="root"/>. Sem nenhuma, não muda nada.
    /// Chamado antes de <c>CatalogExtends</c>: quem as declara é o cenário, nunca um catálogo.</summary>
    public static Result<BuiltinNeeds> Take(JsonObject root)
    {
        var taken = new BuiltinNeeds();
        if (root["Needs"] is not JsonArray needs) return Result<BuiltinNeeds>.Ok(taken);
        var seen = new HashSet<string>();
        for (int i = 0; i < needs.Count; i++)
        {
            if (needs[i] is not JsonObject entry || entry["id"] is not JsonValue v || !v.TryGetValue(out string? id) || !NeedIds.IsBuiltin(id)) continue;
            string at = $"Needs[{i}]";
            if (!seen.Add(id)) return Result<BuiltinNeeds>.Fail($"{at}.id: '{id}' já existe");
            if (IsTaken(entry) && root.ContainsKey(Fields.First(f => f.Need == id).Root)) continue; // já lida: o JSON saiu de HomeLifeLoader.Extend
            if (entry["decayPerHour"] is null) return Result<BuiltinNeeds>.Fail($"{at}.decayPerHour: número maior ou igual a 0");
            foreach (var (field, value) in entry)
                if (field != "id" && taken.Move(root, id, field, value, at) is { } error) return Result<BuiltinNeeds>.Fail(error);
            foreach (var field in entry.Select(f => f.Key).Where(f => f != "id").ToList()) entry.Remove(field); // fica só o id, no lugar: o erro das outras entradas cita o índice que o cenário escreveu
        }

        if (seen.Count > 0 && seen.Count == needs.Count) root.Remove("Needs"); // só as de sempre: o cenário segue sem o catálogo de necessidades da casa
        return Result<BuiltinNeeds>.Ok(taken);
    }

    private string? Move(JsonObject root, string id, string field, JsonNode? value, string at)
    {
        if (field == "variation")
        {
            if (value is not JsonObject variation || variation["jitter"] is not { } jitter || variation.Count != 1)
                return $"{at}.variation: só {{jitter}} ('{id}' varia de pessoa a pessoa no nível de partida)";
            return Start(root, "NeedStartJitter", id, jitter, $"{at}.variation.jitter");
        }

        if (field == "startCurve") return value is null ? $"{at}.startCurve: lista de [hora, nível]" : Start(root, "NeedStartCurve", id, value, $"{at}.startCurve");
        var known = Fields.FirstOrDefault(f => f.Need == id && f.Field == field);
        if (known.Root is null)
            return $"{at}.{field}: '{id}' só aceita {string.Join("|", Fields.Where(f => f.Need == id).Select(f => f.Field))}|variation|startCurve (a linha de urgência das quatro de sempre é UrgencyThreshold)";
        if (value is null) return $"{at}.{field}: valor obrigatório";
        if (root.ContainsKey(known.Root)) return $"{at}.{field}: o cenário já declara {known.Root}; use só um dos dois";
        root[known.Root] = value.DeepClone();
        _paths.Add((known.Root, $"{at}.{field}"));
        return null;
    }

    private string? Start(JsonObject root, string table, string id, JsonNode value, string path)
    {
        if (root[table]?[id] is not null) return $"{path}: o cenário já declara {table}.{id}; use só um dos dois";
        _start.Add((table, id, value.DeepClone()));
        _paths.Add(($"{table}.{id}", path));
        return null;
    }

    /// <summary>O nível de partida de cada uma, por cima do que o catálogo estendido traz (o cenário vence por necessidade). Chamado depois de <c>CatalogExtends</c>.</summary>
    public Result<Unit> ApplyStart(JsonObject root)
    {
        foreach (var (table, id, value) in _start)
        {
            if (root["Needs"] is null) return Result<Unit>.Fail($"{PathOf($"{table}.{id}")}: exige um catálogo de necessidades (CatalogExtends ou outra entrada em Needs)");
            if (root[table] is not JsonObject own) root[table] = own = new JsonObject();
            own[id] = value;
        }

        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>O erro de quem lê o campo de raiz, com o caminho que o cenário escreveu (<c>Needs[0].decayPerHour</c>).</summary>
    public string Explain(string error)
    {
        foreach (var (rootField, path) in _paths)
            if (error.StartsWith(rootField, StringComparison.Ordinal) && error.Length > rootField.Length && (error[rootField.Length] is ':' or '['))
                return path + error[rootField.Length..];
        return error;
    }

    private string PathOf(string rootField) => _paths.First(p => p.Root == rootField).Path;
}
