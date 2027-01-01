using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: as turmas: quem mais sabe ensina, quem tem a idade é chamado, e só aprende quem está lá, na hora, com quem ensina.</summary>
internal static class StudyLessons
{
    private const int TeacherYears = 21;

    /// <summary>No começo do dia: forma as turmas de hoje e chama a gente (quem um jogador conduz vai se quiser).</summary>
    internal static void Call(WorldState world, TickContext ctx, PowerStudyRules rules, List<Npc> folk)
    {
        int hpd = world.Calendar.HoursPerDay;
        long day = ctx.CurrentTick / hpd;
        int weekday = world.Calendar.WeekdayOf(day);
        var busy = new HashSet<long>();
        if (rules.Society is { } society) StudyMatches.Call(world, ctx, rules, society, folk, busy);
        foreach (var lesson in rules.Classes)
        {
            if (!lesson.Days.Contains(weekday) || ctx.CurrentTick >= day * hpd + lesson.Hour + lesson.Hours) continue; // o mundo pode abrir com a aula de hoje já dada
            foreach (var city in folk.Select(n => n.City).Distinct().OrderBy(c => c.Value).ToList()) // cada cidade tem a turma dela
            {
                string where = city.ToString();
                if (rules.Society?.OwnerOf(lesson.Id)?.City is { } only && only != where) continue; // a fundada no jogo é de uma cidade só
                if (!StudyFoundations.Stands(world, lesson.Place, city)) continue; // o prédio da aula está no chão
                var free = folk.FindAll(n => n.City == city && !busy.Contains(n.Id.Value) && !Customs.Called(world, n, day) && !world.IsHeld(n.Id));
                var roster = world.PowerStudy!.Rosters.Find(r => r.Class == lesson.Id && r.City == where);
                var teachers = free.FindAll(n => (n.ControllerId is null || Posted(world, rules, lesson, n)) && n.AgeYears(world.CurrentDate) >= TeacherYears && Mastery(world, n, lesson) > 0 && StudySchools.MayTeach(world, lesson, n));
                var teacher = teachers.Find(n => Posted(world, rules, lesson, n)) ?? teachers.Find(n => n.Id.Value == roster?.Teacher) ?? teachers.OrderBy(n => StudyFigures.Any(world, n)) // o grão-mestre e quem chefia o círculo só dão aula se não há outro
                    .ThenByDescending(n => Mastery(world, n, lesson)).ThenBy(n => n.Id.Value).FirstOrDefault();
                if (teacher is null || PlaceOf(world, lesson.Place, teacher) is not { } place) continue;
                var students = free.Where(n => n.Id != teacher.Id && Fits(world, lesson, n))
                    .OrderByDescending(n => roster?.Students.Contains(n.Id.Value) == true).ThenBy(n => n.Id.Value).Take(lesson.Size).ToList();
                if (students.Count == 0) continue;
                if (roster is null) world.PowerStudy.Rosters.Add(roster = new StudyRoster { Class = lesson.Id, City = where });
                (roster.Teacher, roster.Students, roster.Day) = (teacher.Id.Value, students.ConvertAll(n => n.Id.Value), day);
                world.TouchPowerStudy();
                long from = day * hpd + lesson.Hour;
                // sai de casa uma hora antes: quem está no meio de outra coisa ainda chega
                var call = new Invitation(CustomKind.Lesson, place.X, place.Y, Math.Max(ctx.CurrentTick, from - 1), from + lesson.Hours, 0, teacher.Id.Value);
                foreach (var npc in students.Prepend(teacher))
                {
                    busy.Add(npc.Id.Value);
                    if (npc.ControllerId is null) Customs.Accept(world, npc, StudyTrains.ByRail(world, rules, npc, lesson.Place, place) is { } platform ? call with { X = platform.X, Y = platform.Y } : call);
                }
            }
        }
    }

    /// <summary>A aula em que ela cabe e que está acontecendo (0 ou menos), ou a próxima, e daqui a quantas horas.</summary>
    internal static (StudyClass Lesson, int HoursAhead)? Next(WorldState world, PowerStudyRules rules, Npc npc)
    {
        int hpd = world.Calendar.HoursPerDay, hour = (int)(world.CurrentDate.TotalHours % hpd);
        long today = world.CurrentDate.TotalHours / hpd;
        for (int ahead = 0; ahead <= world.Calendar.DaysPerWeek; ahead++)
            if (rules.Classes.Where(c => (ahead > 0 || Called(world, npc, c, today)) && c.Days.Contains(world.Calendar.WeekdayOf(today + ahead)) && (ahead > 0 || hour < c.Hour + c.Hours) && Fits(world, c, npc) && StudyFoundations.Stands(world, c.Place, npc.City))
                .OrderBy(c => c.Hour).ThenBy(c => c.Id, StringComparer.Ordinal).FirstOrDefault() is { } lesson) return (lesson, ahead * hpd + lesson.Hour - hour);
        return null;
    }

    /// <summary>A turma de hoje existe e ela está nela? Antes da primeira hora do mundo, ninguém foi chamado ainda: vale o calendário.</summary>
    private static bool Called(WorldState world, Npc npc, StudyClass lesson, long today) =>
        world.PowerStudy is not { Started: true } book || book.Rosters.Exists(r => r.Class == lesson.Id && r.Day == today && r.Students.Contains(npc.Id.Value));

    internal static bool Fits(WorldState world, StudyClass lesson, Npc npc) => StudySchools.Admits(world, lesson, npc) && npc.AgeYears(world.CurrentDate) is var age && age >= lesson.FromAgeYears && age <= lesson.ToAgeYears;

    /// <summary>Pediu e ganhou a vaga de professor na escola desta turma (<see cref="StudyJourneys"/>).</summary>
    private static bool Posted(WorldState world, PowerStudyRules rules, StudyClass lesson, Npc npc) =>
        StudyPeople.Of(world, npc.Id)?.Teaches is { } school && rules.Society?.OwnerOf(lesson.Id)?.Id == school;

    private static int Mastery(WorldState world, Npc npc, StudyClass lesson) => lesson.Teaches.Sum(what => StudyPeople.Skill(world, npc.Id, what));

    /// <summary>Onde a turma se reúne: o lugar do tipo pedido na cidade de quem ensina; sem nenhum, o largo.</summary>
    internal static CellCoord? PlaceOf(WorldState world, int type, Npc npc) => Building(world, type, npc)?.Location ?? world.FindActiveCity(npc.City)?.Location;

    /// <summary>O lugar deste tipo na cidade dela; nulo se não há.</summary>
    internal static LivingWorld.Domain.Economy.Workplace? Building(WorldState world, int type, Npc npc) =>
        type < 0 ? world.FindWorkplace(new WorkplaceId(-type)) : // o lugar da escola fundada no jogo
        world.Workplaces.Where(w => !w.Closed && w.City == npc.City && w.LocationType.Id == type && !StudyFoundations.IsFounded(world, w)).OrderBy(w => StudyFoundations.HurtPm(world, w) >= 1000).ThenBy(w => w.Id.Value).FirstOrDefault();

    /// <summary>A hora que acabou foi de aula? Quem estava lá com quem ensina aprende o que menos sabe da matéria.</summary>
    internal static void Teach(WorldState world, TickContext ctx, PowerStudyRules rules)
    {
        int hpd = world.Calendar.HoursPerDay;
        long day = (ctx.CurrentTick - 1) / hpd; // o dia da hora que acabou: à meia-noite, ainda é o de ontem
        long hour = ctx.CurrentTick - day * hpd;
        foreach (var roster in world.PowerStudy!.Rosters)
        {
            if (rules.Society is { } ways && (ways.Passages ?? ways.Line ?? (object?)ways.Portkeys) is not null && ctx.CurrentTick / hpd == roster.Day && rules.Classes.FirstOrDefault(c => c.Id == roster.Class) is { } soon && ctx.CurrentTick % hpd == soon.Hour)
                foreach (long id in roster.Students.Prepend(roster.Teacher))
                    if (world.FindNpc(new NpcId(id)) is { IsAlive: true } late && !There(world, late, PlaceOf(world, soon.Place, late) ?? late.CurrentLocation)) { if (!StudyTrains.ToClass(world, ctx, rules, late, soon.Place) && !StudyPortkeysLife.ToClass(world, ctx, ways, late, PlaceOf(world, soon.Place, late) ?? late.CurrentLocation)) StudyChimneys.ToClass(world, ctx, rules, late, soon.Place); }
            if (roster.Day != day || rules.Classes.FirstOrDefault(c => c.Id == roster.Class) is not { } lesson || hour <= lesson.Hour || hour > lesson.Hour + lesson.Hours
                || world.FindNpc(new NpcId(roster.Teacher)) is not { IsAlive: true } teacher || PlaceOf(world, lesson.Place, teacher) is not { } place) continue;
            if (!There(world, teacher, place))
            {
                if (hour == lesson.Hour + lesson.Hours && roster.HeldDay != day && rules.Society?.Journey is { } post) StudyJourneys.Attended(world, ctx, post, teacher, came: false);
                continue;
            }
            int learned = 0;
            if (Building(world, lesson.Place, teacher) is { } hall)
                foreach (long id in roster.Students.Prepend(roster.Teacher)) // o intervalo: quem está na escola com fome come na mesa dela
                    if (world.FindNpc(new NpcId(id)) is { IsAlive: true } eater && There(world, eater, place)) Objects.PlacePantry.Help(world, eater, hall);
            foreach (long id in roster.Students)
            {
                if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } student || !There(world, student, place)) continue;
                var page = StudyPeople.Edit(world, student.Id);
                int age = student.AgeYears(world.CurrentDate);
                string? what = lesson.Teaches.Where(t => age >= (rules.Spell(t)?.FromAgeYears ?? rules.Brew(t)!.FromAgeYears)).OrderBy(t => page.Skill.GetValueOrDefault(t)).FirstOrDefault();
                if (what is null) continue;
                if (rules.Spell(what) is not null && !StudyPeople.Has(world, student.Id, what)) ExtraordinaryStateSystem.Acquire(world, ctx, student, what, $"lesson:{lesson.Id}", null, seen: false);
                StudyPeople.Train(page, what, lesson.PerHour * (0.5 + StudyPeople.Skill(world, teacher.Id, what) / 2000.0));
                page.LessonHours++;
                StudySchools.Score(world, page, 1);
                learned++;
            }
            if (learned == 0 || roster.HeldDay == day) continue;
            roster.HeldDay = day;
            StudyTradesLife.Lesson(world, teacher, lesson);
            if (rules.Society?.Journey is { } journey) StudyJourneys.Attended(world, ctx, journey, teacher, came: true);
            ctx.LogEvent(WorldEventKind.PowerLessonHeld, $"{teacher.Id.Value}|{lesson.Id}|{learned}", StudySystem.SystemName);
        }
    }

    /// <summary>É hora de ir (ou de ficar) na aula a que foi chamada? Sono, fome, sede, doença e o aperto da casa vêm antes.</summary>
    internal static bool Calls(WorldState world, Npc npc, ActionType candidate, long nowMs) =>
        npc.Invitation is { Kind: CustomKind.Lesson } && npc.ControllerId is null && npc.ControlledAction is null && npc.CurrentAction != ActionType.Sleep
        && candidate is ActionType.Idle or ActionType.Socialize or ActionType.Work or ActionType.UsePower
        && Customs.PlaceNow(world, npc) is not null && !LivingWorld.Simulation.Objects.ObjectUsage.HasCriticalNeed(world, npc, nowMs);

    private const int NearCells = 6;

    /// <summary>Está no lugar da aula: dentro do prédio dele ou a poucos passos da porta, e acordado.</summary>
    internal static bool There(WorldState world, Npc npc, CellCoord place)
    {
        if (npc.CurrentAction is ActionType.Sleep || npc.IsAway) return false;
        if (npc.CurrentLocation == place && npc.CurrentAction != ActionType.Travel) return true;
        var at = PlayerGround.PoseOf(world, npc);
        return Math.Abs(at.X - place.X) <= NearCells && Math.Abs(at.Y - place.Y) <= NearCells;
    }
}
