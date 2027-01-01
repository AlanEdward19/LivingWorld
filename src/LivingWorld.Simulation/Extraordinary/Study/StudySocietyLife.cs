using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a hora da sociedade do povo: reparte o dia entre famílias, escolas, provas, jogo, conselho, círculo e maldições. Sem o bloco <c>Society</c>, nada.</summary>
internal static class StudySocietyLife
{
    private const int NoonHour = 12, SchoolHour = 8;

    internal static StudySociety? Rules(WorldState world) => StudyPeople.Rules(world)?.Society;

    internal static StudyCommons Commons(WorldState world)
    {
        var book = StudyPeople.Book(world);
        world.TouchPowerStudy();
        return book.Commons ??= new StudyCommons();
    }

    /// <summary>Uma vez, com o povo já marcado: de que família cada um vem, a escola em que estudou, a varinha que o escolheu e o mal que já tem.</summary>
    internal static void Start(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        if (rules.Society is not { } society) return;
        foreach (var npc in folk.OrderBy(n => n.BirthDate.TotalMilliseconds).ThenBy(n => n.Id.Value)) // o mais velho primeiro: o filho vai para a escola dos pais
        {
            StudyFamilies.Settle(world, ctx, rules, society, npc);
            StudySchools.Enroll(world, ctx, rules, society, npc, opening: true);
            StudyWands.Choose(world, ctx, society, npc);
            if (society is { Circle: { } circle, Council: { } council } && npc.AgeYears(world.CurrentDate) >= circle.FromAgeYears && council.Forbidden.Any(f => StudyPeople.Has(world, npc.Id, f)))
                StudyCircles.Join(world, ctx, council, npc, null); // o cenário já o fez sabendo o proibido
        }
        StudyCurses.Start(world, ctx, society, folk);
        StudyFigures.Settle(world, ctx, rules, society, folk);
        StudyLegends.Start(world, ctx, society, folk, opening: true);
    }

    internal static void Hourly(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk, long hour)
    {
        if (rules.Society is not { } society) return;
        StudyMatches.Play(world, ctx, rules, society);
        StudyCurses.Hourly(world, ctx, society, hour);
        StudyCircles.Hourly(world, ctx, rules, society, folk);
        if (society.Council is { } council && hour == council.TrialHour) StudyCouncils.Judge(world, ctx, council);
        if (hour == SchoolHour)
            foreach (var npc in folk)
            {
                StudyFamilies.Settle(world, ctx, rules, society, npc);
                StudySchools.Enroll(world, ctx, rules, society, npc, opening: false);
                StudyWands.Choose(world, ctx, society, npc);
            }
        if (hour == SchoolHour)
        {
            StudyFigures.Settle(world, ctx, rules, society, folk);
            StudyLegends.Start(world, ctx, society, folk, opening: false); // o mundo que já andava
        }
        StudyLegends.Hourly(world, ctx, hour);
        foreach (var npc in folk) StudySchools.KeepLetter(world, rules, society, npc);
        if (hour != NoonHour) return;
        StudySchools.Exams(world, ctx, rules, society, folk);
        StudyFamilies.Scorn(world, ctx, rules, society, folk);
        StudyCircles.Gather(world, ctx, society, folk);
    }

    // --- em comum ---

    internal static int Trait(Npc npc, string trait) => MindMechanic.ReadTrait(npc.Personality, trait);

    /// <summary>Um fato que o povo comenta: entra no jornal, se há um.</summary>
    internal static void Tell(WorldState world, TickContext ctx, string text, Npc? who = null)
    {
        if (Rules(world)?.Paper is not { } paper) return;
        var news = Commons(world).News;
        news.Add(new StudyNews(ctx.CurrentTick, text, who?.Id.Value));
        if (news.Count > paper.Keep) news.RemoveRange(0, news.Count - paper.Keep);
    }

    /// <summary>Um recado para quem um jogador conduz.</summary>
    internal static void Notify(WorldState world, Npc npc, string text)
    {
        if (npc.ControllerId is null || text.Length == 0) return;
        world.CareersLedger().Notify(world.CurrentDate.TotalMilliseconds, npc.Id.Value, npc.Household?.Value ?? 0, "study", text, 0, null, LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world)?.Rules.NoticeKeep ?? 40);
        world.CareersChanged();
    }

    internal static long Day(WorldState world, TickContext ctx) => ctx.CurrentTick / world.Calendar.HoursPerDay;
}
