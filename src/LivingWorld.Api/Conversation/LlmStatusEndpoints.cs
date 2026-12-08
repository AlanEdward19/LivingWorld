namespace LivingWorld.Api.Conversation;

/// <summary>#329: o estado da conversa pela LLM neste servidor, para o menu "Conta Claude". <c>state</c>: <c>off</c> (o servidor não usa
/// o Claude: conversa pelas regras), <c>not-linked</c> (nenhuma conta nem chave), <c>expired</c> (a API recusou a credencial e ninguém
/// a ligou de novo) ou <c>linked</c>. <c>credential</c>: <c>profile</c>, <c>token</c>, <c>key</c>, <c>federation</c> ou <c>none</c>. Perfil,
/// organização e workspace são nomes/ids da configuração, nunca o token; vazios quando não se sabe. <c>lastFallback</c> no código
/// de <see cref="ConversationEndpoints.FallbackCode"/>. <c>help</c>: o passo que liga a conta.</summary>
public sealed record LlmStatusResponse(
    string Provider, string State, string Credential, string Profile, string Organization, string Workspace, string Model,
    long BudgetLeftToday, long BudgetPerDay, string LastFallback, string Help);

public static class LlmStatusEndpoints
{
    public const string Help = "No computador do servidor, rode `ant auth login`: abre o navegador para entrar na conta Claude (Console).";

    public static void MapLlmStatusEndpoints(this WebApplication app, LlmProviderFactory.Choice llm) =>
        app.MapGet("/llm/status", () => Results.Ok(Of(llm)));

    /// <summary>Lido na hora (o "Verificar de novo" do cliente pede outra vez): um <c>ant auth login</c> feito com o servidor ligado aparece.</summary>
    public static LlmStatusResponse Of(LlmProviderFactory.Choice llm)
    {
        if (llm.Claude is not { } claude)
            return new(llm.Name, "off", "none", "", "", "", "", 0, 0, "none", Help);
        var credential = claude.Credential;
        string state = !credential.Resolved ? "not-linked" : claude.IsExpired(credential) ? "expired" : "linked";
        var budget = claude.Budget;
        return new(llm.Name, state, credential.Code, credential.Profile ?? "", credential.OrganizationId ?? "", credential.WorkspaceId ?? "",
            claude.Options.Model, Math.Max(0, budget.PerDay - budget.UsedToday), budget.PerDay,
            ConversationEndpoints.FallbackCode(claude.LastFallback), Help);
    }
}
