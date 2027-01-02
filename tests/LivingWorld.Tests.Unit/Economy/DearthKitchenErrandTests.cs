using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Economy.Relief;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>#191: quem vai à cozinha do celeiro, quem espera em casa, o que a ida interrompe e o que se sabe da panela de longe.</summary>
public sealed class DearthKitchenErrandTests
{
    private static ResourceType Food(WorldState world) => new(world.EconomyRules.FoodResourceId);
    private static long Now(WorldState world) => world.CurrentDate.TotalHours;
    private static long Pantry(WorldState world, Household home) => home.Stock.GetValueOrDefault(Food(world));
    private static double Age(WorldState world, Npc npc) => npc.AgeYears(world.CurrentDate);

    private sealed record Scene(WorldState World, WorldClock Clock, Workplace Farm, Household Home, Npc Grown, Npc Child);

    /// <summary>A vila sem comida nem moeda, com a cozinha aberta, e uma casa com um crescido e uma criança que já anda mas não vai só, os dois nela.</summary>
    private static Scene Village(long barn = 200_000, long days = 100)
    {
        var (world, clock) = ScenarioRunner.Create(23, dearthRules: DearthRules.Default, presenceRules: PresenceRules.Default);
        world.Invention!.Carried.Clear();
        foreach (var shop in world.Workplaces)
        {
            if (shop.Stock.GetValueOrDefault(Food(world)) is > 0 and var stock) shop.Withdraw(Food(world), stock);
            if (world.FindCropAt(shop.Location) is { } f) f.TakeBarn(f.Barn);
        }
        foreach (var h in world.Households)
        {
            if (Pantry(world, h) > 0) h.Withdraw(Food(world), Pantry(world, h));
            foreach (var id in h.Members) if (world.FindNpc(id) is { } m && m.Wallet.Amount > 0) m.TryDebitWallet(m.Wallet);
        }
        var farm = Farms(world)[0];
        world.FindCropAt(farm.Location)!.StoreBarn(barn);
        var home = world.Households.OrderBy(h => h.Id.Value).First(h => !h.IsHomeless && h.City == farm.City
            && h.Members.Any(m => Age(world, world.FindNpc(m)!) is >= 2 and < 7) && h.Members.Any(m => Age(world, world.FindNpc(m)!) is >= 20 and < 50));
        var members = home.Members.Select(m => world.FindNpc(m)!).ToList();
        foreach (var m in members) { m.MoveTo(home.Location, Now(world)); m.SetHunger(90, Now(world)); }
        var child = members.First(m => Age(world, m) is >= 2 and < 7);
        Assert.True(world.OntogenyRules.IsEligible(child.Development, ActionType.Travel)); // já anda: só a idade a segura em casa
        DearthKitchen.Open(world, farm, rationing: true, barn, seedMissing: 0, days);
        return new Scene(world, clock, farm, home, members.First(m => Age(world, m) is >= 20 and < 50), child);
    }

    private static List<Workplace> Farms(WorldState world) =>
        [.. world.Workplaces.Where(w => w.LocationType.Id == CropSystem.DefaultFarmLocationTypeId).OrderBy(w => w.Id.Value)];

    private static void Confine(WorldState world, Npc npc) => world.AddInfection(
        new LivingWorld.Domain.Health.Infection(npc.Id, 1, Now(world) + 500) { Symptomatic = true, Bedridden = true });

    [Fact]
    public void The_small_child_and_the_bedridden_never_walk_to_the_granary_and_someone_of_the_house_goes_for_them()
    {
        var s = Village();
        s.Child.SetHunger(5, Now(s.World));
        Assert.Null(DearthKitchen.Calls(s.World, s.Child, Now(s.World)));
        Assert.Equal(s.Farm.Location, DearthKitchen.Calls(s.World, s.Grown, Now(s.World))!.Value.Cell); // sem fome, vai pela criança

        s.Grown.SetHunger(5, Now(s.World));
        Confine(s.World, s.Grown);
        Assert.Null(DearthKitchen.Calls(s.World, s.Grown, Now(s.World)));
    }

    [Fact]
    public void The_hungry_child_alone_at_home_stays_there_through_the_day()
    {
        var s = Village();
        foreach (var id in s.Home.Members.ToList())
            if (id != s.Child.Id) { s.Home.RemoveMember(id); s.World.FindNpc(id)!.LeaveHousehold(s.World.CurrentDate); }
        s.Child.SetHunger(5, Now(s.World));
        for (int h = 0; h < 24; h++)
        {
            s.Clock.Run(s.World, 1);
            Assert.NotEqual(s.Farm.Location, s.Child.CurrentLocation);
            Assert.False(s.Child is { CurrentAction: ActionType.Travel, TravelPurpose: ActionType.Eat }, $"hora {h}");
        }
    }

    [Fact]
    public void The_meal_carried_home_goes_into_the_mouth_that_waited_and_never_into_the_pantry()
    {
        var s = Village();
        s.Child.SetHunger(5, Now(s.World));
        s.Grown.MoveTo(s.Farm.Location, Now(s.World));
        Assert.True(DearthKitchen.TryServe(s.World, s.Grown, Now(s.World)));
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(s.World)); // salvar no meio do caminho não perde a refeição
        Assert.Equal(WorldSnapshot.CanonicalHash(s.World), WorldSnapshot.CanonicalHash(copy));
        Assert.Equal(1, copy.Dearth!.InHands(s.Grown.Id.Value));
        Assert.Equal((s.Home.Location, null), DearthKitchen.Calls(s.World, s.Grown, Now(s.World))!.Value);

        s.Grown.MoveTo(s.Home.Location, Now(s.World));
        DearthKitchen.Deliver(s.World, s.Grown, s.Home, Now(s.World));

        Assert.True(s.Child.HungerAt(Now(s.World)) > 30);
        Assert.Equal(0, Pantry(s.World, s.Home));
        Assert.Equal(0, s.World.Invention!.CarriedQuantity(s.Grown.Id.Value, Food(s.World).Id));
        Assert.Null(s.World.Dearth!.Hands);
    }

    [Fact]
    public void Who_carries_his_own_lunch_keeps_working()
    {
        var s = Village();
        s.Child.SetHunger(5, Now(s.World));
        s.Home.Deposit(Food(s.World), 40); // despensa cheia
        s.World.Invention!.Carry(s.Grown.Id.Value, Food(s.World).Id, 1);
        s.Grown.MoveTo(s.Farm.Location, Now(s.World));
        Assert.Null(DearthKitchen.Calls(s.World, s.Grown, Now(s.World)));

        s.Home.Withdraw(Food(s.World), 40); // e com a despensa vazia o almoço continua sendo dele: não veio da panela
        Assert.Null(DearthKitchen.Calls(s.World, s.Grown, Now(s.World)));
    }

    /// <summary>Quem leva a água de um vizinho sente fome no caminho: aonde chega primeiro.</summary>
    private static bool WaterFirst(int hunger)
    {
        var s = Village();
        var world = s.World;
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var other = world.Households.Where(h => h.Id != s.Home.Id && !h.IsEmpty && !h.IsHomeless && h.City == s.Home.City && h.Location != s.Home.Location
            && h.Location != s.Farm.Location)
            .OrderByDescending(h => Math.Abs(h.Location.X - s.Home.Location.X) + Math.Abs(h.Location.Y - s.Home.Location.Y)).ThenBy(h => h.Id.Value).First();
        other.Withdraw(water, other.Stock.GetValueOrDefault(water));
        world.Invention!.Carry(s.Grown.Id.Value, water.Id, 5);
        world.EncounterBook.Add(new Encounter
        {
            Kind = EncounterKind.WaterAid,
            Actor = s.Grown.Id.Value,
            House = other.Id.Value,
            Units = 5,
            Stage = EncounterStage.Carrying,
            CreatedTick = Now(world),
            DueTick = Now(world) + 72,
            Urgent = true,
        });
        s.Grown.SetHunger(hunger, Now(world));
        s.Grown.SetThirst(100, Now(world));
        s.Grown.SetSleep(100, Now(world));
        for (int h = 0; h < 24; h++)
        {
            s.Clock.Run(world, 1);
            if (other.Stock.GetValueOrDefault(water) > 0 || s.Grown.CurrentLocation == other.Location) return true;
            if (s.Grown.CurrentLocation == s.Farm.Location) return false;
        }
        throw new InvalidOperationException("não chegou a lugar nenhum em um dia");
    }

    [Fact]
    public void The_water_for_the_neighbour_is_delivered_before_the_kitchen_unless_hunger_is_at_the_edge_of_death()
    {
        Assert.True(WaterFirst(hunger: 30)); // fome 70: segue
        Assert.False(WaterFirst(hunger: 3)); // fome 97: a panela primeiro
    }

    [Fact]
    public void The_client_shows_the_granary_as_the_target_of_who_walks_to_eat_there()
    {
        var s = Village();
        s.Grown.SetHunger(5, Now(s.World));
        s.Grown.SetTravelPurpose(ActionType.Eat);
        s.Grown.SetCurrentAction(ActionType.Travel, Now(s.World));
        var market = MarketIndex.BuildForTick(s.World);
        Assert.Equal(s.Farm.Location, BehaviorDecisionSystem.TravelDestinationFor(s.World, s.Grown, market));
        Assert.Equal($"workplace:{s.Farm.Id.Value}", BehaviorDecisionSystem.TravelIntentTargetFor(s.World, s.Grown, market));
    }

    [Fact]
    public void Nobody_knows_from_home_that_the_pot_is_over_and_who_finds_out_tells_the_family()
    {
        var s = Village(barn: 100); // uma refeição só
        s.World.CurrentDate = s.World.CurrentDate.AddHours(DearthRules.Default.Kitchen!.RollHours); // depois do rol: é de quem vier
        s.Grown.SetHunger(5, Now(s.World));
        var other = s.World.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => n.City == s.Farm.City && n.Household != s.Home.Id && DearthKitchen.CanGo(s.World, n));
        other.MoveTo(s.Farm.Location, Now(s.World));
        other.SetHunger(5, Now(s.World));
        Assert.True(DearthKitchen.TryServe(s.World, other, Now(s.World)));

        Assert.Equal(s.Farm.Location, DearthKitchen.Calls(s.World, s.Grown, Now(s.World))!.Value.Cell); // acabou, e ele não sabe
        s.Grown.MoveTo(s.Farm.Location, Now(s.World));
        Assert.False(DearthKitchen.TryServe(s.World, s.Grown, Now(s.World)));
        Assert.Null(DearthKitchen.Calls(s.World, s.Grown, Now(s.World)));

        var kin = s.World.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => n.Household != s.Home.Id && n.Id != other.Id && DearthKitchen.CanGo(s.World, n));
        s.World.FindHousehold(kin.Household!.Value)!.RemoveMember(kin.Id);
        s.Home.AddMember(kin.Id);
        kin.JoinHousehold(s.Home.Id);
        kin.MoveTo(s.Home.Location, Now(s.World));
        kin.SetHunger(5, Now(s.World));
        DearthKitchen.Hears(s.World, kin);
        Assert.NotNull(DearthKitchen.Calls(s.World, kin, Now(s.World))); // ainda não se viram
        s.Grown.MoveTo(s.Home.Location, Now(s.World));
        DearthKitchen.Hears(s.World, kin);
        Assert.Null(DearthKitchen.Calls(s.World, kin, Now(s.World)));

        DearthKitchen.Open(s.World, s.Farm, rationing: true, cityBarn: 200_000, seedMissing: 0, days: 100); // no dia seguinte há panela nova
        Assert.NotNull(DearthKitchen.Calls(s.World, kin, Now(s.World)));
    }

    /// <summary>#176: o peixe fresco também é comida. A casa que o tem não vai à panela, e quem traz a refeição de outro come o peixe que leva.</summary>
    [Fact]
    public void Fresh_fish_counts_as_food_in_the_house_and_the_meal_in_hand_stays_for_who_waits()
    {
        var s = Village();
        s.World.UseInvention(new LivingWorld.Domain.Invention.CargoRules().ApplyTo(ScenarioRunner.DefaultInventionRules));
        var fish = new ResourceType(s.World.EconomyRules.FreshFoodResourceId);
        Assert.True(fish.Id > 0);
        Assert.True(DearthKitchen.InNeed(s.World, s.Home));
        s.Home.Deposit(fish, 5);
        Assert.False(DearthKitchen.InNeed(s.World, s.Home));
        s.Home.Withdraw(fish, 5);

        s.Child.SetHunger(5, Now(s.World));
        s.Grown.MoveTo(s.Farm.Location, Now(s.World));
        Assert.True(DearthKitchen.TryServe(s.World, s.Grown, Now(s.World)));
        long pot = s.World.Invention!.CarriedQuantity(s.Grown.Id.Value, Food(s.World).Id);
        Assert.True(pot > 0);
        s.Grown.SetHunger(5, Now(s.World));
        Assert.False(LivingWorld.Simulation.Invention.PersonalCarry.PackServes(s.World, s.Grown, Now(s.World), 50));
        s.World.Invention.Carry(s.Grown.Id.Value, fish.Id, 1);
        Assert.True(LivingWorld.Simulation.Invention.PersonalCarry.PackServes(s.World, s.Grown, Now(s.World), 50));
        Assert.True(LivingWorld.Simulation.Invention.PersonalCarry.ConsumeFromPack(s.World, s.Grown, Now(s.World), 50));
        Assert.Equal(0, s.World.Invention.CarriedQuantity(s.Grown.Id.Value, fish.Id));
        Assert.Equal(pot, s.World.Invention.CarriedQuantity(s.Grown.Id.Value, Food(s.World).Id));
    }

    [Fact]
    public void The_pot_never_takes_more_than_the_ration_of_the_day()
    {
        var s = Village();
        // 190 / 100 dias: a ração do dia é 1; a fatia (1,52) arredondada para cima seria 2
        Assert.Equal(1, DearthKitchen.Open(s.World, s.Farm, rationing: true, cityBarn: 190, seedMissing: 0, days: 100));
    }

    [Fact]
    public void Several_farms_of_a_town_do_not_open_several_pots_for_the_same_mouths()
    {
        var s = Village(barn: 1_000_000, days: 1);
        s.World.AddWorkplace(new Workplace(s.World.NextWorkplaceIdAndAdvance(), s.Farm.LocationType, s.Home.Location, maxVacancies: 10,
            employees: [], new Dictionary<ResourceType, long>(), new Money(0), new Dictionary<ResourceType, long>(), s.Farm.City));
        var farms = Farms(s.World).Where(f => f.City == s.Farm.City).ToList();
        Assert.Equal(2, farms.Count);
        long needy = s.World.Households.Where(h => h.City == s.Farm.City && DearthKitchen.InNeed(s.World, h)).Sum(h => (long)h.Members.Count);
        long total = farms.Sum(f => DearthKitchen.Open(s.World, f, rationing: true, cityBarn: 1_000_000, seedMissing: 0, days: 1));
        Assert.Equal((long)Math.Ceiling(needy * DearthRules.Default.Kitchen!.MealsPerMouth), total);
        long again = farms.Sum(f => DearthKitchen.Open(s.World, f, rationing: true, cityBarn: 1_000_000, seedMissing: 0, days: 1));
        Assert.Equal(total, again); // e no dia seguinte abre de novo

        // com as duas panelas curtas, as duas listas chamam bocas diferentes, todo dia tantas quantas refeições há
        for (int day = 0; day < 3; day++)
        {
            long meals = farms.Sum(f => DearthKitchen.Open(s.World, f, rationing: true, cityBarn: 1_000, seedMissing: 0, days: 100));
            Assert.Equal(16, meals);
            Assert.Equal(16, s.World.Dearth!.Roll!.Count);
            Assert.All(farms, f => Assert.Equal(8, s.World.Dearth.Roll.Count(r => r.Workplace == f.Id.Value)));
        }
    }

    /// <summary>#165 com a #191: quem está preso não pode ir à panela. Chamado, o prato dele ficaria parado; ele come de quem o guarda ou sai sob palavra.</summary>
    [Fact]
    public void Who_is_in_jail_is_not_called_to_the_pot_and_goes_back_to_it_when_let_out()
    {
        var s = Village(barn: 1_000, days: 100); // oito refeições por dia para a vila toda
        var world = s.World;
        long today = Now(world);
        var roll = world.Dearth!.Roll!.Select(r => r.Npc).ToList();
        Assert.Equal(8, roll.Count);
        var jailed = world.FindNpc(new NpcId(roll[0]))!;
        var square = world.FindActiveCity(jailed.City)!.Location;
        CourtCustody.Put(world, jailed, CustodyKind.Sentence, 0, square, today + 500, today);

        DearthKitchen.Open(world, s.Farm, rationing: true, 1_000, seedMissing: 0, days: 100);
        Assert.False(world.Dearth.OnRoll(jailed.Id.Value));
        Assert.Equal(8, world.Dearth.Roll!.Count); // a vez dele passa a outro: os oito pratos têm dono
        Assert.False(DearthKitchen.CanGo(world, jailed));

        jailed.SetHunger(5, today);
        CourtCustody.Hold(world, jailed, today);
        Assert.True(world.Crime!.Court!.CustodyOf(jailed.Id.Value)!.Unfed); // sem despensa, parente nem banca: a corte o solta sob palavra no dia seguinte

        world.Crime.Court.Custody.Clear();
        DearthKitchen.Open(world, s.Farm, rationing: true, 1_000, seedMissing: 0, days: 100);
        Assert.True(world.Dearth.OnRoll(jailed.Id.Value));
    }

    /// <summary>#164 com a #191: o sequestrado come do que o sequestrador lhe dá; o prato dele não fica parado na panela.</summary>
    [Fact]
    public void The_kidnapped_are_not_called_to_the_pot_and_go_back_to_it_when_free()
    {
        var s = Village(barn: 1_000, days: 100);
        var world = s.World;
        var taken = world.FindNpc(new NpcId(world.Dearth!.Roll!.First().Npc))!;
        world.Crime!.Captives = [new Captivity { Victim = taken.Id.Value, Offender = s.Grown.Id.Value }];

        DearthKitchen.Open(world, s.Farm, rationing: true, 1_000, seedMissing: 0, days: 100);
        Assert.False(world.Dearth.OnRoll(taken.Id.Value));
        Assert.Equal(8, world.Dearth.Roll!.Count); // a vez passa a outro
        Assert.False(DearthKitchen.CanGo(world, taken));

        world.Crime.Captives = null;
        DearthKitchen.Open(world, s.Farm, rationing: true, 1_000, seedMissing: 0, days: 100);
        Assert.True(world.Dearth.OnRoll(taken.Id.Value));
    }

    [Fact]
    public void The_outlaw_hidden_at_home_does_not_go_out_for_food_and_someone_of_the_house_brings_it()
    {
        var s = Village();
        var kin = s.World.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => n.Household != s.Home.Id && DearthKitchen.CanGo(s.World, n));
        s.World.FindHousehold(kin.Household!.Value)!.RemoveMember(kin.Id);
        s.Home.AddMember(kin.Id);
        kin.JoinHousehold(s.Home.Id);
        kin.MoveTo(s.Home.Location, Now(s.World));
        kin.SetHunger(5, Now(s.World));
        CourtCustody.Put(s.World, kin, CustodyKind.Hidden, 0, s.Home.Location, null, Now(s.World));
        Assert.Null(DearthKitchen.Calls(s.World, kin, Now(s.World)));
        Assert.NotNull(DearthKitchen.Calls(s.World, s.Grown, Now(s.World))); // sem fome, vai por ele

        s.Grown.MoveTo(s.Farm.Location, Now(s.World));
        Assert.True(DearthKitchen.TryServe(s.World, s.Grown, Now(s.World)));
        s.Grown.MoveTo(s.Home.Location, Now(s.World));
        DearthKitchen.Deliver(s.World, s.Grown, s.Home, Now(s.World));
        Assert.True(kin.HungerAt(Now(s.World)) > 5);
    }

    [Fact]
    public void When_the_pot_is_short_the_roll_calls_first_who_has_gone_longest_without_and_everybody_eats_in_turn()
    {
        var s = Village(barn: 1_000, days: 100); // oito refeições por dia para a vila toda
        var world = s.World;
        var able = world.AliveNpcIndex.Alive.Where(n => n.City == s.Farm.City && DearthKitchen.CanGo(world, n)).OrderBy(n => n.Id.Value).ToList();
        var ate = new HashSet<long>();
        int days = 0;
        for (; days < 60 && !able.All(n => ate.Contains(n.Id.Value)); days++)
        {
            var today = new HashSet<long>();
            foreach (var n in world.AliveNpcIndex.Alive) n.SetHunger(5, Now(world));
            foreach (var n in able) // sempre na mesma ordem de chegada: sem o rol comeriam todo dia os mesmos oito
            {
                n.MoveTo(s.Farm.Location, Now(world));
                DearthKitchen.TryServe(world, n, Now(world));
                if (world.Dearth!.InHands(n.Id.Value) == 0) continue;
                var home = world.FindHousehold(n.Household!.Value)!;
                n.MoveTo(home.Location, Now(world));
                DearthKitchen.Deliver(world, n, home, Now(world));
            }
            foreach (var f in world.Dearth!.Fed!) if (f.Tick == Now(world)) today.Add(f.Npc);
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
            DearthKitchen.Open(world, s.Farm, rationing: true, 1_000, seedMissing: 0, 100);
            Assert.DoesNotContain(world.Dearth!.Roll!, r => today.Contains(r.Npc) && able.Any(n => n.Id.Value == r.Npc));
            ate.UnionWith(today);
        }
        Assert.True(able.All(n => ate.Contains(n.Id.Value)), $"{ate.Count} bocas em {days} dias");
    }

    [Fact]
    public void Who_is_not_on_the_roll_waits_for_the_leftovers_and_a_thief_finds_no_loose_plate_meanwhile()
    {
        var s = Village(barn: 1_000, days: 100);
        var book = s.World.Dearth!;
        Assert.Equal(8, book.Roll!.Count); // 1.000 de grão em 100 dias, quatro quintos na panela
        var other = s.World.AliveNpcIndex.Alive.First(n => n.City == s.Farm.City && DearthKitchen.CanGo(s.World, n) && !book.OnRoll(n.Id.Value));
        other.MoveTo(s.Farm.Location, Now(s.World));
        other.SetHunger(5, Now(s.World));
        Assert.Null(DearthKitchen.Calls(s.World, other, Now(s.World)));
        Assert.False(DearthKitchen.TryServe(s.World, other, Now(s.World)));
        Assert.Empty(DearthKitchen.WithFoodOut(s.World, s.Farm.City));

        s.World.CurrentDate = s.World.CurrentDate.AddHours(DearthRules.Default.Kitchen!.RollHours);
        Assert.Single(DearthKitchen.WithFoodOut(s.World, s.Farm.City));
        Assert.True(DearthKitchen.TryServe(s.World, other, Now(s.World)));
    }

    [Fact]
    public void Whoever_carries_the_childs_meal_does_not_eat_it_on_the_way_even_starving()
    {
        var s = Village();
        s.Child.SetHunger(5, Now(s.World));
        s.Grown.MoveTo(s.Farm.Location, Now(s.World));
        Assert.True(DearthKitchen.TryServe(s.World, s.Grown, Now(s.World)));
        s.Grown.SetHunger(1, Now(s.World));
        Assert.False(LivingWorld.Simulation.Invention.PersonalCarry.ConsumeFromPack(s.World, s.Grown, Now(s.World), 50));
        Assert.Equal(1, s.World.Invention!.CarriedQuantity(s.Grown.Id.Value, Food(s.World).Id));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)] // #1014: em qualquer mundo
    public void Who_stands_thirsty_at_a_stall_without_water_goes_to_the_spring_instead_of_waiting(bool rule, bool goes)
    {
        var s = Village();
        var world = s.World;
        if (!rule) world.UseDearth(new DearthRules());
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        if (s.Farm.Stock.GetValueOrDefault(water) is > 0 and var stock) s.Farm.Withdraw(water, stock);
        if (s.Home.Stock.GetValueOrDefault(water) is > 0 and var pot) s.Home.Withdraw(water, pot);
        s.Farm.SetPrice(water, 1);
        s.Grown.CreditWallet(new Money(50));
        s.Grown.MoveTo(s.Farm.Location, Now(world));
        s.Grown.SetThirst(12, Now(world));
        s.Clock.Run(world, 2);
        Assert.Equal(goes, world.Invention!.WaterTripIndex(s.Grown.Id.Value) >= 0);
    }
}
