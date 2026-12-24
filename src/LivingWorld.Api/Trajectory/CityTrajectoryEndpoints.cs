using LivingWorld.Api.Admin;
using LivingWorld.Api.Narrative;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.World;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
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

/// <summary><c>GET /cities/{id}/trajectory?view=belief|truth</c> (issue #125 fatia B). Sem <c>view</c>, responde o que os moradores contam.
/// A verdade exige o mesmo cabeçalho de motor de <c>/history/truth</c> e sai em outro formato: as duas visões nunca vêm juntas.
/// Quem leu a verdade de uma cidade fica na auditoria do console, com o nome de <c>X-Admin-Actor</c>.</summary>
public static class CityTrajectoryEndpoints
{
    public const string Belief = "belief", Truth = "truth", AuditAction = "city.truth", UnnamedReader = "engine";

    public static void MapCityTrajectoryEndpoints(this WebApplication app, WorldHost host) =>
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
                            ? Results.Ok(new CityTalesResponse(id, Belief, tales.Value!.Select(t => new CityTale(t.ReportId, t.Kind, TextOf(t), t.ToldTick, t.ToldMagnitude)).ToList()))
                            : Results.NotFound(tales.Error);
                    }

                case Truth:
                    var scope = EngineScope.TryGrant(http.Request.Headers[HistoryEndpoints.ScopeHeader].FirstOrDefault(), config["HISTORY_ENGINE_SCOPE_TOKEN"]);
                    if (scope is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
                    CityMilestonesResponse truth;
                    long tick;
                    lock (library.Gate)
                    {
                        if (host.Current.FindCity(city) is null) return Results.NotFound("City: não existe");
                        var events = library.EventsWithCauses(SocietyMilestones.EventKinds);
                        var milestones = SocietyTrajectoryQuery.Of(host.Current, city, events, scope).Value!;
                        var legacy = SocietyLegacyQuery.Of(host.Current, city, events, scope).Value;
                        var cited = milestones.Select(m => m.OtherCity).Append(legacy?.Heir).Concat((legacy?.Daughters ?? []).Select(d => (Guid?)d.City));
                        tick = host.Current.CurrentDate.TotalHours;
                        truth = new CityMilestonesResponse(id, Truth, milestones.Select(ToDto).ToList(), legacy,
                            cited.OfType<Guid>().Distinct().Order().Select(c => host.Current.FindCity(new CityId(c))).OfType<City>().Select(c => new NamedCity(c.Id.Value, c.Name)).ToList());
                    }
                    string? reader = http.Request.Headers[AdminEndpoints.ActorHeader].FirstOrDefault();
                    audit.Append(BranchId.Root, tick, string.IsNullOrWhiteSpace(reader) ? UnnamedReader : reader.Trim(), AuditAction, id.ToString(), $"hits={truth.Milestones.Count}");
                    return Results.Ok(truth);

                default:
                    return Results.BadRequest($"view: use {Belief} ou {Truth}");
            }
        })
        .Produces<CityTalesResponse>(StatusCodes.Status200OK)
        .Produces<string>(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status403Forbidden)
        .Produces<string>(StatusCodes.Status404NotFound);

    private static CityMilestone ToDto(SocietyMilestone m) => new(
        m.Kind, m.FirstTick, m.LastTick, m.Count, m.EventId, m.OtherCity,
        m.Causes.Select(c => new CityMilestoneCause(c.EventId, c.Tick, c.Kind, TextOf(c.Kind), c.SourceSystem)).ToList(),
        m.Systems, m.ChainComplete, m.Before, m.After);

    /// <summary>O relato que resume o ano de uma cidade (#827) fala de muita gente; o do dia, de uma pessoa. Sem a contagem: ela é a verdadeira.</summary>
    internal static string TextOf(SocietyTale tale) => tale.Milestone switch
    {
        SocietyMilestones.Famine => "A fome matou várias pessoas no mesmo ano",
        SocietyMilestones.Thirst => "A sede matou várias pessoas no mesmo ano",
        SocietyMilestones.Emigration => "Várias pessoas foram embora no mesmo ano",
        SocietyMilestones.Arrival => "Várias pessoas chegaram no mesmo ano",
        _ => TextOf(tale.Kind),
    };

    private static string TextOf(string kind) => LivingEventPresentationCatalog.Describe(Enum.Parse<WorldEventKind>(kind));
}
