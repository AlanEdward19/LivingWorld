using System.Text.Json.Nodes;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Api.Periods;

/// <summary>AD-175: o que o menu mostra de um período antes de escolhê-lo. <see cref="Name"/>, <see cref="Era"/>,
/// <see cref="Description"/> e <see cref="StartingTechnology"/> vêm do bloco opcional <c>Presentation</c> declarado no
/// próprio período (texto vazio quando o período não declara; o nome cai na fonte do cadastro); <c>Presentation.QuickStart</c> (#252) diz que o menu
/// oferece o período num botão que cria e abre o mundo direto, sem o assistente; os números saem da
/// definição validada, do mesmo jeito que <c>ScenarioLoaderV2</c> monta o mundo. Nenhum motor lê este bloco.</summary>
public sealed record PeriodCard(
    string Name,
    string Era,
    string Description,
    string StartingTechnology,
    int InitialPopulation,
    int SettlementCount,
    int ProfessionCount,
    IReadOnlyList<string> Professions,
    bool InventionEnabled,
    bool QuickStart = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<LivingWorld.Api.Packs.PeriodPack>? Packs = null, // #812: os pacotes que o período já traz ligados; ausente se nenhum
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Menu = null, // #1435: onde o período entra no menu (Presentation.Menu); ausente: Mundo livre
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<CareerLife>? Lives = null); // #1435: as vidas que se pode jogar nele (Presentation.Lives)

public static class PeriodCards
{
    /// <summary>#1435: valores de <c>Presentation.Menu</c>: <c>career</c> (Modo carreira: o jogador já entra na primeira pessoa da primeira família) e
    /// <c>hidden</c> (fora do menu; o mundo salvo dele e os testes seguem abrindo). Sem o campo, Mundo livre.</summary>
    public const string Career = "career", Hidden = "hidden";

    /// <summary>O valor de <c>Presentation.Menu</c> que não é nenhum dos conhecidos, ou nulo.</summary>
    public static string? UnknownMenu(string scenarioJson) =>
        Text(JsonNode.Parse(scenarioJson)?["Presentation"] as JsonObject, "Menu") is { Length: > 0 } place and not (Career or Hidden) ? place : null;

    /// <summary>Cartão do período; um payload que não valida mais ainda tem nome, época e descrição, com os números zerados.</summary>
    /// <remarks><paramref name="packs"/> (#812): com ele, os números são os do período já com os pacotes que ele pede.</remarks>
    public static PeriodCard From(string periodId, string source, string payloadJson, LivingWorld.Api.Packs.PackLibrary? packs = null,
        Lazy<IReadOnlyList<LivingWorld.Api.Packs.PackEntry>>? known = null)
    {
        if (packs?.CardOf(payloadJson, known) is not { } summed) return Build(periodId, source, payloadJson, payloadJson, null).Card;
        try
        {
            if (Build(periodId, source, payloadJson, summed.Json, summed.Packs) is { Valid: true } whole) return whole.Card;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // um pacote quebrado não some com o período: a prévia, que se abre pelo cartão, é que diz qual pacote é
        }

        return Build(periodId, source, payloadJson, payloadJson, summed.Packs).Card;
    }

    /// <summary>Os textos são os do período (<paramref name="ownJson"/>), com ou sem pacote; os números, os de <paramref name="payloadJson"/>.</summary>
    private static (PeriodCard Card, bool Valid) Build(string periodId, string source, string ownJson, string payloadJson, IReadOnlyList<LivingWorld.Api.Packs.PeriodPack>? asked)
    {
        var presentation = JsonNode.Parse(ownJson)?["Presentation"] as JsonObject;
        var root = JsonNode.Parse(payloadJson)?.AsObject();
        string name = Text(presentation, "Name") is { Length: > 0 } declared ? declared
            : !string.IsNullOrWhiteSpace(source) ? source : periodId;
        string era = Text(presentation, "Era");
        string description = Text(presentation, "Description");
        string technology = Text(presentation, "Technology");
        bool invention = root?["Invention"]?["Enabled"]?.GetValue<bool>() != false;
        var lives = CareerLives.Of(presentation);
        string? menu = Text(presentation, "Menu") is var place && place is Career or Hidden ? place : null; // o que não se conhece fica no Mundo livre, com aviso no log
        bool quick = presentation?["QuickStart"] is JsonValue q && q.TryGetValue<bool>(out bool quickValue) && quickValue;

        var validation = PeriodDefinitionValidator.Validate(payloadJson);
        if (!validation.IsSuccess)
            return (new(name, era, description, technology, 0, 0, 0, [], invention, quick, asked, menu, lives), false);

        var definition = validation.Value!;
        var catalog = PeriodCatalog.From(definition);
        int authored = (root?["AuthoredHouseholds"] as JsonArray)?.Sum(f => (f?["Members"] as JsonArray)?.Count ?? 0) ?? 0; // #252: famílias autoradas
        int population = (int)Math.Min(int.MaxValue, definition.Population.InitialPopulation + authored);
        // Mesma regra do loader: as cidades autoradas, mais a vila inicial fundada quando nenhuma está na célula dela.
        int settlements = definition.City.Cities.Count;
        if (population > 0 && definition.City.Cities.All(c => c.Location != definition.Population.Village)) settlements++;
        var professions = catalog.ProfessionIds
            .Where(catalog.ProfessionNames.ContainsKey)
            .Select(id => catalog.ProfessionNames[id])
            .ToList();
        return (new(name, era, description, technology, population, settlements, catalog.ProfessionIds.Count, professions, invention, quick, asked, menu, lives), true);
    }

    /// <summary>Só o nome legível (para listas que não precisam do cartão inteiro, como <c>GET /worlds</c>).</summary>
    public static string NameOf(string periodId, string source, string payloadJson)
    {
        var presentation = JsonNode.Parse(payloadJson)?["Presentation"] as JsonObject;
        return Text(presentation, "Name") is { Length: > 0 } declared ? declared
            : !string.IsNullOrWhiteSpace(source) ? source : periodId;
    }

    /// <summary>O cenário é de uma vida pronta (<see cref="Career"/>)?</summary>
    public static bool IsCareer(string scenarioJson) =>
        scenarioJson.Contains($"\"{Career}\"", StringComparison.Ordinal) && Text(JsonNode.Parse(scenarioJson)?["Presentation"] as JsonObject, "Menu") == Career;

    private static string Text(JsonObject? block, string key) =>
        block?[key] is JsonValue value && value.TryGetValue<string>(out var text) ? text.Trim() : "";
}
