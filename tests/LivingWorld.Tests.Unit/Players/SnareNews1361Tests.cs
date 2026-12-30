using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;
using LivingWorld.Tests.Unit.Objects;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerClimbTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1361: quem caiu numa armadilha sem saber de quem era, e só depois ouve contar quem a armou, guarda mágoa, denuncia e se vinga pelas regras de sempre; o corpo do jogador só fica sabendo.</summary>
public class SnareNews1361Tests
{
    /// <summary>O herói corre e cai na corda do outro, que está longe; só a testemunha viu armarem.</summary>
    private static (PowerArena A, Npc Witness) Fallen(bool player)
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:60\"", mode: "Passive"), "corredor", player: player,
            rules: r => r with { Impact = new BodyImpactRules(), Fast = FastBodyRules.NewWorld }, history: HistoryRules.Default,
            objects: ObjectCatalogTests.SampleCatalog() with { Careers = new CareerCatalog(new CareerRules(WeekDays: 7), [], []) });
        var open = Clearing(a, 48, 16);
        var at = new CellCoord(open.X + 1, open.Y + 2);
        a.ClearOutdoors(at, 400);
        PlayerControlTests.Place(a.World, a.Hero, at);
        PlayerControlTests.Place(a.World, a.Other, new CellCoord(1, 1));
        var witness = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        a.Ctx.LogEvent(WorldEventKind.SnareSet, $"{a.Other.Id.Value}|{at.X + 5}|{at.Y}|rope", ImpactSystem.SystemName);
        long? news = Gossip.LearnSight(a.World, WorldEventKind.SnareSet, [(witness, a.Other.Id.Value)]);
        a.World.SetSnares([new Snare(at.X + 5, at.Y, a.Other.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 48) { News = news }]);
        a.Fast(Fine);
        Assert.True(HighSpeed.Trips(a.World, a.Ctx, a.Hero, at.X * 1000 + 500, at.Y * 1000 + 500, (at.X + 12) * 1000 + 500, at.Y * 1000 + 500, 24));
        Impacts.Land(a.World, a.Ctx, a.Hero, a.Hero.Combat!.Thrown!.StartMs);
        Assert.True(a.Hero.IsAlive);
        return (a, witness);
    }

    private static HeardFact Told(Npc witness, long named) => witness.Psyche!.Heard!.Single(h => h.What == WorldEventKind.SnareSet) with { Who = named, Hops = 1, From = witness.Id.Value };

    private static CrimeCase? Case(PowerArena a) => a.World.Crime!.Cases.Find(c => c.Victim == a.Hero.Id.Value && c.Kind == CrimeKind.Assault);

    [Fact]
    public void Who_is_told_later_resents_whoever_he_was_told_about()
    {
        foreach (bool wrong in (bool[])[false, true])
        {
            var (a, witness) = Fallen(player: false);
            Assert.Null(a.World.Crime!.GrudgeOf(a.Hero.Id.Value, a.Other.Id.Value));
            Assert.Null(Case(a));
            Assert.Equal((a.Hero.Id.Value, a.Other.Id.Value), a.World.Snares!.Sprung!.Select(s => (s.Victim, s.By)).Single());

            var blamed = wrong ? a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Id != witness.Id) : a.Other;
            SnareNews.Heard(a.World, a.Ctx, a.Hero, Told(witness, blamed.Id.Value));
            Assert.Equal("agressao", a.World.Crime.GrudgeOf(a.Hero.Id.Value, blamed.Id.Value)?.Motive);
            Assert.Contains(a.Hero.Psyche!.Memories, m => m.Kind == LifeEventKind.Violence && m.Other == blamed.Id.Value);
            var opened = Case(a)!;
            Assert.Equal((a.Other.Id.Value, blamed.Id.Value), (opened.Offender, opened.Accused)); // o mundo sabe quem foi; o caso acusa quem ele acredita
            Assert.Contains(opened.Knowers, k => k.Npc == a.Hero.Id.Value && k.Accused == blamed.Id.Value);
            Assert.Null(a.World.Snares); // a queda já tem culpado
            if (wrong) Assert.Null(a.World.Crime.GrudgeOf(a.Hero.Id.Value, a.Other.Id.Value));
        }
    }

    [Fact]
    public void The_news_travels_by_ordinary_talk()
    {
        var (a, witness) = Fallen(player: false);
        long now = a.World.CurrentDate.TotalHours;
        for (int i = 0; i < 500 && a.World.Snares is not null; i++) Gossip.Converse(a.World, witness, a.Hero, now + i % 24, a.Ctx);
        long named = Gossip.NameIn(a.Hero, WorldEventKind.SnareSet);
        Assert.True(named >= 0);
        Assert.Null(a.World.Snares);
        Assert.NotNull(a.World.Crime!.GrudgeOf(a.Hero.Id.Value, named));
    }

    [Fact]
    public void The_body_of_a_player_is_only_told()
    {
        var (a, witness) = Fallen(player: true);
        SnareNews.Heard(a.World, a.Ctx, a.Hero, Told(witness, a.Other.Id.Value));
        Assert.Contains(a.World.Careers!.Notices, n => n.Npc == a.Hero.Id.Value && n.Kind == SnareNews.NoticeKind && n.Text.Contains(a.Other.GivenName));
        Assert.Null(a.World.Crime!.GrudgeOf(a.Hero.Id.Value, a.Other.Id.Value));
        Assert.Null(Case(a));
        Assert.DoesNotContain(a.Hero.Psyche?.Memories ?? [], m => m.Kind == LifeEventKind.Violence);
    }

    [Fact]
    public void The_family_of_who_died_of_it_learns_too()
    {
        var (a, witness) = Fallen(player: false);
        var kin = Violence.KinOf(a.World, a.Hero).FirstOrDefault(k => k.Id != witness.Id && k.Id != a.Other.Id);
        if (kin is null)
        {
            kin = a.World.Npcs.First(n => n.IsAlive && n.Spouse is null && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.Id != witness.Id && n.AgeYears(a.World.CurrentDate) >= 18);
            a.Hero.Marry(kin.Id);
        }
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(a.World, a.Ctx, a.Hero, WorldEventKind.Death, "queda");
        SnareNews.Heard(a.World, a.Ctx, kin, Told(witness, a.Other.Id.Value));
        Assert.Contains(a.World.Crime!.Cases, c => c.Kind == CrimeKind.Homicide && c.Victim == a.Hero.Id.Value && c.Knowers.Exists(k => k.Npc == kin.Id.Value));
    }

    [Fact]
    public void Who_knew_at_once_answers_the_same_and_the_unknown_survives_a_save()
    {
        var (a, _) = Fallen(player: false);
        var saved = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.World.Snares!.Sprung, saved.Snares!.Sprung);
        Assert.Equal(WorldSnapshot.CanonicalHash(a.World), WorldSnapshot.CanonicalHash(saved));
        SnareNews.Forget(a.World, a.World.CurrentDate.TotalHours + 24L * 2000);
        Assert.Null(a.World.Snares);

        a.Fast(20_000);
        var at = a.Hero.CurrentLocation;
        a.Hero.SetHealth(100);
        a.World.SetSnares([new Snare(at.X, at.Y, a.Other.Id.Value, a.Hero.Id.Value, a.World.CurrentDate.TotalHours + 48, 0.2) { Seen = true }]);
        HighSpeed.Slip(a.World, a.Ctx, a.Hero, 1000, 0, 24);
        var fall = a.Hero.Combat!.Thrown!;
        Assert.Equal((a.Other.Id.Value, false), (fall.By, fall.Unseen));
        Impacts.Land(a.World, a.Ctx, a.Hero, fall.StartMs);
        Assert.Null(a.World.Snares!.Sprung);
        Assert.NotNull(a.World.Crime!.GrudgeOf(a.Hero.Id.Value, a.Other.Id.Value));
    }
}
