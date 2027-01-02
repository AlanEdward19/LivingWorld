using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1020: o guarda anda pela cidade no turno dele e só atrapalha o furto que acontece à vista dele; a corte tem hora, e quem julga, o acusado e
/// quem denunciou vão a ela.</summary>
public class CityPatrol1020Tests(ITestOutputHelper output)
{
    private const int Seeds = 20, Enough = 18;

    private static CourtRules Court(PatrolRules? patrol) => new() { Patrol = patrol, GuardsPerHundred = 4, HireRefusal = 0 };

    /// <summary>A vila inteira com a guarda contratada e o caixa cheio.</summary>
    private static (WorldState World, WorldClock Clock, City City, Sink Sink) Village(ulong seed, PatrolRules? patrol)
    {
        var (world, _) = ScenarioRunner.Create(seed, crimeRules: CrimeRules.Default with { Court = Court(patrol) });
        var sink = new Sink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        clock.Run(world, 72);
        var city = world.FindActiveCity(world.Npcs.First(n => n.IsAlive).City)!;
        city.CreditTreasury(new Money(1_000_000));
        CityWatch.Review(world, Ctx(world, sink));
        return (world, clock, city, sink);
    }

    /// <summary>De hora em hora, ou no passo fino de 5 minutos.</summary>
    private static void Hours(WorldClock clock, WorldState world, int hours, bool fine)
    {
        if (fine) clock.Run(world, hours * 12, 300_000);
        else clock.Run(world, hours);
    }

    private static List<Npc> Guards(WorldState world, City city) => world.Crime!.Court!.CityOf(city.Id.Value)!.Guards.Select(g => world.FindNpc(new NpcId(g))!).ToList();

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_theft_near_the_patrol_works_out_less_than_one_far_from_it()
    {
        double Taken(ulong seed, bool near)
        {
            var (world, city) = CourtTests.Town(Court(new PatrolRules { ShiftHours = 24 }), treasury: 1_000_000, seed: seed);
            for (int i = 0; i < 30; i++) CourtTests.Resident(world, city, Honest, wallet: 300);
            CityWatch.Review(world, Ctx(world));
            long now = world.CurrentDate.TotalHours;
            var guards = Guards(world, city);
            Assert.NotEmpty(guards);
            var thief = CourtTests.Resident(world, city, Criminal);
            var scene = new CellCoord(5, 5);
            foreach (var g in guards) { g.SetCurrentAction(ActionType.Idle, now); g.MoveTo(near ? scene : new CellCoord(60, 5), now); }
            var victims = world.Npcs.Where(n => n.Id != thief.Id && !guards.Contains(n)).ToList();
            foreach (var v in victims) v.MoveTo(scene, now);
            thief.MoveTo(scene, now);
            var sink = new Sink();
            for (int i = 0; i < 40; i++)
                Theft.Commit(world, Ctx(world, sink), thief, TheftMotive.Opportunity,
                    new TheftTarget(TheftTargetKind.Person, victims[i % victims.Count], null, null, 0, 0, 5, 5, scene), world.Rng.OneShot($"t-{i}"));
            return sink.Of(WorldEventKind.TheftCommitted).Count(e => e.Payload.Contains("|levou|")) / 40.0;
        }

        int fewer = 0;
        double sumNear = 0, sumFar = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            double near = Taken(seed, true), far = Taken(seed, false);
            (sumNear, sumFar) = (sumNear + near, sumFar + far);
            if (near < far) fewer++;
        }
        output.WriteLine($"furtos consumados: {sumNear / Seeds:P0} perto da ronda, {sumFar / Seeds:P0} longe; menos perto em {fewer} de {Seeds}");
        Assert.True(fewer >= Enough, $"menos furtos perto da ronda em {fewer} de {Seeds}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public void The_guard_walks_the_town_on_shift_and_works_less_at_the_other_trade(bool fine)
    {
        (double Places, int Work) Week(PatrolRules? patrol)
        {
            var (world, clock, city, _) = Village(3, patrol);
            var guards = Guards(world, city);
            Assert.NotEmpty(guards);
            var seen = guards.ToDictionary(g => g.Id.Value, _ => new HashSet<(long Day, CellCoord At)>());
            int work = 0;
            for (int step = 0; step < 5 * 24 * (fine ? 12 : 1); step++)
            {
                if (fine) clock.Run(world, 1, 300_000);
                else clock.Run(world, 1);
                long now = world.CurrentDate.TotalHours;
                foreach (var g in guards.Where(g => g.IsAlive))
                {
                    int place = guards.IndexOf(g), from = place % 2 == 0 ? 14 : 6;
                    if (now % 24 < from || now % 24 >= from + 8) continue;
                    seen[g.Id.Value].Add((now / 24, g.CurrentLocation));
                    if (g.CurrentAction == ActionType.Work) work++;
                }
            }
            return (seen.Values.Average(s => s.Count) / 5, work);
        }

        var (on, off) = (Week(new PatrolRules()), Week(null));
        output.WriteLine($"lugares por turno: {on.Places:F1} com ronda, {off.Places:F1} sem; horas no outro ofício: {on.Work} e {off.Work}");
        Assert.True(on.Places >= 4 && on.Places > off.Places, $"lugares por turno {on.Places} e {off.Places}");
        Assert.True(on.Work < off.Work, $"horas no outro ofício {on.Work} e {off.Work}");
    }

    /// <summary>#1428: o chamado da guarda, uma hora antes do turno, não apaga a chegada de quem está a segundos do fim de uma ida; ele é acordado de novo quando o turno começa.</summary>
    [Fact]
    public void The_call_to_the_shift_leaves_an_earlier_wake_alone_and_comes_again_at_the_hour()
    {
        var (world, clock, city, _) = Village(3, new PatrolRules());
        clock.Run(world, 24); // os chamados do dia são marcados à meia-noite, com a guarda já contratada
        while (world.CurrentDate.Hour != 12) clock.Run(world, 1);
        clock.Run(world, 1, 2000); // passo fino
        var guard = Guards(world, city)[0]; // o primeiro posto começa às 14h: o chamado é às 13h
        long called = WorldMillis.FromHours(world.CurrentDate.TotalHours + 1), starts = WorldMillis.FromHours(world.CurrentDate.TotalHours + 2);
        while (world.CurrentDate.TotalMilliseconds < called - 2000) clock.Run(world, 1, 2000);
        world.ReplaceNpcWakeAtMs(guard.Id.Value, called + 30_000);
        while (world.CurrentDate.TotalMilliseconds < called + 2000) clock.Run(world, 1, 2000);
        Assert.Equal(called + 30_000, world.PendingWakeMsOf(guard.Id.Value));

        while (world.CurrentDate.TotalMilliseconds < starts - 2000) clock.Run(world, 1, 2000);
        world.ReplaceNpcWakeAtMs(guard.Id.Value, starts + 3 * WorldMillis.PerHour); // ocupado com outra coisa por horas
        while (world.CurrentDate.TotalMilliseconds < starts) clock.Run(world, 1, 2000);
        Assert.InRange(world.PendingWakeMsOf(guard.Id.Value)!.Value, starts, starts + 2000);
    }

    /// <summary>#1428: o guarda com um poder, só com falta de gente, segue a ronda: nem a conversa nem o poder o tiram do caminho.</summary>
    [Fact]
    public void A_lonely_guard_with_a_power_keeps_walking_the_round()
    {
        var extraordinary = LivingWorld.Simulation.Extraordinary.Culture.ExtraordinaryScenarioLoader.Load("""
            { "Extraordinary": { "Enabled": true, "Descriptors": [ { "Id": "p", "Source": "s", "Effects": ["soul.see-spirits"], "Mode": "Triggered", "Reliability": "Guaranteed" } ] } }
            """).Value!;
        var (world, _) = ScenarioRunner.Create(3, extraordinary: extraordinary, crimeRules: CrimeRules.Default with { Court = Court(new PatrolRules { ShiftHours = 24 }) });
        new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary)).Run(world, 82);
        var city = world.FindActiveCity(world.Npcs.First(n => n.IsAlive).City)!;
        city.CreditTreasury(new Money(1_000_000));
        CityWatch.Review(world, Ctx(world));
        long now = world.CurrentDate.TotalHours;
        var guards = Guards(world, city).Where(g => CivicDuty.Now(world, g, now, finished: false) == ActionType.Travel).ToList();
        Assert.NotEmpty(guards);
        foreach (var guard in guards)
        {
            guard.SetHunger(100, now);
            guard.SetThirst(100, now);
            guard.SetSleep(100, now);
            guard.SetSocial(18, now);
            guard.ImprintPersonality(guard.Personality with { Conscientiousness = 100, Impulsivity = 0 }); // a falta de gente espera o turno
            world.UpsertExtraordinaryCarrier(new(guard.Id, ["p"], true, "active", new(1, "", ""), null, 1));
        }
        LivingWorld.Tests.Shared.SimulationWakeTestHelper.WakeAllAlive(world);
        new LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem().Tick(world, Ctx(world));
        Assert.All(guards, g => Assert.Equal(ActionType.Travel, g.CurrentAction));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_court_sits_at_its_hour_with_the_judge_the_accused_and_the_accuser_there()
    {
        var (world, clock, city, sink) = Village(4, new PatrolRules());
        var judge = CourtSession.JudgeOf(world, Ctx(world, sink), city.Id)!;
        var adults = world.Npcs.Where(n => n.IsAlive && n.Id != judge.Id && n.City == city.Id && n.AgeYears(world.CurrentDate) is >= 20 and < 60 && !Guards(world, city).Contains(n)).Take(2).ToList();
        var (accused, accuser) = (adults[0], adults[1]);
        world.Crime!.Cases.Clear();
        var crime = new CrimeCase { Id = world.Crime.NextCaseId++, Kind = CrimeKind.Theft, Accused = accused.Id.Value, Offender = accused.Id.Value, Victim = accuser.Id.Value, City = city.Id.Value, Value = 20, Motive = "oportunidade", Witnesses = 1, Caught = true, ReportedBy = accuser.Id.Value, Tick = world.CurrentDate.TotalHours };
        world.Crime.Cases.Add(crime);
        for (int h = 0; h < 40 * 24 && !crime.Closed; h++)
        {
            clock.Run(world, 1);
            if (!crime.Closed) continue;
            Assert.Equal(10, world.CurrentDate.TotalHours % 24);
            var there = new[] { judge, accused, accuser }.Count(n => PlayerGround.PoseOf(world, n) is var at && Math.Max(Math.Abs(at.X - city.Location.X), Math.Abs(at.Y - city.Location.Y)) <= 24);
            output.WriteLine($"na corte: {there} de 3");
            Assert.True(there >= 2, $"só {there} de 3 foram à corte");
        }
        Assert.True(crime.Closed, "a corte nunca julgou");
    }

    [Fact]
    public void Without_the_judge_the_case_waits_for_the_next_court_and_only_once()
    {
        var (world, city) = CourtTests.Town(Court(new PatrolRules()));
        var judge = CourtTests.Resident(world, city, age: 60);
        var (accused, victim) = (CourtTests.Resident(world, city), CourtTests.Resident(world, city));
        Assert.Equal(judge.Id, CourtSession.JudgeOf(world, Ctx(world), city.Id)!.Id);
        judge.MoveTo(new CellCoord(60, 60), 0);
        var crime = new CrimeCase { Id = 1, Kind = CrimeKind.Theft, Accused = accused.Id.Value, Offender = accused.Id.Value, Victim = victim.Id.Value, City = city.Id.Value, Value = 20, Witnesses = 1, ReportedBy = victim.Id.Value };
        world.Crime!.Cases.Add(crime);
        Assert.True(CivicDuty.Handle(world, Ctx(world), "H", "-1"));
        Assert.Equal((false, true), (crime.Closed, crime.Postponed));
        Assert.True(CivicDuty.Handle(world, Ctx(world), "H", "-1"));
        Assert.True(crime.Closed);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Without_the_rule_the_world_is_the_one_of_before_and_with_it_a_save_in_the_middle_of_the_shift_goes_on_the_same()
    {
        var (world, clock) = ScenarioRunner.Create(6);
        clock.Run(world, 240);
        string saved = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Patrol\"", saved);
        Assert.DoesNotContain("\"Postponed\"", saved);

        foreach (bool fine in new[] { false, true })
        {
            var (alive, run, _, _) = Village(6, new PatrolRules());
            Hours(run, alive, 17, fine);
            var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(alive));
            Assert.Equal(WorldSnapshot.CanonicalHash(alive), WorldSnapshot.CanonicalHash(back));
            foreach (var w in new[] { alive, back }) Hours(new WorldClock(ScenarioRunner.DefaultSystems()), w, 24, fine);
            Assert.Equal(WorldSnapshot.CanonicalHash(alive), WorldSnapshot.CanonicalHash(back));
        }
    }

    /// <summary>Quem já está noutra estrada não é puxado para a ronda, e quem está fora do mapa não vigia nada.</summary>
    [Fact]
    public void A_guard_moving_house_or_out_of_the_map_is_not_on_the_round()
    {
        var (world, city) = CourtTests.Town(Court(new PatrolRules { ShiftHours = 24 }), treasury: 1_000_000);
        for (int i = 0; i < 30; i++) CourtTests.Resident(world, city, Honest, wallet: 300);
        CityWatch.Review(world, Ctx(world));
        var rules = world.CrimeRules!.Court!.Patrol!;
        var guard = Guards(world, city)[0];
        world.Crime!.Court!.CityOf(city.Id.Value)!.Guards.RemoveAll(g => g != guard.Id.Value);
        bool Watching() => CivicDuty.GuardInSight(world, rules, city.Id, guard.CurrentLocation, -1, -1) is not null;
        bool Walking() => CivicDuty.Now(world, guard, world.CurrentDate.TotalHours, finished: true) is not null;
        var home = Home(world, guard.CurrentLocation, guard);
        home.JoinCity(city.Id);
        Assert.Equal((true, true), (Watching(), Walking()));

        var elsewhere = new City(world.NextCityId(), new CellCoord(60, 60), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(elsewhere);
        home.BeginRelocation(elsewhere.Id);
        Assert.Equal((false, false), (Watching(), Walking()));
        home.CompleteRelocation(city.Id);
        Assert.True(Watching());

        guard.SetWardrobe(new LivingWorld.Domain.Objects.WardrobeState([], 0, 0, 1, Fresh: false, LastBuyDay: -1) { Trip = new LivingWorld.Domain.Objects.ClothesTrip(1, 0, 10_000_000, true) });
        Assert.Equal((false, false), (Watching(), Walking()));
    }

    /// <summary>A lista dos lugares fica pronta de uma pergunta para a outra: tem de acompanhar a casa que esvazia, a família sem teto que ergue abrigo onde está e a
    /// banca que fecha, senão o mundo salvo e reaberto seguiria outro caminho.</summary>
    [Fact]
    public void The_round_follows_who_moves_out_who_takes_shelter_and_what_closes()
    {
        var (world, city) = CourtTests.Town(Court(new PatrolRules()), treasury: 0);
        int stride = new PatrolRules().StrideCells;
        CellCoord At(int n) => new(city.Location.X + n * stride, city.Location.Y);
        Household Family(int n)
        {
            var home = Home(world, At(n), CourtTests.Resident(world, city, Honest, wallet: 0));
            home.JoinCity(city.Id);
            return home;
        }
        var (first, second) = (Family(1), Family(2));
        var shop = new Workplace(world.NextWorkplaceIdAndAdvance(), world.EconomyCatalog.MarketLocationTypeIds.Select(id => new LocationType(id)).First(), At(3), 1, [], new Dictionary<ResourceType, long>(), Money.Zero, new Dictionary<ResourceType, long>(), city.Id);
        world.AddWorkplace(shop);
        CellCoord? Next(int skip) => world.WatchRoundOf(city.Id, stride).Next(At(0), back: false, skip);
        Assert.Equal((At(1), At(2), At(3)), (Next(0), Next(1), Next(2)));

        shop.SetClosed(true);
        Assert.Equal(At(2), Next(2)); // com menos lugares, o último deles
        shop.SetClosed(false);
        first.Evict(world.CurrentDate.TotalHours);
        Assert.Equal((At(2), At(3)), (Next(0), Next(1)));
        first.TakeShelter(first.Location, world.CurrentDate.TotalHours);
        Assert.Equal(At(1), Next(0));
        second.RemoveMember(second.Members[0]);
        Assert.Equal((At(1), At(3)), (Next(0), Next(1)));
        Assert.Equal(At(3), world.WatchRoundOf(city.Id, stride).Next(At(0), back: true, skip: 0)); // o segundo guarda anda ao contrário
    }

    [Fact]
    public void Who_waits_in_prison_sees_the_hour_the_court_sits()
    {
        long Left(PatrolRules? patrol, long hour, bool outlaw = false)
        {
            var (world, city) = CourtTests.Town(Court(patrol));
            var npc = CourtTests.Resident(world, city);
            world.CurrentDate = world.CurrentDate.AddHours(hour);
            CourtCustody.Put(world, npc, CustodyKind.Awaiting, -1, Here, null, world.CurrentDate.TotalHours);
            if (outlaw) world.Crime!.Court!.Outlaws.Add(new Outlaw { Npc = npc.Id.Value, City = city.Id.Value });
            return PlayerCustody.View(world, npc)!.RemainingMs!.Value / 3_600_000;
        }
        long every = CrimeRules.Default.Justice.CourtEveryDays * 24;
        Assert.Equal(every - 5, Left(null, 5));
        Assert.Equal((5L, 1L, every, every - 5), (Left(new PatrolRules(), 5), Left(new PatrolRules(), 9), Left(new PatrolRules(), 10), Left(new PatrolRules(), 15)));
        Assert.Equal(every - 5, Left(new PatrolRules(), 5, outlaw: true)); // o fora da lei que voltou é julgado na virada do dia
    }
}
