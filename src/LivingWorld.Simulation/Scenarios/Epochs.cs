using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>#183: o período que se diz inteiro (bloco <c>Epoch</c>) declara ele mesmo todo módulo que muda de uma época para outra, em vez de herdar em
/// silêncio o padrão do motor, que é o de uma aldeia agrícola. Faltando um, a carga é recusada com o nome dele e o que ele decide. Período sem o bloco
/// segue como sempre: o que ele não diz é o padrão.</summary>
public static class Epochs
{
    public const string Key = "Epoch";

    /// <summary>Os módulos obrigatórios e o que cada um decide (a frase que a recusa mostra).</summary>
    public static IReadOnlyList<(string Module, string Decides)> Modules { get; } =
    [
        ("Presentation", "o nome, a época e a tecnologia de partida do cartão"),
        ("Descriptors", "o nome dos recursos e dos locais de trabalho"),
        ("Dynamics", "o nome dos ofícios e das habilidades"),
        ("LifeTableBrackets", "de que idade se morre"),
        ("ConditionalInitialMortality", "se quem já está vivo no começo tem a idade contada na tábua"),
        ("Reproduction", "a fecundidade, o parto e a contracepção"),
        ("TradeMinAgeYears", "com que idade se começa a trabalhar"),
        ("Family", "o risco do parto e do recém-nascido e o namoro"),
        ("Unions", "a separação, o luto e o tabu de parentesco"),
        ("HouseholdCare", "o resguardo da parida e quem cuida do velho"),
        ("Marriage", "com que idade e com que casa se casa"),
        ("Naming", "de quem se herda o nome"),
        ("Crime", "a violência, quem julga, a pena e a herança"),
        ("Theft", "quem furta e com que chance"),
        ("Disease", "as doenças e o cuidado"),
        ("Climate", "o tempo do lugar"),
        ("Rhythm", "a hora de acordar, comer e trabalhar"),
        ("EconomyEnabled", "se há trabalho, troca e preço"),
        ("Tenure", "se a casa e a terra têm dono, aluguel e venda"),
        ("InitialCoin", "em que mãos a moeda começa"),
        ("Circulation", "para onde a moeda vai: ferro da casa, fazenda comum e cofre"),
        ("DayLabour", "se há trabalho por dia"),
        ("Reactive", "se o salário e o preço reagem"),
        ("Dearth", "o que se faz quando falta comida"),
        ("CropYear", "se a comida vem de uma safra por ano"),
        ("NaturalWater", "se a água do rio e da fonte se bebe"),
        ("Invention", "se e como alguém inventa"),
        ("Paving", "se alguém descobre técnica de rua, poço e casa, e se ela se espalha"),
        ("Known", "o que já se sabe no primeiro dia"),
        ("CityLayout", "o tamanho da casa e o traçado"),
        ("CitiesEnabled", "se a cidade cresce e funda outra"),
        ("Rooms", "os cômodos da casa"),
        ("Furnishings", "a mobília de cada prédio"),
    ];

    /// <summary>O período se declara inteiro?</summary>
    public static bool Declared(JsonNode? root) => root is JsonObject o && o[Key] is not null;

    /// <summary>Nulo se o período não se diz inteiro ou se tem tudo; senão a mensagem com o módulo que falta.</summary>
    public static string? Missing(string json)
    {
        JsonObject? root;
        try { root = JsonNode.Parse(json) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; } // o JSON quebrado é recusado por quem o lê
        if (!Declared(root)) return null;
        if (root![Key] is not JsonObject) return $"{Key}: objeto inválido";
        var missing = Modules.Where(m => root[m.Module] is null).ToList();
        return missing.Count == 0 ? null
            : $"{Key}: o período se declara inteiro e não traz {string.Join("; ", missing.Select(m => $"{m.Module} ({m.Decides})"))}";
    }
}
