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
using LivingWorld.Tests.Unit.Population.Body;
using Xunit.Abstractions;
using LivingWorld.Tests.Shared.Snapshot;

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

    private static WorldState World(ChemistryRules? chemistry, ulong seed = 7, DiseaseRules? diseases = null, ReproductionRules? reproduction = null)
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
        world.UseInvention(ScenarioRunner.DefaultInventionRules with { Chemistry = chemistry });
        return world;
    }

    private static Npc Person(WorldState world, Sex sex = Sex.Female, double age = 30, Npc? mother = null, Npc? father = null) =>
        HormonesTests.Person(world, sex, age, mother: mother, father: father);

    private static Preparation Give(WorldState world, int target, Ingredient[] mix, params Npc[] knowers)
    {
        var ledger = world.Invention!.Chemistry ??= new ChemistryLedger();
        var made = Preparation.Create(target, mix, knowers[0].Id.Value, 0, 0);
        ledger.Add(made);
        foreach (var npc in knowers) ledger.Learn(new KnownDesign(npc.Id.Value, made.Id, 1000, DesignOrigin.Invented, 0));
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

    /// <summary>Provar custa: com o olho de quem não é do ofício, a maior parte das misturas provadas não serve ou faz mal.</summary>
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
            worked += world.Invention!.Chemistry!.Known.Count(k => k.Origin == DesignOrigin.Invented);
            useless += tally.NoEffect;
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
        ChemistryInvention.Complete(world, HormonesTests.Ctx(world, sink), tester, 3, [new Ingredient(8, 3)], 0);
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
        clock.Run(world, 24 * 120);
        Assert.NotNull(world.Invention!.Chemistry);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(world.Invention.Chemistry.Minds, back.Invention!.Chemistry!.Minds);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));

        var (twin, twinClock) = New();
        twinClock.Run(twin, 24 * 120);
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
        Assert.StartsWith("Invention.Chemistry.AcceptancePm", Load("""{"AcceptancePm": 2000}""").Error);
        Assert.Contains("Acceptance", Load("""{"Acceptance": 1}""").Error);
        Assert.StartsWith("Invention.Chemistry.Substances[0].PotencyPm",
            Load("""{"Substances": [{"Id": 1, "Name": "a", "GatherMinutes": 1, "ToxicityPm": 0, "PotencyPm": [1]}]}""").Error);
        Assert.StartsWith("Invention.Chemistry.Targets[0].Id",
            Load("""{"Targets": [{"Id": 99, "WeightsPm": [0, 0, 0, 0, 0], "MaxEfficacyPm": 100}]}""").Error);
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

        Assert.Equal(OldSaves.VillageHash, WorldSnapshot.CanonicalHash(world));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 5);
        Assert.Null(world.InventionRules!.Chemistry);
        Assert.Null(world.Invention!.Chemistry);
    }
}
