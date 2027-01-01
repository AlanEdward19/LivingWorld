using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History.Trajectory;

namespace LivingWorld.Simulation.Core;


// Parte de WorldState — os números de cada cidade a cada virada de ano (#1195). Só para quem assiste: nenhum sistema os lê.
public sealed partial class WorldState
{
    /// <summary>O caderno das cidades, em ordem de tempo. Nulo antes da primeira virada, e num mundo salvo antes dele existir.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CityYear>? CityYears { get; private set; }

    internal void SetCityYears(IReadOnlyList<CityYear>? years) => CityYears = years is { Count: > 0 } ? years : null;
}
