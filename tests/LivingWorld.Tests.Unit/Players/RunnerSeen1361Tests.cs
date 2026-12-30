using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: quem vê passar reage pelo que percebeu e por quem é, e o primeiro espanto vira assunto.</summary>
public class RunnerSeen1361Tests
{
    private static PowerArena Arena()
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor", rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld },
            history: LivingWorld.Domain.History.HistoryRules.Default);
        var open = Clearing(a, 48, 16);
        var start = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(start, 400);
        Place(a.World, a.Other, new CellCoord(1, 1));
        Place(a.World, a.Hero, start);
        a.Hero.SetHealth(100);
        a.Fast(Fine);
        return a;
    }

    private static List<CellCoord> Way(CellCoord start, int cells = 45) => Enumerable.Range(0, cells).Select(i => new CellCoord(start.X + i, start.Y)).ToList();

    private static void Is(Npc npc, int openness = 50, int fears = 50, int steady = 50) =>
        npc.ImprintPersonality(npc.Personality with { Openness = openness, RiskAversion = fears, EmotionalStability = steady });

    private static LifeEventKind Saw => LifeEventKind.SawPower;

    [Fact]
    public void The_same_passage_scares_one_and_delights_another()
    {
        foreach (var (openness, fears, steady, apart, expected) in new[] { (95, 5, 90, 12, NoticeKind.Awe), (5, 95, 20, 12, NoticeKind.Fear), (50, 50, 10, 1, NoticeKind.Startle) })
        {
            var a = Arena();
            var start = a.Hero.CurrentLocation;
            Is(a.Other, openness, fears, steady);
            Place(a.World, a.Other, new CellCoord(start.X + 22, start.Y + apart));
            HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
            Assert.Equal(expected, a.World.NoticeOf(a.Other)?.Kind);
            Assert.Equal(expected == NoticeKind.Startle, a.World.NoticeOf(a.Other)!.Gust); // só de perto o vento leva o chapéu
            var felt = PsycheMechanic.AffectOf(a.World, a.Other, a.Ctx.CurrentTick);
            Assert.True(expected == NoticeKind.Awe ? felt.Joy > felt.Fear : felt.Fear > felt.Joy, $"{expected}: {felt}");
        }
    }

    [Fact]
    public void Far_from_the_ends_only_a_streak_is_seen_and_where_it_stops_the_face_is()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        Place(a.World, a.Other, new CellCoord(start.X + 22, start.Y + 4)); // a menos de 8 m de onde ele vai parar
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
        Assert.Equal(Knowledge.Nobody, Assert.Single(a.Other.Psyche!.Memories, m => m.Kind == Saw).Other); // ninguém, e não a pessoa de número 0

        Place(a.World, a.Hero, new CellCoord(start.X + 24, start.Y));
        HighSpeed.Stop(a.World, a.Ctx, a.Hero, 1, 0, 55);
        Assert.Contains(a.Other.Psyche!.Memories, m => m.Kind == Saw && m.Other == a.Hero.Id.Value);
    }

    [Fact]
    public void The_first_wonder_becomes_talk_and_the_name_heard_becomes_a_suspicion()
    {
        var a = Arena();
        Assert.True(Gossip.On(a.World, out _));
        var start = a.Hero.CurrentLocation;
        Place(a.World, a.Other, new CellCoord(start.X + 3, start.Y + 3)); // viu a arrancada: sabe quem é
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
        Assert.Equal(a.Hero.Id.Value, Gossip.NameIn(a.Other, WorldEventKind.RunnerSeen));
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.RunnerSeen);

        var third = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id);
        Place(a.World, a.Other, new CellCoord(1, 1));
        for (int i = 0; i < 400 && !Gossip.HeardOf(third, WorldEventKind.RunnerSeen); i++) Gossip.Converse(a.World, a.Other, third, a.Ctx.CurrentTick + i, a.Ctx);
        long named = Gossip.NameIn(third, WorldEventKind.RunnerSeen);
        Assert.True(named >= 0);
        Place(a.World, third, new CellCoord(start.X + 22, start.Y + 6));
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
        Assert.Contains(third.Psyche!.Memories, m => m.Kind == Saw && m.Other == (named == third.Id.Value ? Knowledge.Nobody : named)); // desconfia de quem lhe disseram, certo ou não
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.StreakSeen && e.Payload.StartsWith($"{third.Id.Value}|-1|", StringComparison.Ordinal)); // o registro não afirma o que ele só suspeita
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.RunnerSeen); // já não é novidade
    }

    [Fact]
    public void Who_sees_it_every_day_barely_looks()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        Is(a.Other, openness: 40, fears: 60);
        Place(a.World, a.Other, new CellCoord(start.X + 22, start.Y + 12));
        for (int day = 0; day < 6; day++)
        {
            HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
            PsycheMechanic.Remember(a.World, a.Other, Saw, Knowledge.Nobody, a.Ctx.CurrentTick - 1, 60);
        }
        Assert.Equal(NoticeKind.Look, a.World.NoticeOf(a.Other)?.Kind);
    }

    /// <summary>O corpo de quem joga se espanta, e não abre a boca sem ordem; o de um NPC comenta com quem está ao lado.</summary>
    [Fact]
    public void The_body_of_a_player_does_not_talk_by_itself()
    {
        foreach (bool played in (bool[])[false, true])
        {
            var a = Arena();
            var start = a.Hero.CurrentLocation;
            var third = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18);
            Is(a.Other, 95, 5, 90);
            Place(a.World, a.Other, new CellCoord(start.X + 22, start.Y + 12));
            Place(a.World, third, new CellCoord(start.X + 23, start.Y + 12));
            if (played) Assert.True(a.Service.Incarnate(a.World, a.Other.Id, "bia", PossessionMode.Full).IsSuccess);
            HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
            Assert.Equal(!played, a.World.NoticeOf(a.Other)!.Talks);
        }
    }

    /// <summary>A pessoa de número 0 existe: um rastro sem dono não é ela, e quem a vê de perto sabe que é ela.</summary>
    [Fact]
    public void The_runner_of_number_zero_is_known_only_when_seen()
    {
        var a = Arena();
        var zero = a.World.FindNpc(new LivingWorld.Domain.Shared.NpcId(0));
        Assert.NotNull(zero);
        var start = a.Hero.CurrentLocation;
        var other = a.World.Npcs.First(n => n.IsAlive && n.Id != zero.Id && n.Id != a.Hero.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        if (zero.Id != a.Hero.Id) Place(a.World, a.Hero, new CellCoord(1, 1));
        Place(a.World, zero, start);
        Place(a.World, other, new CellCoord(start.X + 22, start.Y + 4));
        HighSpeed.Passed(a.World, a.Ctx, zero, Way(start), 55);
        Assert.DoesNotContain(other.Psyche!.Memories, m => m.Kind == Saw && m.Other == 0);
        Place(a.World, zero, new CellCoord(start.X + 24, start.Y));
        HighSpeed.Stop(a.World, a.Ctx, zero, 1, 0, 55);
        Assert.Contains(other.Psyche!.Memories, m => m.Kind == Saw && m.Other == 0);
    }

    [Fact]
    public void Who_sleeps_sees_nothing()
    {
        var a = Arena();
        var start = a.Hero.CurrentLocation;
        Place(a.World, a.Other, new CellCoord(start.X + 22, start.Y + 2));
        a.Other.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
        HighSpeed.Passed(a.World, a.Ctx, a.Hero, Way(start), 55);
        Assert.Null(a.World.NoticeOf(a.Other));
        Assert.DoesNotContain(a.Other.Psyche?.Memories ?? [], m => m.Kind == Saw);
    }
}
