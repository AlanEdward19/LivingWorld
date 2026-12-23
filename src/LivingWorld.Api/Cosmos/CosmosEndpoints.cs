using LivingWorld.Domain.Cosmos;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Cosmos;

/// <summary>#688 (ADR-0067): leitura do universo do mundo aberto (contrato do épico #687, formato em <c>docs/domain/cosmos.md</c>). Só leitura e
/// sem mensagem por quadro: o cliente recebe a órbita e faz a conta de Kepler. Mundo sem o bloco <c>Cosmos</c>: 404.</summary>
public static class CosmosEndpoints
{
    public static void MapCosmosEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/cosmos/universe", () =>
            host.Current is { Cosmos: { } cosmos } world ? Results.Ok(CosmosView.Universe(cosmos, world.CurrentDate.TotalMilliseconds)) : Off());

        app.MapGet("/cosmos/systems", (int? sx, int? sy, int? sz, int? r, double? minLuminosity) =>
        {
            if (host.Current.Cosmos is not { } cosmos) return Off();
            var home = cosmos.Home.Star.Address.Sector;
            int radius = r ?? 0, limit = cosmos.Rules.Galaxy.MaxQueryRadius;
            if (radius < 0 || radius > limit) return Results.BadRequest(new { error = $"r: de 0 a {limit}" });
            var center = new SectorCoord(sx ?? home.X, sy ?? home.Y, sz ?? home.Z);
            if (Math.Abs((long)center.X) > MaxSector || Math.Abs((long)center.Y) > MaxSector || Math.Abs((long)center.Z) > MaxSector)
                return Results.BadRequest(new { error = $"sx, sy, sz: de -{MaxSector} a {MaxSector}" });
            return Results.Ok(CosmosView.Sector(cosmos, center, radius, minLuminosity ?? 0));
        });

        app.MapGet("/cosmos/systems/{id}", (string id) =>
            host.Current.Cosmos is not { } cosmos ? Off()
                : cosmos.FindSystem(id) is { } system ? Results.Ok(CosmosView.System(system)) : Results.NotFound(new { error = "sistema não existe neste universo" }));
    }

    private const int MaxSector = 1_000_000;

    private static IResult Off() => Results.NotFound(new { error = "este mundo não tem o bloco Cosmos" });
}
