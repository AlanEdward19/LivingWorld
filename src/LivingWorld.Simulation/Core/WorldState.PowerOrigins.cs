using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState: os objetos que dão poder e as doses acumuladas (ADR-0073).
public sealed partial class WorldState
{
    /// <summary>Nulo enquanto o cenário não declara origens e ninguém guarda prática de poder perdido (#825): omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PowerOriginState? PowerOrigins { get; private set; }

    internal void SetPowerOrigins(PowerOriginState? state)
    {
        if (ReferenceEquals(state, PowerOrigins)) return;
        PowerOrigins = state;
        CanonicalHashCache.MarkPropertyDirty(nameof(PowerOrigins));
    }
}
