using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#1435: quantas vezes o corpo <c>Npc</c> cumpriu a ordem que um objetivo conta (<c>Counts</c>, o texto do dado: <c>did:help</c>). <c>Tried</c>: num
/// <c>tried:</c>, as coisas diferentes já pedidas; <c>Count</c> é quantas são.</summary>
public sealed record CampaignDeed(long Npc, string Counts, int Count,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Tried = null);

/// <summary>Conta, na hora em que a ordem é aceita, o que os capítulos pedem. Fica no mundo: reabrir não perde, outro mundo não vê, e ler não relê nada.</summary>
internal static class CampaignDeeds
{
    public static void Note(WorldState world, long npcId, PlayerCommandRecord order)
    {
        if (order.Refused || world.PlayerRules?.Campaign is not { } rules || world.FindNpc(new NpcId(npcId)) is not { } npc || !PlayerGoals.Lives(world, npc, rules)) return;
        HashSet<string>? done = null;
        foreach (var chapter in rules.Chapters)
            foreach (var goal in chapter.Goals)
                if (CampaignCount.Parse(goal.Counts) is { Kind: CampaignCountKind.Did or CampaignCountKind.Tried } what && Fits(order, what.Id) && (done ??= new(StringComparer.Ordinal)).Add(goal.Counts))
                    Add(world, npcId, goal, what.Kind, order);
    }

    private static void Add(WorldState world, long npcId, CampaignGoal goal, CampaignCountKind kind, PlayerCommandRecord order)
    {
        var deed = world.CampaignDeedOf(npcId, goal.Counts) ?? new CampaignDeed(npcId, goal.Counts, 0);
        if (kind == CampaignCountKind.Did)
        {
            world.SetCampaignDeed(deed with { Count = deed.Count + 1 });
            return;
        }

        if ((order.PowerId ?? order.Interaction ?? order.Verb) is not { Length: > 0 } tried || deed.Tried?.Contains(tried, StringComparer.Ordinal) == true) return;
        string[] all = [.. (deed.Tried ?? []).Append(tried).Order(StringComparer.Ordinal)];
        world.SetCampaignDeed(deed with { Count = all.Length, Tried = all });
    }

    private static bool Fits(PlayerCommandRecord order, string what)
    {
        foreach (string name in what.Split('|'))
            if (Is(order.Kind.ToString(), name) || Is(order.Action?.ToString(), name) || Is(order.Verb, name) || Is(order.Interaction, name)) return true;
        return false;
    }

    /// <summary>O verbo pode trazer mais junto (<c>lend:50</c>, <c>social:chat</c>): vale o que vem antes.</summary>
    private static bool Is(string? said, string name) =>
        said is not null && said.StartsWith(name, StringComparison.OrdinalIgnoreCase) && (said.Length == name.Length || said[name.Length] == ':');
}
