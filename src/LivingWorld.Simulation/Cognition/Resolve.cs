using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cognition;

/// <summary>A firmeza com que cada um segura o plano do dia (#1428): a disciplina menos o impulso, sem sorteio nem estado. Quem é disciplinado fica até
/// acabar o serviço; quem é impulsivo larga o posto antes.</summary>
internal static class Resolve
{
    /// <summary>As pessoas deste mundo seguem o plano do dia (<c>PsycheRules.KeepsDayPlan</c>).</summary>
    internal static bool On(WorldState world) => world.NeedsRules.Psyche is { Enabled: true, KeepsDayPlan: true };

    /// <summary>De -1 (só impulso) a 1 (só disciplina).</summary>
    internal static double Of(Npc npc) => (npc.Personality.Conscientiousness - npc.Personality.Impulsivity) / 100.0;

    /// <summary>As horas que o fim do turno anda, para mais ou para menos: na média da gente, zero. De hora em hora, horas cheias; no passo fino, cada um larga no seu
    /// minuto. O corpo a que um jogador deu uma ordem segue o turno do lugar; o que devolveu a escolha ao motor vive como os outros.</summary>
    internal static double ShiftHours(WorldState world, Npc npc)
    {
        if (!(On(world)) || npc.ControlledAction is not null) return 0;
        double hours = Of(npc) * HoursAtTheEnd - Lean;
        return Math.Clamp(world.FineTime ? hours : Math.Round(hours, MidpointRounding.AwayFromZero), -MaxHours, MaxHours);
    }

    // Lean: largar cedo rende menos folga do que ficar rende serviço (quem larga ainda volta ao posto por conta própria); sem ela a cidade média trabalhava 56 h a mais por adulto-ano, com ela 23 ± 19
    private const double HoursAtTheEnd = 3, Lean = 0.15;
    private const int MaxHours = 2;
}
