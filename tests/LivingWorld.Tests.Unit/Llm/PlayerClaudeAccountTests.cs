using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LivingWorld.AI;
using LivingWorld.Domain.Llm;
using static LivingWorld.Tests.Unit.Llm.ClaudeConversationTests;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>#1458: a conta Claude do jogador, contra uma API de mentira: liga e desliga sem reiniciar, a chave só no cofre, teto de gasto em
/// dinheiro que nunca é passado, e nada sai antes do aceite.</summary>
public sealed class PlayerClaudeAccountTests : IDisposable
{
    private readonly string _settings = Path.Combine(Path.GetTempPath(), "lw-conta-" + Path.GetRandomFileName() + ".json");
    private readonly List<string> _log = [];
    private readonly List<HttpRequestMessage> _sent = [];

    public void Dispose() => File.Delete(_settings);

    private sealed class Clock(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now = now;
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }

    private FakeApi Api(Func<HttpResponseMessage>? talk = null, Func<HttpResponseMessage>? models = null) => new((request, _) =>
    {
        lock (_sent) _sent.Add(request);
        bool model = request.RequestUri!.AbsolutePath.StartsWith("/v1/models", StringComparison.Ordinal);
        return Task.FromResult(model ? models?.Invoke() ?? Model() : talk?.Invoke() ?? Ok(Reply(), 900, 60, 0));
    });

    private static HttpResponseMessage Model() => Json(HttpStatusCode.OK, new JsonObject
    {
        ["id"] = AnthropicOptions.DefaultModel,
        ["type"] = "model",
        ["display_name"] = "Haiku",
        ["created_at"] = "2026-01-01T00:00:00Z",
    });

    private static HttpResponseMessage Json(HttpStatusCode status, JsonNode body) =>
        new(status) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Refusal(HttpStatusCode status, string type, string message) => Json(status,
        new JsonObject { ["type"] = "error", ["error"] = new JsonObject { ["type"] = type, ["message"] = message } });

    private ClaudeAccount Account(HttpMessageHandler api, IKeyVault? vault = null, TimeProvider? time = null) =>
        new(vault ?? new MemoryKeyVault(), _settings, new AnthropicOptions { BaseUrl = "http://fake.anthropic.local", Emotions = Emotions }, api, _log.Add, time);

    private static LlmContext Hello => new("Ana, lavradora", "Oi!", ["greet", "answer"], SessionId: 1);

    [Fact]
    public async Task Linking_testing_switching_off_and_forgetting_take_effect_at_once()
    {
        var account = Account(Api());
        Assert.Equal(("not-linked", null), (account.State, account.Voice));

        Assert.Null(await account.LinkAsync(Key, accepted: true, model: null, capCents: 10));
        Assert.Equal(("linked", "ok", 10), (account.State, account.View().LastTest, account.View().DailyCapCents));
        await account.Voice!.GetResponseAsync(Hello);
        Assert.Equal(["/v1/models/claude-haiku-5-5", "/v1/messages"], _sent.Select(r => r.RequestUri!.AbsolutePath)); // o teste não gasta tokens
        Assert.All(_sent, r => Assert.Equal((Key, false), (r.Headers.GetValues("x-api-key").Single(), r.Headers.Contains("Authorization"))));

        Assert.Null(account.Configure(enabled: false, accepted: false, model: null, capCents: null));
        Assert.Equal(("off", null, true), (account.State, account.Voice, account.View().KeySaved));
        Assert.Equal("off", await account.TestAsync()); // desligada, nem o teste sai do computador
        Assert.Null(account.Configure(enabled: true, accepted: false, model: "claude-sonnet-5-6", capCents: 50)); // o aceite já foi dado
        Assert.Equal("claude-sonnet-5-6", account.Voice!.Options.Model);

        Assert.Null(account.Forget());
        Assert.Equal(("not-linked", null, false, false), (account.State, account.Voice, account.View().KeySaved, account.View().Accepted));
        Assert.Equal("no-key", account.Configure(enabled: true, accepted: true, model: null, capCents: null));
        Assert.Equal(2, _sent.Count);
    }

    [Theory]
    [InlineData(Key, false, "not-accepted")]
    [InlineData("", true, "no-key")]
    [InlineData("minha senha", true, "not-a-key")]
    [InlineData("sk-ant-admin01-falsa", true, "wrong-key-kind")]
    [InlineData("sk-ant-oat01-falsa", true, "wrong-key-kind")] // o login de uma assinatura não pode ser usado por outro programa
    public async Task What_cannot_be_linked_never_leaves_the_computer(string key, bool accepted, string why)
    {
        var account = Account(Api());
        Assert.Equal(why, await account.LinkAsync(key, accepted, null, null));
        Assert.Equal("unknown-model", await account.LinkAsync(Key, true, "outro", null));
        Assert.Equal("bad-cap", await account.LinkAsync(Key, true, null, 0));
        Assert.Empty(_sent);
        Assert.Equal("not-linked", account.State);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "invalid x-api-key", "key-refused")]
    [InlineData(HttpStatusCode.BadRequest, "This API key is not scoped to a workspace", "no-workspace")]
    [InlineData(HttpStatusCode.Forbidden, "no", "forbidden")]
    public async Task A_key_the_api_refuses_is_not_kept(HttpStatusCode status, string message, string why)
    {
        var vault = new MemoryKeyVault();
        var account = Account(Api(models: () => Refusal(status, "invalid_request_error", message)), vault);
        Assert.Equal(why, await account.LinkAsync(Key, true, null, null));
        Assert.Null(vault.Read());
        Assert.Equal("not-linked", account.State);
    }

    [Fact]
    public async Task The_key_is_only_in_the_vault_and_a_restart_finds_the_account_as_it_was()
    {
        var vault = new MemoryKeyVault();
        var account = Account(Api(), vault);
        await account.LinkAsync(Key, true, null, 40);
        await account.Voice!.GetResponseAsync(Hello);
        long spent = account.View().SpentMicros;
        Assert.Equal(120, spent); // 900 × 0,10 + 60 × 0,50

        string file = File.ReadAllText(_settings);
        Assert.DoesNotContain("sk-ant", file + string.Join('\n', _log) + account.View() + account.Voice.Options, StringComparison.Ordinal);
        Assert.False(File.Exists(_settings + ".tmp"));

        var again = Account(Api(), vault);
        Assert.Equal(("linked", 40, spent), (again.State, again.View().DailyCapCents, again.View().SpentMicros));
        Assert.Equal("not-linked", Account(Api(), new MemoryKeyVault()).State); // sem cofre que guarde, a chave some com o jogo
    }

    [Fact]
    public async Task A_key_that_expired_says_so_until_a_good_test()
    {
        bool good = true;
        var account = Account(Api(() => good ? Ok(Reply(), 1, 1, 0) : Refusal(HttpStatusCode.Unauthorized, "authentication_error", "expired")));
        await account.LinkAsync(Key, true, null, null);
        good = false;
        var gone = await Assert.ThrowsAsync<LlmUnavailableException>(() => account.Voice!.GetResponseAsync(Hello));
        Assert.Equal((LlmFallbackReason.AuthExpired, "expired", 0L), (gone.Reason, account.State, account.View().SpentMicros)); // recusada não é cobrada
        good = true;
        Assert.Null(await account.TestAsync());
        Assert.Equal("linked", account.State);
        await account.Voice!.GetResponseAsync(Hello); // e a espera do 401 acabou com o teste bom
    }

    [Fact]
    public async Task The_daily_cap_is_never_passed_even_by_calls_at_the_same_time_and_a_new_day_opens_another()
    {
        var clock = new Clock(new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero));
        var api = Api(() => Ok(Reply(), 8_000, 400, 0)); // 1.000 microdólares por fala
        var account = Account(api, time: clock);
        await account.LinkAsync(Key, true, null, capCents: 1); // 10.000 microdólares

        int refused = 0;
        await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            try { await account.Voice!.GetResponseAsync(Hello); }
            catch (LlmUnavailableException e) when (e.Reason == LlmFallbackReason.Budget) { Interlocked.Increment(ref refused); }
        }));
        int answered = 40 - refused;
        Assert.InRange(answered, 1, 10);
        Assert.Equal(answered * 1_000L, account.View().SpentMicros);
        Assert.Equal(answered, _sent.Count(r => r.RequestUri!.AbsolutePath == "/v1/messages")); // a recusada nem foi à API

        clock.Now = clock.Now.AddDays(1);
        Assert.Equal(0, account.View().SpentMicros);
        await account.Voice!.GetResponseAsync(Hello);
        Assert.Equal(1_000, account.View().SpentMicros);
    }

    [Fact]
    public async Task A_call_that_timed_out_stays_counted_because_the_api_may_have_charged_it()
    {
        var api = new FakeApi((request, cancel) => request.RequestUri!.AbsolutePath == "/v1/messages"
            ? Task.FromException<HttpResponseMessage>(new TimeoutException()) : Task.FromResult(Model()));
        var account = Account(api);
        await account.LinkAsync(Key, true, null, null);
        var late = await Assert.ThrowsAsync<LlmUnavailableException>(() => account.Voice!.GetResponseAsync(Hello));
        Assert.Equal(LlmFallbackReason.Timeout, late.Reason);
        Assert.True(account.View().SpentMicros > 0);
    }

    [Fact]
    public void The_price_of_a_call_and_of_a_conversation_follow_the_table()
    {
        var haiku = ClaudeModels.Find(AnthropicOptions.DefaultModel)!;
        var sonnet = ClaudeModels.Find("claude-sonnet-5-6")!;
        Assert.Equal((150_000L, 500_000L), (haiku.Cost(0, 0, 0, 300_000), haiku.Cost(1_000_000, 0, 0, 0))); // acima de 100 mil de entrada: 5 vezes
        Assert.Equal(12_100_000, sonnet.Cost(1_000_000, 0, 1_000_000, 1_000_000));
        Assert.Equal((1_380L, 45_600L), (haiku.PerConversation, sonnet.PerConversation)); // US$ 0,0014 e US$ 0,046
    }

    /// <summary>O cofre de verdade, com nome próprio e chave de mentira, apagados no fim. Só no Windows.</summary>
    [Fact]
    public void The_windows_vault_keeps_replaces_and_forgets()
    {
        if (!OperatingSystem.IsWindows()) return;
        var vault = new WindowsKeyVault("LivingWorld/test/" + Path.GetRandomFileName());
        try
        {
            Assert.Null(vault.Read());
            vault.Write("sk-ant-falsa-1");
            vault.Write("sk-ant-falsa-2");
            Assert.Equal("sk-ant-falsa-2", vault.Read());
        }
        finally { vault.Delete(); }
        Assert.Null(vault.Read());
        vault.Delete(); // apagar o que não há não falha
    }
}
