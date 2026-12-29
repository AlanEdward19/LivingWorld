using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cities;

/// <summary>#184: a água funda e a ponte. Funda é a célula d'água a mais de <paramref name="DeepFromShoreCells"/> passos da margem (sai do mapa,
/// não é campo dele): a pé só se cruza por ponte; a rasa segue sendo vau. A ponte é obra da cidade, como o calçamento: técnica, material,
/// turma paga, quem paga e conserto. Números e fontes em <c>docs/domain/river-crossing.md</c>.</summary>
/// <param name="DeepFromShoreCells">Até quantos passos da margem a água ainda dá pé (0 = toda água corrente é funda).</param>
/// <param name="FordExtraCellsPm">Custo extra de cada célula de vau, em milésimos de célula, no mundo sem a regra de invenção (com ela, vale o dela).</param>
/// <param name="BridgeHoursPerCell">Horas-homem de levantar uma célula de ponte (1,5 m), fora o transporte do material.</param>
/// <param name="MaterialUnitsPerCell">Madeira por célula de ponte (<see cref="StreetRules.HouseMaterialResourceId"/>), comprada se a cidade a vende.</param>
/// <param name="GatherHoursPerCell">Horas de cortar e trazer essa madeira quando ninguém a vende.</param>
/// <param name="MaxCells">Maior vão que se atravessa, em células, de margem a margem.</param>
/// <param name="FirstTrialPm">A primeira ponte de quem ainda não sabe fazer custa estes milésimos das horas de quem sabe.</param>
public sealed record RiverCrossingRules(
    int DeepFromShoreCells = 1,
    int FordExtraCellsPm = 1000,
    int BridgeHoursPerCell = 40,
    int MaterialUnitsPerCell = 6,
    int GatherHoursPerCell = 24,
    int MaxCells = 20,
    int FirstTrialPm = 1500)
{
    /// <summary>O erro do primeiro número fora da faixa, com o nome do campo; nulo quando estão certos.</summary>
    public string? Problem() =>
        DeepFromShoreCells is < 0 or > 64 ? "DeepFromShoreCells: fora de [0,64]"
        : FordExtraCellsPm is < 0 or > 100_000 ? "FordExtraCellsPm: fora de [0,100000]"
        : BridgeHoursPerCell is < 1 or > 100_000 ? "BridgeHoursPerCell: fora de [1,100000]"
        : MaterialUnitsPerCell is < 0 or > 10_000 ? "MaterialUnitsPerCell: fora de [0,10000]"
        : GatherHoursPerCell is < 0 or > 100_000 ? "GatherHoursPerCell: fora de [0,100000]"
        : MaxCells is < 1 or > 64 ? "MaxCells: fora de [1,64]"
        : FirstTrialPm is < 1000 or > 10_000 ? "FirstTrialPm: fora de [1000,10000]"
        : null;
}

// Parte de StreetRules: o terreno na rota (#184).
public sealed partial record StreetRules
{
    /// <summary>#184: água funda e ponte. Nulo = toda água é vau, como antes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RiverCrossingRules? Crossing { get; init; }

    /// <summary>#184: a reta pelo terreno soma o custo célula a célula (terreno × superfície), a mesma régua da rede de caminhos. Desligada, a reta
    /// pesa o terreno só pelas pontas, como antes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool LineByCell { get; init; }
}
