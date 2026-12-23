using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Bloco opcional <c>CultureValues</c> do cenário/período (#115): os campos de <see cref="CultureRules"/>, todos opcionais;
/// lista ausente = a do preset medieval. <c>{}</c> liga a cultura com o preset inteiro; ausente ou <c>"Enabled": false</c>, o mundo
/// é o de antes. Campo desconhecido, eixo, alvo ou evento que não existe e faixa inválida recusam o cenário, citando o campo.</summary>
public static class CultureScenarioBlock
{
    public const string BlockName = "CultureValues";

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    /// <summary>O bloco lido; <see cref="Rules"/> nulo = cultura desligada.</summary>
    public sealed record Block(CultureRules? Rules);

    public static Result<Block> Read(string json)
    {
        if (JsonNode.Parse(json)?[BlockName] is not { } node) return Result<Block>.Ok(new Block(null));
        if (node is not JsonObject) return Result<Block>.Fail($"{BlockName}: deve ser um objeto");
        CultureRules? rules;
        try { rules = node.Deserialize<CultureRules>(Options); }
        catch (JsonException e) { return Result<Block>.Fail($"{BlockName}: {e.Message}"); }
        if (rules is not { Enabled: true }) return Result<Block>.Ok(new Block(null));
        if (rules.Axes is null || rules.Cultures is null || rules.Effects is null || rules.Experiences is null)
            return Result<Block>.Fail($"{BlockName}: lista nula (omita o campo para usar a do preset)");
        var model = CultureModel.Create(rules);
        return model.IsSuccess ? Result<Block>.Ok(new Block(rules)) : Result<Block>.Fail($"{BlockName}.{model.Error}");
    }
}
