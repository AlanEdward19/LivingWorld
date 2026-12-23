using LivingWorld.Api.World;

namespace LivingWorld.Api.Creator;

public sealed record SaveTemplateRequest(string Kind, string Name, string Block);

/// <summary><see cref="ScenarioJson"/>: o rascunho do mundo onde o bloco vai entrar; com ele a planta é conferida contra os móveis e cômodos do lugar.</summary>
public sealed record CheckBlockRequest(string Kind, string Block, string? ScenarioJson = null);

/// <summary>O motivo da recusa (nulo = serve) e, de uma planta que serve, quantos dormem, quantos trabalham e quantos pontos de uso os móveis dão.</summary>
public sealed record CheckBlockResponse(string? Error, int Beds = 0, int WorkPosts = 0, int UsePoints = 0);

/// <summary>#46: os modelos do criador. <c>GET /creator/templates</c> (<c>?kind=</c> filtra), <c>POST</c> guarda, <c>DELETE</c> apaga;
/// <c>POST /creator/check</c> diz se um bloco serve, sem guardar nada (o editor pergunta enquanto se desenha). Como criar, renomear e
/// apagar um mundo salvo, não pedem token: nada aqui muda um mundo.</summary>
public static class CreatorTemplateEndpoints
{
    public static void MapCreatorTemplateEndpoints(this WebApplication app, CreatorTemplateLibrary library)
    {
        app.MapGet("/creator/templates", (string? kind) =>
            kind is null || CreatorBlocks.Kinds.Contains(kind) ? Results.Ok(library.List(kind)) : Fail($"Kind: use {string.Join(", ", CreatorBlocks.Kinds)}"))
            .Produces<IReadOnlyList<CreatorTemplate>>();

        app.MapPost("/creator/templates", (SaveTemplateRequest request) =>
        {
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
                _ => Results.Ok(template),
            };
        }).Produces<CreatorTemplate>();

        app.MapPost("/creator/check", (CheckBlockRequest request) => Results.Ok(CreatorBlocks.Check(request.Kind ?? "", request.Block, request.ScenarioJson)))
            .Produces<CheckBlockResponse>();

        app.MapDelete("/creator/templates/{id:guid}", (Guid id) =>
            library.Delete(id) ? Results.NoContent() : Results.NotFound(new { error = "Este modelo não existe mais." }));
    }

    private static IResult Fail(string error) => Results.BadRequest(new { error });
}
