using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a peça escolhe o dono. A que combina ajuda; a que foi tirada da mão num duelo perde a confiança nele, e a recupera com o uso; e uma varinha pode se partir.</summary>
internal static class StudyWands
{
    private const int Tries = 3, FullTrust = 1000, LostInDuel = 250, PerCast = 5;

    /// <summary>Quem tem a peça e ainda não foi escolhido experimenta algumas, e fica com a que mais combina.</summary>
    internal static void Choose(WorldState world, TickContext ctx, StudySociety society, Npc npc, string? made = null)
    {
        if (society.Wands is not { } wands || StudyPeople.Of(world, npc.Id)?.Wand is not null || !PowerArtifacts.Bears(world, npc.Id, wands.Artifact)) return;
        var draw = ctx.OneShot($"study-wand-{npc.Id.Value}-{ctx.CurrentTick}");
        StudyWood? best = null;
        for (int i = 0; i < Tries; i++)
        {
            var wood = wands.Woods[(int)(draw.NextDouble() * wands.Woods.Count)];
            if (best is null || StudySocietyLife.Trait(npc, wood.Trait) > StudySocietyLife.Trait(npc, best.Trait)) best = wood;
        }
        string core = made is { Length: > 0 } ? made : wands.Cores[(int)(draw.NextDouble() * wands.Cores.Count)];
        StudyPeople.Edit(world, npc.Id).Wand = new StudyWand { Wood = best!.Name, Core = core, Fit = Math.Clamp(StudySocietyLife.Trait(npc, best.Trait) * 10, 0, 1000), Trust = FullTrust };
        StudySocietyLife.Notify(world, npc, $"{wands.Artifact[..1].ToUpperInvariant()}{wands.Artifact[1..]} de {best.Name}, miolo de {core}: das {Tries} que você experimentou, foi esta que escolheu você.");
    }

    /// <summary>Quanto (‰) a peça tira (ou, se já não confia nele, põe) no erro deste feitiço.</summary>
    internal static int Help(WorldState world, Npc npc, StudySpell spell)
    {
        if (StudySocietyLife.Rules(world)?.Wands is not { } wands || spell.Conduit != wands.Artifact) return 0;
        if (StudyLegends.Help(world, npc.Id, wands.Artifact) is > 0 and var great) return great; // a relíquia não depende de combinar
        if (StudyPeople.Of(world, npc.Id)?.Wand is not { } wand) return 0;
        return (int)((long)wands.BestPm * (wand.Fit * 2 - 1000) / 1000 * wand.Trust / 1000 - (long)wands.BestPm * (FullTrust - wand.Trust) / 1000);
    }

    internal static void Used(WorldState world, TickContext ctx, Npc npc, StudySpell spell, bool missed)
    {
        if (StudySocietyLife.Rules(world)?.Wands is not { } wands || spell.Conduit != wands.Artifact || StudyPeople.Of(world, npc.Id)?.Wand is not { } wand || StudyLegends.Help(world, npc.Id, wands.Artifact) > 0) return;
        if (wand.Trust < FullTrust) wand.Trust = Math.Min(FullTrust, wand.Trust + PerCast);
        if (!missed || ctx.OneShot($"study-snap-{npc.Id.Value}-{ctx.CurrentMs}").NextDouble() * 1000 >= wands.BreakPm) return;
        PowerArtifacts.Break(world, ctx, npc, wands.Artifact);
        StudyPeople.Edit(world, npc.Id).Wand = null;
        StudySocietyLife.Notify(world, npc, $"O feitiço saiu pela culatra, e {wands.Artifact} se partiu. Só comprando outra.");
    }

    /// <summary>Foi tirada da mão: já não confia tanto nele.</summary>
    internal static void Lost(WorldState world, Npc npc)
    {
        if (StudyPeople.Of(world, npc.Id)?.Wand is { } wand) wand.Trust = Math.Max(0, wand.Trust - LostInDuel);
    }
}
