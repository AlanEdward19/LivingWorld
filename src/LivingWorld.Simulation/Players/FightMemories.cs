using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#848: a lembrança de uma briga contra alguém. A nova contra a mesma pessoa renova a que já havia (hora, lugar e texto) em vez de
/// se somar, e ninguém guarda mais de <see cref="PerPerson"/>: a mais antiga sai. O mundo salvo com a pilha antiga abre igual e só se junta
/// na próxima briga.</summary>
internal static class FightMemories
{
    /// <summary>De quantos agressores diferentes uma pessoa guarda a briga.</summary>
    public const int PerPerson = 12;

    /// <summary>Peso da lembrança (0–100). É ele, com o tipo e a pessoa, que diz que a lembrança é de briga.</summary>
    public const int Importance = 70;

    public static void Remember(WorldState world, Npc owner, string text, long tick, IReadOnlyList<NpcId> participants, CellCoord place, Npc against)
    {
        if (DoubleLife.Fools(world, owner, against)) // #1369: a lembrança é do mascarado, pelo nome da máscara
        {
            world.AddNpcMemory(owner.Id, MemoryCategory.Episodic, text.Replace(against.Name, LivingWorld.Simulation.Emergencies.Scenes.Called(world, against), StringComparison.Ordinal), Importance, tick,
                [.. participants.Where(p => p != against.Id)], place, LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger);
            return;
        }

        var fights = world.TypedMemoriesOf(owner.Id).Where(IsFight).OrderBy(m => m.OriginTick).ThenBy(m => m.Id).ToList();
        var same = fights.FindAll(m => m.Subject == against.Id);
        if (same.Count == 0)
        {
            world.AddNpcMemory(owner.Id, MemoryCategory.Episodic, text, Importance, tick, participants, place,
                LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.Danger, against.Id);
            if (fights.Count >= PerPerson) world.ForgetMemories(fights.Take(fights.Count + 1 - PerPerson).Select(m => m.Id).ToHashSet());
            return;
        }
        world.RenewMemory(same[0] with { Content = text, OriginTick = tick, Participants = participants, Location = place },
            same.Skip(1).Select(m => m.Id).ToHashSet());
    }

    private static bool IsFight(NpcMemory m) =>
        m is { Category: MemoryCategory.Episodic, Kind: KnowledgeKind.Danger, Importance: Importance, Subject: { } who } && m.Participants.Contains(who);
}
