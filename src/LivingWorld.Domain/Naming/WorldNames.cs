using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Naming;

/// <summary>#732: os nomes de tela que o cenário deste mundo declara e o período dele não (ou escreve de outro jeito), por id. Vêm de um
/// pacote ou de um cenário editado na criação. Só apresentação: nenhum sistema decide por eles. Lista nula = nada diferente.</summary>
public sealed record WorldNames(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Professions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? ProfessionsFemale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Skills = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? LocationTypes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? BuildingTypes = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Resources = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<int, string>? Cultures = null)
{
    [JsonIgnore]
    public bool IsEmpty => Professions is null && ProfessionsFemale is null && Skills is null && LocationTypes is null && BuildingTypes is null
        && Resources is null && Cultures is null;
}
