using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1158: um dano que ficou no corpo: saúde máxima ou parte de um sentido, em milésimos de ponto.</summary>
/// <param name="Kind"><see cref="Health"/>, <see cref="Sight"/> ou <see cref="Hearing"/>.</param>
public readonly record struct BodyHarm(string Kind, long LostMilli)
{
    public const string Health = "health", Sight = "sight", Hearing = "hearing";

    /// <summary>Quanto sara por dia de cuidado; 0 = não sara.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HealMilli { get; init; }
}
