using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1136: o comando <c>pack-hash</c> copiado dos documentos roda como está escrito, com caminhos relativos à raiz do repositório.</summary>
public class PackHashDocsTests
{
    private const string Command = "dotnet run --project src/LivingWorld.Workers -- ";

    [Theory]
    [InlineData("docs/domain/packs.md")]
    [InlineData("docs/domain/hero-packs.md")]
    public void The_documented_command_runs_from_the_root_and_from_the_folder_dotnet_run_moves_to(string doc)
    {
        string line = File.ReadLines(RepoFolder.Of(doc)).Single(l => l.Contains(Command + "pack-hash"));
        string arguments = line.Split(Command)[1].Split('`')[0]
            .Replace("<pack.json>", "scenarios/packs/vigia-do-farol/pack.json")
            .Replace(" 24 ", " 1 "); // uma hora basta: o que se prova é que os arquivos são achados

        string root = WorkersProcess.RunDigest(arguments, RepoFolder.Root);
        string project = WorkersProcess.RunDigest(arguments, RepoFolder.Of("src", "LivingWorld.Workers"));

        Assert.Equal(4, root.Split(';').Length);
        Assert.Equal(root, project);
    }
}
