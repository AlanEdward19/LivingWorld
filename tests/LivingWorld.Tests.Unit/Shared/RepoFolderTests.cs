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

    private static readonly Regex Climbs = new(@"\b(while|for) ?\([^;{}]*(;[^;{}]*){0,2}Exists\([^;{}]*""scenarios""", RegexOptions.CultureInvariant);

    [Theory]
    [InlineData("while (!Directory.Exists(Path.Combine(d, \"scenarios\"))) d = up;", true)]
    [InlineData("while (d is not null\n    && !Directory.Exists(Path.Combine(d, \"scenarios\")))", true)]
    [InlineData("for (var d = x; d is not null && !Directory.Exists(Path.Combine(d, \"scenarios\")); d = d.Parent)", true)]
    [InlineData("for (var d = x; d is not null; d = d.Parent)\n    if (Directory.Exists(Path.Combine(d, \"scenarios\"))) return d;", true)]
    [InlineData("for (int i = 0; i < 3; i++) Load(Path.Combine(root, \"scenarios\"));", false)]
    public void The_guard_knows_a_climbing_loop(string code, bool climbs) => Assert.Equal(climbs, Climbs.IsMatch(code));

    /// <summary>Um laço que sobe as pastas até achar <c>scenarios</c> volta a quebrar só no Windows, onde a CI não olha.</summary>
    [Fact]
    public void No_test_climbs_the_folders_looking_for_scenarios()
    {
        var found = Directory.EnumerateFiles(RepoFolder.Of("tests"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .Where(f => Path.GetFileName(f) != "RepoFolderTests.cs" && Climbs.IsMatch(File.ReadAllText(f)))
            .Select(f => Path.GetRelativePath(RepoFolder.Root, f)).ToList();
        Assert.Empty(found);
    }
}
