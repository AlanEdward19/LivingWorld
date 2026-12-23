using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>Quanto uma pessoa está ligada a outra e quanto se assusta (#217): as duas medidas que decidem toda reação do além.</summary>
internal static class Ties
{
    /// <summary>0–100. O parentesco puxa por si e o laço vivido modula, metade de cada, como em quem dá pela falta de um sumido.</summary>
    internal static double Bond(WorldState world, Npc from, Npc to)
    {
        bool kin = from.Spouse == to.Id || from.MotherId == to.Id || from.FatherId == to.Id || to.MotherId == from.Id || to.FatherId == from.Id;
        if (!world.Relationships.TryGetValue(new RelationshipKey(from.Id, to.Id), out var tie)) return kin ? 100 : 0;
        double lived = Math.Clamp((tie.Trust + tie.Affection) / 2, 0, 100);
        return kin ? (100 + lived) / 2 : lived;
    }

    /// <summary>0,4 a 1,4: quem é pouco estável e evita risco teme mais.</summary>
    internal static double Fearfulness(Npc npc) =>
        0.4 + (100 - npc.Personality.EmotionalStability + npc.Personality.RiskAversion) / 200.0;
}
