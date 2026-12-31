using LivingWorld.Api.Admin;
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
            host.Current is { Cosmos: { } cosmos } world ? Results.Ok(CosmosView.Universe(cosmos, world.CurrentDate.TotalMilliseconds, world.Place)) : Off());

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
                : cosmos.FindSystem(id) is { } system ? Results.Ok(CosmosView.System(cosmos, system)) : Results.NotFound(new { error = "sistema não existe neste universo" }));

        // a janela [fromMs, toMs) em ms do mundo; sem ela, os próximos 365 dias. #1181: quem vem de outro mundo ninguém daqui espera: sem o token
        // de admin, uma chegada só sai depois de acontecer (o que se vê antes é a luz, em /cosmos/voyages)
        app.MapGet("/cosmos/events", (long? fromMs, long? toMs, string? kinds, HttpContext http, IConfiguration config) =>
        {
            if (host.Current is not { Cosmos: { } cosmos } world) return Off();
            double most = cosmos.Rules.Events.MaxWindowDays;
            long from = fromMs ?? world.CurrentDate.TotalMilliseconds, to = toMs ?? from + (long)(Math.Min(365, most) * CosmosEvents.DayMs);
            if (from < 0 || from > MaxTimeMs) return Results.BadRequest(new { error = $"fromMs: de 0 a {MaxTimeMs}" });
            if (to <= from || (to - from) / CosmosEvents.DayMs > most) return Results.BadRequest(new { error = FormattableString.Invariant($"toMs: depois de fromMs, até {most} dias") });
            var wanted = new HashSet<CosmosEventKind>();
            foreach (string kind in (kinds ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (char.IsLetter(kind[0]) && Enum.TryParse<CosmosEventKind>(kind, ignoreCase: true, out var known)) wanted.Add(known);
                else return Results.BadRequest(new { error = $"kinds: não existe '{kind}'" });
            var events = LivingWorld.Simulation.Cosmos.Landings.Window(world, from, to, wanted.Count == 0 ? null : wanted.Contains);
            if (AdminEndpoints.Authorize(http, config) is null)
                events = LivingWorld.Simulation.Cosmos.Landings.Known(events, world.CurrentDate.TotalMilliseconds);
            return Results.Ok(CosmosView.Events(cosmos, events, from, to));
        });
    }

    private const int MaxSector = 1_000_000;

    /// <summary>Cem mil anos: longe de estourar a conta de tempo.</summary>
    private const long MaxTimeMs = 3_155_760_000_000_000;

    private static IResult Off() => Results.NotFound(new { error = "este mundo não tem o bloco Cosmos" });
}
