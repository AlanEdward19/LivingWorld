using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: <c>Arcana</c>, o interruptor do mundo mágico. <c>Enabled</c> liga; <c>Names</c> diz de quem são os nomes: <c>seed</c> (padrão), cada mundo com os
/// seus, ou <c>own</c>, os que o cenário e o pacote já escrevem. Os lugares, móveis e bancos de nomes estão em <c>scenarios/catalog/arcana.json</c>.</summary>
public sealed class ArcanaPackBlock : IPackBlock
{
    internal const string Key = "Arcana";

    public string Id => Key;

    public Result<Unit> Validate(JsonObject scenario) => Read(scenario["Arcana"]) is { IsSuccess: false, Error: var error } ? Result<Unit>.Fail(error!) : Result<Unit>.Ok(Unit.Value);

    /// <summary>Ligado, e se os nomes são os do dado.</summary>
    internal static Result<(bool Enabled, bool Own)> Read(JsonNode? node)
    {
        if (node is null) return Result<(bool, bool)>.Ok((false, false));
        if (node is not JsonObject block) return Fail($"{Key}: precisa ser um objeto");
        foreach (var (field, _) in block)
            if (field is not ("Enabled" or "Names")) return Fail($"{Key}.{field}: campo desconhecido");
        bool enabled = false;
        if (block["Enabled"] is { } on && !(on is JsonValue flag && flag.TryGetValue(out enabled))) return Fail($"{Key}.Enabled: verdadeiro ou falso");
        string? names = "seed";
        if (block["Names"] is { } who && !(who is JsonValue text && text.TryGetValue(out names) && names is "seed" or "own")) return Fail($"{Key}.Names: use seed ou own");
        return Result<(bool, bool)>.Ok((enabled, names == "own"));
    }

    private static Result<(bool Enabled, bool Own)> Fail(string error) => Result<(bool, bool)>.Fail(error);
}
