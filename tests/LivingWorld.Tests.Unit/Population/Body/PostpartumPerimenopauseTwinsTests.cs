using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Body;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Population.Body;

/// <summary>#161: a tristeza pós-parto no cuidado do bebê, o ciclo que falha antes da menopausa e os gêmeos do mesmo óvulo.</summary>
public class PostpartumPerimenopauseTwinsTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private static readonly WorldCalendar Calendar = ScenarioRunner.DefaultCalendar;

    private enum Helper { None, Father, WetNurse }

    private static ReproductionRules Rules(double depressed, double withdrawal = 0.8) => ReproductionRules.Default with
    {
        Endocrine = EndocrineRules.Default with { PostpartumDepressionShare = depressed },
        Transitions = new() { PostpartumCareWithdrawal = withdrawal },
    };

    /// <summary>Mãe que acabou de parir (com a tristeza, se a regra a dá) e o bebê, com ou sem outro cuidador em casa.</summary>
    private static (Npc Mother, Npc Baby) Newborn(WorldState world, Helper helper)
    {
        long now = world.CurrentDate.TotalHours;
        var mother = HormonesTests.Person(world, Sex.Female, 26);
        mother.SetReproduction(new ReproductiveState(Parity: 1, LastBirthTick: now, InfecundUntilTick: now + 480 * 24));
        var baby = HormonesTests.Person(world, Sex.Female, 0, mother: mother);
        baby.SetGestationAtBirth(268);
        var members = new List<Npc> { mother, baby };
        if (helper != Helper.None)
        {
            var other = HormonesTests.Person(world, helper == Helper.Father ? Sex.Male : Sex.Female, 28);
            if (helper == Helper.WetNurse) other.SetReproduction(new ReproductiveState(Parity: 1, LastBirthTick: now - 24));
            members.Add(other);
        }
        HormonesTests.Home(world, [.. members]);
        if (PostpartumCare.IsLowAfterBirth(world, mother, now))
            PsycheMechanic.Feel(world, mother, now,
                new LifeEventImpact(0, Grief: world.PopulationRules.Fertility.Endocrine.PostpartumLowMood), loneliness: 0.3);
        return (mother, baby);
    }

    /// <summary>Mortes no primeiro ano entre <paramref name="count"/> bebês que mamam todo dia, no sorteio mensal de sempre.</summary>
    private static int FirstYearDeaths(double depressed, Helper helper, int count = 600)
    {
        var world = HormonesTests.World(Rules(depressed));
        var babies = Enumerable.Range(0, count).Select(_ => Newborn(world, helper).Baby).ToList();
        int dead = 0;
        for (int month = 0; month < Calendar.MonthsPerYear; month++)
        {
            long now = world.CurrentDate.TotalHours;
            if (helper == Helper.WetNurse) // ela segue dando de mamar
                foreach (var npc in world.AliveNpcIndex.Alive) if (npc.MotherId is null && npc.Reproduction is not null) npc.MarkLactation(now);
            for (int i = babies.Count - 1; i >= 0; i--)
            {
                babies[i].MarkNursed(now);
                babies[i].SetHunger(100, now);
                // o mesmo sorteio mensal da mortalidade, por bebê e mês
                if (world.Rng.StreamFor("mortality", unchecked(babies[i].Id.Value * 1_000_003L + now)).NextDouble()
                    >= MortalitySystem.WindowRisk(world, babies[i], now, Calendar.HoursPerMonth)) continue;
                dead++;
                babies.RemoveAt(i);
            }
            world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
        }
        return dead;
    }

    [Fact]
    public void A_sad_mother_alone_loses_more_babies_in_the_first_year_and_another_adult_at_home_closes_most_of_the_gap()
    {
        // cada par tem a mesma casa e os mesmos sorteios: só a tristeza muda
        int Extra(Helper helper, out int control) => FirstYearDeaths(1, helper) - (control = FirstYearDeaths(0, helper));
        int alone = Extra(Helper.None, out int controlAlone), helped = Extra(Helper.Father, out int controlHelped), nursed = Extra(Helper.WetNurse, out _);
        double ratio = (controlAlone + alone) / (double)controlAlone;
        string shown = $"mortes a mais no 1º ano em 600 bebês: sozinha {alone} (controle {controlAlone}), com outro adulto {helped} (controle {controlHelped}), com outra lactante {nursed}";
        output.WriteLine(shown);

        Assert.True(alone > 0.2 * controlAlone, shown);
        Assert.True(helped > 0 && helped < 0.6 * alone, shown);
        Assert.Equal(0, nursed); // outra lactante repõe tudo
        Assert.InRange(ratio, 1.09, 3.24); // intervalo de Weobong et al. 2015 até os 12 meses
    }

    [Fact]
    public void The_sad_mother_skips_feeds_in_proportion_to_her_sadness_and_gives_less_milk()
    {
        var world = HormonesTests.World(Rules(1));
        var (mother, baby) = Newborn(world, Helper.None);
        long birth = world.CurrentDate.TotalHours;
        double sad = PsycheMechanic.EmotionOf(world, mother, Emotion.Grief, birth);
        double Missed(long from) => Enumerable.Range(0, 2000).Count(i => PostpartumCare.MissesFeed(world, baby, from + i % 48 + i / 48 * 1L)) / 2000.0;

        Assert.Equal(0.8 * sad, PostpartumCare.Deficit(world, baby, birth), 12);
        Assert.InRange(Missed(birth), 0.8 * sad - 0.2, 0.8 * sad + 0.2);
        Assert.True(PostpartumCare.Deficit(world, baby, birth + 200 * 24) < 0.6 * PostpartumCare.Deficit(world, baby, birth)); // passa com os meses
        Assert.Equal(1 - 0.8 * sad, Lactation.NursingLoad(world, mother, birth), 12);
    }

    [Fact]
    public void A_mother_who_grieves_something_else_or_the_rule_off_leaves_the_care_whole()
    {
        var world = HormonesTests.World(Rules(0));
        var (mother, baby) = Newborn(world, Helper.None);
        long now = world.CurrentDate.TotalHours;
        PsycheMechanic.Feel(world, mother, now, new LifeEventImpact(0, Grief: 1), loneliness: 0);
        var off = HormonesTests.World(Rules(1, withdrawal: 0));
        var (_, other) = Newborn(off, Helper.None);

        Assert.Equal((0.0, 0.0), (PostpartumCare.Deficit(world, baby, now), PostpartumCare.Deficit(off, other, off.CurrentDate.TotalHours)));
    }

    /// <summary>#161 com #151: a parida triste com a mãe velha em casa. A avó que ainda se vira cobre a casa e as mamadas; a que depende de
    /// cuidado não cobre nenhuma das duas, e o bebê fica como o da mãe sozinha.</summary>
    [Fact]
    public void A_dependent_grandmother_covers_neither_the_lying_in_nor_the_feeds_of_a_sad_mother()
    {
        (double Missing, double Resting, bool Helped) House(bool? dependent)
        {
            var world = HormonesTests.World(Rules(1));
            var (mother, baby) = Newborn(world, Helper.None);
            long now = world.CurrentDate.TotalHours;
            var care = LivingWorld.Simulation.Population.Family.HouseholdCare.Rules(world)!;
            world.HouseholdCareBook.EnsureMother(mother.Id.Value);
            if (dependent is { } depends)
            {
                var grandmother = HormonesTests.Person(world, Sex.Female, 74);
                world.FindHousehold(mother.Household!.Value)!.AddMember(grandmother.Id);
                grandmother.JoinHousehold(mother.Household.Value);
                world.HouseholdCareBook.EnsureElder(grandmother.Id.Value, now).Dependent = depends; // nos dois casos já largou o trabalho pesado
            }
            new LivingWorld.Simulation.Population.Family.HouseholdCareSystem().Tick(world,
                new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, new NoEvents()));
            return (PostpartumCare.Deficit(world, baby, now),
                LivingWorld.Simulation.Population.Family.HouseholdCare.MotherRestShare(world, care, mother, now),
                world.HouseholdCare!.MotherOf(mother.Id.Value)!.Helper is not null);
        }

        var (alone, able, frail) = (House(null), House(false), House(true));

        Assert.True(alone.Missing > 0);
        Assert.Equal(alone, frail);
        Assert.True(able.Helped && able.Resting > alone.Resting, $"{able} contra {alone}");
        Assert.True(able.Missing < 0.6 * alone.Missing, $"{able} contra {alone}");
    }

    private sealed class NoEvents : IWorldEventSink
    {
        public void Record(WorldEvent evt) { }
    }

    /// <summary>#165: o pai preso e a ama presa seguem na casa do livro, mas não estão lá: o bebê fica como o da mãe sozinha, e volta a ter
    /// quem cubra quando soltam.</summary>
    [Fact]
    public void Someone_in_jail_covers_no_feed_and_covers_again_when_released()
    {
        double Missing(Helper helper, bool jailed, bool released = false)
        {
            var world = HormonesTests.World(Rules(1));
            world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default);
            var (_, baby) = Newborn(world, helper);
            var other = world.FindHousehold(baby.Household!.Value)!.Members[^1];
            var custody = (world.Crime!.Court ??= new LivingWorld.Simulation.Crime.CourtLedger()).Custody;
            if (jailed) custody.Add(new LivingWorld.Simulation.Crime.Custody { Npc = other.Value });
            if (released) custody.Clear();
            return PostpartumCare.Deficit(world, baby, world.CurrentDate.TotalHours);
        }

        double alone = Missing(Helper.None, jailed: false);
        Assert.True(alone > 0 && Missing(Helper.Father, jailed: false) < alone);
        Assert.Equal(alone, Missing(Helper.Father, jailed: true));
        Assert.Equal(alone, Missing(Helper.WetNurse, jailed: true));
        Assert.Equal(0, Missing(Helper.WetNurse, jailed: true, released: true));
    }

    /// <summary>A mamada que ninguém deu chega ao corpo: na refeição de verdade, sem papa em casa, o bebê segue com a fome que tinha.</summary>
    [Fact]
    public void A_missed_feed_leaves_the_baby_hungry_at_the_real_meal()
    {
        (int Fed, int Missed) Meals(double depressed)
        {
            var world = HormonesTests.World(Rules(depressed));
            int fed = 0, missed = 0;
            for (int i = 0; i < 300; i++)
            {
                var (_, baby) = Newborn(world, Helper.None);
                long now = world.CurrentDate.TotalHours;
                baby.SetHunger(40, now);
                var pantry = world.FindHousehold(baby.Household!.Value)!;
                foreach (var (resource, held) in pantry.Stock.ToList()) pantry.Withdraw(resource, held); // sem papa: só o peito
                bool misses = PostpartumCare.MissesFeed(world, baby, now);
                LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.TryApplyEat(world, baby, now);
                Assert.Equal(misses ? 40.0 : 100.0, (double)baby.HungerAt(now), 6);
                if (misses) missed++; else fed++;
            }
            return (fed, missed);
        }

        Assert.Equal((300, 0), Meals(depressed: 0));
        var (fed, missed) = Meals(depressed: 1);
        Assert.True(fed > 60 && missed > 60, $"{fed} mamadas, {missed} perdidas"); // retirada de 0,8 × tristeza de 0,5
    }

    // ---------------- anos antes da menopausa ----------------

    /// <summary>A concepção de um ato só também perde os ciclos que falham perto do fim; a mulher de 25 não muda.</summary>
    [Fact]
    public void A_single_act_conceives_less_in_the_last_years_and_the_same_in_youth()
    {
        int Conceived(double anovulation, bool late)
        {
            var world = HormonesTests.World(HormonesTests.Certain with { FemaleSterileFraction = ReproductionRules.Default.FemaleSterileFraction, Transitions = new() { LateCycleAnovulation = anovulation } });
            long year = Calendar.HoursPerYear, now = world.CurrentDate.TotalHours;
            int conceived = 0;
            for (int i = 0; i < 400; i++)
            {
                var woman = HormonesTests.Person(world, Sex.Female, late ? 41 : 25);
                double stop = world.PopulationRules.Fertility.FemaleSterileFraction.AgeAbove(Endocrine.SterilityDraw(world, woman));
                if (late && stop is < 41.5 or > 45) continue; // quem para dali a pouco
                var man = HormonesTests.Person(world, Sex.Male, 28);
                HormonesTests.Home(world, woman, man);
                if (NatalitySystem.TryConceiveByAssault(world, HormonesTests.Ctx(world), woman, man, 1, world.Rng.StreamFor("teste-ato", i))) conceived++;
            }
            return conceived;
        }

        int steady = Conceived(0, late: true), failing = Conceived(0.9, late: true);
        Assert.True(steady >= 20 && failing < 0.8 * steady, $"perto do fim: {failing} concepções contra {steady} sem a falha");
        Assert.Equal(Conceived(0, late: false), Conceived(0.9, late: false));
    }

    /// <summary>Por faixa de cinco anos a partir dos 35: ovulações e concepções esperadas que dão nascido por mulher-ano casada.</summary>
    private static (double[] Ovulations, double[] Births) ByAge(ReproductiveTransitionRules transitions)
    {
        var fertility = ReproductionRules.Default with { Transitions = transitions };
        var world = HormonesTests.World(fertility);
        var ovulations = new double[3];
        var births = new double[3];
        const int women = 400;
        var found = new long[2];
        var cohort = Enumerable.Range(0, women).Select(_ => HormonesTests.Person(world, Sex.Female, 35)).ToList();
        for (int m = 0; m < 15 * Calendar.MonthsPerYear; m++)
        {
            long now = world.CurrentDate.TotalHours;
            double age = 35 + m / (double)Calendar.MonthsPerYear;
            int band = m / (5 * Calendar.MonthsPerYear);
            foreach (var woman in cohort)
            {
                int n = Endocrine.Ovulations(world, woman, now, Calendar.HoursPerMonth, found);
                ovulations[band] += n / (5.0 * women);
                births[band] += n * fertility.FemaleCycleFecundability(age, Endocrine.SterilityDraw(world, woman))
                    * (1 - fertility.MiscarriageRiskByAge.At(age)) / (5.0 * women);
            }
            world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
        }
        return (ovulations, births);
    }

    [Fact]
    public void Between_forty_and_fifty_conceptions_fall_because_ovulations_are_missing()
    {
        var with = ByAge(new());
        var steady = ByAge(new() { LateCycleAnovulation = 0 });
        string shown = $"ovulações {string.Join(' ', with.Ovulations.Select(o => o.ToString("F2")))} x {string.Join(' ', steady.Ovulations.Select(o => o.ToString("F2")))}"
            + $" | nascidos {string.Join(' ', with.Births.Select(o => o.ToString("F3")))} x {string.Join(' ', steady.Births.Select(o => o.ToString("F3")))}";

        output.WriteLine(shown);
        Assert.True(with.Ovulations[1] < 0.8 * steady.Ovulations[1] && with.Ovulations[2] < 0.6 * steady.Ovulations[2], shown);
        Assert.True(with.Births[1] < 0.8 * steady.Births[1] && with.Births[2] < 0.6 * steady.Births[2], shown);
        Assert.InRange(with.Births[2] / with.Births[1], 0.02, 0.35); // aos 45–49 quase ninguém concebe (último filho aos 40–41 na mediana)
    }

    [Fact]
    public void In_the_last_years_before_menopause_periods_are_skipped_and_the_gap_doubles()
    {
        var world = HormonesTests.World(ReproductionRules.PreIndustrial);
        long year = Calendar.HoursPerYear;
        int early = 0, late = 0, women = 0;
        for (int w = 0; w < 300; w++)
        {
            var woman = HormonesTests.Person(world, Sex.Female, 30);
            double stop = ReproductionRules.Default.FemaleSterileFraction.AgeAbove(Endocrine.SterilityDraw(world, woman));
            if (stop <= 41) continue;
            women++;
            int LongGaps(double fromAge)
            {
                long tick = woman.BirthDate.TotalHours + (long)(fromAge * year), last = -1;
                int gaps = 0;
                var traits = Endocrine.TraitsOf(world, woman);
                for (long t = tick; t < tick + 2 * year; t += Calendar.HoursPerDay)
                {
                    if (!Endocrine.IsCycling(world, woman, t) || Endocrine.CycleDayAt(world, woman, traits, t) != 0
                        || !Endocrine.MenstruatesThisCycle(world, woman, t)) continue;
                    if (last >= 0 && t - last > 1.5 * traits.CycleDays * Calendar.HoursPerDay) gaps++;
                    last = t;
                }
                return gaps;
            }
            if (LongGaps(30) > 0) early++;
            if (LongGaps(stop - 2.5) > 0) late++;
        }

        Assert.True(women > 100);
        Assert.Equal(0, early);
        Assert.True(late > 0.9 * women, $"{late} de {women}");
    }

    // ---------------- gêmeos ----------------

    private sealed record Pair(Npc First, Npc Second);

    private static (List<Pair> Pairs, ReproductionRules Rules) TwinBirths(bool share, int births = 500, bool siblings = false, bool lineages = false)
    {
        var rules = ReproductionRules.Default with
        {
            FemaleMonthlyFecundability = AgeCurve.Of((0, 1.0)),
            FemaleSterileFraction = AgeCurve.Of((0, 0.0)),
            MaleFertility = AgeCurve.Of((0, 1.0)),
            MiscarriageRiskByAge = AgeCurve.Of((0, 0.0)),
            PretermBands = [],
            TwinRate = 1,
            Transitions = new() { IdenticalTwinsShareGenome = share },
        };
        var power = new PowerDescriptor("power-a", "genetica", ["npc.health:1"], "Active", [], "Guaranteed", [], [], [], []);
        var world = HormonesTests.World(rules, extraordinary: new ExtraordinaryScenarioData(true, [power],
            inheritanceRules: new PowerInheritanceRules(new PowerGenetics(MutationRate: 0))));
        if (lineages) world.UseLineages(new() { ClimateLossPm = 0 });
        var mothers = new List<Npc>();
        for (int i = 0; i < births; i++)
        {
            var both = siblings ? HormonesTests.Person(world, Sex.Female, 60) : null;
            var wife = HormonesTests.Person(world, Sex.Female, 25, mother: both);
            var husband = HormonesTests.Person(world, Sex.Male, 27, mother: both);
            foreach (var parent in new[] { wife, husband })
            {
                parent.SetGestationAtBirth(268); // nascido no mundo: o genótipo guardado vale
                parent.SetGenome(0x5); // portador nos dois primeiros loci
                parent.SetPowerGenome(1);
                if (lineages) parent.SetLineage(0x5555555555555555UL, 0); // um alelo de cada em todo locus
            }
            HormonesTests.Home(world, wife, husband);
            HormonesTests.Wed(wife, husband);
            mothers.Add(wife);
        }
        var natality = new NatalitySystem();
        for (int m = 0; m < 2; m++)
        {
            natality.Tick(world, HormonesTests.Ctx(world));
            world.CurrentDate = world.CurrentDate.AddHours(Calendar.HoursPerMonth);
        }
        foreach (var evt in world.Scheduler.Snapshot().Where(e => e.SystemName == NatalitySystem.SystemName).OrderBy(e => e.TargetTick).ToList())
        {
            world.CurrentDate = Domain.Shared.WorldDate.Epoch(Calendar).AddHours(evt.TargetTick);
            natality.HandleEvent(world, HormonesTests.Ctx(world), evt);
        }
        var pairs = world.Npcs.Where(n => n.MotherId is not null && n.GestationAtBirthDays is not null).GroupBy(n => n.MotherId!.Value)
            .Where(g => g.Count() == 2).Select(g => g.OrderBy(n => n.Id.Value).ToArray()).Select(p => new Pair(p[0], p[1])).ToList();
        return (pairs, rules);
    }

    [Fact]
    public void Identical_twins_share_sex_and_genotype_always_and_body_and_character_only_in_part()
    {
        var (pairs, rules) = TwinBirths(share: true);
        var identical = pairs.Where(p => p.First.IdenticalTwin == p.Second.Id.Value && p.Second.IdenticalTwin == p.First.Id.Value).ToList();
        var fraternal = pairs.Where(p => p.First.IdenticalTwin is null && p.Second.IdenticalTwin is null).ToList();
        Assert.Equal(pairs.Count, identical.Count + fraternal.Count);

        double share = identical.Count / (double)pairs.Count;
        Assert.InRange(share, rules.MonozygoticTwinShare - 0.07, rules.MonozygoticTwinShare + 0.07);
        Assert.All(identical, p => Assert.Equal(
            (p.First.Sex, p.First.Genome, p.First.PowerGenome, p.First.StatureGene, p.First.RateGene, p.First.Vitality),
            (p.Second.Sex, p.Second.Genome, p.Second.PowerGenome, p.Second.StatureGene, p.Second.RateGene, p.Second.Vitality)));
        Assert.Contains(fraternal, p => p.First.Sex != p.Second.Sex);
        Assert.Contains(fraternal, p => p.First.Genome != p.Second.Genome);
        Assert.Contains(fraternal, p => p.First.PowerGenome != p.Second.PowerGenome);

        output.WriteLine($"pares {pairs.Count}, idênticos {share:P1}");
        double Height(List<Pair> of) => of.Where(p => p.First.Sex == p.Second.Sex).Average(p => Math.Abs(p.First.AdultHeight - p.Second.AdultHeight));
        double Character(List<Pair> of) => of.Average(p => Math.Abs(p.First.Personality.Openness - p.Second.Personality.Openness));
        Assert.True(Height(identical) > 0 && Height(identical) < 0.8 * Height(fraternal), $"{Height(identical)} {Height(fraternal)}");
        Assert.True(Character(identical) > 0 && Character(identical) < 0.9 * Character(fraternal), $"{Character(identical)} {Character(fraternal)}");
    }

    /// <summary>#61: os genes que contam de que povo a pessoa vem também são os mesmos nos dois.</summary>
    [Fact]
    public void Identical_twins_share_the_genes_of_their_people_and_fraternal_ones_do_not()
    {
        var pairs = TwinBirths(share: true, lineages: true).Pairs;
        Assert.Contains(pairs, p => p.First.IdenticalTwin is not null);
        Assert.All(pairs, p => Assert.Equal(p.First.IdenticalTwin is not null, p.First.LineageGenome == p.Second.LineageGenome));
    }

    /// <summary>#173: filhos de parentes perdem vitalidade uma vez só. A do gêmeo idêntico é a do irmão, que já teve a perda.</summary>
    [Fact]
    public void Identical_twins_of_kin_lose_vitality_once()
    {
        var identical = TwinBirths(share: true, births: 120, siblings: true).Pairs.Where(p => p.Second.IdenticalTwin is not null).ToList();
        Assert.NotEmpty(identical);
        Assert.All(identical, p => Assert.Equal(p.First.Vitality, p.Second.Vitality));
        var strangers = TwinBirths(share: true, births: 120).Pairs.Where(p => p.Second.IdenticalTwin is not null); // controle: a perda existe
        Assert.True(identical.Average(p => p.First.Vitality) < strangers.Average(p => p.First.Vitality) - 10);
    }

    [Fact]
    public void With_the_rule_off_no_twin_is_marked_identical()
    {
        Assert.All(TwinBirths(share: false, births: 60).Pairs, p => Assert.Null(p.First.IdenticalTwin ?? p.Second.IdenticalTwin));
    }

    [Fact]
    public void The_identical_twin_survives_the_snapshot()
    {
        var world = HormonesTests.World();
        var a = HormonesTests.Person(world, Sex.Male, 5);
        var b = HormonesTests.Person(world, Sex.Male, 5);
        a.SetIdenticalTwin(b.Id);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal((b.Id.Value, (long?)null), (back.FindNpc(a.Id)!.IdenticalTwin, back.FindNpc(b.Id)!.IdenticalTwin));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
    }
}
