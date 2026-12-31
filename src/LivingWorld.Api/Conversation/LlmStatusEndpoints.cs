using System.Text.Json.Serialization;
using LivingWorld.AI;
using LivingWorld.Domain.Llm;

namespace LivingWorld.Api.Conversation;

/// <summary>#329/#1458: a conta Claude do jogador, para a tela "Conta Claude". <c>provider</c>: quem responde a quem está sem conta. <c>state</c>:
/// <c>not-linked</c> (sem chave), <c>off</c> (com chave, desligada), <c>expired</c> (a API recusou a chave), <c>linked</c> ou <c>remote</c> (quem
/// pergunta não é quem abriu este servidor: não vê nem gasta a conta dele). <c>credential</c>: <c>key</c> ou <c>none</c>. <c>profile</c>,
/// <c>organization</c>, <c>workspace</c> e os dois <c>budget*</c> ficaram do contrato antigo: vazios e 0 (o teto agora é em dinheiro, em
/// <c>account</c>). #60: <c>retryInSeconds</c> e <c>usage</c>, desde que o servidor ligou.</summary>
public sealed record LlmStatusResponse(
    string Provider, string State, string Credential, string Profile, string Organization, string Workspace, string Model,
    long BudgetLeftToday, long BudgetPerDay, string LastFallback, string Help, int RetryInSeconds, LlmSessionUsage Usage,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LlmAccountResponse? Account = null);

/// <summary>Só para o dono da conta. <c>vault</c>: <c>windows</c> (a chave fica guardada) ou <c>memory</c> (vale até fechar o jogo). Dinheiro em
/// microdólares: <c>spentTodayMicros</c> pela tabela de preços, <c>perConversationMicros</c> estimado por modelo. <c>lastTest</c>: <c>ok</c>, o
/// código da falha ou vazio. <c>chronicles</c>: as crônicas da cidade são reescritas pela IA (desligado de fábrica).</summary>
public sealed record LlmAccountResponse(
    bool Accepted, bool KeySaved, string Vault, int DailyCapCents, long SpentTodayMicros, string LastTest, IReadOnlyList<LlmModelResponse> Models,
    bool Chronicles = false);

public sealed record LlmModelResponse(string Id, string Name, long PerConversationMicros);

/// <summary>Liga a conta. <c>Key</c> só passa por aqui a caminho do cofre: nenhuma resposta a devolve e o texto deste registro não a mostra.</summary>
public sealed record LlmLinkRequest(string? Key, bool Accepted, string? Model = null, int? DailyCapCents = null)
{
    public override string ToString() => $"LlmLinkRequest {{ Key = {(string.IsNullOrEmpty(Key) ? "(ausente)" : "(definida)")}, Accepted = {Accepted} }}";
}

/// <summary><c>Enabled</c> nulo não mexe em ligado ou desligado. <c>Accepted</c>: o aceite do que é enviado, pedido na primeira vez.</summary>
public sealed record LlmSettingsRequest(bool? Enabled = null, bool Accepted = false, string? Model = null, int? DailyCapCents = null,
    bool? Chronicles = null);

/// <summary><c>error</c>: o código do que impediu (<c>not-accepted</c>, <c>no-key</c>, <c>not-a-key</c>, <c>wrong-key-kind</c>, <c>key-refused</c>,
/// <c>no-workspace</c>, <c>forbidden</c>, <c>unknown-model</c>, <c>bad-cap</c>, <c>vault</c>, <c>off</c>).</summary>
public sealed record LlmAccountError(string Error);

public static class LlmStatusEndpoints
{
    public const string Help = "Cada jogador liga a conta dele em Opções, Conta Claude.";

    public static void MapLlmStatusEndpoints(this WebApplication app, LlmProviderFactory.Choice llm, ClaudeAccount account)
    {
        app.MapGet("/llm/status", (HttpContext http, IConfiguration config) => Results.Ok(AccountOwner.Is(http, config) ? Of(llm, account) : Remote(llm)));

        async Task<IResult> Owned(HttpContext http, IConfiguration config, Func<Task<string?>> change) =>
            !AccountOwner.Is(http, config) ? Results.StatusCode(StatusCodes.Status403Forbidden)
            : await change() is { } error ? Results.BadRequest(new LlmAccountError(error)) : Results.Ok(Of(llm, account));

        app.MapPost("/llm/account/link", (HttpContext http, IConfiguration config, LlmLinkRequest request) =>
            Owned(http, config, () => account.LinkAsync(request.Key, request.Accepted, request.Model, request.DailyCapCents, http.RequestAborted)));
        app.MapPost("/llm/account/settings", (HttpContext http, IConfiguration config, LlmSettingsRequest request) =>
            Owned(http, config, () => Task.FromResult(account.Configure(request.Enabled, request.Accepted, request.Model, request.DailyCapCents, request.Chronicles))));
        app.MapPost("/llm/account/test", (HttpContext http, IConfiguration config) => Owned(http, config, () => account.TestAsync(http.RequestAborted)));
        app.MapDelete("/llm/account", (HttpContext http, IConfiguration config) => Owned(http, config, () => Task.FromResult(account.Forget())));
    }

    private static LlmStatusResponse Remote(LlmProviderFactory.Choice llm) =>
        new(llm.Name, "remote", "none", "", "", "", "", 0, 0, "none", Help, 0, new LlmUsageMeter().Session());

    private static LlmStatusResponse Of(LlmProviderFactory.Choice llm, ClaudeAccount account)
    {
        var (view, voice) = (account.View(), account.Voice);
        return new(llm.Name, account.State, view.KeySaved ? "key" : "none", "", "", "", view.Model, 0, 0,
            LlmFallbackCodes.Of(voice?.LastFallback ?? LlmFallbackReason.None), Help, (int)Math.Ceiling(voice?.RetryIn.TotalSeconds ?? 0), account.Meter.Session(),
            new(view.Accepted, view.KeySaved, view.Vault, view.DailyCapCents, view.SpentMicros, view.LastTest,
                [.. ClaudeModels.All.Select(m => new LlmModelResponse(m.Id, m.Name, m.PerConversation))], view.Chronicles));
    }
}
