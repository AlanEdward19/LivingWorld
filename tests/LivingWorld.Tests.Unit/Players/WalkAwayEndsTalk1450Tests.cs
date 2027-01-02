using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1450: afastar-se encerra a conversa, no motor: os dois ficam livres, a mostra «Conversando» some, um passo de lado não conta, e quem foi deixado
/// falando sozinho reage. A mesma regra para quem sai, jogador ou morador.</summary>
public class WalkAwayEndsTalk1450Tests
{
    private const string Player = "p1";

    internal sealed record Scene(WorldState World, WorldClock Clock, PlayerService Players, Npc Marina, Npc Rafael)
    {
        public void Run(int seconds) => Clock.Run(World, seconds, 1000);

        public CellCoord At(Npc npc) => PlayerGround.PoseOf(World, npc);

        /// <summary>Na rua, a <paramref name="cells"/> células de onde Rafael está.</summary>
        public void Put(Npc npc, CellCoord cell)
        {
            if (npc.Interior is not null) npc.ExitBuilding();
            npc.MoveTo(cell, World.CurrentDate.TotalHours);
            npc.SetFine(null);
        }
    }

    internal static Scene Street()
    {
        var root = SandboxFixtures.CoupleOnly(SandboxFixtures.Parse());
        root["StartHour"] = 10;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, clock) = loaded.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        var players = new PlayerService(new BufferingWorldEventSink());
        Assert.True(players.SetTickDelta(world, Player, 1000).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        var scene = new Scene(world, clock, players, marina, rafael);
        marina.MarkPlayerCharacter(Player); // o personagem próprio espera o jogador onde está
        Assert.True(players.Incarnate(world, marina.Id, Player).IsSuccess);
        var start = OpenRow(world);
        scene.Put(marina, start);
        scene.Put(rafael, new CellCoord(start.X + 1, start.Y));
        rafael.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        rafael.SetBodyTask(null);
        return scene;
    }

    /// <summary>Uma célula de rua com duas livres de prédio à esquerda e doze à direita.</summary>
    private static CellCoord OpenRow(WorldState world)
    {
        for (int y = 2; y < world.Map.Height - 2; y++)
            for (int x = 2; x < world.Map.Width - 17; x++)
                if (Enumerable.Range(0, 15).All(i => PlayerGround.BuildingIdAt(world, new CellCoord(x + i, y)) is null)) return new CellCoord(x + 2, y);
        throw new InvalidOperationException("sem rua livre");
    }

    private static void Talk(Scene s)
    {
        var done = s.Players.Interact(s.World, Player, "person", s.Rafael.Id.Value, "talk");
        Assert.True(done.IsSuccess, done.Error);
        Assert.Equal(s.Rafael, Talks.PartnerOf(s.World, s.Marina));
        Assert.Equal(s.Marina, Talks.PartnerOf(s.World, s.Rafael));
    }

    /// <summary>Rafael fica onde está: o que se mede é a regra, não a agenda dele.</summary>
    private static void Hold(Scene s, CellCoord cell, int seconds)
    {
        for (int i = 0; i < seconds; i++)
        {
            s.Put(s.Rafael, cell);
            s.Run(1);
        }
    }

    [Fact]
    public void Walking_away_ends_the_talk_for_both_and_the_one_left_reacts()
    {
        var s = Street();
        Talk(s);
        var home = s.At(s.Rafael);
        s.Put(s.Marina, new CellCoord(home.X + 6, home.Y)); // 9 m
        Hold(s, home, 6);

        Assert.Null(Talks.PartnerOf(s.World, s.Marina));
        Assert.Null(Talks.PartnerOf(s.World, s.Rafael));
        Assert.Null(s.Rafael.Talk);
        var view = Talks.ViewOf(s.World, s.Marina);
        Assert.True(view is { Ended: true, Words: not null });
        Assert.Contains("Rafael", view!.Words);
    }

    /// <summary>Quem ia a algum lugar e aceita conversar para ali, em vez de sair andando no meio da fala; passada a paciência, segue o dia dele.</summary>
    [Fact]
    public void Who_accepts_to_talk_stops_to_talk()
    {
        var s = Street();
        Assert.False(s.Rafael.HasUrgentNeed(s.World.NeedsRules, s.World.CurrentDate.TotalHours));
        Talk(s);
        var there = s.At(s.Rafael);
        s.Run(120);
        Assert.Equal(there, s.At(s.Rafael));
        Assert.Equal(s.Rafael, Talks.PartnerOf(s.World, s.Marina));
        long start = s.Marina.Talk!.SinceMs;
        Assert.NotNull(Talks.StaysUntil(s.World, s.Rafael, start + 29 * 60_000));
        Assert.Null(Talks.StaysUntil(s.World, s.Rafael, start + 30 * 60_000));
    }

    [Fact]
    public void A_step_aside_does_not_end_it()
    {
        var s = Street();
        Talk(s);
        var home = s.At(s.Rafael);
        s.Put(s.Marina, new CellCoord(home.X - 2, home.Y)); // 3 m
        Hold(s, home, 10);
        Assert.Equal(s.Rafael, Talks.PartnerOf(s.World, s.Marina));
    }

    /// <summary>Um na soleira e o outro dentro, lado a lado: a porta que encosta não corta a conversa, mas não se começa uma através dela (#1504).</summary>
    [Fact]
    public void A_talk_through_the_door_goes_on()
    {
        var s = Street();
        Talk(s);
        var door = PlayerGround.DoorOf(s.World.FindBuilding(s.World.FindHousehold(s.Marina.Household!.Value)!.Dwelling!.Value)!)!.Value;
        s.Put(s.Marina, door.Doorstep);
        s.Put(s.Rafael, door.Door);
        Assert.NotEqual(PlayerGround.InsideBuilding(s.World, s.Marina), PlayerGround.InsideBuilding(s.World, s.Rafael));
        Hold(s, door.Door, 10);
        Assert.Equal(s.Rafael, Talks.PartnerOf(s.World, s.Marina));
        bool Offered() => PlayerInteractions.Offers(s.World, s.Marina).Any(o => o.Kind == "person" && o.Id == s.Rafael.Id.Value);
        Assert.True(Offered());
        Talks.Drop(s.World, s.Marina);
        Assert.False(Offered());
    }

    [Fact]
    public void Coming_back_in_time_keeps_it()
    {
        var s = Street();
        Talk(s);
        var home = s.At(s.Rafael);
        s.Put(s.Marina, new CellCoord(home.X + 5, home.Y));
        Hold(s, home, 2);
        s.Put(s.Marina, new CellCoord(home.X - 1, home.Y));
        Hold(s, home, 6);
        Assert.Equal(s.Rafael, Talks.PartnerOf(s.World, s.Marina));
        Assert.Null(s.Marina.Talk!.ApartMs);
    }

    [Fact]
    public void When_the_other_leaves_it_ends_without_blame()
    {
        var s = Street();
        Talk(s);
        var here = s.At(s.Rafael);
        Hold(s, new CellCoord(here.X + 6, here.Y), 6);
        Assert.Null(Talks.PartnerOf(s.World, s.Marina));
        Assert.Contains("teve de ir", Talks.ViewOf(s.World, s.Marina)!.Words);
    }

    [Fact]
    public void Saying_goodbye_ends_it_and_nobody_minds()
    {
        var s = Street();
        Talk(s);
        double before = s.World.FindRelationship(s.Rafael.Id, s.Marina.Id)!.Affection;
        Assert.True(s.Players.Interact(s.World, Player, "person", s.Rafael.Id.Value, Talks.GoodbyeVerb).IsSuccess);
        Assert.Null(Talks.PartnerOf(s.World, s.Marina));
        Assert.Null(Talks.ViewOf(s.World, s.Marina)!.Words);
        Assert.Equal(before, s.World.FindRelationship(s.Rafael.Id, s.Marina.Id)!.Affection);
        Assert.False(s.Players.Interact(s.World, Player, "person", s.Rafael.Id.Value, Talks.GoodbyeVerb).IsSuccess);
    }

    [Fact]
    public void A_faint_ends_it_at_once_and_so_does_reopening_the_game()
    {
        var s = Street();
        Talk(s);
        s.Rafael.SetBodyTask(new BodyTask(Fainting.FaintAction, s.World.CurrentDate.TotalMilliseconds, s.World.CurrentDate.TotalMilliseconds + 600_000));
        s.Run(2);
        Assert.Null(Talks.PartnerOf(s.World, s.Marina));

        var t = Street();
        Talk(t);
        Assert.True(t.Players.Incarnate(t.World, t.Marina.Id, Player).IsSuccess);
        Assert.Null(Talks.PartnerOf(t.World, t.Marina));
        Assert.Null(t.Rafael.Talk);
    }

    [Fact]
    public void Nobody_is_shown_talking_to_who_already_left()
    {
        var s = Street();
        long hours = s.World.CurrentDate.TotalHours;
        s.Rafael.SetCurrentAction(ActionType.Socialize, hours);
        s.Rafael.LastTalk = (s.Marina.Id, hours);
        Assert.Equal(ActionType.Socialize, Talks.ShownAction(s.World, s.Rafael));
        var home = s.At(s.Rafael);
        s.Put(s.Marina, new CellCoord(home.X + 8, home.Y));
        Assert.Equal(ActionType.Idle, Talks.ShownAction(s.World, s.Rafael));
    }

    [Fact]
    public void Walking_is_the_order_that_ends_a_gesture()
    {
        var s = Street();
        var begun = s.Players.Interact(s.World, Player, "person", s.Rafael.Id.Value, "social:chat");
        Assert.True(begun.IsSuccess, begun.Error);
        Assert.True(SocialInteractions.Active(s.Marina), "a conversa foi aceita");
        Assert.True(s.Players.Walk(s.World, Player, 0, 0).IsSuccess);
        Assert.True(SocialInteractions.Active(s.Marina), "soltar a tecla não é ordem");
        Assert.True(s.Players.SetTickDelta(s.World, Player, 50).IsSuccess); // andar por rumo é no passo de 1×
        var walked = s.Players.Walk(s.World, Player, -1000, 0);
        Assert.True(walked.IsSuccess, walked.Error);
        Assert.False(SocialInteractions.Active(s.Marina));
        Assert.False(SocialInteractions.Active(s.Rafael));
    }

    [Theory]
    [InlineData(95, false)]
    [InlineData(5, true)]
    public void The_reaction_follows_the_temper(int agreeable, bool hurt)
    {
        var s = Street();
        var rel = s.World.GetOrCreateRelationship(new(s.Rafael.Id, s.Marina.Id), 0);
        rel.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Affection, 20 - rel.Affection);
        typeof(Npc).GetProperty(nameof(Npc.Personality))!.SetValue(s.Rafael, s.Rafael.Personality with { Agreeableness = agreeable, EmotionalStability = agreeable });
        double before = rel.Affection;
        Assert.NotNull(SocialInteractions.LeftAlone(s.World, s.Marina, s.Rafael, 1));
        Assert.Equal(hurt, rel.Affection < before);
        Assert.True(before - rel.Affection < 2, "sem exagero");
    }
}
