using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.World;

/// <summary><c>GET /cultures/{id}/technologies?fromTick=</c>: os designs que a cultura tem (quem sabe, peças) e os que perdeu (200) ou 404 (#175).</summary>
public static class CultureTechnologyEndpoints
{
    public static void MapCultureTechnologyEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/cultures/{id:int}/technologies", (int id, long? fromMs) =>
        {
            var result = CultureTechnologyQuery.Of(host.Current, new CultureId(id), LivingWorld.Api.Realtime.WireMillis.HoursFrom(fromMs ?? 0));
            return result.IsSuccess ? Results.Ok(result.Value) : Results.NotFound();
        }).WithStillWorld();
    }
}
