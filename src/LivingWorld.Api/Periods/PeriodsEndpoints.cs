using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Conversation;
using LivingWorld.Infrastructure.Records;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Periods;

namespace LivingWorld.Api.Periods;

public sealed record CreatePeriodRequest(string PeriodId, int Version, JsonElement PeriodDefinition, string Source);

/// <summary><see cref="Width"/>/<see cref="Height"/> do mapa desse template — sem isso o
/// World Creator não sabia que tamanho de mundo cada template gera antes de escolhê-lo (só
/// depois de já ter carregado o `PeriodDefinition` inteiro via `GET /periods/{id}`). <see cref="Card"/> (AD-175): nome,
/// época, descrição e números do período para o cartão do menu (<see cref="PeriodCards"/>).</summary>
public sealed record PeriodSummaryResponse(string PeriodId, int Version, string Source, DateTime CreatedAtUtc, int Width, int Height, PeriodCard Card);

public sealed record PeriodDetailResponse(string PeriodId, int Version, string Source, DateTime CreatedAtUtc, JsonElement PeriodDefinition, PeriodCard Card);

/// <summary>Catálogo de ids ativos de um período registrado —
/// o motor decide só por id; <see cref="ProfessionNames"/>/<see cref="SkillNames"/>
/// devolvem o nome (id → nome) só pros ids que o período declarou com nome.</summary>
public sealed record PeriodCatalogResponse(
    string PeriodId,
    int Version,
    IReadOnlyList<int> ProfessionIds,
    IReadOnlyList<int> SkillIds,
    IReadOnlyDictionary<int, string> ProfessionNames,
    IReadOnlyDictionary<int, string> SkillNames,
    PeriodDescriptors Descriptors,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Wardrobe = null, // #254: estilo de roupa que o período declara em Presentation.Wardrobe (o cliente veste por ele)
                             // #534, só acréscimo: o ofício da mulher (id → nome) para todo id com nome: o que o período escreve em NameFemale ou, sem ele, a concordância
    IReadOnlyDictionary<int, string>? ProfessionNamesFemale = null);

/// <summary><c>POST
/// /periods</c> valida (<see cref="PeriodDefinitionValidator"/>) e persiste (<see
/// cref="IPeriodTemplateRepository"/>) um período; <c>GET /periods</c>/<c>GET /periods/{id}</c>
/// leem o catálogo registrado. Mesmo padrão de <see cref="ConversationEndpoints"/> — tradução
/// request/response e os 400/404/409 que a spec pede, nenhuma regra nova aqui.</summary>
public static class PeriodsEndpoints
{
    public static void MapPeriodsEndpoints(this WebApplication app, LivingWorld.Api.Packs.PackLibrary packs)
    {
        app.MapPost("/periods", (CreatePeriodRequest request, IPeriodTemplateRepository repository) =>
        {
            string payloadJson = request.PeriodDefinition.GetRawText();

            var opened = packs.Open(payloadJson); // #812: o período tem de valer com os pacotes que ele pede
            if (!opened.IsSuccess) return Results.BadRequest(opened.Error);
            var validation = PeriodDefinitionValidator.Validate(opened.Value!);
            if (!validation.IsSuccess) return Results.BadRequest(validation.Error);

            var createdAtUtc = DateTime.UtcNow;
            var saveResult = repository.Save(new PeriodTemplateRecord
            {
                PeriodId = request.PeriodId,
                Version = request.Version,
                PayloadJson = payloadJson,
                CreatedAtUtc = createdAtUtc,
                Source = request.Source,
            });
            if (!saveResult.IsSuccess) return Results.Conflict(saveResult.Error);

            return Results.Created(
                $"/periods/{request.PeriodId}",
                new PeriodSummaryResponse(
                    request.PeriodId, request.Version, request.Source, createdAtUtc,
                    request.PeriodDefinition.GetProperty("Width").GetInt32(),
                    request.PeriodDefinition.GetProperty("Height").GetInt32(),
                    PeriodCards.From(request.PeriodId, request.Source, payloadJson, packs)));
        });

        app.MapGet("/periods", (IPeriodTemplateRepository repository) =>
        {
            var known = new Lazy<IReadOnlyList<LivingWorld.Api.Packs.PackEntry>>(packs.All);
            var catalog = repository.ListLatestPerPeriod()
                .AsParallel().AsOrdered() // o título do jogo espera esta lista, e cada cartão valida um cenário inteiro
                .Select(t =>
                {
                    try
                    {
                        var root = JsonDocument.Parse(t.PayloadJson).RootElement;
                        return new PeriodSummaryResponse(
                            t.PeriodId, t.Version, t.Source, t.CreatedAtUtc,
                            root.GetProperty("Width").GetInt32(), root.GetProperty("Height").GetInt32(),
                            PeriodCards.From(t.PeriodId, t.Source, t.PayloadJson, packs, known));
                    }
                    catch (Exception e) when (e is not OutOfMemoryException)
                    {
                        app.Logger.LogWarning(e, "Período {Id} (versão {Version}) fora do menu: não consegui lê-lo", t.PeriodId, t.Version); // um ruim não esconde os outros
                        return null;
                    }
                })
                .OfType<PeriodSummaryResponse>()
                .ToList();
            return Results.Ok(catalog);
        });

        app.MapGet("/periods/{id}", (string id, IPeriodTemplateRepository repository) =>
        {
            var template = repository.FindLatestVersion(id);
            if (template is null) return Results.NotFound();

            return Results.Ok(new PeriodDetailResponse(
                template.PeriodId, template.Version, template.Source, template.CreatedAtUtc,
                JsonDocument.Parse(template.PayloadJson).RootElement,
                PeriodCards.From(template.PeriodId, template.Source, template.PayloadJson, packs)));
        });

        app.MapGet("/periods/{id}/catalog", (string id, [Microsoft.AspNetCore.Mvc.FromQuery(Name = "packs")] string? with, IPeriodTemplateRepository repository) =>
        {
            var template = repository.FindLatestVersion(id);
            if (template is null) return Results.NotFound();

            // Validate reconstrói o PeriodDefinition do payload persistido. Um template salvo antes de
            // uma regra nova (ex.: token de poder que nenhuma mecânica aceita) deixa de validar:
            // mesmo erro do POST em vez de exceção.
            // #732: `packs` (ids separados por vírgula) = com os pacotes que o jogador marcou no lugar dos do período, como a criação faz
            var opened = packs.Apply(template.PayloadJson, with?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            if (!opened.IsSuccess) return Results.BadRequest(opened.Error);
            var validation = PeriodDefinitionValidator.Validate(opened.Value!.Json);
            if (!validation.IsSuccess) return Results.BadRequest(validation.Error);
            var catalog = PeriodCatalog.From(validation.Value!);

            return Results.Ok(new PeriodCatalogResponse(
                template.PeriodId, template.Version, catalog.ProfessionIds, catalog.SkillIds,
                catalog.ProfessionNames, catalog.SkillNames, catalog.Descriptors,
                JsonNode.Parse(template.PayloadJson)?["Presentation"]?["Wardrobe"]?.GetValue<string>(),
                FemaleNames(catalog)));
        });
    }

    /// <summary>#534: o ofício da mulher para cada ofício com nome, pela mesma regra da ficha (<see cref="LivingWorld.Api.Visual.Observable.PresentationNames.Profession(int, LivingWorld.Domain.Population.Sex)"/>).</summary>
    private static IReadOnlyDictionary<int, string> FemaleNames(PeriodCatalog catalog)
    {
        var names = LivingWorld.Api.Visual.Observable.PresentationNames.From(catalog);
        return catalog.ProfessionNames.Keys.ToDictionary(id => id, id => names.Profession(id, LivingWorld.Domain.Population.Sex.Female)!);
    }
}
