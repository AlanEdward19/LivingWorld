using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>Criação e parentesco (#173): servir e aprender em outra casa desde cedo, pai social, depressão endogâmica, abrigo de quem
/// abandona a família e cidade-filha fundada por famílias. Sem a regra, nada muda.</summary>
public class KinRulesTests
{
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static WorldState World(KinRules? kin, ulong seed = 7, UnionRules? unions = null) => ScenarioRunner.Create(
        seed, familyRules: ScenarioRunner.DefaultFamilyRules with { Kin = kin, Unions = unions ?? UnionRules.Medieval }).World;

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    private static List<Household> Homes(WorldState world) => world.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).ToList();

    private static Npc Person(WorldState world, Sex sex, int age, Household home, Npc? mother = null, Npc? father = null, long coins = 0,
        double vitality = 50)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), home.Location,
            mother?.Id, father?.Id, household: null, health: 100, personality: Mid, profession: new ProfessionType(1),
            currentLocation: home.Location, wallet: new Money(coins), city: home.City, vitality: vitality);
        world.AddNpc(npc);
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    /// <summary>Casa nova chefiada por uma pessoa nova.</summary>
    private static (Household Home, Npc Head) NewHome(WorldState world, Sex sex, int age, CellCoord at, CityId city, Npc? father = null)
    {
        var head = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), at,
            null, father?.Id, household: null, health: 100, personality: Mid, profession: new ProfessionType(1), currentLocation: at, city: city);
        world.AddNpc(head);
        var home = new Household(world.NextHouseholdIdAndAdvance(), at, head.Id, [head.Id], city: city);
        world.AddHousehold(home);
        head.JoinHousehold(home.Id);
        return (home, head);
    }

    private static void Wed(Npc a, Npc b)
    {
        a.Marry(b.Id);
        b.Marry(a.Id);
        a.SetUnion(new UnionState(Unions: 1));
        b.SetUnion(new UnionState(Unions: 1));
    }

    // ------------------------------------------------------------------ pai social

    /// <summary>A mulher casada tem um filho do amante; o marido o cria e morre. Devolve quanto o menino herda dele e do pai de sangue.</summary>
    private static (long FromHusband, long FromBlood, SocialFather? Bond) AffairChild(KinRules? kin)
    {
        var world = World(kin);
        var homes = Homes(world);
        var husband = Person(world, Sex.Male, 40, homes[0], coins: 900);
        var wife = Person(world, Sex.Female, 30, homes[0]);
        var lover = Person(world, Sex.Male, 35, homes[1], coins: 700);
        Wed(husband, wife);
        var boy = Person(world, Sex.Male, 0, homes[0], wife, lover);
        Fatherhood.OnBirth(world, boy, wife, lover.Id);
        world.CurrentDate = world.CurrentDate.AddYears(16);
        EstateSystem.Settle(world, Ctx(world), husband);
        long fromHusband = boy.Wallet.Amount;
        EstateSystem.Settle(world, Ctx(world), lover);
        return (fromHusband, boy.Wallet.Amount - fromHusband, boy.SocialFather);
    }

    [Fact]
    public void The_child_of_another_man_raised_by_the_husband_inherits_from_the_husband_by_the_declared_norm()
    {
        var lawful = AffairChild(KinRules.Default);
        Assert.True(lawful.FromHusband > 0);
        Assert.Equal(0, lawful.FromBlood);
        Assert.True(lawful.Bond!.ByMarriage);

        foreach (var kin in new[] { null, KinRules.Default with { HusbandIsFather = false } })
        {
            var blood = AffairChild(kin);
            Assert.Equal(0, blood.FromHusband);
            Assert.True(blood.FromBlood > 0);
            Assert.Null(blood.Bond);
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void The_stepchild_inherits_only_where_the_norm_says_so_and_mourns_the_stepfather_either_way(bool inherit, int heirs)
    {
        var world = World(KinRules.Default with { StepchildrenInherit = inherit });
        var homes = Homes(world);
        var father = Person(world, Sex.Male, 40, homes[0]);
        var widow = Person(world, Sex.Female, 30, homes[1]);
        var girl = Person(world, Sex.Female, 5, homes[1], widow, father);
        var man = Person(world, Sex.Male, 33, homes[2], coins: 500);
        MarriageSystem.Marry(world, Ctx(world), widow, man);

        Assert.Equal(man.Id.Value, girl.SocialFather!.Father);
        Assert.Equal(father.Id, Fatherhood.Role(world, girl)); // recém-chegado ainda não é pai
        world.CurrentDate = world.CurrentDate.AddYears(4);
        Assert.Equal(man.Id, Fatherhood.Role(world, girl));
        Assert.Equal(father.Id, girl.FatherId); // o sangue segue registrado
        Assert.Equal(heirs, EstateSystem.NormHeirs(world, man).Count(h => h.Id == girl.Id));

        NpcDeath.Apply(world, Ctx(world), man, WorldEventKind.Death);
        Assert.Contains(girl.Psyche!.Memories, m => m.Kind == LivingWorld.Domain.Cognition.LifeEventKind.ParentDied && m.Other == man.Id.Value);
    }

    [Fact]
    public void The_trade_of_the_father_still_pushes_the_child_who_serves_elsewhere()
    {
        int House(KinRules? kin)
        {
            var world = World(kin);
            var homes = Homes(world);
            var father = Person(world, Sex.Male, 40, homes[0]);
            var boy = NewHome(world, Sex.Male, 13, homes[1].Location, homes[1].City, father).Head;
            return VocationMechanic.HouseOf(world, boy, ScenarioRunner.DefaultSkillsRules.Vocation, world.LifeStageRules).Profession;
        }
        Assert.Equal(1, House(KinRules.Default));
        Assert.Equal(0, House(null));
    }

    // ------------------------------------------------------------------ endogamia

    [Fact]
    public void Children_of_kin_have_less_vitality_than_children_of_strangers_in_every_seed()
    {
        int lower = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var world = World(KinRules.Default, seed);
            var home = Homes(world)[0];
            double kin = 0, strangers = 0;
            const int Pairs = 40;
            for (int i = 0; i < Pairs; i++)
            {
                double vm = 30 + world.Rng.StreamFor("t-m", i).NextDouble() * 40, vf = 30 + world.Rng.StreamFor("t-f", i).NextDouble() * 40;
                Npc gm = Person(world, Sex.Female, 80, home), gf = Person(world, Sex.Male, 80, home);
                Npc aunt = Person(world, Sex.Female, 55, home, gm, gf), uncle = Person(world, Sex.Male, 55, home, gm, gf);
                Npc wife = Person(world, Sex.Female, 25, home, aunt, vitality: vm), cousin = Person(world, Sex.Male, 27, home, father: uncle, vitality: vf);
                Npc stranger = Person(world, Sex.Male, 27, home, vitality: vf);
                double inherited = (vm + vf) / 2 + (world.Rng.StreamFor("t-s", i).NextDouble() - 0.5) * 20;
                kin += NatalitySystem.InbreedingDepression(world, wife, cousin, inherited);
                strangers += NatalitySystem.InbreedingDepression(world, wife, stranger, inherited);
                Assert.Equal(inherited - 240.0 / 16, NatalitySystem.InbreedingDepression(world, wife, cousin, inherited), 9); // primos: F = 1/16
                Assert.Equal(inherited, NatalitySystem.InbreedingDepression(world, wife, stranger, inherited), 9);
            }
            if (kin < strangers) lower++;
        }
        Assert.True(lower >= 18, $"{lower} de 20");
    }

    // ------------------------------------------------------------------ servir e aprender

    /// <summary>O mesmo menino de 12 anos, com e sem servir na casa do ferreiro por três anos; devolve a habilidade no ofício da casa.</summary>
    private static double SmithingAfterThreeYears(ulong seed, bool serve, KinRules kin)
    {
        var skills = ScenarioRunner.DefaultSkillsRules;
        var world = World(kin, seed);
        var homes = Homes(world);
        var smith = Person(world, Sex.Male, 40, homes[1]);
        smith.SwitchProfession(new ProfessionType(2));
        var craft = skills.SkillByProfession[2];
        smith.GainSkills([(craft, skills.Cap * 0.9)], skills.Cap);
        var boy = Person(world, Sex.Male, 12, homes[0]);
        if (serve) ServiceSystem.Begin(world, Ctx(world), boy, homes[1], smith);
        var teaching = new SkillTeachingSystem(skills, world.LifeStageRules);
        for (int day = 0; day < 3 * 360; day++)
        {
            teaching.Tick(world, Ctx(world));
            world.CurrentDate = world.CurrentDate.AddHours(24);
        }
        return boy.Skills.Get(craft);
    }

    [Fact]
    public void Who_served_away_knows_the_trade_of_the_house_better_than_the_same_child_who_stayed()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            double served = SmithingAfterThreeYears(seed, true, KinRules.Default), stayed = SmithingAfterThreeYears(seed, false, KinRules.Default);
            Assert.True(served > stayed + 1, $"seed {seed}: serviu {served:F1}, ficou {stayed:F1}");
        }
    }

    // ------------------------------------------------------------------ abandono

    [Fact]
    public void Who_abandons_the_family_with_no_other_town_finds_a_roof_with_a_brother()
    {
        Household? Refuge(KinRules? kin, out Household brothers)
        {
            var world = World(kin);
            var homes = Homes(world);
            var mother = Person(world, Sex.Female, 70, homes[0]);
            var brother = Person(world, Sex.Male, 40, homes[1], mother);
            mother.Die(world.CurrentDate);
            var man = Person(world, Sex.Male, 35, homes[2], mother);
            brothers = homes[1];
            return UnionDissolution.Desert(world, Ctx(world), man);
        }
        var roof = Refuge(KinRules.Default, out var home);
        Assert.Equal(home.Id, roof!.Id);
        Assert.True(Refuge(null, out _)!.IsHomeless);
    }

    // ------------------------------------------------------------------ fundação

    private static (WorldState World, City Mother, CellCoord Site) Outpost(ulong seed, int families, KinRules? kin)
    {
        var map = MapGenerator.Generate(seed, 300, 300, 300, new GeographyCatalog(new HashSet<int> { 1 }, new HashSet<int> { 1 }, new HashSet<int>()),
            new CostWeights(1.0, 0.5, new Dictionary<int, double> { [1] = 1.0 }), []).Value!;
        var rules = CityRules.Create(enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20,
            emigrationRatePerDeficitUnit: 0.1, migrationEmploymentWeight: 1, migrationFoodWeight: 1, migrationSecurityWeight: 1,
            migrationFamilyTiesWeight: 1, foundingConcentrationThreshold: 0.1, foundingResourceThreshold: 0, foundingRouteThreshold: 0,
            foundingDefensibilityThreshold: 0, foundingLeadershipThreshold: 0, organizationTicks: 10, materializationIdleTicksBeforeEligible: 5).Value!;
        var world = new WorldState(ScenarioRunner.DefaultCalendar, seed, map, ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, cityRules: rules, familyRules: ScenarioRunner.DefaultFamilyRules with { Kin = kin });
        var mother = new City(world.NextCityId(), new CellCoord(100, 100), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(mother);
        var site = new CellCoord(200, 200);
        world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), mother.Id, buildingTypeId: 1, completedAtTick: 0, position: site, orientation: 0));
        for (int i = 0; i < families; i++)
        {
            var (home, man) = NewHome(world, Sex.Male, 30, site, mother.Id);
            var woman = Person(world, Sex.Female, 28, home);
            Wed(man, woman);
            Person(world, Sex.Male, 5, home, woman, man);
            Person(world, Sex.Female, 3, home, woman, man);
        }
        return (world, mother, site);
    }

    private static City? Found(WorldState world, City mother)
    {
        var system = new SpatialSettlementFoundingSystem();
        system.Tick(world, Ctx(world));
        foreach (var evt in world.PendingEvents.Where(e => e.SystemName == SpatialSettlementFoundingSystem.SystemName).ToList())
            system.HandleEvent(world, Ctx(world), evt);
        return world.ActiveCities().SingleOrDefault(c => c.FoundedFromCityId == mother.Id);
    }

    [Fact]
    public void A_daughter_town_is_born_only_from_families_enough_to_sustain_it()
    {
        var few = Outpost(3, families: 1, KinRules.Default);
        Assert.Null(Found(few.World, few.Mother));
        var before = Outpost(3, families: 1, kin: null);
        Assert.NotNull(Found(before.World, before.Mother)); // sem a regra, quatro pessoas bastavam

        int founded = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (world, mother, _) = Outpost(seed, families: 8, KinRules.Default);
            if (Found(world, mother) is not { } daughter) continue;
            founded++;
            var homes = world.Households.Where(h => h.City == daughter.Id).ToList();
            Assert.True(homes.Count >= 3 && world.Npcs.Count(n => n.City == daughter.Id) >= 12, $"seed {seed}: {homes.Count} famílias");
        }
        Assert.True(founded >= 5, $"só {founded} de 10 fundaram");
    }

    // ------------------------------------------------------------------ dado e desligado

    /// <summary>Abre o mundo de volta nos dois formatos: quem cria a criança continua sendo o pai dela.</summary>
    /// <summary>A taxa de casos do bloco vale no lugar da das uniões; sem o bloco, a das uniões segue valendo.</summary>
    [Fact]
    public void The_rate_of_affairs_is_the_one_of_the_block()
    {
        static bool Strays(double? rate, double before)
        {
            var world = World(rate is { } r ? KinRules.Default with { AffairPerYear = r } : null, unions: UnionRules.Medieval with { AffairPerYear = before });
            var homes = Homes(world);
            var husband = Person(world, Sex.Male, 35, homes[0]);
            var wife = Person(world, Sex.Female, 33, homes[0]);
            var friend = Person(world, Sex.Female, 30, homes[1]);
            Wed(husband, wife);
            foreach (var (a, b) in new[] { (husband, friend), (friend, husband) })
                world.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), 0).CopyAxesFrom(Relationship.FromAxes(80, 80, 60, 0, 0));
            var sink = new Sink();
            var system = new UnionSystem();
            for (int month = 0; month < 24 && husband.Union?.AffairWith is null; month++)
            {
                world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerMonth);
                system.Tick(world, Ctx(world, sink));
            }
            return sink.Events.Any(e => e.Kind == WorldEventKind.AffairStarted && e.Payload.StartsWith($"{husband.Id.Value}|", StringComparison.Ordinal));
        }

        Assert.True(Strays(rate: 1, before: 0));
        Assert.False(Strays(rate: 0, before: 1));
        Assert.True(Strays(rate: null, before: 1));
    }

    [Fact]
    public void The_social_father_and_the_rules_survive_saving_in_both_formats()
    {
        var world = World(KinRules.Default with { StepchildrenInherit = true });
        var home = Homes(world)[0];
        var man = Person(world, Sex.Male, 40, home);
        var child = Person(world, Sex.Male, 9, home);
        child.SetSocialFather(new SocialFather(man.Id.Value, 12, ByMarriage: false));
        foreach (var back in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)),
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.True(back.FamilyRules.Kin!.StepchildrenInherit);
            Assert.Equal(child.SocialFather, back.FindNpc(child.Id)!.SocialFather);
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        }
    }

    /// <summary>O mundo gravado antes da #173 não tem os campos: abre com a regra desligada e sem pai social.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_with_it_off_in_both_formats()
    {
        var world = World(null);
        string hash = WorldSnapshot.CanonicalHash(world);
        foreach (var back in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)),
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.Null(back.FamilyRules.Kin);
            Assert.All(back.Npcs, n => Assert.Null(n.SocialFather));
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(back));
        }
        var on = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(World(KinRules.Default)))!;
        Assert.True(on["FamilyRules"]!.AsObject().Remove("Kin"));
        Assert.Null(WorldSnapshot.Deserialize(on.ToJsonString()).FamilyRules.Kin);
    }

    [Fact]
    public void Off_leaves_no_trace_in_the_snapshot()
    {
        string json = WorldSnapshot.Serialize(World(null));
        Assert.DoesNotContain("\"Kin\":", json);
        Assert.DoesNotContain("\"SocialFather\":", json);
        Assert.Contains("\"Kin\":", WorldSnapshot.Serialize(World(KinRules.Default)));
    }

    [Theory]
    [InlineData("""{"Kin": {"ServeFromAge": 3}}""", "Kin.ServeFromAge")]
    [InlineData("""{"Kin": {"InbreedingVitalityLoss": -1}}""", "Kin.InbreedingVitalityLoss")]
    [InlineData("""{"Kin": {"AffairPerYear": 2}}""", "Kin.AffairPerYear")]
    [InlineData("""{"Kin": {"FoundingPeople": 0}}""", "Kin.FoundingPeople")]
    [InlineData("""{"Kin": {"Tribe": 1}}""", "Tribe")]
    [InlineData("""{"Kin": {"Enabled": 1}}""", "Kin.Enabled")]
    [InlineData("""{"Kin": []}""", "Kin")]
    public void A_bad_block_is_refused_naming_the_field(string json, string field)
    {
        var result = KinScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error!);
    }

    [Fact]
    public void The_scenario_declares_the_norm_of_the_era_or_none()
    {
        var rules = ScenarioRunner.DefaultFamilyRules;
        Assert.Same(rules, KinScenarioBlock.Apply("{}", rules).Value);
        Assert.Null(KinScenarioBlock.Apply("""{"Kin": {"Enabled": false}}""", rules).Value!.Kin);
        var kin = KinScenarioBlock.Apply("""{"Kin": {"Enabled": true, "StepchildrenInherit": true}}""", rules).Value!.Kin!;
        Assert.True(kin.StepchildrenInherit);
        Assert.Equal(12, kin.ServeFromAge);
    }
}
