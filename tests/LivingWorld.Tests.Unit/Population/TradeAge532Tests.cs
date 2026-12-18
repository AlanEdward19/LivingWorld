using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Population;

/// <summary>#532 (AD-375): abaixo da idade de ofício do período (dado <c>TradeMinAgeYears</c>, padrão 12) ninguém tem ofício nem
/// a ação de trabalho, NPC ou jogador. Antes a criança fundadora sorteava ofício como o adulto e, com a necessidade urgente, a
/// utility escolhia "trabalhar" (base + ambição): bebê lavrador e trabalhando no primeiro clique.</summary>
public class TradeAge532Tests(ITestOutputHelper output)
{
    private static (WorldState World, WorldClock Clock) Load(string period, ulong seed, int? tradeAge = null)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(period))!;
        root["Seed"] = seed;
        if (tradeAge is { } age) root["TradeMinAgeYears"] = age;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value;
    }

    private static int Age(WorldState world, Npc npc) => npc.AgeYears(world.CurrentDate);

    [Fact]
    public void A_founder_under_the_trade_age_has_no_trade_and_an_older_one_has()
    {
        var catalog = new PopulationCatalog([], [1, 2, 3], []);
        var now = WorldDate.Epoch(new WorldCalendar(24, 30, 12)).AddYears(200);
        var table = LifeTable.Create(90, [new LifeTableBracket(0, 89, 0.01)]).Value!;

        var people = PopulationGenerator.GenerateInitial(new WorldRng(8), now, count: 200, new CultureId(1), new CellCoord(5, 5), table, catalog).Npcs;

        var young = people.Where(n => n.AgeYears(now) < PopulationRules.DefaultTradeMinAgeYears).ToList();
        Assert.NotEmpty(young);
        Assert.All(young, n => Assert.Equal(ProfessionType.None, n.Profession));
        Assert.All(people.Except(young), n => Assert.True(catalog.IsValidProfession(n.Profession)));
    }

    [Fact]
    public void A_child_cannot_choose_work_and_an_adult_can()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var child = world.Npcs.First(n => Age(world, n) is >= 5 and < 12); // já alcança o trabalho pelo desenvolvimento (Fase 21)
        var adult = world.Npcs.First(n => Age(world, n) is >= 20 and < 60);

        Assert.Equal(ActionType.Idle, BehaviorDecisionSystem.ConstrainByDevelopment(world, child, ActionType.Work));
        Assert.False(BehaviorDecisionSystem.EligibilityOf(world, child).Allows(ActionType.Work));
        Assert.Equal(ActionType.Work, BehaviorDecisionSystem.ConstrainByDevelopment(world, adult, ActionType.Work));
        Assert.True(BehaviorDecisionSystem.EligibilityOf(world, adult).Allows(ActionType.Work));
    }

    [Fact]
    public void The_trade_age_is_period_data_for_the_founders_and_for_the_choice_of_trade()
    {
        var (byDefault, _) = Load("vila-pequena", 1);
        Assert.Equal(PopulationRules.DefaultTradeMinAgeYears, byDefault.PopulationRules.TradeAge);

        var (world, clock) = Load("cidade-media", 1, tradeAge: 16);
        clock.Run(world, 48); // a escolha do ofício (AD-136) roda nas primeiras horas: quem tem 12–15 não escolhe antes dos 16
        var youths = world.Npcs.Where(n => n.IsAlive && Age(world, n) is >= 12 and < 16).ToList();
        output.WriteLine($"jovens de 12 a 15: {youths.Count}");
        Assert.NotEmpty(youths);
        Assert.All(world.Npcs.Where(n => n.IsAlive && Age(world, n) < 16), n => Assert.Equal(ProfessionType.None, n.Profession));

        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["TradeMinAgeYears"] = -1;
        var refused = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(refused.IsSuccess);
        Assert.Contains("TradeMinAgeYears", refused.Error);
    }

    [Fact]
    public void An_authored_child_has_no_trade_even_if_the_scenario_declares_one()
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!;
        root["AuthoredHouseholds"] = JsonNode.Parse("""
            [{"Members":[
              {"Name":"Ana","Sex":"Female","AgeYears":34,"ProfessionId":1},
              {"Name":"Cai","Sex":"Male","AgeYears":6,"ProfessionId":1,"Mother":0},
              {"Name":"Lia","Sex":"Female","AgeYears":3,"Mother":0}]}]
            """);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;

        Assert.Equal(new ProfessionType(1), world.Npcs.Single(n => n.Name == "Ana").Profession);
        Assert.Equal(ProfessionType.None, world.Npcs.Single(n => n.Name == "Cai").Profession);
        Assert.Equal(ProfessionType.None, world.Npcs.Single(n => n.Name == "Lia").Profession); // sem o campo: a criança não precisa dele
    }

    [Fact]
    public void The_player_follows_the_same_trade_age()
    {
        var (world, _) = Load("vila-pequena", 1, tradeAge: 20);
        var city = world.Cities.OrderBy(c => c.FoundedAtTick).ThenBy(c => c.Id.Value).First();
        var service = new PlayerService(new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());

        var refused = service.Character(world, "ana", new CharacterSpec(city.Id.Value, AgeYears: 19, Seed: 1, ProfessionId: 1));
        Assert.False(refused.IsSuccess);
        Assert.Contains("ofício", refused.Error);

        var made = service.Character(world, "ana", new CharacterSpec(city.Id.Value, AgeYears: 19, Seed: 1));
        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(ProfessionType.None, made.Value!.Profession);
    }

    /// <summary>O Aceite da issue: em 3 sementes × os 3 períodos do menu, hora a hora por 5 dias (a utility punha a criança a
    /// "trabalhar" a partir do 4º dia), ninguém abaixo da idade de ofício tem ofício ou a ação de trabalho.</summary>
    [Theory]
    [Trait("Category", "Scenario")]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    [InlineData("grande-metropole")]
    public void No_one_under_the_trade_age_has_a_trade_or_works_in_the_menu_worlds(string period)
    {
        foreach (ulong seed in new ulong[] { 1, 2, 3 })
        {
            var (world, clock) = MenuWorlds.Load(period, seed);
            int tradeAge = world.PopulationRules.TradeAge, children = 0, withTrade = 0, workingHours = 0;
            for (int hour = 0; hour <= 24 * 5; hour++)
            {
                if (hour > 0) clock.Run(world, 1);
                foreach (var npc in world.Npcs)
                {
                    if (!npc.IsAlive || Age(world, npc) >= tradeAge) continue;
                    if (hour == 0) children++;
                    if (npc.Profession != ProfessionType.None) withTrade++;
                    if (npc.CurrentAction == ActionType.Work) workingHours++;
                }
            }
            output.WriteLine($"{period}/{seed}: {children} abaixo de {tradeAge} anos; pessoa-horas com ofício {withTrade}, trabalhando {workingHours}");
            Assert.True(children > 0, $"{period}/{seed}: sem criança o teste não mede nada");
            Assert.Equal(0, withTrade);
            Assert.Equal(0, workingHours);
        }
    }
}
