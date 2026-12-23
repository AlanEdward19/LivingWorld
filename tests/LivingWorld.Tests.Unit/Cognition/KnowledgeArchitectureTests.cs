using System.Reflection;
using LivingWorld.Domain.Cognition;
using LivingWorld.Simulation.Behavior.Decision;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>#145: a decisão lê tipo, pessoa e lugar; o texto de memória e de crença é só apresentação. Dois portões: o tipo que chega à
/// decisão não tem texto, e nenhum arquivo do motor, fora dos que montam texto para a LLM e do leitor do formato antigo, lê o conteúdo.</summary>
public class KnowledgeArchitectureTests
{
    /// <summary>Quem pode ler o texto: o contexto e a recordação da LLM, a compactação (junta textos), as consultas e a cópia do relato
    /// (apresentação) e a leitura do snapshot antigo.</summary>
    private static readonly string[] MayReadText =
    [
        "Llm/MemoryRecall.cs", "Llm/MemoryCompactionJob.cs", "Llm/LlmContextAssembler.cs", "Core/LegacyMemoryKinds.cs",
        "History/Queries/NpcBeliefQuery.cs", "History/Distortion/HistoryDistortionDigest.cs", "Narrative/BeliefAssimilationService.cs", "Cities/Queries/NpcInspectionQuery.cs",
    ];

    private static readonly string[] TextMembers = ["Content", "MoralizedNarrativeSeed", "MoralSeed", "BeliefsOf"];

    [Fact]
    public void Decision_context_carries_no_text_of_memory_or_belief()
    {
        foreach (string slice in new[] { nameof(DecisionContext.RelevantMemories), nameof(DecisionContext.RelevantBeliefs) })
        {
            var element = typeof(DecisionContext).GetProperty(slice)!.PropertyType.GetGenericArguments().Single();
            Assert.Equal(typeof(Knowledge), element);
        }
        Assert.DoesNotContain(typeof(Knowledge).GetProperties(BindingFlags.Public | BindingFlags.Instance),
            p => p.PropertyType == typeof(string) || p.PropertyType == typeof(object));
    }

    [Fact]
    public void No_engine_file_outside_the_presentation_reads_the_text_of_a_memory_or_belief()
    {
        string root = Path.Combine(RepoRoot(), "src", "LivingWorld.Simulation");
        var offenders = new List<string>();
        int scanned = 0;
        foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("obj/", StringComparison.Ordinal) || relative.StartsWith("bin/", StringComparison.Ordinal)
                || MayReadText.Contains(relative)) continue;
            string text = File.ReadAllText(file);
            if (relative != "History/Distortion/DistortionEngine.cs") // quem produz o texto; não o procura
                offenders.AddRange(TextReads(text).Select(r => $"{relative}: {r}"));
            scanned++;
        }

        Assert.True(scanned > 200, $"varreu só {scanned} arquivos");
        Assert.True(offenders.Count == 0, "leem o texto de memória ou crença:\n" + string.Join("\n", offenders));
    }

    /// <summary>Mutação: as duas buscas que decidiam antes do #145 reprovam no mesmo portão.</summary>
    [Theory]
    [InlineData("bool F(DecisionContext ctx) => ctx.RelevantMemories.Any(m => m.Content.Contains(\"perigo\"));")]
    [InlineData("bool F(WorldState w, NpcId n) => NpcBeliefQuery.BeliefsOf(w, n).Any(b => b.Contains(\"fome\"));")]
    [InlineData("bool F(DistortedReport r) => r is { MoralizedNarrativeSeed: \"hunger\" };")]
    public void Reintroducing_a_text_search_fails_the_gate(string member)
    {
        Assert.NotEmpty(TextReads($"class Mutant {{ {member} }}"));
    }

    private static IEnumerable<string> TextReads(string source)
    {
        foreach (var node in CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes())
        {
            string? name = node switch
            {
                MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: "SeekGate" } } => null, // o portão da ida atrás de gente tem um valor Content
                MemberAccessExpressionSyntax access => access.Name.Identifier.Text,
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.Text,
                SubpatternSyntax { NameColon: { } colon } => colon.Name.Identifier.Text,
                _ => null,
            };
            if (name is not null && TextMembers.Contains(name)) yield return node.ToString();
        }
    }

    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)?.FullName;
        return dir ?? throw new InvalidOperationException("raiz do repositório não encontrada");
    }
}
