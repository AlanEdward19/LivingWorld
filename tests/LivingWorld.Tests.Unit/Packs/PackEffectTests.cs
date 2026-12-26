using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106, 1º aceite: o que o pacote traz aparece no mundo e o motor aplica o efeito. Cada caso tem o par sem o pacote.</summary>
public class PackEffectTests
{
    private const string Bed = """
        {"Objects":[{"id":"cama-de-penas","category":"bed","shape":[{"shape":"box","size":[1.4,0.5,2],"color":"8a6a43"}],
          "usePoints":[{"name":"dormir","offset":[0,0,0],"facing":0,"action":1,"pose":"sleep"}],"effects":["sleep:1.0"]}],
         "Furnishings":{"default":["cama-de-penas"]}}
        """;

    [Fact]
    public void An_object_and_its_furnishing_land_in_the_home_and_the_engine_applies_the_effect()
    {
        static (WorldState World, Npc Sleeper) AtHome(params WorldPack[] packs)
        {
            var world = PackFixtures.World(PackFixtures.Village, packs).World;
            var npc = world.Npcs.First(n => n.IsAlive && n.Household is not null);
            npc.MoveTo(world.FindHousehold(npc.Household!.Value)!.Location, 0);
            return (world, npc);
        }

        var (plain, before) = AtHome();
        var (packed, after) = AtHome(PackFixtures.Pack("camas", Bed));

        Assert.Contains("cama-de-penas", packed.ObjectCatalog!.FurnishingFor(-1));
        Assert.Equal(8, ObjectUse.DurationHours(plain, before, ActionType.Sleep, plain.ActionCatalog));
        Assert.Equal(4, ObjectUse.DurationHours(packed, after, ActionType.Sleep, packed.ActionCatalog));
    }

    [Fact]
    public void A_pack_brings_its_own_trade_and_skill_and_turns_on_the_birth_of_others()
    {
        var pack = PackFixtures.Pack("olaria", """
            {"ProfessionIds":[91],"LocationTypeByProfession":{"91":2},"WageByProfession":{"91":100},
             "Dynamics":{"ProfessionBiases":[{"ProfessionId":91,"Weight":1.0,"Name":"Oleiro","SkillId":92}],"SkillBiases":[{"SkillId":92,"Weight":1.0,"Name":"Olaria","LearnRate":2}]},
             "EmergentTrades":{"MinPractitioners":3}}
            """);
        var world = PackFixtures.World(PackFixtures.Village, pack).World;
        var plain = PackFixtures.World(PackFixtures.Village).World;
        var rules = LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules;

        Assert.Equal(new LivingWorld.Domain.Population.Skills.SkillType(92), world.SkillsFor(rules).SkillByProfession[91]);
        Assert.Equal(3, world.EmergentTradeRules!.MinPractitioners);
        Assert.Same(rules, plain.SkillsFor(rules));
        Assert.Null(plain.EmergentTradeRules);
    }

    [Fact]
    public void A_power_is_born_in_a_person_and_its_effect_is_applied()
    {
        var pack = PackFixtures.Pack("sede", """
            {"Extraordinary":{"Enabled":true,"Prevalence":1,"Descriptors":[{"Id":"brisa","Source":"dom","Effects":["npc.thirst:-20"],"Mode":"Active",
             "Costs":["carrier.sleep:5"],"Reliability":"Guaranteed"}]}}
            """);
        var world = PackFixtures.World(PackFixtures.Village, pack).World;
        var carrier = world.Npcs.First(n => world.CarrierOf(n.Id) is { } c && c.PowerIds.Contains("brisa"));
        long now = world.CurrentDate.TotalHours;
        carrier.SetThirst(60, now);

        var used = ExtraordinaryInvocationEngine.Invoke(world, new TickContext(world, world.Rng, world.Scheduler),
            new ExtraordinaryInvocation(1, carrier.Id, "brisa", carrier.Id));

        Assert.True(used.IsSuccess, used.Error);
        Assert.Equal(40, carrier.ThirstAt(now));
        Assert.Empty(PackFixtures.World(PackFixtures.Village).World.ExtraordinaryCarriers);
    }

    [Fact]
    public void A_disease_infects_people()
    {
        var pack = PackFixtures.Pack("febre", """
            {"Disease":{"Enabled":true,"OutbreakPopulationThreshold":1,"OutbreakDailyChance":1,
             "Diseases":[{"Id":91,"ContagionPerContactDay":0.9,"Lethality":0,"DurationDays":6,"ImmunityDays":30}]}}
            """);

        Assert.Contains(Run(pack).Infections, i => i.Disease == 91);
        Assert.Empty(Run().Infections);

        static WorldState Run(params WorldPack[] packs)
        {
            var (world, clock) = PackFixtures.World(PackFixtures.Village, packs);
            clock.Run(world, 72);
            return world;
        }
    }

    [Fact]
    public void A_profession_is_drawn_hired_in_its_place_and_paid_its_wage()
    {
        var (poor, poorPurse) = Keepers(1);
        var (rich, richPurse) = Keepers(333);

        Assert.NotEmpty(poor);
        Assert.Contains(rich, n => n.Employer is not null);
        Assert.True(richPurse > poorPurse + 333, $"bolsa com salário 333: {richPurse}; com salário 1: {poorPurse}");
        Assert.DoesNotContain(PackFixtures.World(PackFixtures.Village).World.Npcs, n => n.Profession.Id == 91);

        static (List<Npc> People, long Purse) Keepers(int wage)
        {
            var pack = PackFixtures.Pack("faroleiros", $$"""
                {"ProfessionIds":[91],"LocationTypeByProfession":{"91":1},"WageByProfession":{"91":{{wage}} },
                 "Dynamics":{"ProfessionBiases":[{"ProfessionId":91,"Weight":500,"Name":"Faroleiro","NameFemale":"Faroleira"}]} }
                """);
            var (world, clock) = PackFixtures.World(PackFixtures.Village, pack);
            clock.Run(world, 31 * 24); // a folha é mensal
            var people = world.Npcs.Where(n => n.IsAlive && n.Profession.Id == 91).ToList();
            Assert.All(people.Where(n => n.Employer is not null), n => Assert.Equal(1, world.FindWorkplace(n.Employer!.Value)!.LocationType.Id));
            return (people, people.Sum(n => n.Wallet.Amount));
        }
    }

    [Fact]
    public void A_recipe_makes_a_new_resource_in_the_workshop()
    {
        var pack = PackFixtures.Pack("ambar", """
            {"Recipes":{"1":{"Inputs":{},"Outputs":{"1":10,"2":8,"91":3},"RequiresCellResource":null,"MaxWorkersPerCycle":16}},"PriceFloor":{"91":2},"PriceCeiling":{"91":30}}
            """, "\"Recipes.1\"");

        Assert.True(Amber(pack) > 0);
        Assert.Equal(0, Amber());

        static long Amber(params WorldPack[] packs)
        {
            var (world, clock) = PackFixtures.World(PackFixtures.Village, packs);
            clock.Run(world, 120);
            return world.Workplaces.Sum(w => w.Stock.GetValueOrDefault(new ResourceType(91)))
                + world.Households.Sum(h => h.Stock.GetValueOrDefault(new ResourceType(91)));
        }
    }

    [Fact]
    public void An_edible_resource_becomes_the_meal_of_a_home_that_only_has_it()
    {
        var pack = PackFixtures.Pack("bolota", """{"Resources":[{"Id":1,"Preparation":"Raw","Edible":false},{"Id":2,"Preparation":"Raw","Edible":false},{"Id":91,"Preparation":"Prepared","Edible":true}]}""");

        Assert.Equal(91, Meal(pack));
        Assert.Equal(1, Meal());

        static int Meal(params WorldPack[] packs)
        {
            var world = PackFixtures.World(PackFixtures.Village, packs).World;
            var home = world.Households[0];
            home.Deposit(new ResourceType(91), 3);
            return FoodResolver.ResolveMeal(world, home).Id;
        }
    }

    [Fact]
    public void A_planet_changes_the_length_of_the_day()
    {
        var pack = PackFixtures.Pack("dia-longo", """{"Climate":{"Enabled":true,"Weather":{"Planet":{"DayHours":30,"YearDays":240}}}}""");

        Assert.Equal(30, PackFixtures.World(PackFixtures.Village, pack).World.Calendar.HoursPerDay);
        Assert.Equal(24, PackFixtures.World(PackFixtures.Village).World.Calendar.HoursPerDay);
    }

    [Fact]
    public void The_same_facts_written_in_the_scenario_give_the_same_world_as_the_pack()
    {
        // o pacote só ajusta dado que o cenário comum também aceita: sem pacote nenhum, o mesmo mundo
        var pack = PackFixtures.Pack("camas", Bed);
        var written = PackFixtures.Edit(PackFixtures.Village, root =>
        {
            root["objectsFormat"] = 1;
            foreach (var (key, value) in pack.Blocks) root[key] = value!.DeepClone();
        });

        Assert.Equal(WorldSnapshot.CanonicalHash(PackFixtures.World(PackFixtures.Village, pack).World), WorldSnapshot.CanonicalHash(PackFixtures.World(written).World));
    }
}
