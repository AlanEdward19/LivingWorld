using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#1141: gente morria de sede com a água ao lado, em dois lugares: a família despejada (a vontade de comprar virava cama, porque a ida da lista sai da porta de uma casa que ela não
/// tem, e o copo do pote só valia para quem tem teto) e a casa em que a pia não coube (o pote cheio só servia na célula do domicílio, não no quarto ao lado).</summary>
public class ThirstBesideWater1141Tests
{
    private static (WorldState World, WorldClock Clock) NewWorld()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", "altos-do-varal.json")))!.AsObject();
        root.Remove("Packs");
        root["Seed"] = 11;
        return ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalHours;

    private static List<Npc> People(WorldState world, Household home) => home.Members.Select(id => world.FindNpc(id)!).ToList();

    private static Household FamilyOf(WorldState world, int adults) =>
        world.Households.OrderBy(h => h.Id.Value).First(h => !h.IsEmpty && People(world, h).Count(m => m.ControllerId is null && m.AgeYears(world.CurrentDate) >= 18) >= adults);

    private static void Set(WorldState world, Household home, int resource, long units)
    {
        var r = new ResourceType(resource);
        home.Withdraw(r, home.Stock.GetValueOrDefault(r));
        if (units > 0) home.Deposit(r, units);
    }

    /// <summary>A família despejada, sem comida e com água entre as coisas dela, quatro dias na rua ao alcance da banca.</summary>
    private static (List<Npc> Family, int ZeroThirstHours, long Food) FourDaysOnTheStreet(long coins)
    {
        var (world, clock) = NewWorld();
        clock.Run(world, 8);
        var home = FamilyOf(world, adults: 1);
        var family = People(world, home);
        foreach (int id in home.Stock.Keys.Select(r => r.Id).ToList()) Set(world, home, id, 0);
        Set(world, home, world.EconomyRules.WaterResourceId, 60);
        home.Evict(Now(world));
        foreach (var npc in family)
        {
            npc.TryDebitWallet(npc.Wallet);
            npc.CreditWallet(new Money(coins));
            npc.SetHunger(5, Now(world));
            npc.SetThirst(40, Now(world));
        }

        int dry = 0;
        long food = 0;
        for (int h = 0; h < 96; h++)
        {
            clock.Run(world, 1);
            dry += family.Count(n => n.IsAlive && n.ThirstAt(Now(world)) <= 0);
            food = Math.Max(food, home.Stock.GetValueOrDefault(new ResourceType(world.EconomyRules.FoodResourceId)));
        }

        return (family, dry, food);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(200)]
    public void An_evicted_family_drinks_the_water_it_carries_instead_of_dying_beside_it(long coins)
    {
        var (family, dry, _) = FourDaysOnTheStreet(coins);

        Assert.True(family.All(n => n.IsAlive) && dry == 0, $"vivos {family.Count(n => n.IsAlive)}/{family.Count}, horas com a sede a 0: {dry}");
    }

    [Fact]
    public void An_evicted_family_with_coins_walks_to_the_market_and_buys_food() => Assert.True(FourDaysOnTheStreet(200).Food > 0);

    /// <summary>Num canto do prédio que não é a célula do domicílio, com sede e água no pote: bebe. Vale para quem se cuida sozinho.</summary>
    [Fact]
    public void Anywhere_inside_the_home_the_pot_is_at_hand()
    {
        var (world, clock) = NewWorld();
        Npc? indoors = null;
        for (int h = 0; h < 72 && indoors is null; h++)
        {
            clock.Run(world, 1);
            indoors = world.AliveNpcIndex.Alive.FirstOrDefault(n => n.ControllerId is null && n.ExtraNeeds is not null && n.CurrentAction != ActionType.Sleep && CriticalNeeds.AtHomeNow(world, n)
                && n.AgeYears(world.CurrentDate) >= 8 && n.CurrentLocation != world.FindHousehold(n.Household!.Value)!.Location);
        }

        Assert.NotNull(indoors);
        Set(world, world.FindHousehold(indoors!.Household!.Value)!, world.EconomyRules.WaterResourceId, 10);
        indoors.SetThirst(5, Now(world));

        Assert.True(WaterFetch.SipAtHome(world, indoors, ActionType.Idle, 0, Now(world)));
    }

    /// <summary>A fraqueza da fome pede cama, mas não proíbe a compra que a cura a quem só tem a banca; o resto (a conversa) continua virando cama.</summary>
    [Fact]
    public void Weakness_from_hunger_does_not_keep_the_homeless_from_buying_food()
    {
        var (world, clock) = NewWorld();
        clock.Run(world, 8);
        var home = FamilyOf(world, adults: 1);
        var npc = People(world, home).First(n => n.ControllerId is null && n.AgeYears(world.CurrentDate) >= 18);
        npc.SetHunger(0, Now(world));
        long ms = world.CurrentDate.TotalMilliseconds;
        Assert.True(BodySymptoms.WantsRest(world, npc, ms));
        Assert.Equal(ActionType.Sleep, BodySymptoms.Constrain(world, npc, ActionType.Buy, ms)); // com casa, a compra é da lista

        home.Evict(Now(world));

        Assert.Equal(ActionType.Buy, BodySymptoms.Constrain(world, npc, ActionType.Buy, ms));
        Assert.Equal(ActionType.Sleep, BodySymptoms.Constrain(world, npc, ActionType.Socialize, ms));
    }

    /// <summary>Quem emenda um sono no outro acorda para beber quando a sede é urgente, e só então.</summary>
    [Fact]
    public void Urgent_thirst_wakes_the_sleeper_to_drink()
    {
        var (world, clock) = NewWorld();
        Npc? asleep = null;
        for (int h = 0; h < 72 && asleep is null; h++)
        {
            clock.Run(world, 1);
            asleep = world.AliveNpcIndex.Alive.FirstOrDefault(n => n.ControllerId is null && n.CurrentAction == ActionType.Sleep && n.AgeYears(world.CurrentDate) >= 18);
        }

        Assert.NotNull(asleep);
        var home = world.FindHousehold(asleep!.Household!.Value)!;
        Set(world, home, world.EconomyRules.WaterResourceId, 10);
        home.Evict(Now(world));

        asleep.SetThirst(100 - (int)world.NeedsRules.UrgencyThreshold, Now(world));
        Assert.False(WaterFetch.SipAtHome(world, asleep, ActionType.Sleep, 8, Now(world)));

        asleep.SetThirst(5, Now(world));
        Assert.True(WaterFetch.SipAtHome(world, asleep, ActionType.Sleep, 8, Now(world)));
    }
}
