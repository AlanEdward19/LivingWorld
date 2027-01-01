using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#1436: a gestação interrompida e o recém-nascido que ninguém acolhe saem de causas do mundo, pesam no corpo, na casa e na corte
/// conforme o costume, e nunca são decididos por quem é menor nem por quem o jogador conduz.</summary>
public class RefusedBirthTests
{
    private const int Seeds = 20, Enough = 18;
    private static readonly int Hpd = Calendar.HoursPerDay;

    /// <summary>Certo de acontecer onde há causa: o que varia nos testes é a causa, o costume ou quem está por perto.</summary>
    private static readonly RefusedBirthRules Sure = new()
    {
        EndingChance = 1,
        InfanticideChance = 1,
        FailChance = 0,
        HarmChance = 0,
        DeathRisk = 0,
        CrimeFactor = 1,
        ShamefulFactor = 1,
        HouseNoticeChance = 0,
        NeighbourNoticeChance = 0,
    };

    private static CrimeRules Rules(RefusedBirthRules? refused) => CrimeRules.Default with { Court = null, RefusedBirth = refused };

    private static Npc Mother(WorldState world, Personality? personality = null, long wallet = 0, int age = 25, CellCoord? at = null)
    {
        var mother = Add(world, personality ?? Average, wallet, at, sex: Sex.Female, age: age);
        Home(world, at ?? Here, mother);
        return mother;
    }

    /// <summary>A gestação de sempre, com o parto marcado como o motor marca.</summary>
    private static void Expect(WorldState world, Npc mother, Npc father, int days = 60, int left = 200)
    {
        long now = world.CurrentDate.TotalHours, end = now + left * Hpd;
        mother.BecomePregnant(world.CurrentDate.AddHours(left * Hpd));
        mother.SetReproduction(new ReproductiveState() with { Pregnancy = new PregnancyState(now - days * Hpd, end, father.Id.Value, "F", days + left, false) });
        NatalitySystem.ExpectFrom(Ctx(world), mother, mother.Reproduction!.Pregnancy!, end);
    }

    private static Npc Newborn(WorldState world, Npc mother, Npc father)
    {
        var home = world.FindHousehold(mother.Household!.Value)!;
        var child = new Npc(world.NextNpcIdAndAdvance(), "bebe", Sex.Female, world.CurrentDate, new CultureId(1), home.Location, mother.Id, father.Id,
            household: home.Id, health: 100, personality: Average, profession: ProfessionType.None, currentLocation: home.Location);
        world.AddNpc(child);
        home.AddMember(child.Id);
        return child;
    }

    private static string[] Only(Sink sink, WorldEventKind kind) => Assert.Single(sink.Of(kind)).Payload.Split('|');

    // --- a causa ---

    [Fact]
    public void A_destitute_house_ends_more_pregnancies_than_one_with_means()
    {
        int more = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            int Ended(long wallet)
            {
                var world = New(crime: Rules(new RefusedBirthRules { EndingChance = 0.4, DeathRisk = 0 }), seed: seed);
                var sink = new Sink();
                for (int i = 0; i < 40; i++)
                {
                    var father = Add(world, Average);
                    var mother = Mother(world, wallet: wallet);
                    Expect(world, mother, father); // nas duas casas ela está sozinha: só os meios mudam
                    RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);
                }
                return sink.Of(WorldEventKind.PregnancyEnded).Count();
            }
            if (Ended(0) > Ended(5000)) more++;
        }
        Assert.True(more >= Enough, $"a casa miserável interrompeu mais em {more} de {Seeds}");
    }

    [Fact]
    public void Without_any_cause_nobody_refuses_a_birth_however_likely_the_rule_makes_it()
    {
        var world = New(crime: Rules(Sure));
        var husband = Add(world, Average, wallet: 5000);
        var mother = Add(world, Average, wallet: 5000, sex: Sex.Female);
        Home(world, Here, husband, mother);
        husband.Marry(mother.Id);
        mother.Marry(husband.Id);
        Expect(world, mother, husband);
        var sink = new Sink();
        RefusedBirths.Knows(world, Ctx(world, sink), mother, husband.Id.Value);
        Assert.Equal(0, RefusedBirths.Pressure(world, Sure, mother, husband.Id.Value, null, world.CurrentDate.TotalHours, out _));
        Assert.Empty(sink.Events);
        Assert.NotNull(mother.PregnantUntil);
    }

    [Fact]
    public void Where_the_law_forbids_it_fewer_women_do_it_and_some_end_in_a_case()
    {
        int fewer = 0, cases = 0;
        for (ulong seed = 1; seed <= Seeds; seed++)
        {
            (int Ended, int Cases) Town(RefusedBirthNorm norm)
            {
                var world = New(crime: Rules(new RefusedBirthRules { EndingChance = 0.8, EndingNorm = norm, DeathRisk = 0 }), seed: seed);
                var sink = new Sink();
                for (int i = 0; i < 40; i++)
                {
                    var father = Add(world, Average);
                    var mother = Add(world, Average, sex: Sex.Female);
                    Home(world, Here, mother, Add(world, Average, sex: Sex.Female)); // mora com outra adulta
                    Expect(world, mother, father);
                    RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);
                }
                return (sink.Of(WorldEventKind.PregnancyEnded).Count(), world.Crime!.Cases.Count);
            }
            var (free, law) = (Town(RefusedBirthNorm.Tolerated), Town(RefusedBirthNorm.Crime));
            Assert.Equal(0, free.Cases);
            if (law.Ended < free.Ended) fewer++;
            if (law.Cases > 0 && law.Cases < law.Ended) cases++;
        }
        Assert.True(fewer >= Enough, $"menos casos com a lei em {fewer} de {Seeds}");
        Assert.True(cases >= Enough, $"parte, e não tudo, virou caso em {cases} de {Seeds}");
    }

    // --- a gestação interrompida ---

    /// <summary>O caminho inteiro: a concepção marca o dia em que ela sabe, o evento chega à regra, e o pai morto não o cala.</summary>
    [Fact]
    public void Some_weeks_after_conceiving_she_decides_even_if_the_father_is_gone()
    {
        var world = New(crime: Rules(Sure));
        var father = Add(world, Average);
        var mother = Mother(world);
        Expect(world, mother, father, days: 0);
        var sink = new Sink();
        RefusedBirths.Conceived(world, Ctx(world, sink), mother, father, world.CurrentDate.TotalHours, long.MaxValue);
        NpcDeath.Apply(world, Ctx(world, sink), father, WorldEventKind.Death);
        var due = Assert.Single(world.PendingEvents, e => e.Payload!.StartsWith(RefusedBirths.KnowsPrefix + "|", StringComparison.Ordinal));
        Assert.Equal(world.CurrentDate.TotalHours + Sure.KnowsAfterDays * Hpd, due.TargetTick);
        world.CurrentDate = world.CurrentDate.AddHours((int)(due.TargetTick - world.CurrentDate.TotalHours));
        new CrimeSystem().HandleEvent(world, Ctx(world, sink), due);
        Assert.Equal("interrompida", Only(sink, WorldEventKind.PregnancyEnded)[3]);
    }

    /// <summary>Todos os eventos de crime chegam à mesma porta e se separam pelo prefixo: dois iguais e um engole o outro.</summary>
    [Fact]
    public void No_two_crime_events_share_a_prefix()
    {
        var declared = typeof(CrimeSystem).Assembly.GetTypes().Where(t => t.Namespace == typeof(CrimeSystem).Namespace)
            .SelectMany(t => t.GetFields(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string) && f.Name.EndsWith("Prefix", StringComparison.Ordinal))
            .Select(f => (string)f.GetRawConstantValue()!).Concat(["T", "F", "D", "K", "S"]).ToList();
        Assert.True(declared.Count >= 12);
        Assert.Equal(declared.Distinct(), declared);
    }

    [Fact]
    public void An_ended_pregnancy_has_no_birth_leaves_grief_and_shame_and_she_can_conceive_again_later()
    {
        var world = New(crime: Rules(Sure));
        var father = Add(world, Average);
        var mother = Mother(world);
        Expect(world, mother, father);
        var sink = new Sink();
        long now = world.CurrentDate.TotalHours;
        RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);

        Assert.Equal("interrompida", Only(sink, WorldEventKind.PregnancyEnded)[3]);
        Assert.Null(mother.PregnantUntil);
        Assert.Null(mother.Reproduction!.Pregnancy);
        Assert.Equal(now + world.PopulationRules.Fertility.PregnancyLossInfecundDays * Hpd, mother.Reproduction.InfecundUntilTick);
        Assert.DoesNotContain(world.PendingEvents, e => NatalitySystem.IsPregnancyOf(e, mother.Id));
        Assert.True(PsycheMechanic.EmotionOf(world, mother, Emotion.Grief, now) > 0);
        Assert.True(PsycheMechanic.EmotionOf(world, mother, Emotion.Shame, now) > 0);
        Assert.True(PsycheMechanic.Strongest(world, mother, LifeEventKind.RefusedBirth, now) > 0);
    }

    [Fact]
    public void It_can_fail_wound_or_kill_the_one_who_tried()
    {
        (Npc Mother, string[] Told, Sink Sink) Try(RefusedBirthRules rules)
        {
            var world = New(crime: Rules(rules));
            var father = Add(world, Average);
            var mother = Mother(world);
            Expect(world, mother, father);
            var sink = new Sink();
            RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);
            return (mother, Only(sink, WorldEventKind.PregnancyEnded), sink);
        }

        var failed = Try(Sure with { FailChance = 1, HarmChance = 1 });
        Assert.Equal(("seguiu", "15"), (failed.Told[3], failed.Told[4]));
        Assert.Equal(85, failed.Mother.Health);
        Assert.NotNull(failed.Mother.Reproduction!.Pregnancy);

        var died = Try(Sure with { DeathRisk = 1 });
        Assert.Equal("morte", died.Told[3]);
        Assert.False(died.Mother.IsAlive);
        Assert.EndsWith(RefusedBirths.MotherDeathCause, Assert.Single(died.Sink.Of(WorldEventKind.Death)).Payload);
    }

    // --- o recém-nascido ---

    [Fact]
    public void A_newborn_someone_would_raise_is_handed_over_and_never_killed()
    {
        (Npc Child, Sink Sink, Npc Mother) Decide(bool host)
        {
            var world = New(crime: Rules(Sure with { InfanticideNorm = RefusedBirthNorm.Tolerated }));
            var father = Add(world, Average);
            var mother = Mother(world);
            if (host)
            {
                var other = Mother(world, Honest, wallet: 500, at: new CellCoord(5, 5));
                Newborn(world, other, father); // também amamenta
                other.SetReproduction(new ReproductiveState { LastBirthTick = world.CurrentDate.TotalHours });
            }
            var child = Newborn(world, mother, father);
            var sink = new Sink();
            RefusedBirths.Newborn(world, Ctx(world, sink), mother, child);
            return (child, sink, mother);
        }

        var wanted = Decide(host: true);
        Assert.True(wanted.Child.IsAlive);
        Assert.NotEqual(wanted.Mother.Household, wanted.Child.Household);
        Assert.Equal("entregue", Only(wanted.Sink, WorldEventKind.UnwantedChild)[2]);
        Assert.Empty(wanted.Sink.Of(WorldEventKind.NewbornRefused));

        var alone = Decide(host: false);
        Assert.False(alone.Child.IsAlive);
        Only(alone.Sink, WorldEventKind.NewbornRefused);
        Assert.Empty(alone.Sink.Of(WorldEventKind.Homicide)); // não entra na conta de homicídio entre pessoas da época
    }

    [Fact]
    public void Infanticide_is_much_rarer_than_ending_a_pregnancy_under_the_same_pressure()
    {
        var rules = new RefusedBirthRules();
        var world = New(crime: Rules(rules));
        var mother = Mother(world);
        double ending = RefusedBirths.ChanceOf(rules, rules.EndingChance, rules.EndingNorm, mother, 1);
        double newborn = RefusedBirths.ChanceOf(rules, rules.InfanticideChance, rules.InfanticideNorm, mother, 1);
        Assert.True(newborn > 0 && ending > 10 * newborn, $"{ending} contra {newborn}");
    }

    // --- o segredo e a corte ---

    [Fact]
    public void A_husband_who_finds_out_holds_it_against_her_and_one_who_does_not_never_knows()
    {
        double Grievance(double notice)
        {
            var world = New(crime: Rules(Sure with { HouseNoticeChance = notice }));
            var husband = Add(world, Average);
            var mother = Add(world, Average, sex: Sex.Female);
            Home(world, Here, husband, mother);
            husband.Marry(mother.Id);
            mother.Marry(husband.Id);
            husband.SetUnion(new UnionState());
            Expect(world, mother, husband);
            RefusedBirths.Knows(world, Ctx(world), mother, husband.Id.Value);
            Assert.Null(mother.PregnantUntil);
            return husband.Union!.Grievance;
        }
        Assert.Equal(0, Grievance(0));
        Assert.Equal(Sure.SpouseGrievance, Grievance(1));
    }

    [Theory]
    [InlineData(1.0, "forca")]
    [InlineData(0.0, "banimento")]
    public void A_neighbour_who_knows_of_an_infanticide_can_bring_it_to_court(double execution, string sentence)
    {
        var world = New(crime: Rules(Sure with { NeighbourNoticeChance = 1, ExecutionShare = execution }) with
        {
            Justice = new JusticeRules { ReportChance = 1, FearSilence = 0, ConvictBase = 1, CourtEveryDays = 1 },
        });
        var father = Add(world, Average);
        var mother = Mother(world);
        var neighbour = Add(world, Honest, sex: Sex.Female); // sem casa própria: sabe, mas não pode acolher
        world.GetOrCreateRelationship(new RelationshipKey(mother.Id, neighbour.Id), 0);
        world.GetOrCreateRelationship(new RelationshipKey(neighbour.Id, mother.Id), 0);
        var child = Newborn(world, mother, father);
        var sink = new Sink();
        RefusedBirths.Newborn(world, Ctx(world, sink), mother, child);
        var crime = Assert.Single(world.Crime!.Cases);
        Assert.Equal((CrimeKind.Infanticide, child.Id.Value, mother.Id.Value), (crime.Kind, crime.Victim, crime.Accused));

        for (int day = 1; day <= 5; day++) Justice.Daily(world, Ctx(world, sink), day);
        Assert.Equal("infanticidio", Only(sink, WorldEventKind.CrimeReported)[3]);
        var verdict = Only(sink, WorldEventKind.Verdict);
        Assert.Equal(("culpado", sentence), (verdict[4], verdict[5]));
    }

    /// <summary>Não há vítima que fale: a prova é a de quem soube, sem a parcela da palavra da vítima que a agressão em casa tem.</summary>
    [Fact]
    public void Nobody_speaks_for_the_victim_so_the_proof_is_weaker_than_for_an_assault_at_home()
    {
        var world = New(crime: Rules(Sure) with { Domestic = null });
        var accused = Add(world, Average, sex: Sex.Female);
        double Proof(CrimeKind kind) => Justice.Evidence(world, accused, new CrimeCase { Kind = kind, Offender = accused.Id.Value, Witnesses = 1 }, 0);
        Assert.True(Proof(CrimeKind.Infanticide) < Proof(CrimeKind.DomesticAssault));
        Assert.Equal(Proof(CrimeKind.Infanticide), Proof(CrimeKind.EndedPregnancy));
    }

    [Fact]
    public void The_fine_for_an_ended_pregnancy_goes_to_the_town_and_no_coin_is_made()
    {
        foreach (var court in new[] { null, new CourtRules() })
        {
            var world = New(crime: Rules(Sure with { EndingNorm = RefusedBirthNorm.Crime, HouseNoticeChance = 1 }) with
            {
                Court = court,
                Justice = new JusticeRules { ReportChance = 1, FearSilence = 0, ConvictBase = 1, CourtEveryDays = 1 },
            });
            var city = new LivingWorld.Domain.Cities.City(world.NextCityId(), Here, 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
            world.AddCity(city);
            var father = Add(world, Average);
            var mother = Add(world, Average, wallet: 300, sex: Sex.Female);
            mother.JoinCity(city.Id);
            Home(world, Here, mother, Add(world, Honest, sex: Sex.Female));
            Expect(world, mother, father);
            var sink = new Sink();
            RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);
            long coin = Coin(world), town = world.Cities.Sum(c => c.Treasury.Amount);
            for (int day = 1; day <= 5; day++) Justice.Daily(world, Ctx(world, sink), day);
            Assert.Equal(("aborto", "culpado"), (Only(sink, WorldEventKind.Verdict)[3], Only(sink, WorldEventKind.Verdict)[4]));
            Assert.Equal(coin, Coin(world));
            Assert.Equal(town + Sure.EndingFine, world.Cities.Sum(c => c.Treasury.Amount));
            Assert.True(mother.IsAlive);
        }
    }

    // --- quem nunca decide por aqui ---

    [Fact]
    public void Neither_a_minor_nor_someone_who_is_played_ever_decides_by_this_rule()
    {
        void Nothing(int age, Action<Npc>? drive)
        {
            var world = New(crime: Rules(Sure));
            var father = Add(world, Average);
            var mother = Mother(world, age: age);
            drive?.Invoke(mother);
            Expect(world, mother, father);
            var child = Newborn(world, mother, father);
            var sink = new Sink();
            var before = world.PendingEvents.Count();
            RefusedBirths.Conceived(world, Ctx(world, sink), mother, father, world.CurrentDate.TotalHours, long.MaxValue);
            RefusedBirths.Born(world, Ctx(world, sink), mother, child);
            Assert.Equal(before, world.PendingEvents.Count());
            RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);
            RefusedBirths.Newborn(world, Ctx(world, sink), mother, child);
            Assert.Empty(sink.Events);
            Assert.True(child.IsAlive && mother.PregnantUntil is not null);
        }
        Nothing(17, null);
        Nothing(25, m => Assert.True(m.Incarnate("p").IsSuccess));
    }

    [Theory]
    [InlineData("""{ "Crime": { "RefusedBirth": { "MinAgeYears": 16 } } }""", "Crime.RefusedBirth.MinAgeYears")]
    [InlineData("""{ "Crime": { "RefusedBirth": { "DeathRisk": 2 } } }""", "Crime.RefusedBirth.DeathRisk")]
    [InlineData("""{ "Crime": { "RefusedBirth": { "ExecutionShare": 0.6 } } }""", "Crime.RefusedBirth.BanishShare")]
    public void A_scenario_out_of_range_names_the_field(string json, string field)
    {
        var loaded = WorldRulesScenarioLoader.LoadCrime(json);
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void A_scenario_turns_it_on_with_the_custom_of_the_place_and_silence_leaves_it_off()
    {
        var on = WorldRulesScenarioLoader.LoadCrime("""{ "Crime": { "RefusedBirth": { "EndingNorm": "Tolerated" } } }""");
        Assert.True(on.IsSuccess, on.Error);
        Assert.Equal((RefusedBirthNorm.Tolerated, RefusedBirthNorm.Crime), (on.Value!.RefusedBirthOn!.EndingNorm, on.Value.RefusedBirthOn.InfanticideNorm));
        Assert.Null(WorldRulesScenarioLoader.LoadCrime("{}").Value!.RefusedBirth);
    }

    /// <summary>O dono pediu a regra em todo mundo do menu; o costume e o risco são os da época de cada um.</summary>
    [Fact]
    public void Every_world_of_the_menu_has_the_rule_with_the_custom_and_the_risk_of_its_epoch()
    {
        var periods = DefaultPeriodSeeder.PresetIds.Select(id => (Id: id, Json: DefaultPeriodSeeder.PayloadFor(id)))
            .Concat(DefaultPeriodSeeder.DataPeriodIds.Select(id => (Id: id, Json: DefaultPeriodSeeder.DataPayloadFor(id)!))).ToList();
        Assert.True(periods.Count >= 11);
        foreach (var (id, json) in periods)
        {
            var loaded = WorldRulesScenarioLoader.LoadCrime(json);
            Assert.True(loaded.IsSuccess, $"{id}: {loaded.Error}");
            var crime = loaded.Value!;
            var rules = crime.RefusedBirthOn;
            Assert.True(rules is not null, id);
            bool today = System.Text.Json.Nodes.JsonNode.Parse(json)!["Presentation"]!["Wardrobe"]?.GetValue<string>() == "modern";
            Assert.True(today ? rules!.DeathRisk < 0.0001 : rules!.DeathRisk > 0.001, $"{id}: risco {rules!.DeathRisk}");
            if (today) Assert.Equal((0.0, 0.0), (rules.ExecutionShare, rules.BanishShare));
            if (crime.Justice.Authority == JusticeAuthority.None) Assert.NotEqual(RefusedBirthNorm.Crime, rules.InfanticideNorm); // sem corte não há crime
        }
    }

    /// <summary>No bairro de hoje o castigo não fere o corpo: a condenação acaba na cadeia.</summary>
    [Fact]
    public void Where_nobody_is_hanged_or_banished_the_sentence_is_jail()
    {
        var bairro = WorldRulesScenarioLoader.LoadCrime(DefaultPeriodSeeder.DataPayloadFor("bairro")!).Value!;
        var world = New(crime: bairro with { RefusedBirth = bairro.RefusedBirth! with { InfanticideChance = 1, NeighbourNoticeChance = 1 }, Justice = bairro.Justice with { ReportChance = 1, FearSilence = 0, ConvictBase = 1, CourtEveryDays = 1 }, Court = bairro.Court! with { Patrol = null } }); // sem a hora da corte (#1020): julga no fecho do dia
        var city = new LivingWorld.Domain.Cities.City(world.NextCityId(), Here, 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(city);
        var father = Add(world, Average);
        var mother = Mother(world, Personality.Create(50, 50, 50, 0, 50, 50, 50, 50, 50, 50).Value!);
        mother.JoinCity(city.Id);
        var neighbour = Add(world, Honest, sex: Sex.Female);
        neighbour.JoinCity(city.Id);
        world.GetOrCreateRelationship(new RelationshipKey(mother.Id, neighbour.Id), 0);
        var crime = new CrimeCase
        {
            Id = 1,
            Kind = CrimeKind.Infanticide,
            Offender = mother.Id.Value,
            Accused = mother.Id.Value,
            Victim = -1,
            Tick = world.CurrentDate.TotalHours,
            City = city.Id.Value,
            Good = "crianca",
            Knowers = [new CaseKnower { Npc = neighbour.Id.Value, Accused = mother.Id.Value }]
        };
        world.Crime!.Cases.Add(crime);
        var sink = new Sink();
        for (int day = 1; day <= 6; day++) Justice.Daily(world, Ctx(world, sink), day);
        var verdict = Only(sink, WorldEventKind.Verdict);
        Assert.Equal(("culpado", "cadeia"), (verdict[4], verdict[5]));
    }

    /// <summary>O boato troca a pessoa, mas nunca por alguém com menos de 18 anos; nem põe uma gestação na conta de um homem.</summary>
    [Theory]
    [InlineData(CrimeKind.EndedPregnancy)]
    [InlineData(CrimeKind.Infanticide)]
    public void Gossip_about_these_cases_never_points_at_a_minor(CrimeKind kind)
    {
        var world = New(crime: Rules(Sure) with { Justice = CrimeRules.Default.Justice with { RumorTellsPerDay = 1, RumorDistortChance = 1, CourtEveryDays = 1000 } });
        long now = world.CurrentDate.TotalHours;
        var mother = Mother(world);
        var teller = Add(world, Honest, sex: Sex.Female);
        var girl = Add(world, Average, sex: Sex.Female, age: 16);
        var man = Add(world, Average, sex: Sex.Male);
        var woman = Add(world, Average, sex: Sex.Female);
        foreach (var other in new[] { girl, man, woman }) world.GetOrCreateRelationship(new RelationshipKey(teller.Id, other.Id), 0);
        Justice.Shame(world, girl.Id.Value, 90, now); // a de pior fama: é nela que o boato cairia
        Justice.Shame(world, man.Id.Value, 60, now);
        var crime = new CrimeCase
        {
            Id = 1,
            Kind = kind,
            Offender = mother.Id.Value,
            Accused = mother.Id.Value,
            Victim = -1,
            Tick = now,
            ReportedBy = teller.Id.Value,
            Knowers = [new CaseKnower { Npc = teller.Id.Value, Accused = mother.Id.Value }]
        };
        world.Crime!.Cases.Add(crime);
        for (int day = 1; day <= 8; day++) Justice.Daily(world, Ctx(world), day);
        var pointed = crime.Knowers.Select(k => k.Accused).ToHashSet();
        Assert.DoesNotContain(girl.Id.Value, pointed);
        Assert.Contains((kind == CrimeKind.EndedPregnancy ? woman : man).Id.Value, pointed); // e o boato trocou mesmo a pessoa
    }

    // --- o mundo sem a regra ---

    [Fact]
    public void A_world_with_the_rule_off_is_the_world_without_it_and_an_older_save_reopens_the_same()
    {
        string Lived(RefusedBirthRules? rules, bool strip)
        {
            var (world, clock) = ScenarioRunner.Create(1, crimeRules: CrimeRules.Default with { RefusedBirth = rules });
            clock.Run(world, 60 * Hpd);
            var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
            if (strip) Assert.Equal(1, CourtTests.Strip(saved["CrimeRules"], "RefusedBirth"));
            else Assert.DoesNotContain("RefusedBirth", saved.ToJsonString());
            return WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved.ToJsonString()));
        }
        Assert.Equal(Lived(null, strip: false), Lived(new RefusedBirthRules { Enabled = false }, strip: true));
    }

    [Fact]
    public void What_happened_is_told_as_fact_and_cause_only()
    {
        var world = New(crime: Rules(Sure with { InfanticideNorm = RefusedBirthNorm.Tolerated }));
        var father = Add(world, Average);
        var mother = Mother(world);
        Expect(world, mother, father);
        var child = Newborn(world, mother, father);
        var sink = new Sink();
        RefusedBirths.Knows(world, Ctx(world, sink), mother, father.Id.Value);
        RefusedBirths.Newborn(world, Ctx(world, sink), mother, child);
        foreach (var kind in new[] { WorldEventKind.PregnancyEnded, WorldEventKind.NewbornRefused })
        {
            string? told = CrimeEventNarrator.Describe(world, Assert.Single(sink.Of(kind)));
            Assert.NotNull(told);
            Assert.Contains("(", told); // a causa vem dita
        }
    }
}
