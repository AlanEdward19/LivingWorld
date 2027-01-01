using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#106: <c>Presentation</c> num pacote: só efeitos e formas. O nome e o texto do menu (<c>Name</c>, <c>Era</c>…) são do cenário.</summary>
public sealed class PresentationPackBlock : IPackBlock
{
    public string Id => PresentationLoader.Block;

    public bool ReadsItself => true;

    public Result<Unit> Validate(JsonObject scenario)
    {
        var loaded = PresentationLoader.Load(scenario);
        return loaded.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(loaded.Error!);
    }

    public object? Read(JsonObject scenario) => new[] { PresentationLoader.Load(scenario).Value };
}
