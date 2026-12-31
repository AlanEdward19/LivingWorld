using System.Text.RegularExpressions;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Shared;

/// <summary>#1391: a raiz é a pasta do <c>LivingWorld.sln</c>. No Windows, <c>Scenarios</c> e <c>scenarios</c> são a mesma pasta, e quem procurava a segunda parava antes.</summary>
public class RepoFolderTests
{
    [Fact]
    public void A_scenarios_folder_on_the_way_up_is_not_the_root()
    {
        var top = Directory.CreateTempSubdirectory("lw-root-");
        try
        {
            File.WriteAllText(Path.Combine(top.FullName, "LivingWorld.sln"), "");
            string project = Path.Combine(top.FullName, "tests", "Unit"), start = Path.Combine(project, "bin", "Release");
            Directory.CreateDirectory(start);
            Directory.CreateDirectory(Path.Combine(project, "scenarios"));

            Assert.Equal(top.FullName, RepoFolder.From(start));
        }
        finally
        {
            top.Delete(recursive: true);
        }
    }

    /// <summary>Um laço que sobe as pastas até achar <c>scenarios</c> volta a quebrar só no Windows, onde a CI não olha.</summary>
    [Fact]
    public void No_test_climbs_the_folders_looking_for_scenarios()
    {
        var climbs = new Regex(@"\b(while|for) ?\([^;{}]*(;[^;{}]*;[^;{}]*)?Exists\([^;{}]*""scenarios""", RegexOptions.CultureInvariant);
        var found = Directory.EnumerateFiles(RepoFolder.Of("tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "RepoFolderTests.cs" && climbs.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoFolder.Root, f)).ToList();
        Assert.Empty(found);
    }
}
