using LivingWorld.Domain.Cultures;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LivingWorld.Tests.Unit.Cultures;

/// <summary>#115: os eixos são dado do cenário. Nenhum id de eixo aparece no motor fora do preset, nem como membro de enum nem em
/// <c>switch</c>; quem quiser saber de cultura declara um alvo e lê o fator.</summary>
public class CultureArchitectureTests
{
    /// <summary>Palavra igual, coisa outra: a "abertura" do crédito (AD-155) é a finalidade do empréstimo que abre um negócio.</summary>
    private static readonly HashSet<string> Homonyms = ["CreditTally.cs: \"abertura\"", "Lending.cs: \"abertura\""];

    [Fact]
    public void No_culture_axis_is_named_outside_the_preset_in_an_enum_a_switch_or_a_literal()
    {
        string root = Path.Combine(CultureSystemTests.RepoRoot(), "src");
        var files = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "obj" or "bin")
                && Path.GetFileName(f) != nameof(MedievalCulture) + ".cs").ToList();
        Assert.True(files.Count > 100);
        var found = files.SelectMany(f => Offenders(File.ReadAllText(f)).Select(o => $"{Path.GetFileName(f)}: {o}")).ToHashSet();
        Assert.Equal(Homonyms.Order(), found.Order());
    }

    [Theory]
    [InlineData("enum E { Coletivismo }")]
    [InlineData("class C { int M(string a) => a switch { \"coletivismo\" => 1, _ => 0 }; }")]
    [InlineData("class C { bool M(string a) => a == \"militarismo\"; }")]
    public void The_check_itself_catches_an_axis_in_the_code(string code) => Assert.NotEmpty(Offenders(code));

    private static IEnumerable<string> Offenders(string code)
    {
        var axes = MedievalCulture.Axes.Select(a => a.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (!axes.Any(a => code.Contains(a, StringComparison.OrdinalIgnoreCase))) yield break; // o caso comum, sem montar a árvore
        var tree = CSharpSyntaxTree.ParseText(code).GetRoot();
        foreach (var member in tree.DescendantNodes().OfType<EnumMemberDeclarationSyntax>())
            if (axes.Contains(member.Identifier.Text)) yield return $"enum {member.Identifier.Text}";
        foreach (var literal in tree.DescendantNodes().OfType<LiteralExpressionSyntax>())
            if (literal.IsKind(SyntaxKind.StringLiteralExpression) && axes.Contains(literal.Token.ValueText))
                yield return $"\"{literal.Token.ValueText}\"";
    }
}
