using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>A criança pequena e quem cuida dela (#201): levar ou deixar ao sair, o peso no passo e na carga, beber e comer com quem a leva,
/// o risco de ficar só. Sem a regra, ela fica em casa como antes.</summary>
public class ChildCareTests
{
    private static readonly Personality Mid = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static (WorldState World, WorldClock Clock) Create(SmallChildRules? rules, ulong seed = 7, ObjectCatalog? objects = null) =>
        ScenarioRunner.Create(seed, familyRules: ScenarioRunner.DefaultFamilyRules with { SmallChild = rules }, objectCatalog: objects);

    private static TickContext Ctx(WorldState world, Sink? sink = null) => new(world, world.Rng, world.Scheduler, sink ?? new Sink());

    private static Npc Person(WorldState world, Sex sex, int age, Household? home, CellCoord at, Npc? mother = null, double weight = 0)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), at,
            mother?.Id, null, household: null, health: 100, personality: Mid, profession: new ProfessionType(1), currentLocation: at,
            city: world.ActiveCities().First().Id);
        if (weight > 0) npc.SetBody(0.8, weight, 4);
        world.AddNpc(npc);
        if (home is null) return npc;
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    /// <summary>Uma casa só com a mãe e a criança de <paramref name="childAge"/> anos (12 kg), e o destino a algumas horas dali.</summary>
    private static (WorldState World, Household Home, Npc Mother, Npc Child, CellCoord Far) House(
        SmallChildRules? rules, int childAge = 1, double weight = 12, ObjectCatalog? objects = null, WorldState? inWorld = null)
    {
        var world = inWorld ?? Create(rules, objects: objects).World;
        var at = world.Households.First(h => !h.IsEmpty).Location;
        var mother = Person(world, Sex.Female, 30, null, at);
        var home = new Household(world.NextHouseholdIdAndAdvance(), at, mother.Id, [mother.Id],
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 50, [new ResourceType(2)] = 50 }, city: mother.City);
        world.AddHousehold(home);
        mother.JoinHousehold(home.Id);
        var child = Person(world, Sex.Male, childAge, home, at, mother, weight);
        return (world, home, mother, child, new CellCoord(at.X + 20, at.Y));
    }

    private static void Leave(WorldState world, Npc who, CellCoord to, long stay, Sink? sink = null) =>
        ChildCare.OnDeparture(world, Ctx(world, sink), who, to, stay, world.CurrentDate.TotalHours);

    private static void Arrive(WorldState world, Npc who, CellCoord at)
    {
        var from = who.CurrentLocation;
        who.MoveTo(at, world.CurrentDate.TotalHours);
        ChildCare.OnMoved(world, who, from, at, world.CurrentDate.TotalHours, null);
    }

    [Fact]
    public void Who_would_leave_the_baby_alone_for_the_whole_shift_takes_it_and_walks_slower_with_less_room()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        long before = Mobility.TravelMs(world, mother, home.Location, far, 1.0);
        long room = PersonalCarry.RoomOf(world, mother).WeightG;

        Leave(world, mother, far, stay: 9);

        Assert.Equal(mother.Id.Value, child.CarriedBy);
        Assert.Equal(12_000, mother.Arms!.Grams);
        Assert.Equal(room - 12_000, PersonalCarry.RoomOf(world, mother).WeightG);
        double expected = Mobility.LoadFactorOfKg(world.StreetRules, 12);
        Assert.True(expected > 1);
        Assert.Equal(expected, Mobility.TravelMs(world, mother, home.Location, far, 1.0) / (double)before, 2);
        Assert.Equal(home.Location, child.CurrentLocation); // só chega quando ela chega

        Arrive(world, mother, far);
        Assert.Equal(far, child.CurrentLocation);
        Arrive(world, mother, home.Location);
        Assert.Equal(home.Location, child.CurrentLocation);
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms);
    }

    [Fact]
    public void The_child_stays_when_someone_of_the_house_stays_when_the_trip_is_short_and_when_the_rule_is_off()
    {
        var kept = House(SmallChildRules.Default);
        var brother = Person(kept.World, Sex.Male, 9, kept.Home, kept.Home.Location, kept.Mother);
        Leave(kept.World, kept.Mother, kept.Far, stay: 9);
        Assert.Null(kept.Child.CarriedBy);
        // o irmão que também sai deixaria a pequena só: aos 9 anos não a leva, e ela fica (o risco vale)
        kept.Mother.MoveTo(kept.Far, 1);
        Leave(kept.World, brother, kept.Far, stay: 3);
        Assert.Null(kept.Child.CarriedBy);
        Assert.Equal(1, kept.World.InventionTally.ChildrenLeftAlone);

        var near = House(SmallChildRules.Default, childAge: 4, weight: 16);
        Leave(near.World, near.Mother, new CellCoord(near.Home.Location.X + 1, near.Home.Location.Y), stay: 0);
        Assert.Null(near.Child.CarriedBy);

        var off = House(null);
        Leave(off.World, off.Mother, off.Far, stay: 9);
        Assert.Null(off.Child.CarriedBy);
        Assert.Null(off.Mother.Arms);
    }

    /// <summary>Quem está nas mãos de um jogador não leva a criança por conta própria nem é levado; quando ele devolve a escolha ao motor, leva
    /// como qualquer um (a paridade de <c>PlayerIncarnationTests</c>).</summary>
    [Fact]
    public void Who_is_conducted_by_a_player_neither_takes_a_child_nor_is_taken()
    {
        var led = House(SmallChildRules.Default);
        led.Mother.Incarnate("jogador");
        led.Mother.SetControlledAction(ActionType.Idle); // o que a posse faz (PlayerCommands.StopOnPossession)
        Leave(led.World, led.Mother, led.Far, stay: 9);
        ChildCare.TakeAllOnMove(led.World, led.Mother, led.World.CurrentDate.TotalHours);
        Assert.Null(led.Child.CarriedBy);
        Assert.Null(led.Mother.Arms);
        led.Mother.SetControlledAction(null); // o jogador devolve a escolha ao motor: ela leva
        Leave(led.World, led.Mother, led.Far, stay: 9);
        Assert.Equal(led.Mother.Id.Value, led.Child.CarriedBy);

        var small = House(SmallChildRules.Default);
        small.Child.Incarnate("jogador");
        small.Child.SetControlledAction(ActionType.Idle);
        Leave(small.World, small.Mother, small.Far, stay: 9);
        Assert.Null(small.Child.CarriedBy);
    }

    [Fact]
    public void A_heavier_burden_and_a_smaller_risk_tip_the_choice_to_leaving()
    {
        int Taken(SmallChildRules rules, long stay)
        {
            var (world, _, mother, child, far) = House(rules, childAge: 2);
            Leave(world, mother, far, stay);
            return child.CarriedBy is null ? 0 : 1;
        }
        Assert.Equal(1, Taken(SmallChildRules.Default, 9));
        Assert.Equal(0, Taken(SmallChildRules.Default with { BurdenWeight = 10 }, 9));
        Assert.Equal(0, Taken(SmallChildRules.Default with { RiskPerHourAlone = 0, UnmetNeedRisk = 0 }, 9));
        Assert.Equal(0, Taken(SmallChildRules.Default with { MaxPerCarrier = 0 }, 9));
    }

    [Fact]
    public void In_arms_the_child_drinks_and_eats_what_the_adult_carries()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default, childAge: 2);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        mother.SetCurrentAction(ActionType.Work, 1);
        home.Withdraw(new ResourceType(1), 50);
        home.Withdraw(new ResourceType(2), 50);
        int water = world.EconomyRules.WaterResourceId, food = world.EconomyRules.FoodResourceId;
        long now = world.CurrentDate.TotalHours;
        child.SetThirst(25, now);
        child.SetHunger(25, now);

        ChildCare.Held(world, child, mother, now);
        Assert.Equal(25, child.ThirstAt(now)); // nada à mão: nada se cria

        world.Invention!.Carry(mother.Id.Value, water, 1);
        world.Invention.Carry(mother.Id.Value, food, 1);
        Assert.Same(mother, ChildCare.CarrierOf(world, child));
        ChildCare.Held(world, child, mother, now);
        Assert.True(child.ThirstAt(now) > 60 && child.HungerAt(now) > 60);
        Assert.Equal(0, world.Invention.CarriedQuantity(mother.Id.Value, water));
        Assert.Equal(0, world.Invention.CarriedQuantity(mother.Id.Value, food));
    }

    [Fact]
    public void The_packed_lunch_counts_the_child_in_arms()
    {
        int Packed(bool withChild)
        {
            var (world, home, mother, child, far) = House(SmallChildRules.Default, childAge: 3);
            long now = world.CurrentDate.TotalHours;
            child.SetHunger(35, now);
            if (withChild) Leave(world, mother, far, stay: 9);
            PersonalCarry.PackForTrip(world, mother, home, 10, now);
            return world.Invention!.CarriedQuantity(mother.Id.Value, world.EconomyRules.FoodResourceId);
        }
        Assert.Equal(0, Packed(false));
        Assert.Equal(1, Packed(true));
    }

    [Fact]
    public void Alone_the_baby_does_not_serve_itself_until_a_neighbour_hears_and_the_crying_wakes_who_sleeps()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        long now = world.CurrentDate.TotalHours;
        child.SetHunger(100, now);
        child.SetThirst(28, now);
        mother.SetCurrentAction(ActionType.Sleep, now);
        Assert.True(ChildCare.SomeoneServes(world, home, child, now));
        Assert.True(ChildCare.CryWakes(world, home, child));

        mother.MoveTo(far, now);
        Assert.False(ChildCare.SomeoneServes(world, home, child, now));
        Assert.False(ChildCare.CryWakes(world, home, child));
        child.SetThirst(9, now);
        Assert.True(ChildCare.SomeoneServes(world, home, child, now)); // o vizinho ouviu

        var off = House(null);
        off.Mother.MoveTo(off.Far, now);
        Assert.True(ChildCare.SomeoneServes(off.World, off.Home, off.Child, now));
        Assert.False(ChildCare.CryWakes(off.World, off.Home, off.Child));
    }

    [Fact]
    public void Being_left_alone_is_a_real_risk_of_accident_that_grows_with_the_hours()
    {
        int Deaths(double factor, long hours)
        {
            int dead = 0;
            for (int i = 0; i < 60; i++)
            {
                var (world, _, mother, child, far) = House(SmallChildRules.Default with { MaxPerCarrier = 0, AloneAccidentFactor = factor });
                world.CurrentDate = world.CurrentDate.AddHours(i);
                var sink = new Sink();
                Leave(world, mother, far, hours, sink);
                if (!child.IsAlive) { dead++; Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Accident); }
            }
            return dead;
        }
        Assert.Equal(0, Deaths(1, 9));
        int some = Deaths(1000, 90), more = Deaths(1000, 900);
        Assert.True(more > some, $"{some} e {more}");
    }

    [Fact]
    public void The_scenario_of_the_file_reaches_the_world() => Assert.Equal(6, FromFile("""{"UntilAgeYears": 6}""").FamilyRules.SmallChild!.UntilAgeYears);

    private static WorldState FromFile(string smallChild)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        string json = File.ReadAllText(Path.Combine(dir.FullName, "scenarios", "test-civilization.json"));
        json = json[..json.LastIndexOf('}')] + $", \"SmallChild\": {smallChild}}}";
        return ScenarioLoaderV2.LoadWorld(json).Value.World;
    }

    [Fact]
    public void The_bond_ends_when_the_carrier_dies_or_they_part()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        mother.Die(world.CurrentDate);
        Assert.Null(ChildCare.CarrierOf(world, child));
        Assert.Null(child.CarriedBy);
    }

    /// <summary>Outra célula da planta da mesma casa: a cozinha de quem dorme no quarto.</summary>
    private static CellCoord AnotherRoom(WorldState world, Household home)
    {
        var building = world.Buildings.First(b => b.Position is not null);
        var origin = building.Position!.Value;
        home.MoveIn(building.Id, origin);
        for (int x = 0; x < 40; x++)
            for (int y = 0; y < 40; y++)
                if ((x, y) != (0, 0) && BuildingLayoutCache.Of(building).CoversGround(new CellCoord(x, y))) return new CellCoord(origin.X + x, origin.Y + y);
        throw new InvalidOperationException("casa de uma célula só");
    }

    [Fact]
    public void A_carer_in_another_room_of_the_house_is_at_home()
    {
        var (world, home, mother, child, _) = House(SmallChildRules.Default);
        var kitchen = AnotherRoom(world, home);
        long now = world.CurrentDate.TotalHours;
        child.MoveTo(home.Location, now);
        mother.MoveTo(kitchen, now);
        child.SetHunger(100, now);
        child.SetThirst(28, now);
        Assert.True(ChildCare.SomeoneServes(world, home, child, now));
        Assert.True(ChildCare.CryWakes(world, home, child));

        // quem sai deixando a mãe na cozinha não deixa a pequena só
        var father = Person(world, Sex.Male, 32, home, home.Location);
        Assert.False(ChildCare.WouldBeAlone(world, father));
        mother.MoveTo(new CellCoord(home.Location.X + 60, home.Location.Y), now);
        Assert.True(ChildCare.WouldBeAlone(world, father));
        // e quem sai da cozinha leva a pequena do quarto
        father.MoveTo(kitchen, now);
        Leave(world, father, new CellCoord(home.Location.X + 60, home.Location.Y), stay: 9);
        Assert.Equal(father.Id.Value, child.CarriedBy);
        Assert.Equal(kitchen, child.CurrentLocation);
    }

    [Fact]
    public void The_nursing_mother_in_another_room_gives_milk_and_the_one_away_does_not()
    {
        bool Milk(bool away)
        {
            var (world, home, mother, child, far) = House(SmallChildRules.Default, childAge: 0, weight: 5);
            var kitchen = AnotherRoom(world, home);
            long now = world.CurrentDate.TotalHours;
            mother.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(LastBirthTick: now - 24));
            child.MoveTo(home.Location, now);
            mother.MoveTo(away ? far : kitchen, now);
            child.SetGestationAtBirth(280);
            Assert.NotNull(LivingWorld.Simulation.Health.Lactation.FindCaregiver(world, child, now));
            return LivingWorld.Simulation.Health.Lactation.TryNurse(world, child, now);
        }
        Assert.True(Milk(away: false));
        Assert.False(Milk(away: true));
    }

    [Fact]
    public void A_kidnapped_child_leaves_the_arms_and_stays_in_captivity_when_the_mother_walks()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        if (world.Crime is null) world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        var den = new CellCoord(far.X, far.Y + 9);
        var captor = Person(world, Sex.Male, 35, null, den);
        var jail = new Household(world.NextHouseholdIdAndAdvance(), den, captor.Id, [captor.Id], new Dictionary<ResourceType, long>());
        world.AddHousehold(jail);
        captor.JoinHousehold(jail.Id);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        Assert.NotNull(mother.Arms);

        LivingWorld.Simulation.Crime.Kidnapping.Abduct(world, Ctx(world), captor, child, "resgate", 0, world.Rng.OneShot("k"));
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms); // sem o peso de quem já não está ali
        Arrive(world, mother, new CellCoord(far.X + 3, far.Y));
        Assert.Equal(den, child.CurrentLocation);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void On_a_move_nobody_waits_for_who_is_held_to_fetch_the_baby(bool held)
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        if (world.Crime is null) world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        long now = world.CurrentDate.TotalHours;
        if (held) LivingWorld.Simulation.Crime.CourtCustody.Put(world, mother, LivingWorld.Simulation.Crime.CustodyKind.Sentence, 0, far, null, now);
        var city = new CellCoord(home.Location.X + 30, home.Location.Y);
        Assert.Equal(!held, ChildCare.LeavesSmallBehind(world, home, city)); // a mudança não fica presa à espera dela
        Assert.Equal(held ? city : null, ChildCare.MovingTo(world, child, home, city));
    }

    [Fact]
    public void Who_is_arrested_with_the_baby_in_arms_leaves_it_where_it_was()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        if (world.Crime is null) world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        Assert.Equal(mother.Id.Value, child.CarriedBy);
        var jail = new CellCoord(far.X, far.Y + 7);
        LivingWorld.Simulation.Crime.CourtCustody.Put(world, mother, LivingWorld.Simulation.Crime.CustodyKind.Awaiting, 0, jail, null, world.CurrentDate.TotalHours);
        Assert.Null(ChildCare.CarrierOf(world, child));
        Assert.Equal(far, child.CurrentLocation);
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms); // na cadeia não segue com o peso dela
    }

    /// <summary>O lugar guardado da pequena é o da saída até quem a leva chegar; o corpo faz o caminho com ele (o vendaval mostrou: ela saltava 38 m
    /// na chegada). O cliente recebe a mesma rota dos dois.</summary>
    [Fact]
    public void On_the_way_the_child_in_arms_is_where_the_carrier_is()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        SetOnTheWay(world, mother, far);
        new WorldClock([]).Tick(world, 600_000);
        var way = PlayerGround.PoseOf(world, mother);
        Assert.NotEqual(home.Location, way);
        Assert.NotEqual(far, way);
        Assert.Equal(way, PlayerGround.PoseOf(world, child));
        Assert.True(LivingWorld.Simulation.Climate.Gales.InTheOpen(world, child)); // na rua com ela

        var seen = LivingWorld.Api.Visual.Scope.LivingScopeProjector.Build(world, new LivingWorld.Api.Visual.Scope.VisualScope(
            LivingWorld.Api.Visual.Scope.VisualScopeKind.City, mother.City.Value.ToString()));
        var hers = seen.Npcs.Single(n => n.Id == mother.Id);
        var its = seen.Npcs.Single(n => n.Id == child.Id);
        Assert.NotNull(hers.Route);
        Assert.Equal(hers.Route, its.Route);
        Assert.Equal((hers.RouteDepartedAtMs, hers.RouteArrivalAtMs), (its.RouteDepartedAtMs, its.RouteArrivalAtMs));

        child.SetCarriedBy(null); // controle: sem o colo, está onde o motor a guarda
        Assert.Equal(home.Location, PlayerGround.PoseOf(world, child));
    }

    /// <summary>#772: a ida ao trabalho acaba no posto, que fica longe da entrada (na lavoura, até 48 células): a pequena que a mãe levou está com ela, no
    /// motor e no desenho. Antes ficava na entrada.</summary>
    [Fact]
    public void At_the_post_the_child_is_beside_who_took_it()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        new WorldClock([]).Tick(world, 600_000);
        var field = world.Buildings.First(b => b.Position is not null);
        mother.SetCurrentAction(ActionType.Work, world.CurrentDate.TotalHours);
        mother.EnterBuilding(field.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new CellCoord(-9, -9)); // o posto no campo, fora da planta
        var post = new CellCoord(field.Position!.Value.X - 9, field.Position.Value.Y - 9);
        Assert.Equal((far, far), (mother.CurrentLocation, child.CurrentLocation));
        Assert.Equal((post, post), (PlayerGround.PoseOf(world, mother), PlayerGround.PoseOf(world, child)));
        var seen = LivingWorld.Api.Visual.Scope.LivingScopeProjector.Build(world, new LivingWorld.Api.Visual.Scope.VisualScope(
            LivingWorld.Api.Visual.Scope.VisualScopeKind.City, mother.City.Value.ToString()));
        Assert.Equal((post, post), (seen.Npcs.Single(n => n.Id == mother.Id).Location, seen.Npcs.Single(n => n.Id == child.Id).Location));
    }

    /// <summary>Quem larga a viagem no meio (o vendaval, um susto, um jogador que passa a conduzir) para onde o corpo está: a do colo para com ele, não
    /// volta sozinha para o ponto de partida; e quem segue a pé conduzido a leva até em casa.</summary>
    [Fact]
    public void Who_stops_halfway_keeps_the_child_in_arms()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        SetOnTheWay(world, mother, far);
        new WorldClock([]).Tick(world, 600_000);
        var way = PlayerGround.PoseOf(world, mother);
        PlayerCommands.TakeTheWheel(world, mother);
        Assert.Equal(way, mother.CurrentLocation);
        Assert.Equal(way, child.CurrentLocation);
        Assert.Equal(mother.Id.Value, child.CarriedBy);
        var from = mother.CurrentLocation;
        mother.MoveTo(home.Location, world.CurrentDate.TotalHours);
        ChildCare.Follow(world, mother, from, world.CurrentDate.TotalHours);
        Assert.Equal(home.Location, child.CurrentLocation);
        Assert.Null(child.CarriedBy); // em casa, desce do colo
        Assert.Null(mother.Arms);
    }

    /// <summary>O velho que depende de cuidado (#151) não olha a criança, não a leva nem a busca na mudança.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void An_elder_who_needs_care_does_not_mind_the_child(bool dependent)
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        var elder = Person(world, Sex.Female, 72, home, home.Location);
        if (dependent) world.RestoreHouseholdCare(new CareLedger { Elders = [new() { Npc = elder.Id.Value, Dependent = true }] });
        Assert.Equal(dependent, ChildCare.WouldBeAlone(world, mother));
        Arrive(world, mother, far);
        Assert.Equal(!dependent, ChildCare.CryWakes(world, home, child));
        ChildCare.TakeAllOnMove(world, elder, world.CurrentDate.TotalHours);
        Assert.Equal(!dependent, child.CarriedBy == elder.Id.Value);
    }

    public enum Gone { Arrested, Crossed, Banished }

    /// <summary>Quem a levava foi para onde ela não vai: fica com quem está em casa, senão com quem é da casa e está fora, senão ela e o irmão
    /// vão juntos para quem os acolhe. Nunca só na rua: há ali quem a entregue. No sequestro e no sumiço não há, e ela fica onde estava
    /// (<c>StrandedChildTests</c>).</summary>
    [Theory]
    [InlineData(Gone.Arrested)]
    [InlineData(Gone.Crossed)]
    [InlineData(Gone.Banished)]
    public void When_the_carrier_is_taken_away_the_child_is_never_left_alone_in_the_street(Gone how)
    {
        var work = new CellCoord(3, 0);
        foreach (string who in new[] { "em casa", "fora", "ninguém" })
        {
            var (world, home, mother, child, far) = House(SmallChildRules.Default);
            Leave(world, mother, far, stay: 9);
            Arrive(world, mother, far);
            Assert.Equal((far, mother.Id.Value), (child.CurrentLocation, child.CarriedBy!.Value));
            var brother = Person(world, Sex.Male, 6, home, home.Location, mother);
            var father = who == "ninguém" ? null : Person(world, Sex.Male, 35, home, who == "fora" ? new CellCoord(home.Location.X + work.X, home.Location.Y) : home.Location);

            var ctx = Ctx(world);
            var crime = new LivingWorld.Simulation.Crime.CrimeCase { Id = 1, Offender = mother.Id.Value, City = mother.City.Value };
            if (how == Gone.Arrested) Assert.True(LivingWorld.Simulation.Crime.CourtCustody.Arrest(world, ctx, mother, 1, "furto", "flagrante"));
            else if (how == Gone.Crossed) { world.UseMultiverse(new()); LivingWorld.Simulation.Multiverse.Crossing.Leave(world, ctx, mother, 99); }
            else LivingWorld.Simulation.Crime.Justice.Banish(world, ctx, mother, crime, "sentenca");

            Assert.Null(mother.Arms);
            if (father is null)
            {
                Assert.NotEqual(home.Id, child.Household);
                Assert.Equal(child.Household, brother.Household);
                Assert.Equal(world.FindHousehold(child.Household!.Value)!.Location, child.CurrentLocation);
            }
            else Assert.Equal((home.Id, father.CurrentLocation), (child.Household!.Value, child.CurrentLocation));
            Assert.Equal(who == "fora" ? father!.Id.Value : null, child.CarriedBy);
            if (who == "fora") Arrive(world, father!, home.Location); // no fim do dia ele a traz
            if (father is not null) Assert.Equal((home.Location, (long?)null), (child.CurrentLocation, child.CarriedBy));
        }
    }

    /// <summary>O poder que muda o corpo de lugar leva o que está no colo.</summary>
    [Fact]
    public void A_teleport_takes_the_child_in_arms_along()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        var there = new CellCoord(far.X + 6, far.Y + 2);
        LivingWorld.Simulation.Extraordinary.Mechanics.TeleportMechanic.Move(world, Ctx(world), mother, there);
        Assert.Equal((there, mother.Id.Value), (child.CurrentLocation, child.CarriedBy!.Value));
    }

    private static void Milk(WorldState world, Npc woman, long now)
    {
        woman.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(Parity: 1, LastBirthTick: now - 24));
        woman.MarkLactation(now);
    }

    /// <summary>#1258 com #201: o lactente que a mãe levava nos braços vai com ela para a cela, é ela quem o olha e amamenta lá, e na soltura
    /// volta nos braços dela. A irmã vai para o pai. A presa não conta como guarda de quem ficou, nem com a cadeia ao lado.</summary>
    [Fact]
    public void The_nursling_in_arms_follows_the_jailed_mother_to_the_cell_and_comes_back_in_her_arms()
    {
        var (world, home, mother, sister, far) = House(SmallChildRules.Default, childAge: 3);
        long now = world.CurrentDate.TotalHours;
        var baby = Person(world, Sex.Female, 0, home, home.Location, mother, 5);
        baby.SetGestationAtBirth(280);
        Milk(world, mother, now);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        Assert.Equal(2, mother.Arms!.Children.Count);
        var father = Person(world, Sex.Male, 35, home, home.Location);
        var ctx = Ctx(world);

        Assert.True(LivingWorld.Simulation.Crime.CourtCustody.Arrest(world, ctx, mother, 1, "furto", "flagrante"));

        var cell = mother.CurrentLocation;
        Assert.NotEqual(home.Location, cell);
        Assert.Null(mother.Arms);
        Assert.Equal((cell, (long?)null), (baby.CurrentLocation, baby.CarriedBy));
        Assert.Equal((home.Location, (long?)null), (sister.CurrentLocation, sister.CarriedBy));
        Assert.False(ChildCare.LeavesSmallBehind(world, home, home.Location)); // numa mudança a casa não espera pelo que está na cela
        Assert.True(ChildCare.CryWakes(world, home, baby));
        Assert.True(LivingWorld.Simulation.Health.Lactation.TryNurse(world, baby, now));
        Leave(world, father, far, stay: 9);
        Assert.Equal([sister.Id.Value], father.Arms!.Children); // o da cela não espera em casa por ele
        father.MoveTo(far, now);
        ChildCare.Release(world, father);
        sister.MoveTo(cell, now);
        Assert.False(ChildCare.CryWakes(world, home, sister));

        LivingWorld.Simulation.Crime.CourtCustody.Release(world, ctx, world.Crime!.Court!.CustodyOf(mother.Id.Value)!, "cumpriu");

        Assert.Equal((cell, mother.Id.Value), (baby.CurrentLocation, baby.CarriedBy!.Value));
        Arrive(world, mother, home.Location);
        Assert.Equal((home.Location, (long?)null), (baby.CurrentLocation, baby.CarriedBy));
    }

    /// <summary>Ninguém dá o peito de longe: com a mãe na lavoura, mama na outra da casa que tem leite e está ao lado; sem nenhuma, papa.</summary>
    [Fact]
    public void With_the_mother_away_the_baby_nurses_from_the_other_woman_beside_it()
    {
        var (world, home, mother, baby, far) = House(SmallChildRules.Default, childAge: 0, weight: 5);
        long now = world.CurrentDate.TotalHours;
        baby.SetGestationAtBirth(280);
        Milk(world, mother, now);
        var aunt = Person(world, Sex.Female, 25, home, home.Location);
        Milk(world, aunt, now);
        world.CurrentDate = world.CurrentDate.AddHours(5);
        now += 5;
        Assert.True(LivingWorld.Simulation.Health.Lactation.TryNurse(world, baby, now));
        Assert.Equal((now, now - 5), (mother.LastLactationTick!.Value, aunt.LastLactationTick!.Value)); // a mãe antes

        mother.MoveTo(far, now);
        Assert.True(LivingWorld.Simulation.Health.Lactation.TryNurse(world, baby, now));
        Assert.Equal(now, aunt.LastLactationTick!.Value);
        aunt.MoveTo(far, now);
        Assert.False(LivingWorld.Simulation.Health.Lactation.TryNurse(world, baby, now));
    }

    /// <summary>#872: quem larga a ida no meio fica onde o corpo está, e a do colo com ele.</summary>
    [Fact]
    public void Who_stops_on_the_way_still_has_the_child_in_arms()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        world.CurrentDate = world.CurrentDate.AddMilliseconds(WorldMillis.PerHour);
        world.TickDeltaMs = 2000;
        long now = world.CurrentDate.TotalMilliseconds;
        mother.SetCurrentActionAtMs(ActionType.Travel, now - 600_000);
        mother.SetTravelLeg(far, now + 600_000);
        var left = mother.CurrentLocation;

        Assert.True(LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.StopOnTheWay(world, Ctx(world), mother, now));

        Assert.NotEqual(left, mother.CurrentLocation);
        Assert.Equal((mother.CurrentLocation, mother.Id.Value), (child.CurrentLocation, child.CarriedBy!.Value));
    }

    private static void SetOnTheWay(WorldState world, Npc who, CellCoord to)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        who.SetCurrentActionAtMs(ActionType.Travel, now);
        who.SetTravelLeg(to, now + 1_200_000);
    }

    [Fact]
    public void Who_is_no_longer_beside_the_carrier_is_not_dragged_along()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        var elsewhere = new CellCoord(far.X, far.Y + 5);
        child.MoveTo(elsewhere, world.CurrentDate.TotalHours);
        Arrive(world, mother, new CellCoord(far.X + 3, far.Y));
        Assert.Equal(elsewhere, child.CurrentLocation);
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms);
    }

    /// <summary>A criança que passou a ser de outra casa (a do pai, no caminho) sai do colo no passo seguinte, e o peso dela com ela.</summary>
    [Fact]
    public void Who_now_belongs_to_another_house_leaves_no_weight_in_the_arms()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default);
        long room = PersonalCarry.RoomOf(world, mother).WeightG;
        Leave(world, mother, far, stay: 9);
        Arrive(world, mother, far);
        home.RemoveMember(child.Id);
        var other = world.Households.First(h => !h.IsEmpty && h.Id != home.Id);
        other.AddMember(child.Id);
        child.JoinHousehold(other.Id);
        Arrive(world, mother, new CellCoord(far.X + 3, far.Y));
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms);
        Assert.Equal(room, PersonalCarry.RoomOf(world, mother).WeightG);
    }

    [Fact]
    public void A_departure_that_never_happened_leaves_no_weight_in_the_arms()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        long room = PersonalCarry.RoomOf(world, mother).WeightG;
        Leave(world, mother, far, stay: 9);
        Assert.True(PersonalCarry.RoomOf(world, mother).WeightG < room);
        mother.SetCurrentAction(ActionType.Eat, world.CurrentDate.TotalHours); // ficou para comer

        Assert.Null(ChildCare.CarrierOf(world, child)); // a criança acorda primeiro
        Assert.Null(mother.Arms);
        Leave(world, mother, far, stay: 9);
        ChildCare.OnDecided(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler), mother); // ou ela decide primeiro
        Assert.Null(child.CarriedBy);
        Assert.Null(mother.Arms);
        Assert.Equal(room, PersonalCarry.RoomOf(world, mother).WeightG);
    }

    [Fact]
    public void In_the_world_with_the_need_catalog_no_part_of_the_rule_applies()
    {
        var plain = new ObjectCatalog(1, [], new Dictionary<string, IReadOnlyList<string>>());
        Assert.NotNull(ChildCare.RulesOf(House(SmallChildRules.Default, objects: plain).World));
        var (world, home, mother, child, far) = House(SmallChildRules.Default, childAge: 0, weight: 5, objects: plain with { Needs = new NeedCatalog([]) });
        long now = world.CurrentDate.TotalHours;
        Assert.Null(ChildCare.RulesOf(world));
        Leave(world, mother, far, stay: 9);
        Assert.Null(child.CarriedBy);
        mother.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(LastBirthTick: now - 24));
        child.SetGestationAtBirth(280);
        mother.MoveTo(far, now);
        Assert.True(ChildCare.SomeoneServes(world, home, child, now));
        Assert.True(LivingWorld.Simulation.Health.Lactation.TryNurse(world, child, now)); // sem colo, o leite também não exige presença
    }

    /// <summary><paramref name="motherAt"/>: em casa, fora dela ou já no destino, sem a pequena (a casa inteira morria de sede à espera dela).</summary>
    [Theory]
    [InlineData("casa")]
    [InlineData("fora")]
    [InlineData("destino")]
    public void On_a_move_to_another_city_nobody_leaves_the_baby_to_walk_alone(string motherAt)
    {
        bool motherAway = motherAt != "casa";
        var (world, home, mother, child, far) = House(SmallChildRules.Default, inWorld: FromFile("{}"));
        Assert.True(world.CityRules.Enabled);
        var brother = Person(world, Sex.Male, 9, home, home.Location, mother);
        var city = new LivingWorld.Domain.Cities.City(world.NextCityId(), new CellCoord(home.Location.X + 30, home.Location.Y), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(city);
        long now = world.CurrentDate.TotalHours;
        if (motherAway) mother.MoveTo(motherAt == "fora" ? far : city.Location, now);
        home.BeginRelocation(city.Id);
        Assert.Null(ChildCare.MovingTo(world, child, home, city.Location)); // espera em casa
        Assert.Equal(city.Location, ChildCare.MovingTo(world, brother, home, city.Location));
        brother.MoveTo(city.Location, now);
        Assert.Null(ChildCare.MovingTo(world, brother, home, city.Location)); // já chegou: vive ali enquanto espera
        brother.MoveTo(home.Location, now);
        Assert.Equal(motherAway ? home.Location : city.Location, ChildCare.MovingTo(world, mother, home, city.Location));

        var clock = new WorldClock([new LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem(), new LivingWorld.Simulation.Cities.Migration.RelocationArrivalSystem()]);
        var ctx = Ctx(world);
        var was = child.CurrentLocation;
        for (int h = 0; h < 200 && home.PendingRelocationCity is not null; h++)
        {
            foreach (var npc in new[] { mother, brother, child })
                LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, world.CurrentDate.TotalHours + 1);
            clock.Tick(world);
            if (child.CurrentLocation != was && Math.Abs(child.CurrentLocation.X - home.Location.X) > 3) Assert.Equal(mother.CurrentLocation, child.CurrentLocation); // na porta de casa ela brinca
            was = child.CurrentLocation;
        }
        Assert.Null(home.PendingRelocationCity);
        Assert.Equal(city.Location, home.Location);
        Assert.Equal(city.Location, child.CurrentLocation);
        Assert.Null(child.CarriedBy);
    }

    /// <summary>A partida que a migração manda não passa pela decisão de sair: quem está em casa já sai com a pequena nos braços.</summary>
    [Fact]
    public void The_household_the_migration_sends_away_leaves_with_the_child_in_arms()
    {
        var world = FromFile("{}");
        var (_, home, mother, child, _) = House(SmallChildRules.Default, inWorld: world);
        var now = world.ActiveCities().First();
        mother.JoinCity(now.Id);
        child.JoinCity(now.Id);
        var outside = new CellCoord(now.Location.X + 400, now.Location.Y); // fora da cidade: a casa procura outra
        home.MoveIn(new BuildingId(0), outside);
        mother.MoveTo(outside, world.CurrentDate.TotalHours);
        child.MoveTo(outside, world.CurrentDate.TotalHours);
        // #141: só muda para onde fica melhor: aqui a comida acabou, o pai mora lá e as rações da casa vão junto
        foreach (var h in world.Households)
            foreach (var (resource, amount) in h.Stock.ToList()) h.Withdraw(resource, amount);
        foreach (var w in world.Workplaces)
            foreach (var (resource, amount) in w.Stock.ToList()) w.Withdraw(resource, amount);
        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 3);
        var there = new LivingWorld.Domain.Cities.City(world.NextCityId(), new CellCoord(now.Location.X + 30, now.Location.Y), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(there);
        var father = Person(world, Sex.Male, 32, null, there.Location);
        father.JoinCity(there.Id);
        child.RecordParent(Sex.Male, father.Id);

        new LivingWorld.Simulation.Cities.Migration.MigrationSystem().Tick(world, Ctx(world));

        Assert.NotNull(home.PendingRelocationCity);
        Assert.Equal(mother.Id.Value, child.CarriedBy);
    }

    [Fact]
    public void A_house_with_nobody_able_to_carry_still_moves()
    {
        var (world, home, mother, child, _) = House(SmallChildRules.Default);
        mother.Die(world.CurrentDate);
        var city = new CellCoord(home.Location.X + 30, home.Location.Y);
        Assert.Equal(city, ChildCare.MovingTo(world, child, home, city));
        Assert.False(ChildCare.LeavesSmallBehind(world, home, city));
    }

    [Fact]
    public void The_child_put_to_bed_eats_first_when_the_sleep_would_pass_the_meal()
    {
        double AfterBed(int hunger)
        {
            var (world, _, mother, child, far) = House(SmallChildRules.Default, childAge: 2);
            Leave(world, mother, far, stay: 9);
            Arrive(world, mother, far);
            long now = world.CurrentDate.TotalHours;
            child.SetCurrentAction(ActionType.Sleep, now);
            child.SetHunger(hunger, now);
            Arrive(world, mother, world.FindHousehold(mother.Household!.Value)!.Location);
            return child.HungerAt(now);
        }
        Assert.True(AfterBed(40) > 60, "deitou sem a janta");
        Assert.Equal(95, AfterBed(95), 3); // sem apetite não come
    }

    /// <summary>O mundo gravado antes da #201 não tem os campos: abre, nos dois formatos, sem ninguém no colo e com a regra desligada.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_opens_without_the_fields_in_both_formats()
    {
        var (world, _) = Create(null, seed: 5);
        string json = WorldSnapshot.Serialize(world), hash = WorldSnapshot.CanonicalHash(world);
        foreach (var field in new[] { "SmallChild", "CarriedBy", "Arms" }) Assert.DoesNotContain($"\"{field}\":", json);
        foreach (var back in new[] { WorldSnapshot.Deserialize(json), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out var _)) })
        {
            Assert.Null(back.FamilyRules.SmallChild);
            Assert.All(back.Npcs, n => Assert.True(n.CarriedBy is null && n.Arms is null));
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(back));
        }

        // e o de agora, com a regra ligada e alguém no colo, perde só o vínculo se os campos forem tirados
        var on = House(SmallChildRules.Default);
        Leave(on.World, on.Mother, on.Far, stay: 9);
        Assert.Equal(on.Mother.Id.Value, PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(on.World, out var _)).FindNpc(on.Child.Id)!.CarriedBy);
        var tree = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(on.World))!;
        int stripped = Strip(tree);
        Assert.Equal(3, stripped);
        var old = WorldSnapshot.Deserialize(tree.ToJsonString());
        Assert.Null(old.FamilyRules.SmallChild);
        Assert.Null(old.FindNpc(on.Child.Id)!.CarriedBy);
        Assert.Null(old.FindNpc(on.Mother.Id)!.Arms);
    }

    private static int Strip(System.Text.Json.Nodes.JsonNode? node)
    {
        if (node is System.Text.Json.Nodes.JsonArray list) return list.Sum(Strip);
        if (node is not System.Text.Json.Nodes.JsonObject obj) return 0;
        return new[] { "SmallChild", "CarriedBy", "Arms" }.Count(obj.Remove) + obj.Sum(p => Strip(p.Value));
    }

    [Fact]
    public void A_month_of_the_village_keeps_every_carried_child_with_its_carrier_and_repeats_to_the_bit()
    {
        string Month(SmallChildRules? rules, out long taken)
        {
            var (world, clock) = Create(rules, seed: 3);
            var last = new Dictionary<long, CellCoord>();
            for (int h = 0; h < 30 * 24; h++)
            {
                clock.Run(world, 1);
                foreach (var child in world.AliveNpcIndex.Alive.Where(n => n.AgeYears(world.CurrentDate) < 5))
                {
                    if (child.CarriedBy is { } id && world.FindNpc(new NpcId(id)) is { IsAlive: true, Arms: { } arms } carrier && arms.Children.Contains(child.Id.Value))
                        Assert.Equal(carrier.CurrentLocation, child.CurrentLocation);
                    else if (rules is not null && last.TryGetValue(child.Id.Value, out var was) && was != child.CurrentLocation)
                        Assert.True(child.Household is not { } hh || world.FindHousehold(hh) is not { IsHomeless: false } home || home.Location == child.CurrentLocation
                            || child.AgeYears(world.CurrentDate) >= 3, $"criança {child.Id.Value} andou só para {child.CurrentLocation}");
                    last[child.Id.Value] = child.CurrentLocation;
                }
            }
            taken = world.InventionTally.ChildrenTaken;
            return WorldSnapshot.CanonicalHash(world);
        }
        string a = Month(SmallChildRules.Default, out long taken), b = Month(SmallChildRules.Default, out _);
        Assert.Equal(a, b);
        Assert.True(taken > 0);
        Assert.NotEqual(a, Month(null, out long none));
        Assert.Equal(0, none);
    }

    [Fact]
    public void The_snapshot_keeps_who_carries_whom_and_off_leaves_no_trace()
    {
        var (world, _, mother, child, far) = House(SmallChildRules.Default);
        Leave(world, mother, far, stay: 9);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(mother.Id.Value, back.FindNpc(child.Id)!.CarriedBy);
        Assert.Equal(mother.Arms!.Grams, back.FindNpc(mother.Id)!.Arms!.Grams);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));

        string off = WorldSnapshot.Serialize(House(null).World);
        Assert.DoesNotContain("\"SmallChild\":", off);
        Assert.DoesNotContain("\"CarriedBy\":", off);
        Assert.DoesNotContain("\"Arms\":", off);
    }

    [Theory]
    [InlineData("""{"SmallChild": {"UntilAgeYears": 0}}""", "SmallChild.UntilAgeYears")]
    [InlineData("""{"SmallChild": {"MinderFromAgeYears": 2}}""", "SmallChild.MinderFromAgeYears")]
    [InlineData("""{"SmallChild": {"AloneAccidentFactor": 0.5}}""", "SmallChild.AloneAccidentFactor")]
    [InlineData("""{"SmallChild": {"Nanny": 1}}""", "Nanny")]
    [InlineData("""{"SmallChild": {"Enabled": 1}}""", "SmallChild.Enabled")]
    [InlineData("""{"SmallChild": 3}""", "SmallChild")]
    public void A_bad_block_is_refused_naming_the_field(string json, string field)
    {
        var result = SmallChildScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        Assert.False(result.IsSuccess);
        Assert.Contains(field, result.Error!);
    }

    [Fact]
    public void The_scenario_changes_or_turns_off_the_rule()
    {
        var rules = ScenarioRunner.DefaultFamilyRules;
        Assert.Same(rules, SmallChildScenarioBlock.Apply("{}", rules).Value);
        Assert.Null(SmallChildScenarioBlock.Apply("""{"SmallChild": {"Enabled": false}}""", rules).Value!.SmallChild);
        Assert.Equal(6, SmallChildScenarioBlock.Apply("""{"SmallChild": {"UntilAgeYears": 6}}""", rules).Value!.SmallChild!.UntilAgeYears);
    }

    /// <summary>#869: o cliente vê a criança no colo enquanto a caminhada dura: quem leva de braços ocupados, a primeira à frente e a segunda às
    /// costas. Quem não leva nem é levado, e quem já chegou, não tem nada a mostrar.</summary>
    [Fact]
    public void On_the_way_the_client_sees_who_carries_and_who_rides_in_the_arms()
    {
        var (world, home, mother, child, far) = House(SmallChildRules.Default, weight: 7);
        var twin = Person(world, Sex.Female, 1, home, home.Location, mother, 6);
        Assert.Null(ChildCare.ViewOf(world, mother));
        Assert.Null(ChildCare.ViewOf(world, child));

        Leave(world, mother, far, stay: 9);
        Assert.Null(ChildCare.ViewOf(world, mother)); // no colo, mas parada em casa: nada a caminho
        long now = world.CurrentDate.TotalHours;
        mother.SetCurrentAction(ActionType.Travel, now);

        long first = mother.Arms!.Children[0], second = mother.Arms.Children[1];
        Assert.Equal(("carry", (long?)first), (ChildCare.ViewOf(world, mother)!.Pose, ChildCare.ViewOf(world, mother)!.With));
        Assert.Equal(("carried", (long?)mother.Id.Value), Shown(first));
        Assert.Equal(("riding", (long?)mother.Id.Value), Shown(second));
        Assert.Equal([child.Id.Value, twin.Id.Value], new[] { first, second }.Order());

        Arrive(world, mother, far);
        mother.SetCurrentAction(ActionType.Work, now);
        Assert.All([mother, child, twin], who => Assert.Null(ChildCare.ViewOf(world, who)));

        (string, long?) Shown(long id)
        {
            var view = ChildCare.ViewOf(world, world.FindNpc(new NpcId(id))!)!;
            return (view.Pose, view.With);
        }
    }
}
