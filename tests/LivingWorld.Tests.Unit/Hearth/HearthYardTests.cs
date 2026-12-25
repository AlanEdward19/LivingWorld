using LivingWorld.Domain.Hearth;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hearth;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Hearth;

/// <summary>#189: a gente da lenha — o pátio abre com lenheiros, contrata pela estação e não pelo frio de hoje, e quem falta por frio não muda a turma dos outros.</summary>
public sealed class HearthYardTests
{
    private const int DayHours = 24;
    private static readonly HearthRules Rules = HearthRules.Default;

    [Fact]
    public void A_winter_village_opens_with_the_woodcutters_the_days_wood_asks_for()
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 200).World;
        var yard = world.Workplaces.Single(w => w.LocationType.Id == Rules.Yard.LocationTypeId);
        double need = world.Hearth!.City(yard.City.Value)!.DailyNeedMilli / 1000.0;

        Assert.True(need > 0, "janeiro pede lenha");
        Assert.InRange(yard.Employees.Count, 1, (int)Math.Ceiling(need / Rules.Yard.UnitsPerWorkerDay));
        Assert.All(yard.Employees, id =>
        {
            var npc = world.Npcs.Single(n => n.Id == id);
            Assert.Equal((yard.Id, Rules.Yard.ProfessionId), (npc.Employer!.Value, npc.Profession.Id));
        });
    }

    [Fact]
    public void One_bitter_day_barely_moves_the_order_the_yard_hires_by()
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 60).World;
        var clock = new WorldClock(ScenarioRunner.DefaultSystems().Where(s => s.Name is "climate-year" or "weather" or HearthSystem.SystemName).ToList());
        clock.Run(world, 5 * DayHours);
        var city = world.Hearth!.Cities[0];
        long before = HearthWorkshop.OrderBook(world, world.Workplaces[0].City), order = city.OrderUnits;
        foreach (var house in world.Households)
            if (house.Stock.GetValueOrDefault(new(Rules.FuelResourceId)) is > 0 and var units) house.Withdraw(new(Rules.FuelResourceId), units);
        clock.Run(world, DayHours);

        long today = city.OrderUnits - order, season = HearthWorkshop.OrderBook(world, world.Workplaces[0].City) - before;
        Assert.True(today > 0, $"as casas vazias encomendam mais ({today})");
        Assert.True(season <= today / 10 + city.OrderUnits / 20, $"a estação mudou {season} por um dia que mudou {today}");
    }

    /// <summary>Metade falta a cada dia, e nunca a mesma: com a regra, só se conhece quem é da turma (até 8 lugares na lista da oficina).
    /// Controle: sem a regra a turma é a dos presentes e se conhece gente de mais longe.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_stays_home_does_not_give_the_others_new_workmates(bool hearth)
    {
        var world = ScenarioRunner.Create(3, initialPopulation: 300, hearthRules: hearth ? null : HearthRules.Disabled).World;
        var farm = world.Workplaces.First(w => w.LocationType.Id == 1);
        foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.Employer is null && n.AgeYears(world.CurrentDate) >= 18).OrderBy(n => n.Id.Value).Take(100).ToList())
            if (farm.Hire(npc.Id).IsSuccess) npc.Hire(farm.Id);
        var roster = farm.Employees.OrderBy(id => id.Value).ToList();
        Assert.True(roster.Count > 60, $"{roster.Count} na lista");
        var before = world.Relationships.Keys.ToHashSet();
        var away = world.Households.First(h => !h.IsHomeless).Location;
        var clock = new WorldClock([new RelationshipSystem()]);
        for (int day = 0; day < 10; day++)
        {
            for (int i = 0; i < roster.Count; i++)
                world.Npcs.Single(n => n.Id == roster[i]).MoveTo((i * 7 + day * 3) % 10 < 5 ? farm.Location : away, world.CurrentDate.TotalHours);
            clock.Run(world, DayHours);
        }

        int crew = world.FamilyRules.Bonds!.WorkCrewSize;
        int Far(NpcId a, NpcId b)
        {
            int apart = Math.Abs(roster.IndexOf(a) - roster.IndexOf(b));
            return Math.Min(apart, roster.Count - apart);
        }

        var met = world.Relationships.Keys.Where(k => !before.Contains(k) && roster.Contains(k.From) && roster.Contains(k.To)
            && world.Npcs.Single(n => n.Id == k.From).Household != world.Npcs.Single(n => n.Id == k.To).Household).ToList();
        Assert.NotEmpty(met);
        Assert.Equal(hearth, met.All(k => Far(k.From, k.To) <= crew / 2 + 1));
    }

    /// <summary>Quem está sob comando do jogador não é mandado à mata nem paga a lenha; sem comando, a casa volta a contar com ele.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_house_does_not_send_to_the_woods_a_body_the_player_commands(bool commanded)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 40).World;
        foreach (var npc in world.Npcs)
        {
            npc.TryDebitWallet(npc.Wallet);
            npc.SetControlledAction(commanded ? LivingWorld.Domain.Behavior.ActionType.Idle : null);
        }
        foreach (var house in world.Households)
            if (house.Stock.GetValueOrDefault(new(Rules.FuelResourceId)) is > 0 and var units) house.Withdraw(new(Rules.FuelResourceId), units);
        foreach (var house in world.Hearth!.Houses) house.EmberMilli = 0;
        int sent = 0;
        var clock = new WorldClock(ScenarioRunner.DefaultSystems().Where(s => s.Name is "climate-year" or "weather" or HearthSystem.SystemName).ToList());
        for (int day = 0; day < 3; day++)
        {
            clock.Run(world, DayHours);
            sent += world.Hearth.Houses.Count(h => h.GatherDay >= 0);
        }

        Assert.Equal(commanded, sent == 0);
    }

    /// <summary>Quem está preso não cata lenha para a casa; quem tem trato por dia (#172) só vai se não há outro livre.</summary>
    [Fact]
    public void The_woods_are_for_who_is_free_not_for_the_jailed_nor_for_who_works_by_the_day()
    {
        var world = ScenarioRunner.Create(1).World;
        foreach (var npc in world.Npcs)
        {
            npc.TryDebitWallet(npc.Wallet);
            npc.Fire();
        }
        foreach (var house in world.Households)
            if (house.Stock.GetValueOrDefault(new(Rules.FuelResourceId)) is > 0 and var units) house.Withdraw(new(Rules.FuelResourceId), units);
        foreach (var house in world.Hearth!.Houses) house.EmberMilli = 0;
        // em cada casa com dois adultos o primeiro tem trato ou está preso; em cada casa de um só, ele está preso
        var kept = new HashSet<long>();
        var alone = new HashSet<long>();
        bool jail = false;
        long now = world.CurrentDate.TotalHours;
        foreach (var house in world.Households)
        {
            var grown = house.Members.Select(id => world.Npcs.First(n => n.Id == id)).Where(n => n.IsAlive && n.PregnantUntil is null
                && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Adult).ToList();
            if (grown.Count == 0) continue;
            if (grown.Count == 1) alone.Add(house.Id.Value);
            kept.Add(grown[0].Id.Value);
            if (jail || grown.Count == 1)
                LivingWorld.Simulation.Crime.CourtCustody.Put(world, grown[0], LivingWorld.Simulation.Crime.CustodyKind.Sentence, 1, world.FindActiveCity(grown[0].City)!.Location, now + 90 * DayHours, now);
            else
                world.DayLabourBook.Add(new() { Npc = grown[0].Id.Value, Payer = house.Id.Value, UntilTick = now + 90 * DayHours });
            jail = !jail;
        }
        Assert.True(kept.Count - alone.Count >= 6);
        var sent = new List<(long House, long Npc)>();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems().Where(s => s.Name is "climate-year" or "weather" or HearthSystem.SystemName).ToList());
        for (int day = 0; day < 5; day++)
        {
            clock.Run(world, DayHours);
            sent.AddRange(world.Hearth.Houses.Where(h => h.GatherDay >= 0).Select(h => (h.Household, h.Gatherer)));
        }

        Assert.NotEmpty(sent);
        Assert.DoesNotContain(sent, s => kept.Contains(s.Npc) || alone.Contains(s.House));
    }

    /// <summary>O lenheiro é gente do campo no frio: o pátio não conta como ofício que sustenta uma casa sem terra, e a forja conta.</summary>
    [Theory]
    [InlineData(3, false)]
    [InlineData(2, true)]
    public void Cutting_wood_in_the_cold_is_not_a_trade_to_marry_on(int trade, bool craft)
    {
        var world = ScenarioRunner.Create(1).World;
        var hand = world.Npcs.First(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 40);
        if (hand.Employer is { } old) world.Workplaces.First(w => w.Id == old).Fire(hand.Id);
        hand.Fire();
        var shop = world.Workplaces.First(w => w.LocationType.Id == trade);
        Assert.True(shop.Hire(hand.Id).IsSuccess);
        hand.Hire(shop.Id);
        hand.ChangeTrade(new LivingWorld.Domain.Population.ProfessionType(trade), world.CurrentDate.TotalHours);

        Assert.Equal(craft, LivingWorld.Simulation.Population.Family.Holdings.HasCraft(world, hand));
    }

    /// <summary>A mata é comum: o que o pátio junta acima da reserva é de quem cortou. Sem turma, ou em outra oficina da cidade, vai para o tesouro.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_surplus_of_the_yard_belongs_to_the_crew_and_not_to_the_city(bool yard, bool manned)
    {
        var world = ScenarioRunner.Create(1).World;
        var shop = world.Workplaces.First(w => w.LocationType.Id == (yard ? Rules.Yard.LocationTypeId : 1));
        Assert.Null(shop.Owner);
        var crew = shop.Employees.Select(id => world.Npcs.First(n => n.Id == id)).ToList();
        if (!yard && crew.Count == 0)
        {
            var hand = world.Npcs.First(n => n.IsAlive && n.Employer is null);
            Assert.True(shop.Hire(hand.Id).IsSuccess);
            hand.Hire(shop.Id);
            crew.Add(hand);
        }
        if (!manned)
            foreach (var npc in crew)
            {
                shop.Fire(npc.Id);
                npc.Fire();
            }
        Assert.NotEmpty(crew);
        foreach (var other in world.Workplaces) other.TryDebitTreasury(other.Treasury); // só esta oficina tem o que distribuir
        shop.CreditTreasury(new(200_000));
        var city = world.Cities.First(c => c.Id == shop.City);
        city.TryDebitTreasury(city.Treasury); // nem a cidade cobre a falta das outras
        long Purse() => crew.Sum(n => n.Wallet.Amount);
        long All() => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);
        var (purse, treasury, all) = (Purse(), city.Treasury.Amount, All());

        new LivingWorld.Simulation.Economy.Labor.OwnerDrawSystem().Tick(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler));

        bool toCrew = yard && manned;
        Assert.Equal(toCrew, Purse() > purse);
        Assert.Equal(!toCrew, city.Treasury.Amount > treasury);
        Assert.Equal(all, All()); // nenhuma moeda nasce nem some
    }
}
