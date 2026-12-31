using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cultures;

namespace LivingWorld.Simulation.Packs;

/// <summary>#208: <c>CultureValues</c> num pacote: os eixos somam por <c>Id</c>, os povos por <c>Culture</c>, e os efeitos e as experiências se acrescentam. O validador é o do próprio cenário, que já recusa campo desconhecido.</summary>
public sealed class CulturePackBlock : IPackBlock
{
    public string Id => CultureScenarioBlock.BlockName;

    public PackShape Shape { get; } = new(
        new Dictionary<string, string> { ["CultureValues.Axes"] = "Id", ["CultureValues.Cultures"] = "Culture" },
        Append: ["CultureValues.Effects", "CultureValues.Experiences"], AnyCase: true);

    public Result<Unit> Validate(JsonObject scenario)
    {
        var read = CultureScenarioBlock.Read(scenario.ToJsonString());
        return read.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(read.Error!);
    }
}
