using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.PoolLife;

/// <summary>#212: <c>PoolLife</c> num pacote: as famílias e as lembranças de quem sai do agregado (os acontecimentos somam por <c>Kind</c>). O validador é o do próprio cenário, que já recusa campo desconhecido.</summary>
public sealed class PoolLifePackBlock : IPackBlock
{
    public string Id => "PoolLife";

    public PackShape Shape { get; } = new(new Dictionary<string, string> { ["PoolLife.Memories.Events"] = "Kind" }, AnyCase: true, IndexedErrors: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var read = LivingWorld.Simulation.Cities.Pool.PoolLifeScenarioBlock.Read(scenario.ToJsonString());
        return read.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(read.Error!);
    }
}
