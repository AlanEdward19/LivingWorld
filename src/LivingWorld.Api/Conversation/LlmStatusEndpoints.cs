using LivingWorld.AI;

namespace LivingWorld.Api.Conversation;

/// <summary>#329: o estado da conversa pela LLM neste servidor, para o menu "Conta Claude". <c>state</c>: <c>off</c> (o servidor não usa
/// o Claude: conversa pelas regras), <c>not-linked</c> (nenhuma conta nem chave), <c>expired</c> (a API recusou a credencial e ninguém
/// a ligou de novo) ou <c>linked</c>. <c>credential</c>: <c>profile</c>, <c>token</c>, <c>key</c>, <c>federation</c> ou <c>none</c>. Perfil,
/// organização e workspace são nomes/ids da configuração, nunca o token; vazios quando não se sabe. <c>lastFallback</c> no código
/// de <see cref="ConversationEndpoints.FallbackCode"/>. <c>help</c>: o passo que liga a conta. #60 (a conta é do jogador): <c>retryInSeconds</c> é
/// quanto falta para o servidor voltar a chamar a API depois de um limite (429), falta de crédito, rede caída ou login recusado (0 sem
/// espera); <c>usage</c>, o que a conta gastou desde que o servidor ligou (chamadas, tokens, latência p50/p95 e reservas por motivo),
/// zerado quando o servidor conversa sem o Claude. Campos novos na mesma rota (nenhuma rota nova).</summary>
public sealed record LlmStatusResponse(
    string Provider, string State, string Credential, string Profile, string Organization, string Workspace, string Model,
    long BudgetLeftToday, long BudgetPerDay, string LastFallback, string Help, int RetryInSeconds, LlmSessionUsage Usage);

public static class LlmStatusEndpoints
{
    public const string Help = "No computador do servidor, rode `ant auth login`: abre o navegador para entrar na conta Claude (Console).";

    public static void MapLlmStatusEndpoints(this WebApplication app, LlmProviderFactory.Choice llm) =>
        app.MapGet("/llm/status", () => Results.Ok(Of(llm)));

    /// <summary>Lido na hora (o "Verificar de novo" do cliente pede outra vez): um <c>ant auth login</c> feito com o servidor ligado aparece.</summary>
    public static LlmStatusResponse Of(LlmProviderFactory.Choice llm)
    {
        if (llm.Claude is not { } claude)
            return new(llm.Name, "off", "none", "", "", "", "", 0, 0, "none", Help, 0, new LlmUsageMeter().Session());
        var credential = claude.Credential;
        string state = !credential.Resolved ? "not-linked" : claude.IsExpired(credential) ? "expired" : "linked";
        var budget = claude.Budget;
        return new(llm.Name, state, credential.Code, credential.Profile ?? "", credential.OrganizationId ?? "", credential.WorkspaceId ?? "",
            claude.Options.Model, Math.Max(0, budget.PerDay - budget.UsedToday), budget.PerDay,
            ConversationEndpoints.FallbackCode(claude.LastFallback), Help, (int)Math.Ceiling(claude.RetryIn.TotalSeconds), claude.Meter.Session());
    }
}
