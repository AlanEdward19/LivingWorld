using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Tests.Unit.Periods;

/// <summary>#732: o nome declarado num cenário vai para o mundo salvo e para as telas, então tem tamanho e cabe numa linha.</summary>
public class CatalogNameTests
{
    private static readonly string[] Categories = ["Terrain", "Biome", "Resource", "Culture", "LocationType", "BuildingType", "Action"];

    public static TheoryData<string, string> Refused => new()
    {
        { new string('a', 61), "até 60 caracteres (veio com 61)" },
        { "Guarda\ndo farol", "sem quebra de linha" },
        { "Guarda\r", "sem quebra de linha" },
        { "Guarda\u0007", "caractere de controle" },
        { "Guarda\u2028do farol", "sem quebra de linha" },
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void A_name_too_long_or_with_a_line_break_is_refused_in_every_field_with_the_reason(string name, string reason)
    {
        foreach (var (field, error) in Errors(name))
        {
            Assert.StartsWith(field, error ?? $"{field}: aceito", StringComparison.Ordinal);
            Assert.Contains(reason, error ?? "aceito", StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_name_of_sixty_characters_with_accents_and_marks_is_accepted() =>
        Assert.All(Errors("Guardiã-mor d'água (2ª légua) " + new string('é', 30)), e => Assert.Null(e.Error));

    /// <summary>Os períodos e pacotes prontos cabem no limite: apertar a regra não derruba nenhum.</summary>
    [Fact]
    public void Every_period_and_pack_of_the_repository_fits()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "AGENTS.md"))) dir = dir.Parent;
        int read = 0;
        foreach (string file in Directory.GetFiles(Path.Combine(dir.FullName, "scenarios"), "*.json", SearchOption.AllDirectories))
        {
            if (JsonNode.Parse(File.ReadAllText(file), documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip }) is not JsonObject root) continue;
            foreach (var blocks in new[] { root, root["blocks"] as JsonObject })
            {
                if (blocks is null) continue;
                var lists = Categories.Select(c => blocks["Descriptors"]?[c]).Concat([blocks["Dynamics"]?["ProfessionBiases"], blocks["Dynamics"]?["SkillBiases"]]);
                foreach (var item in lists.OfType<JsonArray>().SelectMany(l => l).OfType<JsonObject>())
                    foreach (string field in new[] { "Name", "NameFemale" })
                    {
                        if ((string?)item[field] is not { } name) continue;
                        read++;
                        Assert.True(CatalogName.Problem(name) is null, $"{file}: '{name}'");
                    }
            }
        }

        Assert.True(read > 200, $"só {read} nomes lidos");
    }

    private static IEnumerable<(string Field, string? Error)> Errors(string name)
    {
        foreach (string category in Categories)
            yield return ($"Descriptors.{category}[].Name", PeriodDescriptorsLoader.Load(new JsonObject
            { ["Descriptors"] = new JsonObject { [category] = new JsonArray(new JsonObject { ["Id"] = 1, ["Name"] = name }) } }.ToJsonString()).Error);
        yield return ("Dynamics.ProfessionBiases[].Name:", Bias("ProfessionBiases", "ProfessionId", "Name"));
        yield return ("Dynamics.ProfessionBiases[].NameFemale:", Bias("ProfessionBiases", "ProfessionId", "NameFemale"));
        yield return ("Dynamics.SkillBiases[].Name:", Bias("SkillBiases", "SkillId", "Name"));

        string? Bias(string list, string id, string field) => PeriodDynamicsLoader.Load(new JsonObject
        { ["Dynamics"] = new JsonObject { [list] = new JsonArray(new JsonObject { [id] = 1, ["Weight"] = 1.0, [field] = name }) } }.ToJsonString()).Error;
    }
}
