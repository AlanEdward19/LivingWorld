using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#106: <c>Presentation</c> num pacote: efeitos, formas, rastros, filmes, plantações e rodovias. O nome e o texto do menu (<c>Name</c>, <c>Era</c>…) são do cenário.</summary>
public sealed class PresentationPackBlock : IPackBlock
{
    // os nove primeiros são do pacote; os outros, do cartão do cenário no menu
    private static readonly string[] Known = ["effects", "forms", "runs", "films", "fields", "highways", "stones", "places", "rails", "plots", "houseStyles", "districts", "Name", "Era", "Description", nameof(LivingWorld.Domain.Emergence.Technology), "Wardrobe", "Menu", "Lives", "QuickStart"];

    public string Id => PresentationLoader.Block;

    public bool ReadsItself => true;

    public Result<Unit> Validate(JsonObject scenario)
    {
        if (scenario[Id] is JsonObject block && block.FirstOrDefault(p => !Known.Contains(p.Key)) is { Key: { } odd })
            return Result<Unit>.Fail($"{Id}.{odd}: campo desconhecido (o motor não lê)");
        var loaded = PresentationLoader.Load(scenario);
        return loaded.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(loaded.Error!);
    }

    /// <summary>#1370: nulo porque o validador já recusa, pelo nome, todo campo que não conhece: um filme e uma criatura têm centenas de números, e trocar um a um custaria reler o cenário a cada vez.</summary>
    public object? Read(JsonObject scenario) => null;
}
