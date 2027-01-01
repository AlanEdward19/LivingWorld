using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: a plataforma escondida e o trem da escola: quem joga embarca e viaja com ele; os alunos o tomam sozinhos para a aula; quem não tem magia não acha a plataforma.</summary>
public partial class PowerStudyTests
{
    [Fact]
    public void The_train_keeps_its_timetable_by_the_clock_alone()
    {
        var line = PackFixtures.World(Period(), Pack()).World.Extraordinary.Study!.Society!.Line!;
        long cycle = line.EveryMinutes * 60_000L, ride = line.RideSeconds * 1000L;
        Assert.Equal(cycle / 2 - ride, StudyTrains.WaitMs(line, 0, toSchool: true));
        Assert.Equal(cycle - ride, StudyTrains.WaitMs(line, 0, toSchool: false));
        Assert.Equal(0, StudyTrains.WaitMs(line, cycle * 7 + cycle / 2 - ride, toSchool: true)); // sai nesta hora
        Assert.InRange(StudyTrains.WaitMs(line, 123_456_789, toSchool: true), 0, cycle - 1);
    }

    [Fact]
    public void The_player_boards_rides_along_the_rails_and_gets_off_at_the_school()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        w.UsePlayers(w.Players with { BodyPace = false });
        clock.Run(w, 1);
        clock.Run(w, 1, 1000); // daqui em diante, segundo a segundo
        var (hero, line) = (w.FindNpc(new(0))!, w.Extraordinary.Study!.Society!.Line!);
        hero.Incarnate("jogo");
        var ctx = new TickContext(w, w.Rng, w.Scheduler, new AllEvents());
        Assert.DoesNotContain(LifeRequests.ForSelf(w, hero), u => u.Id == "study-ride");
        Place(w, hero, line.From);
        Assert.Contains(LifeRequests.ForSelf(w, hero), u => u.Id == "study-ride" && u.Name.Contains(line.Name));
        StudyPeople.Edit(w, hero.Id).Purse = 100;
        Assert.True(StudyWheel.Do(w, ctx, hero, null, "study-ride", "").IsSuccess);
        Assert.Equal(100, StudyPeople.Of(w, hero.Id)!.Purse); // só paga ao subir

        var seen = new List<int>();
        for (int s = 0; s < line.EveryMinutes * 60 + line.RideSeconds + 2 && hero.CurrentLocation != line.To; s++)
        {
            clock.Run(w, 1, 1000);
            if (seen.Count == 0 || seen[^1] != hero.CurrentLocation.X) seen.Add(hero.CurrentLocation.X);
        }

        Assert.Equal(line.To, hero.CurrentLocation);
        Assert.Equal(100 - line.Price, StudyPeople.Of(w, hero.Id)!.Purse);
        Assert.True(seen.Count >= 8, $"andou pelo trilho: {string.Join(' ', seen)}");
    }

    [Fact]
    public void Who_walks_away_from_the_edge_misses_the_train_and_keeps_the_money()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        w.UsePlayers(w.Players with { BodyPace = false });
        clock.Run(w, 1);
        clock.Run(w, 1, 1000); // daqui em diante, segundo a segundo
        var (hero, line) = (w.FindNpc(new(0))!, w.Extraordinary.Study!.Society!.Line!);
        hero.Incarnate("jogo");
        var home = hero.CurrentLocation;
        Place(w, hero, line.From);
        StudyPeople.Edit(w, hero.Id).Purse = 100;
        Assert.Null(StudyTrains.Board(w, new TickContext(w, w.Rng, w.Scheduler, new AllEvents()), StudyPeople.Rules(w)!, hero));
        Place(w, hero, home);
        clock.Run(w, line.EveryMinutes * 60 + 30, 1000);
        Assert.Equal((home, 100), (hero.CurrentLocation, StudyPeople.Of(w, hero.Id)!.Purse));
    }

    [Fact]
    public void A_jump_in_time_never_carries_for_free_nor_who_left_and_one_seat_is_paid_once()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        w.UsePlayers(w.Players with { BodyPace = false });
        clock.Run(w, 1);
        clock.Run(w, 1, 1000);
        var (hero, line) = (w.FindNpc(new(0))!, w.Extraordinary.Study!.Society!.Line!);
        hero.Incarnate("jogo");
        var home = hero.CurrentLocation;
        var ctx = new TickContext(w, w.Rng, w.Scheduler, new AllEvents());
        string? Board() => StudyTrains.Board(w, ctx, StudyPeople.Rules(w)!, hero);
        void Jump() => clock.Run(w, 1, line.EveryMinutes * 60_000);

        StudyPeople.Edit(w, hero.Id).Purse = 100;
        Place(w, hero, line.From);
        Assert.Null(Board());
        Place(w, hero, home);
        Jump();
        Assert.Equal((home, 100), (hero.CurrentLocation, StudyPeople.Of(w, hero.Id)!.Purse)); // foi embora: nem viaja nem paga

        Place(w, hero, line.From);
        Assert.Null(Board());
        Assert.NotNull(Board()); // um lugar só
        Assert.DoesNotContain(LifeRequests.ForSelf(w, hero), u => u.Id == "study-ride");
        Jump();
        Jump();
        Assert.Equal((line.To, 100 - line.Price), (hero.CurrentLocation, StudyPeople.Of(w, hero.Id)!.Purse));
    }

    [Fact]
    public void Pupils_are_sent_to_the_platform_and_learn_at_the_school()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        var line = w.Extraordinary.Study!.Society!.Line!;
        bool toPlatform = false, arrived = false;
        for (int h = 0; h < 72 && !(toPlatform && arrived); h++)
        {
            clock.Run(w, 1);
            foreach (var npc in w.Npcs.Where(n => n.IsAlive && n.Invitation is { Kind: CustomKind.Lesson }))
            {
                toPlatform |= new CellCoord(npc.Invitation!.X, npc.Invitation.Y) == line.From;
                arrived |= toPlatform && StudyPeople.Of(w, npc.Id) is { LessonHours: > 0 };
            }
        }

        Assert.True(toPlatform, "ninguém foi mandado à plataforma");
        Assert.True(arrived, "ninguém chegou à aula");
        Assert.All(w.Npcs.Where(n => n.IsAlive && !StudyPeople.Knows(w, StudyPeople.Rules(w)!, n)), n => Assert.True(StudySecrets.Hidden(w, n, line.From)));
    }

    [Fact]
    public void A_pupil_with_a_seat_waits_at_the_edge_until_the_train_leaves()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        w.UsePlayers(w.Players with { BodyPace = false });
        clock.Run(w, 1);
        clock.Run(w, 1, 1000);
        var (rules, ctx) = (StudyPeople.Rules(w)!, new TickContext(w, w.Rng, w.Scheduler, new AllEvents()));
        var line = rules.Society!.Line!;
        var pupil = w.FindNpc(new(w.PowerStudy!.Rosters.SelectMany(r => r.Students).First()))!;
        StudyPeople.Edit(w, pupil.Id).Purse = 100;
        Place(w, pupil, line.From);
        pupil.SetCurrentActionAtMs(ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        pupil.Invite(new Invitation(CustomKind.Lesson, line.From.X, line.From.Y, 0, long.MaxValue, 0));
        CellCoord Called() => new(pupil.Invitation!.X, pupil.Invitation.Y);

        Assert.True(StudyTrains.ToClass(w, ctx, rules, pupil, line.School));
        Assert.Equal(line.From, Called());
        clock.Run(w, 1, line.EveryMinutes * 60_000);
        Assert.NotEqual(line.From, Called());
        Assert.Equal(100 - line.Price, StudyPeople.Of(w, pupil.Id)!.Purse);
    }

    [Fact]
    public void A_training_piece_teaches_only_who_has_magic_and_only_up_to_its_limit()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        clock.Run(w, 1);
        var desk = w.Extraordinary.Study!.Desks!.First(d => d.Of == "spell");
        var folk = StudyPeople.All(w, StudyPeople.Rules(w)!).First(n => StudyPeople.Of(w, n.Id) is { Skill.Count: > 0 });
        var outsider = w.Npcs.First(n => n.IsAlive && !StudyPeople.Folk(w, StudyPeople.Rules(w)!, n));
        string spell = StudyPeople.Of(w, folk.Id)!.Skill.Keys.First(k => StudyPeople.Rules(w)!.Spell(k) is not null);
        var page = StudyPeople.Edit(w, folk.Id);
        foreach (var id in page.Skill.Keys.ToList()) page.Skill[id] = id == spell ? 10 : 900;
        StudyDesks.Train(w, folk, desk.Use, 3_600_000);
        Assert.InRange(page.Skill[spell], 10 + desk.PerHour, 11 + desk.PerHour);
        for (int i = 0; i < 200; i++) StudyDesks.Train(w, folk, desk.Use, 3_600_000);
        Assert.Equal(desk.UpTo, page.Skill[spell]);
        StudyDesks.Train(w, outsider, desk.Use, 3_600_000);
        Assert.Null(StudyPeople.Of(w, outsider.Id));
    }
}
