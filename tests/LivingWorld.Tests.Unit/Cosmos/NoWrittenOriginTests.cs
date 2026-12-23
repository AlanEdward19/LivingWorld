using System.Text.RegularExpressions;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#697 (ADR-0076): a origem é regra, nunca personagem. Nenhum nome de herói, espécie, artefato ou forma de ficção no código do motor
/// nem do cliente (nem em comentário: quem lê não deve achar que a regra foi feita para um).</summary>
public sealed class NoWrittenOriginTests
{
    private static readonly Regex Written = new(
        @"\b(super-?m[ae]n|super-?homem|kal-?el|clark kent|smallville|krypton\w*|criptonita|omnitrix|ben ?10|ben tennyson|spider-?man|homem-aranha|peter parker"
        + @"|goku|sai?yan\w*|saiyajin\w*|naruto|sasuke|kurama|bat-?man|wolverine|mjolnir|jedi|sith)\b", RegexOptions.IgnoreCase);

    [Fact]
    public void No_character_species_or_artifact_is_named_in_the_engine_or_the_client()
    {
        string root = Cities.SandboxFixtures.RepoRoot();
        char sep = Path.DirectorySeparatorChar;
        var files = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "client", "godot"), "*.gd", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{sep}obj{sep}") && !f.Contains($"{sep}bin{sep}")).Order(StringComparer.Ordinal).ToList();
        Assert.True(files.Count > 500, $"só {files.Count} arquivos: a busca está olhando o lugar errado");
        var hits = files.SelectMany(f => File.ReadLines(f).Select((line, i) => (f, i, line)).Where(l => Written.IsMatch(l.line)))
            .Select(l => $"{Path.GetRelativePath(root, l.f)}:{l.i + 1}: {l.line.Trim()}").ToList();
        Assert.True(hits.Count == 0, string.Join('\n', hits));
    }

    [Fact]
    public void The_scan_catches_a_written_origin() => Assert.Matches(Written, "if (npc.Name == \"Kal-El\") npc.Fly();");
}
