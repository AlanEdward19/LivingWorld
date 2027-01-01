using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1450: sair no meio, sem se despedir.</summary>
public static partial class SocialInteractions
{
    /// <summary><paramref name="left"/> ficou falando sozinho: o quanto se importa vem do temperamento, do humor e da relação (<see cref="Domain.Objects.LeaveRules.Minds"/>), e
    /// é a fração do efeito. <paramref name="weight"/>: o que faltava da conversa (0 a 1). Devolve a reação que se vê; nula sem a regra no catálogo.</summary>
    internal static string? LeftAlone(WorldState world, Npc leaver, Npc left, double weight)
    {
        if (CatalogOf(world) is not { Rules.Leave: { Minds: { } accept } rules } catalog) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        double minds = Math.Clamp(Evaluate(world, catalog, accept, null, leaver, left, now).Chance, 0, 100);
        var felt = rules.Reactions.FirstOrDefault(r => minds < r.Below) ?? rules.Reactions[^1];
        if (felt.Hurts && rules.Effects is { } effects) ApplySide(world, effects, left, leaver, minds / 100 * weight, now);
        return Format(felt.Text, leaver.Name, PossessorLore.NameFor(world, leaver, left), 0, null);
    }

    /// <summary>Andar é a ordem que encerra o gesto a dois (#1450): vale a fração vivida, os dois ficam livres, e quem foi deixado no meio reage pelo que faltava.</summary>
    internal static void WalkOut(WorldState world, TickContext ctx, Npc npc, int dx, int dy)
    {
        if (npc.BodyTask is not { Action: Action } task || dx == 0 && dy == 0 || dx is < -1000 or > 1000 || dy is < -1000 or > 1000) return;
        if (world.FineTime && world.TickDeltaMs > world.Players.Time.WalkMaxStepMs) return; // o passo vai ser recusado: nada muda
        long now = world.CurrentDate.TotalMilliseconds;
        double rest = task.Doing ? Math.Clamp((task.UntilMs - now) / (double)Math.Max(1, task.UntilMs - task.StartedAtMs), 0, 1) : 0;
        Stop(world, ctx, npc);
        if (rest > 0.25 && world.FindNpc(new Domain.Shared.NpcId(task.Partner)) is { IsAlive: true } other) LeftAlone(world, npc, other, rest);
    }
}
