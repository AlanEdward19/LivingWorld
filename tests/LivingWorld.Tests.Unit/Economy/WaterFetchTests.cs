using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Economy.Supply;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Economy;

/// <summary>AD-185: buscar água é viagem de verdade. Alguém da casa com tempo livre vai à fonte pela rota, bebe, enche o cântaro e
/// volta carregado; a despensa só recebe o que chegou em casa. Sem ninguém que possa ir, a ajuda dos seus traz a água.</summary>
public sealed class WaterFetchTests
{
    private static (WorldState World, TickContext Ctx) NewWorld(NaturalWaterRules? rules = null,
        LivingWorld.Domain.Population.Presence.PresenceRules? presence = null)
    {
        var (world, _) = ScenarioRunner.Create(17, naturalWaterRules: rules, presenceRules: presence);
        return (world, new TickContext(world, world.Rng, world.Scheduler));
    }

    private static ResourceType Water(WorldState world) => new(world.EconomyRules.WaterResourceId);

    private static void Drain(WorldState world, Household home) => home.Withdraw(Water(world), home.Stock.GetValueOrDefault(Water(world)));

    /// <summary>Uma casa com a fonte ao alcance (fora da célula dela) e dois crescidos: um sem emprego e outro.</summary>
    private static (Household Home, Npc Free, Npc Other, CellCoord Source) Scene(WorldState world,
        Func<Household, Npc, CellCoord, bool>? accept = null)
    {
        foreach (var home in world.Households.Where(h => !h.IsEmpty && !h.IsHomeless).OrderBy(h => h.Id.Value))
        {
            if (WaterFetch.SourceFor(world, home.Location) is not { } source || source.Cell == home.Location) continue;
            var grown = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 16).OrderBy(n => n.Id.Value).ToList();
            if (grown.Count < 2) continue;
            var free = grown[0];
            if (accept is not null && !accept(home, free, source.Cell)) continue;
            if (free.Employer is { } e) { world.FindWorkplace(e)?.Fire(free.Id); free.Fire(); }
            foreach (var n in grown) n.MoveTo(home.Location, world.CurrentDate.TotalHours);
            return (home, free, grown[1], source.Cell);
        }
        throw new InvalidOperationException("sem casa com a fonte ao alcance e dois crescidos");
    }

    private static long Now(WorldState world) => world.CurrentDate.TotalHours;

    [Fact]
    public void A_household_fed_by_the_source_restocks_food_below_the_target_not_at_half_of_it()
    {
        foreach (bool fetch in new[] { true, false })
        {
            var (world, _) = NewWorld(fetch ? null : NaturalWaterRules.Default with { Fetch = WaterFetchRules.Off });
            var market = MarketIndex.BuildForTick(world);
            var food = new ResourceType(world.EconomyRules.FoodResourceId);
            // uma casa com a fonte não mais longe que o mercado
            var home = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless).OrderBy(h => h.Id.Value).First(h =>
                market.NearestSelling(h.Location, food, Water(world)) is { } m
                && BehaviorDecisionSystem.WaterFromSource(world, h, m) == fetch);
            var free = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 16).OrderBy(n => n.Id.Value).First();
            free.CreditWallet(new Money(500));
            // a meta desta pessoa: a paciência (#163) e a prudência (#150) dela mudam a da casa
            double target = BehaviorDecisionSystem.ProvisionTargetFor(world, free, market) * LivingWorld.Simulation.Cognition.BiasMechanic.PatienceOf(world, free)
                * LivingWorld.Simulation.Cognition.PsycheMechanic.HoardFactor(world, free, world.CurrentDate.TotalHours);
            // comida a três quartos da meta, água cheia: com a água da fonte a casa repõe; comprando a água, ainda não
            long foodLevel = (long)Math.Floor(target * 0.75 * home.Members.Count);
            home.Withdraw(food, home.Stock.GetValueOrDefault(food));
            home.Deposit(food, foodLevel);
            home.Deposit(Water(world), 1000);

            Assert.Equal(fetch, BehaviorDecisionSystem.NeedsRestocking(world, free, market));
        }
    }

    [Fact]
    public void With_the_trip_on_the_daily_water_no_longer_fills_any_pantry()
    {
        var (world, ctx) = NewWorld();
        foreach (var h in world.Households) Drain(world, h);

        new NaturalWaterSystem().Tick(world, ctx);

        Assert.True(WaterFetch.On(world));
        Assert.All(world.Households, h => Assert.Equal(0, h.Stock.GetValueOrDefault(Water(world))));
    }

    [Fact]
    public void A_free_member_at_home_with_the_water_low_sets_out_for_the_nearest_source()
    {
        var (world, _) = NewWorld();
        var (home, free, _, source) = Scene(world);
        Drain(world, home);

        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));
        free.SetCurrentAction(ActionType.Travel, Now(world));

        Assert.Equal(source, WaterFetch.ErrandDestination(world, free));
        Assert.Equal(source, BehaviorDecisionSystem.TravelDestinationFor(world, free, MarketIndex.BuildForTick(world)));
    }

    /// <summary>AD-187: a caminho da água, a sede já urgente não acorda a pessoa de hora em hora (a decisão só mandaria seguir): ela
    /// acorda na chegada. Fora da ida, a mesma sede acorda na hora seguinte, como antes.</summary>
    [Fact]
    public void On_the_way_to_water_an_urgent_thirst_wakes_at_arrival_not_every_hour()
    {
        var (world, _) = NewWorld();
        var (home, free, _, _) = Scene(world);
        Drain(world, home);
        long now = Now(world);
        free.SetThirst(5, now);
        free.SetHunger(100, now);
        free.SetSleep(100, now);
        free.SetSocial(100, now);
        long arrival = now + 3;

        Assert.True(WaterFetch.WantsToFetch(world, free, now));
        free.SetCurrentAction(ActionType.Travel, now);
        Assert.True(WaterFetch.OnTheWay(world, free));
        long onTheWay = LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ComputeNextWakeTick(
            free, world.NeedsRules, world.ActionCatalog, now, world, travelArrivalTick: arrival);

        WaterFetch.Forget(world, free.Id.Value);
        long errand = LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ComputeNextWakeTick(
            free, world.NeedsRules, world.ActionCatalog, now, world, travelArrivalTick: arrival);

        Assert.Equal(arrival, onTheWay);
        Assert.Equal(now + 1, errand);
    }

    /// <summary>AD-187: a caminho da água, a fome à beira da morte ainda acorda (é o que faria largar a ida).</summary>
    [Fact]
    public void On_the_way_to_water_starving_hunger_still_wakes_before_arrival()
    {
        var (world, _) = NewWorld();
        var (home, free, _, _) = Scene(world);
        Drain(world, home);
        long now = Now(world);
        free.SetThirst(5, now);
        free.SetHunger(100 - WaterFetch.StarvingDeficit + 1, now); // um ponto antes do limiar que larga a ida
        Assert.True(WaterFetch.WantsToFetch(world, free, now));
        free.SetCurrentAction(ActionType.Travel, now);

        long wake = LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ComputeNextWakeTick(
            free, world.NeedsRules, world.ActionCatalog, now, world, travelArrivalTick: now + 500);

        Assert.True(wake < now + 500, $"acordou só em {wake - now} h");
        Assert.True(wake > now);
    }

    /// <summary>AD-187: perto de casa, a sede vai à fonte que a casa conhece (a de sempre), não à mais perto de onde está.</summary>
    [Fact]
    public void Thirst_near_home_goes_to_the_households_known_source()
    {
        var (world, _) = NewWorld();
        long now = Now(world);
        // perto de casa (a despensa ao alcance), numa célula de onde outra água fica mais perto que a da casa. #637: com a água rara (riacho
        // e nascentes) nem toda casa tem uma célula assim por perto: a cena é a primeira casa que tem
        CellCoord? found = null;
        CellCoord? Near(Household home, Npc free, CellCoord source)
        {
            for (int r = 1; r <= 8; r++)
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        var cell = new CellCoord(home.Location.X + dx, home.Location.Y + dy);
                        if (!world.Map.TryGetCell(cell, out var c) || c.HasWater) continue;
                        free.MoveTo(cell, now);
                        if (LivingWorld.Simulation.Invention.PersonalCarry.PantryOutOfReach(world, free, home)) continue;
                        if (NaturalWaterSystem.NearestWater(world, cell, world.NaturalWaterRules.Fetch.RadiusCells * 2) is { } near && near.Cell != source)
                            return cell;
                    }
            return null;
        }
        var (home, free, _, source) = Scene(world, (h, f, s) => (found = Near(h, f, s)) is not null);
        Drain(world, home);
        free.SetThirst(5, now);
        Assert.NotNull(found);
        free.MoveTo(found!.Value, now);

        bool sent = WaterFetch.ThirstSendsToSource(world, free, now, marketTicks: long.MaxValue, canPay: false);

        Assert.True(sent);
        int i = world.Invention!.WaterTripIndex(free.Id.Value);
        Assert.Equal(source, new CellCoord(world.Invention.WaterTrips![i].X, world.Invention.WaterTrips[i].Y));
    }

    [Fact]
    public void A_full_pantry_sends_nobody_to_the_source()
    {
        var (world, _) = NewWorld();
        var (home, free, _, _) = Scene(world);
        Drain(world, home);
        home.Deposit(Water(world), home.Members.Count * 5L);

        Assert.False(WaterFetch.WantsToFetch(world, free, Now(world)));
    }

    [Fact]
    public void Only_one_member_of_a_household_goes_at_a_time()
    {
        var (world, _) = NewWorld();
        var (home, free, other, _) = Scene(world);
        Drain(world, home);
        home.Deposit(Water(world), home.Members.Count * 2L); // abaixo de 3 dias, acima de 1: um vai por todos
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));
        free.SetCurrentAction(ActionType.Travel, Now(world));

        Assert.False(WaterFetch.WantsToFetch(world, other, Now(world)));
        Drain(world, home); // abaixo de um dia, vai mais de um
        Assert.True(WaterFetch.WantsToFetch(world, other, Now(world)));
    }

    [Fact]
    public void The_employed_member_stays_while_a_free_member_can_go_unless_the_water_is_almost_gone()
    {
        var (world, _) = NewWorld();
        var (home, free, other, _) = Scene(world);
        if (other.Employer is null) { var job = world.Workplaces.First(w => !w.Closed); job.Hire(other.Id); other.Hire(job.Id); }
        Drain(world, home);
        home.Deposit(Water(world), home.Members.Count * 1L); // abaixo de 3 dias, não abaixo de 1

        Assert.False(WaterFetch.WantsToFetch(world, other, Now(world)));
        Drain(world, home);
        Assert.True(WaterFetch.WantsToFetch(world, other, Now(world)));
        _ = free;
    }

    /// <summary>#1258: o morador sem emprego que está preso (a cadeia pode ficar a passos de casa) não vai buscar água: quem trabalha não espera por ele.</summary>
    [Fact]
    public void The_employed_member_does_not_wait_for_a_free_member_who_is_in_jail()
    {
        var (world, _) = NewWorld();
        var (home, _, other, _) = Scene(world);
        if (other.Employer is null) { var job = world.Workplaces.First(w => !w.Closed); job.Hire(other.Id); other.Hire(job.Id); }
        Drain(world, home);
        home.Deposit(Water(world), home.Members.Count * 1L);
        Assert.False(WaterFetch.WouldFetch(world, other));

        foreach (var id in home.Members)
            if (id != other.Id)
                (world.Crime!.Court ??= new LivingWorld.Simulation.Crime.CourtLedger()).Custody.Add(new LivingWorld.Simulation.Crime.Custody { Npc = id.Value });

        Assert.True(WaterFetch.WouldFetch(world, other));
    }

    [Fact]
    public void At_the_source_the_fetcher_drinks_and_fills_the_jug_but_the_pantry_waits_for_the_walk_home()
    {
        var (world, ctx) = NewWorld();
        var (home, free, _, source) = Scene(world);
        Drain(world, home);
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));
        free.SetCurrentAction(ActionType.Travel, Now(world));
        free.SetThirst(10, Now(world));

        free.MoveTo(source, Now(world));
        WaterFetch.OnArrived(world, ctx, free, source);

        int carried = world.Invention!.CarriedQuantity(free.Id.Value, Water(world).Id);
        Assert.InRange(carried, 1, world.InventionRules!.FootCarryKg * 1000 / world.InventionRules.UnitGramsOf(Water(world).Id));
        Assert.Equal(0, home.Stock.GetValueOrDefault(Water(world)));
        Assert.True(free.ThirstAt(Now(world)) > 10);
        Assert.True(WaterFetch.HeadingHome(world, free));
        Assert.Equal(home.Location, WaterFetch.ErrandDestination(world, free));
        Assert.True(LivingWorld.Simulation.Emergence.Mobility.LoadFactor(world, free) > 1.0); // a volta carregada é mais lenta
    }

    /// <summary>AD-191 (seed 22, pessoa 47): quem decide buscar água já na fonte enche ali e volta para casa carregado. Antes marcava
    /// uma ida à própria célula, voltava para casa vazio e ia de novo a cada hora, sem dormir nem comprar, até morrer de fome.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Deciding_to_fetch_while_at_the_source_fills_there_and_heads_home(bool noEmptyTrips)
    {
        var (world, _) = NewWorld(NaturalWaterRules.Default with { Fetch = WaterFetchRules.Default with { NoEmptyTrips = noEmptyTrips } });
        var (home, free, _, source) = Scene(world);
        Drain(world, home);
        free.MoveTo(source, Now(world));

        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));

        int carried = world.Invention!.CarriedQuantity(free.Id.Value, Water(world).Id);
        if (noEmptyTrips)
        {
            Assert.True(carried > 0);
            Assert.True(WaterFetch.HeadingHome(world, free));
        }
        else
        {
            Assert.Equal(0, carried); // o de antes: a ida marcada para a própria célula, de mãos vazias
            Assert.False(WaterFetch.HeadingHome(world, free));
        }
    }

    /// <summary>AD-191: o recipiente da casa que, cheio, passa do peso a pé (aqui um pote malfeito, de capacidade abaixo de uma unidade
    /// de água) fica em casa e a pessoa leva o cântaro simples. Antes saía com ele, voltava sem nada e ia de novo a cada hora.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_household_pot_too_heavy_to_carry_full_stays_home_and_the_jug_goes(bool noEmptyTrips)
    {
        var (world, ctx) = NewWorld(NaturalWaterRules.Default with { Fetch = WaterFetchRules.Default with { NoEmptyTrips = noEmptyTrips } });
        var (home, free, _, source) = Scene(world);
        var rules = world.InventionRules!;
        var ledger = world.Invention!;
        var m = rules.Materials.First(x => x.Formable && !x.CoatingOnly);
        var design = LivingWorld.Domain.Invention.Design.Create([LivingWorld.Simulation.Invention.CarryInvention.NeedSized(m, 8000)!.Value],
            free.Id.Value, 1, 0, 0, LivingWorld.Domain.Invention.DesignOrigin.Invented);
        ledger.AddDesign(design);
        ledger.MarkCarryDesign(design.Id);
        ledger.Items.Add(new LivingWorld.Domain.Invention.CraftedItem(ledger.NextItemId++, design.Id, home.Id.Value, free.City, 1, long.MaxValue, 10));
        ledger.Touch();
        var room = LivingWorld.Simulation.Invention.PersonalCarry.RoomOf(world, free);
        Assert.True(room.ItemId != 0 && room.WeightG < rules.UnitGramsOf(Water(world).Id), $"pote {room}");
        Drain(world, home);
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));
        free.SetCurrentAction(ActionType.Travel, Now(world));
        free.MoveTo(source, Now(world));

        WaterFetch.OnArrived(world, ctx, free, source);

        int carried = ledger.CarriedQuantity(free.Id.Value, Water(world).Id);
        if (noEmptyTrips) Assert.True(carried > 0, "com o cântaro simples a água vem");
        else Assert.Equal(0, carried); // o de antes: o pote não leva uma unidade e a volta é de mãos vazias
    }

    [Fact]
    public void The_water_reaches_the_pantry_only_when_the_fetcher_gets_home()
    {
        var (world, ctx) = NewWorld();
        var (home, free, _, source) = Scene(world);
        Drain(world, home);
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));
        free.SetCurrentAction(ActionType.Travel, Now(world));
        free.MoveTo(source, Now(world));
        WaterFetch.OnArrived(world, ctx, free, source);
        int carried = world.Invention!.CarriedQuantity(free.Id.Value, Water(world).Id);

        free.MoveTo(home.Location, Now(world));
        WaterFetch.OnArrived(world, ctx, free, home.Location);

        Assert.Equal(carried, home.Stock.GetValueOrDefault(Water(world)));
        Assert.Equal(0, world.Invention.CarriedQuantity(free.Id.Value, Water(world).Id));
        Assert.Null(world.Invention.WaterTrips);
    }

    [Fact]
    public void A_trip_in_progress_survives_a_snapshot_round_trip()
    {
        var (world, ctx) = NewWorld();
        var (home, free, _, source) = Scene(world);
        Drain(world, home);
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));
        free.SetCurrentAction(ActionType.Travel, Now(world));
        free.MoveTo(source, Now(world));
        WaterFetch.OnArrived(world, ctx, free, source);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(world.Invention!.WaterTrips, restored.Invention!.WaterTrips);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
    }

    [Fact]
    public void The_trip_ends_with_the_fetcher()
    {
        var (world, _) = NewWorld();
        var (home, free, _, _) = Scene(world);
        Drain(world, home);
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world)));

        LivingWorld.Simulation.Invention.PersonalCarry.Forget(world, free.Id.Value);

        Assert.Null(world.Invention!.WaterTrips);
    }

    [Fact]
    public void Running_the_village_brings_water_home_on_foot_without_thirst_deaths()
    {
        var (world, clock) = ScenarioRunner.Create(17);
        var sink = new DeathSink();
        var watched = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, sink);

        // a despensa inicial da vila dura ~45 dias: depois dela, a água só chega a pé
        watched.Run(world, 75 * world.Calendar.HoursPerDay);

        Assert.True(world.InventionTally.WaterTripsHome > 0, "ninguém trouxe água a pé");
        Assert.True(world.InventionTally.WaterUnitsHome > 0, "as idas não trouxeram água");
        Assert.Equal(0, sink.Dehydrated);
    }

    [Fact]
    public void Without_the_trip_the_old_fill_comes_back_byte_for_byte_in_the_daily_system()
    {
        var (world, ctx) = NewWorld(NaturalWaterRules.Default with { Fetch = WaterFetchRules.Off });
        foreach (var h in world.Households) Drain(world, h);
        var rules = world.NaturalWaterRules;
        var near = world.Households.Where(h => !h.IsEmpty && NaturalWaterSystem.WalkToWater(world, h.Location, rules.SearchRadiusCells) <= rules.MaxWalkTicks).ToList();
        Assert.NotEmpty(near);

        new NaturalWaterSystem().Tick(world, ctx);

        Assert.False(WaterFetch.On(world));
        Assert.All(near, h => Assert.Equal(h.Members.Count * (long)rules.DaysOfSupply, h.Stock.GetValueOrDefault(Water(world))));
    }

    [Fact]
    public void Without_presence_a_household_with_nobody_able_to_fetch_gets_water_from_its_own()
    {
        var (world, ctx) = NewWorld(presence: new LivingWorld.Domain.Population.Presence.PresenceRules()); // com a presença: WaterErrandTests (#202)
        // a criança pequena sozinha em casa (os crescidos foram embora) e alguém de afeto com água sobrando noutra casa
        var child = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) < 8).OrderBy(n => n.Id.Value).First();
        var home = world.FindHousehold(child.Household!.Value)!;
        var otherHome = world.Households.First(h => h.Id != home.Id && !h.IsEmpty);
        foreach (var m in home.Members.ToList())
            if (m != child.Id) { home.RemoveMember(m); otherHome.AddMember(m); world.FindNpc(m)!.JoinHousehold(otherHome.Id); }
        var helper = otherHome.Members.Select(m => world.FindNpc(m)!).First(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 20);
        foreach (var key in new[] { new LivingWorld.Domain.Population.Family.RelationshipKey(helper.Id, child.Id), new LivingWorld.Domain.Population.Family.RelationshipKey(child.Id, helper.Id) })
        {
            var bond = world.GetOrCreateRelationship(key, Now(world));
            for (int i = 0; i < 200 && bond.Affection < 90; i++) bond.ApplyEvent(LivingWorld.Domain.Population.Family.RelationshipEventType.Help, world.FamilyRules);
        }
        Drain(world, home);
        otherHome.Deposit(Water(world), 500);
        Assert.True(WaterFetch.NoFetcher(world, home));

        for (int day = 0; day < 60 && home.Stock.GetValueOrDefault(Water(world)) == 0; day++)
        {
            new LivingWorld.Simulation.Population.Family.MutualAidSystem().Tick(world, ctx);
            world.CurrentDate = world.CurrentDate.AddHours(world.Calendar.HoursPerDay);
        }

        Assert.True(home.Stock.GetValueOrDefault(Water(world)) > 0);
        Assert.True(world.InventionTally.WaterAidGiven > 0);
    }

    /// <summary>#414 (achado na vila de 100 anos, seed 10): o adulto cujo desenvolvimento não deixa viajar sozinho (o marco que regrediu na infância), viúvo e só, com a casa sem
    /// água: a ida à fonte virava "à toa" a cada hora (o marco a barra) e ele morria de sede a duas células da fonte. Agora não sai (como a criança) e o vizinho com água sobrando
    /// acode; quem viaja segue indo por conta própria.</summary>
    [Fact]
    public void An_adult_who_cannot_travel_alone_and_lives_alone_gets_water_from_the_neighbour()
    {
        var (world, _) = NewWorld();
        Assert.True(world.OntogenyRules.Enabled);
        var (home, free, other, _) = Scene(world);
        var elsewhere = world.Households.First(h => h.Id != home.Id && !h.IsEmpty && !h.IsHomeless && h.City == home.City);
        foreach (var m in home.Members.ToList())
            if (m != free.Id) { home.RemoveMember(m); elsewhere.AddMember(m); world.FindNpc(m)!.JoinHousehold(elsewhere.Id); }
        Drain(world, home);
        elsewhere.Deposit(Water(world), 500);
        free.SetThirst(5, Now(world));
        Assert.True(WaterFetch.WantsToFetch(world, free, Now(world))); // quem viaja vai à fonte
        WaterFetch.Forget(world, free.Id.Value);

        free.SetDevelopment(new LivingWorld.Domain.Ontogeny.DevelopmentState(0.4, 1.0, 1.0, 1.0, 1.0, 1.0, GrossMotorCeiling: 0.4));
        Assert.False(world.OntogenyRules.IsEligible(free.Development, ActionType.Travel));
        Assert.False(WaterFetch.WantsToFetch(world, free, Now(world))); // antes: marcava a ida que o marco desfazia
        Assert.False(WaterFetch.ThirstyWithoutWater(world, free, Now(world)));
        Assert.True(WaterFetch.NeighbourWatersChild(world, free, Now(world))); // antes: só para a criança
        Assert.True(home.Stock.GetValueOrDefault(Water(world)) > 0);
    }

    /// <summary>#1014: com sede urgente e moeda, quem está diante da banca sem água vai à fonte (antes esperava ali até morrer de sede); com
    /// água na banca, fica e compra. Quem ainda está longe não adivinha que ela secou.</summary>
    [Theory]
    [InlineData(0, true)]
    [InlineData(40, false)]
    public void Who_stands_thirsty_at_a_stall_without_water_goes_to_the_source(long stock, bool goes)
    {
        var (world, clock) = ScenarioRunner.Create(17);
        long now = Now(world);
        var (home, free, _, _) = Scene(world);
        foreach (var w in world.Workplaces.Where(w => w.Prices.ContainsKey(Water(world))))
        {
            w.SetPrice(Water(world), 1);
            w.Withdraw(Water(world), w.Stock.GetValueOrDefault(Water(world)));
            if (stock > 0) w.Deposit(Water(world), stock, world.EconomyRules);
        }
        var stall = world.Workplaces.First(w => w.City == home.City && w.Prices.ContainsKey(Water(world)));
        Drain(world, home);
        free.CreditWallet(new Money(50));
        free.MoveTo(new CellCoord(stall.Location.X + 5, stall.Location.Y), now);
        Assert.False(BehaviorDecisionSystem.SeesDry(free, stall, Water(world)));
        free.MoveTo(stall.Location, now);
        Assert.Equal(goes, BehaviorDecisionSystem.SeesDry(free, stall, Water(world)));
        free.SetThirst(5, now);

        clock.Run(world, 1);

        Assert.Equal(goes, world.Invention!.WaterTripIndex(free.Id.Value) >= 0);
    }

    /// <summary>#1014: com fome e sede urgentes, diante da banca sem água e com comida: compra e come primeiro, e só então vai à fonte. Se a sede
    /// mata antes de a compra acabar, vai à fonte direto; sem com que pagar a comida ou com a banca vazia, também. O preço da água, que a banca
    /// não tem, não conta.</summary>
    [Theory]
    [InlineData(500, 1, 50, false, true)]
    [InlineData(500, 15, 12, false, true)] // paga a comida, não a água
    [InlineData(500, 1, 5, false, false)] // paga a água, não a comida
    [InlineData(0, 1, 50, false, false)] // banca vazia
    [InlineData(500, 1, 50, true, false)] // a sede já no fim
    public void Hungry_and_thirsty_at_a_stall_with_food_only_buys_first_and_then_goes_to_the_source(
        long foodStock, long waterPrice, long purse, bool dying, bool buysFirst)
    {
        var (world, clock) = ScenarioRunner.Create(17);
        long now = Now(world);
        var (home, free, _, _) = Scene(world);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var stall = world.Workplaces.First(w => w.City == home.City && w.Prices.ContainsKey(food));
        foreach (var w in world.Workplaces.Where(w => w.Prices.ContainsKey(food)))
        {
            w.SetPrice(Water(world), waterPrice);
            w.SetPrice(food, 10);
            w.Withdraw(food, w.Stock.GetValueOrDefault(food));
            w.Withdraw(Water(world), w.Stock.GetValueOrDefault(Water(world)));
            if (foodStock > 0) w.Deposit(food, foodStock, world.EconomyRules);
        }
        Drain(world, home);
        home.Withdraw(food, home.Stock.GetValueOrDefault(food));
        free.TryDebitWallet(free.Wallet);
        free.CreditWallet(new Money(purse));
        free.MoveTo(stall.Location, now);
        free.SetHunger(3, now);
        long survival = (long)Math.Ceiling(100.0 / world.NeedsRules.ThirstDecayPerHour);
        free.SetThirst(dying ? 0 : 5, dying ? now - survival + 2 : now);

        clock.Run(world, 1);
        bool OnTheWay() => world.Invention!.WaterTripIndex(free.Id.Value) >= 0;
        Assert.Equal(!buysFirst, OnTheWay());
        if (!buysFirst) return;
        for (int h = 0; h < 4 && !OnTheWay(); h++) clock.Run(world, 1);

        Assert.True(OnTheWay(), "comprou e ficou na banca seca");
        Assert.True(free.HungerAt(Now(world)) > 50, $"saiu com a fome em {free.HungerAt(Now(world))}: não levou a comida");
    }

    /// <summary>#1014: "a sede mata antes?" usa a ida que o corpo faz: com as mesmas horas de vida, quem anda no passo comum compra e chega, e
    /// quem anda devagar chegaria morto, então vai direto.</summary>
    [Fact]
    public void Who_walks_slowly_leaves_for_the_source_with_the_hours_that_let_another_buy_first()
    {
        var (world, _) = ScenarioRunner.Create(17);
        long now = Now(world);
        var (home, free, _, _) = Scene(world);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var stall = world.Workplaces.First(w => w.City == home.City && w.Prices.ContainsKey(food));
        stall.SetPrice(food, 1);
        stall.Deposit(food, 500, world.EconomyRules);
        free.CreditWallet(new Money(50));
        free.SetHunger(3, now);
        (double height, double weight, double muscle) = (free.Height, free.Weight, free.MuscleMass);
        long Walk(double heavier)
        {
            free.SetBody(height, weight * heavier, muscle);
            return LivingWorld.Simulation.Emergence.Mobility.TravelTicks(world, free, free.CurrentLocation, WaterFetch.ThirstSource(world, free)!.Value.Cell,
                LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, free));
        }
        bool BuysFirst() => BehaviorDecisionSystem.BuysFoodFirst(world, free, stall, now, world.ActionCatalog, justBought: false);

        // o lugar mais perto de casa de onde o passo muda a ida em horas cheias
        foreach (int away in Enumerable.Range(1, 50).Select(k => k * 100))
        {
            free.MoveTo(new CellCoord(home.Location.X + away, home.Location.Y), now);
            if (WaterFetch.ThirstSource(world, free) is not null && Walk(12) > Walk(1)) break;
        }
        long common = Walk(1), slow = Walk(12);
        Assert.True(slow > common, $"{slow} contra {common} h");
        long buying = LivingWorld.Simulation.Objects.ObjectUse.DurationHours(world, free, ActionType.Buy, world.ActionCatalog);
        long survival = (long)Math.Ceiling(100.0 / world.NeedsRules.ThirstDecayPerHour);
        free.SetThirst(0, now - survival + buying + slow); // as horas que restam: a compra e a ida devagar, sem folga
        Assert.False(BuysFirst());

        Walk(1);
        Assert.True(BuysFirst());
    }

    /// <summary>#414 (achado na vila de 100 anos, seed 35): o marido abandonado e só fica sem teto (o abandono despeja quem fica sozinho), com a
    /// despensa sem água. A sede urgente não passava pelo portão da ida à fonte (só para quem tem casa) e ele morria em 33 h, à toa, a duas
    /// células da fonte. Sem teto, a sede leva à fonte do mesmo jeito.</summary>
    [Fact]
    public void A_person_left_homeless_with_an_urgent_thirst_still_sets_out_for_the_source()
    {
        var (world, _) = NewWorld();
        var (home, free, _, _) = Scene(world);
        var elsewhere = world.Households.First(h => h.Id != home.Id && !h.IsEmpty && !h.IsHomeless && h.City == home.City);
        foreach (var m in home.Members.ToList())
            if (m != free.Id) { home.RemoveMember(m); elsewhere.AddMember(m); world.FindNpc(m)!.JoinHousehold(elsewhere.Id); }
        Drain(world, home);
        home.Evict(Now(world));
        Assert.True(home.IsHomeless);
        free.SetThirst(5, Now(world));

        bool sent = WaterFetch.ThirstyWithoutWater(world, free, Now(world))
            && WaterFetch.ThirstSendsToSource(world, free, Now(world), marketTicks: long.MaxValue, canPay: false);

        Assert.True(sent, $"sem teto em {free.CurrentLocation}, sede {free.ThirstAt(Now(world))}: não saiu para a fonte");
    }

    private sealed class DeathSink : IWorldEventSink
    {
        public int Dehydrated;
        public void Record(WorldEvent evt)
        {
            if (evt.Kind == LivingWorld.Domain.History.WorldEventKind.Dehydration) Dehydrated++;
        }
    }
    /// <summary>AD-184: a hora de beber. Em casa e acordado, com a sede na linha da refeição (antes da urgência) e água no pote, bebe
    /// um copo; a criança pequena só com um crescido da casa ali acordado. Sem a regra, espera a urgência.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void At_home_and_awake_a_thirst_at_the_meal_line_is_quenched_from_the_pot(bool rule)
    {
        var (world, _) = NewWorld(NaturalWaterRules.Default with { Fetch = WaterFetchRules.Default with { DrinkAtMealLine = rule } });
        var (home, free, other, _) = Scene(world);
        long now = Now(world);
        home.Deposit(Water(world), 10);
        free.SetCurrentAction(ActionType.Idle, now);
        free.SetThirst(30, now); // abaixo da linha da refeição, acima da urgência
        Assert.Equal(rule, WaterFetch.SipAtHome(world, free, ActionType.Idle, 0, now));
        Assert.Equal(rule, free.ThirstAt(now) > 30);
        free.SetThirst(90, now);
        Assert.False(WaterFetch.SipAtHome(world, free, ActionType.Idle, 0, now)); // sem sede, não bebe
        // indo deitar: a noite levaria a sede à linha, bebe antes
        free.SetThirst(50, now);
        Assert.Equal(rule, WaterFetch.SipAtHome(world, free, ActionType.Sleep, 10, now));
    }

    [Fact]
    public void A_small_child_at_home_drinks_from_the_pot_only_with_a_grown_carer_there_awake()
    {
        var (world, _) = NewWorld();
        long now = Now(world);
        var child = world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) < world.NaturalWaterRules.Fetch.SelfDrinkAgeYears
            && n.Household is { } h && world.FindHousehold(h) is { IsHomeless: false }).OrderBy(n => n.Id.Value).First();
        var home = world.FindHousehold(child.Household!.Value)!;
        home.Deposit(Water(world), 10);
        child.MoveTo(home.Location, now);
        child.SetCurrentAction(ActionType.Idle, now);
        var grown = home.Members.Select(m => world.FindNpc(m)!).Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 8).ToList();
        foreach (var g in grown) g.MoveTo(new CellCoord(home.Location.X == 0 ? 1 : 0, home.Location.Y), now); // todos fora
        child.SetThirst(30, now);
        Assert.False(WaterFetch.SipAtHome(world, child, ActionType.Idle, 0, now));
        grown[0].MoveTo(home.Location, now);
        grown[0].SetCurrentAction(ActionType.Idle, now);
        Assert.True(WaterFetch.SipAtHome(world, child, ActionType.Idle, 0, now));
    }
    /// <summary>AD-184 (seed 8, pessoa 49): com fome à beira da morte e sede urgente, a ida à água segue (a sede mata antes). Antes a
    /// fome largava a ida a cada hora pela comida que não havia na banca, e a pessoa morria de sede parada, com água em casa.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_both_hunger_and_thirst_dire_the_water_trip_goes_on(bool rule)
    {
        var (world, _) = NewWorld(NaturalWaterRules.Default with { Fetch = WaterFetchRules.Default with { ThirstFirstWhenBothStarving = rule } });
        var (_, free, _, _) = Scene(world);
        long now = Now(world);
        free.SetHunger(0, now);
        free.SetThirst(10, now);
        Assert.Equal(rule, WaterFetch.ThirstFirst(world, free, now));
        free.SetThirst(90, now);
        Assert.False(WaterFetch.ThirstFirst(world, free, now)); // sem sede, a fome manda
    }
}
