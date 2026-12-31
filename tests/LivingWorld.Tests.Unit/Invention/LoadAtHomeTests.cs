using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#1228: a carga da obra e do frete não prende a pessoa: quem sai de casa para outra coisa a deixa ali e a retoma quando sai para o
/// trabalho. Antes, quem morava só ia e vinha da fonte sem trazer água até morrer de fome com dinheiro no bolso.</summary>
public class LoadAtHomeTests
{
    private static readonly ResourceType Timber = new(3);

    private sealed class NoSink : IWorldEventSink { public void Record(WorldEvent evt) { } }

    private static InventionRules Rules(bool setsDown) =>
        new CargoRules { SetsLoadDown = setsDown ? null : false }.ApplyTo(ScenarioRunner.DefaultInventionRules) with { Haul = new HaulRules() };

    /// <summary>Um adulto em casa, a casa longe da fonte, com três unidades do material de uma obra nas mãos.</summary>
    private static (WorldState World, WorldClock Clock, Npc Npc, Household Home) Loaded(bool setsDown = true, ulong seed = 18)
    {
        // #168: o jornal da obra atrai menos quem tem reserva em casa; com a moeda do começo repartida, esta gente tem poupança e não entra na turma
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: Rules(setsDown),
            economyRules: ScenarioRunner.DefaultEconomyRules with { InitialCoin = null });
        var npc = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20 && n.Household is { } h
                && world.FindHousehold(h) is { IsHomeless: false } home && WaterFetch.SourceFor(world, home.Location) is { } s && s.Cell != home.Location)
            .OrderBy(n => n.Id.Value).First();
        var place = world.FindHousehold(npc.Household!.Value)!;
        npc.MoveTo(place.Location, world.CurrentDate.TotalHours);
        Assert.True(Hands.PickUp(world, npc, Timber, 3, 3, Hands.Work).IsSuccess);
        return (world, clock, npc, place);
    }

    private static void Leave(WorldState world, Npc npc, ActionType? purpose)
    {
        npc.SetTravelPurpose(purpose);
        npc.SetCurrentAction(ActionType.Travel, world.CurrentDate.TotalHours);
        BehaviorDecisionSystem.PackOnDeparture(world, npc, MarketIndex.BuildForTick(world), world.CurrentDate.TotalHours);
    }

    [Fact]
    public void Leaving_home_for_the_market_the_load_stays_and_the_body_can_carry_again()
    {
        var (world, _, npc, home) = Loaded();
        long full = WaterFetch.RoomForWater(world, npc, home), weight = world.Invention!.CarriedGrams(npc.Id.Value, world.InventionRules!);
        Assert.True(weight > 0);

        Leave(world, npc, ActionType.Buy);

        Assert.False(Hands.Busy(world, npc));
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.True(WaterFetch.RoomForWater(world, npc, home) > full);
        Assert.DoesNotContain(LivingWorld.Simulation.Cities.Queries.NpcPackView.Of(world, npc)?.Contents ?? [], c => c.ResourceId == Timber.Id);
    }

    [Fact]
    public void Leaving_home_without_the_rule_the_load_goes_everywhere()
    {
        var (world, _, npc, home) = Loaded(setsDown: false);
        Leave(world, npc, ActionType.Buy);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));
        Assert.Equal(0, WaterFetch.RoomForWater(world, npc, home));
    }

    [Fact]
    public void Leaving_home_for_work_the_same_load_goes_back_to_the_hands()
    {
        var (world, _, npc, _) = Loaded();
        var work = world.Workplaces.First(w => !w.Closed && w.City == npc.City && w.Location != npc.CurrentLocation);
        work.Hire(npc.Id);
        npc.Hire(work.Id);
        Leave(world, npc, ActionType.Buy);
        Assert.False(Hands.Busy(world, npc));
        Leave(world, npc, ActionType.Work);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));
        Assert.Equal(Hands.Work, Hands.OwnerOf(world, npc));
        Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void House_of_someone_alone_with_a_load_has_water_and_without_the_rule_it_stays_dry()
    {
        // seis vilas somadas: em algumas a carga é entregue em dois dias mesmo sem a regra, e uma só não diz nada
        var arms = ParallelSeeds.Map(11, 16, seed => (With: DryHours(true, seed), Without: DryHours(false, seed)));
        Assert.True(arms.Sum(a => a.With) * 4 < arms.Sum(a => a.Without), string.Join(" ", arms.Select(a => $"{a.With}/{a.Without}")));
    }

    private static int DryHours(bool setsDown, ulong seed)
    {
        var (world, clock, npc, home) = Loaded(setsDown, seed);
        foreach (var id in home.Members.Where(m => m != npc.Id).ToList())
        {
            home.RemoveMember(id);
            world.FindNpc(id)!.LeaveHousehold(world.CurrentDate);
        }
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        home.Withdraw(water, home.Stock.GetValueOrDefault(water));
        npc.TryDebitWallet(npc.Wallet); // sem moeda, a água só vem da fonte: a compra do dia na feira encobria a regra
        int dry = 0;
        for (int h = 0; h < 20 * 24 && npc.IsAlive; h++)
        {
            clock.Run(world, 1);
            if (WaterFetch.PotWater(world, home) <= 0) dry++;
        }
        return dry;
    }

    [Fact]
    public void Queue_work_that_ends_gives_back_to_the_square_what_was_on_the_way_or_left_at_home()
    {
        foreach (bool leftAtHome in new[] { false, true })
        {
            var (world, _, npc, _) = Loaded();
            var city = world.FindCity(npc.City)!;
            if (leftAtHome) Leave(world, npc, ActionType.Buy);
            var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
            { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
            long before = city.Stock.GetValueOrDefault(Timber);

            ConstructionWorks.ReturnLeftover(city, project, world);

            Assert.Equal(before + 3, city.Stock.GetValueOrDefault(Timber));
            Assert.False(Hands.Busy(world, npc));
            Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
            Assert.Null(project.Hauls);
        }
    }

    [Fact]
    public void Queue_work_waits_for_the_load_left_at_home_instead_of_losing_the_trip()
    {
        var (world, _, npc, _) = Loaded();
        var city = world.FindCity(npc.City)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
        var recipe = BuildingRecipe.Create(new Dictionary<ResourceType, long> { [Timber] = 3 }, 6, 4).Value!;
        var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
        { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(new CellCoord(project.SiteX, project.SiteY), world.CurrentDate.TotalHours);
        QueueHaul.Tick(world, ctx, city, project, recipe);
        Assert.Single(project.Hauls!);
        Hands.Lift(world, npc);
        QueueHaul.Tick(world, ctx, city, project, recipe);
        Assert.Equal(3, project.MaterialOnSite![Timber.Id]);
        Assert.Null(project.Hauls);
    }

    [Fact]
    public void Freight_left_at_home_stays_in_the_books_and_is_not_dropped_nor_delivered_from_afar()
    {
        var (world, _, npc, _) = Loaded();
        Hands.Take(world, npc);
        var shop = world.Workplaces.First(w => !w.Closed && w.City == npc.City && w.Location != npc.CurrentLocation);
        shop.Hire(npc.Id);
        npc.Hire(shop.Id);
        Assert.True(Hands.PickUp(world, npc, Timber, 2, 2, Hands.Freight).IsSuccess);
        long total = world.Invention!.CarriedTotal(Timber.Id), stock = shop.Stock.GetValueOrDefault(Timber);
        world.Invention.FreightOrders = [new FreightOrder(1, Timber.Id, 2, shop.Id.Value, shop.Id.Value, npc.City, npc.Id.Value, true, world.CurrentDate.TotalHours)];
        Leave(world, npc, ActionType.Buy);
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id, Hands.Freight));
        npc.MoveTo(shop.Location, world.CurrentDate.TotalHours);
        Freight.Day(world);
        Assert.Single(world.Invention.FreightOrders!);
        Assert.Equal(stock, shop.Stock.GetValueOrDefault(Timber));
        Assert.Equal(total, world.Invention.CarriedTotal(Timber.Id));
        Hands.Lift(world, npc);
        Freight.Day(world);
        Assert.Equal(stock + 2, shop.Stock.GetValueOrDefault(Timber));
    }

    [Fact]
    public void Carrier_who_dies_away_leaves_at_home_what_was_already_there()
    {
        var (world, _, npc, home) = Loaded();
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(new CellCoord(npc.CurrentLocation.X + 5, npc.CurrentLocation.Y), world.CurrentDate.TotalHours);
        long before = home.Stock.GetValueOrDefault(Timber);
        PersonalCarry.Forget(world, npc.Id.Value, new TickContext(world, world.Rng, world.Scheduler, new NoSink()));
        Assert.Equal(before + 3, home.Stock.GetValueOrDefault(Timber));
        Assert.False(world.Invention!.CarriesOrHolds(npc.Id.Value));
    }

    [Fact]
    public void Player_who_takes_the_body_picks_the_load_up_on_the_way_out_and_delivers_it()
    {
        var (world, _, npc, home) = Loaded();
        var city = world.FindCity(npc.City)!;
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new NoSink());
        var recipe = BuildingRecipe.Create(new Dictionary<ResourceType, long> { [Timber] = 3 }, 6, 4).Value!;
        var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
        { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(home.Location, world.CurrentDate.TotalHours);
        Assert.True(npc.Incarnate("jogador").IsSuccess);

        PlayerCommands.TakeTheWheel(world, npc);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));

        npc.MoveTo(new CellCoord(project.SiteX, project.SiteY), world.CurrentDate.TotalHours);
        QueueHaul.Tick(world, ctx, city, project, recipe);
        Assert.Equal(3, project.MaterialOnSite![Timber.Id]);
        Assert.Null(project.Hauls);
    }

    [Fact]
    public void Player_away_from_home_does_not_reach_the_load_left_there()
    {
        var (world, _, npc, home) = Loaded();
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(new CellCoord(home.Location.X + 9, home.Location.Y), world.CurrentDate.TotalHours);
        Assert.True(npc.Incarnate("jogador").IsSuccess);
        PlayerCommands.TakeTheWheel(world, npc);
        Assert.False(Hands.Busy(world, npc));
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_changes_house_carries_the_load_out_or_leaves_it_behind(bool present)
    {
        var (world, _, npc, old) = Loaded();
        var city = world.FindCity(npc.City)!;
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(present ? old.Location : new CellCoord(old.Location.X + 9, old.Location.Y), world.CurrentDate.TotalHours);
        bool alone = old.Members.Count == 1;
        long behind = alone ? city.Stock.GetValueOrDefault(Timber) : old.Stock.GetValueOrDefault(Timber);
        old.RemoveMember(npc.Id);
        LivingWorld.Simulation.Population.Family.SoloHousehold.Found(world, npc);

        Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.Equal(present ? 3 : 0, Hands.Of(world, npc).Quantity);
        Assert.Equal(behind + (present ? 0 : 3), alone ? city.Stock.GetValueOrDefault(Timber) : old.Stock.GetValueOrDefault(Timber));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void House_that_moves_takes_the_load_in_the_hands_or_with_the_pantry(bool present)
    {
        var (world, _, npc, home) = Loaded();
        Leave(world, npc, ActionType.Buy);
        npc.MoveTo(present ? home.Location : new CellCoord(home.Location.X + 9, home.Location.Y), world.CurrentDate.TotalHours);
        long before = home.Stock.GetValueOrDefault(Timber);

        world.MoveHousehold(home, home.Dwelling!.Value, new CellCoord(home.Location.X + 40, home.Location.Y));

        Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.Equal(present ? 3 : 0, Hands.Of(world, npc).Quantity);
        Assert.Equal(before + (present ? 0 : 3), home.Stock.GetValueOrDefault(Timber));
    }

    [Fact]
    public void Work_that_ends_with_the_hands_full_still_gives_back_the_load_left_at_home()
    {
        var other = new ResourceType(1);
        foreach (bool queue in new[] { true, false })
        {
            var (world, _, npc, home) = Loaded();
            var city = world.FindCity(npc.City)!;
            Leave(world, npc, ActionType.Buy);
            Assert.True(Hands.PickUp(world, npc, other, 1, 1).IsSuccess);
            long square = city.Stock.GetValueOrDefault(Timber), pantry = home.Stock.GetValueOrDefault(Timber);
            if (queue)
                ConstructionWorks.ReturnLeftover(city, new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 6)
                { SiteX = city.Location.X + 3, SiteY = city.Location.Y + 3, WorkId = 9_000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] }, world);
            else
                WorkHaul.Release(world, new BuildWork { MaterialResource = Timber.Id, Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Units = 3 }] });

            Assert.False(Hands.LeftAtHome(world, npc, Timber.Id));
            Assert.Equal((other.Id, 1L), Hands.Of(world, npc));
            Assert.Equal(square + (queue ? 3 : 0), city.Stock.GetValueOrDefault(Timber));
            Assert.Equal(pantry + (queue ? 0 : 3), home.Stock.GetValueOrDefault(Timber));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Saved_world_keeps_the_load_left_at_home(bool positional)
    {
        var (world, _, npc, _) = Loaded();
        Leave(world, npc, ActionType.Buy);
        var back = positional ? PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) : WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.True(Hands.LeftAtHome(back, back.FindNpc(npc.Id)!, Timber.Id));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }

    /// <summary>A pessoa com a viagem de material em aberto na obra da fila da cidade, com o jornal que ela aceita (sem moeda em casa).</summary>
    private static (LivingWorld.Domain.Cities.City City, ConstructionProject Project) OnTheCrew(WorldState world, Npc npc)
    {
        var city = world.FindCity(npc.City)!;
        if (npc.Employer is { } job) { world.FindWorkplace(job)!.Fire(npc.Id); npc.Fire(); }
        var project = new ConstructionProject(city.Id, 1, new Dictionary<ResourceType, long>(), 600)
        { SiteX = city.Location.X + 1, SiteY = city.Location.Y + 1, WorkId = 9_000, OfferPm = 2000, Crew = [npc.Id.Value], Hauls = [new() { Npc = npc.Id.Value, Stage = 1, Resource = Timber.Id, Units = 3 }] };
        return (city, project);
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new NoSink());

    /// <summary>#151 com #1228: a parida fica duas semanas em casa. A carga que ela deixou ali volta ao largo e outro a leva; antes ela seguia na
    /// turma, a carga contava como a caminho e ninguém ia no lugar dela.</summary>
    [Fact]
    public void Who_gave_birth_leaves_the_crew_and_her_load_goes_back_to_the_square_for_another_to_bring()
    {
        var (world, _, _, _) = Loaded();
        var mother = world.Npcs.Where(n => n is { IsAlive: true, Sex: Sex.Female } && n.AgeYears(world.CurrentDate) is >= 18 and < 40 && n.Household is not null).OrderBy(n => n.Id.Value).First();
        mother.MoveTo(world.FindHousehold(mother.Household!.Value)!.Location, world.CurrentDate.TotalHours);
        Assert.True(Hands.PickUp(world, mother, Timber, 3, 3, Hands.Work).IsSuccess);
        var (city, project) = OnTheCrew(world, mother);
        Leave(world, mother, ActionType.Buy);
        Assert.True(Hands.LeftAtHome(world, mother, Timber.Id));
        long square = city.Stock.GetValueOrDefault(Timber);
        var recipe = BuildingRecipe.Create(new Dictionary<ResourceType, long> { [Timber] = 3 }, 600, 4).Value!;
        LivingWorld.Simulation.Cities.Streets.SiteWork.Staff(world, Ctx(world), new LivingWorld.Simulation.Cities.Streets.WorkSite(null, city, project));
        Assert.Contains(mother.Id.Value, project.Crew); // antes do parto ela segue na obra

        mother.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(LastBirthTick: world.CurrentDate.TotalHours - 24));
        LivingWorld.Simulation.Population.Family.HouseholdCare.OnConceived(world, mother);
        LivingWorld.Simulation.Cities.Streets.SiteWork.Staff(world, Ctx(world), new LivingWorld.Simulation.Cities.Streets.WorkSite(null, city, project));
        QueueHaul.Tick(world, Ctx(world), city, project, recipe);

        Assert.DoesNotContain(mother.Id.Value, project.Crew);
        Assert.False(Hands.LeftAtHome(world, mother, Timber.Id));
        Assert.Equal(square + 3, city.Stock.GetValueOrDefault(Timber));
        Assert.NotEmpty(project.Crew);
        Assert.Contains(Assert.Single(project.Hauls!).Npc, project.Crew); // outro já vai buscá-la
    }

    /// <summary>Quem só tira um dia para cuidar segue na turma: a carga espera pousada em casa e sai com ele no dia seguinte.</summary>
    [Fact]
    public void Who_stays_a_day_to_care_for_an_elder_keeps_the_load_at_home_and_brings_it_the_next_working_day()
    {
        var (world, _, npc, home) = Loaded();
        var (city, project) = OnTheCrew(world, npc);
        var elder = world.Npcs.First(n => n.IsAlive && n.Id != npc.Id);
        var record = world.HouseholdCareBook.EnsureElder(elder.Id.Value, 0);
        (record.Dependent, record.Caregiver) = (true, npc.Id.Value);
        LivingWorld.Simulation.Population.Family.HouseholdCare.Changed(world);
        long now = world.CurrentDate.TotalHours;
        long care = Enumerable.Range(0, 60).Select(d => now + d * 24L).First(t => LivingWorld.Simulation.Population.Family.HouseholdCare.KeepsFromWork(world, npc, t));
        Assert.Contains(Enumerable.Range(1, 10), d => !LivingWorld.Simulation.Population.Family.HouseholdCare.KeepsFromWork(world, npc, care + d * 24L));

        Leave(world, npc, ActionType.Buy); // no dia de cuidar só sai para o que a casa pede
        LivingWorld.Simulation.Cities.Streets.SiteWork.Staff(world, Ctx(world), new LivingWorld.Simulation.Cities.Streets.WorkSite(null, city, project));
        QueueHaul.Tick(world, Ctx(world), city, project, BuildingRecipe.Create(new Dictionary<ResourceType, long> { [Timber] = 3 }, 600, 4).Value!);
        Assert.Contains(npc.Id.Value, project.Crew);
        Assert.True(Hands.LeftAtHome(world, npc, Timber.Id));
        Assert.Equal(npc.Id.Value, Assert.Single(project.Hauls!).Npc);

        city.EnqueueConstruction(project);
        LivingWorld.Simulation.Cities.Streets.SiteWork.Touch(world);
        npc.MoveTo(home.Location, now);
        Leave(world, npc, ActionType.Work);
        Assert.Equal((Timber.Id, 3L), Hands.Of(world, npc));
    }

    /// <summary>A casa do velho acolhido se desfaz: a despensa vai com ele, e a carga que alguém dali tinha pousado também não se perde.</summary>
    [Fact]
    public void House_undone_when_kin_take_the_elder_in_does_not_lose_the_load_left_there()
    {
        var care = LivingWorld.Domain.Population.Family.HouseholdCareRules.PreIndustrial with { HostWillingFloor = 1 };
        var (world, _) = ScenarioRunner.Create(18, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: Rules(true),
            familyRules: ScenarioRunner.DefaultFamilyRules with { Care = care });
        var home = world.Households.Where(h => !h.IsHomeless && h.Members.Count >= 2).OrderBy(h => h.Id.Value).First();
        var holder = world.FindNpc(home.Members.OrderBy(m => m.Value).First())!;
        foreach (var id in home.Members) world.HouseholdCareBook.EnsureElder(id.Value, 0).Dependent = true;
        LivingWorld.Simulation.Population.Family.HouseholdCare.Changed(world);
        holder.MoveTo(home.Location, world.CurrentDate.TotalHours);
        Assert.True(Hands.PickUp(world, holder, Timber, 3, 3, Hands.Work).IsSuccess);
        Leave(world, holder, ActionType.Buy);
        holder.MoveTo(new CellCoord(home.Location.X + 9, home.Location.Y), world.CurrentDate.TotalHours);
        Assert.True(Hands.LeftAtHome(world, holder, Timber.Id));
        var host = world.Npcs.First(n => n.IsAlive && n.City == holder.City && n.Household is { } h && h != home.Id && n.AgeYears(world.CurrentDate) is >= 25 and < 45);
        foreach (var id in home.Members)
            world.GetOrCreateRelationship(new LivingWorld.Domain.Population.Family.RelationshipKey(host.Id, id), 0).CopyAxesFrom(LivingWorld.Domain.Population.Family.Relationship.FromAxes(90, 90, 0, 0, 0));
        long Everywhere() => world.Households.Sum(h => h.Stock.GetValueOrDefault(Timber)) + world.Cities.Sum(c => c.Stock.GetValueOrDefault(Timber)) + world.Invention!.Carried.Where(c => c.ResourceId == Timber.Id).Sum(c => (long)c.Quantity);
        long before = Everywhere();

        new LivingWorld.Simulation.Population.Family.HouseholdCareSystem().Tick(world, Ctx(world));

        Assert.NotEqual(home.Id, holder.Household);
        Assert.Null(world.FindHousehold(home.Id));
        Assert.False(Hands.LeftAtHome(world, holder, Timber.Id));
        Assert.Equal(before, Everywhere());
    }

    /// <summary>O frete da cidade é trabalho pesado: quem o largou pela idade ou está de resguardo não é chamado (a encomenda ficava parada nele até vencer
    /// e voltava para ele).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void City_freight_does_not_call_who_left_heavy_work(bool retired)
    {
        var (world, _, holder, _) = Loaded();
        Hands.Take(world, holder);
        var city = world.FindCity(holder.City)!;
        var shop = world.Workplaces.First(w => !w.Closed && w.City == city.Id);
        foreach (var id in shop.Employees.ToList()) { shop.Fire(id); world.FindNpc(id)!.Fire(); }
        shop.Deposit(Timber, 5, world.EconomyRules);
        long Called()
        {
            world.Invention!.FreightOrders = null;
            Freight.Request(world, city, null, Timber, 1, [shop], new LivingWorld.Domain.Shared.Money(1_000_000));
            return Assert.Single(world.Invention.FreightOrders!).CarrierId;
        }

        var first = world.FindNpc(new LivingWorld.Domain.Shared.NpcId(Called()))!;
        if (retired) world.HouseholdCareBook.EnsureElder(first.Id.Value, 0);
        else
        {
            first.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(LastBirthTick: world.CurrentDate.TotalHours - 24));
            world.HouseholdCareBook.EnsureMother(first.Id.Value);
        }
        LivingWorld.Simulation.Population.Family.HouseholdCare.Changed(world);

        Assert.NotEqual(first.Id.Value, Called());
    }
}
