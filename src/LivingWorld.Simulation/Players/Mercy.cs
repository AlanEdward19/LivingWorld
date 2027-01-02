using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Players;

/// <summary>#1426: quem está ganhando poupa? Vem de quem a pessoa é (bondade, medo), do que sente pelo alvo (afeto, raiva, mágoa) e de quem olha, com os pesos de <see cref="MercyRules"/>; vale
/// para o poder e para o braço. Quem luta pela própria vida não poupa; quem prometeu não matar (<see cref="HiddenLife.Spares"/>) nunca mata.</summary>
public static class Mercy
{
    private const int FightsForLife = 40, ChildYears = 14;

    /// <summary>Prometeu não matar, e é dono dos próprios atos (o jogador decide os dele).</summary>
    internal static bool Vowed(WorldState world, Npc npc) => npc.ControllerId is null && world.DoubleLifeOf(npc.Id.Value) is { Spares: true };

    /// <summary>Com <paramref name="target"/> como está, não o fere mais: só o prende, ou para.</summary>
    internal static bool Spares(WorldState world, Npc npc, Npc target)
    {
        var rules = world.Players.MercyNow;
        if (Vowed(world, npc)) return target.Health <= Math.Max(rules.Vowed, Line(world, npc, target));
        if (target.Health > rules.Most || npc.Health <= FightsForLife && PowerCombat.Started(target, npc, world.CurrentDate.TotalMilliseconds)) return false;
        double line = Line(world, npc, target);
        return target.Health <= line || target.Health <= line + 2 * rules.PerWitness && target.Health <= line + Exposure(world, npc, target); // olhar em volta custa: só quando pode mudar a resposta
    }

    /// <summary>A saúde do alvo em que ele para, sem contar quem olha.</summary>
    private static double Line(WorldState world, Npc npc, Npc target)
    {
        var rules = world.Players.MercyNow;
        long tick = world.CurrentDate.TotalHours;
        double kind = (npc.Personality.Agreeableness + npc.Personality.Altruism) / 200.0;
        double anger = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.AffectOf(world, npc, tick).Anger : 0;
        double grudge = world.CrimeOn && world.Crime!.GrudgeOf(npc.Id.Value, target.Id.Value) is { } held
            ? Violence.Intensity(world.CrimeRules!.Violence, held, tick, world.Calendar.HoursPerDay) / 100.0 : 0;
        return Math.Clamp(rules.At + rules.PerKindness * (kind - 0.5) + rules.PerCare * PossessionWill.CareFor(world, npc, target) / 100
            + (target.AgeYears(world.CurrentDate) < ChildYears ? rules.PerChild : 0) - rules.PerAnger * anger - rules.PerGrudge * grudge, -rules.Most, rules.Most);
    }

    /// <summary>O medo de ser visto matando: cresce com a cautela e com o que tem a perder (o nome limpo, a casa); diante da guarda dobra, e a máscara o encolhe.</summary>
    private static double Exposure(WorldState world, Npc npc, Npc target)
    {
        var rules = world.Players.MercyNow;
        double clean = 1 - Math.Clamp(Justice.InfamyOf(world, npc.Id.Value, world.CurrentDate.TotalHours).All / 100, 0, 1);
        double stake = npc.Personality.RiskAversion / 100.0 * clean * (npc.Household is null ? 0.5 : 1);
        bool seen = false, guard = false;
        foreach (var other in PowerWitness.Watching(world, npc))
            if (other.Id != target.Id) (seen, guard) = (true, guard || other.Profession.Id == world.TheftRules.GuardProfessionId);
        return !seen ? 0 : rules.PerWitness * stake * (guard ? 2 : 1) * (DoubleLife.Masked(world, npc) ? rules.Masked : 1);
    }

    /// <summary>O golpe de quem é muito mais forte que gente: ele o mede para deixar o outro na saúde em que pararia, sem ir abaixo de um soco comum nem acima de <see cref="MercyRules.BlowPunches"/> deles. O frio, o enfurecido e quem foi atacado e luta pela vida não medem; o jogador decide o dele.</summary>
    internal static int Measured(WorldState world, Npc npc, Npc target, int harm, double punch)
    {
        if (npc.ControllerId is not null || npc.Health <= FightsForLife && PowerCombat.Started(target, npc, world.CurrentDate.TotalMilliseconds)) return harm;
        double line = Line(world, npc, target);
        return line <= 0 ? harm : Math.Min(harm, (int)Math.Min(punch * Math.Max(1, world.Players.MercyNow.BlowPunches), Math.Max(punch, target.Health - line)));
    }

    /// <summary>O dano que sai da mão de quem prometeu não matar: para antes do golpe que mataria.</summary>
    internal static int Checked(WorldState world, Npc npc, Npc target, int harm) =>
        harm > 0 && Vowed(world, npc) ? Math.Clamp(target.Health - AliveNpcIndex.EndangeredHealth - 1, 0, harm) : harm;
}
