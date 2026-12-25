using System.Text.Json.Nodes;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#46, 1º aceite: a mesma semente com o mesmo conteúdo do criador (casa e oficina desenhadas, poder e tipo de prédio próprios) dá o mesmo mundo em dois processos.</summary>
public class CreatorDeterminismTests
{
    [Fact]
    public void Same_seed_and_same_authored_content_give_the_same_world_in_two_processes()
    {
        string source = Path.Combine(RepoRoot(), "scenarios", "test-living-village.json");
        string mine = Path.Combine(Path.GetTempPath(), $"lw-criador-{Environment.ProcessId}.json"), moved = mine + ".outro.json";
        File.WriteAllText(mine, Authored(source, chestX: 4));
        File.WriteAllText(moved, Authored(source, chestX: 0));
        try
        {
            string[] runs = new string[3];
            Parallel.Invoke(
                () => runs[0] = WorkersProcess.RunDigest($"pack-hash \"{mine}\" 720"),
                () => runs[1] = WorkersProcess.RunDigest($"pack-hash \"{mine}\" 720"),
                () => runs[2] = WorkersProcess.RunDigest($"pack-hash \"{moved}\" 720"));

            Assert.Equal(runs[0], runs[1]);
            Assert.NotEqual(runs[0].Split(';')[0], runs[2].Split(';')[0]); // um móvel noutro lugar já é outro mundo
        }
        finally
        {
            File.Delete(mine);
            File.Delete(moved);
        }
    }

    private static string Authored(string source, int chestX)
    {
        var root = JsonNode.Parse(File.ReadAllText(source))!.AsObject();
        LivingWorld.Simulation.Objects.DefaultObjects.AddTo(root);
        root["LocationTypeIds"]!.AsArray().Add(100);
        root["Descriptors"] = JsonNode.Parse("""{"LocationType":[{"Id":100,"Name":"Casa de chá"}]}""");
        root["AuthoredHouseholds"] = JsonNode.Parse($$$"""
            [{"Members":[{"Name":"Ana","Sex":"Female","AgeYears":30,"ProfessionId":1,"Spouse":1},{"Name":"Beto","Sex":"Male","AgeYears":32,"ProfessionId":2,"Spouse":0}],
              "Plan":{"Floors":[{"Rows":["aaaaa","aaaaa","aaaaa","aaaaa"],"Rooms":{"a":"quarto"}}],"Door":[2,3],
                "Furniture":[{"Id":"bed","Floor":0,"X":0,"Y":1},{"Id":"chest","Floor":0,"X":{{{chestX}}},"Y":0}]}}]
            """);
        root["Workplaces"]!.AsArray().Add(JsonNode.Parse("""
            {"LocationTypeId":100,"X":28,"Y":28,"Treasury":1000,"Stock":{},"Prices":{"4":5},
             "Plan":{"Floors":[{"Rows":["aaaaa","aaaaa","aaaaa","aaaaa"]}],"Door":[2,3],"Furniture":[{"Id":"counter","Floor":0,"X":0,"Y":0},{"Id":"anvil","Floor":0,"X":4,"Y":0}]}}
            """));
        root["Extraordinary"] = JsonNode.Parse("""
            {"Enabled":true,"Prevalence":0.3,"Descriptors":[{"Id":"Brisa","Source":"dom","Effects":["npc.thirst:-20"],"Costs":["carrier.sleep:2"],"Mode":"Active","Reliability":"Guaranteed",
              "Genetics":{"Mode":"Dominant","AlleleFrequency":0.2}}]}
            """);
        return root.ToJsonString();
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
