using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cities;

// SPEC_DEVIATION: design.md Tech Decisions prometia 3 records vazios/stub, sem inventar
// comportamento de governo/cultura/tecnologia; a cultura deixou de ser stub na #115. Nenhum critério de
// verificação testa comportamento deles — só existência.

/// <summary>Governo da cidade: stub sem campos comportamentais.</summary>
public sealed record CityGovernment
{
    public static readonly CityGovernment Empty = new();
}

/// <summary>Cultura da cidade (#115). Sem o bloco de cultura no cenário, todo campo é nulo e some do snapshot (hash de antes).
/// <see cref="Values"/>: perfil por eixo, na ordem e unidade de <see cref="Cultures.CultureModel"/>. <see cref="Dominant"/>: a cultura
/// da maioria dos moradores (empate: menor id). <see cref="YearsApart"/>: anos seguidos além do limiar da referência dela.</summary>
public sealed record CityCulture
{
    public static readonly CityCulture Empty = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int[]? Values { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Dominant { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int YearsApart { get; init; }

    /// <summary>O que mais marcou a cidade desde que ela tem este povo: o id do evento e quanto ele empurrou (unidades de
    /// <see cref="Cultures.CultureModel"/>). É a causa da cisão, quando ela vem. Nulo = nada a marcou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? MarkEvent { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int MarkPush { get; init; }
}

/// <summary>Tecnologia da cidade: mesmo stub de <see cref="CityGovernment"/>.</summary>
public sealed record CityTechnology
{
    public static readonly CityTechnology Empty = new();
}
