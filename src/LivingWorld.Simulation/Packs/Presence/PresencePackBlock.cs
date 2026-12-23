using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Presence;

/// <summary>#202: <c>Presence</c> num pacote: o que só acontece quando alguém vai até o outro. O validador é o do próprio cenário, que já recusa campo desconhecido.</summary>
public sealed class PresencePackBlock : IPackBlock
{
    public string Id => "Presence";

    public PackShape Shape { get; } = new(AnyCase: true, IndexedErrors: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var read = LivingWorld.Simulation.Population.Presence.PresenceScenarioBlock.Read(scenario.ToJsonString());
        return read.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(read.Error!);
    }
}
