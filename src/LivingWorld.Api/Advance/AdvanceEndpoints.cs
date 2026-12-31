using LivingWorld.Api.Admin;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Advance;

/// <summary>#1466: a resposta de um jogador ao pedido de outro, ou quem dá uma ordem ao avanço.</summary>
public sealed record AdvanceOrderRequest(string? PlayerId = null, bool? Agree = null, string? Body = null);

public sealed record AdvanceChoice(string Id, string Label, string? Tip = null, bool? On = null, bool? NeedsPerson = null, string? Why = null);

/// <summary>#1466: o que a tela de «Avançar até» oferece neste mundo. <paramref name="Why"/> numa escolha diz por que ela não vale agora.</summary>
public sealed record AdvanceOptionsView(IReadOnlyList<int> Years, int MaxYears, long NowMs, long HoursPerYear, IReadOnlyList<AdvanceChoice> Happenings, IReadOnlyList<AdvanceChoice> Stops,
    IReadOnlyList<AdvanceChoice> Bodies, bool CanReturn, int PlayersPresent);

/// <summary>#1466: <c>/simulation/advance</c>. <c>GET</c> é aberto, como o status do relógio; pedir e conduzir é do administrador (<c>X-Admin-Token</c>, com auditoria) ou de quem está
/// num personagem, pela identidade de jogador de sempre.</summary>
public static class AdvanceEndpoints
{
    public static void MapAdvanceEndpoints(this WebApplication app, AdvanceService advance, WorldHost host, PlayerSessionTokens tokens, PlayerAuthPolicy policy)
    {
        app.MapGet("/simulation/advance", () => Results.Ok(advance.View()));

        app.MapGet("/simulation/advance/options", () =>
        {
            var world = host.Current;
            return Results.Ok(new AdvanceOptionsView(advance.Options.Years, advance.Options.MaxYears, world.CurrentDate.TotalMilliseconds, world.Calendar.HoursPerYear,
                [.. advance.Options.Happenings.Select(h => new AdvanceChoice(h.Id, h.Label, h.Tip, NeedsPerson: h.Of is not null,
                    Why: h.NeedsMultiverse && world.Multiverse is null ? "Este mundo não tem outros universos, e as cidades ainda não guerreiam entre si." : null))],
                [.. advance.Options.Stops.Select(s => new AdvanceChoice(s.Id, s.Label, On: s.On))],
                [
                    new(AdvanceService.Live, "Viver sozinho e me devolver o corpo", "O personagem envelhece e decide a própria vida: trabalho, dinheiro, casamento, filhos. Pode morrer, e não há como evitar. No fim você volta a ele."),
                    new(AdvanceService.Watch, "Viver sozinho e eu só observo", "O personagem segue a vida dele do mesmo jeito, também depois do avanço. Você fica observando."),
                ], world.Multiverse is not null, LivingWorld.Simulation.Players.PlayerService.PlayersPresent(world)));
        });

        app.MapPost("/simulation/advance", (HttpContext http, IConfiguration config, AdminAuditStore audit, AdvanceRequest request) =>
        {
            if (Refusal(http, config, request.PlayerId) is { } refused) return refused;
            var admin = AdminEndpoints.Authorize(http, config);
            var reply = advance.Ask(request, request.PlayerId, admin is not null);
            if (reply.Ok) Note(audit, admin, "world.advance", $"goal={reply.View!.Goal};untilMs={reply.View.UntilMs}");
            return Said(reply);
        });

        app.MapPost("/simulation/advance/answer", (HttpContext http, IConfiguration config, AdvanceOrderRequest request) =>
        {
            if (request.PlayerId is not { Length: > 0 } player) return Results.BadRequest(new { error = "playerId: obrigatório" });
            return PlayerEndpoints.Identify(http, tokens, policy.Required, player) ?? Said(advance.Answer(player, request.Agree == true, request.Body));
        });

        foreach (string order in (string[])["pause", "resume", "stop", "close"])
            app.MapPost($"/simulation/advance/{order}", (HttpContext http, IConfiguration config, AdminAuditStore audit, AdvanceOrderRequest request) =>
            {
                if (Refusal(http, config, request.PlayerId) is { } refused) return refused;
                var admin = AdminEndpoints.Authorize(http, config);
                var reply = advance.Order(order, request.PlayerId, admin is not null);
                if (reply.Ok) Note(audit, admin, $"world.advance-{order}", "");
                return Said(reply);
            });

        IResult? Refusal(HttpContext http, IConfiguration config, string? player) =>
            player is not null ? PlayerEndpoints.Identify(http, tokens, policy.Required, player)
            : AdminEndpoints.Authorize(http, config) is null ? Results.StatusCode(StatusCodes.Status403Forbidden) : null;

        void Note(AdminAuditStore audit, AdminAccess? admin, string action, string detail)
        {
            if (admin is { } access) audit.Append(BranchId.Root, host.Current.CurrentDate.TotalHours, access.Actor, action, "world", detail);
        }
    }

    private static IResult Said(AdvanceReply reply) => reply.Ok ? Results.Ok(reply.View) : Results.Json(new { error = reply.Error }, statusCode: reply.Status);
}
