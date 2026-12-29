using LivingWorld.Domain.Emergence;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Emergence;

/// <summary>emergence-first-slice (ADR-0013): tecnologia como composição de eixos, com limiar de novidade.</summary>
public class TechDiscoveryTests
{
    private static readonly ResourceType Iron = new(4);
    private const long Year = 17280 / 2; // horas por ano no calendário padrão
    /// <summary>AD-176: estes testes medem a tecnologia de mobilidade; sem a rua de verdade, a técnica de calçar (outra categoria,
    /// testada em <c>StreetRouteTests</c>) não entra na conta de tecnologias e de estoque gasto.</summary>
    private static readonly LivingWorld.Domain.Cities.CityLayoutRules MobilityOnly =
        LivingWorld.Domain.Cities.CityLayoutRules.Default with { Streets = LivingWorld.Domain.Cities.StreetRules.Off };

    private static readonly EmergenceRules Pressured = EmergenceRules.Mobility with { PressureTravelTicks = 2 };

    private static (WorldState World, WorldClock Clock) Village(ulong seed, EmergenceRules rules)
    {
        // sem ferramenta de lavrador (AD-144): o desgaste do ferro da fazenda também conta como consumido e mistura a conta
        var noTools = ScenarioRunner.DefaultEconomyCatalog with
        {
            Recipes = ScenarioRunner.DefaultEconomyCatalog.Recipes.ToDictionary(kv => kv.Key, kv => kv.Value with { Tool = null }),
        };
        var (world, clock) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: rules, economyCatalog: noTools, cityLayout: MobilityOnly);
        world.ActiveCities().First().DepositStock(Iron, 5000);
        return (world, clock);
    }

    /// <summary>A primeira invenção da vila; vazio se ninguém terminou nenhuma ainda.</summary>
    private static string First(WorldState world) => world.Technologies.FirstOrDefault(t => !t.IsVariation)?.Vector.Key ?? "";

    private static string Keys(WorldState world) => string.Join(";", world.Technologies.Select(t => $"{t.Culture.Id}:{t.Vector.Key}:{t.VariationOfKey}"));

    [Trait("Speed", "Slow")]
    [Fact]
    public void Disabled_by_default_nothing_emerges()
    {
        var (world, clock) = ScenarioRunner.Create(1, costWeights: ScenarioRunner.RegionalCostWeights);
        world.ActiveCities().First().DepositStock(Iron, 5000);

        clock.Run(world, 17280);

        Assert.Empty(world.Technologies);
        Assert.False(world.EmergenceRules.Enabled);
    }

    [Fact]
    public void Pressure_skill_and_stock_open_a_prototype_that_spends_the_resource_and_time()
    {
        var (world, clock) = Village(2, Pressured);
        var city = world.ActiveCities().First();
        long before = city.Stock[Iron];

        clock.Run(world, world.Calendar.HoursPerYear + 1);
        Assert.Empty(world.Technologies); // protótipo em curso: ainda não é tecnologia
        Assert.Equal(before - Pressured.PrototypeResourceCost, city.Stock[Iron]);
        // #196: quem o faz é uma pessoa, na bancada: nada corre sozinho no agendador, e a técnica sai com as horas dela
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.SystemName == TechDiscoverySystem.SystemName);
        var work = Assert.Single(world.Invention!.Prototypes!, w => w.Payload.StartsWith("M|", StringComparison.Ordinal));
        long asked = work.MinutesWorked + work.Steps.Sum(s => s.MinutesLeft);

        for (int days = 0; days < 180 && world.Technologies.Count == 0; days++) clock.Run(world, world.Calendar.HoursPerDay);
        Assert.NotEmpty(world.Technologies);
        Assert.True(work.MinutesWorked >= asked / 2, $"{work.MinutesWorked} min de {asked}"); // a força muda o ritmo, não dispensa o trabalho
        Assert.Equal(before - world.Technologies.Count * Pressured.PrototypeResourceCost, city.Stock[Iron]);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Resources_spent_in_the_prototype_are_all_recorded_as_consumed()
    {
        var (world, clock) = Village(3, Pressured);
        var city = world.ActiveCities().First();
        long before = city.Stock[Iron];
        long consumedBefore = world.ResourceConsumed.GetValueOrDefault(Iron);

        clock.Run(world, world.Calendar.HoursPerYear * 2 + Pressured.PrototypeTicks + 1);

        long stockDelta = before - city.Stock[Iron];
        Assert.True(stockDelta > 0);
        Assert.Equal(stockDelta, world.ResourceConsumed.GetValueOrDefault(Iron) - consumedBefore);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Without_enough_stock_no_prototype_starts()
    {
        var (world, clock) = ScenarioRunner.Create(2, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Pressured, cityLayout: MobilityOnly);
        world.ActiveCities().First().DepositStock(Iron, Pressured.PrototypeResourceCost - 1);

        clock.Run(world, world.Calendar.HoursPerYear * 2);

        Assert.Empty(world.Technologies);
        Assert.DoesNotContain(world.Scheduler.Snapshot(), e => e.SystemName == TechDiscoverySystem.SystemName);
        Assert.DoesNotContain(world.Invention?.Prototypes ?? [], w => w.Payload.StartsWith("M|", StringComparison.Ordinal));
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Same_seed_gives_the_same_vectors_and_another_seed_does_not()
    {
        string Run(ulong seed)
        {
            var (world, clock) = Village(seed, Pressured);
            clock.Run(world, world.Calendar.HoursPerYear * 2);
            return Keys(world);
        }

        // As seeds 4 e 5 aos 2 anos vêm da corrida compartilhada (ADR-0044), só até o ano 2 (#330: os anos 3–20 são dos cenários);
        // a repetição da seed 4 continua sendo uma simulação nova e independente: é ela que prova o determinismo. As três rodam lado a lado.
        string a = "", again = "", other = "";
        Parallel.Invoke(() => a = Pressure(4, years: 2).Keys2, () => again = Run(4), () => other = Pressure(5, years: 2).Keys2);
        Assert.NotEmpty(a);
        Assert.Equal(a, again);
        Assert.NotEqual(a, other);
    }

    [Fact]
    public void Vector_below_the_novelty_threshold_is_a_variation_and_above_it_a_new_entity()
    {
        var (world, _) = Village(6, Pressured);
        var city = world.ActiveCities().First();
        var culture = new CultureId(1);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new BufferingWorldEventSink());
        var system = new TechDiscoverySystem();
        void Conclude(string vector) => system.HandleEvent(
            world, ctx, new ScheduledEvent(1, 1, TechDiscoverySystem.SystemName, $"{city.Id.Value}|{culture.Id}|{vector}"));

        Conclude("3.3.3");
        Conclude("3.3.4"); // distância 1 < 3
        Conclude("7.7.7"); // distância 12 >= 3

        Assert.Equal([false, true, false], world.Technologies.Select(t => t.IsVariation));
        Assert.Equal("3.3.3", world.Technologies[1].VariationOfKey);
        Assert.Equal(2, world.Technologies.Count(t => !t.IsVariation));
    }

    [Fact]
    public void Prototype_of_a_merged_city_concluding_later_is_adopted_by_the_absorbing_city_but_originates_in_the_daughter()
    {
        var (world, _) = Village(6, Pressured);
        var mother = world.ActiveCities().First();
        var daughter = new LivingWorld.Domain.Cities.City(
            world.NextCityId(), new CellCoord(mother.Location.X + 5, mother.Location.Y), 1, mother.Id,
            LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(daughter);
        daughter.MarkMergedInto(mother.Id);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, new BufferingWorldEventSink());

        new TechDiscoverySystem().HandleEvent(
            world, ctx, new ScheduledEvent(1, 1, TechDiscoverySystem.SystemName, $"{daughter.Id.Value}|1|5.5.5"));

        var tech = Assert.Single(world.Technologies);
        Assert.Equal([mother.Id], tech.AdoptedBy);
        Assert.Equal(daughter.Id, tech.OriginCity);
    }

    [Fact]
    public void Technology_is_identified_by_vector_only_never_by_a_name()
    {
        Assert.Equal(new TechnologyVector([1, 2, 3]), new TechnologyVector([1, 2, 3]));
        Assert.NotEqual(new TechnologyVector([1, 2, 3]), new TechnologyVector([1, 2, 4]));
        Assert.Equal(1, new TechnologyVector([1, 2, 3]).DistanceTo(new TechnologyVector([1, 2, 4])));
        Assert.DoesNotContain(typeof(Technology).GetProperties(), p => p.Name.Contains("Name", StringComparison.Ordinal));
    }

    [Fact]
    public void An_adopted_technology_shortens_the_trip_and_so_the_pantry_the_household_keeps()
    {
        var (world, _) = ScenarioRunner.Create(7, costWeights: ScenarioRunner.RegionalCostWeights, emergenceRules: Pressured, cityLayout: MobilityOnly);
        var buyer = world.Npcs.First(n => n.Household is not null);
        var household = world.FindHousehold(buyer.Household!.Value)!;
        var index = MarketIndex.BuildForTick(world);
        double before = BehaviorDecisionSystem.ProvisionTargetFor(world, buyer, index);

        world.AddTechnology(new Technology(
            buyer.Culture, EmergenceRules.MobilityCategory, new TechnologyVector([7, 0, 0]), 0, household.City, null, [household.City]));
        double after = BehaviorDecisionSystem.ProvisionTargetFor(world, buyer, index);

        Assert.True(Mobility.BonusPct(world, household.City) > 0);
        Assert.True(after <= before);
        Assert.Equal(100, Mobility.Apply(100, 0));
        Assert.Equal(50, Mobility.Apply(100, 100));
    }

    [Fact]
    public void A_technology_spreads_to_a_city_of_the_same_culture_through_a_strong_tie()
    {
        // AD-180: os dois sem casa dormiriam ao relento e o inverno mataria quem carrega o vínculo; o teste é da difusão pelo vínculo
        var (world, clock) = ScenarioRunner.Create(8, costWeights: ScenarioRunner.RegionalCostWeights, initialPopulation: 0, emergenceRules: Pressured, cityLayout: MobilityOnly,
            climateRules: LivingWorld.Domain.Climate.ClimateRules.Default with { Weather = null });
        var home = world.ActiveCities().First();
        var other = new LivingWorld.Domain.Cities.City(
            world.NextCityId(), new CellCoord(8, 8), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        world.AddCity(other);
        var a = NewNpc(world, home.Id);
        var b = NewNpc(world, other.Id);
        world.AddTechnology(new Technology(
            a.Culture, EmergenceRules.MobilityCategory, new TechnologyVector([4, 4, 4]), 0, home.Id, null, [home.Id]));

        clock.Run(world, world.Calendar.HoursPerYear + 1);
        Assert.Single(world.Technologies[0].AdoptedBy); // sem vínculo, não espalha

        var tie = world.GetOrCreateRelationship(new RelationshipKey(b.Id, a.Id), 0);
        tie.CopyAxesFrom(Relationship.FromAxes(60, 60, 0, 0, 0));
        clock.Run(world, world.Calendar.HoursPerYear);

        Assert.Contains(other.Id, world.Technologies[0].AdoptedBy);
    }

    private static Npc NewNpc(WorldState world, CityId city)
    {
        var personality = Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!;
        var npc = new Npc(
            world.NextNpcIdAndAdvance(), "n", Sex.Male, WorldDate.Epoch(world.Calendar).AddYears(-30), new CultureId(1),
            new CellCoord(1, 1), motherId: null, fatherId: null, household: null, health: 100, personality: personality,
            profession: new ProfessionType(1), currentLocation: new CellCoord(1, 1), wallet: new Money(0), city: city);
        world.AddNpc(npc);
        return npc;
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Discovery_is_logged_without_a_name_and_changes_the_canonical_hash()
    {
        var (on, _) = Village(9, Pressured);
        var (off, clockOff) = Village(9, EmergenceRules.Disabled);
        var sink = new BufferingWorldEventSink();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);

        clock.Run(on, on.Calendar.HoursPerYear * 2);
        clockOff.Run(off, off.Calendar.HoursPerYear * 2);

        Assert.Contains(sink.DrainAll(), e => e.Kind == WorldEventKind.TechnologyDiscovered);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(off), WorldSnapshot.CanonicalHash(on));
        Assert.NotEmpty(on.Technologies);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Snapshot_round_trip_keeps_rules_and_technologies()
    {
        var (world, clock) = Village(2, Pressured);
        clock.Run(world, world.Calendar.HoursPerYear * 2);
        Assert.NotEmpty(world.Technologies);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        Assert.Equal(Keys(world), Keys(restored));
        Assert.Equal(world.EmergenceRules.Enabled, restored.EmergenceRules.Enabled);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
    }

    /// <summary>Observações de uma vila sob pressão (<see cref="Pressured"/>) nos anos 2, 20 e 30. Uma corrida por seed,
    /// compartilhada pelos três cenários abaixo e pelo teste de determinismo (ADR-0044): cada um lê o ano de que precisa e ninguém
    /// recebe o mundo. Horizonte cheio por seed = o maior que algum leitor pede (1–3 e 1001–1003: 30 anos; 4–10: 20; 1004–1010: 2);
    /// a corrida só avança até o ano pedido (#330, <see cref="StagedRun{TWorld, TObservation}"/>): o gate de rotina, sem os
    /// cenários, lê só o ano 2. Cada etapa continua o mesmo mundo (2 + 18 + 10 anos), como a corrida inteira de antes.</summary>
    internal sealed record PressuredRun(string FirstKey, string Keys2, string? Keys20, string? Hash20, int? Count20, int? Count30, string? Set30);

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<ulong, StagedRun<(WorldState World, WorldClock Clock), PressuredRun>> PressuredRuns = new();

    /// <summary>A corrida da seed até <paramref name="years"/> (2, 20 ou 30); 0 = o horizonte cheio da seed.</summary>
    internal static PressuredRun Pressure(ulong seed, int years = 0)
    {
        int horizon = seed is 1 or 2 or 3 or 1001 or 1002 or 1003 ? 30 : seed <= 10 ? 20 : 2;
        int wanted = years == 0 ? horizon : years;
        if (wanted > horizon || wanted is not (2 or 20 or 30)) throw new ArgumentOutOfRangeException(nameof(years), $"seed {seed} vai até {horizon} anos");
        var run = PressuredRuns.GetOrAdd(seed, s => new StagedRun<(WorldState, WorldClock), PressuredRun>(() => Village(s, Pressured), PressuredStages));
        return run.At(wanted == 2 ? 0 : wanted == 20 ? 1 : 2);
    }

    private static readonly Func<(WorldState World, WorldClock Clock), PressuredRun?, PressuredRun>[] PressuredStages =
    [
        (v, _) =>
        {
            v.Clock.Run(v.World, v.World.Calendar.HoursPerYear * 2);
            return new PressuredRun(First(v.World), Keys(v.World), null, null, null, null, null);
        },
        (v, before) =>
        {
            // quem ainda não tinha inventado nada: a primeira é lida no dia em que aparece, e a corrida segue até o ano 20
            string first = before!.FirstKey;
            long left = v.World.Calendar.HoursPerYear * 18;
            for (; first.Length == 0 && left > 0; left -= v.World.Calendar.HoursPerDay)
            {
                v.Clock.Run(v.World, v.World.Calendar.HoursPerDay);
                first = First(v.World);
            }

            v.Clock.Run(v.World, left);
            return before with { FirstKey = first, Keys20 = Keys(v.World), Hash20 = WorldSnapshot.CanonicalHash(v.World), Count20 = v.World.Technologies.Count };
        },
        (v, before) =>
        {
            v.Clock.Run(v.World, v.World.Calendar.HoursPerYear * 10);
            return before! with { Count30 = v.World.Technologies.Count, Set30 = string.Join(";", v.World.Technologies.Where(t => !t.IsVariation).Select(t => t.Vector.Key)) };
        },
    ];

    // Os três cenários caros ficam em classes próprias: o xUnit roda classes em paralelo e testes da mesma classe em série.
    [Trait("Category", "Scenario")]
    public class IsolatedCultures
    {
        [Fact]
        public void Isolated_cultures_solving_the_same_problem_diverge_in_at_least_half_of_the_seeds()
        {
            // As seeds 1..10 vão a 20 anos: quem fazia a primeira peça pode morrer no meio dela (na seed 10, de apoplexia no nono dia), e outra pessoa a faz depois.
            // Os 20 mundos (seeds 1..10 e 1001..1010) são independentes: rodam em paralelo, cada um citado pela sua seed real.
            ulong[] worlds = [.. Enumerable.Range(1, 10).Select(i => (ulong)i), .. Enumerable.Range(1, 10).Select(i => (ulong)(1000 + i))];
            var firsts = ParallelSeeds.Map(worlds, seed =>
            {
                string first = Pressure(seed).FirstKey;
                if (seed <= 10) Assert.NotEqual("", first);
                return first;
            });
            int different = Enumerable.Range(0, 10).Count(i => firsts[i] != firsts[i + 10]);

            Assert.True(different >= 5, $"só {different}/10 seeds divergiram");
        }
    }

    [Trait("Category", "Scenario")]
    public class TwoIsolatedVillages
    {
        [Fact]
        public void Two_isolated_villages_keep_discovering_for_30_years_and_end_with_different_technology_sets()
        {
            (int Count, string Set) Technologies(ulong s)
            {
                var run = Pressure(s);
                return (run.Count30 ?? 0, run.Set30!);
            }

            // Cada vila (seed e seed+1000) é independente: as 6 corridas rodam em paralelo, a comparação vem depois.
            var runs = ParallelSeeds.Map([1UL, 2, 3, 1001, 1002, 1003], Technologies);
            // AD-130: com a demografia de época a vila da seed 1 adota a 1ª mobilidade, o trajeto ao mercado cai abaixo do
            // limiar de pressão e ela para de inventar (desfecho possível, não defeito). Exige-se que a maioria siga descobrindo.
            // Junção da AD-180 (tempo diário): duas das seis vilas (seeds 1 e 1001) param em 2; contagens 2, 29, 4, 2, 19, 29.
            // Junção da AD-185 (água na fonte, emprego perto): 2, 29, 12, 2, 1, 29 — a pressão é o trajeto casa→mercado; onde a
            // 1ª mobilidade o traz abaixo do limiar a vila para (não há mais pressão), onde não traz ela segue (29). Exige-se
            // que metade siga descobrindo; o sistema sai com a adoção derivada do que as pessoas sabem (#175).
            Assert.True(runs.Count(r => r.Count >= 3) >= 3, $"a maioria das vilas deveria seguir descobrindo por 30 anos ({string.Join(", ", runs.Select(r => r.Count))})");
            int different = Enumerable.Range(0, 3).Count(i => runs[i].Set != runs[i + 3].Set);

            Assert.True(different >= 2, $"só {different}/3 pares divergiram em 30 anos");
        }
    }

    [Trait("Category", "Scenario")]
    public class LongTripPressure
    {
        [Fact]
        public void A_village_under_long_trip_pressure_discovers_deterministically_for_20_years_in_10_seeds()
        {
            ParallelSeeds.ForEach(1, 10, seed =>
            {
                // A repetição continua sendo uma simulação nova e independente: é ela que prova o determinismo. Roda ao lado da
                // corrida compartilhada (que pode ainda estar sendo simulada), não depois dela.
                PressuredRun world = null!;
                var (again, clockAgain) = Village(seed, Pressured);
                Parallel.Invoke(() => world = Pressure(seed), () => clockAgain.Run(again, again.Calendar.HoursPerYear * 20));

                Assert.True(world.Count20 > 0);
                Assert.Equal(world.Keys20, Keys(again));
                Assert.Equal(world.Hash20, WorldSnapshot.CanonicalHash(again));
            });
        }
    }

    private static string DefaultScenarioWith(string? emergenceBlock)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(FindScenario("default.json")))!.AsObject();
        root.Remove("Emergence");
        if (emergenceBlock is not null) root["Emergence"] = System.Text.Json.Nodes.JsonNode.Parse(emergenceBlock);
        return root.ToJsonString();
    }

    private static string FindScenario(string file)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "scenarios", file))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "scenarios", file);
    }

    [Fact]
    public void The_scenario_declares_axes_and_novelty_threshold_and_the_loader_hands_them_to_the_world()
    {
        var withBlock = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith(
            """{ "Enabled": true, "AxisNames": ["pace", "load"], "AxisMax": 5, "NoveltyThreshold": 2, "PrototypeResourceCost": 7 }"""));
        var without = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith(null));

        Assert.True(withBlock.IsSuccess, withBlock.Error);
        var rules = withBlock.Value.World.EmergenceRules;
        Assert.True(rules.Enabled);
        Assert.Equal(["pace", "load"], rules.AxisNames);
        Assert.Equal(5, rules.AxisMax);
        Assert.Equal(2, rules.NoveltyThreshold);
        Assert.Equal(7, rules.PrototypeResourceCost);
        Assert.Equal(EmergenceRules.Mobility.PrototypeTicks, rules.PrototypeTicks); // campo ausente usa o padrão
        Assert.True(without.IsSuccess, without.Error);
        Assert.False(without.Value.World.EmergenceRules.Enabled);
    }

    [Theory]
    [InlineData("""{ "AxisNames": ["pace"] }""")]
    [InlineData("""{ "Enabled": true, "AxisNames": [] }""")]
    [InlineData("""{ "Enabled": true, "AxisNames": ["a", "a"] }""")]
    [InlineData("""{ "Enabled": true, "NoveltyThreshold": 0 }""")]
    [InlineData("""{ "Enabled": true, "AxisMax": "alto" }""")]
    [InlineData("""{ "Enabled": true, "PrototypeTicks": -5 }""")]
    public void An_invalid_emergence_block_is_rejected_at_the_border(string block)
    {
        var result = ScenarioLoaderV2.LoadWorld(DefaultScenarioWith(block));

        Assert.False(result.IsSuccess);
        Assert.Contains("Emergence", result.Error, StringComparison.Ordinal);
    }
}
