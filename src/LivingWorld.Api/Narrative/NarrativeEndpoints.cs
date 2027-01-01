using LivingWorld.Api.Conversation;
using LivingWorld.Domain.Narrative;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Narrative;

namespace LivingWorld.Api.Narrative;

public sealed record NarrativeClaimDto(string Text, IReadOnlyList<long> EventIds);

/// <summary><c>writer</c> (#1458, só acréscimo): <c>ai</c> = a IA do dono do mundo reescreveu os fatos; <c>writing</c> = ela está escrevendo, e o texto é
/// o do motor; omitido quando é o do motor. <c>writerWhy</c>: por que a IA não a contou agora (códigos de <c>LlmFallbackCodes</c> ou
/// <see cref="ChronicleRetelling.DayLimit"/>), só para o dono da conta.</summary>
public sealed record ChronicleResponse(long Id, string Prose, IReadOnlyList<NarrativeClaimDto> Claims,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Writer = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? WriterWhy = null);

/// <summary><see cref="Trade"/> (#449, AD-348, só acréscimo): "ex-artesã, lavradora desde ..." da troca de ofício guardada pelo
/// motor; omitido em quem nunca trocou.</summary>
public sealed record BiographyResponse(long NpcId, string Prose, IReadOnlyList<NarrativeClaimDto> Claims,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Trade = null);

public sealed record ReportResponse(long ReportId, long OriginFactId, string Medium, double Confidence);

/// <summary>Liga os endpoints
/// HTTP ao pipeline já pronto (<see cref="WindowedHistoryAggregator"/>/<see cref="ChronicleGenerationSystem"/>,
/// <see cref="NpcBiographyQuery"/>, <see cref="NarrativeRenderer"/>, <see cref="HistoryBeliefQuery"/>)
/// — mesmo padrão de <see cref="ConversationEndpoints"/>: nenhuma lógica de decisão nova aqui, só
/// tradução request/response. Todas as consultas passam por crença (<see cref="HistoryBeliefQuery"/>),
/// nunca por <see cref="HistoryTruthQuery"/> — jogo só lê crença (rules/llm-boundary.md).</summary>
public static class NarrativeEndpoints
{
    public static void MapNarrativeEndpoints(this WebApplication app, WorldHost host, ChronicleGenerationSystem chronicles, object gate, ChronicleRetelling retelling)
    {
        app.MapGet("/narratives/chronicles", (HttpContext http, IConfiguration config, Guid? location, long? periodStart, long? periodEnd, int? topK) =>
        {
            if (periodStart is null || periodEnd is null)
                return Results.BadRequest("periodStart e periodEnd são obrigatórios");

            bool owner = AccountOwner.Is(http, config);
            CityId? cityId = location is { } value ? new CityId(value) : null;
            lock (gate) // o tick publica na mesma lista
            {
                var document = chronicles.GenerateChronicle(host.Current, cityId, periodStart.Value, periodEnd.Value, topK ?? 5);
                return Results.Ok(ToChronicleResponse(host.Current, document, LivingWorld.Domain.Llm.SpeechLanguage.Of(http.Request.Headers.AcceptLanguage) is null ? retelling : null, owner));
            }
        });

        app.MapGet("/narratives/biographies/{npcId:long}", async (long npcId, LivingWorld.Api.Visual.Observable.PresentationNameResolver names) =>
        {
            Result<IReadOnlyList<LivingWorld.Domain.History.Fact>> timeline;
            string? trade;
            LivingWorld.Simulation.Core.WorldState world;
            lock (gate) // o tick acrescenta fatos enquanto se lê
            {
                world = host.Current;
                timeline = NpcBiographyQuery.Timeline(world, new NpcId(npcId));
                trade = TradeOf(world, new NpcId(npcId), names);
            }
            if (!timeline.IsSuccess) return Results.NotFound();

            var claims = timeline.Value!
                .Select(f => new NarrativeClaim($"{f.Kind} (evento {f.Id.Value}): {f.Payload}", (IReadOnlyList<long>)[f.Id.Value]))
                .ToList();
            long periodStart = timeline.Value!.Count > 0 ? timeline.Value[0].Tick : 0;
            long periodEnd = timeline.Value.Count > 0 ? timeline.Value[^1].Tick + 1 : 0;
            var draft = new NarrativeDraft(null, periodStart, periodEnd, claims);

            var document = NarrativeRenderer.Render(new NarrativeId(npcId), NarrativeType.Biography, draft);
            lock (gate) // dizer o fato lê o mundo
            {
                var told = FactText.Claims(world, document.Claims);
                return Results.Ok(new BiographyResponse(npcId, FactText.Prose(told, document.Prose), told, trade));
            }
        });

        app.MapGet("/narratives/reports", () =>
        {
            lock (gate)
            {
                var world = host.Current;
                var responses = world.Reports.Select(report =>
                {
                    var belief = HistoryBeliefQuery.BeliefOf(world, report.CommunityId, report.OriginFactId);
                    double confidence = belief.IsSuccess ? Math.Clamp(1.0 - belief.Value!.DistanceFromFact, 0.0, 1.0) : 0.0;
                    return new ReportResponse(report.Id.Value, report.OriginFactId.Value, report.Medium.ToString(), confidence);
                }).ToList();
                return Results.Ok(responses);
            }
        });
    }

    /// <summary>#449: a troca de ofício da pessoa, dita como na ficha (<see cref="LivingWorld.Api.Visual.Observable.TradeText"/>).</summary>
    private static string? TradeOf(LivingWorld.Simulation.Core.WorldState world, NpcId id, LivingWorld.Api.Visual.Observable.PresentationNameResolver resolver)
    {
        if (world.FindNpc(id) is not { } npc || LivingWorld.Simulation.Cities.Queries.NpcTradeHistoryDto.Of(world, npc) is not { } trade) return null;
        var names = resolver.For(world);
        return LivingWorld.Api.Visual.Observable.TradeText.Summary(
            npc.Sex, names.Profession(trade.PreviousProfessionId, npc.Sex), names.Profession(npc.Profession.Id, npc.Sex), npc.Profession.Id, trade);
    }

    private static ChronicleResponse ToChronicleResponse(
        LivingWorld.Simulation.Core.WorldState world, NarrativeDocument document, ChronicleRetelling? retelling, bool owner)
    {
        var claims = FactText.Claims(world, document.Claims);
        var facts = document.Claims.SelectMany(c => c.EventIds).Distinct().Select(id => world.FindFact(new FactId(id))).OfType<LivingWorld.Domain.History.Fact>().ToList();
        if (facts.Count == 0) return new(document.Id.Value, FactText.Prose(claims, document.Prose), claims);
        string engine = ChronicleProse.Of(world, facts);
        // #1373: o texto da IA é escrito e conferido em português; em outro idioma vale o do motor, que o cliente traduz
        var (text, writing, why) = retelling is null ? (null, false, null) : retelling.Of(world, engine, owner, () => world.Npcs.SelectMany(n => n.Name.Split(' ')).Where(w => w.Length > 0 && char.IsUpper(w[0])).ToHashSet());
        return new(document.Id.Value, text ?? engine, claims, text is not null ? "ai" : writing ? "writing" : null, why);
    }
}
