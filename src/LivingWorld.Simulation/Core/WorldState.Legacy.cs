using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

public sealed partial class WorldState
{
    /// <summary>#175: a mobilidade antiga por cidade de um mundo gravado antes de ela sair, em JSON: as regras (<c>EmergenceRules</c>) e as linhas
    /// tiradas de <c>Technologies</c>, <c>Prototypes</c> e <c>PendingEvents</c>, cada uma com o lugar que tinha (<c>At</c>). Nenhum sistema lê; vai de
    /// uma gravação à outra para que nada do jogo de ninguém se perca. Nulo num mundo novo.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyCityTechnology { get; internal set; }
}
