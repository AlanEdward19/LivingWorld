using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Llm;
using LivingWorld.Simulation.Narrative;
using LivingWorld.Simulation.Scenarios;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Shared;

/// <summary>Host ASP.NET in-process para testes de endpoint — sempre SQLite <c>:memory:</c> e
/// tick loop desligado, independentemente do ambiente da sessão (<c>run.cmd</c>). Preferir
/// <see cref="ApiEndpointCollection"/> (leitura compartilhada) ou
/// <see cref="IClassFixture{TFixture}"/> (mutadores de <see cref="WorldHost"/>) a
/// <c>new WebApplicationFactory&lt;Program&gt;()</c> por teste: cada boot paga Migrate +
/// ScenarioRunner + DI. Um host <b>não</b> é thread-safe para mutação/leitura concorrente.</summary>
public sealed class LivingWorldApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Token de admin dos testes; as rotas de controle do relógio exigem <c>X-Admin-Token</c> com este valor.</summary>
    public const string AdminToken = "test-admin-token";

    /// <summary>Cliente já autenticado como admin.</summary>
    public HttpClient CreateAdminClient()
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Add("X-Admin-Token", AdminToken);
        return client;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:World"] = "Data Source=:memory:",
                ["TICK_LOOP_ENABLED"] = "false",
                ["ADMIN_TOKEN"] = AdminToken,
            });
        });
    }

    /// <summary>Recria o mundo canônico do host (mesmo shape de <c>Program.cs</c> no bootstrap)
    /// sem subir outro ASP.NET — barato vs. nova factory. Use entre testes que mutam
    /// <see cref="WorldHost"/> via <c>Replace</c> ou tick loop.</summary>
    public void ResetCanonicalWorld(ulong seed = 1, int initialPopulation = 20)
    {
        var worldHost = Services.GetRequiredService<WorldHost>();
        var sessions = Services.GetRequiredService<ConversationSessionStore>();
        var chronicles = Services.GetRequiredService<ChronicleGenerationSystem>();
        var sink = Services.GetRequiredService<BufferingWorldEventSink>();
        var (world, _) = ScenarioRunner.Create(seed, initialPopulation: initialPopulation, historyRules: HistoryRules.Default);
        // como quem troca de mundo no jogo: o save que ainda se codifica termina, e o que o mundo de antes viveu não entra no registro do novo
        var library = Services.GetRequiredService<SavedWorldLibrary>();
        lock (library.Gate)
        {
            library.FinishDailySave(wait: true);
            sink.DrainAll();
        }
        var clock = new WorldClock(
            ScenarioRunner.DefaultSystems(
                conversationSessions: sessions, chronicles: chronicles, extraordinary: world.Extraordinary),
            sink: sink);
        worldHost.Replace(world, clock);
        Services.GetRequiredService<SimulationHost>().Pause();
    }
}
