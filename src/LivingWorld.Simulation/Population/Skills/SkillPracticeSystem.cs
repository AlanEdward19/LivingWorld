using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Skills;

/// <summary>Ganho de habilidade por prática no trabalho — único ponto
/// que lê <see cref="Npc.RateGene"/> pra fonte <see cref="SkillGainSource.Practice"/>. <c>Daily</c>
/// (design.md): roda logo depois de <see cref="EmploymentSystem"/> e antes de <see
/// cref="ProductionSystem"/>, pra que a produção do mesmo dia já leia a habilidade
/// atualizada.</summary>
[LivingCapability("SKILLS", Consumers = ["inspector.npc.skills"])]
[RunsAfter(typeof(EmploymentSystem))]
public sealed class SkillPracticeSystem : ISimulationSystem
{
    public const string SystemName = "population-skill-practice";

    private readonly SkillsRules _rules;

    public SkillPracticeSystem(SkillsRules rules) => _rules = rules;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Midshift;

    /// <summary>NPC empregado, em ação Work, presente no próprio <see cref="Workplace"/> ganha a
    /// habilidade mapeada pela profissão (<see cref="SkillsRules.SkillByProfession"/>). Sem
    /// mapeamento, sem emprego, ação diferente de Work, ou ausente do local — sem-op, sem
    /// exceção (mesmo padrão de <see cref="ProductionSystem"/> pulando Workplace sem recipe).</summary>
    public void Tick(WorldState world, TickContext ctx)
    {
        if (!_rules.Enabled) return; // flag de teste desliga o sistema
        var rules = world.TradesOf(_rules); // #96, #208: com os ofícios do mundo

        foreach (var npc in world.AliveNpcIndex.Alive) // vivos em ordem de id, sem lista nova por dia
        {
            if (!npc.IsAlive) continue;
            if (npc.Employer is not { } employerId) continue;
            if (npc.CurrentAction != ActionType.Work) continue;
            if (world.FindWorkplace(employerId) is not { } workplace) continue;
            if (npc.CurrentLocation != workplace.Location) continue;
            if (!rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var skillType)) continue;

            double gain = PracticeGain(world, rules, npc, skillType);
            double longer = LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.LongerDay(world, npc); // #148: o dia mais longo pratica mais
            npc.GainSkill(skillType, gain * longer, rules.Cap);
            // #96: quem exerce a junção segue fazendo o trabalho do lugar: a habilidade de origem cresce junto (a peça, o negócio próprio e a obra leem ela)
            if (rules.PartsBySkill?.ContainsKey(skillType.Id) == true && world.TradeBook?.Find(npc.Profession.Id)?.FromProfessionId is { } from
                && rules.SkillByProfession.TryGetValue(from, out var source) && source != skillType)
                npc.GainSkill(source, PracticeGain(world, rules, npc, source) * longer, rules.Cap);
        }
    }

    /// <summary>Quanto uma prática rende a <paramref name="npc"/> em <paramref name="skill"/> agora: a mesma conta do <see cref="Tick"/>,
    /// exposta para a consulta de progresso do jogador (#235) mostrar o ritmo sem reimplementá-la.</summary>
    public static double PracticeGain(WorldState world, SkillsRules rules, Npc npc, SkillType skill)
    {
        double age = (double)(world.CurrentDate.TotalHours - npc.BirthDate.TotalHours) / world.CurrentDate.Calendar.HoursPerYear;
        return rules.Gain(npc.Skills.Get(skill), SkillGainSource.Practice, npc.RateGene.Value)
            * rules.LearnRateOf(skill) // #96: a habilidade própria do mundo tem o seu passo
            * rules.Learning.Aptitude(age) // plasticidade da idade (AD-132)
            * SkillMechanic.ManifestedLearnRate(world, npc)
            * VocationMechanic.LearningFit(rules, npc) // aprende mais no que combina com ele (AD-136)
            * PersonalityRules.Lean(world.NeedsRules.Psyche.PersonalityOrDefault.ConscientiousLearning, npc.Personality.Conscientiousness) // #150
            * world.OntogenyRules.FineMotorWorkFactor(npc.Development); // AD-163: a mão inábil pratica menos
    }
}
