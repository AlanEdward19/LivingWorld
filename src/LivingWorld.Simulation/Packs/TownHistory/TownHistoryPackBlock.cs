using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History.Towns;

namespace LivingWorld.Simulation.Packs.TownHistory;

/// <summary>#827: <c>TownHistory</c> num pacote: o que a cidade conta do que viveu (as regras somam por <c>Milestone</c>). O validador é o do próprio cenário.</summary>
public sealed class TownHistoryPackBlock : IPackBlock
{
    public string Id => TownHistoryScenarioBlock.Key;

    public PackShape Shape { get; } = new(new Dictionary<string, string> { ["TownHistory.Events"] = "Milestone" }, AnyCase: true, IndexedErrors: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var read = TownHistoryScenarioBlock.Read(scenario.ToJsonString());
        return read.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(read.Error!);
    }
}
