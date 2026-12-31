using LivingWorld.Domain.Organizations;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LivingWorld.Tests.Unit.Organizations;

/// <summary>#116: o tipo de organização é dado do cenário. Nenhum nome de tipo aparece no motor fora do preset, nem em enum nem em
/// literal.</summary>
public class OrganizationArchitectureTests
{
    /// <summary>Os nomes de tipo do preset e os que virão (#117, #122, Fase 23): nenhum pode virar enum.</summary>
    private static readonly HashSet<string> Names = new(
        MedievalOrganizations.Types.Select(t => t.Id).Concat(["guild", "governo", "government", "escola", "school", "faccao", "faction"]),
        StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void No_organization_type_is_named_outside_the_preset()
    {
        var files = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin")
                && Path.GetFileName(f) != nameof(OrganizationRules) + ".cs").ToList();
        Assert.True(files.Count > 100);
        Assert.DoesNotContain(files.SelectMany(f => Offenders(File.ReadAllText(f)).Select(o => $"{Path.GetFileName(f)}: {o}")), _ => true);
        // o arquivo do preset pode ter o nome no dado, mas não em enum
        Assert.DoesNotContain("enum ", File.ReadAllText(Path.Combine(RepoRoot(), "src/LivingWorld.Domain/Organizations/OrganizationRules.cs")));
    }

    [Theory]
    [InlineData("enum OrganizationKind { Guild }")]
    [InlineData("class C { bool M(string t) => t == \"guilda\"; }")]
    public void The_check_itself_catches_a_type_in_the_code(string code) => Assert.NotEmpty(Offenders(code));

    private static IEnumerable<string> Offenders(string code)
    {
        if (!Names.Any(n => code.Contains(n, StringComparison.OrdinalIgnoreCase))) yield break;
        var tree = CSharpSyntaxTree.ParseText(code).GetRoot();
        foreach (var kind in tree.DescendantNodes().OfType<EnumDeclarationSyntax>().Where(e => e.Identifier.Text.Contains("Organization")))
            foreach (var member in kind.Members)
                if (Names.Contains(member.Identifier.Text)) yield return $"enum {member.Identifier.Text}";
        foreach (var literal in tree.DescendantNodes().OfType<LiteralExpressionSyntax>())
            if (literal.IsKind(SyntaxKind.StringLiteralExpression) && MedievalOrganizations.Types.Any(t => t.Id == literal.Token.ValueText))
                yield return $"\"{literal.Token.ValueText}\"";
    }

    internal static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
