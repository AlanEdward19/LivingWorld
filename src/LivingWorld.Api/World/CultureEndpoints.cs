using LivingWorld.Simulation.Cultures;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.World;

/// <summary><c>GET /cultures</c> (#115): as culturas do mundo e o perfil de cada cidade, com a distância entre elas (200), ou 404 num
/// mundo sem o bloco de cultura.</summary>
public static class CultureEndpoints
{
    public static void MapCultureEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/cultures", () =>
        {
            var result = CultureQuery.Of(host.Current);
            return result.IsSuccess ? Results.Ok(result.Value) : Results.NotFound();
        });
    }
}
