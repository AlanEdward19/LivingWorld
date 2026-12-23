using System.Text.Json.Serialization;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

public sealed partial class WorldState
{
    /// <summary>#46: os nomes dos tipos de prédio que o autor criou. Rótulo, fora do hash canônico; nulo = nenhum, omitido do snapshot.</summary>
    [Volatile, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BuildingTypeLabel>? BuildingTypes { get; private set; }

    internal void UseBuildingTypes(IReadOnlyList<BuildingTypeLabel>? types) => BuildingTypes = types;
}
