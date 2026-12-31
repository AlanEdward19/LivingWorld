using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Health;

/// <summary>#161: a tristeza pós-parto no cuidado do bebê. A mãe abatida deixa passar parte das mamadas e da atenção, na proporção
/// do abatimento que ela sente agora; outra lactante da casa repõe tudo e outro adulto repõe a maior parte. O que falta vira papa ou
/// fome (<c>TryApplyEatCore</c>), risco de quem não mama (<c>MortalitySystem</c>) e menos leite dado (<see cref="Lactation"/>). Nada
/// é guardado: lê o parto, o luto da mãe e quem mora na casa.</summary>
public static class PostpartumCare
{
    /// <summary>A mãe ficou com a tristeza que dura meses depois do parto deste tick (sorteio fixo do parto).</summary>
    public static bool IsLowAfterBirth(WorldState world, Npc mother, long birthTick) =>
        world.Rng.DrawFor("postpartum-mood", unchecked(mother.Id.Value * 1_000_003L + birthTick))
            < world.PopulationRules.Fertility.Endocrine.PostpartumDepressionShare;

    /// <summary>Parte do cuidado do lactente que ninguém dá agora (0 = nenhuma).</summary>
    public static double Deficit(WorldState world, Npc baby, long tick)
    {
        var fertility = world.PopulationRules.Fertility;
        if (!fertility.Endocrine.Enabled || fertility.Transitions is not { PostpartumCareWithdrawal: > 0 } rules) return 0;
        if (baby.MotherId is not { } motherId || world.FindNpc(motherId) is not { IsAlive: true } mother) return 0;
        if (mother.Household is not { } home || baby.Household != home) return 0;
        // só o parto deste bebê, e só a mãe que ainda sente alguma coisa (barato: quase toda mãe sai aqui)
        if (mother.Reproduction?.LastBirthTick != baby.BirthDate.TotalHours) return 0;
        double sadness = PsycheMechanic.EmotionOf(world, mother, Emotion.Grief, tick);
        if (sadness <= 0 || !IsLowAfterBirth(world, mother, baby.BirthDate.TotalHours)) return 0;
        double missing = rules.PostpartumCareWithdrawal * Math.Min(1, sadness);

        if (world.FindHousehold(home) is not { } household || LivingWorld.Simulation.Crime.CellNursling.CellOf(world, baby, tick) is not null) return missing; // #1258: na cela ninguém cobre
        bool covered = false;
        foreach (var id in household.Members)
        {
            if (id == mother.Id || id == baby.Id || world.FindNpc(id) is not { IsAlive: true } other || other.City != baby.City
                || world.IsTakenAway(id)) continue; // #165: quem está preso não está em casa para dar o peito nem para cobrir (o escondido está)
            if (Lactation.CanNurse(world, other, tick)) return 0;
            covered |= world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) != LifeStage.Child
                && !SickBehavior.IsBedridden(world, other.Id)
                && !LivingWorld.Simulation.Population.Family.HouseholdCare.IsDependent(world, other.Id); // #151: a avó que depende de cuidado não cobre a mamada
        }
        return covered ? missing * (1 - rules.PostpartumCareCover) : missing;
    }

    /// <summary>Esta mamada passou: ninguém levou o bebê ao peito (sorteio do bebê e do tick).</summary>
    public static bool MissesFeed(WorldState world, Npc baby, long tick)
    {
        if (!Lactation.Enabled(world) || !Lactation.IsNursling(world, baby, tick)) return false;
        double missing = Deficit(world, baby, tick);
        return missing > 0 && world.Rng.DrawFor("postpartum-care", unchecked(baby.Id.Value * 1_000_003L + tick)) < missing;
    }
}
