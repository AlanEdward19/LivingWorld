using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>Multiplicadores físicos puros derivados de Height/Weight/MuscleMass
/// — mesmo shape de <see cref="AttributeMechanic"/>:
/// <c>WorldState × Npc → double</c>, neutro 1.0 quando <see cref="BodyRules.Enabled"/>
/// é falso.</summary>
/// <remarks>
/// Consumidores: trabalho (<see cref="WorkCapacityMultiplier"/>), deslocamento
/// (<see cref="MovementCostMultiplier"/>), combate
/// (<see cref="CombatOffenseMultiplier"/> / <see cref="CombatDamageTakenMultiplier"/>).
/// Equipment compatibility permanece FUTURE_DEPENDENCY (sem sistema de equipamento ainda).
/// </remarks>
public static class BodyMechanic
{
    /// <summary>Incremento diário de MuscleMass sob trabalho físico pesado sustentado
    /// (categoria SLOW) — kg por dia de Work presente no workplace.</summary>
    public const double DailyWorkHardeningDelta = 0.05;

    /// <summary>Capacidade de trabalho físico: cresce com <see cref="Npc.MuscleMass"/>
    /// acima da média do cenário; 1.0 no mean; neutro se BodyRules desabilitado.</summary>
    public static double WorkCapacityMultiplier(WorldState world, Npc npc)
    {
        var rules = world.BodyRules;
        if (!rules.Enabled)
            return 1.0;

        // AD-134: com crescimento, a referência é o adulto médio da vila, e a saúde fraca tira capacidade
        double mean = Math.Max(rules.Growth.Enabled ? rules.Growth.ReferenceAdultMuscleMass : rules.MuscleMassMean, 1e-9);
        // Em mean → 1.0; ±100% da média → ±0.5 no fator (faixa típica ~0.5–1.5).
        return (1.0 + 0.5 * ((npc.MuscleMass - mean) / mean)) * world.NeedsRules.Physiology.WorkFactor(npc.Health) * Hands(npc);
    }

    /// <summary>Ofensa em combate — reusa a curva de MuscleMass de
    /// <see cref="WorkCapacityMultiplier"/> (mesmo atributo causal, outro consumidor).</summary>
    /// <remarks>ADR-0073: a força e o tamanho dados por um poder (ou forma) valem no golpe; 1 para quem não tem.</remarks>
    public static double CombatOffenseMultiplier(WorldState world, Npc npc) =>
        WorkCapacityMultiplier(world, npc) * LivingWorld.Simulation.Extraordinary.Realtime.PowerBody.Might(world, npc);

    /// <summary>Custo de movimento: cresce com Weight/Height acima da média; 1.0 no mean;
    /// neutro se BodyRules desabilitado.</summary>
    public static double MovementCostMultiplier(WorldState world, Npc npc)
    {
        var rules = world.BodyRules;
        if (!rules.Enabled)
            return 1.0;

        if (rules.Growth.Enabled)
        {
            // AD-134: pesa a gordura (IMC acima da referência), a passada curta da criança e a fraqueza
            var growth = rules.Growth;
            double height = Math.Max(npc.Height, 0.3);
            double bmi = npc.Weight / (height * height);
            double bmiFactor = 0.3 * Math.Max(0, bmi - growth.ReferenceAdultBmi) / growth.ReferenceAdultBmi;
            double stride = height < growth.ShortStrideHeight ? 0.5 * (growth.ShortStrideHeight - height) / growth.ShortStrideHeight : 0;
            return Math.Max(0.1, (1.0 + bmiFactor + stride) * world.NeedsRules.Physiology.MovementFactor(npc.Health) * Limp(npc));
        }

        double weightMean = Math.Max(rules.WeightMean, 1e-9);
        double heightMean = Math.Max(rules.HeightMean, 1e-9);
        double weightFactor = 0.3 * ((npc.Weight - weightMean) / weightMean);
        double heightFactor = 0.2 * ((npc.Height - heightMean) / heightMean);
        return Math.Max(0.1, (1.0 + weightFactor + heightFactor) * Limp(npc));
    }

    /// <summary>#1369: o que faz quem perdeu um braço (três quartos do trabalho) ou os dois (metade).</summary>
    private static double Hands(Npc npc) => npc.Harms is null ? 1 : 0.5 + 0.5 * npc.Left(BodyHarm.Arm) / 100;

    /// <summary>#1369: quanto custa o passo de quem perdeu uma perna e anda de muleta, ou as duas.</summary>
    private static double Limp(Npc npc) => npc.Harms is null ? 1 : 1 / (0.3 + 0.7 * npc.Left(BodyHarm.Leg) / 100);

    /// <summary>Dano recebido: massa/altura acima da média absorvem um pouco mais
    /// (multiplicador &lt; 1); abaixo da média sofrem mais. Neutro 1.0 se BodyRules off
    /// ou no mean. Clamp [0.5, 1.5].</summary>
    public static double CombatDamageTakenMultiplier(WorldState world, Npc npc)
    {
        var rules = world.BodyRules;
        if (!rules.Enabled)
            return 1.0;

        double weightMean = Math.Max(rules.WeightMean, 1e-9);
        double heightMean = Math.Max(rules.HeightMean, 1e-9);
        double weightFactor = 0.2 * ((npc.Weight - weightMean) / weightMean);
        double heightFactor = 0.1 * ((npc.Height - heightMean) / heightMean);
        return Math.Clamp(1.0 - weightFactor - heightFactor, 0.5, 1.5);
    }

    /// <summary>Incrementa <see cref="Npc.MuscleMass"/> lentamente após trabalho
    /// físico pesado, clampado em <see cref="BodyRules.MuscleMassMax"/>. No-op se BodyRules
    /// desabilitado ou já no teto.</summary>
    public static void ApplyWorkHardening(WorldState world, Npc npc)
    {
        var rules = world.BodyRules;
        if (!rules.Enabled)
            return;

        double next = Math.Min(npc.MuscleMass + DailyWorkHardeningDelta, rules.MuscleMassMax);
        if (next > npc.MuscleMass)
            npc.SetMuscleMass(next);
    }
}
