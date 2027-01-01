using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o livro não cresce com os mortos. A página de quem morreu sai à meia-noite (o que ele tinha já foi partilhado), e dela fica só, nos filhos vivos, que aquele pai
/// ou aquela mãe era do povo.</summary>
internal static class StudyHeirs
{
    internal static void Prune(WorldState world)
    {
        var book = world.PowerStudy!;
        HashSet<long>? gone = null;
        foreach (long id in book.People.Keys)
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true }) (gone ??= []).Add(id);
        if (gone is null) return;
        var heirs = book.Heirs ?? [];
        foreach (long id in heirs.Keys.ToList())
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true }) heirs.Remove(id);
        foreach (var npc in world.Npcs)
        {
            if (!npc.IsAlive) continue;
            int from = (Folk(npc.MotherId) ? 1 : 0) + (Folk(npc.FatherId) ? 2 : 0);
            if (from != 0) heirs[npc.Id.Value] = heirs.GetValueOrDefault(npc.Id.Value) | from;
        }
        foreach (long id in gone) book.People.Remove(id);
        book.Heirs = heirs.Count > 0 ? heirs : null;
        world.TouchPowerStudy();

        // Kin 0 é de quem teve página sem ser do povo (a maldição pega qualquer um)
        bool Folk(NpcId? id) => id is { } parent && gone.Contains(parent.Value) && book.People[parent.Value].Kin > 0;
    }
}
