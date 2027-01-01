using LivingWorld.Api.Admin;
using LivingWorld.Api.Players;
using LivingWorld.Api.World;

namespace LivingWorld.Api.Creator;

public sealed record SaveTemplateRequest(string Kind, string Name, string Block);

/// <summary><see cref="ScenarioJson"/>: o rascunho do mundo onde o bloco vai entrar; com ele a planta é conferida contra os móveis e cômodos do lugar.</summary>
public sealed record CheckBlockRequest(string Kind, string Block, string? ScenarioJson = null);

/// <summary>O motivo da recusa (nulo = serve) e, de uma planta que serve, quantos dormem, quantos trabalham e quantos pontos de uso os móveis dão.</summary>
public sealed record CheckBlockResponse(string? Error, int Beds = 0, int WorkPosts = 0, int UsePoints = 0);

/// <summary>#46: os modelos do criador. <c>GET /creator/templates</c> (<c>?kind=</c> filtra), <c>POST</c> guarda, <c>DELETE</c> apaga;
/// <c>POST /creator/check</c> diz se um bloco serve, sem guardar nada (o editor pergunta enquanto se desenha). Num servidor que outra máquina alcança
/// (<see cref="PlayerAuthPolicy.Exposed"/>), guardar e apagar pedem o token de admin: sem ele 401, com o errado 403. Só na própria máquina, não.</summary>
public static class CreatorTemplateEndpoints
{
    public static void MapCreatorTemplateEndpoints(this WebApplication app, CreatorTemplateLibrary library, PlayerAuthPolicy policy)
    {
        app.MapGet("/creator/templates", (string? kind) =>
            kind is null || CreatorBlocks.Kinds.Contains(kind) ? Results.Ok(library.List(kind)) : Fail($"Kind: use {string.Join(", ", CreatorBlocks.Kinds)}"))
            .Produces<IReadOnlyList<CreatorTemplate>>();

        app.MapPost("/creator/templates", (HttpContext http, IConfiguration config, SaveTemplateRequest request) =>
        {
            if (Refusal(http, config, policy) is { } refused) return refused;
            string name = (request.Name ?? "").Trim();
            if (name.Length == 0) return Fail("Name: o modelo precisa de um nome");
            if (name.Length > SavedWorldEndpoints.MaxNameLength) return Fail($"Name: no máximo {SavedWorldEndpoints.MaxNameLength} letras");
            if (name.Any(char.IsControl)) return Fail("Name: sem quebra de linha nem caractere de controle");
            if (CreatorBlocks.ErrorOf(request.Kind ?? "", request.Block) is { } error) return Fail(error);
            var (outcome, template) = library.Save(request.Kind!, name, request.Block);
            return outcome switch
            {
                TemplateOutcome.Duplicate => Results.Conflict(new { error = $"Já existe um modelo chamado “{name}”." }),
                TemplateOutcome.Full => Results.Conflict(new { error = $"Já há {CreatorTemplateLibrary.MaxTemplates} modelos salvos; apague algum antes." }),
                TemplateOutcome.Failed => Failed("guardar"),
                _ => Results.Ok(template),
            };
        }).Produces<CreatorTemplate>();

        app.MapPost("/creator/check", (CheckBlockRequest request) => Results.Ok(CreatorBlocks.Check(request.Kind ?? "", request.Block, request.ScenarioJson)))
            .Produces<CheckBlockResponse>();

        // #1371: o que se pode mudar no mundo mágico, com exemplos de nomes
        app.MapGet("/creator/magic", () => Results.Ok(LivingWorld.Simulation.Packs.Arcana.ArcanaOptions.Current)).Produces<LivingWorld.Simulation.Packs.Arcana.ArcanaOptions>();

        app.MapDelete("/creator/templates/{id:guid}", (HttpContext http, IConfiguration config, Guid id) =>
            Refusal(http, config, policy) ?? library.Delete(id) switch
            {
                TemplateOutcome.Failed => Failed("apagar"),
                TemplateOutcome.Missing => Results.NotFound(new { error = "Este modelo não existe mais." }),
                _ => Results.NoContent(),
            });
    }

    private static IResult? Refusal(HttpContext http, IConfiguration config, PlayerAuthPolicy policy)
    {
        if (!policy.Exposed || AdminEndpoints.Authorize(http, config) is not null) return null;
        bool sent = !string.IsNullOrEmpty(http.Request.Headers[AdminEndpoints.TokenHeader].FirstOrDefault());
        return Results.Json(new { error = "Neste servidor, só quem administra guarda ou apaga modelos." },
            statusCode: sent ? StatusCodes.Status403Forbidden : StatusCodes.Status401Unauthorized);
    }

    private static IResult Failed(string what) =>
        Results.Json(new { error = $"O servidor não conseguiu {what} o modelo no disco." }, statusCode: StatusCodes.Status500InternalServerError);

    private static IResult Fail(string error) => Results.BadRequest(new { error });
}
