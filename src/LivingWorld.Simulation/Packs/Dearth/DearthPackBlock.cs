using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Dearth;

/// <summary>#191: <c>Dearth</c> num pacote: a cozinha do celeiro na carestia e o furto de comida que compensa. O validador é o do próprio cenário, que já recusa campo desconhecido.</summary>
public sealed class DearthPackBlock : IPackBlock
{
    public string Id => "Dearth";

    public PackShape Shape { get; } = new(AnyCase: true, IndexedErrors: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var read = LivingWorld.Simulation.Economy.Relief.DearthScenarioBlock.Read(scenario.ToJsonString());
        return read.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(read.Error!);
    }
}
