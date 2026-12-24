using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Simulation.Packs.Multiverse;

/// <summary>#695: <c>Multiverse</c> num pacote: quem traz um poder que atravessa o tempo liga também as linhas do tempo. Os objetos que
/// atravessam somam por <c>ResourceId</c>, e as passagens e as causas de colisão (#691) por <c>Id</c>. O validador é o do cenário, que já recusa campo desconhecido.</summary>
public sealed class MultiversePackBlock : IPackBlock
{
    public string Id => "Multiverse";

    public PackShape Shape { get; } = new(new Dictionary<string, string> { ["Multiverse.Artifacts"] = "ResourceId", ["Multiverse.Passages"] = "Id" }, AnyCase: true, IndexedErrors: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var read = MultiverseScenarioBlock.Read(scenario.ToJsonString());
        return read.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(read.Error!);
    }
}
