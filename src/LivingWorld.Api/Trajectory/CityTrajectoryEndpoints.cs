using LivingWorld.Api.Admin;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.Players;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.World;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Trajectory;

/// <summary>Um caso que os moradores contam. <see cref="Text"/> diz do que se trata; a data é a que eles dão.</summary>
public sealed record CityTale(long ReportId, string Kind, string Text, long ToldTick, double ToldMagnitude);

public sealed record CityMilestoneCause(long EventId, long Tick, string Kind, string Text, string SourceSystem);

public sealed record CityMilestone(
    string Kind, long FirstTick, long LastTick, int Count, long? EventId, Guid? OtherCity, IReadOnlyList<CityMilestoneCause> Causes,
    IReadOnlyList<string> Systems, bool ChainComplete, IReadOnlyDictionary<string, double>? Before, IReadOnlyDictionary<string, double>? After);

/// <summary>O que os moradores contam (<c>view=belief</c>).</summary>
public sealed record CityTalesResponse(Guid CityId, string View, IReadOnlyList<CityTale> Tales);

public sealed record NamedCity(Guid Id, string Name);

/// <summary>O que aconteceu (<c>view=truth</c>). <see cref="Legacy"/> só existe em cidade extinta. <see cref="Cities"/>: o nome das outras
/// cidades citadas, que a tela pode não ter (a que já foi absorvida some da lista de cidades).</summary>
public sealed record CityMilestonesResponse(Guid CityId, string View, IReadOnlyList<CityMilestone> Milestones, SocietyLegacy? Legacy, IReadOnlyList<NamedCity> Cities);

/// <summary>Os números de uma cidade numa virada de ano (#1195).</summary>
public sealed record CityIndicatorYear(int Year, long Tick, IReadOnlyDictionary<string, double> Metrics);

public sealed record CityIndicatorsHistory(Guid CityId, IReadOnlyList<CityIndicatorYear> Years);

/// <summary><c>GET /cities/{id}/trajectory?view=belief|truth</c> (issue #125 fatia B). Sem <c>view</c>, responde o que os moradores contam.
/// A verdade exige o mesmo cabeçalho de motor de <c>/history/truth</c> e sai em outro formato: as duas visões nunca vêm juntas.
/// Quem leu a verdade de uma cidade fica na auditoria do console, com o nome de <c>X-Admin-Actor</c>.</summary>
public static class CityTrajectoryEndpoints
{
    public const string Belief = "belief", Truth = "truth", AuditAction = "city.truth", UnnamedReader = "engine",
        IndicatorsAuditAction = "city.indicators", Spectator = "espectador";

    /// <summary>Quantos dias do mundo depois da última pessoa conduzida a verdade se abre a quem assiste (<c>HISTORY_SPECTATOR_WAIT_DAYS</c>).</summary>
    public const int SpectatorWaitDays = 30;

    public static void MapCityTrajectoryEndpoints(this WebApplication app, WorldHost host, PlayerLogStore players)
    {
        app.MapGet("/cities/{id:guid}/trajectory", (HttpContext http, IConfiguration config, SavedWorldLibrary library, AdminAuditStore audit, Guid id, string? view) =>
        {
            var city = new CityId(id);
            switch (view ?? Belief)
            {
                case Belief:
                    lock (library.Gate)
                    {
                        var tales = SocietyTaleQuery.Of(host.Current, city);
                        return tales.IsSuccess
                            ? Results.Ok(new CityTalesResponse(id, Belief, tales.Value!.Select(t => new CityTale(t.ReportId, t.Kind, LivingEventPresentationCatalog.Describe(Enum.Parse<WorldEventKind>(t.Kind), t.Milestone), t.ToldTick, t.ToldMagnitude)).ToList()))
                            : Results.NotFound(tales.Error);
                    }

                case Truth:
                    return Truthfully(http, config, host, library, players, audit, city, AuditAction, (world, scope, events) =>
                    {
                        var milestones = SocietyTrajectoryQuery.Of(world, city, events, scope, CityYearbook.SeriesOf(world, city)).Value!;
                        var legacy = SocietyLegacyQuery.Of(world, city, events, scope).Value;
                        var cited = milestones.Select(m => m.OtherCity).Append(legacy?.Heir).Concat((legacy?.Daughters ?? []).Select(d => (Guid?)d.City));
                        return (new CityMilestonesResponse(id, Truth, milestones.Select(ToDto).ToList(), legacy,
                            cited.OfType<Guid>().Distinct().Order().Select(c => world.FindCity(new CityId(c))).OfType<City>().Select(c => new NamedCity(c.Id.Value, c.Name)).ToList()), milestones.Count);
                    });

                default:
                    return Results.BadRequest($"view: use {Belief} ou {Truth}");
            }
        })
        .Produces<CityTalesResponse>(StatusCodes.Status200OK)
        .Produces<string>(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces<string>(StatusCodes.Status404NotFound)
        .Produces<string>(StatusCodes.Status409Conflict);

        // #1195: os números da cidade a cada virada de ano, da mesma verdade
        app.MapGet("/cities/{id:guid}/indicators/history", (HttpContext http, IConfiguration config, SavedWorldLibrary library, AdminAuditStore audit, Guid id) =>
            Truthfully(http, config, host, library, players, audit, new CityId(id), IndicatorsAuditAction, (world, _, _) =>
            {
                var years = CityYearbook.SeriesOf(world, new CityId(id)).Select(y => new CityIndicatorYear(y.Year, y.Tick, y.Cities[0].Metrics)).ToList();
                return (new CityIndicatorsHistory(id, years), years.Count);
            }))
        .Produces<CityIndicatorsHistory>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces<string>(StatusCodes.Status404NotFound)
        .Produces<string>(StatusCodes.Status409Conflict);
    }

    /// <summary>Uma leitura da verdade: confere quem pode, lê o registro com o mundo andando (#1194), monta a resposta com ele parado e deixa a leitura na auditoria. A verdade é de quem
    /// tem a credencial do motor ou, sem ela, de quem só assiste um mundo que ninguém joga (#1196).</summary>
    private static IResult Truthfully<T>(HttpContext http, IConfiguration config, WorldHost host, SavedWorldLibrary library, PlayerLogStore players, AdminAuditStore audit,
        CityId city, string action, Func<WorldState, EngineScope, IReadOnlyList<WorldEvent>, (T Body, int Hits)> answer)
    {
        var engine = EngineScope.TryGrant(http.Request.Headers[HistoryEndpoints.ScopeHeader].FirstOrDefault(), config["HISTORY_ENGINE_SCOPE_TOKEN"]);
        int wait = config.GetValue<int?>("HISTORY_SPECTATOR_WAIT_DAYS") ?? SpectatorWaitDays;
        EngineScope? Scope() => engine ?? EngineScope.ForSpectator(host.Current,
            library.CurrentAndMothers().Select(w => players.LastConductedMs(w.ToString("D"))).Max(), wait);

        WorldState world;
        SavedWorldLibrary.EventReading? reading;
        lock (library.Gate)
        {
            if (Scope() is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            world = host.Current;
            if (world.FindCity(city) is null) return Results.NotFound("City: não existe");
            reading = action == AuditAction ? library.ReadEvents(SocietyMilestones.EventKinds) : null; // os números já estão no mundo
        }

        IReadOnlyList<WorldEvent> events;
        using (reading) events = reading is null ? [] : SocietyTrajectoryQuery.OnlyOf(city, reading.Events());

        (T Body, int Hits) told;
        long tick;
        lock (library.Gate)
        {
            if (!ReferenceEquals(host.Current, world)) return Results.Conflict("O mundo aberto mudou durante a leitura. Peça de novo.");
            if (Scope() is not { } scope) return Results.StatusCode(StatusCodes.Status403Forbidden); // alguém começou a jogar enquanto se lia
            told = answer(world, scope, events);
            tick = world.CurrentDate.TotalHours;
        }

        string? reader = http.Request.Headers[AdminEndpoints.ActorHeader].FirstOrDefault();
        audit.Append(BranchId.Root, tick, string.IsNullOrWhiteSpace(reader) ? engine is null ? Spectator : UnnamedReader : reader.Trim(), action, city.Value.ToString(), $"hits={told.Hits}");
        return Results.Ok(told.Body);
    }

    private static CityMilestone ToDto(SocietyMilestone m) => new(
        m.Kind, m.FirstTick, m.LastTick, m.Count, m.EventId, m.OtherCity,
        m.Causes.Select(c => new CityMilestoneCause(c.EventId, c.Tick, c.Kind, TextOf(c.Kind), c.SourceSystem)).ToList(),
        m.Systems, m.ChainComplete, m.Before, m.After);

    private static string TextOf(string kind) => LivingEventPresentationCatalog.Describe(Enum.Parse<WorldEventKind>(kind));
}
