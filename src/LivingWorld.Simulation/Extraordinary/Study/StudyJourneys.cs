using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a jornada. Quem é de fora e sabe do segredo pede a alguém do povo que confie nele; passa na prova de entrada e acorda o dom. Com idade de escola, recebe a carta; passada a idade, aprende com
/// quem lhe abriu a porta. Quem venceu as provas pode pedir uma vaga de professor, e a perde se falta.</summary>
internal static class StudyJourneys
{
    private const int CuriousFrom = 55, CuriousPm = 25, MinAge = 11, NearCells = 6;

    internal static StudyJourney? Rules(WorldState world) => StudySocietyLife.Rules(world)?.Journey;

    private static int Trust(WorldState world, Npc of, Npc on) => world.Relationships.TryGetValue(new RelationshipKey(of.Id, on.Id), out var bond) ? (int)bond.Trust : 0;

    /// <summary>Sabe que o povo existe: viu e não esqueceu, ou mora com alguém dele.</summary>
    internal static bool Aware(WorldState world, PowerStudyRules rules, Npc npc) => !StudyPeople.Folk(world, rules, npc) && (StudySecrets.Remembers(world, npc.Id) || StudyPeople.Knows(world, rules, npc));

    /// <summary>Sabe do segredo desta pessoa: viu ou ouviu contar dela, ou as duas moram juntas. De ninguém mais ele desconfia.</summary>
    internal static bool Suspects(WorldState world, Npc npc, Npc folk)
    {
        if (npc.Household is { } home && folk.Household == home) return true;
        foreach (var secret in world.PowerStudy?.Secrets ?? []) if (secret.Witness == npc.Id.Value && secret.About == folk.Id.Value) return true;
        return false;
    }

    /// <summary>Por que esta pessoa não lhe abre a porta agora; nulo se abre.</summary>
    internal static string? Refusal(WorldState world, PowerStudyRules rules, StudyJourney journey, Npc npc, Npc folk)
    {
        if (!Aware(world, rules, npc) || !Suspects(world, npc, folk)) return "você nem sabe o que pedir";
        if (npc.AgeYears(world.CurrentDate) < MinAge) return "ainda é cedo: volte com onze anos";
        if (Trust(world, folk, npc) < journey.Trust) return $"{folk.Name} ainda não confia em você o bastante";
        long wait = (StudyPeople.Of(world, npc.Id)?.AskedTick ?? 0) is > 0 and var last ? last + (long)journey.RetryDays * world.Calendar.HoursPerDay - world.CurrentDate.TotalHours : 0;
        return wait > 0 ? $"você já tentou; espere mais {(wait + world.Calendar.HoursPerDay - 1) / world.Calendar.HoursPerDay} dia(s)" : null;
    }

    /// <summary>A prova de entrada: calma, curiosidade e um tanto de sorte. Devolve a nota (‰) e se passou.</summary>
    internal static (int Mark, bool Passed) Ask(WorldState world, TickContext ctx, PowerStudyRules rules, StudyJourney journey, Npc npc, Npc folk)
    {
        var page = StudyPeople.Edit(world, npc.Id);
        page.AskedTick = Math.Max(1, ctx.CurrentTick);
        int mark = (int)Math.Clamp(npc.Personality.Openness * 4.0 + npc.Personality.EmotionalStability * 3.0 + ctx.OneShot($"study-entry-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble() * 300, 0, 1000);
        bool passed = mark >= journey.PassPm;
        PsycheMechanic.Feel(world, npc, ctx.CurrentTick, passed ? new LifeEventImpact(50, Joy: 0.5) : new LifeEventImpact(25, Shame: 0.2, Grief: 0.1));
        if (!passed) return (mark, false);
        ExtraordinaryStateSystem.Acquire(world, ctx, npc, rules.Folk.Power, $"awakened:{folk.Id.Value}", null, seen: false);
        world.PowerStudy!.Secrets.RemoveAll(s => s.Witness == npc.Id.Value); // agora o segredo também é dele
        var society = rules.Society!;
        StudyFamilies.Settle(world, ctx, rules, society, npc);
        StudySchools.Enroll(world, ctx, rules, society, npc, opening: false);
        if (page.School is null) page.Master = folk.Id.Value;
        StudySocietyLife.Tell(world, ctx, $"{npc.Name} acordou {NameOf(world, rules)}{(page.School is null ? $" e vai aprender com {folk.Name}" : "")}.", npc);
        return (mark, true);
    }

    private static string NameOf(WorldState world, PowerStudyRules rules) => Realtime.PowerEffects.Find(world, rules.Folk.Power)?.Name ?? "o dom";

    /// <summary>À meia-noite: o curioso que sabe do segredo junta coragem e procura quem mais confia nele; e o aprendiz tardio combina a hora com o mestre.</summary>
    internal static void Daily(WorldState world, TickContext ctx, PowerStudyRules rules, StudyJourney journey, List<Npc> folk)
    {
        foreach (long id in world.PowerStudy!.Secrets.Select(s => s.Witness).Distinct().Order().ToList())
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true, ControllerId: null } npc) continue;
            int wish = StudySocietyLife.Trait(npc, journey.Trait);
            if (wish < CuriousFrom || ctx.OneShot($"study-ask-{id}-{ctx.CurrentTick}").NextDouble() * 1000 >= CuriousPm * wish / 100.0) continue;
            if (folk.Where(f => f.City == npc.City && Suspects(world, npc, f) && f.AgeYears(world.CurrentDate) >= 18).OrderByDescending(f => Trust(world, f, npc)).ThenBy(f => f.Id.Value).FirstOrDefault() is { } friend
                && Refusal(world, rules, journey, npc, friend) is null) Ask(world, ctx, rules, journey, npc, friend);
        }
        long day = StudySocietyLife.Day(world, ctx);
        foreach (var npc in folk)
        {
            if (StudyPeople.Of(world, npc.Id) is not { Master: > 0 } page || (day + npc.Id.Value) % 2 != 0) continue;
            if (Master(world, page) is not { } master) { StudyPeople.Edit(world, npc.Id).Master = 0; continue; }
            if (Meeting(world, master) is not { } at || Customs.Called(world, master, day) || Customs.Called(world, npc, day)) continue;
            long from = day * world.Calendar.HoursPerDay + journey.MasterHour;
            var call = new Invitation(CustomKind.Lesson, at.X, at.Y, from - 1, from + 1, 0, master.Id.Value);
            if (npc.ControllerId is null) Customs.Accept(world, npc, call);
            if (master.ControllerId is null) Customs.Accept(world, master, call);
        }
    }

    internal static Npc? Master(WorldState world, StudyPerson page) => world.FindNpc(new NpcId(page.Master)) is { IsAlive: true, IsAway: false } master ? master : null;

    /// <summary>Onde o mestre recebe: em casa.</summary>
    internal static LivingWorld.Domain.Geography.CellCoord? Meeting(WorldState world, Npc master) => master.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home ? home.Location : null;

    /// <summary>A hora do mestre: os dois juntos, o aprendiz treina o que menos sabe do que o mestre sabe.</summary>
    internal static void Teach(WorldState world, TickContext ctx, PowerStudyRules rules, StudyJourney journey, List<Npc> folk, long hour)
    {
        if (hour != journey.MasterHour + 1) return;
        foreach (var npc in folk)
        {
            if (StudyPeople.Of(world, npc.Id) is not { Master: > 0 } known || Master(world, known) is not { } master || Meeting(world, master) is not { } at
                || !StudyLessons.There(world, npc, at) || !StudyLessons.There(world, master, at)) continue;
            int age = npc.AgeYears(world.CurrentDate);
            string? what = rules.Spells.Where(s => s.FromAgeYears <= age && !StudyCouncils.Forbidden(rules.Society, s.Power) && StudyPeople.Has(world, master.Id, s.Power)).Select(s => s.Power)
                .Concat(rules.Brews.Where(b => b.FromAgeYears <= age && StudyPeople.Skill(world, master.Id, b.Id) > 0).Select(b => b.Id)).OrderBy(t => known.Skill.GetValueOrDefault(t)).FirstOrDefault();
            if (what is null) continue;
            if (rules.Spell(what) is not null && !StudyPeople.Has(world, npc.Id, what)) ExtraordinaryStateSystem.Acquire(world, ctx, npc, what, $"master:{master.Id.Value}", null, seen: false);
            var page = StudyPeople.Edit(world, npc.Id);
            StudyPeople.Train(page, what, journey.MasterPerHour * (0.5 + StudyPeople.Skill(world, master.Id, what) / 2000.0));
            page.LessonHours++;
            PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(6, Joy: 0.05));
        }
    }

    // --- professor ---

    /// <summary>As turmas que esta pessoa daria nesta escola, e quanto sabe delas (‰).</summary>
    private static int Mastery(WorldState world, PowerStudyRules rules, StudySchool school, Npc npc)
    {
        var all = rules.Classes.Where(c => school.Classes.Contains(c.Id, StringComparer.Ordinal)).SelectMany(c => c.Teaches).Distinct(StringComparer.Ordinal).ToList();
        return all.Count == 0 ? 0 : (int)all.Average(t => StudyPeople.Skill(world, npc.Id, t));
    }

    /// <summary>Por que não lhe dão a vaga de professor; nulo se dão.</summary>
    internal static string? TeachRefusal(WorldState world, PowerStudyRules rules, StudyJourney journey, Npc npc)
    {
        if (StudyPeople.Of(world, npc.Id) is not { } page || rules.Society!.School(page.School) is not { Ruined: false } school) return "você não é de escola nenhuma";
        if (page.Teaches is not null) return "você já ensina";
        if (npc.AgeYears(world.CurrentDate) < journey.TeachFromAgeYears) return $"só com {journey.TeachFromAgeYears} anos";
        if (page.Passed < journey.TeachPassed && page.LessonHours > 0) return $"faltam provas vencidas ({page.Passed} de {journey.TeachPassed})";
        return Mastery(world, rules, school, npc) is var knows && knows < journey.TeachSkillPm ? $"você sabe {knows / 10}% do que {school.Name} ensina; precisa de {journey.TeachSkillPm / 10}%" : null;
    }

    internal static string Engage(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc)
    {
        var page = StudyPeople.Edit(world, npc.Id);
        (page.Teaches, page.Missed) = (page.School, 0);
        string name = rules.Society!.School(page.School)!.Name;
        StudySocietyLife.Tell(world, ctx, $"{name} tem professor novo: {npc.Name}.", npc);
        PsycheMechanic.Feel(world, npc, ctx.CurrentTick, new LifeEventImpact(40, Joy: 0.4));
        return name;
    }

    /// <summary>Quem tem a vaga deu a aula de hoje, ou faltou: de tantas faltas seguidas, a vaga vai a outro.</summary>
    internal static void Attended(WorldState world, TickContext ctx, StudyJourney journey, Npc teacher, bool came)
    {
        if (StudyPeople.Of(world, teacher.Id) is not { Teaches: { } school }) return;
        var page = StudyPeople.Edit(world, teacher.Id);
        page.Missed = came ? 0 : page.Missed + 1;
        if (page.Missed < journey.MaxMisses) return;
        (page.Teaches, page.Missed) = (null, 0);
        string name = StudySocietyLife.Rules(world)!.School(school)?.Name ?? "a escola";
        StudySocietyLife.Notify(world, teacher, $"Você faltou a {journey.MaxMisses} aulas seguidas, e {name} deu a sua vaga a outra pessoa.");
        StudySocietyLife.Tell(world, ctx, $"{teacher.Name} perdeu a vaga de professor em {name}.", teacher);
    }

    /// <summary>Perto de quem está, para o pedido.</summary>
    internal static bool Beside(WorldState world, Npc npc, Npc folk) => StudySecrets.Near(Players.PlayerGround.PoseOf(world, npc), Players.PlayerGround.PoseOf(world, folk), NearCells);
}
