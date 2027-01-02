using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: a escola que perde o prédio fecha e reabre com o conserto; onde falta vaga, alguém funda outra. Em qualquer mundo com estudo de poder, com ou sem o bloco <c>Society</c>.</summary>
public partial class PowerStudyTests
{
    private static List<Npc> FolkOf(WorldState w) => StudyPeople.All(w, StudyPeople.Rules(w)!);
    private static List<Npc> Children(WorldState w) => FolkOf(w).FindAll(n => n.AgeYears(w.CurrentDate) is >= 11 and < 18);
    private static Building Hall(WorldState w, int type) => w.FindBuilding(w.Workplaces.First(p => p.LocationType.Id == type).Building!.Value)!;
    private static void Bring(Scene s, Building building) => StructureDamage.Hurt(s.World, s.Ctx, building, 1000, StructureDamage.NoAuthor, "teste");
    private static void Watch(Scene s) => StudyFoundations.Hourly(s.World, s.Ctx, StudyPeople.Rules(s.World)!, FolkOf(s.World), 3);
    private static void OnlyClassesWithAHall(JsonObject b)
    {
        b.Remove("Society");
        var classes = b["Classes"]!.AsArray();
        foreach (var c in classes.Where(c => (int?)c!["Place"] is not (11 or 15)).ToList()) classes.Remove(c); // a turma do largo não tem prédio para cair
    }

    private static void OneChildIsEnough(JsonObject b) => b["Society"]!["Founding"] = new JsonObject { ["Pupils"] = 1, ["Cost"] = 200, ["BuildDays"] = 2 };

    [Fact]
    public void A_school_without_its_building_closes_moves_its_pupils_and_opens_again_when_mended()
    {
        var s = new Scene();
        var w = s.World;
        var pupils = Children(w).FindAll(n => StudyPeople.Of(w, n.Id)!.School == "escola-de-dentro");
        Assert.NotEmpty(pupils);
        var hall = Hall(w, 11);
        StructureDamage.Hurt(w, s.Ctx, hall, 900, StructureDamage.NoAuthor, "teste");
        Watch(s);
        Assert.False(StudyPeople.Rules(w)!.Society!.School("escola-de-dentro")!.Ruined); // estragada, mas de pé
        Bring(s, hall);
        Watch(s);
        var rules = StudyPeople.Rules(w)!;
        Assert.True(rules.Society!.School("escola-de-dentro")!.Ruined);
        Assert.DoesNotContain(rules.Classes, c => c.Id == "primeiras-luzes");
        Assert.Contains(rules.Classes, c => c.Id == "luz-e-vento");
        Assert.Single(s.Sink.Events, e => e.Kind == WorldEventKind.PowerSchoolFell);
        Assert.All(pupils, n => Assert.Null(StudyPeople.Of(w, n.Id)!.School));
        foreach (var npc in pupils) StudySchools.Enroll(w, s.Ctx, rules, rules.Society, npc, opening: false);
        Assert.All(pupils, n => Assert.Equal("colegio-do-vento-alto", StudyPeople.Of(w, n.Id)!.School));

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(back));
        Assert.True(StudyPeople.Rules(back)!.Society!.School("escola-de-dentro")!.Ruined);

        hall.Mend(1000);
        Watch(s);
        Assert.False(StudyPeople.Rules(w)!.Society!.School("escola-de-dentro")!.Ruined);
        Assert.Contains(StudyPeople.Rules(w)!.Classes, c => c.Id == "primeiras-luzes");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Where_children_have_no_school_someone_founds_one_and_it_teaches_and_can_fall_too(bool society)
    {
        Scene Run()
        {
            var s = new Scene(study: society ? OneChildIsEnough : OnlyClassesWithAHall);
            foreach (int type in new[] { 11, 15 }) Bring(s, Hall(s.World, type));
            s.Clock.Run(s.World, 56 * 24);
            return s;
        }
        var s = Run();
        var w = s.World;
        Assert.Contains(s.Sink.Events, e => e.Kind == WorldEventKind.PowerSchoolFounded);
        var school = w.PowerStudy!.Commons!.Founded!.First(f => f.Opened);
        if (society) Assert.True(StudyPeople.Rules(w)!.Society!.School("escola-de-dentro")!.Ruined); // o prédio da nova não reergue a antiga
        Assert.All(s.Sink.Events.Where(e => e.Kind == WorldEventKind.PowerSchoolEntered), e => // só quem tem idade de aluno
            Assert.InRange(w.FindNpc(new NpcId(long.Parse(e.Payload.Split('|')[0])))!.AgeYears(w.CurrentDate), 11, 25));
        var place = w.FindWorkplace(new WorkplaceId(school.Workplace))!;
        var study = StudyPeople.Rules(w)!;
        Assert.Contains(study.Hidden, h => h.Has(place.Location)); // o povo tem lugar escondido com chão livre
        Assert.Contains(FolkOf(w), n => StudyPeople.Of(w, n.Id)!.School == school.Id && n.Id.Value != school.Founder);
        Assert.Contains(s.Sink.Events, e => e.Kind == WorldEventKind.PowerLessonHeld && e.Payload.Contains(school.Id + ":"));
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(Run().World));
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w))));

        Bring(s, w.FindBuilding(place.Building!.Value)!);
        Watch(s);
        Assert.True(StudyPeople.Rules(w)!.Society!.School(school.Id)!.Ruined);
        Assert.DoesNotContain(StudyPeople.Rules(w)!.Classes, c => c.Id.StartsWith(school.Id + ":", StringComparison.Ordinal));
    }

    [Fact]
    public void Classes_open_to_all_count_as_room_until_their_building_falls()
    {
        var s = new Scene(study: b => b.Remove("Society"));
        var w = s.World;
        var rules = StudyPeople.Rules(w)!;
        int before = StudyFoundations.Unserved(w, rules, FolkOf(w), s.Folk.City).Count;
        Assert.True(before < Children(w).Count);
        foreach (int type in new[] { 11, 15 }) Bring(s, Hall(w, type));
        Assert.False(StudyFoundations.Stands(w, 11, s.Folk.City));
        Assert.True(StudyFoundations.Unserved(w, rules, FolkOf(w), s.Folk.City).Count > before);
    }

    [Fact]
    public void A_school_without_a_building_does_not_take_over_the_first_workplace()
    {
        var s = new Scene();
        var w = s.World;
        StudySocietyLife.Commons(w).Founded = [new StudyFounded { Id = "nova", Name = "Nova", City = s.Folk.City.ToString(), OpensTick = long.MaxValue }];
        Assert.False(StudyFoundations.IsFounded(w, w.FindWorkplace(new WorkplaceId(0))!));
        Watch(s);
        Assert.Equal(s.Folk.City.ToString(), w.PowerStudy!.Commons!.Founded![0].City);
        Assert.Equal(0, w.PowerStudy.Commons.Founded[0].Place);
    }

    [Fact]
    public void Who_is_born_with_the_gift_comes_by_name_from_the_data_and_only_in_a_world_that_has_them_all()
    {
        var w = new Scene(hours: 0).World;
        var hamlet = w.Extraordinary.Study!.Hidden.Single(h => h.Meet is not null);
        Assert.Equal(30, FolkOf(w).Count(n => !hamlet.Has(w.FindHousehold(n.Household!.Value)!.Location))); // fora os que só vivem lá dentro, que o motor cria
        var other = new Scene(study: b => b["Folk"]!["Born"]![0]!["People"]!.AsArray().Add("Ninguém Daqui"));
        Assert.DoesNotContain(FolkOf(other.World), n => StudyPeople.Has(other.World, n.Id, "mal-da-lua"));
    }

    [Fact]
    public void With_room_for_all_no_one_founds_and_the_player_may_and_pays_for_it()
    {
        var s = new Scene(study: OneChildIsEnough);
        var w = s.World;
        var rules = StudyPeople.Rules(w)!;
        Assert.Empty(StudyFoundations.Unserved(w, rules, FolkOf(w), s.Folk.City));
        StudyFoundations.Needed(w, s.Ctx, rules, FolkOf(w));
        Assert.Null(w.PowerStudy!.Commons?.Founded);

        s.Folk.Incarnate("jogo");
        foreach (var c in rules.Classes) foreach (string what in c.Teaches) StudyPeople.Edit(w, s.Folk.Id).Skill[what] = 700;
        Assert.Contains(LifeRequests.ForSelf(w, s.Folk), u => u.Id == "study-found");
        s.Folk.TryDebitWallet(s.Folk.Wallet);
        Assert.False(LifeRequests.Do(w, s.Ctx, s.Folk, -1, "study-found").IsSuccess);
        s.Folk.CreditWallet(new(500));
        long all = Money(w);
        Assert.True(LifeRequests.Do(w, s.Ctx, s.Folk, -1, "study-found").IsSuccess);
        Assert.Equal((300, all), (s.Folk.Wallet.Amount, Money(w)));
        Assert.DoesNotContain(LifeRequests.ForSelf(w, s.Folk), u => u.Id == "study-found"); // uma por pessoa
        s.Clock.Run(w, 3 * 24);
        Assert.True(w.PowerStudy.Commons!.Founded!.Single().Opened);
        Assert.Equal(w.PowerStudy.Commons.Founded!.Single().Id, StudyPeople.Of(w, s.Folk.Id)!.School);
    }

    [Theory]
    [InlineData(1000, true)]
    [InlineData(0, false)]
    public void The_dark_circle_may_bring_a_school_down(int skill, bool falls)
    {
        var s = new Scene(study: b => b["Society"]!["Circle"]!["RaidPm"] = 1000);
        var w = s.World;
        var rules = StudyPeople.Rules(w)!;
        var (circle, council) = (rules.Society!.Circle! with { RaidPm = 1_000_000 }, rules.Society.Council!);
        var dark = FolkOf(w).Where(n => n.ControllerId is null && n.AgeYears(w.CurrentDate) >= 18).Take(skill > 0 ? 4 : 1).ToList();
        foreach (var npc in FolkOf(w)) StudyPeople.Edit(w, npc.Id).Circle = dark.Contains(npc);
        foreach (var npc in dark) foreach (string power in council.Forbidden) StudyPeople.Edit(w, npc.Id).Skill[power] = skill;
        if (skill > 0) foreach (var npc in FolkOf(w).Except(dark)) StudyPeople.Edit(w, npc.Id).School = null; // ninguém para defender
        StudyFoundations.Raid(w, s.Ctx, rules, circle, council, FolkOf(w));
        Watch(s);
        Assert.Equal(falls, s.Sink.Events.Any(e => e.Kind == WorldEventKind.PowerSchoolFell)); // sozinho ninguém ataca
        if (falls) Assert.All(dark, n => Assert.True(StudyPeople.Of(w, n.Id)!.Taint > 0));
    }
}
