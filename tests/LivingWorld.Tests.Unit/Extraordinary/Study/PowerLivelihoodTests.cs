using System.Text.Json.Nodes;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: viver lá dentro: posto e salário, oficina, turno, largo, chave andante, prova de entrada, mestre e vaga de professor.</summary>
public partial class PowerStudyTests
{
    private const int Oficina = 10;

    private static PowerStudyRules Rules(WorldState w) => StudyPeople.Rules(w)!;
    private static List<Workplace> Posts(WorldState w) => [.. w.Workplaces.Where(p => Society(w).Trades!.Post(p.LocationType.Id) is not null).OrderBy(p => p.Id.Value)];
    private static void Hour(Scene s, int hour) { while (s.World.CurrentDate.TotalHours % 24 != hour) s.Clock.Run(s.World, 1); }

    private static Npc Worker(WorldState w) => w.Npcs.Where(n => n.IsAlive && n.ControllerId is null && StudyTradesLife.Holds(w, n)).OrderBy(n => n.Id.Value).First();

    [Fact]
    public void Who_worked_is_paid_by_the_place_and_no_coin_is_made()
    {
        var s = new Scene();
        var w = s.World;
        var npc = Worker(w);
        var place = w.FindWorkplace(npc.Employer!.Value)!;
        foreach (var page in w.PowerStudy!.People.Values) page.Shift = 0;
        StudyPeople.Edit(w, npc.Id).Shift = 6;
        long all = Money(w), pocket = npc.Wallet.Amount;
        StudyTradesLife.Daily(w, s.Ctx, Rules(w), Society(w).Trades! with { Wares = [], LevyPm = 0 }, [npc]);
        Assert.InRange(npc.Wallet.Amount - pocket, 1, Society(w).Trades!.Wage);
        Assert.Equal(all, Money(w));
        Assert.Equal(0, StudyPeople.Of(w, npc.Id)!.Shift);

        // quem não apareceu não recebe
        pocket = npc.Wallet.Amount;
        StudyTradesLife.Daily(w, s.Ctx, Rules(w), Society(w).Trades! with { Wares = [] }, [npc]);
        Assert.Equal(pocket, npc.Wallet.Amount);
        Assert.Equal(all, Money(w));
        Assert.Contains(npc.Id, place.Employees);
    }

    [Fact]
    public void A_place_that_never_pays_loses_its_hands()
    {
        var s = new Scene();
        var w = s.World;
        var npc = Worker(w);
        var place = w.FindWorkplace(npc.Employer!.Value)!;
        for (int day = 0; day < 14; day++)
        {
            Assert.NotNull(npc.Employer);
            if (place.Treasury.Amount > 0) place.TryDebitTreasury(new(place.Treasury.Amount));
            StudyPeople.Edit(w, npc.Id).Shift = 6;
            StudyTradesLife.Daily(w, s.Ctx, Rules(w), Society(w).Trades! with { Wares = [], LevyPm = 0, Council = 0 }, []);
        }
        Assert.Null(npc.Employer);
        Assert.DoesNotContain(npc.Id, place.Employees);
    }

    [Fact]
    public void A_wand_is_made_by_hands_wood_and_a_living_beast_and_an_empty_shelf_sells_nothing()
    {
        var s = new Scene();
        var w = s.World;
        var craft = Society(w).Craft(Wand)!;
        var shop = w.Workplaces.Single(p => p.LocationType.Id == Oficina);
        StudyTradesLife.Daily(w, s.Ctx, Rules(w), Society(w).Trades!, []);
        var shelf = w.PowerStudy!.Commons!.Shelves![Wand];
        Assert.Equal(craft.Keep, shelf.Count);
        Assert.All(shelf, part => Assert.Contains(craft.Parts, p => p.Name == part));

        string part = StudyCrafts.Take(w, s.Ctx, Wand, 1)!;
        Assert.Contains(craft.Parts, p => p.Name == part);
        shelf.Clear();
        Assert.Contains("prateleira", StudyCrafts.Missing(w, Wand));
        Assert.Null(StudyCrafts.Take(w, s.Ctx, Wand, 1));

        void Day(int shift)
        {
            foreach (var id in shop.Employees) StudyPeople.Edit(w, id).Shift = shift;
            StudyCrafts.Daily(w, s.Ctx, Society(w), [shop]);
        }

        Assert.NotEmpty(shop.Employees);
        Day(0); // ninguém foi trabalhar
        Assert.Empty(shelf);
        Day(6);
        Assert.InRange(shelf.Count, 1, shop.Employees.Count * craft.PerDay);

        shelf.Clear();
        var beasts = craft.Parts.Select(p => p.Beast).ToHashSet();
        foreach (var animal in w.Fauna.Where(a => beasts.Contains(a.Species)).ToList()) w.RemoveAnimal(animal.Id);
        Day(6); // sem fera viva não há miolo
        Assert.Empty(shelf);
        Assert.Contains("fera", StudyCrafts.Missing(w, Wand));
    }

    [Fact]
    public void A_post_has_eight_hours_and_two_days_off_and_never_binds_the_player()
    {
        var s = new Scene();
        var w = s.World;
        var npc = Worker(w);
        int week = 24 * w.Calendar.DaysPerWeek;
        Assert.Equal(8 * (w.Calendar.DaysPerWeek - 2), Enumerable.Range(0, week).Count(h => StudyShift.Works(w, npc, h)));
        int open = Enumerable.Range(0, week).First(h => StudyShift.Works(w, npc, h));
        Assert.Equal(8, StudyShift.Until(w, npc, open, 24));
        Assert.Equal(3, StudyShift.Until(w, npc, open, 3)); // a rotina muda antes
        Assert.False(StudyShift.Applies(w, s.Outsider));
        Assert.True(npc.Incarnate("p1").IsSuccess);
        Assert.False(StudyShift.Applies(w, npc));
    }

    [Fact]
    public void Who_lives_inside_meets_people_inside_and_the_town_keeps_its_square()
    {
        var w = new Scene().World;
        var hamlet = w.Extraordinary.Study!.Hidden.Single(h => h.Meet is not null);
        var inside = w.Npcs.Where(n => n.Household is { } h && hamlet.Has(w.FindHousehold(h)!.Location)).ToList();
        Assert.True(inside.Count >= 7);
        Assert.All(inside, n => Assert.Equal(hamlet.Meet, StudySquare.Of(w, n)));
        Assert.Equal(w.FindCity(new Scene().Outsider.City)!.Location, StudySquare.Of(w, w.FindNpc(new Scene().Outsider.Id)!));
    }

    [Fact]
    public void A_waykey_sleeps_until_its_hour_and_then_takes_who_touches_it_with_the_family()
    {
        var s = new Scene();
        var w = s.World;
        var keys = Society(w).Waykeys!;
        var key = keys.Keys[0];
        var mate = w.Npcs.First(n => n.Household == s.Hero.Household && n.Id != s.Hero.Id);
        void Gather()
        {
            foreach (var n in w.Npcs) if (n.IsAlive) Place(w, n, new CellCoord(1, 1));
            Place(w, s.Hero, key.From);
            Place(w, mate, key.From);
            mate.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, w.CurrentDate.TotalMilliseconds);
            s.Hero.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, w.CurrentDate.TotalMilliseconds);
        }

        Hour(s, 11);
        Gather();
        Assert.Contains("acorda em 2 h", StudyWaykeysLife.Touch(w, s.Ctx, keys, s.Hero, key.Id));
        Hour(s, 13);
        Gather();
        Assert.Contains("ao alcance", StudyWaykeysLife.Touch(w, s.Ctx, keys, s.Outsider, key.Id));
        Assert.Null(StudyWaykeysLife.Touch(w, s.Ctx, keys, s.Hero, key.Id));
        Assert.True(StudySecrets.Near(PlayerGround.PoseOf(w, s.Hero), key.To, 2));
        Assert.True(StudySecrets.Near(PlayerGround.PoseOf(w, mate), key.To, 2));
        Assert.False(StudySecrets.Near(PlayerGround.PoseOf(w, s.Outsider), key.To, 5));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_from_outside_earns_trust_sits_the_entry_test_and_an_adult_gets_a_master(bool passes)
    {
        var s = new Scene(study: b => b["Society"]!["Journey"] = new JsonObject
        {
            ["Trust"] = 45,
            ["RetryDays"] = 28,
            ["PassPm"] = passes ? 1 : 1000,
            ["Trait"] = "Openness",
            ["MasterPerHour"] = 40,
            ["MasterHour"] = 19,
            ["TeachFromAgeYears"] = 21,
            ["TeachPassed"] = 3,
            ["TeachSkillPm"] = 450,
            ["MaxMisses"] = 3,
        });
        var w = s.World;
        var rules = Rules(w);
        var way = Society(w).Journey!;
        Assert.Equal("você nem sabe o que pedir", StudyJourneys.Refusal(w, rules, way, s.Outsider, s.Folk));
        w.PowerStudy!.Secrets.Add(new StudySecret { Witness = s.Outsider.Id.Value, About = s.Folk.Id.Value, SinceTick = s.Ctx.CurrentTick });
        Assert.Contains("confia", StudyJourneys.Refusal(w, rules, way, s.Outsider, s.Folk));
        foreach (var other in StudyPeople.All(w, rules).Where(f => f.Id != s.Folk.Id && f.Household != s.Outsider.Household)) // de quem ele nunca viu nada, não desconfia
        {
            Assert.Equal("você nem sabe o que pedir", StudyJourneys.Refusal(w, rules, way, s.Outsider, other));
            Assert.DoesNotContain(LifeRequests.WithPerson(w, s.Outsider, other), u => u.Name.Contains("magia"));
        }
        Assert.Contains(LifeRequests.WithPerson(w, s.Outsider, s.Folk), u => u.Name.Contains("magia"));
        var hidden = rules.Hidden[0];
        Place(w, s.Folk, s.Start);
        Assert.NotNull(Entry().Step);
        Place(w, s.Folk, new CellCoord(hidden.X + 1, hidden.Y + 1));
        Assert.Null(Entry().Step); // o passo não aponta para a vila escondida
        Place(w, s.Folk, s.Start);
        PlayerGoal Entry() { var goals = new List<PlayerGoal>(); StudyGoals.Add(goals, w, s.Outsider); return Assert.Single(goals, g => g.Kind == "study.entry"); }
        w.RemoveRelationship(new(s.Folk.Id, s.Outsider.Id));
        w.ImportRelationship(new(s.Folk.Id, s.Outsider.Id), Relationship.FromAxes(60, 0, 0, 0, s.Ctx.CurrentTick));
        Assert.Null(StudyJourneys.Refusal(w, rules, way, s.Outsider, s.Folk));

        Assert.Equal(passes, StudyJourneys.Ask(w, s.Ctx, rules, way, s.Outsider, s.Folk).Passed);
        var page = StudyPeople.Of(w, s.Outsider.Id)!;
        Assert.Equal(passes, StudyPeople.Folk(w, rules, s.Outsider));
        Assert.Null(page.School); // passou da idade da escola
        Assert.Equal(passes ? s.Folk.Id.Value : 0, page.Master);
        if (!passes) { Assert.Contains("dia(s)", StudyJourneys.Refusal(w, rules, way, s.Outsider, s.Folk)); return; }

        var home = StudyJourneys.Meeting(w, s.Folk)!.Value;
        int before = page.Skill.Values.Sum();
        StudyJourneys.Teach(w, s.Ctx, rules, way, [s.Outsider], way.MasterHour + 1);
        Assert.Equal(before, page.Skill.Values.Sum()); // cada um na sua casa: não houve aula
        Place(w, s.Outsider, home);
        Place(w, s.Folk, home);
        StudyJourneys.Teach(w, s.Ctx, rules, way, [s.Outsider], way.MasterHour + 1);
        Assert.True(page.Skill.Values.Sum() > before);
    }

    [Fact]
    public void A_teacher_needs_age_and_mastery_and_loses_the_post_by_missing_classes()
    {
        var s = new Scene();
        var w = s.World;
        var (rules, way) = (Rules(w), Society(w).Journey!);
        Assert.Contains("anos", StudyJourneys.TeachRefusal(w, rules, way, s.Hero)); // 17 anos
        var page = StudyPeople.Edit(w, s.Folk.Id);
        var school = Society(w).Schools[0];
        (page.School, page.Teaches, page.Passed, page.LessonHours) = (school.Id, null, 0, 5);
        Assert.Contains("provas", StudyJourneys.TeachRefusal(w, rules, way, s.Folk));
        page.Passed = way.TeachPassed;
        page.Skill.Clear();
        Assert.Contains("precisa de", StudyJourneys.TeachRefusal(w, rules, way, s.Folk));
        foreach (string what in rules.Classes.SelectMany(c => c.Teaches)) page.Skill[what] = 900;
        Assert.Null(StudyJourneys.TeachRefusal(w, rules, way, s.Folk));
        StudyJourneys.Engage(w, s.Ctx, rules, s.Folk);
        for (int i = 1; i < way.MaxMisses; i++) StudyJourneys.Attended(w, s.Ctx, way, s.Folk, came: false);
        StudyJourneys.Attended(w, s.Ctx, way, s.Folk, came: true); // veio: a conta recomeça
        for (int i = 1; i < way.MaxMisses; i++) StudyJourneys.Attended(w, s.Ctx, way, s.Folk, came: false);
        Assert.Equal(school.Id, page.Teaches);
        StudyJourneys.Attended(w, s.Ctx, way, s.Folk, came: false);
        Assert.Null(page.Teaches);
    }

    [Fact]
    public void The_hidden_village_lives_by_itself_for_a_week_and_opens_from_a_save()
    {
        var s = new Scene(hours: 7 * 24);
        var w = s.World;
        var hamlet = w.Extraordinary.Study!.Hidden.Single(h => h.Meet is not null);
        var inside = w.Npcs.Where(n => n.IsAlive && n.Household is { } h && hamlet.Has(w.FindHousehold(h)!.Location)).ToList();
        Assert.True(inside.Count >= 7, $"sobraram {inside.Count}");
        long hour = w.CurrentDate.TotalHours;
        Assert.True(inside.Average(n => n.HungerAt(hour)) >= 35, $"fome {inside.Average(n => n.HungerAt(hour)):F0}");
        Assert.True(inside.Average(n => n.SocialAt(hour)) >= 20, $"companhia {inside.Average(n => n.SocialAt(hour)):F0}");
        Assert.True(Posts(w).Sum(p => p.Employees.Count) >= 5);
        Assert.Contains(Society(w).Crafts!, c => w.PowerStudy!.Commons!.Shelves!.ContainsKey(c.Artifact));
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(back));
    }

    [Theory]
    [InlineData("Trades", """{"Wage": 5, "Posts": [{"Place": 10, "Trait": "sorte"}]}""", "Trait")]
    [InlineData("Trades", """{"Wage": 5, "Posts": [{"Place": 10, "Trait": "Openness"}, {"Place": 10, "Trait": "Openness"}]}""", "Trades.Posts")]
    [InlineData("Trades", """{"Salario": 5, "Posts": []}""", "Salario")]
    [InlineData("Crafts", """[{"Artifact": "nada", "Place": 10, "PerDay": 1, "Keep": 1}]""", "Crafts[0].Artifact")]
    [InlineData("Waykeys", """{"Name": "chave", "Hours": [25], "ReachCells": 2, "Keys": []}""", "Hours")]
    [InlineData("Journey", """{"Trust": 101}""", "Journey.Trust")]
    public void A_wrong_livelihood_is_refused_by_name(string field, string value, string expected)
    {
        var merged = WorldPackMerger.Apply(Packs.PackFixtures.Village, [Pack(study => study["Society"]![field] = JsonNode.Parse(value))]);
        string error = merged.IsSuccess ? ScenarioLoaderV2.LoadWorld(merged.Value!.Json).Error ?? "" : merged.Error!;
        Assert.Contains(expected, error);
    }
}
