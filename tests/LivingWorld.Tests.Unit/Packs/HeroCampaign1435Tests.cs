using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1435: a vida em capítulos dos mundos de herói é só dado, e o progresso sai do que aconteceu no mundo.</summary>
public class HeroCampaign1435Tests
{
    public static TheoryData<string, string> Worlds
    {
        get
        {
            var all = HeroPacksTests.Worlds;
            all.Add("noite-do-berco", "noite-do-berco");
            return all;
        }
    }

    private static WorldState World(string period, string pack) =>
        PackFixtures.World(PackFixtures.Edit(PackFixtures.Read("periods", $"{period}.json"), root => root.Remove(PeriodPacks.Key)),
            pack == "noite-do-berco" ? [HeroPacksTests.Read("filho-do-poente"), HeroPacksTests.Read(pack)] : [HeroPacksTests.Read(pack)]).World;

    private static CampaignRules Rules(params CampaignGoal[] goals) => new() { Chapters = [new("um", "Um", "Começo", goals)] };

    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_hero_world_opens_on_the_first_chapter_of_its_first_person(string period, string pack)
    {
        var world = World(period, pack);
        var hero = world.FindNpc(new(0))!;
        var view = PlayerGoals.CampaignOf(world, hero)!;

        Assert.Equal(0, view.At);
        Assert.InRange(view.Chapters.Count, 4, CampaignRules.MaxChapters);
        Assert.Equal("now", view.Chapters[0].State);
        Assert.All(view.Chapters.Skip(1), c => Assert.Equal(("next", ""), (c.State, c.Text))); // o que vem não se conta antes
        Assert.Null(PlayerGoals.CampaignOf(world, world.Npcs.First(n => n.Id.Value != 0 && world.CarrierOf(n.Id) is null)));
    }

    /// <summary>Um objetivo que nada no mundo pode cumprir prenderia o capítulo para sempre: o poder, a forma, o emissor e o acontecimento citados existem.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Every_goal_counts_something_the_world_really_has(string period, string pack)
    {
        var world = World(period, pack);
        var powers = world.Extraordinary.Descriptors.Select(d => d.Id).ToHashSet();
        var forms = world.Extraordinary.Descriptors.SelectMany(d => d.Forms ?? []).Select(f => f.Id).ToHashSet();
        var rules = world.PlayerRules!.Campaign!;
        if (rules.Bearer is { } bearer) Assert.Contains(bearer, powers);
        foreach (var goal in rules.Chapters.SelectMany(c => c.Goals))
        {
            var count = CampaignCount.Parse(goal.Counts)!;
            if (count.Kind is CampaignCountKind.Power or CampaignCountKind.Knows) Assert.Contains(count.Id, powers);
            if (count.Kind == CampaignCountKind.Form) Assert.Contains(count.Id, forms);
            Assert.All(count.Events, kind => Assert.True(SignificanceCalculator.CanMeetThreshold(kind, world.HistoryRules), $"{goal.Id}: {kind} não entra na biografia"));
            if (goal.Where is not { } where) continue;
            var place = CampaignPlace.Parse(where)!;
            if (place.Person) Assert.Contains(place.Id, powers);
            else Assert.Contains(world.Extraordinary.Origins!.Emitters, e => e.Id == place.Id);
        }
    }

    [Fact]
    public void Orders_count_out_of_order_and_refused_ones_do_not()
    {
        var world = World("campina-do-poente", "filho-do-poente");
        var hero = world.FindNpc(new(0))!;
        void Did(PlayerCommandKind kind, string? verb = null, bool refused = false, long who = 0) =>
            CampaignDeeds.Note(world, who, new PlayerCommandRecord(0, 0, "ana", kind, who, Verb: verb, Refused: refused));
        world.UsePlayers(world.PlayerRules! with
        {
            Campaign = Rules(new("fala", "Fale", "did:talk", 10), new("trabalho", "Trabalhe", "did:work", 3), new("empresta", "Empreste", "did:lift|lend"), new("varia", "Varie", "tried:Interact", 4)),
        });
        for (int i = 0; i < 10; i++) Did(PlayerCommandKind.Interact, "talk");
        Did(PlayerCommandKind.Interact, "work");
        Did(PlayerCommandKind.Interact, "work");
        Did(PlayerCommandKind.Interact, "work", refused: true);
        Did(PlayerCommandKind.Interact, "work", who: 5);
        Did(PlayerCommandKind.Interact, "lend:20");

        var goals = PlayerGoals.CampaignOf(world, hero)!.Chapters[0].Goals.ToDictionary(g => g.Id);

        Assert.True(goals["fala"].Done);
        Assert.Equal(2, goals["trabalho"].Count);
        Assert.True(goals["empresta"].Done);
        Assert.Equal(3, goals["varia"].Count);

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)); // reabrir o mundo não perde nada
        Assert.Equal(goals.Values.Select(g => g.Count), PlayerGoals.CampaignOf(reopened, reopened.FindNpc(new(0))!)!.Chapters[0].Goals.Select(g => g.Count));
        Assert.DoesNotContain("CampaignDeeds", WorldSnapshot.Serialize(World("campina-do-poente", "filho-do-poente")), StringComparison.Ordinal); // e outro mundo não vê
    }

    [Fact]
    public void An_order_given_through_the_game_counts()
    {
        var world = World("campina-do-poente", "filho-do-poente");
        world.UsePlayers(world.PlayerRules! with { Campaign = Rules(new("dorme", "Descanse", "did:Sleep|idle|rest"), new("anda", "Ande", "did:Walk")) });
        var service = new PlayerService(new BufferlessSink());
        Assert.True(service.Incarnate(world, new(0), "ana").IsSuccess);

        Assert.True(service.Walk(world, "ana", 1000, 0).IsSuccess);

        Assert.Equal([0, 1], PlayerGoals.CampaignOf(world, world.FindNpc(new(0))!)!.Chapters[0].Goals.Select(g => g.Count));
    }

    [Fact]
    public void Love_is_only_a_goal_for_adults()
    {
        var world = World("bairro-das-horas", "doze-vidas");
        var hero = world.FindNpc(new(0))!;
        Assert.True(hero.AgeYears(world.CurrentDate) < 18);
        world.UsePlayers(world.PlayerRules! with { Campaign = Rules(new("vive", "Viva", "age", 90), new("amor", "Case", "event:Marriage")) });

        Assert.Equal(["vive"], PlayerGoals.CampaignOf(world, hero)!.Chapters[0].Goals.Select(g => g.Id));
    }

    [Fact]
    public void What_this_world_does_not_have_leaves_the_chapter_instead_of_locking_it()
    {
        var world = World("campina-do-poente", "filho-do-poente");
        var hero = world.FindNpc(new(0))!;
        world.UsePlayers(world.PlayerRules! with { Campaign = Rules(new("vive", "Viva", "age", 1), new("acha", "Ache {who}", "knows:poder-que-nao-ha", Where: "carrier:poder-que-nao-ha")) });

        var view = PlayerGoals.CampaignOf(world, hero)!;

        Assert.Equal(1, view.At); // a história acabou
        Assert.Equal(["vive"], view.Chapters[0].Goals.Select(g => g.Id));
    }

    [Theory]
    [InlineData("nada")]
    [InlineData("form:")]
    [InlineData("event:NaoExiste")]
    [InlineData("event:7")]
    public void A_count_the_engine_does_not_know_is_refused_with_its_path(string counts) =>
        Assert.StartsWith("Players.Campaign.Chapters[0].Goals[0].Counts:", Rules(new CampaignGoal("a", "A", counts)).Validate(), StringComparison.Ordinal);

    [Fact]
    public void Reading_the_campaign_changes_nothing_and_a_world_without_one_keeps_its_bytes()
    {
        var world = World("vale-da-brasa", "brasa-interior");
        string before = WorldSnapshot.Serialize(world);
        PlayerGoals.CampaignOf(world, world.FindNpc(new(0))!);
        Assert.Equal(before, WorldSnapshot.Serialize(world));
        Assert.Equal(world.PlayerRules!.Campaign!.Chapters.Count, WorldSnapshot.Deserialize(before).PlayerRules!.Campaign!.Chapters.Count);

        world.UsePlayers(world.PlayerRules! with { Campaign = null });
        Assert.DoesNotContain("Campaign", WorldSnapshot.Serialize(world), StringComparison.Ordinal);
    }

    private sealed class BufferlessSink : IWorldEventSink
    {
        public void Record(WorldEvent evt) { }
    }
}
