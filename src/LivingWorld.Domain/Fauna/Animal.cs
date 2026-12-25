using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;

namespace LivingWorld.Domain.Fauna;

/// <summary>Entidade animal mínima. Não é NPC: sem personalidade, profissão ou família.</summary>
public readonly record struct AnimalId(long Value)
{
    public override string ToString() => $"animal-{Value}";
}

public sealed record Animal(
    AnimalId Id,
    string Species,
    CellCoord Position,
    bool IsAlive,
    string? VectorDisease,
    LazyNeed Energy,
    long? DeathTick = null,
    long? LastBirthTick = null)
{
    /// <summary>#167: quando nasceu; a idade e o porte saem daqui. Nulo no mundo sem a regra (e fora do JSON, para o hash de antes ser o mesmo).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? BornTick { get; init; }
}
