using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Pool;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Distortion;
using LivingWorld.Simulation.History.Towns;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.History;

/// <summary>#827: o que acontece com uma cidade vira fato, e só ela o conta.</summary>
public class TownHistoryTests
{
    private sealed class Town
    {
        public WorldState World { get; }
        public City Mother { get; }
        public City Daughter { get; }
        public IReadOnlyList<Npc> People { get; }
        public long Year => World.Calendar.HoursPerYear;

        /// <summary>A vila-mãe e uma filha com 20 moradores.</summary>
        public Town(HistoryRules? rules = null)
        {
            World = ScenarioRunner.Create(3, historyRules: rules ?? HistoryRules.Default).World;
            Mother = World.FindCity(World.Npcs[0].City) ?? Add(new City(World.Npcs[0].City, ScenarioRunner.DefaultVillageLocation, 0, null, AggregatePopulationPool.Empty));
            Daughter = Add(new City(World.NextCityId(), ScenarioRunner.DefaultVillageLocation, 0, Mother.Id, AggregatePopulationPool.Empty));
            People = World.Npcs.Take(20).ToList();
            foreach (var npc in People) npc.JoinCity(Daughter.Id);
        }

        public City Add(City city) { World.AddCity(city); return city; }
        public TickContext Ctx => new(World, World.Rng, World.Scheduler);
        public void At(long tick) => World.CurrentDate = WorldDate.FromHours(World.Calendar, tick);

        /// <summary>Passa <paramref name="hours"/> horas só com os sistemas da história.</summary>
        public void Pass(long hours) => new WorldClock([new TownHistorySystem(), new FactToReportConversionScheduler()]).Run(World, hours);

        public void Starve(int from, int count) { foreach (var npc in People.Skip(from).Take(count)) NpcDeath.Apply(World, Ctx, npc, WorldEventKind.Starvation, $"fome|{npc.City.Value}"); }
        public void Leave(int from, int count) { foreach (var npc in People.Skip(from).Take(count)) Ctx.LogEvent(WorldEventKind.Emigrated, $"{npc.Id.Value}|fora|{npc.City.Value}", "emigration"); }
        public IReadOnlyList<SocietyTale> Tales(City city) => SocietyTaleQuery.Of(World, city.Id).Value!;
        public Fact[] Facts(WorldEventKind kind) => World.Facts.Where(f => f.Kind == kind).ToArray();
        public Fact Yearly(string milestone) => Assert.Single(World.Facts, f => f.Payload.StartsWith(milestone + "|", StringComparison.Ordinal));
    }

    [Fact]
    public void A_daughter_city_tells_its_founding_and_its_famine_and_no_other_city_does()
    {
        var t = new Town();
        t.At(t.Year * 2 + 10);
        Founders.Record(t.World, t.Ctx, t.Daughter, t.Mother, t.People[0], "lugar");
        t.Pass(100);
        t.Starve(1, 4);
        t.Pass(100);
        t.Leave(5, 3);
        t.Pass(t.Year + 1);

        var tales = t.Tales(t.Daughter);
        Assert.Single(tales, x => x.Kind == nameof(WorldEventKind.SettlementFounded) && x.Milestone is null);
        Assert.Single(tales, x => x.Kind == nameof(WorldEventKind.Starvation) && x.Milestone == SocietyMilestones.Famine && x.ToldMagnitude > 0.75);
        Assert.Single(tales, x => x.Kind == nameof(WorldEventKind.Emigrated));
        Assert.Empty(t.Tales(t.Mother));

        var founding = Assert.Single(t.Facts(WorldEventKind.SettlementFounded));
        Assert.Equal(t.Daughter.Id, founding.Location);
        Assert.Equal([t.People[0].Id], founding.Participants);
        Assert.Contains(founding.Id, t.World.HistoryIndex.ByEntity(t.People[0].Id)); // entra na biografia de quem fundou
        Assert.Contains(t.People[0].Psyche!.Heard!, h => h.Fact == founding.Id.Value); // e quem fundou sabe em pessoa: pode contar numa conversa (#144)
    }

    /// <summary>#1217: a fome só vira fato na virada, quando a crônica do mês em que ela acabou já saiu. A crônica do ano a conta, mesmo num ano cheio de fatos que pesam mais.</summary>
    [Fact]
    public void The_famine_of_the_year_is_in_the_chronicle_of_the_year()
    {
        var town = new Town();
        town.Starve(0, 4);
        town.At(500);
        for (int i = 0; i < 12; i++) town.World.AddFact(new Fact(town.World.NextFactIdAndAdvance(), 400 + i, WorldEventKind.Death, [town.People[10].Id], town.Daughter.Id, 0.99, "x"));
        var chronicles = new LivingWorld.Simulation.Narrative.ChronicleGenerationSystem();
        new WorldClock([new TownHistorySystem(), new FactToReportConversionScheduler(), chronicles]).Run(town.World, town.Year - 500);

        var famine = town.Yearly("famine");
        var ofYear = Assert.Single(chronicles.About(town.World, famine.Id.Value));
        Assert.Equal((town.Daughter.Id, 0L, town.Year), (ofYear.Location, ofYear.PeriodStart, ofYear.PeriodEnd)); // nenhuma crônica de mês a conta
        Assert.Equal(5, ofYear.Document.Claims.Count);
    }

    /// <summary>O fato do ano entra no fim da lista com a data do último caso, que já passou: a morte do jogador, escrita antes dele, continua sendo achada.</summary>
    [Fact]
    public void The_player_reads_the_same_cause_of_death_after_the_year_closes()
    {
        var town = new Town(HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 });
        var body = town.People[10];
        body.Incarnate("alan");
        town.Starve(0, 4);
        town.Pass(500);
        NpcDeath.Apply(town.World, town.Ctx, body, WorldEventKind.OldAge);
        var before = BodyPeril.LossOf(town.World, "alan");
        Assert.Equal("morreu de velhice", before!.Text);

        town.Pass(town.Year);

        Assert.True(town.Yearly("famine").Tick < body.DeathDate!.Value.TotalHours);
        Assert.Equal(before, BodyPeril.LossOf(town.World, "alan"));
    }

    /// <summary>Um lado já virou o ano e o outro ainda não: a fome que os dois viveram não é diferença. Depois que os dois viram, só separa a que um deles não teve.</summary>
    [Fact]
    public void The_famine_both_lines_lived_does_not_part_them_while_one_has_not_closed_the_year()
    {
        Town Lived(int dead, long hours) { var town = new Town(); town.Starve(0, dead); town.Pass(hours); return town; }
        int OnlyIn(Town a, Town b) => new LineDigest(a.World).FactsNotIn(new LineDigest(b.World), 0).Count(f => TownHistory.SeriesOf(f) is not null);
        long year = new Town().Year;
        var (closed, open) = (Lived(4, year + 48), Lived(4, year - 48));

        Assert.Equal("4", closed.Yearly("famine").Payload.Split('|')[2]);
        Assert.Equal((0, 0), (OnlyIn(closed, open), OnlyIn(open, closed)));
        Assert.Equal((0, 0), (OnlyIn(closed, Lived(4, year + 72)), OnlyIn(Lived(4, year + 72), closed)));
        Assert.Equal((1, 0), (OnlyIn(closed, Lived(0, year + 48)), OnlyIn(Lived(0, year + 48), closed)));
    }

    /// <summary>Quem viveu na cidade lembra o ano pelos casos dele, e não por ser um fato só; a morte de cada um continua contada uma vez, e quem chegou não partiu.</summary>
    [Fact]
    public void The_memory_of_the_year_counts_who_left_and_who_died_and_not_the_facts()
    {
        var town = new Town(HistoryRules.Default with
        {
            SkeletonSignificanceThreshold = 0.4,
            Towns = new TownHistoryRules
            {
                Events = [.. TownHistoryRules.Default.Events, new TownEventRule { Milestone = "arrival", Weight = 0.6 }],
            }
        });
        town.Leave(0, 6);
        foreach (var npc in town.People.Skip(10).Take(3)) town.Ctx.LogEvent(WorldEventKind.Emigrated, $"{npc.Id.Value}|{town.Daughter.Id.Value}|{town.Mother.Id.Value}", "emigration");
        town.Starve(6, 4);
        town.Pass(town.Year + 2);
        Assert.Contains(town.World.Facts, f => TownHistory.SeriesOf(f) == "arrival");

        var rules = new PoolMemoryRules { Events = [new PoolMemoryEvent { Kind = "Emigrated", Text = "viu partir {n}" }, new PoolMemoryEvent { Kind = "Starvation", Text = "fome {n}" }] };
        var lived = CityYears.Remarkable(town.World, rules, town.Daughter.Id, null);
        Assert.Equal([("Emigrated", 6), ("Starvation", 4)], lived.Select(l => (l.Rule.Kind, l.Count)).Order());
    }

    /// <summary>Uma morte só já é a história de quem morreu, mesmo no cenário que não diz o mínimo do ano.</summary>
    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    public void One_case_is_never_the_year_of_a_town(int dead, int told)
    {
        var town = new Town(HistoryRules.Default with { Towns = new TownHistoryRules { Events = [new TownEventRule { Milestone = "famine", Weight = 0.75 }] } });
        town.Starve(0, dead);
        town.Pass(town.Year + 2);
        Assert.Equal(told, town.World.Facts.Count(f => TownHistory.SeriesOf(f) is not null));
    }

    [Fact]
    public void Without_the_weight_of_the_town_nobody_tells_any_of_it()
    {
        var t = new Town(HistoryRules.Default with { Towns = null });
        Founders.Record(t.World, t.Ctx, t.Daughter, t.Mother, t.People[0], "lugar");
        t.Starve(1, 4);
        t.Leave(5, 3);
        t.Pass(t.Year + 1);
        Assert.Empty(t.Tales(t.Daughter));
        Assert.Null(t.World.TownYear);
        Assert.DoesNotContain("TownYear", WorldSnapshot.Serialize(t.World), StringComparison.Ordinal);
        Assert.DoesNotContain("\"Towns\"", WorldSnapshot.Serialize(t.World), StringComparison.Ordinal);
    }

    [Fact]
    public void The_famine_of_a_year_is_one_fact_with_its_count_and_a_lone_death_is_not_a_famine()
    {
        var t = new Town();
        t.Pass(t.Year - 200); // perto da virada: a série de um ano não passa para o outro
        long first = t.World.CurrentDate.TotalHours;
        t.Starve(0, 2);
        t.Pass(50);
        long last = t.World.CurrentDate.TotalHours;
        t.Starve(2, 1);
        t.Pass(300);
        var fact = t.Yearly("famine");
        Assert.Equal($"famine|{t.Daughter.Id.Value}|3|{first}|{last}", fact.Payload);
        Assert.Equal((last, t.Daughter.Id), (fact.Tick, fact.Location));
        Assert.Empty(fact.Participants);

        t.Starve(3, 2);
        t.Pass(t.Year + 1);
        t.Yearly("famine"); // duas mortes no ano seguinte não são outra fome
        Assert.Null(t.World.TownYear);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(12)]
    public void A_famine_weighs_by_the_share_of_the_town_it_took(int dead)
    {
        var t = new Town();
        t.Starve(0, dead);
        t.Pass(t.Year + 1);
        Assert.Equal(0.75 + 0.25 * dead / 20, t.Yearly("famine").Significance, 9);
    }

    [Fact]
    public void An_outbreak_and_a_new_technique_are_told_once_by_the_town_that_lived_them()
    {
        var t = new Town(HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 }); // o corte dos mundos criados pelo menu
        t.Ctx.LogEvent(WorldEventKind.OutbreakStarted, $"7|{t.People[3].Id.Value}|{t.Daughter.Id.Value}", "OutbreakSystem");
        t.Ctx.LogEvent(WorldEventKind.TechnologyDiscovered, $"{t.Daughter.Id.Value}|1|roda|", "tech-discovery");
        t.Pass(24);
        Assert.Equal([t.People[3].Id], Assert.Single(t.Facts(WorldEventKind.OutbreakStarted)).Participants); // e não a pessoa de número igual ao da doença
        Assert.Single(t.Facts(WorldEventKind.TechnologyDiscovered));
        Assert.Equal([nameof(WorldEventKind.OutbreakStarted), nameof(WorldEventKind.TechnologyDiscovered)], t.Tales(t.Daughter).Select(x => x.Kind).Order());
        Assert.Empty(t.Tales(t.Mother));
    }

    [Fact]
    public void The_town_that_absorbs_another_tells_the_merger_and_the_famine_the_other_was_living()
    {
        var t = new Town();
        t.Starve(0, 4);
        t.World.MergeCityInto(t.Daughter, t.Mother);
        t.Ctx.LogEvent(WorldEventKind.CityMerged, $"{t.Daughter.Id.Value}|{t.Mother.Id.Value}", "SpatialSettlementFoundingSystem");
        t.Pass(t.Year + 1);
        Assert.Equal(t.Mother.Id, Assert.Single(t.Facts(WorldEventKind.CityMerged)).Location);
        Assert.StartsWith($"famine|{t.Daughter.Id.Value}|4|", t.Yearly("famine").Payload, StringComparison.Ordinal); // onde foi não se perde
        Assert.Equal([nameof(WorldEventKind.CityMerged), nameof(WorldEventKind.Starvation)], t.Tales(t.Mother).Select(x => x.Kind).Order());
    }

    /// <summary>Quatro mortos em vinte são fome, ainda que a cidade que absorveu a aldeia seja grande; quatro numa cidade grande não são, ainda que
    /// quem a absorveu seja pequena.</summary>
    [Theory]
    [InlineData(0, 400, true)]
    [InlineData(400, 0, false)]
    public void The_famine_of_an_absorbed_town_is_measured_by_its_own_people(int inDaughter, int inMother, bool told)
    {
        var t = new Town();
        t.Daughter.AbsorbPool(new AggregatePopulationPool(inDaughter, 0, 0), []);
        t.Mother.AbsorbPool(new AggregatePopulationPool(inMother, 0, 0), []);
        t.Starve(0, 4);
        t.World.MergeCityInto(t.Daughter, t.Mother);
        var loaded = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(t.World));
        Assert.Equal(t.World.TownYear, loaded.TownYear); // o número guardado na fusão também é salvo
        t.Pass(t.Year + 1);
        Assert.Equal(told, t.Tales(t.Mother).Any(x => x.Milestone == SocietyMilestones.Famine));
        if (told) Assert.Equal(0.75 + 0.25 * 4 / 20, t.Yearly("famine").Significance, 9);
    }

    /// <summary>O hash guardado não esconde o que a cidade passou a sofrer depois dele.</summary>
    [Fact]
    public void The_hash_follows_the_year_of_the_town()
    {
        var t = new Town();
        t.Leave(0, 1);
        string before = WorldSnapshot.CanonicalHash(t.World);
        t.Leave(1, 1);
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(t.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(t.World))), WorldSnapshot.CanonicalHash(t.World));
    }

    /// <summary>A morte no meio da hora (o jogador, o passo fino) cai depois da passada da hora: o relato não pode se perder.</summary>
    [Fact]
    public void What_happens_between_two_hours_is_told_in_the_next_one()
    {
        var t = new Town();
        t.Pass(5);
        t.World.CurrentDate = t.World.CurrentDate.AddMilliseconds(600_000);
        Founders.Record(t.World, t.Ctx, t.Daughter, t.Mother, null, "lugar");
        t.Ctx.LogEvent(WorldEventKind.Marriage, $"{t.People[1].Id.Value}|{t.People[2].Id.Value}", "UnionSystem");
        NpcDeath.Apply(t.World, t.Ctx, t.People[1], WorldEventKind.OldAge);
        NpcDeath.Apply(t.World, t.Ctx, t.People[2], WorldEventKind.OldAge); // a última testemunha do casamento
        t.Pass(2);
        Assert.Equal([nameof(WorldEventKind.Marriage), nameof(WorldEventKind.SettlementFounded)], t.Tales(t.Daughter).Select(x => x.Kind).Order());
    }

    [Fact]
    public void A_founding_that_never_reaches_the_log_is_told_too()
    {
        var t = new Town();
        TownHistory.Founded(t.World, t.Ctx, t.Daughter);
        t.Pass(2);
        Assert.Equal([nameof(WorldEventKind.SettlementFounded)], t.Tales(t.Daughter).Select(x => x.Kind));
        Assert.Empty(Assert.Single(t.Facts(WorldEventKind.SettlementFounded)).Participants);
    }

    [Fact]
    public void A_founder_who_dies_before_the_story_is_out_does_not_make_the_town_tell_it_twice()
    {
        var t = new Town();
        t.At(t.Year + 10);
        Founders.Record(t.World, t.Ctx, t.Daughter, t.Mother, t.People[0], "lugar");
        NpcDeath.Apply(t.World, t.Ctx, t.People[0], WorldEventKind.OldAge); // na mesma hora
        t.Pass(3);
        Assert.Single(t.Tales(t.Daughter), x => x.Kind == nameof(WorldEventKind.SettlementFounded));
        Assert.Single(t.World.Reports, r => r.OriginFactId == t.Facts(WorldEventKind.SettlementFounded)[0].Id);
    }

    [Fact]
    public void The_town_does_not_tell_twice_when_its_founder_dies_and_forgets_the_lightest_when_full()
    {
        var t = new Town(HistoryRules.Default with { CanonSizePerCommunity = 2 });
        Founders.Record(t.World, t.Ctx, t.Daughter, t.Mother, t.People[0], "lugar");
        t.Pass(2);
        NpcDeath.Apply(t.World, t.Ctx, t.People[0], WorldEventKind.OldAge);
        t.Pass(2);
        Assert.Single(t.Tales(t.Daughter), x => x.Kind == nameof(WorldEventKind.SettlementFounded));

        t.Ctx.LogEvent(WorldEventKind.TechnologyDiscovered, $"{t.Daughter.Id.Value}|1|roda|", "tech-discovery");
        t.Pass(2);
        t.Ctx.LogEvent(WorldEventKind.OutbreakStarted, $"7|{t.People[3].Id.Value}|{t.Daughter.Id.Value}", "OutbreakSystem");
        t.Pass(2);
        Assert.Equal(2, t.Daughter.CanonSlots.Count);
        Assert.DoesNotContain(t.Tales(t.Daughter), x => x.Kind == nameof(WorldEventKind.TechnologyDiscovered));
    }

    [Fact]
    public void A_world_saved_in_the_middle_of_a_famine_goes_on_to_the_same_fact()
    {
        var t = new Town();
        t.Starve(0, 2);
        t.Pass(24);
        string saved = WorldSnapshot.Serialize(t.World);
        var loaded = WorldSnapshot.Deserialize(saved);
        Assert.Equal(WorldSnapshot.CanonicalHash(t.World), WorldSnapshot.CanonicalHash(loaded));
        Assert.Equal(t.World.TownYear, loaded.TownYear);
        Assert.Equal(TownHistoryRules.Default.Events, loaded.HistoryRules.Towns!.Events);
        foreach (var world in new[] { t.World, loaded })
        {
            NpcDeath.Apply(world, new TickContext(world, world.Rng, world.Scheduler), world.FindNpc(t.People[2].Id)!, WorldEventKind.Starvation, $"fome|{t.Daughter.Id.Value}");
            new WorldClock([new TownHistorySystem(), new FactToReportConversionScheduler()]).Run(world, t.Year);
            Assert.Contains(world.Facts, f => f.Payload.StartsWith($"famine|{t.Daughter.Id.Value}|3|", StringComparison.Ordinal));
        }
        Assert.Equal(WorldSnapshot.CanonicalHash(t.World), WorldSnapshot.CanonicalHash(loaded));
    }

    [Fact]
    public void Every_rule_names_a_milestone_that_exists_and_wrong_data_is_refused()
    {
        string[] known = [SocietyMilestones.Founded, SocietyMilestones.Absorbed, SocietyMilestones.OutbreakStarted, SocietyMilestones.TechnologyDiscovered,
            SocietyMilestones.Famine, SocietyMilestones.Thirst, SocietyMilestones.Emigration];
        Assert.Equal(known, TownHistoryRules.Default.Events.Select(e => e.Milestone));
        Assert.Null(TownHistoryRules.Default.Problem());
        var fine = new TownEventRule { Milestone = "famine", Weight = 0.5 };
        foreach (var wrong in new[] { fine with { Milestone = " " }, fine with { Weight = 1.1 }, fine with { Weight = double.NaN }, fine with { MinPerYear = 0 } })
            Assert.StartsWith("Events[0].", new TownHistoryRules { Events = [wrong] }.Problem(), StringComparison.Ordinal);
        Assert.StartsWith("Events[1].Milestone", new TownHistoryRules { Events = [fine, fine with { Weight = 0.6 }] }.Problem(), StringComparison.Ordinal);
    }

    /// <summary>A fundação pelo sistema que roda com a população agregada: sem evento no log, a cidade nova a conta.</summary>
    [Fact]
    public void A_town_founded_by_the_aggregate_system_tells_it_and_its_mother_does_not()
    {
        var rules = CityRules.Create(enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20,
            emigrationRatePerDeficitUnit: 0.1, migrationEmploymentWeight: 1, migrationFoodWeight: 1, migrationSecurityWeight: 1, migrationFamilyTiesWeight: 1, 0.5,
            foundingResourceThreshold: 0, foundingRouteThreshold: 0, foundingDefensibilityThreshold: 0, foundingLeadershipThreshold: 0, 10, materializationIdleTicksBeforeEligible: 5).Value!;
        var world = new WorldState(ScenarioRunner.DefaultCalendar, seed: 23, ScenarioRunner.DefaultMap(23), ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules, cityRules: rules, historyRules: HistoryRules.Default);
        var mother = new City(world.NextCityId(), ScenarioRunner.DefaultVillageLocation, 0, null, new AggregatePopulationPool(50, 500, 400));
        world.AddCity(mother);
        var founding = new LivingWorld.Simulation.Cities.Founding.SettlementFoundingSystem();
        founding.Tick(world, new TickContext(world, world.Rng, world.Scheduler));
        new WorldClock([founding, new TownHistorySystem(), new FactToReportConversionScheduler()]).Run(world, 14);

        var daughter = world.Cities.Single(c => c.Id != mother.Id);
        Assert.Equal(nameof(WorldEventKind.SettlementFounded), Assert.Single(SocietyTaleQuery.Of(world, daughter.Id).Value!).Kind);
        Assert.Empty(SocietyTaleQuery.Of(world, mother.Id).Value!);
    }

    /// <summary>Três mortes são fome numa aldeia, não numa cidade grande: conta a parte da cidade, e não só o número.</summary>
    [Theory]
    [InlineData(100, true)]
    [InlineData(400, false)]
    public void The_same_deaths_are_a_famine_in_a_village_and_not_in_a_big_town(int others, bool told)
    {
        var t = new Town();
        t.Daughter.AbsorbPool(new AggregatePopulationPool(others, 0, 0), []);
        t.Starve(0, 4);
        t.Pass(t.Year + 1);
        Assert.Equal(told, t.Tales(t.Daughter).Any(x => x.Milestone == SocietyMilestones.Famine));
    }

    /// <summary>O mundo salvo antes não tem <c>Towns</c> nem <c>TownYear</c>: sem os dois, reabre com o hash de um mundo que nunca os teve.</summary>
    [Fact]
    public void Without_its_two_fields_the_saved_world_is_the_world_of_before()
    {
        string hash = WorldSnapshot.CanonicalHash(new Town(HistoryRules.Default with { Towns = null }).World);
        var t = new Town();
        t.Ctx.LogEvent(WorldEventKind.Emigrated, $"999999|fora|{t.Daughter.Id.Value}", "emigration"); // abre o ano sem mexer em ninguém
        Assert.NotNull(t.World.TownYear);
        var tree = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(t.World))!.AsObject();
        Assert.True(tree.Remove("TownYear"));
        Assert.True(tree["HistoryRules"]!.AsObject().Remove("Towns"));
        tree["NextHistoryEventId"] = new Town(HistoryRules.Default with { Towns = null }).World.NextHistoryEventId; // o evento que abriu o ano

        var old = WorldSnapshot.Deserialize(tree.ToJsonString());
        Assert.Equal((null, null, hash), (old.HistoryRules.Towns, old.TownYear, WorldSnapshot.CanonicalHash(old)));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(old, out _))));
        Assert.DoesNotContain("Town", WorldSnapshot.Serialize(old), StringComparison.Ordinal);
    }

    [Fact]
    public void The_scenario_says_what_weighs_and_wrong_data_is_refused_with_the_field()
    {
        Assert.Null(TownHistoryScenarioBlock.Read("{}").Value);
        Assert.Equal(TownHistoryRules.Default.Events, TownHistoryScenarioBlock.Read("""{"TownHistory":{}}""").Value!.Events);
        var only = Assert.Single(TownHistoryScenarioBlock.Read("""{"TownHistory":{"Events":[{"Milestone":"famine","Weight":0.6,"MinPerYear":9,"MinShare":0.1}]}}""").Value!.Events);
        Assert.Equal(new TownEventRule { Milestone = "famine", Weight = 0.6, MinPerYear = 9, MinShare = 0.1 }, only);
        foreach (var (events, field) in new[]
        {
            ("""[{"Milestone":"fome","Weight":0.6}]""", "Events[0].Milestone"), ("""[{"Milestone":"famine","Weight":2}]""", "Events[0].Weight"),
            ("""[{"Milestone":"famine","MinShare":-1}]""", "Events[0].MinShare"), ("""[{"Milestone":"famine","Peso":1}]""", "Peso"), ("null", "Events"), ("[null]", "Events[0]"),
        })
            Assert.Contains(field, TownHistoryScenarioBlock.Read("{\"TownHistory\":{\"Events\":" + events + "}}").Error!, StringComparison.Ordinal);
        string root = LivingWorld.Tests.Unit.Cities.SandboxFixtures.RepoRoot();
        string village = File.ReadAllText(Path.Combine(root, "scenarios", "default.json")); // e o mundo criado leva o que o cenário diz
        Assert.Equal(TownHistoryRules.Default.Events, ScenarioLoaderV2.LoadWorld(village).Value!.World.HistoryRules.Towns!.Events);
        var without = System.Text.Json.Nodes.JsonNode.Parse(village)!.AsObject();
        Assert.True(without.Remove("TownHistory"));
        Assert.Null(ScenarioLoaderV2.LoadWorld(without.ToJsonString()).Value!.World.HistoryRules.Towns);
        foreach (string json in new[] { "scenarios", "scenarios/periods" }.SelectMany(d => Directory.GetFiles(Path.Combine(root, d), "*.json")).Select(File.ReadAllText))
            if (json.Contains("\"CitiesEnabled\": true", StringComparison.Ordinal)) // todo cenário da casa com cidades liga
                Assert.Equal(TownHistoryRules.Default.Events, TownHistoryScenarioBlock.Read(json).Value!.Events);
    }
}
