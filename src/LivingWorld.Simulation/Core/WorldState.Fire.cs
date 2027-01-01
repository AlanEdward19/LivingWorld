using System.Text.Json.Serialization;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Fire;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — incêndio (#210).
public sealed partial class WorldState
{
    /// <summary>O incêndio do cenário (bloco <c>Fire</c>). Nulo = o mundo não pega fogo: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FireRules? FireRules { get; private set; }

    /// <summary>O que queima agora e o que ainda não foi consertado. Nulo com o incêndio desligado, até um dano (#754) tirar alguém de casa.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public FireLedger? Fire { get; private set; }

    /// <summary>Liga o incêndio (criação do mundo) ou restaura o estado guardado (snapshot).</summary>
    public void UseFire(FireRules? rules, FireLedger? ledger = null)
    {
        FireRules = rules is { Enabled: true } ? rules : null;
        Fire = FireRules is null ? ledger : ledger ?? new FireLedger();
        TouchFire();
        CanonicalHashCache.MarkPropertyDirty(nameof(FireRules));
    }

    /// <summary>#754: o livro de quem está fora de casa, que o desabamento também usa, num mundo que não pega fogo.</summary>
    internal FireLedger FireBook() => Fire ??= new FireLedger();

    internal void TouchFire() => CanonicalHashCache.MarkPropertyDirty(nameof(Fire));
}
