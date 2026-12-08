using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LivingWorld.Tests.Integration.World;

/// <summary>#326: a API recém-subida com o banco em disco (o mesmo arranjo do <c>run.cmd</c>) recebe as primeiras
/// requisições do menu todas de uma vez — o início rápido pede períodos, o período do sandbox, os mundos e a identidade
/// do mundo em paralelo. Antes do conserto todas as requisições dividiam uma única <c>SqliteConnection</c> e o SQLite
/// respondia "database is locked" (500 em <c>GET /periods/sandbox-casal</c>).</summary>
public class ParallelStartupRequestsTests
{
    private static readonly string[] MenuRoutes =
        ["/periods", "/periods/sandbox-casal", "/periods/vila-pequena", "/periods/sandbox-casal/catalog", "/worlds", "/world/info", "/world/calendar"];

    [Theory]
    [InlineData(true)]  // run.cmd: arquivo em disco
    [InlineData(false)] // testes: :memory:
    public async Task Fresh_api_answers_parallel_menu_requests_without_server_errors(bool onDisk)
    {
        string root = Path.Combine(Path.GetTempPath(), "lw-326-" + Path.GetRandomFileName());
        Directory.CreateDirectory(root);
        try
        {
            await using var factory = new WebApplicationFactory<global::Program>().WithWebHostBuilder(b =>
            {
                b.UseSetting("ConnectionStrings:World", onDisk ? $"Data Source={Path.Combine(root, "livingworld.db")}" : "Data Source=:memory:");
                if (onDisk) b.UseSetting("WorldsDirectory", Path.Combine(root, "worlds"));
                b.UseSetting("TICK_LOOP_ENABLED", "false");
            });
            var client = factory.CreateClient();

            // Várias rodadas, cada uma com todas as rotas do menu ao mesmo tempo, como o cliente faz no primeiro clique.
            var requests = Enumerable.Range(0, 30).SelectMany(_ => MenuRoutes)
                .Select(async route => (route, (await client.GetAsync(route)).StatusCode));
            var answers = await Task.WhenAll(requests);

            string[] failures = [.. answers.Where(a => a.StatusCode != HttpStatusCode.OK).Select(a => $"{a.route} → {(int)a.StatusCode}")];
            Assert.Equal([], failures);
        }
        finally
        {
            // #351: sem ClearAllPools aqui: parar o host fecha o pool do banco dele e os mundos salvos, e a pasta sai no Windows.
            Directory.Delete(root, recursive: true);
        }
    }
}
