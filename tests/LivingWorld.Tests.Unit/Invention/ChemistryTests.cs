using System.Text.Json.Nodes;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Snapshot;
using LivingWorld.Tests.Unit.Population.Body;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#177: remédio e contraceptivo como função inventável. Cada peça isolada num mundo mínimo; os pares com controle (doença e
/// fecundidade) usam a mesma gente e a mesma semente, só muda quem tem o preparado.</summary>
public class ChemistryTests(ITestOutputHelper output)
{
    private const int Flux = 1, Plague = 7;
    private static readonly WorldCalendar Calendar = ScenarioRunner.DefaultCalendar;
    private static readonly Ingredient[] Clay = [new(7, 3)];
    private static readonly Ingredient[] Root = [new(3, 3)];

    private static ChemistryRules Eager => new() { BaseAttemptChancePm = 1000, JudgmentNoisePm = 0, IllusionPm = 0, VariantsPerAttempt = 60, GriefMinutesPerSalience = 30, FrustrationKeepPm = 1000 };

    /// <summary>Sem bancada e com toda substância à mão (o mapa de teste não tem água por perto): só a regra que cada teste olha.</summary>
    internal static WorldState World(ChemistryRules? chemistry, ulong seed = 7, DiseaseRules? diseases = null, ReproductionRules? reproduction = null, bool keepWater = false)
    {
        var family = ScenarioRunner.DefaultFamilyRules with
        {
            ConceptionRelationshipFloor = 0,
            ConceptionResourceFloor = new Dictionary<int, long>(),
            MaternalDeathRisk = 0,
            InfantDeathRisk = 0,
        };
        var world = new WorldState(Calendar, seed, ScenarioRunner.DefaultMap(seed), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules with { Reproduction = reproduction ?? HormonesTests.Certain },
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules,
            economyRules: ScenarioRunner.DefaultEconomyRules, familyRules: family, diseaseRules: diseases ?? DiseasePresets.PreIndustrial);
        world.CurrentDate = WorldDate.Epoch(Calendar).AddYears(80);
        world.AdvanceNpcIdTo(1);
        world.UseInvention(ScenarioRunner.DefaultInventionRules with
        {
            Chemistry = keepWater ? chemistry : chemistry is null ? null : chemistry with { Substances = [.. chemistry.Substances.Select(s => s with { NeedsWaterNearby = false })] },
            PrototypeNeedsPresence = false,
        });
        return world;
    }

    private static Npc Person(WorldState world, Sex sex = Sex.Female, double age = 30, Npc? mother = null, Npc? father = null) =>
        HormonesTests.Person(world, sex, age, mother: mother, father: father);

    internal static Preparation Give(WorldState world, int target, Ingredient[] mix, params Npc[] knowers)
    {
        var ledger = world.Invention!.Chemistry ??= new ChemistryLedger();
        var made = Preparation.Create(target, mix, knowers[0].Id.Value, 0, 0);
        ledger.Add(made);
        ledger.Confirm(made.Id, 0);
        foreach (var npc in knowers) ledger.Learn(new KnownPreparation(npc.Id.Value, made.Id, 1000, DesignOrigin.Invented, 0, PriorPm: 800, Confirmed: true));
        return made;
    }

    private static void Months(WorldState world, int months, HormonesTests.Sink? sink = null)
    {
        // só a invenção anda: cada mês fecha com o que ficou agendado para ele
        var clock = new WorldClock([new InventionSystem()], sink: sink);
        clock.Run(world, (long)months * Calendar.HoursPerMonth);
    }

    private static int[] Weights(int target) => [.. new ChemistryRules().Target(target)!.WeightsPm];

    // --- o avaliador ---

    [Fact]
    public void The_same_mix_serves_one_problem_and_is_useless_or_poisonous_elsewhere()
    {
        var rules = new ChemistryRules();
        ChemicalEffect On(int target, params Ingredient[] mix) => ChemistryEvaluator.Evaluate(mix, rules.Target(target)!, rules);

        Assert.True(On(Flux, Clay).Works);
        Assert.Equal(FailureMode.NoEffect, On(3, Clay).Failure); // efeito por doença, nunca universal
        Assert.Equal(FailureMode.NoEffect, On(ChemistryRules.Fertility, Clay).Failure);
        Assert.True(On(ChemistryRules.Fertility, Root).Works);
        Assert.Equal(FailureMode.Poisons, On(3, new Ingredient(8, 3)).Failure); // faz efeito e mata
        Assert.Equal(rules.Target(ChemistryRules.Fertility)!.MaxEfficacyPm, On(ChemistryRules.Fertility, new(3, 3), new(4, 1)).EfficacyPm); // teto da época
        Assert.Null(rules.Target(Plague)); // há doença sem remédio possível
        Assert.Equal(1000, Weights(Flux).Sum());
        var (little, _) = ChemistryEvaluator.Harm(rules.SafeToxicityPm + 100, rules);
        var (double_, _) = ChemistryEvaluator.Harm(rules.SafeToxicityPm + 200, rules);
        Assert.Equal((4 * little, (0, 0)), (double_, ChemistryEvaluator.Harm(rules.SafeToxicityPm, rules)));
    }

    // --- sem química, nada muda ---

    [Fact]
    public void Without_the_block_the_snapshot_has_no_trace_of_chemistry()
    {
        var (world, clock) = ScenarioRunner.Create(seed: 3, initialPopulation: 30);
        clock.Run(world, 24 * 60);
        string json = WorldSnapshot.Serialize(world);
        Assert.DoesNotContain("Chemistry", json);
        Assert.DoesNotContain("RemedyId", json);
        Assert.Null(world.Invention!.Chemistry);
    }

    // --- o problema motiva ---

    [Fact]
    public void Nobody_invents_without_a_lived_problem_and_a_death_by_disease_starts_the_search()
    {
        (int Preparations, bool Ledger) Run(bool death)
        {
            var world = World(Eager);
            var mother = Person(world);
            var child = Person(world, age: 3, mother: mother);
            HormonesTests.Home(world, mother, child);
            if (death)
            {
                long now = world.CurrentDate.TotalHours;
                world.AddInfection(new Infection(child.Id, Flux, now + 48) { Symptomatic = true, Bedridden = true, OnsetTick = now, DeathTick = now });
                new OutbreakSystem().HandleEvent(world, HormonesTests.Ctx(world), new ScheduledEvent(0, now, OutbreakSystem.SystemName, $"{OutbreakSystem.DeathPayloadPrefix}{child.Id.Value}|{Flux}"));
                Assert.False(child.IsAlive);
                Assert.True(world.Invention!.Chemistry!.MindOf(mother.Id.Value, Flux).FrustrationMinutes > 240);
            }
            Months(world, 36);
            return (world.Invention!.Chemistry?.Preparations.Count(p => p.Target == Flux) ?? 0, world.Invention.Chemistry is not null);
        }

        Assert.Equal((0, false), Run(death: false));
        Assert.True(Run(death: true).Preparations > 0);
    }

    /// <summary>Provar custa: com o olho de quem não é do ofício, a maior parte das suspeitas não serve de nada, e há misturas que fazem mal.</summary>
    [Fact]
    public void Most_proofs_fail_and_some_poison()
    {
        long worked = 0, useless = 0, poisonous = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var world = World(new ChemistryRules { BaseAttemptChancePm = 1000, FrustrationKeepPm = 1000 }, seed);
            foreach (int target in new[] { 0, 1, 2, 3, 4, 5, 6 })
                for (int i = 0; i < 12; i++)
                {
                    var seeker = Person(world);
                    HormonesTests.Home(world, seeker);
                    (world.Invention!.Chemistry ??= new ChemistryLedger()).PutMind(new ChemistryMind(seeker.Id.Value, target, 2000));
                }
            Months(world, 3);
            var tally = world.InventionTally.Chemistry;
            var rules = world.InventionRules!.Chemistry!;
            foreach (var p in world.Invention!.Chemistry!.Preparations)
                if (ChemistryEvaluator.Evaluate(p.Ingredients, rules.Target(p.Target)!, rules).Works) worked++; else useless++;
            poisonous += tally.Poisonous;
        }
        output.WriteLine($"serviram {worked}, sem efeito {useless}, venenosas {poisonous}");
        Assert.True(worked > 0 && poisonous > 0);
        Assert.True(worked < useless + poisonous);
    }

    [Fact]
    public void A_birth_weighs_only_beyond_the_children_wanted_and_more_on_the_poor()
    {
        int Frustration(int children, bool rich)
        {
            var world = World(new ChemistryRules());
            var mother = Person(world);
            var father = Person(world, Sex.Male, 33);
            var kids = Enumerable.Range(0, children).Select(i => Person(world, age: 1 + i, mother: mother, father: father)).ToArray();
            HormonesTests.Home(world, [mother, father, .. kids]);
            if (rich) mother.CreditWallet(new Money(1_000_000));
            ChemistryInvention.OnBirth(world, mother, father);
            return world.Invention!.Chemistry?.MindOf(mother.Id.Value, ChemistryRules.Fertility).FrustrationMinutes ?? 0;
        }

        Assert.Equal(0, Frustration(3, rich: true));
        Assert.True(Frustration(4, rich: true) > 0);
        Assert.True(Frustration(6, rich: true) > Frustration(4, rich: true));
        Assert.True(Frustration(4, rich: false) > Frustration(4, rich: true));
    }

    /// <summary>O quarto filho enche a casa; é o quinto parto que pesa. Quem acaba de nascer não conta como filho que já estava lá.</summary>
    [Fact]
    public void The_child_just_born_is_not_one_of_those_already_at_home()
    {
        var world = World(new ChemistryRules());
        var mother = Person(world);
        var kids = Enumerable.Range(0, 4).Select(i => Person(world, age: i, mother: mother)).ToArray(); // o de idade 0 é o deste parto
        HormonesTests.Home(world, [mother, .. kids]);
        ChemistryInvention.OnBirth(world, mother, null);
        Assert.Null(world.Invention!.Chemistry);

        var twin = Person(world, age: 0, mother: mother);
        world.FindHousehold(mother.Household!.Value)!.AddMember(twin.Id);
        ChemistryInvention.OnBirth(world, mother, null);
        Assert.Null(world.Invention!.Chemistry);
    }

    // --- acreditar: só pelo que se vê ---

    private static Npc[] Treat(WorldState world, Npc healer, Preparation p, int cases, bool survived, HormonesTests.Sink? sink = null)
    {
        var sick = new List<Npc>();
        for (int i = 0; i < cases; i++)
        {
            var patient = Person(world);
            HormonesTests.Home(world, patient);
            sick.Add(patient);
            ChemistryInvention.Outcome(world, HormonesTests.Ctx(world, sink), new Infection(patient.Id, p.Target, world.CurrentDate.TotalHours)
            { RemedyId = p.Id, RemedyFrom = healer.Id.Value, OnsetTick = world.CurrentDate.TotalHours }, [patient.Id], survived);
        }
        return [.. sick];
    }

    [Fact]
    public void A_mixture_is_born_a_suspicion_and_only_the_cases_seen_confirm_or_end_it()
    {
        foreach (bool cured in new[] { true, false })
        {
            var world = World(new ChemistryRules { RecoveryCreditPm = 1000 });
            var maker = Person(world);
            var kin = Person(world);
            HormonesTests.Home(world, maker, kin);
            var sink = new HormonesTests.Sink();
            // argila contra a febre: não serve de nada, e quem a fez não tem como saber
            ChemistryInvention.Complete(world, HormonesTests.Ctx(world, sink), maker, 3, Clay, 0, 400);
            var ledger = world.Invention!.Chemistry!;
            var p = Assert.Single(ledger.Preparations);
            Assert.False(Assert.Single(ledger.Known).Confirmed);
            Assert.DoesNotContain(sink.Events, e => e.Kind is WorldEventKind.DesignPrototyped or WorldEventKind.PrototypeFailed);
            Months(world, 240);
            Assert.False(ledger.Knows(kin.Id.Value, p.Id)); // suspeita não se ensina

            Treat(world, maker, p, 2, cured, sink);
            Assert.False(Assert.Single(ledger.Known).Confirmed);
            Treat(world, maker, p, 1, cured, sink);
            if (cured)
            {
                Assert.True(Assert.Single(ledger.Known).Confirmed); // acredita no que não funciona
                Assert.NotNull(ledger.Find(p.Id)!.ConfirmedTick);
                Assert.Single(sink.Events, e => e.Kind == WorldEventKind.DesignPrototyped);
            }
            else
            {
                Assert.Empty(ledger.Known);
                Assert.Empty(ledger.Preparations);
                Assert.Empty(ledger.Lost); // era só uma suspeita: não deixa lápide
                Assert.Equal(Preparation.Encode(Clay), ledger.MindOf(maker.Id.Value, 3).LastTried);
                Assert.Single(sink.Events, e => e.Kind == WorldEventKind.PrototypeFailed);
            }
        }
    }

    /// <summary>Surtos seguidos numa vila com duas curandeiras: uma tem o que serve, a outra o que não serve. Nenhuma lê o efeito.</summary>
    [Fact]
    public void What_works_is_believed_more_often_than_what_does_not_and_the_useless_is_sometimes_believed()
    {
        (int Real, int Useless) Believers(ulong seed)
        {
            var profile = new DiseaseProfile(Flux, 0, 0.3, 7, 90) { LethalityReductionAtFullCare = 0.8, DurationReductionAtFullCare = 0.5 };
            var world = World(new ChemistryRules(), seed, DiseasePresets.PreIndustrial with { Diseases = [profile] });
            long now = world.CurrentDate.TotalHours;
            var makers = new List<(Npc Npc, Preparation P)>();
            for (int i = 0; i < 40; i++)
            {
                var maker = Person(world);
                var kids = Enumerable.Range(0, 6).Select(k => Person(world, age: 3 + k, mother: maker)).ToArray();
                HormonesTests.Home(world, [maker, .. kids]);
                var mix = i % 2 == 0 ? Clay : [new Ingredient(9, 1)];
                ChemistryInvention.Complete(world, HormonesTests.Ctx(world), maker, Flux, mix, 0, 400);
                makers.Add((maker, Preparation.Create(Flux, mix, 0, 0, 0)));
                foreach (var kid in kids) world.AddInfection(new Infection(kid.Id, Flux, now + 7 * 24) { InfectedTick = now, OnsetTick = now });
            }
            new WorldClock([new OutbreakSystem()]).Run(world, 24 * 12);
            int Count(int parity) => makers.Where((m, i) => i % 2 == parity && world.Invention!.Chemistry!.Known.Any(k => k.NpcId == m.Npc.Id.Value && k.DesignId == m.P.Id && k.Confirmed)).Count();
            return (Count(0), Count(1));
        }

        var runs = Enumerable.Range(1, 12).Select(s => Believers((ulong)s)).ToList();
        output.WriteLine($"acreditam (de 20) no que serve / no que não serve: {string.Join(" ", runs.Select(r => $"{r.Real}/{r.Useless}"))}");
        Assert.True(runs.Sum(r => r.Real) > 2 * runs.Sum(r => r.Useless));
        Assert.True(runs.Sum(r => r.Useless) > 0);
    }

    [Fact]
    public void Months_of_use_without_pregnancy_confirm_the_contraceptive_and_a_pregnancy_counts_against_it()
    {
        var world = World(new ChemistryRules { DropChancePm = 0 });
        var woman = Person(world);
        HormonesTests.Home(world, woman);
        ChemistryInvention.Complete(world, HormonesTests.Ctx(world), woman, ChemistryRules.Fertility, [new Ingredient(3, 1)], 0, 400);
        var ledger = world.Invention!.Chemistry!;
        ledger.PutUser(new PreparationUse(woman.Id.Value, ledger.Preparations[0].Id, world.CurrentDate.TotalHours, 1000));
        Months(world, 9);
        Assert.Equal((2, 2, false), (ledger.Known[0].Trials, ledger.Known[0].Good, ledger.Known[0].Confirmed));
        Months(world, 4);
        Assert.True(ledger.Known[0].Confirmed);

        woman.BecomePregnant(world.CurrentDate.AddHours(24 * 200));
        Months(world, 1);
        Assert.Equal((4, 3), (ledger.Known[0].Trials, ledger.Known[0].Good));
    }

    // --- a escolha do preparado ---

    /// <summary>Em casa há quem faça bem o que pouco ajuda (ou o que faz mal) e quem faça pior o que ajuda mais: vale o efeito percebido, como sai
    /// das mãos, menos o mal percebido.</summary>
    [Theory]
    [InlineData(300, 1000, 0)] // pouco efeito, mão perfeita
    [InlineData(900, 1000, 700)] // muito efeito e muito mal
    [InlineData(900, 200, 0)] // muito efeito, mão ruim
    public void The_choice_weighs_the_perceived_effect_the_hand_and_the_harm(int priorPm, short fidelityPm, int harmPm)
    {
        var world = World(new ChemistryRules());
        var sick = Person(world);
        var skilled = Person(world);
        var other = Person(world);
        HormonesTests.Home(world, sick, skilled, other);
        var ledger = world.Invention!.Chemistry = new ChemistryLedger();
        var worse = Preparation.Create(Flux, [new Ingredient(5, 3)], skilled.Id.Value, 0, 0);
        var better = Preparation.Create(Flux, Clay, other.Id.Value, 0, 0);
        ledger.Add(worse);
        ledger.Add(better);
        ledger.Learn(new KnownPreparation(skilled.Id.Value, worse.Id, fidelityPm, DesignOrigin.Invented, 0, priorPm, harmPm, Confirmed: true));
        ledger.Learn(new KnownPreparation(other.Id.Value, better.Id, 700, DesignOrigin.Taught, 0, 800, Confirmed: true));

        Assert.Equal(better.Id, ChemistryInvention.Treat(world, HormonesTests.Ctx(world), sick, Flux)!.Value.Preparation.Id);
    }

    [Fact]
    public void Harm_seen_at_home_weighs_against_the_preparation()
    {
        var world = World(new ChemistryRules { PoisonDeathPpm = 0 });
        var sick = Person(world);
        var maker = Person(world);
        HormonesTests.Home(world, sick, maker);
        var p = Give(world, 3, [new Ingredient(8, 1), new Ingredient(1, 1), new Ingredient(2, 1)], maker);
        int before = world.Invention!.Chemistry!.KnownFor(maker.Id.Value, 3).WorthPm;
        ChemistryInvention.SideEffects(world, HormonesTests.Ctx(world), sick, p);
        Assert.True(sick.Health < 100);
        Assert.True(world.Invention.Chemistry.KnownFor(maker.Id.Value, 3).WorthPm < before);
    }

    // --- só adultos, e o corpo do jogador ---

    /// <summary>Tudo o que toca a contracepção, aos 17 e aos 18: a frustração do parto, provar, usar, aprender, ensinar e fornecer.</summary>
    [Theory]
    [InlineData(17.0, false)]
    [InlineData(18.1, true)]
    public void Contraception_is_only_for_adults(double age, bool allowed)
    {
        var rules = Eager with { AcceptancePm = 1000, AdoptChancePm = 1000, DropChancePm = 0 };

        var birth = World(rules);
        var mother = Person(birth, age: age);
        HormonesTests.Home(birth, [mother, .. Enumerable.Range(0, 5).Select(_ => Person(birth, age: 1, mother: mother))]);
        ChemistryInvention.OnBirth(birth, mother, null);
        Assert.Equal(allowed, birth.Invention!.Chemistry is not null);

        var tries = World(rules);
        var seeker = Person(tries, age: age);
        HormonesTests.Home(tries, seeker);
        (tries.Invention!.Chemistry = new ChemistryLedger()).PutMind(new ChemistryMind(seeker.Id.Value, ChemistryRules.Fertility, 2000));
        Months(tries, 6);
        Assert.Equal(allowed, tries.InventionTally.Chemistry.Attempts > 0);

        var uses = World(rules);
        var user = Person(uses, age: age);
        var elder = Person(uses, age: 45);
        HormonesTests.Home(uses, user, elder);
        var p = Give(uses, ChemistryRules.Fertility, Root, elder);
        uses.Invention!.Chemistry!.PutMind(new ChemistryMind(user.Id.Value, ChemistryRules.Fertility, 2000));
        Months(uses, 6);
        Assert.Equal(allowed, uses.InventionTally.Chemistry.UseStarts > 0);
        Assert.Equal(allowed, Lessons(rules, age, 45)); // aprende
        Assert.Equal(allowed, Lessons(rules, 45, age)); // ensina
        Assert.True(uses.Invention.Chemistry.Knows(elder.Id.Value, p.Id));

        var asks = World(rules with { BaseAttemptChancePm = 0 }); // ela não prova o próprio
        var adult = Person(asks);
        var young = Person(asks, age: age);
        HormonesTests.Home(asks, adult, young);
        Give(asks, ChemistryRules.Fertility, Root, young);
        asks.Invention!.Chemistry!.PutMind(new ChemistryMind(adult.Id.Value, ChemistryRules.Fertility, 2000));
        Months(asks, 2);
        Assert.Equal(allowed, asks.InventionTally.Chemistry.UseStarts > 0); // fornece
    }

    /// <summary>Uma mestra e uma parente em casa, doze meses com ensino certo: a parente aprendeu o contraceptivo?</summary>
    private static bool Lessons(ChemistryRules rules, double teacherAge, double pupilAge)
    {
        var world = World(rules);
        world.UseInvention(world.InventionRules! with { TeachChancePm = 1000 });
        var teacher = Person(world, age: teacherAge);
        var pupil = Person(world, age: pupilAge);
        HormonesTests.Home(world, teacher, pupil);
        var p = Give(world, ChemistryRules.Fertility, Root, teacher);
        Months(world, 6);
        return world.Invention!.Chemistry!.Knows(pupil.Id.Value, p.Id);
    }

    [Fact]
    public void A_body_led_by_a_player_takes_and_tries_nothing_by_itself()
    {
        foreach (bool led in new[] { false, true })
        {
            var world = World(Eager with { AcceptancePm = 1000, AdoptChancePm = 1000, DropChancePm = 0 });
            var npc = Person(world);
            var healer = Person(world);
            HormonesTests.Home(world, npc, healer);
            Give(world, Flux, Clay, healer);
            Give(world, ChemistryRules.Fertility, Root, healer);
            var ledger = world.Invention!.Chemistry!;
            ledger.PutMind(new ChemistryMind(npc.Id.Value, ChemistryRules.Fertility, 2000));
            ledger.PutMind(new ChemistryMind(npc.Id.Value, 3, 2000));
            if (led) Assert.True(npc.Incarnate("jogador").IsSuccess);
            Assert.Equal(led, ChemistryInvention.Treat(world, HormonesTests.Ctx(world), npc, Flux) is null);
            Months(world, 3);
            Assert.Equal(led, ledger.UserIndex(npc.Id.Value) < 0);
            Assert.Equal(led, ledger.MindOf(npc.Id.Value, 3).Attempts == 0);
        }
    }

    // --- o contraceptivo ---

    /// <summary>Par controlado: 60 casais iguais (idade, paridade, saúde), metade usa. Fecundabilidade 0,25 por mês; conta concepções por
    /// mulher-ano, repondo a gravidez a cada mês.</summary>
    private static (double Users, double Others) Fecundity(ulong seed, Ingredient[] mix)
    {
        var world = World(new ChemistryRules(), seed, reproduction: HormonesTests.Certain with { FemaleMonthlyFecundability = AgeCurve.Of((0, 0.25)) });
        var wives = new List<Npc>();
        for (int i = 0; i < 60; i++)
        {
            var wife = Person(world);
            var husband = Person(world, Sex.Male, 33);
            HormonesTests.Home(world, wife, husband);
            HormonesTests.Wed(wife, husband);
            wives.Add(wife);
        }
        var p = Give(world, ChemistryRules.Fertility, mix, wives[0]);
        for (int i = 0; i < wives.Count; i += 2) world.Invention!.Chemistry!.PutUser(new PreparationUse(wives[i].Id.Value, p.Id, 0, 1000));
        var natality = new NatalitySystem();
        int[] conceived = [0, 0];
        const int months = 24;
        for (int m = 0; m < months; m++)
        {
            natality.Tick(world, HormonesTests.Ctx(world));
            for (int i = 0; i < wives.Count; i++)
                if (wives[i].PregnantUntil is not null) { conceived[i % 2]++; wives[i].ClearPregnancy(); }
            world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
        }
        double years = 30 * months / 12.0;
        return (conceived[0] / years, conceived[1] / years);
    }

    [Fact]
    public void Users_conceive_less_than_their_pairs_and_the_preparation_fails_at_its_declared_rate()
    {
        var rules = new ChemistryRules();
        double failure = 1 - ChemistryEvaluator.Evaluate(Root, rules.Target(ChemistryRules.Fertility)!, rules).EfficacyPm / 1000.0;
        var runs = Enumerable.Range(1, 20).Select(s => Fecundity((ulong)s, Root)).ToList();
        double users = runs.Average(r => r.Users), others = runs.Average(r => r.Others);
        output.WriteLine($"concepções por mulher-ano: usuárias {users:F3}, pares {others:F3}, razão {users / others:F3}, falha declarada {failure:F3}; seeds com menos: {runs.Count(r => r.Users < r.Others)}/20");

        Assert.True(runs.Count(r => r.Users < r.Others) >= 18);
        Assert.True(users > 0); // falha existe
        Assert.InRange(users / others, failure * 0.8, failure * 1.25);
    }

    [Fact]
    public void A_pregnancy_under_use_ends_the_use_and_counts_as_the_preparation_failing()
    {
        var world = World(new ChemistryRules());
        var woman = Person(world);
        HormonesTests.Home(world, woman);
        var p = Give(world, ChemistryRules.Fertility, Root, woman);
        world.Invention!.Chemistry!.PutUser(new PreparationUse(woman.Id.Value, p.Id, 0, 1000));
        woman.BecomePregnant(world.CurrentDate.AddHours(24 * 200));
        Months(world, 1);
        Assert.Empty(world.Invention.Chemistry.Users);
        Assert.Equal(1, world.InventionTally.Chemistry.UseFailures);
    }

    /// <summary>40 mulheres com filhos demais e o saber em casa, 24 meses: quantos meses de uso a norma deixa.</summary>
    private static long UseMonths(ulong seed, int acceptancePm)
    {
        var world = World(new ChemistryRules { AcceptancePm = acceptancePm, FrustrationKeepPm = 1000 }, seed);
        for (int i = 0; i < 40; i++)
        {
            var woman = Person(world);
            HormonesTests.Home(world, woman);
            Give(world, ChemistryRules.Fertility, Root, woman);
            world.Invention!.Chemistry!.PutMind(new ChemistryMind(woman.Id.Value, ChemistryRules.Fertility, 400));
        }
        Months(world, 24);
        return world.InventionTally.Chemistry.UseMonths;
    }

    [Fact]
    public void A_norm_of_strong_prohibition_gives_fewer_users_than_the_control()
    {
        var pairs = Enumerable.Range(1, 10).Select(s => (Strict: UseMonths((ulong)s, 50), Control: UseMonths((ulong)s, 400))).ToList();
        output.WriteLine(string.Join(" ", pairs.Select(p => $"{p.Strict}/{p.Control}")));
        Assert.All(pairs, p => Assert.True(p.Strict < p.Control));
        Assert.Equal(0, UseMonths(1, 0)); // proibição absoluta
    }

    // --- o remédio ---

    /// <summary>Surto forçado: 120 crianças adoecem no mesmo dia de fluxo com letalidade 30%, cada uma com a mãe; com
    /// <paramref name="cure"/>, as mães sabem o preparado. Devolve as mortes da doença.</summary>
    private static int OutbreakDeaths(ulong seed, bool cure, int disease = Flux)
    {
        var profile = new DiseaseProfile(disease, 0, 0.3, 7, 90) { LethalityReductionAtFullCare = 0.8, DurationReductionAtFullCare = 0.3 };
        var world = World(new ChemistryRules(), seed, DiseasePresets.PreIndustrial with { Diseases = [profile] });
        long now = world.CurrentDate.TotalHours;
        for (int i = 0; i < 120; i++)
        {
            var mother = Person(world);
            var child = Person(world, age: 4, mother: mother);
            HormonesTests.Home(world, mother, child);
            if (cure) Give(world, Flux, Clay, mother);
            world.AddInfection(new Infection(child.Id, disease, now + 7 * 24) { InfectedTick = now, OnsetTick = now });
        }
        var sink = new HormonesTests.Sink();
        new WorldClock([new OutbreakSystem()], sink: sink).Run(world, 24 * 10);
        return sink.Events.Count(e => e is { Kind: WorldEventKind.Disease, SourceSystem: "NpcDeath" });
    }

    [Fact]
    public void In_a_forced_outbreak_the_treated_die_less_in_at_least_18_of_20_seeds()
    {
        var pairs = Enumerable.Range(1, 20).Select(s => (Treated: OutbreakDeaths((ulong)s, true), Control: OutbreakDeaths((ulong)s, false))).ToList();
        output.WriteLine($"mortes tratados/controle em 120 doentes: {string.Join(" ", pairs.Select(p => $"{p.Treated}/{p.Control}"))}");
        Assert.True(pairs.Count(p => p.Treated < p.Control) >= 18);
    }

    [Fact]
    public void The_remedy_for_one_disease_does_nothing_for_another() =>
        Assert.Equal(OutbreakDeaths(1, false, disease: 3), OutbreakDeaths(1, true, disease: 3));

    /// <summary>#166: a doença que nasceu de outra se trata com o preparado da família; a que veio de um bicho, não.</summary>
    [Theory]
    [InlineData(Flux, true)]
    [InlineData(12, false)]
    public void The_remedy_serves_the_diseases_born_from_the_one_it_was_made_for(int root, bool treated)
    {
        var world = World(new ChemistryRules());
        var (sick, healer) = (Person(world), Person(world));
        HormonesTests.Home(world, sick, healer);
        var p = Give(world, Flux, Clay, healer);
        long now = world.CurrentDate.TotalHours;
        world.AddStrain(new DiseaseStrain(12, world.DiseaseRules.Find(Flux)! with { Id = 12, Name = "" }, treated ? DiseaseOrigin.Mutation : DiseaseOrigin.Animal,
            treated ? Flux : null, root, now, default));
        world.AddInfection(new Infection(sick.Id, 12, now + 7 * 24) { InfectedTick = now, OnsetTick = now });
        new OutbreakSystem().Tick(world, HormonesTests.Ctx(world));
        Assert.Equal(treated ? p.Id : 0, world.Infections.Single(i => i.Npc == sick.Id && i.Disease == 12).RemedyId);
    }

    [Fact]
    public void The_sick_buy_from_someone_in_town_and_without_coin_go_untreated()
    {
        (int Remedy, long Buyer, long Seller) Run(long coins)
        {
            var world = World(new ChemistryRules());
            var sick = Person(world);
            var healer = Person(world);
            HormonesTests.Home(world, sick);
            HormonesTests.Home(world, healer);
            var p = Give(world, Flux, Clay, healer);
            world.GetOrCreateRelationship(new LivingWorld.Domain.Population.Family.RelationshipKey(sick.Id, healer.Id), 0); // #936: só se procura quem se conhece
            sick.CreditWallet(new Money(coins));
            long now = world.CurrentDate.TotalHours;
            world.AddInfection(new Infection(sick.Id, Flux, now + 7 * 24) { InfectedTick = now, OnsetTick = now });
            new OutbreakSystem().Tick(world, HormonesTests.Ctx(world));
            var infection = world.Infections.Single(i => i.Npc == sick.Id && i.Disease == Flux);
            Assert.True(infection.RemedyId == 0 || infection.RemedyId == p.Id);
            return (infection.RemedyId, sick.Wallet.Amount, healer.Wallet.Amount);
        }

        var broke = Run(0);
        var paid = Run(1000);
        Assert.Equal((0, 0L, 0L), broke);
        Assert.NotEqual(0, paid.Remedy);
        Assert.True(paid.Seller > 0);
        Assert.Equal(1000, paid.Buyer + paid.Seller); // a moeda só muda de mão
    }

    [Fact]
    public void A_toxic_preparation_can_kill_with_the_cause_on_record_and_the_house_drops_it()
    {
        var deadly = new ChemistryRules { PoisonDeathPpm = 1_000_000 };
        var world = World(deadly);
        var tester = Person(world);
        var heir = Person(world);
        HormonesTests.Home(world, tester, heir);
        var sink = new HormonesTests.Sink();
        ChemistryInvention.Complete(world, HormonesTests.Ctx(world, sink), tester, 3, [new Ingredient(8, 3)], 0, 500);
        Assert.False(tester.IsAlive);
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.Death && e.Payload == $"{tester.Id.Value}|{ChemistryInvention.PoisonCause}");
        Assert.Contains(sink.Events, e => e.Kind == WorldEventKind.PrototypeFailed);
        Assert.Empty(world.Invention!.Chemistry!.Preparations);

        var patient = Person(world);
        HormonesTests.Home(world, patient, heir);
        var poison = Give(world, 3, [new Ingredient(8, 1), new Ingredient(1, 1), new Ingredient(2, 1)], heir);
        ChemistryInvention.SideEffects(world, HormonesTests.Ctx(world, sink), patient, poison);
        Assert.False(patient.IsAlive);
        Assert.False(world.Invention.Chemistry.Knows(heir.Id.Value, poison.Id));
    }

    // --- difusão e perda ---

    /// <summary>#156: quem emigrou e foi para o arquivo frio leva o que sabia, o que tomava e o que pensava; o livro não cresce com quem saiu.</summary>
    [Fact]
    public void Who_left_for_the_archive_takes_what_they_knew_out_of_the_book()
    {
        var world = World(new ChemistryRules());
        var (leaves, stays) = (Person(world), Person(world));
        var shared = Give(world, 0, Clay, leaves, stays);
        var alone = Give(world, Flux, Root, leaves);
        var ledger = world.Invention!.Chemistry!;
        ledger.PutUser(new PreparationUse(leaves.Id.Value, shared.Id, 0, 1000));

        world.ForgetBooksOf(leaves.Id);

        Assert.All(ledger.Known, k => Assert.Equal(stays.Id.Value, k.NpcId));
        Assert.Empty(ledger.Users);
        Assert.NotNull(ledger.Find(shared.Id));
        Assert.Null(ledger.Find(alone.Id)); // saiu com quem era o único a saber
    }

    [Fact]
    public void Knowledge_spreads_by_ties_and_dies_with_the_last_who_knew()
    {
        var world = World(new ChemistryRules());
        var teacher = Person(world);
        var kin = Person(world);
        var stranger = Person(world);
        HormonesTests.Home(world, teacher, kin);
        HormonesTests.Home(world, stranger);
        var p = Give(world, Flux, Clay, teacher);
        var ledger = world.Invention!.Chemistry!;
        Months(world, 120);
        Assert.True(ledger.Knows(kin.Id.Value, p.Id));
        Assert.True(ledger.KnownFor(kin.Id.Value, Flux).FidelityPm < 1000); // aprendeu com perda
        Assert.False(ledger.Knows(stranger.Id.Value, p.Id)); // sem vínculo não aprende

        NpcDeath.Apply(world, HormonesTests.Ctx(world), teacher, WorldEventKind.OldAge);
        Assert.NotNull(ledger.Find(p.Id));
        NpcDeath.Apply(world, HormonesTests.Ctx(world), kin, WorldEventKind.OldAge);
        Assert.Null(ledger.Find(p.Id));
        Assert.Equal(p.Id, ledger.Lost.Single().DesignId);
        Assert.True(DesignQuery.Of(world, p.Id).Value!.Lost);
    }

    [Fact]
    public void The_query_tells_what_the_preparation_treats_and_what_it_measures()
    {
        var world = World(new ChemistryRules());
        var healer = Person(world);
        var p = Give(world, Flux, Clay, healer);
        var view = DesignQuery.Of(world, p.Id).Value!;
        Assert.Equal(("remedy", Flux, "diarreia", 1), (view.Function, view.Preparation!.Target, view.Preparation.TargetName, view.Knowers));
        Assert.Equal(0.5, view.Preparation.Efficacy);
        Assert.Contains(DesignQuery.All(world), l => l.Id == p.Id && l is { Function: "remedy", Lost: false });
    }

    // --- estado canônico ---

    [Fact]
    public void Chemistry_survives_the_snapshot_and_the_reopened_world_goes_on_the_same()
    {
        (WorldState World, WorldClock Clock) New() => ScenarioRunner.Create(seed: 5, initialPopulation: 40,
            inventionRules: ScenarioRunner.DefaultInventionRules with { Chemistry = Eager });
        var (world, clock) = New();
        int days = 0; // até a primeira doença ou o primeiro parto que faz alguém pensar num preparado (#1338: com lenha, vem mais tarde nesta vila)
        for (; days < 360 && (days < 120 || world.Invention!.Chemistry is null); days += 30) clock.Run(world, 24 * 30);
        Assert.NotNull(world.Invention!.Chemistry);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(world.Invention.Chemistry.Minds, back.Invention!.Chemistry!.Minds);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));

        var (twin, twinClock) = New();
        twinClock.Run(twin, 24 * days);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(twin));

        // o hash guardado anda junto com o livro da química
        string before = WorldSnapshot.CanonicalHash(world);
        world.Invention.Chemistry!.PutMind(new ChemistryMind(1, 2, 999));
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
    }

    // --- o bloco do cenário ---

    [Fact]
    public void The_scenario_block_is_optional_and_a_bad_field_is_named_in_the_error()
    {
        Assert.Null(Load(null).World!.InventionRules!.Chemistry);
        Assert.Equal(new ChemistryRules().Substances.Count, Load("{}").World!.InventionRules!.Chemistry!.Substances.Count);
        Assert.Equal(900, Load("""{"AcceptancePm": 900}""").World!.InventionRules!.Chemistry!.AcceptancePm);
        Assert.StartsWith("Invention.Chemistry.AdultAgeYears", Load("""{"AdultAgeYears": 16}""").Error);
        Assert.StartsWith("Invention.Chemistry.AcceptancePm", Load("""{"AcceptancePm": 2000}""").Error);
        Assert.Contains("Acceptance", Load("""{"Acceptance": 1}""").Error);
        Assert.StartsWith("Invention.Chemistry.Substances[0].PotencyPm",
            Load("""{"Substances": [{"Id": 1, "Name": "a", "GatherMinutes": 1, "ToxicityPm": 0, "PotencyPm": [1]}]}""").Error);
        Assert.StartsWith("Invention.Chemistry.Targets[0].Id",
            Load("""{"Targets": [{"Id": 99, "WeightsPm": [0, 0, 0, 0, 0], "MaxEfficacyPm": 100}]}""").Error);
    }

    /// <summary>A química e a carga (#176) no mesmo cenário: um bloco não apaga o outro.</summary>
    [Fact]
    public void Chemistry_and_cargo_in_the_same_scenario_both_reach_the_world()
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        root["Invention"] = JsonNode.Parse("""{"Cargo": {}, "Chemistry": {"AcceptancePm": 900}}""");
        var rules = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World.InventionRules!;
        Assert.NotNull(rules.Cargo);
        Assert.Equal(900, rules.Chemistry!.AcceptancePm);
    }

    private static (WorldState? World, string Error) Load(string? chemistry)
    {
        var root = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        if (chemistry is not null) root["Invention"] = new JsonObject { ["Chemistry"] = JsonNode.Parse(chemistry) };
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        return (result.IsSuccess ? result.Value.World : null, result.Error ?? "");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(dir!.FullName, "LivingWorld.sln")) && !Directory.Exists(Path.Combine(dir.FullName, "scenarios"))) dir = dir.Parent!;
        return dir.FullName;
    }

    /// <summary>Um mundo gravado pela <c>main</c> de antes da #177 reabre com o mesmo hash e segue sem química: ninguém passa a inventar preparado nele.</summary>
    [Fact]
    public void A_world_saved_before_chemistry_reopens_with_the_same_hash_and_goes_on_without_it()
    {
        var world = OldSaves.Open(OldSaves.Village);

        Assert.Equal(OldSaves.VillageHash, OldSaves.HashBeforeConversion(world));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 5);
        Assert.Null(world.InventionRules!.Chemistry);
        Assert.Null(world.Invention!.Chemistry);
    }
}
