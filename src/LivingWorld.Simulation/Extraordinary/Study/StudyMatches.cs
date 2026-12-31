using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o jogo no ar entre duas casas da mesma escola. Usa o chamado das aulas: joga quem foi, com a peça de montar dele, e quem mais treinou voa melhor.</summary>
internal static class StudyMatches
{
    private const string Prefix = "match:";

    /// <summary>À meia-noite do dia de jogo: escolhe as duas casas da vez e chama quem tem a peça.</summary>
    internal static void Call(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society, List<Npc> folk, HashSet<long> busy)
    {
        long day = StudySocietyLife.Day(world, ctx);
        if (society.Match is not { } match || !match.Days.Contains(world.Calendar.WeekdayOf(day))) return;
        foreach (var school in society.Schools)
        {
            if (school.Houses.Count < 2) continue;
            var fit = school.Houses.Where(h => TeamOf(h).Count > 0).ToList();
            if (fit.Count < 2) continue; // hoje só uma casa tem quem jogue
            var pairs = fit.SelectMany((a, i) => fit.Skip(i + 1).Select(b => (A: a, B: b))).ToList();
            var (home, away) = pairs[(int)(day / Math.Max(1, world.Calendar.DaysPerWeek) % pairs.Count)]; // cada semana, um par
            var teams = new[] { TeamOf(home), TeamOf(away) };
            List<Npc> TeamOf(StudyHouse h) => folk.FindAll(n => !busy.Contains(n.Id.Value) && Plays(world, match, h, n) && (n.ControllerId is not null || !Customs.Called(world, n, day)))
                .OrderByDescending(n => n.ControllerId is not null).ThenByDescending(n => StudyPeople.Skill(world, n.Id, match.Kit)).ThenBy(n => n.Id.Value).Take(match.Team).ToList();
            if (StudyLessons.PlaceOf(world, school.Place, teams[0][0]) is not { } place) continue;
            string id = Prefix + school.Id;
            var roster = world.PowerStudy!.Rosters.Find(r => r.Class == id);
            if (roster is null) world.PowerStudy.Rosters.Add(roster = new StudyRoster { Class = id });
            (roster.City, roster.Teacher, roster.Students, roster.Day) = ($"{home.Id}:{away.Id}", teams[0][0].Id.Value, [.. teams.SelectMany(t => t).Select(n => n.Id.Value)], day);
            roster.Came = null;
            world.TouchPowerStudy();
            long from = day * world.Calendar.HoursPerDay + match.Hour;
            foreach (var npc in teams.SelectMany(t => t))
            {
                busy.Add(npc.Id.Value);
                if (npc.ControllerId is null) Customs.Accept(world, npc, new Invitation(CustomKind.Lesson, place.X, place.Y, Math.Max(ctx.CurrentTick, from - 1), from + match.Hours, 0, npc.Id.Value));
                else StudySocietyLife.Notify(world, npc, $"Hoje tem {match.Name}, às {match.Hour} h, em {school.Name}: {home.Name} contra {away.Name}. Leve {match.Kit}.");
            }
        }
    }

    private static bool Plays(WorldState world, StudyMatch match, StudyHouse house, Npc npc) =>
        StudyPeople.Of(world, npc.Id)?.House == house.Id && npc.AgeYears(world.CurrentDate) is var age && age >= match.FromAgeYears && age <= match.ToAgeYears && !world.IsHeld(npc.Id) && PowerArtifacts.Bears(world, npc.Id, match.Kit);

    /// <summary>De hora em hora vê quem está em campo; no fim, soma o que cada lado que jogou fez. Quem joga treina o voo, pode cair, e a casa de quem ganha festeja.</summary>
    internal static void Play(WorldState world, TickContext ctx, PowerStudyRules rules, StudySociety society)
    {
        if (society.Match is not { } match) return;
        int hpd = world.Calendar.HoursPerDay;
        long day = (ctx.CurrentTick - 1) / hpd, hour = ctx.CurrentTick - day * hpd;
        if (hour <= match.Hour || hour > match.Hour + match.Hours) return;
        foreach (var school in society.Schools)
        {
            if (world.PowerStudy!.Rosters.Find(r => r.Class == Prefix + school.Id) is not { } roster || roster.Day != day || roster.HeldDay == day) continue;
            var there = roster.Students.Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>()
                .Where(n => n.IsAlive && StudyLessons.PlaceOf(world, school.Place, n) is { } place && StudyLessons.There(world, n, place) && PowerArtifacts.Bears(world, n.Id, match.Kit)).ToList();
            if (there.Count > 0)
            {
                roster.Came = [.. (roster.Came ?? []).Union(there.Select(n => n.Id.Value))];
                world.TouchPowerStudy();
            }
            if (hour < match.Hour + match.Hours) { Rise(world, ctx, match, there); continue; }
            there = roster.Came is null ? [] : [.. roster.Came.Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().Where(n => n.IsAlive)];
            foreach (var npc in there) if (npc.ControllerId is null) PowerMobility.Land(world, ctx, npc);
            var sides = roster.City.Split(':');
            if (sides.Any(s => there.All(n => StudyPeople.Of(world, n.Id)!.House != s))) continue; // faltou um dos lados
            roster.HeldDay = day;
            world.TouchPowerStudy();
            var goals = sides.ToDictionary(s => s, _ => 0);
            foreach (var npc in there)
            {
                var page = StudyPeople.Edit(world, npc.Id);
                var luck = ctx.OneShot($"study-match-{npc.Id.Value}-{day}");
                goals[page.House!] += (int)((200 + page.Skill.GetValueOrDefault(match.Kit) + npc.Personality.RiskAversion switch { < 40 => 100, _ => 0 }) * luck.NextDouble() / 100);
                StudyPeople.Train(page, match.Kit, 40);
                if (luck.NextDouble() * 1000 >= match.FallPm * (1.2 - page.Skill.GetValueOrDefault(match.Kit) / 1000.0)) continue;
                npc.SetHealth(Math.Max(1, npc.Health - 8 - (int)(luck.NextDouble() * 12)));
                StudySocietyLife.Notify(world, npc, "Você caiu no meio do jogo e se machucou.");
            }
            string first = sides[0], second = sides[1];
            string? winner = goals[first] == goals[second] ? null : goals[first] > goals[second] ? first : second;
            foreach (var npc in there)
                PsycheMechanic.Feel(world, npc, ctx.CurrentTick, StudyPeople.Of(world, npc.Id)!.House == winner ? new LifeEventImpact(30, Joy: 0.45) : winner is null ? new LifeEventImpact(20, Joy: 0.1) : new LifeEventImpact(20, Grief: 0.15));
            if (winner is not null) StudySchools.Score(world, StudyPeople.Of(world, there.First(n => StudyPeople.Of(world, n.Id)!.House == winner).Id)!, match.WinPoints);
            ctx.LogEvent(WorldEventKind.PowerMatchPlayed, $"{school.Id}|{first}|{goals[first]}|{second}|{goals[second]}", StudySystem.SystemName);
            string Name(string id) => school.Houses.First(h => h.Id == id).Name;
            string score = $"{match.Name}: {Name(first)} {goals[first]} x {goals[second]} {Name(second)}.";
            StudySocietyLife.Tell(world, ctx, score);
            foreach (var npc in there) StudySocietyLife.Notify(world, npc, score);
        }
    }

    /// <summary>O jogo começou: quem ninguém conduz sobe com a peça, à vista de quem está lá.</summary>
    private static void Rise(WorldState world, TickContext ctx, StudyMatch match, List<Npc> players)
    {
        if (world.Extraordinary.Origins?.Artifacts.FirstOrDefault(a => a.Id == match.Kit)?.Powers.FirstOrDefault() is not { } flight) return;
        foreach (var npc in players)
            if (npc.ControllerId is null && PowerMobility.AirOf(world, npc) is null && PowerCommands.UseRefusal(world, ctx, npc, flight) is null) PowerCommands.Use(world, ctx, npc, flight, null, null);
    }
}
