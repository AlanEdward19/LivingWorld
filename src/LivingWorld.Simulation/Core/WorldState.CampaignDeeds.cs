using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o que o jogador já fez pelos capítulos da campanha (#1435).
public sealed partial class WorldState
{
    /// <summary>Em ordem de pessoa e do que se conta. Nulo enquanto nada foi feito (sempre, num mundo sem campanha): omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<CampaignDeed>? CampaignDeeds { get; private set; }

    internal CampaignDeed? CampaignDeedOf(long npc, string counts) => CampaignDeeds?.FirstOrDefault(d => d.Npc == npc && d.Counts == counts);

    internal void SetCampaignDeed(CampaignDeed deed) =>
        RestoreCampaignDeeds([.. (CampaignDeeds ?? []).Where(d => d.Npc != deed.Npc || d.Counts != deed.Counts).Append(deed)
            .OrderBy(d => d.Npc).ThenBy(d => d.Counts, StringComparer.Ordinal)]);

    internal void RestoreCampaignDeeds(IReadOnlyList<CampaignDeed>? deeds)
    {
        CampaignDeeds = deeds is { Count: > 0 } ? deeds : null;
        CanonicalHashCache.MarkPropertyDirty(nameof(CampaignDeeds));
    }
}
