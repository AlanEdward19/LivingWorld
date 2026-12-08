using System.Net;
using System.Text;
using System.Text.Json;
using Anthropic.Credentials;
using LivingWorld.AI;
using LivingWorld.Domain.Llm;
using static LivingWorld.Tests.Unit.Llm.ClaudeConversationTests;

namespace LivingWorld.Tests.Unit.Llm;

/// <summary>Fonte de credencial falsa (#329): diz o que "resolveu" e, se for o caso, entrega um token fixo ao cliente. Sem rede, sem ler a
/// máquina (nem o perfil de verdade de quem roda o teste).</summary>
internal sealed class FakeCredentials(LlmCredentialInfo info, string? token = null) : ILlmCredentialSource
{
    public LlmCredentialInfo Info { get; set; } = info;

    public LlmCredentialInfo Describe() => Info;

    public IAccessTokenProvider? TokenProvider => token is null ? null : new FixedToken(token);

    private sealed class FixedToken(string value) : IAccessTokenProvider
    {
        public ValueTask<AccessToken> GetTokenAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(new AccessToken(value, null));

        public void Dispose()
        {
        }
    }
}

/// <summary>#329: falar com os NPCs ligando a conta Claude do dono do servidor (perfil OAuth do <c>ant auth login</c>) em vez de colar
/// uma chave. Com o perfil e sem chave, a conversa vai pelo Claude com o token do perfil; sem nada, cai nas regras com
/// <c>no-credential</c>; um 401 cai com <c>auth-expired</c> e manda rodar <c>ant auth login</c>; o token nunca aparece.</summary>
public class ClaudeAccountTests
{
    private const string Token = "oauth-test-NAO-VAZAR-456";

    private static LlmCredentialInfo Linked(long stamp = 1) => new(LlmCredentialKind.Profile, "default", "org-teste", "wrkspc_teste", stamp);

    [Fact]
    public async Task With_the_account_linked_and_no_key_the_conversation_goes_through_claude_with_the_profile_token()
    {
        var f = Build();
        string? auth = null, apiKey = null;
        var api = new FakeApi((request, _) =>
        {
            auth = request.Headers.Authorization?.ToString();
            apiKey = request.Headers.TryGetValues("x-api-key", out var v) ? string.Join(",", v) : null;
            return Task.FromResult(Ok(Reply(), 900, 60, 0));
        });
        var (claude, log) = Claude(api, key: null, credentials: new FakeCredentials(Linked(), Token));

        var turn = await Say(f, Orchestrator(f, claude), "Bom dia!");

        Assert.Equal(LlmFallbackReason.None, turn.Fallback);
        Assert.Equal("Bearer " + Token, auth); // o token do perfil, como Bearer; nenhuma chave
        Assert.Null(apiKey);
        Assert.Equal(LlmCredentialKind.Profile, claude.Credential.Kind);
        Assert.DoesNotContain(log, l => l.Contains(Token));
    }

    [Fact]
    public async Task Linking_the_account_while_the_server_runs_needs_no_restart()
    {
        var f = Build();
        var api = FakeApi.Replying(Reply());
        var credentials = new FakeCredentials(LlmCredentialInfo.None, Token);
        var (claude, _) = Claude(api, key: null, credentials: credentials);
        var orchestrator = Orchestrator(f, claude);

        var before = await Say(f, orchestrator, "Oi!");
        credentials.Info = Linked(); // o dono rodou `ant auth login` com o servidor ligado
        var after = await Say(f, orchestrator, "Oi de novo!");

        Assert.Equal(LlmFallbackReason.NoCredential, before.Fallback);
        Assert.Equal(LlmFallbackReason.None, after.Fallback);
        Assert.Single(api.Bodies);
        Assert.Equal(LlmFallbackReason.None, claude.LastFallback);
    }

    [Fact]
    public async Task A_refused_credential_falls_back_as_auth_expired_until_a_new_login()
    {
        var f = Build();
        bool refuse = true;
        var api = new FakeApi((_, _) => Task.FromResult(refuse
            ? new HttpResponseMessage(HttpStatusCode.Unauthorized)
            {
                Content = new StringContent("{\"type\":\"error\",\"error\":{\"type\":\"authentication_error\",\"message\":\"Bearer " + Token + "\"}}",
                    Encoding.UTF8, "application/json"),
            }
            : Ok(Reply(), 900, 60, 0)));
        var credentials = new FakeCredentials(Linked(stamp: 1), Token);
        var (claude, log) = Claude(api, key: null, credentials: credentials);
        var orchestrator = Orchestrator(f, claude);

        var expired = await Say(f, orchestrator, "Oi!");

        Assert.Equal(LlmFallbackReason.AuthExpired, expired.Fallback);
        Assert.False(string.IsNullOrWhiteSpace(expired.Dialogue)); // as regras responderam
        Assert.True(claude.IsExpired(claude.Credential));
        Assert.Contains(log, l => l.Contains("ant auth login"));
        Assert.DoesNotContain(log, l => l.Contains(Token));
        Assert.DoesNotContain(Token, JsonSerializer.Serialize(expired));
        var direct = await Assert.ThrowsAsync<LlmUnavailableException>(() => claude.GetResponseAsync(new LlmContext("Ana", "Oi", ["greet"])));
        Assert.Contains("ant auth login", direct.Message);
        Assert.DoesNotContain(Token, direct.ToString());

        credentials.Info = Linked(stamp: 2); // novo `ant auth login`: o perfil foi regravado
        Assert.False(claude.IsExpired(claude.Credential));
        refuse = false;
        var back = await Say(f, orchestrator, "E agora?");
        Assert.Equal(LlmFallbackReason.None, back.Fallback);
        Assert.Equal(LlmFallbackReason.None, claude.LastFallback);
    }

    [Fact]
    public void A_configured_key_still_works_as_the_alternative_and_wins_over_the_profile()
    {
        var (claude, _) = Claude(FakeApi.Replying(Reply()), key: Key, credentials: new FakeCredentials(Linked(), Token));

        Assert.Equal(LlmCredentialKind.ApiKey, claude.Credential.Kind);
        Assert.Equal("key", claude.Credential.Code);
    }

    [Fact]
    public void The_profile_names_come_from_the_config_file_and_never_from_the_credentials_file()
    {
        string dir = Path.Combine(Path.GetTempPath(), "lw-329-" + Path.GetRandomFileName());
        Directory.CreateDirectory(Path.Combine(dir, "configs"));
        Directory.CreateDirectory(Path.Combine(dir, "credentials"));
        try
        {
            File.WriteAllText(Path.Combine(dir, "active_config"), "jogo\n");
            File.WriteAllText(Path.Combine(dir, "configs", "jogo.json"),
                "{\"authentication\":{\"type\":\"user_oauth\"},\"organization_id\":\"org-123\",\"workspace_id\":\"wrkspc_456\"}");
            File.WriteAllText(Path.Combine(dir, "credentials", "jogo.json"), "{\"access_token\":\"" + Token + "\"}");

            var names = ProfileFiles.Read(dir, profileFromEnvironment: null);
            var chosen = ProfileFiles.Read(dir, profileFromEnvironment: "outro");
            var unsafeName = ProfileFiles.Read(dir, profileFromEnvironment: "../credentials/jogo");

            Assert.Equal(new ProfileFiles.Names("jogo", "org-123", "wrkspc_456", names.Stamp), names);
            Assert.NotNull(names.Stamp); // só a data do arquivo de credenciais
            Assert.Equal(new ProfileFiles.Names("outro", null, null), chosen); // ANTHROPIC_PROFILE vence o active_config
            Assert.Equal("default", unsafeName.Profile);
            Assert.DoesNotContain(Token, JsonSerializer.Serialize(names));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
