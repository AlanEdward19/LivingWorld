using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.LongRunning;

/// <summary>#106, 5º aceite: a mesma semente com os mesmos pacotes dá o mesmo mundo em dois processos; trocar o pacote muda o mundo.</summary>
public class PackDeterminismTests
{
    [Fact]
    public void Same_seed_and_same_packs_give_the_same_world_in_two_processes()
    {
        string root = RepoRoot(), other = Path.Combine(Path.GetTempPath(), $"lw-pack-{Environment.ProcessId}.json");
        string scenario = Path.Combine(root, "scenarios", "default.json"), example = Path.Combine(root, "scenarios", "packs", "vigia-do-farol", "pack.json");
        File.WriteAllText(other, """
            {"format":1,"id":"febre-e-faroleiros","version":1,"name":"Febre e faroleiros","blocks":{
              "Disease":{"Enabled":true,"OutbreakPopulationThreshold":1,"OutbreakDailyChance":0.5,"Diseases":[{"Id":91,"ContagionPerContactDay":0.3,"Lethality":0,"DurationDays":30,"ImmunityDays":30}]},
              "Extraordinary":{"Prevalence":0.5,"Descriptors":[{"Id":"brisa","Source":"dom","Effects":["npc.thirst:-20"],"Mode":"Active","Reliability":"Guaranteed"}]},
              "ProfessionIds":[91],"LocationTypeByProfession":{"91":1},"WageByProfession":{"91":70},
              "Dynamics":{"ProfessionBiases":[{"ProfessionId":91,"Weight":200}]}}}
            """);
        try
        {
            string[] runs = new string[3];
            Parallel.Invoke(
                () => runs[0] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{example}\" \"{other}\""),
                () => runs[1] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{example}\" \"{other}\""),
                () => runs[2] = WorkersProcess.RunDigest($"pack-hash \"{scenario}\" 720 \"{example}\""));

            Assert.Equal(runs[0], runs[1]);
            Assert.NotEqual(runs[0].Split(';')[0], runs[2].Split(';')[0]);
            Assert.True(int.Parse(runs[0].Split(';')[2]) > 0, "ninguém nasceu com poder: o teste não mediu nada");
            Assert.True(int.Parse(runs[0].Split(';')[3]) > 0, "ninguém adoeceu: o teste não mediu nada");
        }
        finally
        {
            File.Delete(other);
        }
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
