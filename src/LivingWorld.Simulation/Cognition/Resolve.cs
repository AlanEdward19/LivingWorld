using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cognition;

/// <summary>A firmeza com que cada um segura o plano do dia (#1428): a disciplina menos o impulso, sem sorteio nem estado. A disciplina decide
/// a hora de largar; as duas juntas, quanto a falta de gente espera no posto.</summary>
internal static class Resolve
{
    /// <summary>As pessoas deste mundo seguem o plano do dia (<c>PsycheRules.KeepsDayPlan</c>).</summary>
    internal static bool On(WorldState world) => world.NeedsRules.Psyche is { Enabled: true, KeepsDayPlan: true };

    /// <summary>De -1 (só impulso) a 1 (só disciplina).</summary>
    internal static double Of(Npc npc) => (npc.Personality.Conscientiousness - npc.Personality.Impulsivity) / 100.0;

    /// <summary>As horas que o fim do turno anda com a disciplina, para mais ou para menos: na média de quem trabalha, perto de zero. Só ela: com o impulso junto, ele fazia passear
    /// metade do que a extroversão faz, e os dois traços ficavam parecidos (<c>TraitOutcomeTests</c>). De hora em hora, horas cheias; no passo fino, cada um larga no seu
    /// minuto. O corpo a que um jogador deu uma ordem segue o turno do lugar; o que devolveu a escolha ao motor vive como os outros.</summary>
    internal static double ShiftHours(WorldState world, Npc npc)
    {
        if (!(On(world)) || npc.ControlledAction is not null) return 0;
        double hours = (npc.Personality.Conscientiousness - 50) / 100.0 * HoursAtTheEnd - Lean;
        return Math.Clamp(world.FineTime ? hours : Math.Round(hours, MidpointRounding.AwayFromZero), -MaxHours, MaxHours);
    }

    // Lean: a média de quem trabalha é mais disciplinada que 50 (cerca de 55), e largar uma hora cedo tira menos serviço (0,45 h) do que ficar uma hora rende (0,7 h). Com 0,15 a vila
    // padrão trabalhava 40 ± 27 h a mais por adulto-ano, e em cem anos saía da faixa gravada (MindCenturyTests); com 0,4, -1 ± 20.
    private const double HoursAtTheEnd = 5, Lean = 0.4;
    private const int MaxHours = 2;
}
