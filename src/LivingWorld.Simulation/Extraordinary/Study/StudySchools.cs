using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a carta que chama para a escola, a casa que recebe cada um, os pontos, as provas e a taça.</summary>
internal static class StudySchools
{
    /// <summary>Quem fez a idade recebe a carta: vai para a escola dos seus (pais e irmãos), ou para a que tem a casa mais parecida com ele. No começo do mundo, o adulto já passou por uma.</summary>
    internal static void Enroll(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, Npc npc, bool opening)
    {
        if (society.Schools.Count == 0 || StudyPeople.Of(world, npc.Id)?.School is not null) return;
        int age = npc.AgeYears(world.CurrentDate);
        var (school, house) = Pick(world, rules, society, npc, age, opening);
        if (school is null) return;
        if (opening && age >= 18) (StudyPeople.Edit(world, npc.Id).School, StudyPeople.Edit(world, npc.Id).House) = (school.Id, house?.Id);
        else Join(world, ctx, npc, school, house);
    }

    /// <summary>A casa desta escola mais parecida com a pessoa; no empate, a primeira.</summary>
    internal static StudyHouse? Fitting(Npc npc, StudySchool school) => school.Houses.OrderByDescending(h => StudySocietyLife.Trait(npc, h.Trait)).FirstOrDefault();

    internal static void Join(WorldState world, TickContext ctx, Npc npc, StudySchool school, StudyHouse? house)
    {
        var page = StudyPeople.Edit(world, npc.Id);
        (page.School, page.House) = (school.Id, house?.Id);
        ctx.LogEvent(WorldEventKind.PowerSchoolEntered, $"{npc.Id.Value}|{school.Id}|{house?.Id}", StudySystem.SystemName);
        PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(40, Joy: 0.3));
        StudySocietyLife.Notify(world, npc, Letter(school, house));
    }

    private static string Letter(StudySchool school, StudyHouse? house) =>
        $"Uma carta para você, de {school.Name}. {school.Letter}{(house is null ? "" : $" Sua casa: {house.Name}{(house.Motto.Length > 0 ? $" («{house.Motto}»)" : "")}.")}".Trim();

    /// <summary>Quem um jogador conduz e ainda não foi à escola nem comprou a peça tem a carta à mão, mesmo que o jogador tenha chegado depois dela ou outros recados a tenham empurrado para fora.</summary>
    internal static void KeepLetter(WorldState world, PowerStudyRules rules, StudySociety society, Npc npc)
    {
        if (npc.ControllerId is null || StudyPeople.Of(world, npc.Id) is not { LessonHours: 0 } page || society.School(page.School) is not { } school
            || !rules.Kits.Any(k => rules.Spells.Any(s => s.Conduit == k.Artifact) && StudyKits.Lacks(world, npc, k))) return;
        string letter = Letter(school, HouseOf(society, page));
        if (!world.CareersLedger().Notices.Any(n => n.Npc == npc.Id.Value && n.Text == letter)) StudySocietyLife.Notify(world, npc, letter);
    }

    private static (StudySchool? School, StudyHouse? House) Pick(WorldState world, PowerStudyRules rules, StudySociety society, Npc npc, int age, bool opening)
    {
        bool Takes(StudySchool s)
        {
            var own = rules.Classes.Where(c => s.Classes.Contains(c.Id, StringComparer.Ordinal)).ToList();
            return own.Count == 0 ? age >= 11 : own.Min(c => c.FromAgeYears) <= age && (opening || own.Max(c => c.ToAgeYears) >= age); // depois do começo do mundo, quem já passou da idade não vira aluno
        }

        var open = society.Schools.Where(s => !s.Ruined && (s.City is null || s.City == npc.City.ToString()) && Takes(s)).ToList();
        if (open.Count == 0) return (null, null);
        var kin = (npc.Household is { } h ? world.FindHousehold(h)?.Members ?? [] : []).Append(npc.MotherId ?? npc.Id).Append(npc.FatherId ?? npc.Id)
            .Where(id => id != npc.Id && world.FindNpc(id) is { } other && (other.Id == npc.MotherId || other.Id == npc.FatherId || other.MotherId is { } m && m == npc.MotherId)).OrderBy(id => id.Value);
        var family = kin.Select(id => society.School(StudyPeople.Of(world, id)?.School)).FirstOrDefault(s => s is not null && open.Contains(s));
        var from = family is null ? open : [family];
        var best = from.SelectMany(s => s.Houses.Select(house => (School: s, House: house))).OrderByDescending(p => StudySocietyLife.Trait(npc, p.House.Trait)).FirstOrDefault(); // no empate, a primeira do dado
        return best.School is null ? (from[0], null) : (best.School, best.House);
    }

    /// <summary>A turma é da escola dele, ou de todos.</summary>
    internal static bool Admits(WorldState world, StudyClass lesson, Npc npc) =>
        StudySocietyLife.Rules(world)?.OwnerOf(lesson.Id) is not { } school || StudyPeople.Of(world, npc.Id)?.School == school.Id;

    /// <summary>Pode dar esta turma: quem é da escola; na fundada no jogo, quem da cidade souber.</summary>
    internal static bool MayTeach(WorldState world, StudyClass lesson, Npc npc) => StudySocietyLife.Rules(world)?.OwnerOf(lesson.Id)?.City is not null || Admits(world, lesson, npc);

    internal static StudyHouse? HouseOf(StudySociety society, StudyPerson? page) => society.School(page?.School)?.Houses.FirstOrDefault(h => h.Id == page!.House);

    internal static void Score(WorldState world, StudyPerson page, int points)
    {
        if (points == 0 || page.House is not { } house || StudySocietyLife.Rules(world) is null) return;
        var board = StudySocietyLife.Commons(world).Points;
        board[house] = Math.Max(0, board.GetValueOrDefault(house) + points);
    }

    /// <summary>No dia da prova: cada aluno mostra o que sabe da matéria da escola dele, e o nervosismo conta. A nota mexe com ele e com os pontos da casa; de tantas em tantas provas, a taça.</summary>
    internal static void Exams(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, List<Npc> folk)
    {
        if (society.Exams is not { } exams || StudySocietyLife.Day(world, ctx) is var day && (day == 0 || day % exams.EveryDays != 0)) return;
        bool held = false;
        foreach (var npc in folk)
        {
            if (StudyPeople.Of(world, npc.Id) is not { LessonHours: > 0, School: { } id } page || society.School(id) is not { } school || world.IsHeld(npc.Id)) continue;
            int age = npc.AgeYears(world.CurrentDate);
            var asked = rules.Classes.Where(c => school.Classes.Contains(c.Id, StringComparer.Ordinal) && age >= c.FromAgeYears && age <= c.ToAgeYears).SelectMany(c => c.Teaches).Distinct(StringComparer.Ordinal)
                .Where(t => age >= (rules.Spell(t)?.FromAgeYears ?? rules.Brew(t)!.FromAgeYears)).ToList();
            if (asked.Count == 0) continue;
            double nerve = (npc.Personality.EmotionalStability - 50) * 1.5 + (ctx.OneShot($"study-exam-{npc.Id.Value}-{day}").NextDouble() - 0.5) * 160;
            int mark = (int)Math.Clamp(asked.Average(t => page.Skill.GetValueOrDefault(t)) + nerve, 0, 1000);
            bool passed = mark >= exams.PassPm;
            page = StudyPeople.Edit(world, npc.Id);
            page.Grade = exams.Grades.First(g => mark >= g.FromPm).Name;
            if (passed) page.Passed++;
            Score(world, page, passed ? exams.PassPoints : 0);
            PsycheMechanic.Feel(world, npc, ctx.CurrentTick, passed ? new LifeEventImpact(30, Joy: 0.35) : new LifeEventImpact(30, Shame: 0.3, Grief: 0.1));
            ctx.LogEvent(WorldEventKind.PowerExamHeld, $"{npc.Id.Value}|{school.Id}|{mark}|{(passed ? 1 : 0)}", StudySystem.SystemName);
            StudySocietyLife.Notify(world, npc, $"Saiu a sua nota em {school.Name}: {page.Grade} ({mark / 10}%). {(passed ? "Você passou." : "Desta vez não deu; na próxima prova você tenta de novo.")}");
            held = true;
        }
        if (held && ++StudySocietyLife.Commons(world).Exams % exams.CupEvery == 0) Cup(world, ctx, society, exams, folk);
    }

    private static void Cup(WorldState world, TickContext ctx, StudySociety society, StudyExams exams, List<Npc> folk)
    {
        var commons = StudySocietyLife.Commons(world);
        foreach (var school in society.Schools)
        {
            if (school.Ruined) continue;
            if (school.Houses.Count < 2 || school.Houses.OrderByDescending(h => commons.Points.GetValueOrDefault(h.Id)).First() is not { } best || commons.Points.GetValueOrDefault(best.Id) is not (> 0 and var points)) continue;
            commons.CupHouse = best.Id;
            foreach (var npc in folk)
                if (StudyPeople.Of(world, npc.Id)?.House == best.Id) PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(30, Joy: 0.4));
            ctx.LogEvent(WorldEventKind.PowerCupWon, $"{school.Id}|{best.Id}|{points}", StudySystem.SystemName);
            StudySocietyLife.Tell(world, ctx, $"{best.Name} ganhou {exams.Cup} de {school.Name}, com {points} pontos.");
            foreach (var house in school.Houses) commons.Points.Remove(house.Id);
        }
    }
}
