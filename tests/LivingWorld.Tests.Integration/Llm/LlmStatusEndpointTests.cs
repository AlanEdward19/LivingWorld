using System.Net;
using System.Net.Http.Json;
using LivingWorld.AI;
using LivingWorld.Api.Conversation;
using LivingWorld.Tests.Shared;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Llm;

/// <summary>#329: <c>GET /llm/status</c> diz ao menu "Conta Claude" se este servidor tem a conta do dono ligada, de que tipo, em que
/// organização e workspace, o modelo e o orçamento, sem nunca mostrar credencial. A fonte de credencial é falsa (registrada no DI): o
/// teste não lê o perfil de quem o roda nem sai para a rede.</summary>
public class LlmStatusEndpointTests
{
    private sealed class FixedCredentials(LlmCredentialInfo info) : ILlmCredentialSource
    {
        public LlmCredentialInfo Describe() => info;
    }

    /// <summary>Servidor com <c>LLM_PROVIDER=claude</c>, sem chave configurada e com a credencial que o teste diz. #60: <paramref name="key"/>
    /// é uma chave de mentira (o pedido vai ao guarda de rede do gate, nunca à API).</summary>
    internal static WebApplicationFactory<Program> ClaudeServer(LlmCredentialInfo credential, string key = "") =>
        new LivingWorldApiFactory().WithWebHostBuilder(b =>
        {
            b.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["LLM_PROVIDER"] = "claude",
                ["ANTHROPIC_API_KEY"] = key,
                ["Anthropic:ApiKey"] = "",
            }));
            b.ConfigureServices(s => s.AddSingleton<ILlmCredentialSource>(new FixedCredentials(credential)));
        });

    private static async Task<LlmStatusResponse> Status(WebApplicationFactory<Program> factory)
    {
        var response = await factory.CreateClient().GetAsync("/llm/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<LlmStatusResponse>())!;
    }

    [Fact]
    public async Task With_the_owners_account_linked_the_status_says_profile_organization_and_workspace()
    {
        using var factory = ClaudeServer(new LlmCredentialInfo(LlmCredentialKind.Profile, "default", "org-teste", "wrkspc_teste", 7));

        var status = await Status(factory);

        Assert.Equal(new LlmStatusResponse("claude", "linked", "profile", "default", "org-teste", "wrkspc_teste", AnthropicOptions.DefaultModel,
            300_000, 300_000, "none", LlmStatusEndpoints.Help, 0, new LlmUsageMeter().Session()), status); // #60: nada gasto ainda
        Assert.Contains("ant auth login", status.Help);
    }

    [Fact]
    public async Task Without_an_account_or_key_the_status_says_not_linked_and_the_one_step()
    {
        using var factory = ClaudeServer(LlmCredentialInfo.None);

        var status = await Status(factory);

        Assert.Equal("not-linked", status.State);
        Assert.Equal("none", status.Credential);
        Assert.Equal("", status.Organization);
        Assert.Contains("ant auth login", status.Help);
    }

    [Fact]
    public async Task A_server_that_talks_by_the_rules_says_off()
    {
        using var factory = new LivingWorldApiFactory().WithWebHostBuilder(b => b.ConfigureAppConfiguration((_, c) =>
            c.AddInMemoryCollection(new Dictionary<string, string?> { ["LLM_PROVIDER"] = "rules" })));

        var status = await Status(factory);

        Assert.Equal("rules", status.Provider);
        Assert.Equal("off", status.State);
    }
}
