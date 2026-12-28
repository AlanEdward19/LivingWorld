using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>#162: lê um bloco de regra do cenário campo a campo, com os mesmos nomes do mundo salvo. O que o bloco não traz fica como estava; um
/// objeto muda só os campos dele, um dicionário só as chaves dele, uma lista entra inteira. <c>"Preset": "PreIndustrial"</c> parte de um padrão que a
/// regra já tem com esse nome. Chave que começa com <c>_</c> é comentário. Campo desconhecido, de tipo errado ou fora da faixa falha pelo caminho.</summary>
internal static class RuleReader
{
    /// <summary>As conversões do save, sem perdoar campo que não existe nem obrigatório que falta.</summary>
    private static readonly JsonSerializerOptions Strict = new(WorldSnapshot.SnapshotJsonOptions)
    {
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
    };

    /// <summary>Padrões com nome que moram fora do tipo da regra.</summary>
    private static readonly Type[] PresetHolders = [typeof(LivingWorld.Domain.Health.DiseasePresets), typeof(LivingWorld.Domain.Ontogeny.OntogenyDefaults)];

    /// <summary>Validadores que moram fora do tipo da regra.</summary>
    private static readonly Type[] Validators =
    [
        typeof(WorldRulesScenarioLoader), typeof(LivingWorld.Domain.Cosmos.CosmosValidation), typeof(LivingWorld.Domain.Astronomy.PlanetAstronomy),
        typeof(LivingWorld.Domain.Tectonics.PlanetTectonics), typeof(LivingWorld.Domain.Health.DiseaseProfileCheck),
    ];

    /// <summary>Campos em que o negativo tem sentido, embora o padrão seja zero ou mais.</summary>
    private static readonly HashSet<string> Signed = new(StringComparer.Ordinal) { "ColdSensitivityPerC", "LatitudeDeg", "GuardProfessionId", "BaseMinGain" };

    /// <summary><paramref name="defaults"/> com os campos de <paramref name="given"/> no lugar; devolve o erro com o caminho do campo.</summary>
    /// <param name="allowNull">Nulo desliga o que a regra aceita ausente; falso = nulo é erro (o bloco <c>Crime</c> desliga por <c>Enabled</c>).</param>
    public static string? Merge(Type type, object? defaults, JsonObject given, string path, out object? merged, bool allowNull = true)
    {
        merged = null;
        if (given["Preset"] is { } preset)
        {
            if (preset is not JsonValue named || !named.TryGetValue(out string? word) || Preset(type, word) is not { } start)
                return $"{path}.Preset: use um de {string.Join(", ", Presets(type).Select(p => p.Name).Order(StringComparer.Ordinal))}";
            defaults = start;
        }

        defaults ??= Standard(type);
        if (defaults is null) return Parse(type, given, path, out merged) ?? Invalid(type, merged!, path);

        var node = JsonSerializer.SerializeToNode(defaults, type, WorldSnapshot.SnapshotJsonOptions)!.AsObject();
        var fields = Fields(type);
        foreach (var (name, value) in given)
        {
            if (name.StartsWith('_') || name == "Preset") continue;
            string at = $"{path}.{name}";
            if (!fields.TryGetValue(name, out var field)) return $"{at}: campo desconhecido";
            string key = JsonName(field);
            if (value is null)
            {
                if (!allowNull || !Nullable(field)) return $"{at}: valor inválido";
                node[key] = null;
                continue;
            }

            if (IsPart(field.PropertyType))
            {
                if (value is not JsonObject inner) return $"{at}: objeto inválido";
                if (Merge(field.PropertyType, field.GetValue(defaults), inner, at, out var child, allowNull) is { } wrong) return wrong;
                node[key] = JsonSerializer.SerializeToNode(child, field.PropertyType, WorldSnapshot.SnapshotJsonOptions);
                continue;
            }

            if (Parse(field.PropertyType, WithoutRemoved(value), at, out var parsed) is { } bad) return bad;
            if (OutOfRange(type, name, parsed, field.GetValue(defaults)) is { } range) return $"{at}: {range}";
            if (value is JsonObject entries && node[key] is JsonObject standing) // dicionário: só as chaves dadas; nulo tira a chave
                foreach (var (entry, item) in entries)
                    if (item is null) standing.Remove(entry);
                    else standing[entry] = item.DeepClone();
            else
                node[key] = value.DeepClone();
        }

        merged = JsonSerializer.Deserialize(node, type, WorldSnapshot.SnapshotJsonOptions)!;
        return Invalid(type, merged, path);
    }

    private static JsonNode WithoutRemoved(JsonNode value) =>
        value is JsonObject entries && entries.Any(e => e.Value is null)
            ? new JsonObject(entries.Where(e => e.Value is not null).Select(e => KeyValuePair.Create(e.Key, (JsonNode?)e.Value!.DeepClone()))) : value;

    /// <summary>O valor inteiro (lista, dicionário, número) no tipo dado.</summary>
    public static string? Parse(Type type, JsonNode value, string path, out object? parsed)
    {
        parsed = null;
        try
        {
            parsed = JsonSerializer.Deserialize(value, type, Strict);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or FormatException or OverflowException or ArgumentException)
        {
            return $"{path}{(e as JsonException)?.Path?.TrimStart('$')}: valor inválido";
        }

        if (parsed is null) return $"{path}: valor inválido";
        if (parsed is IEnumerable items and not string)
            foreach (var item in items)
                if (item is not null && IsPart(item.GetType()) && Invalid(item.GetType(), item, path) is { } wrong) return wrong;
        return null;
    }

    /// <summary>Os campos que o bloco pode mudar, pelo nome no código e pelo nome no save.</summary>
    public static IReadOnlyDictionary<string, PropertyInfo> Fields(Type type)
    {
        var fields = new Dictionary<string, PropertyInfo>(StringComparer.Ordinal);
        var built = type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.Name!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if ((!property.CanWrite && !built.Contains(property.Name)) || property.GetCustomAttribute<JsonIgnoreAttribute>() is { Condition: JsonIgnoreCondition.Always }) continue;
            fields[property.Name] = property;
            fields.TryAdd(JsonName(property), property);
        }

        return fields;
    }

    /// <summary>Uma regra dentro da regra (muda campo a campo), não um valor nem uma coleção.</summary>
    public static bool IsPart(Type type) =>
        type.IsClass && type.Namespace?.StartsWith("LivingWorld.", StringComparison.Ordinal) == true && !typeof(IEnumerable).IsAssignableFrom(type);

    private static string JsonName(PropertyInfo property) => property.GetCustomAttribute<JsonPropertyNameAttribute>()?.Name ?? property.Name;

    private static bool Nullable(PropertyInfo property) =>
        System.Nullable.GetUnderlyingType(property.PropertyType) is not null
        || (!property.PropertyType.IsValueType && new NullabilityInfoContext().Create(property).WriteState == NullabilityState.Nullable);

    private static IEnumerable<(string Name, Func<object?> Value)> Presets(Type type) =>
        PresetHolders.Prepend(type).SelectMany(holder => holder.GetMembers(BindingFlags.Public | BindingFlags.Static)).Select(member => member switch
        {
            PropertyInfo p when p.PropertyType == type => (p.Name, () => p.GetValue(null)),
            FieldInfo f when f.FieldType == type => (f.Name, () => f.GetValue(null)),
            _ => (Name: "", Value: (Func<object?>)(() => null)),
        }).Where(p => p.Name.Length > 0);

    private static object? Preset(Type type, string? name) => Presets(type).FirstOrDefault(p => p.Name == name).Value?.Invoke();

    /// <summary>De onde parte um bloco que o mundo ainda não tem: o padrão da regra ou a regra vazia.</summary>
    private static object? Standard(Type type) =>
        Preset(type, "Default") ?? (type.GetConstructor(Type.EmptyTypes) is null ? null : Activator.CreateInstance(type));

    /// <summary>O que vale para todo número de regra: nada negativo (salvo onde o padrão já é), chance e parte até 1, prazo que divide a partir de 1.
    /// O universo tem o próprio validador (ângulo e rotação negativos existem).</summary>
    private static string? OutOfRange(Type type, string name, object? value, object? standard)
    {
        if (value is Enum e) return Enum.IsDefined(e.GetType(), e) ? null : "valor inválido";
        if (value is not (int or long or double) || type.Namespace is "LivingWorld.Domain.Cosmos" or "LivingWorld.Domain.Astronomy" or "LivingWorld.Domain.Tectonics") return null;
        double x = Convert.ToDouble(value, CultureInfo.InvariantCulture);
        double usual = standard is int or long or double ? Convert.ToDouble(standard, CultureInfo.InvariantCulture) : 0;
        if (x < 0 && usual >= 0 && !Signed.Contains(name)) return "não pode ser negativo";
        if (x > 1 && usual <= 1 && (name.EndsWith("Chance", StringComparison.Ordinal) || name.EndsWith("Share", StringComparison.Ordinal))) return "fora de [0,1]";
        if (x < 1 && (name.EndsWith("LifeDays", StringComparison.Ordinal) || name.EndsWith("EveryDays", StringComparison.Ordinal))) return "deve ser >= 1";
        return null;
    }

    /// <summary>A validação que a própria regra já tem: <c>Create</c>, <c>Validate</c>, <c>Invalid</c> ou <c>Problem</c>.</summary>
    private static string? Invalid(Type type, object rules, string path)
    {
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static)
            .Concat(Validators.SelectMany(v => v.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == "Validate"))))
        {
            var parameters = method.GetParameters();
            object?[]? arguments = method.Name switch
            {
                "Create" when method.IsStatic => Arguments(type, rules, parameters),
                "Validate" when method.IsStatic && parameters.Length == 1 && parameters[0].ParameterType == type => [rules],
                "Validate" or "Invalid" or "Problem" when !method.IsStatic && parameters.Length == 0 => [],
                _ => null,
            };
            if (arguments is null) continue;
            var answer = method.Invoke(method.IsStatic ? null : rules, arguments);
            string? wrong = answer is string text ? text
                : answer?.GetType().GetProperty("IsSuccess")?.GetValue(answer) is false ? answer.GetType().GetProperty("Error")!.GetValue(answer) as string : null;
            if (wrong is null) continue;
            // algumas regras já dizem o próprio nome, com ou sem o bloco de fora na frente (Players.Dead.Hours)
            string own = path[(path.LastIndexOf('.') + 1)..] + ".", field = wrong.Split(':')[0];
            int at = field.StartsWith(own, StringComparison.Ordinal) ? 0 : field.IndexOf("." + own, StringComparison.Ordinal) + 1;
            return $"{path}.{(at > 0 || field.StartsWith(own, StringComparison.Ordinal) ? wrong[(at + own.Length)..] : wrong)}";
        }

        return null;
    }

    private static object?[]? Arguments(Type type, object rules, ParameterInfo[] parameters)
    {
        var arguments = new object?[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            var parameter = parameters[i];
            var property = type.GetProperty(parameter.Name!, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
            if (property is not null && parameter.ParameterType.IsAssignableFrom(property.PropertyType)) arguments[i] = property.GetValue(rules);
            else if (parameter.HasDefaultValue) arguments[i] = parameter.DefaultValue;
            else return null;
        }

        return arguments;
    }
}
