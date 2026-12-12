using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#289 (AD-321): o porquê de quem está parado. Sem uso, conversa nem caminhada, o balão ficava vazio ("Parado" sem pensamento em ~20% das leituras ociosas); o motor diz por que a pessoa não faz nada,
/// pelo mesmo estado que a deixou parada: o turno perto (a tarde livre não começa a <c>pastimes.leaveSlackMin</c> da saída), a refeição da casa para começar (o afazer e o lazer esperam), o turno que ainda não
/// começou no local, ou, sem nada pedindo, o descanso. As frases são do dado (<c>DayPlan.texts.idle*</c>); sem elas, nulo (o mundo grande segue como antes). Só leitura: nada aqui decide nem escreve.</summary>
public static class IdleWhy
{
    /// <summary>A chave do porquê (<c>idleLeave</c>, <c>idleShift</c>, <c>idleMeal</c>, <c>idleRest</c>, <c>idleOut</c>) e o instante que ela cita (a saída), ou nulo se a pessoa não está parada.</summary>
    public static (string Key, long AtMs)? Reason(WorldState world, Npc npc)
    {
        if (!npc.IsAlive || npc.CurrentAction != ActionType.Idle || npc.BodyTask is not null || HomePlan.Of(world) is not { } plan) return null;
        if (npc.ControllerId is not null) return null; // o corpo de um jogador: quem decide se fica parado é ele (mesmo no livre-arbítrio a pausa pode ser dele), o motor não inventa porquê
        long now = world.CurrentDate.TotalMilliseconds;
        bool home = CriticalNeeds.AtHomeNow(world, npc);
        if (HomePlan.NextCommitment(world, npc, now) is { } next)
        {
            if (next.Leave <= now) return ("idleShift", next.Start);
            if (plan.Pastimes is { } pt && next.Leave - now < pt.LeaveSlackMin * 60_000L) return ("idleLeave", next.Leave);
        }

        if (!home) return ("idleOut", 0);
        if (HomePlan.MealAtHand(world, npc, now)) return ("idleMeal", 0);
        return ("idleRest", 0);
    }

    /// <summary>O porquê em texto, do dado (<c>{at}</c>: a hora citada, HH:MM); nulo sem a frase ou sem o porquê.</summary>
    public static string? Text(WorldState world, Npc npc)
    {
        if (Reason(world, npc) is not { } why || HomePlan.Of(world)?.Texts is not { } texts || !texts.TryGetValue(why.Key, out var text)) return null;
        if (why.AtMs > 0)
        {
            long minute = why.AtMs / 60_000 % (world.Calendar.HoursPerDay * 60L);
            text = text.Replace("{at}", string.Create(CultureInfo.InvariantCulture, $"{minute / 60:00}:{minute % 60:00}"));
        }

        return text;
    }
}
