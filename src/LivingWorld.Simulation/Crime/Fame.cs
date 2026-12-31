using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Crime;

/// <summary>A má fama na vida de quem a tem (#165): o patrão que não quer, o noivado que se desfaz, a ajuda que não vem. Lê a própria má
/// fama (furto, briga e, denunciada ou vista, a violência doméstica e a sexual); sem fama nenhuma não gasta sorteio.</summary>
internal static class Fame
{
    /// <summary>A má fama (0..1) de alguém; a violenta conta mais com <paramref name="violentFactor"/>.</summary>
    public static double WeightOf(WorldState world, long npc, long now, double violentFactor = 1.0)
    {
        if (!world.CrimeOn || world.Crime!.Records.Count == 0) return 0;
        var (all, violent) = Justice.InfamyOf(world, npc, now);
        return Math.Clamp(Math.Max(all, violent * violentFactor) / 100.0, 0, 1);
    }

    /// <summary>O patrão recusa quem tem má fama: uma resposta por oficina e por mês.</summary>
    public static bool EmployerRefuses(WorldState world, LivingWorld.Simulation.Scheduling.TickContext ctx, Npc seeker, long workplace)
    {
        if (world.CrimeRules?.CourtOn is not { } rules) return false;
        double weight = WeightOf(world, seeker.Id.Value, ctx.CurrentTick, rules.ViolentFameFactor);
        if (weight < 0.01) return false;
        long month = ctx.CurrentTick / world.Calendar.HoursPerMonth;
        return ctx.OneShot($"fame-hire-{seeker.Id.Value}-{workplace}-{month}").NextDouble() < rules.HireRefusal * weight;
    }

    /// <summary>No fim do namoro, a família do outro desfaz o noivado de quem tem má fama.</summary>
    public static bool BreaksEngagement(WorldState world, LivingWorld.Simulation.Scheduling.TickContext ctx, Npc a, Npc b)
    {
        if (world.CrimeRules?.CourtOn is not { } rules) return false;
        double weight = Math.Max(WeightOf(world, a.Id.Value, ctx.CurrentTick, rules.ViolentFameFactor), WeightOf(world, b.Id.Value, ctx.CurrentTick, rules.ViolentFameFactor));
        return weight >= 0.01 && ctx.OneShot($"fame-marry-{a.Id.Value}-{b.Id.Value}-{ctx.CurrentTick}").NextDouble() < rules.MarriageRefusal * weight;
    }

    /// <summary>Quanto sobra da vontade de ajudar uma casa (1 = toda): a pior fama entre os adultos dela; com criança em casa, metade do peso.</summary>
    public static double AidLeft(WorldState world, IReadOnlyList<Npc> members, long now)
    {
        if (world.CrimeRules?.CourtOn is not { } rules || world.Crime!.Records.Count == 0) return 1;
        double worst = 0;
        bool child = false;
        foreach (var member in members)
            if (world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child) child = true;
            else worst = Math.Max(worst, WeightOf(world, member.Id.Value, now));
        return 1 - rules.AidRefusal * worst * (child ? 0.5 : 1);
    }
}
