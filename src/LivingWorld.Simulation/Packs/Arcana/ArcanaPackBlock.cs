using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Arcana;

/// <summary>#1371: <c>Arcana</c>, o interruptor do mundo mágico. <c>Enabled</c> liga; <c>Names</c> diz de quem são os nomes: <c>seed</c> (padrão), cada mundo com os
/// seus, ou <c>own</c>, os que o cenário e o pacote já escrevem. Os outros campos são o que a pessoa mudou à mão (<see cref="ArcanaEdits"/>). Os lugares, móveis e bancos de nomes estão em <c>scenarios/catalog/arcana.json</c>.</summary>
public sealed class ArcanaPackBlock : IPackBlock
{
    internal const string Key = "Arcana";

    public string Id => Key;

    public Result<Unit> Validate(JsonObject scenario) => ArcanaEdits.Read(scenario[Key]) is { IsSuccess: false, Error: var error } ? Result<Unit>.Fail(error!) : Result<Unit>.Ok(Unit.Value);
}
