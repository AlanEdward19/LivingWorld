using LivingWorld.Domain.Narrative;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Narrative;

/// <summary>Renderiza um <see cref="NarrativeDraft"/> em <see cref="NarrativeDocument"/> com o template determinístico dos claims ancorados em
/// evento. #1458: nenhuma LLM reescreve a prosa: a IA só entra quando um jogador conversa com um morador.</summary>
public static class NarrativeRenderer
{
    public static NarrativeDocument Render(NarrativeId id, NarrativeType type, NarrativeDraft draft)
    {
        var approved = ClaimAnchorValidator.ValidateClaims(draft.Claims).Approved;
        return new NarrativeDocument(id, type, RenderTemplate(approved), approved);
    }

    /// <summary>Concatena o texto dos claims aprovados, na ordem recebida — mesma entrada, mesma
    /// saída. Sem claims aprovados, usa um aviso fixo sem numeral/nome próprio, para
    /// nunca reprovar a própria ancoragem que ele mesmo deveria satisfazer.</summary>
    private static string RenderTemplate(IReadOnlyList<NarrativeClaim> approvedClaims) =>
        approvedClaims.Count == 0
            ? "sem registros ancorados para este período."
            : string.Join(" ", approvedClaims.Select(c => c.Text));
}
