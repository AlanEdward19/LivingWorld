using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.AI;
using LivingWorld.Domain.Llm;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared;
using static LivingWorld.Tests.Unit.Llm.ClaudeConversationTests;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#60: a LLM roda pela conta Claude do jogador. Cada erro da conta tem nome e a conversa cai nas regras sem travar nem criar
/// fato (limite 429 com <c>retry-after</c>, sem crédito ou cota, credencial recusada, rede caída, API sobrecarregada, tempo, resposta
/// fora do contrato); durante a espera o provedor não vai à rede. O medidor diz ao jogador a latência e os tokens por conversa e na
/// sessão. Tudo sem rede: a API falsa (<see cref="FakeApi"/>) faz o papel do servidor, o relógio é do teste.</summary>
public class PlayerAccountTests
{
    private static HttpResponseMessage Error(int status, string type, string message, string? errorCode = null, string? retryAfter = null,
        string? retryAfterMs = null)
    {
        var error = new JsonObject { ["type"] = type, ["message"] = message };
        if (errorCode is not null) error["details"] = new JsonObject { ["error_code"] = errorCode };
        var response = new HttpResponseMessage((HttpStatusCode)status)
        {
            Content = new StringContent(new JsonObject { ["type"] = "error", ["error"] = error }.ToJsonString(), Encoding.UTF8, "application/json"),
        };
        if (retryAfter is not null) response.Headers.TryAddWithoutValidation("retry-after", retryAfter);
        if (retryAfterMs is not null) response.Headers.TryAddWithoutValidation("retry-after-ms", retryAfterMs);
        return response;
    }

    /// <summary>A API falsa que responde, em ordem, o que a lista manda (o último se repete).</summary>
    private static FakeApi Sequence(params Func<HttpResponseMessage>[] replies)
    {
        int i = 0;
        return new FakeApi((_, _) => Task.FromResult(replies[Math.Min(i++, replies.Length - 1)]()));
    }

    private static Func<HttpResponseMessage> Fine => () => Ok(Reply(), 900, 60, 700);

    private static List<string> Memories(Fixture f) =>
        f.World.CanonicalMemories.Concat(f.World.VolatileMemories).Select(m => m.Content).ToList();

    [Fact]
    public async Task A_429_falls_back_names_the_limit_and_waits_the_retry_after_without_touching_the_network()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var api = Sequence(() => Error(429, "rate_limit_error", "Number of requests has exceeded your rate limit", retryAfter: "20"), Fine);
        var (claude, log) = Claude(api, time: time);
        var orchestrator = Orchestrator(f, claude, time);

        var limited = await Say(f, orchestrator, "Oi!");
        var during = await Say(f, orchestrator, "Ainda aí?");

        Assert.Equal(LlmFallbackReason.RateLimited, limited.Fallback);
        Assert.False(string.IsNullOrWhiteSpace(limited.Dialogue)); // as regras falaram, o jogo seguiu
        Assert.Equal(LlmFallbackReason.RateLimited, during.Fallback);
        Assert.Single(api.Bodies); // a segunda nem saiu: respeitou o retry-after
        Assert.Equal(TimeSpan.FromSeconds(20), claude.RetryIn);
        Assert.Contains(log, l => l.Contains("rate-limited") && l.Contains("nova tentativa em 20 s"));
        Assert.DoesNotContain(Memories(f), m => m.Contains("limite", StringComparison.OrdinalIgnoreCase)); // nenhum fato sobre a conta no mundo

        time.Advance(TimeSpan.FromSeconds(19));
        Assert.Equal(LlmFallbackReason.RateLimited, (await Say(f, orchestrator, "E agora?")).Fallback);
        Assert.Single(api.Bodies);
        time.Advance(TimeSpan.FromSeconds(1));
        var back = await Say(f, orchestrator, "E agora?");
        Assert.Equal(LlmFallbackReason.None, back.Fallback);
        Assert.Equal(2, api.Bodies.Count);
        Assert.Equal(TimeSpan.Zero, claude.RetryIn);
    }

    [Theory]
    [InlineData(null, null, 30)] // sem cabeçalho: a espera do provedor
    [InlineData("7", null, 7)]
    [InlineData(null, "2500", 3)] // retry-after-ms, arredondado para cima
    [InlineData("86400", null, 600)] // um dia: o teto (10 min) não cala o Claude pela sessão
    [InlineData("Thu, 01 Jan 1970 00:00:42 GMT", null, 42)] // data HTTP
    public async Task The_wait_follows_the_retry_after_header_in_any_form_with_a_ceiling(string? retryAfter, string? retryAfterMs, int seconds)
    {
        var time = new ManualTimeProvider();
        var (claude, _) = Claude(Sequence(() => Error(429, "rate_limit_error", "slow down", retryAfter: retryAfter, retryAfterMs: retryAfterMs)), time: time);

        var error = await Assert.ThrowsAsync<LlmUnavailableException>(() => claude.GetResponseAsync(new LlmContext("Ana", "Oi", ["greet"])));

        Assert.Equal(LlmFallbackReason.RateLimited, error.Reason);
        Assert.Equal(seconds, (int)Math.Ceiling(error.RetryAfter!.Value.TotalSeconds));
        Assert.Equal(seconds, (int)Math.Ceiling(claude.RetryIn.TotalSeconds));
    }

    [Theory]
    [InlineData(400, "invalid_request_error", "Your credit balance is too low to access the Anthropic API.", null)]
    [InlineData(402, "billing_error", "Payment required", null)]
    [InlineData(429, "rate_limit_error", "monthly spend limit", "enforced_spend_limit_reached")] // o teto de gasto vem como 429
    [InlineData(400, "invalid_request_error", "organization on hold", "organization_on_hold")]
    public async Task No_credit_or_quota_is_its_own_reason_and_waits_before_trying_again(int status, string type, string message, string? code)
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var api = Sequence(() => Error(status, type, message, code), Fine);
        var (claude, _) = Claude(api, time: time);
        var orchestrator = Orchestrator(f, claude, time);

        var broke = await Say(f, orchestrator, "Oi!");
        var again = await Say(f, orchestrator, "Oi?");

        Assert.Equal(LlmFallbackReason.NoCredit, broke.Fallback);
        Assert.Equal(LlmFallbackReason.NoCredit, again.Fallback);
        Assert.Single(api.Bodies);
        Assert.Equal(new AnthropicOptions().NoCreditWait, claude.RetryIn);
        Assert.True(f.Store.Find(f.Session.SessionId)!.IsActive); // a conversa segue aberta, pelas regras
    }

    [Fact]
    public async Task A_dropped_network_is_offline_and_a_short_wait_avoids_hanging_every_turn()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        bool down = true;
        var api = new FakeApi((_, _) => down ? throw new HttpRequestException("No such host is known.") : Task.FromResult(Fine()));
        var (claude, log) = Claude(api, time: time);
        var orchestrator = Orchestrator(f, claude, time);

        var offline = await Say(f, orchestrator, "Oi!");
        await Say(f, orchestrator, "Oi?");

        Assert.Equal(LlmFallbackReason.Offline, offline.Fallback);
        Assert.Single(api.Bodies);
        Assert.Contains(log, l => l.Contains("offline"));
        down = false;
        time.Advance(new AnthropicOptions().OfflineWait);
        Assert.Equal(LlmFallbackReason.None, (await Say(f, orchestrator, "Voltou?")).Fallback);
    }

    [Fact]
    public async Task An_overloaded_api_is_named_and_honours_its_retry_after()
    {
        var time = new ManualTimeProvider();
        var (claude, _) = Claude(Sequence(() => Error(529, "overloaded_error", "Overloaded", retryAfter: "4")), time: time);

        var error = await Assert.ThrowsAsync<LlmUnavailableException>(() => claude.GetResponseAsync(new LlmContext("Ana", "Oi", ["greet"])));

        Assert.Equal(LlmFallbackReason.Overloaded, error.Reason);
        Assert.Equal(TimeSpan.FromSeconds(4), claude.RetryIn);
    }

    [Fact]
    public async Task A_plain_server_error_falls_back_without_a_wait_so_the_next_turn_tries_again()
    {
        var f = Build();
        var api = Sequence(() => Error(500, "api_error", "Internal server error"), Fine);
        var (claude, _) = Claude(api);
        var orchestrator = Orchestrator(f, claude);

        Assert.Equal(LlmFallbackReason.Error, (await Say(f, orchestrator, "Oi!")).Fallback);
        Assert.Equal(TimeSpan.Zero, claude.RetryIn);
        Assert.Equal(LlmFallbackReason.None, (await Say(f, orchestrator, "Oi?")).Fallback);
        Assert.Equal(2, api.Bodies.Count);
    }

    [Fact]
    public async Task A_refused_login_is_not_retried_until_a_new_login_or_the_wait()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var credentials = new FakeCredentials(new LlmCredentialInfo(LlmCredentialKind.Profile, "default", Stamp: 1), "oauth-test-token");
        var api = Sequence(() => Error(401, "authentication_error", "invalid bearer"), Fine);
        var (claude, _) = Claude(api, key: null, credentials: credentials, time: time);
        var orchestrator = Orchestrator(f, claude, time);

        Assert.Equal(LlmFallbackReason.AuthExpired, (await Say(f, orchestrator, "Oi!")).Fallback);
        Assert.Equal(LlmFallbackReason.AuthExpired, (await Say(f, orchestrator, "Oi?")).Fallback);
        Assert.Single(api.Bodies); // o login vencido não é martelado
        credentials.Info = credentials.Info with { Stamp = 2 }; // o jogador rodou `ant auth login` de novo
        Assert.Equal(TimeSpan.Zero, claude.RetryIn);
        Assert.Equal(LlmFallbackReason.None, (await Say(f, orchestrator, "E agora?")).Fallback);
        Assert.Equal(2, api.Bodies.Count);
    }

    /// <summary>Critério 1: com a rede bloqueada (o gate, <c>LW_BLOCK_EGRESS=1</c>), o provedor montado do jeito de produção falha pelo
    /// guarda, e a conversa cai nas regras como "offline". Par de mutação: o mesmo provedor com um transporte sem o guarda (aqui um
    /// <see cref="SocketsHttpHandler"/> cuja conexão é interceptada antes do DNS, então nada sai) não é barrado pelo guarda e a mesma
    /// checagem reprova: o teste sabe distinguir o provedor guardado do que não é.</summary>
    [Fact]
    public async Task With_the_network_blocked_the_provider_built_for_production_fails_by_the_guard()
    {
        Environment.SetEnvironmentVariable(EgressGuard.EnvVar, "1"); // o que o gate já faz (scripts/test.sh); idempotente
        var production = new List<string>();
        var guarded = new AnthropicLlmProvider(new AnthropicOptions { ApiKey = Key }, log: production.Add);

        var error = await Assert.ThrowsAsync<LlmUnavailableException>(() => guarded.GetResponseAsync(new LlmContext("Ana", "Oi", ["greet"])));

        Assert.Equal(LlmFallbackReason.Offline, error.Reason);
        Assert.True(BlockedByGuard(production), string.Join(" | ", production));

        var mutant = new List<string>();
        var unguarded = new AnthropicLlmProvider(new AnthropicOptions { ApiKey = Key }, new SocketsHttpHandler
        {
            ConnectCallback = (_, _) => throw new IOException("conexão de verdade tentada"), // o mutante chegaria à rede
        }, log: mutant.Add);
        await Assert.ThrowsAsync<LlmUnavailableException>(() => unguarded.GetResponseAsync(new LlmContext("Ana", "Oi", ["greet"])));
        Assert.False(BlockedByGuard(mutant), string.Join(" | ", mutant));
    }

    private static bool BlockedByGuard(List<string> log) => log.Any(l => l.Contains("rede bloqueada pelo guarda"));

    /// <summary>Critério 2: a resposta gravada no formato do fio da API (<c>tests/fixtures/claude</c>) vira a fala esperada, e a gravada
    /// fora do schema cai nas regras sem que o texto dela chegue ao mundo.</summary>
    [Fact]
    public async Task A_recorded_reply_becomes_the_expected_turn_and_an_off_schema_one_falls_back()
    {
        var f = Build();
        var (claude, _) = Claude(Recorded("message-ok.json"));

        var turn = await Say(f, Orchestrator(f, claude), "Bom dia, Ana!");

        Assert.Equal(LlmFallbackReason.None, turn.Fallback);
        Assert.Equal("Bom dia! Estou com uma fome danada, mas já vou almoçar. E você, tudo certo?", turn.Dialogue);
        Assert.Equal(("friendly", "greet"), (turn.Emotion, turn.Intent));
        Assert.Equal(new LlmUsage("claude", AnthropicOptions.DefaultModel, 0, 312, 41, 1180, 0), turn.Usage! with { LatencyMs = 0 });

        var g = Build();
        var (off, _) = Claude(Recorded("message-off-schema.json"));
        var rejected = await Say(g, Orchestrator(g, off), "Bom dia, Ana!");
        Assert.Equal(LlmFallbackReason.Invalid, rejected.Fallback);
        Assert.DoesNotContain(Memories(g), m => m.Contains("viajante"));
    }

    private static FakeApi Recorded(string file)
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "LivingWorld.sln"))) dir = Directory.GetParent(dir)!.FullName;
        string body = File.ReadAllText(Path.Combine(dir, "tests", "fixtures", "claude", file));
        return new FakeApi((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        }));
    }

    /// <summary>Critério 5: a mesma conversa, com a mesma resposta aprovada vinda do Claude (servidor falso) ou de um provedor que a
    /// devolve direto, deixa o mundo com o mesmo hash canônico (e volátil): só o DTO aprovado entra, nunca a chamada.</summary>
    [Fact]
    public async Task The_same_approved_reply_from_claude_or_from_a_local_provider_gives_the_same_world_hash()
    {
        var reply = Reply("Oi! Tô com fome, mas tudo bem.", "greet");
        var viaClaude = Build();
        await Say(viaClaude, Orchestrator(viaClaude, Claude(FakeApi.Replying(reply)).Provider), "Oi, Ana!");
        var viaLocal = Build();
        await Say(viaLocal, Orchestrator(viaLocal, new Fixed(AnthropicLlmProvider.Parse(reply))), "Oi, Ana!");

        Assert.Equal(WorldSnapshot.CanonicalHash(viaLocal.World), WorldSnapshot.CanonicalHash(viaClaude.World));
        Assert.Equal(WorldSnapshot.VolatileHash(viaLocal.World), WorldSnapshot.VolatileHash(viaClaude.World));
        Assert.Contains(Memories(viaClaude), m => m.Contains("Tô com fome")); // e a fala aprovada entrou mesmo
    }

    private sealed class Fixed(LlmResponse response) : ILlmProvider
    {
        public Task<LlmResponse> GetResponseAsync(LlmContext context, CancellationToken cancellationToken = default) => Task.FromResult(response);
    }

    /// <summary>Critério 4: o provedor lento é cortado no tempo dele, as regras respondem dentro do orçamento da interação e o medidor
    /// registra o tempo esperado e o turno como "timeout".</summary>
    [Fact]
    public async Task A_slow_provider_is_cut_inside_the_budget_and_the_meter_records_the_timeout()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var (api, reached) = HangingApi();
        var (claude, _) = Claude(api, options: new AnthropicOptions { Timeout = TimeSpan.FromMilliseconds(300) }, time: time);

        var pending = Say(f, Orchestrator(f, claude, time), "Oi!");
        await reached;
        time.Advance(TimeSpan.FromMilliseconds(300));
        var turn = await pending;
        var used = claude.Meter.EndTurn(f.Session.SessionId, turn.Fallback, claude.RetryIn);

        Assert.Equal(LlmFallbackReason.Timeout, turn.Fallback);
        Assert.True(time.Elapsed < Budget);
        Assert.Equal(300, used.LatencyMs);
        Assert.Equal(0, used.Tokens);
        Assert.Equal(1, claude.Meter.Session().Timeouts);
        Assert.Equal(300, claude.Meter.Session().LatencyP95Ms);
    }

    [Fact]
    public async Task The_meter_shows_latency_and_tokens_per_turn_per_conversation_and_for_the_session()
    {
        var f = Build();
        var time = new ManualTimeProvider();
        var api = new FakeApi(async (_, _) =>
        {
            time.Advance(TimeSpan.FromMilliseconds(800)); // a API demora 0,8 s
            await Task.Yield();
            return Ok(Reply(), 900, 60, 700);
        });
        var (claude, _) = Claude(api, time: time);
        var orchestrator = Orchestrator(f, claude, time);

        var first = await Say(f, orchestrator, "Oi!");
        var one = claude.Meter.EndTurn(f.Session.SessionId, first.Fallback, claude.RetryIn);
        var second = await Say(f, orchestrator, "Tudo bem?");
        var two = claude.Meter.EndTurn(f.Session.SessionId, second.Fallback, claude.RetryIn);

        Assert.Equal(new LlmTurnUsage(800, 1_660, 1, 1_660, 800, 1_660, 0), one);
        Assert.Equal(new LlmTurnUsage(800, 1_660, 2, 3_320, 1_600, 3_320, 0), two);
        var session = claude.Meter.Session();
        Assert.Equal((2, 2, 1_800L, 120L, 1_400L, 3_320L), (session.Calls, session.Answered, session.InputTokens, session.OutputTokens, session.CachedTokens, session.Tokens));
        Assert.Equal((800L, 800L, 2, 0), (session.LatencyP50Ms, session.LatencyP95Ms, session.Turns, session.Fallbacks));
    }

    [Fact]
    public void Percentiles_use_the_nearest_rank()
    {
        long[] sorted = [100, 200, 300, 400, 500, 600, 700, 800, 900, 1000];

        Assert.Equal(500, LlmUsageMeter.Percentile(sorted, 0.50));
        Assert.Equal(1000, LlmUsageMeter.Percentile(sorted, 0.95));
        Assert.Equal(0, LlmUsageMeter.Percentile([], 0.95));
    }
}
