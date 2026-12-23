using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Pool;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities.Pool;

/// <summary>#212: quem sai do agregado traz a casa e o passado; a conta da cidade não muda.</summary>
public class PoolLifeTests
{
    private const int PoolSize = 200;

    private static CityRules Rules(long idle) => CityRules.Create(
        enabled: true, foodShortageThreshold: 20, housingShortageThreshold: 20, securityShortageThreshold: 20,
        emigrationRatePerDeficitUnit: 0.1, migrationEmploymentWeight: 1, migrationFoodWeight: 1,
        migrationSecurityWeight: 1, migrationFamilyTiesWeight: 1, foundingConcentrationThreshold: 0.5,
        foundingResourceThreshold: 0.5, foundingRouteThreshold: 0.5, foundingDefensibilityThreshold: 0.5,
        foundingLeadershipThreshold: 0.5, organizationTicks: 10, materializationIdleTicksBeforeEligible: idle).Value!;

    private static (WorldState World, City City) World(ulong seed, PoolLifeRules? rules, long startYears = 0, long idle = 5, CityId? from = null, long foundedAt = 0)
    {
        var world = new WorldState(
            ScenarioRunner.DefaultCalendar, seed, ScenarioRunner.DefaultMap(seed),
            ScenarioRunner.DefaultPopulationCatalog, ScenarioRunner.DefaultPopulationRules,
            ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules, cityRules: Rules(idle),
            historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 }, // o do carregador de cenários
            animalSpeciesRules: ScenarioRunner.DefaultAnimalSpeciesRules, diseaseRules: LivingWorld.Domain.Health.DiseasePresets.PreIndustrial);
        PopulationSeeder.SeedInitial(world, 20, ScenarioRunner.DefaultCulture, ScenarioRunner.DefaultVillageLocation);
        var ids = world.ReserveNpcIdBlock(PoolSize);
        var city = new City(world.NextCityId(), ScenarioRunner.DefaultVillageLocation, foundedAt, from, new AggregatePopulationPool(PoolSize, PoolSize * 70, PoolSize * 80), poolNpcIds: ids);
        world.AddCity(city);
        Advance(world, startYears * world.Calendar.HoursPerYear);
        world.UsePoolLife(rules);
        return (world, city);
    }

    private static void Advance(WorldState world, long hours) => world.CurrentDate = world.CurrentDate.AddHours(hours);

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static long People(WorldState world, City city) => city.AggregatePool.Count + world.Npcs.Count(n => n.IsAlive);

    [Fact]
    public void Everyone_who_leaves_the_pool_brings_the_whole_house_and_the_town_counts_the_same_people_money_and_health()
    {
        int families = 0, couples = 0, singles = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (world, city) = World(seed, new PoolLifeRules { Families = new PoolFamilyRules() });
            long people = People(world, city);
            long money = city.AggregatePool.WealthSum + world.Npcs.Sum(n => n.Wallet.Amount);
            long health = city.AggregatePool.HealthSum;
            while (city.PoolNpcIds.Count > 0)
            {
                var before = world.Npcs.Select(n => n.Id).ToHashSet();
                int pool = city.PoolNpcIds.Count;
                var npc = MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, city.PoolNpcIds[0]).Value!;
                var came = world.Npcs.Where(n => !before.Contains(n.Id)).ToList();
                Assert.Equal(pool - came.Count, city.PoolNpcIds.Count);
                Assert.Equal(city.PoolNpcIds.Count, city.AggregatePool.Count);
                Assert.Equal(people, People(world, city));
                Assert.Equal(money, city.AggregatePool.WealthSum + world.Npcs.Sum(n => n.Wallet.Amount));

                var home = world.FindHousehold(npc.Household!.Value)!;
                Assert.Equal(came.Select(n => n.Id.Value).Order(), home.Members.Select(m => m.Value).Order());
                Assert.All(came, n => Assert.Equal(home.Id, n.Household));
                if (came.Count == 1) { singles++; continue; }
                families++;
                CheckKin(world, came, ref couples);
            }
            Assert.Equal(health, world.Npcs.Where(n => n.MaterializedAtTick is not null).Sum(n => n.Health));
        }
        Assert.True(families > 100 && couples > 100 && singles > 20, $"famílias={families} casais={couples} sós={singles}");
    }

    private static void CheckKin(WorldState world, List<Npc> came, ref int couples)
    {
        double Age(Npc n) => (world.CurrentDate.TotalHours - n.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear;
        var head = came[0];
        if (head.Spouse is { } spouse)
        {
            couples++;
            Assert.Equal(came[1].Id, spouse);
            Assert.Equal(head.Id, came[1].Spouse);
            Assert.NotEqual(head.Sex, came[1].Sex);
            Assert.True(Age(came[1]) >= 18);
        }
        var parents = head.Spouse is null ? new[] { head } : [head, came[1]];
        var children = came.Skip(parents.Length).ToList();
        foreach (var child in children)
        {
            Assert.Equal(parents.FirstOrDefault(p => p.Sex == Sex.Female)?.Id, child.MotherId);
            Assert.Equal(parents.FirstOrDefault(p => p.Sex == Sex.Male)?.Id, child.FatherId);
            Assert.Null(child.Spouse);
            if (parents.FirstOrDefault(p => p.Sex == Sex.Female) is { } mother) Assert.InRange(Age(mother) - Age(child), 15.99, 46);
            Assert.Contains(parents, p => p.Name.EndsWith(child.Name.Split(' ')[^1], StringComparison.Ordinal)); // nome de família de um dos pais
        }
        var births = children.Select(c => c.BirthDate.TotalHours).Order().ToList();
        for (int i = 1; i < births.Count; i++) Assert.True(births[i] - births[i - 1] > 0.75 * world.Calendar.HoursPerYear, "irmãos perto demais");
    }

    [Fact]
    public void Without_the_rule_one_person_leaves_alone_as_before_and_the_hash_does_not_move()
    {
        var (off, city) = World(3, null);
        var (empty, _) = World(3, new PoolLifeRules());
        Assert.Null(empty.PoolLife);
        Assert.Equal(WorldSnapshot.CanonicalHash(off), WorldSnapshot.CanonicalHash(empty));
        Assert.DoesNotContain("\"PoolLife\"", WorldSnapshot.Serialize(off), StringComparison.Ordinal);
        int before = off.Npcs.Count;
        var npc = MaterializationSystem.MaterializeOne(off, Ctx(off), city.Id).Value!;
        Assert.Equal(before + 1, off.Npcs.Count);
        Assert.Null(npc.Household);
        Assert.Null(npc.Spouse);
    }

    [Fact]
    public void The_same_seed_brings_the_same_family_whoever_of_it_is_asked_for_first_and_the_snapshot_keeps_it()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (a, cityA) = World(seed, PoolLifeRules.Default);
            var id = cityA.PoolNpcIds.First(i => new PoolHouseholds(a, new PoolFamilyRules(), cityA).Of(i) is { Children: > 0 });
            var members = new PoolHouseholds(a, new PoolFamilyRules(), cityA).Of(id)!.Members;
            string Row(Npc n) => $"{n.Id.Value}|{n.Name}|{n.Sex}|{n.BirthDate.TotalHours}|{n.MotherId}|{n.FatherId}|{n.Spouse}|{n.Profession.Id}|{n.Wallet.Amount}";
            string Family(NpcId ask)
            {
                var (w, c) = World(seed, PoolLifeRules.Default);
                MaterializationSystem.MaterializeOne(w, Ctx(w), c.Id, ask);
                return string.Join('\n', members.Select(m => Row(w.FindNpc(m)!)));
            }
            Assert.Equal(Family(members[0]), Family(members[^1]));

            var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
            MaterializationSystem.MaterializeOne(a, Ctx(a), cityA.Id, id);
            MaterializationSystem.MaterializeOne(restored, Ctx(restored), cityA.Id, id);
            Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(restored));
        }
    }

    [Fact]
    public void An_idle_house_goes_back_whole_and_nobody_is_left_with_a_missing_relative()
    {
        int back = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (world, city) = World(seed, new PoolLifeRules { Families = new PoolFamilyRules() });
            long people = People(world, city);
            for (int i = 0; i < 25; i++) MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id);
            var came = world.Npcs.Where(n => n.MaterializedAtTick is not null).Select(n => n.Id).ToList();
            Advance(world, 6);
            new MaterializationSystem().Tick(world, Ctx(world));
            back += came.Count(i => world.FindNpc(i) is null);
            Assert.Equal(people, People(world, city));
            Assert.Equal(city.PoolNpcIds.Count, city.AggregatePool.Count);
            foreach (var npc in world.Npcs)
                foreach (var kin in new[] { npc.MotherId, npc.FatherId, npc.Spouse })
                    if (kin is { } id) Assert.NotNull(world.FindNpc(id));
            foreach (var home in world.Households) Assert.All(home.Members, m => Assert.NotNull(world.FindNpc(m)));
        }
        Assert.True(back > 50, $"voltaram {back}");
    }

    [Fact]
    public void A_house_with_a_player_an_apprentice_or_a_child_growing_up_stays()
    {
        var (world, city) = World(5, new PoolLifeRules { Families = new PoolFamilyRules() });
        var homes = new PoolHouseholds(world, new PoolFamilyRules(), city);
        var id = city.PoolNpcIds.First(i => homes.Of(i) is { Children: 0, Role: PoolRole.Spouse });
        var npc = MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, id).Value!;
        var spouse = world.FindNpc(npc.Spouse!.Value)!;
        Assert.True(spouse.Incarnate("jogador").IsSuccess);
        Assert.False(MaterializationSystem.Dematerialize(world, npc.Id).IsSuccess);
        spouse.ReleaseController();
        Assert.True(MaterializationSystem.Dematerialize(world, npc.Id).IsSuccess);
        Assert.Null(world.FindNpc(spouse.Id));
    }

    [Fact]
    public void The_candidate_the_player_picks_is_the_one_who_comes_and_children_are_not_offered_alone()
    {
        var (world, city) = World(8, PoolLifeRules.Default);
        var filter = CharacterFilter.None;
        var sample = CharacterCreation.Candidates(world, city.Id, 1, filter, 12).Value!;
        Assert.All(sample.Candidates, c => Assert.True(c.AgeYears >= 18));
        foreach (var c in sample.Candidates.Take(6))
        {
            if (world.FindNpc(new NpcId(c.NpcId)) is not null) continue;
            var npc = MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, new NpcId(c.NpcId)).Value!;
            Assert.Equal((c.Name, c.Sex, c.AgeYears, c.Wealth), (npc.Name, npc.Sex, npc.AgeYears(world.CurrentDate), npc.Wallet.Amount));
            break; // o agregado mudou: a amostra seguinte seria outra
        }
    }

    /// <summary>Na data dada, <paramref name="count"/> moradores da cidade morrem de <paramref name="kind"/> pelo caminho do motor (ou, vindo do céu,
    /// o fato é escrito direto).</summary>
    private static void Happened(WorldState world, City city, WorldEventKind kind, int count, double year, bool everywhere = false)
    {
        var now = world.CurrentDate;
        for (int i = 0; i < count; i++)
        {
            world.CurrentDate = WorldDate.Epoch(world.Calendar).AddHours((long)(year * world.Calendar.HoursPerYear) + i);
            if (everywhere) world.AddFact(new Fact(new FactId(world.Facts.Count + 1), world.CurrentDate.TotalHours, kind, [], null, 0.8, ""));
            else LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), Resident(world, city), kind);
        }
        world.CurrentDate = now;
    }

    private static Npc Resident(WorldState world, City city)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", Sex.Male, WorldDate.Epoch(world.Calendar).AddYears(-25), new CultureId(1), city.Location, null, null,
            household: null, health: 100, personality: world.Npcs[0].Personality, profession: new ProfessionType(1), currentLocation: city.Location);
        npc.JoinCity(city.Id);
        world.AddNpc(npc);
        return npc;
    }

    private static List<string> Remembered(WorldState world, City city)
    {
        while (city.PoolNpcIds.Count > 150) MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id);
        return world.CanonicalMemories.Concat(world.VolatileMemories).Select(m => m.Content).ToList();
    }

    /// <summary>O surto registra a morte e a pessoa também: dois mortos são quatro fatos, e quatro fatos não são a peste do ano.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public void A_death_by_disease_counts_one_person_through_the_real_outbreak(int dead, bool remembered)
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (world, city) = World(seed, PoolLifeRules.Default, startYears: 9);
            long now = world.CurrentDate.TotalHours;
            for (int i = 0; i < dead; i++)
            {
                var npc = Resident(world, city);
                world.AddInfection(new LivingWorld.Domain.Health.Infection(npc.Id, 1, now + 240) { InfectedTick = now, OnsetTick = now, Symptomatic = true, DeathTick = now + 1 });
                new LivingWorld.Simulation.Health.OutbreakSystem().HandleEvent(world, At(world, now + 1),
                    new ScheduledEvent(i + 1, now + 1, "OutbreakSystem", $"{LivingWorld.Simulation.Health.OutbreakSystem.DeathPayloadPrefix}{npc.Id.Value}|1"));
                Assert.False(npc.IsAlive);
            }
            Assert.Equal(2 * dead, world.Facts.Count(f => f.Kind == WorldEventKind.Disease));
            var texts = Remembered(world, city);
            Assert.Equal(remembered, texts.Any(t => t.Contains($"que matou {dead}", StringComparison.Ordinal)));
            Assert.DoesNotContain(texts, t => t.Contains($"que matou {2 * dead}", StringComparison.Ordinal));
        }
    }

    private static TickContext At(WorldState world, long tick)
    {
        world.CurrentDate = WorldDate.Epoch(world.Calendar).AddHours(tick);
        return Ctx(world);
    }

    /// <summary>Um mundo salvo antes da #898 guarda o bicho morto de fome com o número lido como o de uma pessoa: sem pessoa de mesmo número o
    /// fato fica sem lugar; com ela, ganha a cidade dela. Nenhum dos dois é a fome da cidade, nem depois de a pessoa morrer ou ir para o arquivo.</summary>
    [Theory]
    [InlineData(9_000, false, false)]
    [InlineData(1, false, false)]
    [InlineData(1, true, false)]
    [InlineData(1, true, true)]
    public void Starved_animals_of_an_old_save_are_not_the_famine_of_the_town(long firstId, bool peopleDieLater, bool archived)
    {
        var (world, city) = World(3, PoolLifeRules.Default, startYears: 9);
        foreach (var npc in world.Npcs) npc.JoinCity(city.Id);
        for (long id = firstId; id < firstId + 5; id++) // o fato como a versão anterior o gravava (#898); o caminho de hoje está no teste abaixo
            world.AddFact(new Fact(world.NextFactIdAndAdvance(), world.CurrentDate.TotalHours, WorldEventKind.Starvation, [new NpcId(id)],
                firstId == 1 ? city.Id : null, 0.75 * 0.65 * (firstId == 1 ? 1.0 : 0.85), id.ToString()));
        Advance(world, 24);
        if (peopleDieLater)
            foreach (var npc in world.Npcs.Where(n => n.Id.Value is >= 1 and <= 5).ToList())
            {
                LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world), npc, WorldEventKind.OldAge);
                if (archived) world.RemoveNpc(npc.Id);
            }
        Assert.DoesNotContain(Remembered(world, city), t => t.Contains("fome", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(9_000)]
    [InlineData(1)]
    public void Starved_animals_are_not_the_famine_of_the_town(long firstId)
    {
        var (world, city) = World(3, PoolLifeRules.Default, startYears: 9);
        foreach (var npc in world.Npcs) npc.JoinCity(city.Id);
        for (long id = firstId; id < firstId + 5; id++)
            world.AddAnimal(new LivingWorld.Domain.Fauna.Animal(new LivingWorld.Domain.Fauna.AnimalId(id), "rabbit", city.Location, true, null,
                LazyNeed.Initial(0, world.CurrentDate.TotalHours, 0.35)));
        LivingWorld.Simulation.Ecology.FaunaLifecycleSystem.ApplyHunger(world, Ctx(world));
        Assert.Equal(5, world.Fauna.Count(a => !a.IsAlive));
        Assert.DoesNotContain(world.Facts, f => f.Kind == WorldEventKind.Starvation); // #898: nem entram no registro
        Advance(world, 24);
        Assert.DoesNotContain(Remembered(world, city), t => t.Contains("fome", StringComparison.Ordinal));
    }

    /// <summary>Quem morreu na fome e já foi para o arquivo frio continua contando: o arquivo não vai no snapshot.</summary>
    [Fact]
    public void The_famine_is_remembered_after_its_dead_are_archived()
    {
        var (world, city) = World(3, PoolLifeRules.Default, startYears: 9);
        Happened(world, city, WorldEventKind.Starvation, 4, 8.5);
        foreach (var npc in world.Npcs.Where(n => !n.IsAlive).ToList()) world.RemoveNpc(npc.Id);
        Assert.Contains(Remembered(world, city), t => t.Contains("que matou 4", StringComparison.Ordinal));
    }

    [Fact]
    public void Who_was_old_enough_in_the_famine_and_the_war_arrives_remembering_and_who_was_not_does_not()
    {
        int remembered = 0, tooYoung = 0;
        for (ulong seed = 1; seed <= 10; seed++)
        {
            var (world, city) = World(seed, PoolLifeRules.Default, startYears: 12);
            Happened(world, city, WorldEventKind.Starvation, 5, 4.1);
            Happened(world, city, WorldEventKind.Homicide, 6, 5.1);
            Happened(world, city, WorldEventKind.Starvation, 1, 8.1); // uma morte só não é a fome da cidade
            while (city.PoolNpcIds.Count > 150) MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id);
            foreach (var npc in world.Npcs.Where(n => n.MaterializedAtTick is not null))
            {
                double ageThen = 4.1 - (npc.BirthDate.TotalHours / (double)world.Calendar.HoursPerYear);
                var mine = world.CanonicalMemories.Where(m => m.OwnerId == npc.Id).ToList();
                if (ageThen >= 7)
                {
                    remembered++;
                    Assert.Equal(2, mine.Count);
                    Assert.Contains("fome do ano 4", mine[0].Content, StringComparison.Ordinal);
                    Assert.Contains(npc.Psyche!.Memories, m => m.Kind == LifeEventKind.Famine);
                    Assert.Contains(npc.Psyche!.Memories, m => m.Kind == LifeEventKind.Violence);
                }
                else if (ageThen < 5.9)
                {
                    tooYoung++;
                    Assert.Empty(mine);
                    Assert.DoesNotContain(npc.Psyche?.Memories ?? [], m => m.Kind == LifeEventKind.Famine);
                }
            }
        }
        Assert.True(remembered > 100 && tooYoung > 20, $"lembram={remembered} novos={tooYoung}");
    }

    [Fact]
    public void The_famine_somebody_lived_through_makes_them_keep_more_food()
    {
        double Hoard(bool famine)
        {
            double sum = 0;
            for (ulong seed = 1; seed <= 10; seed++)
            {
                var (world, city) = World(seed, PoolLifeRules.Default, startYears: 6);
                if (famine) Happened(world, city, WorldEventKind.Starvation, 5, 5.5);
                var npc = MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id).Value!;
                foreach (var n in world.Npcs.Where(n => n.MaterializedAtTick is not null))
                    sum += LivingWorld.Simulation.Cognition.PsycheMechanic.HoardFactor(world, n, world.CurrentDate.TotalHours);
            }
            return sum;
        }
        Assert.True(Hoard(true) > Hoard(false) * 1.01);
    }

    [Fact]
    public void Who_is_older_than_the_town_remembers_what_the_mother_town_lived_before_it()
    {
        var (world, mother) = World(4, PoolLifeRules.Default, startYears: 10);
        long founded = 5L * world.Calendar.HoursPerYear;
        var ids = world.ReserveNpcIdBlock(60);
        var town = new City(world.NextCityId(), new LivingWorld.Domain.Geography.CellCoord(3, 3), founded, mother.Id, new AggregatePopulationPool(60, 600, 4_800), poolNpcIds: ids);
        world.AddCity(town);
        Happened(world, mother, WorldEventKind.Disease, 4, 3.0);
        Happened(world, mother, WorldEventKind.Starvation, 4, 7.0); // já moravam na cidade nova
        Happened(world, mother, WorldEventKind.AsteroidImpact, 1, 8.0, everywhere: true); // o céu é de todos
        while (town.PoolNpcIds.Count > 0) MaterializationSystem.MaterializeOne(world, Ctx(world), town.Id);
        var texts = world.CanonicalMemories.Select(m => m.Content).ToList();
        Assert.NotEmpty(texts);
        Assert.Contains(texts, t => t.Contains($"a doença do ano 3 em {mother.Name}", StringComparison.Ordinal));
        Assert.Contains(texts, t => t.Contains($"atingiu {town.Name} no ano 8", StringComparison.Ordinal));
        Assert.DoesNotContain(texts, t => t.Contains("fome", StringComparison.Ordinal));
    }

    [Fact]
    public void Going_back_and_coming_again_does_not_double_the_memories()
    {
        var (world, city) = World(6, PoolLifeRules.Default, startYears: 8);
        Happened(world, city, WorldEventKind.Starvation, 5, 7.5);
        var homes = new PoolHouseholds(world, new PoolFamilyRules(), city);
        var id = city.PoolNpcIds.First(i => homes.Of(i) is null);
        MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, id);
        int once = world.CanonicalMemories.Count(m => m.OwnerId == id);
        Assert.Equal(1, once);
        Assert.True(MaterializationSystem.Dematerialize(world, id).IsSuccess);
        MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, id);
        Assert.Equal(once, world.CanonicalMemories.Count(m => m.OwnerId == id));
    }

    [Theory]
    [InlineData("""{"PoolLife":{"Families":{"CoupleShare":2}}}""", "PoolLife.Families.CoupleShare")]
    [InlineData("""{"PoolLife":{"Families":{"SizeWeights":[]}}}""", "PoolLife.Families.SizeWeights")]
    [InlineData("""{"PoolLife":{"Memories":{"Events":[{"Kind":"Nada","Text":"x"}]}}}""", "PoolLife.Memories.Events[0].Kind")]
    [InlineData("""{"PoolLife":{"Memories":{"Events":[{"Kind":"Starvation","Text":"x","Feeling":"Nada"}]}}}""", "PoolLife.Memories.Events[0].Feeling")]
    [InlineData("""{"PoolLife":{"Familia":{}}}""", "PoolLife")]
    public void A_wrong_block_is_refused_naming_the_field(string json, string field) =>
        Assert.Contains(field, PoolLifeScenarioBlock.Read(json).Error!, StringComparison.Ordinal);

    [Fact]
    public void The_block_is_optional_and_an_empty_part_means_its_defaults()
    {
        Assert.Null(PoolLifeScenarioBlock.Read("{}").Value);
        var rules = PoolLifeScenarioBlock.Read("""{"PoolLife":{"Families":{}}}""").Value!;
        Assert.Equal(0.85, rules.Families!.CoupleShare);
        Assert.Null(rules.Memories);
    }

    [Fact]
    public void Every_default_event_is_one_the_history_can_record_and_the_loader_refuses_one_it_never_keeps()
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!.AsObject();
        Assert.True(ScenarioLoaderV2.LoadWorld(json.ToJsonString()).IsSuccess);
        json["PoolLife"] = System.Text.Json.Nodes.JsonNode.Parse("""{"Memories":{"Events":[{"Kind":"CourtshipRejected","Text":"x"}]}}""");
        Assert.Contains("PoolLife.Memories.Events[0].Kind", ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Error!, StringComparison.Ordinal);
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Families_out_of_the_pool_find_a_home_live_on_and_the_town_loses_nobody_but_the_dead()
    {
        int came = 0, alive = 0, housed = 0, families = 0;
        for (int seed = 1; seed <= 10; seed++)
        {
            var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!.AsObject();
            json["Seed"] = seed;
            json["MaterializationIdleTicksBeforeEligible"] = 100_000; // ninguém volta durante a medida
            json["Cities"]![0]!["AggregatePool"] = System.Text.Json.Nodes.JsonNode.Parse("""{ "Count": 40, "WealthSum": 4000, "HealthSum": 3600 }""");
            var (world, clock) = ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Value;
            clock.Run(world, 48);
            var city = world.Cities[0];
            int reserved = city.PoolNpcIds.Count; // a emigração do agregado já levou alguns
            for (int i = 0; i < 4 && city.PoolNpcIds.Count > 0; i++) MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id);
            var people = world.Npcs.Where(n => n.MaterializedAtTick is not null).ToList();
            Assert.Equal(reserved, city.PoolNpcIds.Count + people.Count);
            var homes = people.Select(n => n.Household!.Value).Distinct().ToList();
            clock.Run(world, 90 * world.Calendar.HoursPerDay);
            came += people.Count;
            alive += people.Count(n => n.IsAlive);
            families += homes.Count;
            housed += homes.Count(h => world.FindHousehold(h) is { Dwelling: not null });
            Assert.Equal(city.PoolNpcIds.Count, city.AggregatePool.Count);
        }
        Assert.True(alive >= came * 0.9, $"vivos {alive} de {came}");
        Assert.True(housed >= families * 0.8, $"com casa {housed} de {families}");
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>#212: o mundo gravado antes da regra (sem o campo no JSON) abre sem ela e com o hash de quando foi gravado.</summary>
    [Fact]
    public void A_world_saved_before_the_rule_reopens_without_it_and_keeps_its_hash()
    {
        var (world, _) = LivingWorld.Tests.Shared.Cities.MenuWorlds.Load("vila-pequena", 7);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        Assert.True(saved.Remove("PoolLife"), "o mundo de hoje grava a regra");
        world.UsePoolLife(null);

        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());

        Assert.Null(reopened.PoolLife);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.False(System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject().ContainsKey("PoolLife"));
    }

    /// <summary>#525: quem volta ao agregado e retorna com o mesmo id tem vínculos novos: a resposta guardada da vida anterior ("tem vínculo forte?") não vale para ele, nem quando os vínculos
    /// novos mudaram tantas vezes quanto os de antes.</summary>
    [Fact]
    public void Who_comes_back_from_the_pool_with_the_same_id_is_asked_about_the_new_bonds()
    {
        const int strong = 95;
        var (world, city) = World(3, new PoolLifeRules { Families = new PoolFamilyRules() });
        var friend = world.Npcs[0].Id;
        var id = city.PoolNpcIds[0];

        var npc = MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, id).Value!;
        var before = world.GetOrCreateRelationship(new(id, friend), 0);
        for (int i = 0; i < 20; i++) before.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Trust, 10);
        Assert.True(Remembered());
        Assert.True(Counted());
        long version = world.RelationshipAxesVersionOf(id);
        int bonds = world.RelationshipTargetsOf(id).Count;

        Assert.True(PoolFamilies.Return(world, npc).IsSuccess);
        Assert.Null(world.FindNpc(id));
        MaterializationSystem.MaterializeOne(world, Ctx(world), city.Id, id);
        var after = world.GetOrCreateRelationship(new(id, friend), 0);
        after.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Trust, 1);
        while (world.RelationshipAxesVersionOf(id) < version) after.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Respect, 0.001);

        Assert.Equal(bonds, world.RelationshipTargetsOf(id).Count);
        Assert.False(Counted());
        Assert.Equal(Counted(), Remembered());

        bool Remembered() => new LivingWorld.Simulation.Behavior.Decision.LazyRelationshipFacts(world, id).AnyBondAtLeast(strong);
        bool Counted() => world.RelationshipsFrom(id)!.Any(r => (int)Math.Round(r.Trust) >= strong || (int)Math.Round(r.Affection) >= strong);
    }
}
