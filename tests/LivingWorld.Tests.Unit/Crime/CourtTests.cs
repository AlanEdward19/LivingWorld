using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#165: a corte presidida por gente, a guarda paga pela cidade, a cadeia e a fiança que conservam a moeda, a pena que cresce com o
/// dano e a reincidência e cai com a fome, a denúncia que volta e a má fama no emprego, no casamento e na ajuda.</summary>
public class CourtTests
{
    private const int Seeds = 20, Enough = 18; // o aceite da issue: ≥ 18 de 20 pares da mesma semente

    private static readonly int Hpd = Calendar.HoursPerDay;

    internal static (WorldState World, City City) Town(CourtRules? court = null, JusticeRules? justice = null, long treasury = 0, ulong seed = 1, TheftRules? theft = null,
        LivingWorld.Domain.Ontogeny.OntogenyRules? ontogeny = null)
    {
        var world = New(theft, CrimeRules.Default with { Court = court ?? new CourtRules(), Justice = justice ?? new JusticeRules() }, seed, ontogeny: ontogeny);
        var city = new City(world.NextCityId(), Here, 0, null, AggregatePopulationPool.Empty);
        if (treasury > 0) city.CreditTreasury(new Money(treasury));
        world.AddCity(city);
        return (world, city);
    }

    internal static Npc Resident(WorldState world, City city, Personality? personality = null, long wallet = 0, NpcId? father = null, int age = 30,
        Sex sex = Sex.Male, string name = "Rui")
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), name, sex, WorldDate.Epoch(Calendar).AddYears(-age), new CultureId(1), Here, null, father,
            household: null, health: 100, personality: personality ?? Average, profession: new ProfessionType(1), currentLocation: Here, city: city.Id);
        if (wallet > 0) npc.CreditWallet(new Money(wallet));
        world.AddNpc(npc);
        return npc;
    }

    private static void Pass(WorldState world, long hours) => world.CurrentDate = world.CurrentDate.AddHours(hours);

    private static Household House(WorldState world, City city, CellCoord at, params Npc[] members)
    {
        var home = Home(world, at, members);
        home.JoinCity(city.Id);
        return home;
    }

    private static CrimeCase Case(WorldState world, City city, Npc accused, Npc? victim, CrimeKind kind = CrimeKind.Theft, long value = 20,
        string motive = "oportunidade", int witnesses = 1, bool caught = false, bool reported = true)
    {
        var crime = new CrimeCase
        {
            Id = world.Crime!.NextCaseId++,
            Kind = kind,
            Offender = accused.Id.Value,
            Accused = accused.Id.Value,
            Victim = victim?.Id.Value ?? -1,
            City = city.Id.Value,
            Value = value,
            Motive = motive,
            Witnesses = witnesses,
            Caught = caught,
            ReportedBy = reported ? victim?.Id.Value ?? -1 : -1,
        };
        if (victim is not null) crime.Knowers.Add(new CaseKnower { Npc = victim.Id.Value, Accused = accused.Id.Value, Value = value });
        world.Crime.Cases.Add(crime);
        return crime;
    }

    private static string[] LastVerdict(Sink sink) => sink.Of(WorldEventKind.Verdict).Last().Payload.Split('|');

    // --- a autoridade como pessoa ---

    [Fact]
    public void A_judge_convicts_their_own_child_less_than_a_stranger()
    {
        int Convictions(ulong seed, bool related)
        {
            var (world, city) = Town(new CourtRules { Judge = JudgeChoice.Eldest, AppealChance = 0 }, seed: seed);
            var judge = Resident(world, city, age: 60);
            var victim = Resident(world, city);
            int convicted = 0;
            for (int i = 0; i < 40; i++)
            {
                var accused = Resident(world, city, wallet: 500, father: related ? judge.Id : null);
                var sink = new Sink();
                CourtSession.Try(world, Ctx(world, sink), Case(world, city, accused, victim), world.Rng.OneShot($"trial-{i}"));
                var verdict = LastVerdict(sink);
                Assert.Equal(judge.Id.Value.ToString(), verdict[8]); // quem julgou fica no veredito
                if (verdict[4] == "culpado") convicted++;
            }
            return convicted;
        }

        int fewer = Enumerable.Range(1, Seeds).Count(s => Convictions((ulong)s, related: true) < Convictions((ulong)s, related: false));
        Assert.True(fewer >= Enough, $"o juiz pai do acusado condenou menos em {fewer} de {Seeds}");
    }

    [Fact]
    public void An_impartial_court_does_not_look_at_kinship_and_a_feared_accused_is_convicted_less()
    {
        var (world, city) = Town(new CourtRules { Partiality = 0 });
        var judge = Resident(world, city, age: 60);
        var son = Resident(world, city, father: judge.Id);
        Assert.Equal(0, CourtSession.Bias(world, judge, son, -1, 0));

        var (partial, town) = Town();
        var other = Resident(partial, town, age: 60);
        var accused = Resident(partial, town);
        Assert.Equal(0, CourtSession.Bias(partial, other, accused, -1, 0));
        var record = partial.Crime!.EnsureRecord(accused.Id.Value);
        (record.Infamy, record.ViolentInfamy) = (80, 80);
        Assert.True(CourtSession.Bias(partial, other, accused, -1, 0) < 0, "o medo do violento devia pesar");
        Violence.AddGrudge(partial, other.Id.Value, accused.Id.Value, "agressao", 100, 0);
        Assert.True(CourtSession.Bias(partial, other, accused, -1, 0) > 0, "a mágoa do juiz devia pesar mais que o medo");
    }

    [Fact]
    public void The_lord_is_the_richest_and_the_heir_succeeds_and_a_judge_never_judges_their_own_case()
    {
        var (world, city) = Town(justice: new JusticeRules { Authority = JusticeAuthority.Lord });
        var lord = Resident(world, city, wallet: 1000, age: 50);
        var heir = Resident(world, city, wallet: 1, father: lord.Id, age: 25);
        var rich = Resident(world, city, wallet: 500);
        var sink = new Sink();
        Assert.Equal(lord.Id, CourtSession.JudgeOf(world, Ctx(world, sink), city.Id)!.Id);

        CourtSession.Try(world, Ctx(world, sink), Case(world, city, lord, rich), world.Rng.OneShot("own"));
        Assert.NotEqual(lord.Id.Value.ToString(), LastVerdict(sink)[8]);

        lord.Die(world.CurrentDate);
        world.AliveNpcIndex.OnDied(lord);
        Assert.Equal(heir.Id, CourtSession.JudgeOf(world, Ctx(world, sink), city.Id)!.Id); // o herdeiro, não o mais rico
        Assert.EndsWith("|juiz|heranca", sink.Of(WorldEventKind.OfficeTaken).Last().Payload);
    }

    // --- a guarda ---

    [Fact]
    public void Guards_are_residents_paid_by_the_city_and_leave_when_it_cannot_pay()
    {
        var (world, city) = Town(new CourtRules { GuardsPerHundred = 10 }, treasury: 1000);
        for (int i = 0; i < 20; i++) Resident(world, city);
        long coin = Coin(world);
        CityWatch.Review(world, Ctx(world));
        var guards = world.Crime!.Court!.CityOf(city.Id.Value)!.Guards.ToList();
        Assert.Equal(2, guards.Count);
        Assert.Equal(10, CityWatch.Density(world, city.Id));

        CityWatch.Review(world, Ctx(world));
        Assert.All(guards, id => Assert.True(world.FindNpc(new NpcId(id))!.Wallet.Amount > 0));
        Assert.Equal(coin, Coin(world));

        Assert.True(city.TryDebitTreasury(city.Treasury).IsSuccess);
        CityWatch.Review(world, Ctx(world));
        Assert.Empty(world.Crime.Court.CityOf(city.Id.Value)!.Guards);
        Assert.Equal(0, CityWatch.TheftEffect(world, city.Id));
    }

    [Fact]
    public void More_guards_mean_fewer_successful_thefts_per_person_year()
    {
        double PerPersonYear(ulong seed, double guards)
        {
            var (world, city) = Town(new CourtRules { GuardsPerHundred = guards, HireRefusal = 0 }, treasury: 1_000_000, seed: seed,
                theft: TheftRules.Default with { OpportunityPerYear = 2 });
            for (int i = 0; i < 50; i++) House(world, city, new CellCoord(1 + i % 10, 1 + i / 10), Resident(world, city, i % 2 == 0 ? Criminal : Honest, wallet: 300));
            var sink = new Sink();
            var system = new CrimeSystem();
            const int days = 180;
            CityWatch.Review(world, Ctx(world, sink));
            for (int day = 1; day <= days; day++)
            {
                Pass(world, Hpd);
                system.Tick(world, Ctx(world, sink));
                foreach (var evt in world.Scheduler.Snapshot().Where(e => e.TargetTick <= world.CurrentDate.TotalHours).ToList())
                {
                    world.Scheduler.Cancel(evt.Id);
                    if (evt.SystemName == CrimeSystem.SystemName) system.HandleEvent(world, Ctx(world, sink), evt);
                }
            }
            return sink.Of(WorldEventKind.TheftCommitted).Count(e => e.Payload.Contains("|levou|")) / (50.0 * days / 360);
        }

        int fewer = Enumerable.Range(1, Seeds).Count(s => PerPersonYear((ulong)s, 4) < PerPersonYear((ulong)s, 0));
        Assert.True(fewer >= Enough, $"menos furtos com guarda em {fewer} de {Seeds}");
    }

    // --- prisão e fiança ---

    [Fact]
    public void A_prisoner_eats_from_home_then_from_kin_then_from_the_city_and_coin_is_conserved()
    {
        var (world, city) = Town(treasury: 100);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var father = Resident(world, city, age: 60);
        var prisoner = Resident(world, city, father: father.Id);
        var own = House(world, city, new CellCoord(3, 3), prisoner);
        var kin = House(world, city, new CellCoord(4, 4), father);
        own.Deposit(food, 1);
        kin.Deposit(food, 1);
        foreach (var home in new[] { own, kin }) home.Deposit(water, 100);
        var stall = Shop(world, 4, new CellCoord(5, 5), new() { [food.Id] = 1 }, prices: new() { [food.Id] = 7 });
        stall.JoinCity(city.Id);
        long coin = Coin(world);
        Assert.True(CourtCustody.Arrest(world, Ctx(world), prisoner, 1, "furto", "guarda"));

        void Starve() { prisoner.SetHunger(5, 0); Assert.True(CourtCustody.Hold(world, prisoner, 0)); }
        Starve();
        Assert.Equal((0L, 1L), (own.Stock.GetValueOrDefault(food), kin.Stock.GetValueOrDefault(food)));
        Assert.True(prisoner.HungerAt(0) > 5);
        Starve();
        Assert.Equal((0L, 1L), (kin.Stock.GetValueOrDefault(food), stall.Stock.GetValueOrDefault(food)));
        Starve();
        Assert.Equal((0L, 93L, 7L), (stall.Stock.GetValueOrDefault(food), city.Treasury.Amount, stall.Treasury.Amount));
        Assert.False(world.Crime!.Court!.CustodyOf(prisoner.Id.Value)!.Unfed);
        Starve(); // ninguém mais tem: a corte solta sob palavra no dia seguinte
        Assert.True(world.Crime.Court.CustodyOf(prisoner.Id.Value)!.Unfed);
        Assert.Equal(coin, Coin(world));
    }

    [Fact]
    public void The_family_pays_bail_the_city_gives_it_back_at_the_trial_and_coin_is_conserved()
    {
        var (world, city) = Town(new CourtRules { BailPayChance = 1, BailFleeChance = 0 });
        Resident(world, city, age: 70); // quem julga
        var father = Resident(world, city, wallet: 5000, age: 60);
        var accused = Resident(world, city, father: father.Id);
        var victim = Resident(world, city);
        var crime = Case(world, city, accused, victim, value: 150, caught: true);
        long coin = Coin(world);
        var sink = new Sink();

        Assert.True(CourtSession.OnReported(world, Ctx(world, sink), crime, accused, world.Rng.OneShot("r")));
        Assert.Null(world.Crime!.Court!.CustodyOf(accused.Id.Value)); // solto
        var bond = Assert.Single(world.Crime.Court.Bonds);
        Assert.Equal((father.Id.Value, 600L, 600L, 4400L), (bond.Payer, bond.Coin, city.Treasury.Amount, father.Wallet.Amount)); // 2 × (150 + 150)
        Assert.Contains("|fianca|600|", Assert.Single(sink.Of(WorldEventKind.Released)).Payload);

        CourtSession.Try(world, Ctx(world, sink), crime, world.Rng.OneShot("t"));
        Assert.Empty(world.Crime.Court.Bonds);
        Assert.True(father.Wallet.Amount >= 5000 - world.CrimeRules!.Court!.PardonFee); // devolvida (menos o perdão, se houve)
        Assert.Equal(coin, Coin(world));
    }

    [Fact]
    public void Someone_who_flees_on_bail_loses_it_to_the_city_and_becomes_an_outlaw()
    {
        var (world, city) = Town(new CourtRules { BailPayChance = 1, BailFleeChance = 1 });
        Resident(world, city, age: 70);
        var accused = Resident(world, city, wallet: 5000);
        var crime = Case(world, city, accused, Resident(world, city), value: 150, caught: true);
        CourtSession.OnReported(world, Ctx(world), crime, accused, world.Rng.OneShot("r"));
        long coin = Coin(world);
        CourtSession.Try(world, Ctx(world), crime, world.Rng.OneShot("t"));

        Assert.False(accused.IsAlive);
        Assert.Empty(world.Crime!.Court!.Bonds);
        Assert.Equal(accused.Id.Value, Assert.Single(world.Crime.Court.Outlaws).Npc);
        Assert.Equal(coin, Coin(world));
    }

    // --- a pena proporcional ---

    /// <summary>#733: a pena é do cenário. O mesmo furto, com a cadeia mais perto no JSON, deixa de ser só reposição.</summary>
    [Fact]
    public void The_scenario_writes_the_penalty_and_the_same_theft_ends_in_jail()
    {
        string Degree(string court)
        {
            var rules = WorldRulesScenarioLoader.LoadCrime("{\"Crime\":{\"Justice\":{\"ConvictBase\":1},\"Court\":" + court + "}}");
            Assert.True(rules.IsSuccess, rules.Error);
            var (world, city) = Town(rules.Value!.Court, rules.Value.Justice, treasury: 10_000);
            Resident(world, city, age: 70);
            var sink = new Sink();
            var thief = Resident(world, city);
            CourtSession.Try(world, Ctx(world, sink), Case(world, city, thief, Resident(world, city), value: 16), world.Rng.OneShot("b"));
            return $"{LastVerdict(sink)[5]} {world.Crime!.Court!.CustodyOf(thief.Id.Value) is not null}";
        }

        Assert.Equal("reposicao False", Degree("{}"));
        Assert.Equal("cadeia True", Degree("""{"LabourFrom":0.01,"JailFrom":0.02}"""));
    }

    /// <summary>Os dois extremos que a #200 reprova: o faminto reincidente sem consequência nenhuma e o banido no segundo furto de pão.</summary>
    [Fact]
    public void Repeated_bread_theft_always_has_a_consequence_that_grows_and_never_is_banishment()
    {
        var (world, city) = Town(new CourtRules { Judge = JudgeChoice.Eldest }, new JusticeRules { ConvictBase = 1 }, treasury: 10_000);
        Resident(world, city, age: 70);
        var victim = Resident(world, city);
        var thief = Resident(world, city); // sem moeda nenhuma
        var home = House(world, city, new CellCoord(2, 2), thief);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        var stall = Shop(world, 4, new CellCoord(5, 5), new() { [food.Id] = 1000 }, prices: new() { [food.Id] = 2 });
        stall.JoinCity(city.Id);
        long coin = Coin(world);
        var sink = new Sink();
        var degrees = new List<string>();
        for (int i = 0; i < 8; i++)
        {
            home.Withdraw(food, home.Stock.GetValueOrDefault(food));
            long owed = world.Crime!.Court?.Debts.Sum(d => d.Coin) ?? 0;
            CourtSession.Try(world, Ctx(world, sink), Case(world, city, thief, victim, value: 16, motive: "fome"), world.Rng.OneShot($"b{i}"));
            degrees.Add(LastVerdict(sink)[5]);
            Assert.True(world.Crime.Court!.Debts.Sum(d => d.Coin) >= owed + 16, $"{i + 1}ª condenação sem consequência ({degrees[^1]})");
            Assert.Equal(14, home.Stock.GetValueOrDefault(food)); // o socorro em comida vem com a sentença
            world.Crime.Court.Custody.Clear();
        }
        Assert.True(thief.IsAlive, "banido por pão");
        Assert.Equal("reposicao", degrees[0]);
        Assert.Equal("reposicao", degrees[1]);
        Assert.Equal("trabalho", degrees[^1]);
        Assert.All(degrees, d => Assert.Contains(d, new[] { "reposicao", "trabalho" })); // nunca preso, açoitado nem banido
        Assert.Equal(coin, Coin(world));
    }

    [Fact]
    public void The_sentence_grows_with_the_damage_and_the_record_and_banishment_comes_last()
    {
        var (world, city) = Town();
        var thief = Resident(world, city);
        SentenceDegree Of(long value, int priors, string motive = "oportunidade")
        {
            var crime = new CrimeCase { Kind = CrimeKind.Theft, Value = value, Motive = motive };
            return CourtSession.DegreeOf(world, crime, priors, CourtSession.Gravity(world, crime, priors, 1.0));
        }
        Assert.Equal(SentenceDegree.Restitution, Of(20, 0));
        Assert.Equal(SentenceDegree.Labour, Of(100, 0));
        Assert.Equal(SentenceDegree.Jail, Of(100, 1));
        Assert.Equal(SentenceDegree.Flogging, Of(100, 3));
        Assert.Equal(SentenceDegree.Banishment, Of(100, 5));
        Assert.Equal(SentenceDegree.Flogging, Of(99, 9)); // o furto miúdo nunca bane
        Assert.Equal(SentenceDegree.Labour, Of(500, 9, "fome")); // a casa não perde quem a alimenta
        for (int priors = 0; priors < 8; priors++) Assert.True(Of(150, priors) <= Of(150, priors + 1));
    }

    [Theory]
    [InlineData(20, 0)]
    [InlineData(100, 1)]
    [InlineData(100, 5)]
    public void Damaging_a_building_is_judged_and_paid_as_a_property_crime_of_the_same_value(long value, int priors)
    {
        var (world, _) = Town();
        CrimeCase Of(CrimeKind kind) => new() { Kind = kind, Value = value, Motive = "raiva" };
        var (damage, theft) = (Of(CrimeKind.Damage), Of(CrimeKind.Theft));
        Assert.Equal(CourtSession.Owed(world, theft), CourtSession.Owed(world, damage));
        Assert.Equal(CourtSession.DegreeOf(world, theft, priors, CourtSession.Gravity(world, theft, priors, 1.0)),
            CourtSession.DegreeOf(world, damage, priors, CourtSession.Gravity(world, damage, priors, 1.0)));
    }

    [Fact]
    public void A_penniless_convict_repays_the_victim_with_days_of_work_and_coin_is_conserved()
    {
        var (world, city) = Town(justice: new JusticeRules { ConvictBase = 1 }, treasury: 500);
        Resident(world, city, age: 70);
        var victim = Resident(world, city);
        var thief = Resident(world, city);
        long coin = Coin(world);
        CourtSession.Try(world, Ctx(world), Case(world, city, thief, victim, value: 5), world.Rng.OneShot("w"));
        var court = world.Crime!.Court!;
        Assert.Contains(court.Debts, d => d.Creditor == victim.Id.Value && d.Coin == 5);
        for (int day = 0; day < 60; day++) CourtCustody.PayDebts(world, court, 0);
        Assert.Equal(5, victim.Wallet.Amount);
        Assert.Empty(court.Debts);
        Assert.Equal(coin, Coin(world));
    }

    // --- perdão, apelação, asilo e fora da lei ---

    [Fact]
    public void A_judge_can_pardon_a_grave_sentence_down_to_jail_and_a_weak_case_can_be_appealed()
    {
        var (world, city) = Town(new CourtRules { PardonBase = 1, AppealChance = 0 }, new JusticeRules { ConvictBase = 1, ExecutionShare = 0 });
        Resident(world, city, age: 70);
        var killer = Resident(world, city);
        var sink = new Sink();
        CourtSession.Try(world, Ctx(world, sink), Case(world, city, killer, Resident(world, city), CrimeKind.Homicide), world.Rng.OneShot("p"));
        Assert.True(killer.IsAlive);
        Assert.Equal(CustodyKind.Sentence, world.Crime!.Court!.CustodyOf(killer.Id.Value)!.Kind);
        Assert.Contains("|banimento|cadeia|0", Assert.Single(sink.Of(WorldEventKind.Pardoned)).Payload);

        int appealed = 0, overturned = 0;
        for (int i = 0; i < 100; i++)
        {
            var (w, c) = Town(new CourtRules { AppealChance = 1 }, new JusticeRules { ConvictBase = 0.5, ConvictPerWitness = 0 }, seed: (ulong)i + 1);
            Resident(w, c, age: 70);
            Resident(w, c, age: 60);
            var s = new Sink();
            CourtSession.Try(w, Ctx(w, s), Case(w, c, Resident(w, c), Resident(w, c), CrimeKind.Homicide), w.Rng.OneShot("a"));
            if (LastVerdict(s)[9] != "apelacao") continue;
            appealed++;
            if (LastVerdict(s)[4] == "inocentado") overturned++;
        }
        Assert.InRange(appealed, 30, 70);
        Assert.InRange(overturned, 1, appealed - 1);
    }

    [Fact]
    public void Asylum_exists_only_where_the_scenario_declares_it_and_ends_in_surrender_or_exile()
    {
        var justice = new JusticeRules { ReportChance = 1, FearSilence = 0, HomicideFleeChance = 1 };
        foreach (bool surrender in new[] { true, false })
        {
            var (world, city) = Town(new CourtRules { AsylumLocationTypeId = 9, AsylumSurrenderChance = surrender ? 1 : 0, GuardsPerHundred = 0, CrowdArrestChance = 0 }, justice);
            var killer = Resident(world, city);
            House(world, city, new CellCoord(2, 2), killer).Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 500);
            var church = Shop(world, 9, new CellCoord(6, 6));
            church.JoinCity(city.Id);
            var crime = Case(world, city, killer, null, CrimeKind.Homicide, reported: false);
            crime.Knowers.Add(new CaseKnower { Npc = Resident(world, city).Id.Value, Accused = killer.Id.Value });
            var sink = new Sink();
            Justice.Daily(world, Ctx(world, sink), 1);
            Assert.Equal(CustodyKind.Asylum, world.Crime!.Court!.CustodyOf(killer.Id.Value)!.Kind);
            Assert.Equal(church.Location, killer.CurrentLocation);

            CourtSession.Try(world, Ctx(world, sink), crime, world.Rng.OneShot("x")); // no asilo não se julga
            Assert.False(crime.Closed);
            Pass(world, 41 * Hpd);
            CourtSession.Daily(world, Ctx(world, sink), 42, courtDay: false);
            if (surrender) Assert.Equal(CustodyKind.Awaiting, world.Crime.Court.CustodyOf(killer.Id.Value)!.Kind);
            else Assert.Contains("|abjurou", Assert.Single(sink.Of(WorldEventKind.Banished)).Payload);
        }

        var (plain, town) = Town(justice: justice);
        var fled = Resident(plain, town);
        Assert.False(CourtSession.TryAsylum(plain, Ctx(plain), fled, Case(plain, town, fled, null, CrimeKind.Homicide)));
    }

    [Fact]
    public void An_outlaw_returns_hidden_to_the_family_lives_on_its_food_and_is_hunted_when_recognised()
    {
        var (world, city) = Town(new CourtRules { OutlawSpottedPerDay = 1, OutlawPardonChance = 0, PardonBond = 0, PardonRegard = 0, PardonPaid = 0 });
        Resident(world, city, age: 70);
        var father = Resident(world, city, age: 60);
        var thief = Resident(world, city, father: father.Id);
        var home = House(world, city, new CellCoord(3, 3), father, thief);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        home.Deposit(food, 10);
        var sink = new Sink();
        Justice.Banish(world, Ctx(world, sink), thief, new CrimeCase { Id = 7, Kind = CrimeKind.Theft }, "sentenca");
        Assert.DoesNotContain(thief, world.AliveNpcIndex.Alive);

        Assert.True(CourtCustody.ReturnHidden(world, Ctx(world, sink), world.Crime!.Court!.OutlawOf(thief.Id.Value)!));
        Assert.True(thief.IsAlive);
        Assert.Contains(thief, world.AliveNpcIndex.Alive);
        Assert.Contains(thief.Id, home.Members);
        thief.SetHunger(5, 0);
        CourtCustody.Hold(world, thief, 0);
        Assert.Equal((home.Location, 9L), (thief.CurrentLocation, home.Stock.GetValueOrDefault(food)));

        CourtSession.Daily(world, Ctx(world, sink), 1, courtDay: false);
        Assert.EndsWith("|reconhecido", Assert.Single(sink.Of(WorldEventKind.Arrested)).Payload);
        CourtSession.Daily(world, Ctx(world, sink), 2, courtDay: true);
        Assert.False(thief.IsAlive);
        Assert.EndsWith("|reincidente", sink.Of(WorldEventKind.Banished).Last().Payload);
        Assert.Equal(1, world.Crime.Court.OutlawOf(thief.Id.Value)!.Returns); // não volta outra vez
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void An_outlaw_back_in_hiding_eats_and_drinks_with_the_family_as_the_days_go_by()
    {
        var rules = CrimeRules.Default with { Court = new CourtRules { OutlawSpottedPerDay = 0, OutlawPardonChance = 0, OutlawReturnPerYear = 0 } };
        var (world, clock) = ScenarioRunner.Create(3, crimeRules: rules);
        clock.Run(world, 5 * Hpd);
        var gone = world.AliveNpcIndex.Alive.First(n => n.Spouse is { } s && n.Household is { } h && world.FindNpc(s) is { IsAlive: true } other && other.Household == h);
        var home = world.FindHousehold(gone.Household!.Value)!;
        var sink = new Sink();
        Justice.Banish(world, Ctx(world, sink), gone, new CrimeCase { Id = 7, Kind = CrimeKind.Theft }, "sentenca");
        clock.Run(world, 20 * Hpd);
        Assert.True(CourtCustody.ReturnHidden(world, Ctx(world, sink), world.Crime!.Court!.OutlawOf(gone.Id.Value)!));
        home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 200);
        home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 200);

        clock.Run(world, 10 * Hpd); // quem não bebe morre em cerca de dois dias

        long now = world.CurrentDate.TotalHours;
        Assert.True(gone.IsAlive, "o banido escondido morreu com a despensa cheia");
        Assert.Equal(CustodyKind.Hidden, world.Crime.Court.CustodyOf(gone.Id.Value)!.Kind);
        Assert.True(gone.ThirstAt(now) > 0 && gone.HungerAt(now) > 0);
    }

    [Fact]
    public void Missing_food_is_not_forgotten_because_there_was_water_and_nobody_is_left_to_starve_in_custody()
    {
        var (world, city) = Town(new CourtRules { OutlawSpottedPerDay = 0, OutlawPardonChance = 0, PardonBond = 0, PardonRegard = 0, PardonPaid = 0 });
        Resident(world, city, age: 70);
        var father = Resident(world, city, age: 60);
        var thief = Resident(world, city, father: father.Id);
        var home = House(world, city, new CellCoord(3, 3), father, thief);
        home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 10); // água há, comida não
        var sink = new Sink();
        Justice.Banish(world, Ctx(world, sink), thief, new CrimeCase { Id = 7, Kind = CrimeKind.Theft }, "sentenca");
        Assert.True(CourtCustody.ReturnHidden(world, Ctx(world, sink), world.Crime!.Court!.OutlawOf(thief.Id.Value)!));
        thief.SetHunger(5, 0);
        thief.SetThirst(5, 0);
        CourtCustody.Hold(world, thief, 0);
        Assert.True(world.Crime.Court.CustodyOf(thief.Id.Value)!.Unfed);

        CourtSession.Daily(world, Ctx(world, sink), 1, courtDay: false); // a fome o tira do esconderijo
        Assert.EndsWith("|reconhecido", Assert.Single(sink.Of(WorldEventKind.Arrested)).Payload);
        CourtCustody.Hold(world, thief, 0);
        CourtSession.Daily(world, Ctx(world, sink), 2, courtDay: false); // ninguém o sustenta na cadeia: a corte não espera o dia dela
        Assert.EndsWith("|reincidente", sink.Of(WorldEventKind.Banished).Last().Payload);
        Assert.Null(world.Crime.Court.CustodyOf(thief.Id.Value));
    }

    /// <summary>Quem está preso e ninguém pode sustentar sai sob palavra no dia seguinte, antes ou depois da sentença; o caso segue aberto. Com comida na despensa, fica.</summary>
    [Theory]
    [InlineData(CustodyKind.Awaiting)]
    [InlineData(CustodyKind.Sentence)]
    public void Whom_nobody_can_feed_is_let_out_on_parole_and_the_case_goes_on(CustodyKind kind)
    {
        foreach (bool fed in new[] { false, true })
        {
            var (world, city) = Town();
            var accused = Resident(world, city);
            var home = House(world, city, new CellCoord(3, 3), accused);
            home.Deposit(new ResourceType(world.EconomyRules.WaterResourceId), 100);
            if (fed) home.Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 100);
            var crime = Case(world, city, accused, Resident(world, city), caught: true);
            CourtCustody.Put(world, accused, kind, crime.Id, city.Location, kind == CustodyKind.Sentence ? 1000 * Hpd : null, 0);
            accused.SetHunger(5, 0);
            Assert.True(CourtCustody.Hold(world, accused, 0));
            var sink = new Sink();

            CourtSession.Daily(world, Ctx(world, sink), 1, courtDay: false);

            Assert.False(crime.Closed);
            if (fed)
            {
                Assert.Equal(kind, world.Crime!.Court!.CustodyOf(accused.Id.Value)!.Kind);
                Assert.Empty(sink.Of(WorldEventKind.Released));
                continue;
            }

            Assert.Null(world.Crime!.Court!.CustodyOf(accused.Id.Value));
            Assert.Equal([$"{accused.Id.Value}", $"{crime.Id}", "sem_sustento"], Assert.Single(sink.Of(WorldEventKind.Released)).Payload.Split('|')[..3]);
        }
    }

    [Fact]
    public void Someone_who_really_died_never_returns_as_an_outlaw()
    {
        var (world, city) = Town();
        var dead = Resident(world, city);
        dead.Die(world.CurrentDate);
        Assert.False(dead.ReturnFromExile(Here, 50, 0));
        Assert.False(dead.IsAlive);
    }

    /// <summary>O mundo gravado antes da corte (sem o bloco no JSON) reabre igual, segue sem corte e o hash é o gravado.</summary>
    [Fact]
    public void A_world_saved_before_the_court_reopens_with_the_same_hash_and_stays_without_one()
    {
        var (world, clock) = ScenarioRunner.Create(1);
        clock.Run(world, 10 * Hpd);
        var (before, old) = ScenarioRunner.Create(1, crimeRules: CrimeRules.Default with { Court = null });
        old.Run(before, 10 * Hpd);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(saved, "Court") > 0); // o mundo novo grava o bloco

        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());

        Assert.Null(reopened.CrimeRules!.Court);
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened)); // em 10 dias sem crime, os dois mundos só diferem no bloco
    }

    internal static int Strip(System.Text.Json.Nodes.JsonNode? node, params string[] fields)
    {
        int removed = 0;
        if (node is System.Text.Json.Nodes.JsonObject o)
        {
            foreach (string field in fields) if (o.Remove(field)) removed++;
            foreach (var (_, child) in o.ToList()) removed += Strip(child, fields);
        }
        else if (node is System.Text.Json.Nodes.JsonArray a)
            foreach (var child in a) removed += Strip(child, fields);
        return removed;
    }

    // --- a denúncia que volta ---

    [Fact]
    public void A_victim_who_kept_silent_reports_later_in_a_bounded_fraction_and_a_new_witness_raises_the_chance()
    {
        var justice = new JusticeRules { ReportChance = 0, CourtEveryDays = 100_000 };
        double Late(bool company)
        {
            int late = 0;
            const int people = 300;
            var (world, city) = Town(new CourtRules { GuardsPerHundred = 0 }, justice, seed: company ? 11ul : 12ul);
            var cases = new List<CrimeCase>();
            for (int i = 0; i < people; i++)
            {
                var offender = Resident(world, city);
                cases.Add(Case(world, city, offender, Resident(world, city), CrimeKind.DomesticAssault, witnesses: 0, reported: false));
            }
            Justice.Daily(world, Ctx(world), 1);
            Assert.All(cases, c => Assert.True(c.SilentTick is not null && !c.Closed)); // calou, mas não para sempre
            if (company) foreach (var c in cases) c.Knowers.Add(new CaseKnower { Npc = 9999, Accused = c.Accused });
            var sink = new Sink();
            for (int day = 2; day <= 1100; day++)
            {
                Pass(world, Hpd);
                Justice.Daily(world, Ctx(world, sink), day);
            }
            late = sink.Of(WorldEventKind.CrimeReported).Count(e => e.Payload.EndsWith("|tardia"));
            Assert.DoesNotContain(world.Crime!.Cases, c => c.ReportedBy < 0); // e um dia o caso prescreve
            return late / (double)people;
        }

        double alone = Late(company: false), accompanied = Late(company: true);
        Assert.InRange(alone, 0.02, 0.25); // 0,4% por mês durante três anos, sem o medo cair: perto de 13%
        Assert.True(accompanied > 2 * alone, $"sozinha {alone:P1}, com outra testemunha {accompanied:P1}");
    }

    [Fact]
    public void Courage_comes_when_the_fear_falls_and_another_victim_of_the_same_person_counts()
    {
        var (world, city) = Town();
        var offender = Resident(world, city);
        var crime = Case(world, city, offender, Resident(world, city), CrimeKind.SexualAssault, reported: false);
        (crime.SilentTick, crime.SilentFear, crime.SilentKnowers) = (0, 80, crime.Knowers.Count);
        double afraid = Justice.LateReportChance(world, crime, 0.8), calm = Justice.LateReportChance(world, crime, 0.1);
        Assert.True(calm > 2 * afraid);
        Case(world, city, offender, Resident(world, city), CrimeKind.DomesticAssault);
        Assert.Equal(world.CrimeRules!.Court!.LateWitnessFactor * calm, Justice.LateReportChance(world, crime, 0.1), 6);
    }

    // --- a má fama na vida ---

    private static void Defame(WorldState world, Npc npc, int infamy, bool violent = false)
    {
        var record = world.Crime!.EnsureRecord(npc.Id.Value);
        (record.Infamy, record.ViolentInfamy, record.InfamyTick, record.Convictions) = (infamy, violent ? infamy : 0, world.CurrentDate.TotalHours, 1);
    }

    [Fact]
    public void Someone_of_ill_repute_is_hired_later()
    {
        double MeanWait(ulong seed, bool infamous)
        {
            var (world, city) = Town(seed: seed);
            var seekers = new List<Npc>();
            for (int i = 0; i < 15; i++) seekers.Add(Resident(world, city));
            for (int i = 0; i < 2; i++)
            {
                var shop = Shop(world, world.EconomyCatalog.LocationTypeByProfession[1], new CellCoord(2 + i, 2), treasury: 100_000);
                shop.JoinCity(city.Id);
            }
            if (infamous) foreach (var s in seekers) Defame(world, s, 70);
            var waits = new Dictionary<long, int>();
            var system = new EmploymentSystem();
            for (int day = 0; day < 360; day++)
            {
                system.Tick(world, Ctx(world));
                foreach (var s in seekers) if (s.Employer is not null) waits.TryAdd(s.Id.Value, day);
                Pass(world, Hpd);
            }
            Assert.NotEmpty(waits);
            return seekers.Average(s => waits.GetValueOrDefault(s.Id.Value, 360));
        }

        int later = Enumerable.Range(1, Seeds).Count(s => MeanWait((ulong)s, infamous: true) > MeanWait((ulong)s, infamous: false));
        Assert.True(later >= Enough, $"contratado mais tarde em {later} de {Seeds}");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a violência doméstica e a sexual entram pela mesma fama violenta
    public void Someone_of_ill_repute_marries_less(bool violent)
    {
        int Weddings(ulong seed, bool infamous)
        {
            var (world, city) = Town(seed: seed);
            int before = 0;
            for (int i = 0; i < 20; i++)
            {
                var a = Resident(world, city, age: 25);
                var b = Resident(world, city, age: 23, sex: Sex.Female);
                House(world, city, new CellCoord(1 + i % 8, 1 + i / 8), a);
                House(world, city, new CellCoord(1 + i % 8, 5 + i / 8), b);
                if (infamous) Defame(world, a, 60, violent);
                a.StartCourtship(b.Id);
                b.StartCourtship(a.Id);
                new CourtshipSystem().HandleEvent(world, Ctx(world),
                    new LivingWorld.Simulation.Scheduling.ScheduledEvent(i + 1, 0L, CourtshipSystem.SystemName, $"{a.Id.Value}|{b.Id.Value}"));
                if (a.Spouse == b.Id) before++;
                Assert.Null(a.CourtingWith);
            }
            return before;
        }

        int fewer = Enumerable.Range(1, Seeds).Count(s => Weddings((ulong)s, infamous: true) < Weddings((ulong)s, infamous: false));
        Assert.True(fewer >= Enough, $"casou menos em {fewer} de {Seeds}");
    }

    [Fact]
    public void Neighbours_help_a_house_of_ill_repute_less_but_a_child_there_halves_the_weight()
    {
        var (world, city) = Town();
        var thief = Resident(world, city);
        var child = Resident(world, city, age: 5);
        Assert.Equal(1, Fame.AidLeft(world, [thief], 0));
        Defame(world, thief, 100);
        double alone = Fame.AidLeft(world, [thief], 0), withChild = Fame.AidLeft(world, [thief, child], 0);
        Assert.Equal(1 - world.CrimeRules!.Court!.AidRefusal, alone, 6);
        Assert.Equal((1 + alone) / 2, withChild, 6);
        Assert.Equal(1, Fame.AidLeft(world, [child], 0));
    }

    // --- dado, snapshot e texto ---

    [Fact]
    public void Without_the_court_rules_nothing_new_is_written_to_the_world()
    {
        var world = New(crime: CrimeRules.Default with { Court = null });
        var json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("\"Court\"", json);
        Assert.DoesNotContain("SilentTick", json);
    }

    [Theory]
    [InlineData("""{"Court":{"GuardWageShare":1.5}}""", "Crime.Court.GuardWageShare")]
    [InlineData("""{"Court":{"JailFrom":0.1}}""", "Crime.Court.JailFrom")]
    [InlineData("""{"Court":{"Juiz":"Eldest"}}""", "Crime.Court.Juiz")]
    [InlineData("""{"Court":{"Judge":"Bispo"}}""", "Crime.Court.Judge")]
    [InlineData("""{"Court":{"JailDaysMin":"dez"}}""", "Crime.Court.JailDaysMin")]
    [InlineData("""{"Court":3}""", "Crime.Court")]
    [InlineData("""{"Enabled":"sim"}""", "Crime.Enabled")]
    public void A_wrong_court_field_in_the_scenario_fails_naming_it(string crime, string field)
    {
        var result = WorldRulesScenarioLoader.LoadCrime($$"""{"Crime":{{crime}}}""");
        Assert.False(result.IsSuccess);
        Assert.StartsWith(field, result.Error);
    }

    [Fact]
    public void The_scenario_changes_the_court_and_absent_fields_keep_the_default()
    {
        Assert.Equal(CrimeRules.Default, WorldRulesScenarioLoader.LoadCrime("{}").Value);
        Assert.Null(WorldRulesScenarioLoader.LoadCrime("""{"Crime":{"Enabled":false}}""").Value);
        var rules = WorldRulesScenarioLoader.LoadCrime("""{"Crime":{"Court":{"Judge":"Eldest","AsylumLocationTypeId":7,"GuardsPerHundred":2}}}""").Value!.Court!;
        Assert.Equal(new CourtRules { Judge = JudgeChoice.Eldest, AsylumLocationTypeId = 7, GuardsPerHundred = 2 }, rules);
    }

    [Fact]
    public void The_court_is_told_in_plain_words()
    {
        var (world, city) = Town();
        var a = Resident(world, city, name: "Ana Prado", sex: Sex.Female);
        var b = Resident(world, city, name: "Rui Silva");
        string Tell(WorldEventKind kind, string payload) => CrimeEventNarrator.Describe(world, new WorldEvent(0, kind, payload))!;
        Assert.Equal("Rui Silva perdoou Ana Prado: a pena de banimento virou cadeia; a família pagou 60 moedas",
            Tell(WorldEventKind.Pardoned, $"{a.Id.Value}|{b.Id.Value}|1|banimento|cadeia|60"));
        Assert.Equal("Ana Prado foi presa até a corte por furto (pela guarda)", Tell(WorldEventKind.Arrested, $"{a.Id.Value}|1|furto|guarda"));
        Assert.Equal("Ana Prado foi condenada por furto: pagou 3 moedas e deve dias de trabalho; a cidade mandou 14 de comida para a casa (julgou Rui Silva)",
            Tell(WorldEventKind.Verdict, $"{a.Id.Value}|-1|1|furto|culpado|trabalho|3|1|{b.Id.Value}||14"));
        foreach (var kind in new[] { WorldEventKind.OfficeTaken, WorldEventKind.Released, WorldEventKind.OutlawReturned, WorldEventKind.AsylumTaken })
            Assert.StartsWith("Ana Prado", Tell(kind, $"{a.Id.Value}|1|juiz|0|3"));
    }
}
