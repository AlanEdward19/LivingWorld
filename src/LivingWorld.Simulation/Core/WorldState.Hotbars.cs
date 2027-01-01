using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — a barra de atalhos de cada personagem (#1452).
public sealed partial class WorldState
{
    /// <summary>As barras arrumadas. Nulo enquanto ninguém arrumou a sua: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public HotbarLedger? Hotbars { get; private set; }

    /// <summary>Guarda a barra da pessoa no lugar da que ela tinha; as de quem já não está no mundo saem.</summary>
    internal void SetHotbar(Hotbar bar) => RestoreHotbars(new HotbarLedger
    {
        Bars = [.. (Hotbars?.Bars ?? []).Where(b => b.NpcId != bar.NpcId && FindNpc(new NpcId(b.NpcId)) is { IsAlive: true }).Append(bar).OrderBy(b => b.NpcId)],
    });

    internal void RestoreHotbars(HotbarLedger? ledger)
    {
        Hotbars = ledger is { Bars.Count: > 0 } ? ledger : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(Hotbars));
    }
}
