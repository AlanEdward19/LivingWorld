using System.Reflection;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Api.Packs;

/// <summary>Uma primitiva de poder: <see cref="Prefix"/> é o começo do token, <see cref="Format"/> o token inteiro com os campos entre
/// <c>&lt;&gt;</c>, <see cref="Kind"/> é <c>effect</c> ou <c>cost</c>, <see cref="Target"/> quem sofre. <see cref="Keys"/>: para o campo que só
/// aceita nomes do motor, os nomes aceitos.</summary>
public sealed record PowerPrimitiveResponse(
    string Mechanic, string Prefix, string Format, string Kind, bool Signed, string Target, IReadOnlyDictionary<string, IReadOnlyList<string>> Keys);

/// <summary>Um campo de <c>Genetics</c> de um poder herdável. <see cref="Default"/> nulo = opcional sem valor; <see cref="Values"/>: as escolhas.</summary>
public sealed record PowerGeneticsFieldResponse(string Name, string Type, object? Default, IReadOnlyList<string>? Values);

public sealed record PowerPrimitivesResponse(IReadOnlyList<PowerPrimitiveResponse> Primitives, IReadOnlyList<PowerGeneticsFieldResponse> Genetics);

/// <summary>#64, só leitura: <c>GET /authoring/extraordinary/primitives</c>, tudo o que um poder em dado pode usar. Sai do registro de mecânicas
/// (<see cref="ExtraordinaryPrimitiveCatalog"/>) e de <see cref="PowerGenetics"/> por reflexão: mecânica nova aparece sem mexer aqui. Não lê o mundo.</summary>
public static partial class PowerPrimitivesEndpoints
{
    private static readonly Lazy<PowerPrimitivesResponse> Catalog = new(() => Build(ExtraordinaryMechanicRegistry.Default));

    public static void MapPowerPrimitivesEndpoints(this WebApplication app) =>
        app.MapGet("/authoring/extraordinary/primitives", () => Catalog.Value);

    public static PowerPrimitivesResponse Build(ExtraordinaryMechanicRegistry registry) => new(
        [.. ExtraordinaryPrimitiveCatalog.Describe(registry).Select(info => new PowerPrimitiveResponse(
            info.Mechanic, info.Head, info.Format, info.Kind == ExtraordinaryMechanicKind.Cost ? "cost" : "effect", info.SignedMagnitude, info.Target,
            KeysOf(registry, info)))],
        GeneticsFields());

    /// <summary>Os nomes que o motor conhece. Só entra na resposta o que o próprio validador da primitiva aceita no lugar do campo.</summary>
    private static readonly IReadOnlyList<string> EngineNames =
        [.. Enum.GetNames<ActionType>(), .. typeof(PersonalityValues).GetProperties().Select(p => char.ToLowerInvariant(p.Name[0]) + p.Name[1..])];

    private static IReadOnlyDictionary<string, IReadOnlyList<string>> KeysOf(ExtraordinaryMechanicRegistry registry, ExtraordinaryPrimitiveInfo info)
    {
        string format = Optional().Replace(info.Format, "$1").Replace("...", "");
        var keys = new SortedDictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        foreach (string field in Field().Matches(format).Select(m => m.Groups[1].Value).Distinct())
        {
            string Token(string value) => Field().Replace(format, m => m.Groups[1].Value == field ? value : "1");
            bool Accepts(string value) => ExtraordinaryPrimitiveCatalog.Validate(registry, Token(value), info.Kind).IsSuccess;
            if (Accepts("nome-que-o-motor-nao-tem")) continue; // campo livre: não há lista de nomes
            var accepted = EngineNames.Where(Accepts).ToList();
            if (accepted.Count > 0) keys[field] = accepted;
        }
        return keys;
    }

    private static IReadOnlyList<PowerGeneticsFieldResponse> GeneticsFields() =>
        [.. typeof(PowerGenetics).GetConstructors().Single(c => c.GetParameters().Length > 1).GetParameters().Select(Describe)];

    private static PowerGeneticsFieldResponse Describe(ParameterInfo parameter)
    {
        var type = Nullable.GetUnderlyingType(parameter.ParameterType) ?? parameter.ParameterType;
        if (type.IsEnum) return new(parameter.Name!, "choice", Enum.GetName(type, parameter.DefaultValue!), Enum.GetNames(type));
        string name = type == typeof(bool) ? "boolean" : type == typeof(int) ? "integer" : "number";
        return new(parameter.Name!, name, parameter.DefaultValue, null);
    }

    [GeneratedRegex("<([^>]+)>")]
    private static partial Regex Field();

    [GeneratedRegex(@"\[([^\]]*)\]")]
    private static partial Regex Optional();
}
