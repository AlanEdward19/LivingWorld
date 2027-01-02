using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o dia de quem tem posto num lugar do povo, nos mundos em que a rotina não traz faixa de trabalho. A hora de abrir e as folgas são de cada um (o cuidadoso abre cedo);
/// é só a rotina: fome, sono, luto e casa continuam a passar à frente, como em qualquer emprego.</summary>
internal static class StudyShift
{
    private const int Hours = 8, Earliest = 7, DaysOff = 2;

    private static (int Start, int Off)? Plan(WorldState world, Npc npc) =>
        world.PowerStudy is null || npc.Employer is null || world.ActionCatalog.Rhythm is not null || npc.ControllerId is not null || !StudyTradesLife.Holds(world, npc) ? null
            : (Earliest + (100 - npc.Personality.Conscientiousness) / 30, (int)(npc.Id.Value % world.Calendar.DaysPerWeek));

    private static bool In(WorldState world, (int Start, int Off) plan, long hour)
    {
        int hpd = world.Calendar.HoursPerDay, week = world.Calendar.DaysPerWeek;
        long day = hour / hpd;
        int at = (int)(hour % hpd);
        return at >= plan.Start && at < plan.Start + Hours && (day + week - plan.Off) % week >= DaysOff;
    }

    internal static bool Applies(WorldState world, Npc npc) => Plan(world, npc) is not null;

    internal static bool Works(WorldState world, Npc npc, long hour) => Plan(world, npc) is { } plan && In(world, plan, hour);

    /// <summary>É hora do posto, e o posto tem freguesia: quem quer ver gente vai para lá.</summary>
    internal static bool Company(WorldState world, Npc npc) =>
        StudyTradesLife.Rules(world) is { CompanyPerHour: > 0 } && Works(world, npc, world.CurrentDate.TotalHours);

    /// <summary>Horas até a rotina mudar, contando o turno do posto: a primeira das duas trocas.</summary>
    internal static int Until(WorldState world, Npc npc, long hour, int routine)
    {
        if (Plan(world, npc) is not { } plan) return routine;
        bool now = In(world, plan, hour);
        for (int ahead = 1; ahead < routine; ahead++) if (In(world, plan, hour + ahead) != now) return ahead;
        return routine;
    }
}
