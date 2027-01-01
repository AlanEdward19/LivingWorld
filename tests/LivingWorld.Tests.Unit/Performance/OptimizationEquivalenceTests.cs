using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Founding;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Snapshot;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>Provas de que as estruturas de aceleração (índices, memos, caches) são só isso: cada uma
/// é comparada com a definição direta que ela substitui, e o conjunto é preso a hashes do mundo.
/// Os hashes foram gravados no código anterior às otimizações (equivalência provada) e regravados
/// quando o comportamento mudou de propósito (mortalidade condicional, Midshift, custo de célula
/// 0.05, urgência de sobrevivência, abastecimento, rotina com deslocamento antecipado — AD-077/AD-078; folga mínima e água no posicionamento de prédios — AD-104; campos de aluguel no domicílio — AD-105; log/cosseno determinísticos em vez da libm da plataforma — AD-108; hash VOLÁTIL regravado ao ganhar `WorldState.PeriodId` — ADR-0027, com o canônico idêntico). ontogenia ligada por padrão, `Npc.Development` e `OntogenyRules` canônicos, acolhimento de órfãos — AD-115..118; convivência no turno e cidade dos descendentes — AD-119 / ADR-0036. Fila de despertar fora do <c>PendingEvents</c> — AD-129: canônico regravado só pela forma do snapshot, volátil e lote de despertar idênticos. Mudar a simulação de propósito exige atualizá-los; qualquer outra quebra é regressão.</summary>
public class OptimizationEquivalenceTests
{
    private const long OneYearInHours = 360L * 24;

    // --- Hashes do mundo preservados ---

    [Theory]
    // AD-146: regravados (quem fecha a compra com fome ou sede crítica come e bebe do que a casa tem)
    // #290 (AD-244): canônico e volátil regravados de propósito: a hora em que o mundo começa tem a sua passada horária, e `Npc.LastJobChangeTick` nulo (nunca trocou) some do JSON
    // #253/#282 (AD-291, AD-293): regravados de propósito: os postos da lavoura em campos de uma turma (Npc.Interior) e o ritmo sem `WeekDays` no snapshot (a semana é do calendário)
    // #371 (AD-308): regravados de propósito: quem está num prédio (o posto, a casa) não dá o passo à toa para fora dele, e o corpo do jogador que devolveu a escolha ao motor fica no posto depois do turno como o NPC;
    // vila 90 d: vivos e mortes iguais, fome média 75,0 → 74,9 e 74,4 → 74,8, parte de cada ação a até 1,3 ponto (trabalho 23,7 → 24,1% e 20,2 → 21,5%: ninguém mais é solto do posto pelo passo da lida)
    // #398 (AD-319): regravados de propósito: a ida atrás de companhia vai pelo que a pessoa sabe (a casa do conhecido e o largo pelo costume lembrado) e quem chega sem ninguém ao alcance desiste e volta
    // #449 (AD-348): regravados de propósito só pelo estado novo (`Npc.PreviousProfession`/`ProfessionSinceTick`): com os dois campos fora do JSON os hashes das sementes 1 e 2 são os de antes, byte a byte
    // #441 (AD-350): regravados de propósito: na vila de código quem chega ao fim do passeio curto sem ninguém ao alcance desiste e volta (o destino da saída, como no sandbox)
    // #431 (AD-352): regravados de propósito: quem está no posto (no prédio pela célula, sem cômodo) não é companhia de quem está na rua (`SocialInteractions.InReach`); com a regra antiga os hashes são os de antes, byte a byte;
    // vila 90 d, sementes 1–6: vivos, mortos e social médio iguais; fome e parte de cada ação iguais (semente 3: fome 72,2 → 72,1, trabalho 21,8 → 21,9%, conversa 12,6 → 12,5%, comer 7,0 → 6,9%)
    // #771: só o volátil regravado, e só pelo estado novo (`LaborOfDay`, o valor do trabalho de hoje, agora vai no mundo salvo): sem o campo os hashes das sementes 1 e 2 são os de antes, byte a byte; o canônico é o mesmo
    // #165: canônico e volátil regravados de propósito: a corte é presidida por alguém da cidade, a guarda é ofício pago, a pena é proporcional (`CrimeRules.Court`, ligada no padrão);
    // sem o bloco (`LW_CRIME_OFF=court`, comando `hash`) os hashes das sementes 1 e 2 são os de antes, byte a byte (conferido de novo sobre os poços do #194)
    // #1338 (#189, #167, #210, #674, #684): canônico e volátil regravados de propósito: a vila padrão ganha lenha, roupa de inverno, caça, celeiro que decide, fogo e quintal
    // cercado; sem as regras os hashes são os de antes (o teste das regras da Economia, logo abaixo, desliga todas)
    [InlineData(1UL, "026cff560ed85f05812e839d2b7f353eead3089d17d662b413cc2c33d7c19bdf", "26ed2108aed15d00d7999eb91e241403c0eff34ba4d513e63ab034c530ed8338")]
    // #172: só o canônico regravado de propósito: a vila padrão liga o trabalho por dia; sem a regra os hashes são os de antes (o teste logo abaixo)
    // Fatia Economia (#903, #168, #170, #171; ADR-0086 e a moeda do começo repartida, ADR-0088): canônico e volátil regravados uma vez só, de propósito: a vila padrão liga a contratação com três meses de folha, o destino da moeda da cidade,
    // o salário e o preço que reagem e a posse de casa e terra; sem as quatro os hashes são os de antes (o teste logo abaixo)
    // #175: canônico e volátil regravados de propósito: as regras da tecnologia por cidade saíram do estado e entraram as de calçar (`PavingRules`); a vida da vila é a mesma
    // #764: só o canônico das duas sementes regravado de propósito: a vila padrão liga a fuga da epidemia, e a regra vai no mundo salvo; sem ela os hashes são os de antes
    // #1339 (#186, #218, #204): canônico e volátil regravados de propósito: a vila padrão liga a casa aberta, a técnica do prédio e a visita a outra cidade, e quem trabalha na
    // oficina dentro da própria casa dorme e descansa ali; sem as três os hashes são os de antes (os testes logo abaixo)
    // #354 (AD-294): semente 2 regravada de propósito: quem acabou o turno e segue no lugar fica no posto (Npc.Interior); ações, células, moeda e estoques iguais dia a dia
    [InlineData(2UL, "4fa0be1979929ed4fde66c47552e5c2482f984138ff17cd9728929e51eb792cf", "caf29fb75637b47450689089de55817df075397cd9bd80920cb5eb3de8ef4302")]
    public void Default_scenario_ninety_days_keeps_the_recorded_hashes(
        ulong seed, string canonical, string volatileHash)
    {
        var (actualCanonical, actualVolatile) = ScenarioRunner.RunAndHash(seed, 90 * 24);

        Assert.Equal(canonical, actualCanonical);
        Assert.Equal(volatileHash, actualVolatile);
    }

    /// <summary>A economia padrão sem a #903, a #168, a #170 e a #171.</summary>
    private static readonly LivingWorld.Domain.Economy.EconomyRules BeforeTheEconomySlice = ScenarioRunner.DefaultEconomyRules with
    {
        Credit = LivingWorld.Domain.Economy.CreditRules.Default,
        Circulation = null,
        InitialCoin = null,
        Reactive = null,
        Tenure = null,
    };

    /// <summary>#903, #168, #170 e #171 desligadas: a vila é a que a <c>main</c> tinha antes delas, byte a byte (os hashes são os dela).</summary>
    [Theory]
    [InlineData("733f9ab01c245dea6ef35385ff3b0719d6228a1e191ce1fe26343b0c63cc98f6", "ccafc1e6d7b413dfd27292dd54cdecc4c88aafcb9367c7640574dbebd9e641f9", 1UL)]
    [InlineData("45b1c028e81cf2a6486f3a7588b4c0fce09e4fd7313c328dbf96dc761f55365f", "cf35469bf2524b2924467593e410d3e508a3ed08b3a746d3fb94fbabb56a736b", 2UL)]
    public void Without_the_economy_slice_the_village_keeps_the_hashes_from_before_it(string canonical, string volatileHash, ulong seed) =>
        AssertNinetyDays(BeforeTheEconomySlice, canonical, volatileHash, seed);

    /// <summary>#172: sem ela também (<c>DayLabour = null</c>), a vila é a de antes do trabalho por dia, byte a byte.</summary>
    [Theory]
    [InlineData("086d9762700b21d22fdc3b607462b1193bac166152dbae07a8a3c0ca0a7ef280", "ccafc1e6d7b413dfd27292dd54cdecc4c88aafcb9367c7640574dbebd9e641f9", 1UL)]
    [InlineData("77d084172acf264e9dd01f0bf8c69d40561ebef190a8e0b91bac7c0ad29ca835", "cf35469bf2524b2924467593e410d3e508a3ed08b3a746d3fb94fbabb56a736b", 2UL)]
    public void Without_day_labour_the_village_keeps_the_hashes_from_before_it(string canonical, string volatileHash, ulong seed) =>
        AssertNinetyDays(BeforeTheEconomySlice with { DayLabour = null }, canonical, volatileHash, seed);

    private static void AssertNinetyDays(LivingWorld.Domain.Economy.EconomyRules economy, string canonical, string volatileHash, ulong seed)
    {
        var (world, clock) = ScenarioRunner.Create(seed, economyRules: economy,
            familyRules: ScenarioRunner.DefaultFamilyRules with { Marriage = null, Kin = null, SmallChild = null }, // #192, #173 e #201 vieram depois: os hashes são de antes delas
            crimeRules: LivingWorld.Tests.Unit.Cognition.WorldWithout.CrimeBeforeConduct, // #164 também
            diseaseRules: LivingWorld.Tests.Unit.Cognition.WorldWithout.BeforeTheFlight, // #764 também
            hearthRules: LivingWorld.Domain.Hearth.HearthRules.Disabled, // #189 e #167 também
            climateRules: LivingWorld.Domain.Climate.ClimateRules.Default, wildlifeRules: LivingWorld.Domain.Ecology.WildlifeRules.Disabled,
            agricultureRules: LivingWorld.Domain.Economy.AgricultureRules.Default,
            cityLayout: ScenarioRunner.DefaultCityLayout with { Streets = ScenarioRunner.DefaultCityLayout.Streets.With205Mode("off") with { OpenYards = true, OpenHouses = null, Crafts = null, CityVisits = null } }, // e a cerca que fecha o quintal (#674); e #186, #218 e #204 também
            needsRules: ScenarioRunner.DefaultNeedsRules with { Psyche = LivingWorld.Tests.Unit.Cognition.WorldWithout.Off("biases"), SelfCare = null }); // #163, #146 e #150 também; e o cuidado de si (#1358)
        clock = new WorldClock([.. clock.Systems.Where(s => s is not LivingWorld.Simulation.Favors.FavorSystem)]); // #1444: nem os pedidos entre moradores
        clock.Run(world, 90 * 24);
        LivingWorld.Tests.Unit.Cognition.WorldWithout.Strip(world);

        Assert.Equal(canonical, OldSaves.HashWithOldTechnology(ScenarioRunner.WithoutOpenYards(world)));
        Assert.Equal(volatileHash, WorldSnapshot.VolatileHash(world));
    }

    // --- Hash de stream sem alocação ---

    [Fact]
    public void StreamFor_matches_the_named_stream_of_the_interpolated_key_for_any_purpose_and_id()
    {
        var purposes = new[] { "flora-reproduce", "mortality", "natality-1-2", "", "ação-ç", "x-" };
        var ids = new long[] { 0, 1, 9, 10, 99, 100, 123_456_789, 1_000_000L * 7 + 3, long.MaxValue, -1, -42, long.MinValue };

        foreach (var purpose in purposes)
            foreach (var id in ids)
            {
                var direct = new WorldRngRegistry(77).StreamFor(purpose, id);
                var named = new WorldRngRegistry(77).Stream($"{purpose}-{id}");
                Assert.Equal(named.NextDouble(), direct.NextDouble());
                Assert.Equal(named.NextDouble(), direct.NextDouble());
            }
    }

    [Fact]
    public void One_shot_stream_draws_what_the_named_stream_would_and_leaves_nothing_in_the_snapshot()
    {
        foreach (var key in new[] { "natality-12-345", "contagion-1-2-90", "climate-3-17", "", "ação-ç-7" })
        {
            var registry = new WorldRngRegistry(77);
            var oneShot = registry.OneShot(key);
            Assert.Empty(registry.Snapshot());

            var named = new WorldRngRegistry(77).Stream(key);
            Assert.Equal(named.NextDouble(), oneShot.NextDouble());
            Assert.Equal(named.NextDouble(), oneShot.NextDouble());
        }
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void Rng_streams_do_not_grow_with_the_age_of_the_world()
    {
        var (world, clock) = ScenarioRunner.Create(5);
        clock.Run(world, OneYearInHours);
        int afterOneYear = world.RngStreams.Count;
        clock.Run(world, 2 * OneYearInHours);

        // Antes: um stream por (ação, NPC) do passeio ambiente e um por nascimento, contágio, clima e cortejo, para sempre.
        Assert.Equal(afterOneYear, world.RngStreams.Count);
        Assert.DoesNotContain(world.RngStreams, s => s.Key.StartsWith("ambient-", StringComparison.Ordinal));
    }

    // --- Mortalidade da população inicial ---

    [Fact]
    public void Seeded_population_does_not_die_in_its_first_days_whatever_the_legacy_conditional_flag()
    {
        int AliveAfterTwoDays(bool conditional)
        {
            var rules = ScenarioRunner.DefaultPopulationRules with { ConditionalInitialMortality = conditional };
            var (world, clock) = ScenarioRunner.Create(1, populationRules: rules);
            clock.Run(world, 48);
            return world.Npcs.Count(n => n.IsAlive);
        }

        // AD-130: a morte é risco contínuo a partir da idade atual, então a flag ficou sem efeito; antes, sem ela, quem
        // recebia idade de morte menor que a atual morria 1 hora depois (~30% da vila).
        Assert.True(AliveAfterTwoDays(conditional: false) >= 95 && AliveAfterTwoDays(conditional: true) >= 95);
    }

    // --- Índice espacial de NPCs vivos ---

    [Fact]
    public void Alive_npc_spatial_index_matches_a_brute_force_scan_after_movement_and_death()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 200 * 24);

        AssertSpatialIndexMatchesScan(world);

        var movers = world.AliveNpcIndex.Alive.Take(5).ToList();
        for (int i = 0; i < movers.Count; i++)
            movers[i].MoveTo(new CellCoord(2 + i, 3), tick: 1);
        AssertSpatialIndexMatchesScan(world);

        var victim = world.AliveNpcIndex.Alive[0];
        victim.Die(world.CurrentDate);
        world.AliveNpcIndex.OnDied(victim);
        AssertSpatialIndexMatchesScan(world);
        Assert.DoesNotContain(victim, world.AliveNpcIndex.At(victim.CurrentLocation));
    }

    private static void AssertSpatialIndexMatchesScan(WorldState world)
    {
        var alive = world.Npcs.Where(n => n.IsAlive).ToList();
        Assert.Equal(alive.Select(n => n.Id.Value).OrderBy(v => v), world.AliveNpcIndex.Alive.Select(n => n.Id.Value));

        int indexed = 0;
        foreach (var cell in alive.Select(n => n.CurrentLocation).Distinct())
        {
            var expected = alive.Where(n => n.CurrentLocation == cell).Select(n => n.Id.Value).OrderBy(v => v);
            var actual = world.AliveNpcIndex.At(cell).Select(n => n.Id.Value).OrderBy(v => v).ToList();
            Assert.Equal(expected, actual);
            indexed += actual.Count;
        }

        Assert.Equal(alive.Count, indexed);
    }

    // --- Índice de relações por NPC ---

    [Trait("Speed", "Slow")]
    [Fact]
    public void Relationship_targets_index_is_sorted_and_matches_the_relationships_dictionary()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, 2 * OneYearInHours);
        Assert.NotEmpty(world.Relationships);

        AssertRelationshipIndexMatchesDictionary(world);

        var key = world.Relationships.Keys.First();
        world.RemoveRelationshipsBetween(key.From, key.To);
        AssertRelationshipIndexMatchesDictionary(world);
    }

    [Trait("Speed", "Slow")]
    [Theory]
    [InlineData(1UL)]
    [InlineData(5UL)]
    public void No_relationship_points_to_someone_who_left_the_world_through_the_cold_archive(ulong seed)
    {
        var perf = LivingWorld.Domain.Performance.PerfRules.Create(1.0, 100, 2000, coldArchiveAfterYears: 1).Value!;
        var (world, clock) = ScenarioRunner.Create(seed, perfRules: perf);
        clock.Run(world, 6 * OneYearInHours);

        Assert.True(world.ColdArchive.AllNpcSummaries.Count > 0, "ninguém foi arquivado: o teste não mediu nada");
        Assert.All(world.Relationships.Keys, key =>
        {
            Assert.NotNull(world.FindNpc(key.From));
            Assert.NotNull(world.FindNpc(key.To));
        });
        AssertRelationshipIndexMatchesDictionary(world);
        Assert.InRange(world.RelationshipOwnerCount, 1, world.Npcs.Count); // #525: quem foi arquivado não deixa dono vazio no índice
    }

    /// <summary>#690 com o índice de #525: o vínculo que o viajante traz entra na lista do dono, como o que nasce aqui; o que já existe fica.</summary>
    [Fact]
    public void An_imported_relationship_is_found_and_watched_like_one_born_here()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, 24);
        var from = world.NextNpcIdAndAdvance();
        var to = world.Npcs[0].Id;
        var key = new RelationshipKey(from, to);
        var brought = Relationship.Initial(world.CurrentDate.TotalHours);

        world.ImportRelationship(key, brought);
        world.ImportRelationship(key, Relationship.Initial(0));

        Assert.Same(brought, world.Relationships[key]);
        Assert.Same(brought, world.FindRelationship(from, to));
        AssertRelationshipIndexMatchesDictionary(world);
        long version = world.RelationshipAxesVersionOf(from);
        brought.Shift(RelationshipAxis.Trust, 10);
        Assert.NotEqual(version, world.RelationshipAxesVersionOf(from));
    }

    [Fact]
    public void Removing_every_relationship_of_an_npc_leaves_no_pair_in_either_direction_and_keeps_the_index_in_sync()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, OneYearInHours);
        var gone = world.Relationships.Keys.GroupBy(k => k.From).OrderByDescending(g => g.Count()).First().Key;
        int expected = world.Relationships.Keys.Count(k => k.From == gone || k.To == gone);
        int others = world.Relationships.Count - expected;
        Assert.True(expected > 2);

        int owners = world.RelationshipOwnerCount;
        Assert.Equal(expected, world.RemoveRelationshipsOf(gone));
        Assert.Equal(owners - 1, world.RelationshipOwnerCount);

        Assert.Equal(others, world.Relationships.Count);
        Assert.DoesNotContain(world.Relationships.Keys, k => k.From == gone || k.To == gone);
        Assert.Null(world.RelationshipsFrom(gone));
        AssertRelationshipIndexMatchesDictionary(world);
        Assert.Equal(0, world.RemoveRelationshipsOf(gone));
    }

    private static void AssertRelationshipIndexMatchesDictionary(WorldState world)
    {
        foreach (var npc in world.Npcs)
        {
            var expected = world.Relationships.Keys
                .Where(k => k.From == npc.Id)
                .Select(k => k.To.Value)
                .OrderBy(v => v)
                .ToList();
            Assert.Equal(expected, world.RelationshipTargetsOf(npc.Id).Select(t => t.Value));

            // A lista paralela guarda a própria relação de cada alvo, na mesma posição (ou não existe, sem relação nenhuma).
            var owned = world.RelationshipsFrom(npc.Id);
            Assert.Equal(expected.Count, owned?.Count ?? 0);
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.Same(world.Relationships[new RelationshipKey(npc.Id, new NpcId(expected[i]))], owned![i]);
                Assert.Same(owned[i], world.FindRelationship(npc.Id, new NpcId(expected[i])));
            }
            // #525: a busca pela lista do dono acha o mesmo que o dicionário, com e sem relação
            foreach (var other in world.Npcs)
                Assert.Equal(world.Relationships.ContainsKey(new RelationshipKey(npc.Id, other.Id)), world.FindRelationship(npc.Id, other.Id) is not null);
        }
    }

    // --- Avanço adiado da flora ---

    /// <summary>Referência: o avanço tick a tick de sempre, pelas funções públicas que mantêm essa semântica.</summary>
    private sealed class EagerFloraSystem : ISimulationSystem
    {
        public string Name => FloraLifecycleSystem.SystemName;
        public TickFrequency Frequency => TickFrequency.Hourly;

        public void Tick(WorldState world, TickContext ctx)
        {
            FloraLifecycleSystem.AdvanceStage(world, ctx);
            FloraLifecycleSystem.TryReproduce(world, ctx);
        }
    }

    [Theory]
    [InlineData(1UL)]
    [InlineData(3UL)]
    public void Deferred_flora_advance_matches_the_eager_reference_at_every_sampled_read(ulong seed)
    {
        var (lazyWorld, _) = ScenarioRunner.Create(seed);
        var (eagerWorld, _) = ScenarioRunner.Create(seed);
        var lazySink = new BufferingWorldEventSink();
        var eagerSink = new BufferingWorldEventSink();
        var lazyClock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: lazySink);
        var eagerClock = new WorldClock(
            ScenarioRunner.DefaultSystems().Select(s => s is FloraLifecycleSystem ? new EagerFloraSystem() : s).ToList(),
            sink: eagerSink);
        var worlds = new[] { lazyWorld, eagerWorld };
        var region = lazyWorld.Map.Regions[0].Id;

        // A flora começa pequena e só lota (~dia 90): daí em diante o caminho adiado trabalha sozinho.
        // Eventos externos depois disso o obrigam a notar mudanças e a sair/voltar do regime de reprodução.
        for (int step = 0; step < 200 * 24; step++)
        {
            lazyClock.Run(lazyWorld, 1);
            eagerClock.Run(eagerWorld, 1);

            if (step == 120 * 24)
                foreach (var world in worlds)
                    world.AddEnvironmentTemperatureAdjustment(
                        new EnvironmentTemperatureAdjustment(region, 40f, world.CurrentDate.TotalHours + 20 * 24));

            if (step == 150 * 24 || step == 170 * 24)
            {
                int toRemove = step == 150 * 24 ? 30 : 100;
                foreach (var world in worlds)
                    foreach (var plant in world.Flora.Take(toRemove).ToList())
                        world.RemovePlant(plant.Id);
            }

            // Leituras em ticks arbitrários (forçam a materialização) e depois longos trechos sem leitura.
            if (step % 53 == 0 || step % 701 == 0 || step % 1913 == 0)
                Assert.Equal(
                    eagerWorld.Flora.Select(p => (p.Id.Value, p.GrowthStage)),
                    lazyWorld.Flora.Select(p => (p.Id.Value, p.GrowthStage)));
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(eagerWorld), WorldSnapshot.CanonicalHash(lazyWorld));
        Assert.Equal(
            eagerSink.DrainAll().Select(e => (e.Tick, e.Kind, e.Payload)),
            lazySink.DrainAll().Select(e => (e.Tick, e.Kind, e.Payload)));
    }

    // --- Listas ordenadas de flora e fauna ---

    [Fact]
    public void Flora_and_fauna_stay_sorted_by_id_and_in_sync_with_their_lookups()
    {
        var (world, clock) = ScenarioRunner.Create(5);
        clock.Run(world, 300 * 24);

        Assert.NotEmpty(world.Flora);
        Assert.NotEmpty(world.Fauna);
        Assert.Equal(world.Flora.Select(p => p.Id.Value).OrderBy(v => v), world.Flora.Select(p => p.Id.Value));
        Assert.Equal(world.Fauna.Select(a => a.Id.Value).OrderBy(v => v), world.Fauna.Select(a => a.Id.Value));
        Assert.All(world.Flora, plant => Assert.Equal(plant, world.FindPlant(plant.Id)));
        Assert.All(world.Fauna, animal => Assert.Equal(animal, world.FindAnimal(animal.Id)));
    }

    // --- Percepção sem varrer o balde inteiro ---

    private static ActionType ReferencePerception(WorldState world, Npc npc, ActionType candidate, int radius)
    {
        if (radius < 0) return candidate;
        bool chased = false, threat = false, otherNpc = false;
        foreach (var other in world.Npcs.Where(n => n.IsAlive))
        {
            if (other.Id == npc.Id) continue;
            if (Math.Max(Math.Abs(npc.CurrentLocation.X - other.CurrentLocation.X),
                    Math.Abs(npc.CurrentLocation.Y - other.CurrentLocation.Y)) > radius) continue;
            otherNpc = true;
            // #164: com a regra, quem acabou de agredir (fora os da casa e o que a parede esconde) também é perigo; quem está com a saúde no fim, sempre
            if (world.CrimeRules?.Danger is { Enabled: true }
                && LivingWorld.Simulation.Crime.CrimeLedger.Active(world.Crime!.Aggressors, other.Id.Value, world.CurrentDate.TotalHours)
                    && LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, npc) == LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(world, other) && npc.Spouse != other.Id && other.Spouse != npc.Id && (npc.Household is null || npc.Household != other.Household)) chased = true;
            if (other.Health <= 1) threat = true;
        }
        if (chased) return ActionType.Travel; // #164: do agressor foge até quem trabalha
        if (threat) // #1214: o trabalho segue, e ninguém foge da própria casa
            return candidate == ActionType.Work || npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home && home.Location == npc.CurrentLocation
                ? candidate : ActionType.Travel;
        if (otherNpc && radius > 1) return ActionType.Socialize;
        return candidate;
    }

    [Fact]
    public void Perception_with_early_exits_matches_the_full_scan_for_every_radius_and_health_mix()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 200 * 24);
        var alive = world.Npcs.Where(n => n.IsAlive).ToList();
        Assert.True(alive.Count > 10);

        void AssertAllMatch()
        {
            Assert.Equal(world.Npcs.Count(n => n.IsAlive && n.Health <= 1), world.AliveNpcIndex.EndangeredCount);
            foreach (var npc in alive.Where(n => n.IsAlive))
                foreach (int radius in new[] { -1, 0, 1, 2, 3, 8, 60 })
                    foreach (var candidate in new[] { ActionType.Work, ActionType.Idle })
                        Assert.Equal(
                            ReferencePerception(world, npc, candidate, radius),
                            BehaviorDecisionSystem.ApplyPerceptionWithin(world, npc, candidate, radius));
        }

        var crime = world.CrimeRules!;
        AssertAllMatch();                                   // #164: ninguém agrediu
        LivingWorld.Simulation.Crime.Violence.MarkAggressor(world, alive[5], world.CurrentDate.TotalHours);
        alive[0].SetHealth(1);                              // um ferido e um agressor ao mesmo tempo
        AssertAllMatch();
        var bystander = alive.First(n => n.IsAlive && n.Id != alive[5].Id && !LivingWorld.Simulation.Crime.Violence.Domestic(n, alive[5]));
        var street = alive[5].CurrentLocation;
        while (LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, street) is not null) street = new(street.X + 1, street.Y);
        foreach (var npc in new[] { alive[5], bystander }) { npc.ExitBuilding(); npc.MoveTo(street, world.CurrentDate.TotalHours); } // os dois na rua: à vista
        AssertAllMatch();
        Assert.Equal(ActionType.Travel, BehaviorDecisionSystem.ApplyPerceptionWithin(world, bystander, ActionType.Work, 60));
        alive[0].SetHealth(80);

        world.CrimeRules = crime with { Danger = null };    // sem a regra, só o ferido
        AssertAllMatch();                                   // ninguém em perigo
        alive[0].SetHealth(1);                              // um em perigo
        AssertAllMatch();
        alive[1].SetHealth(0);
        alive[2].SetHealth(50);
        AssertAllMatch();                                   // vários
        alive[0].SetHealth(80);                             // recupera
        AssertAllMatch();
        var victim = alive[3];
        victim.SetHealth(1);
        victim.Die(world.CurrentDate);
        world.AliveNpcIndex.OnDied(victim);                 // morrer em perigo sai da conta
        AssertAllMatch();
    }

    // --- Relações conhecidas preguiçosas ---

    [Fact]
    public void Lazy_relationship_facts_match_the_materialized_list_and_the_bond_probe_matches_Any()
    {
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 120 * 24);
        Assert.True(world.Relationships.Count > 0, "o cenário precisa ter relações para o teste medir algo");

        int withFacts = 0;
        foreach (var npc in world.Npcs.Where(n => n.IsAlive))
        {
            var materialized = DecisionContextBuilder.MaterializeKnownRelationships(world, npc.Id);
            if (materialized.Length > 0) withFacts++;

            // inclui os próprios valores como mínimo: é neles que "maior ou igual" difere de "maior"
            var minimums = new[] { 0, 60, 100, 101 }
                .Concat(materialized.SelectMany(r => new[] { r.Trust, r.Affection })).Distinct();
            foreach (int minimum in minimums)
            {
                // sonda antes de materializar e depois: os dois caminhos têm de concordar com Any
                var probeFirst = new LazyRelationshipFacts(world, npc.Id);
                bool expected = materialized.Any(r => r.Trust >= minimum || r.Affection >= minimum);
                Assert.Equal(expected, probeFirst.AnyBondAtLeast(minimum));
                Assert.Equal(materialized, probeFirst.ToArray());
                Assert.Equal(expected, probeFirst.AnyBondAtLeast(minimum));
            }
        }
        Assert.True(withFacts > 0);
    }

    [Fact]
    public void Bond_probe_is_exact_at_the_boundary_for_each_axis()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var ids = world.Npcs.Select(n => n.Id).Take(4).ToList();

        // n0→n1: só a confiança chega a 40; n2→n3: só o afeto chega a 40.
        world.GetOrCreateRelationship(new RelationshipKey(ids[0], ids[1]), 0)
            .CopyAxesFrom(Relationship.FromAxes(40, 10, 0, 0, 0));
        world.GetOrCreateRelationship(new RelationshipKey(ids[2], ids[3]), 0)
            .CopyAxesFrom(Relationship.FromAxes(10, 40, 0, 0, 0));

        foreach (var owner in new[] { ids[0], ids[2] })
        {
            Assert.True(new LazyRelationshipFacts(world, owner).AnyBondAtLeast(40));
            Assert.False(new LazyRelationshipFacts(world, owner).AnyBondAtLeast(41));
        }
        Assert.False(new LazyRelationshipFacts(world, ids[1]).AnyBondAtLeast(0));
    }

    [Fact]
    public void Bond_probe_memo_follows_every_change_of_the_relationships_it_summarizes()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var ids = world.Npcs.Select(n => n.Id).Take(4).ToList();
        var owner = ids[0];
        bool Probe(NpcId who) => new LazyRelationshipFacts(world, who).AnyBondAtLeast(60);

        // Fontes criadas antes: copiar eixos não pode contar com o construtor para invalidar o cache.
        var strongAxes = Relationship.FromAxes(70, 0, 0, 0, 0);
        var weakAxes = Relationship.FromAxes(10, 0, 0, 0, 0);
        var affectionAxes = Relationship.FromAxes(0, 65, 0, 0, 0);

        var rel = world.GetOrCreateRelationship(new RelationshipKey(owner, ids[1]), 0);
        rel.CopyAxesFrom(strongAxes);
        Assert.True(Probe(owner));
        Assert.True(Probe(owner));                      // reaproveitada

        rel.CopyAxesFrom(weakAxes);                     // CopyAxesFrom invalida
        Assert.False(Probe(owner));

        var added = world.GetOrCreateRelationship(new RelationshipKey(owner, ids[2]), 0);
        Assert.False(Probe(owner));                     // novo alvo
        added.CopyAxesFrom(affectionAxes);
        Assert.True(Probe(owner));
        Assert.False(Probe(ids[3]));                    // outro dono não herda a resposta

        // Set (via evento de relação): sobe a confiança até cruzar o limiar, sem construir nada novo.
        var rules = world.FamilyRules;
        var type = Enum.GetValues<RelationshipEventType>()
            .First(t => rules.RelationshipEventDelta(t, RelationshipAxis.Trust) > 0);
        double delta = rules.RelationshipEventDelta(type, RelationshipAxis.Trust);
        var eventRel = world.GetOrCreateRelationship(new RelationshipKey(ids[3], ids[0]), 0);
        eventRel.CopyAxesFrom(Relationship.FromAxes(60 - delta, 0, 0, 0, 0));
        Assert.False(Probe(ids[3]));
        eventRel.ApplyEvent(type, rules);
        Assert.True(Probe(ids[3]));
    }

    [Fact]
    public void Bond_probe_version_of_an_owner_ignores_other_owners_and_other_worlds()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var (other, _) = ScenarioRunner.Create(7);
        var ids = world.Npcs.Select(n => n.Id).Take(4).ToList();
        var owner = ids[0];
        world.GetOrCreateRelationship(new RelationshipKey(owner, ids[1]), 0).CopyAxesFrom(Relationship.FromAxes(70, 0, 0, 0, 0));
        Assert.True(new LazyRelationshipFacts(world, owner).AnyBondAtLeast(60));
        long before = world.RelationshipAxesVersionOf(owner);

        // outro dono no mesmo mundo, e o mesmo dono em outro mundo do processo
        world.GetOrCreateRelationship(new RelationshipKey(ids[2], ids[3]), 0).CopyAxesFrom(Relationship.FromAxes(90, 90, 0, 0, 0));
        other.GetOrCreateRelationship(new RelationshipKey(owner, ids[1]), 0).CopyAxesFrom(Relationship.FromAxes(5, 5, 0, 0, 0));

        Assert.Equal(before, world.RelationshipAxesVersionOf(owner));
    }

    [Fact]
    public void Bond_probe_version_survives_snapshot_round_trip_as_a_live_stamp()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var ids = world.Npcs.Select(n => n.Id).Take(2).ToList();
        world.GetOrCreateRelationship(new RelationshipKey(ids[0], ids[1]), 0).CopyAxesFrom(Relationship.FromAxes(10, 0, 0, 0, 0));
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.False(new LazyRelationshipFacts(restored, ids[0]).AnyBondAtLeast(60));

        // mundo reidratado: a relação lida do snapshot tem de avisar o cache quando muda
        restored.Relationships[new RelationshipKey(ids[0], ids[1])].CopyAxesFrom(Relationship.FromAxes(80, 0, 0, 0, 0));

        Assert.True(new LazyRelationshipFacts(restored, ids[0]).AnyBondAtLeast(60));
    }

    // --- Busca em anel sem lista ---

    private static CellCoord? ReferenceRingSearch(
        HashSet<CellCoord> occupied, CityBounds bounds, BuildingId id, IReadOnlyList<CellCoord> shape, int width, int height)
    {
        ulong hash = StableHash.Mix(id.Value);
        for (int radius = 1; radius <= width + height; radius++)
        {
            int minX = bounds.Origin.X - radius, maxX = bounds.Origin.X + bounds.Width - 1 + radius;
            int minY = bounds.Origin.Y - radius, maxY = bounds.Origin.Y + bounds.Height - 1 + radius;
            var ring = new List<CellCoord>();
            for (int x = minX; x <= maxX; x++) { ring.Add(new CellCoord(x, minY)); ring.Add(new CellCoord(x, maxY)); }
            for (int y = minY + 1; y <= maxY - 1; y++) { ring.Add(new CellCoord(minX, y)); ring.Add(new CellCoord(maxX, y)); }
            int offset = (int)(hash % (ulong)ring.Count);
            for (int i = 0; i < ring.Count; i++)
            {
                var origin = ring[(offset + i) % ring.Count];
                var cells = shape.Select(c => new CellCoord(c.X + origin.X, c.Y + origin.Y)).ToList();
                if (cells.All(c => c.X >= 0 && c.X < width && c.Y >= 0 && c.Y < height) && cells.All(c => !occupied.Contains(c)))
                    return origin;
            }
        }
        return null;
    }

    [Fact]
    public void Ring_search_matches_the_list_based_definition_on_crowded_and_edge_maps()
    {
        var shape = new List<CellCoord> { new(0, 0), new(1, 0), new(2, 0), new(0, 1), new(1, 1), new(2, 1), new(0, 2), new(1, 2), new(2, 2) };
        var rng = new Random(11);
        for (int trial = 0; trial < 60; trial++)
        {
            int width = 18 + trial % 7, height = 16 + trial % 5;
            var bounds = new CityBounds(new CellCoord(4 + trial % 5, 3 + trial % 4), 4 + trial % 3, 3 + trial % 4);
            var occupied = new HashSet<CellCoord>();
            for (int k = 0; k < 40 + trial * 6; k++) occupied.Add(new CellCoord(rng.Next(-2, width + 2), rng.Next(-2, height + 2)));

            for (long id = 1; id <= 12; id++)
            {
                var expected = ReferenceRingSearch(occupied, bounds, new BuildingId(id), shape, width, height);
                var actual = OverflowPlacer.ResolveOverflowPositionGiven(occupied, bounds, new BuildingId(id), shape, width, height);
                Assert.Equal(expected, actual);
            }
        }
    }

    // --- Rotina em tabela ---

    [Fact]
    public void Routine_table_matches_the_slot_search_for_every_profession_stage_and_hour()
    {
        // #282: o mundo grande não tem mais tabela global; a busca em tabela segue valendo para o sandbox e os períodos autorados com RoutineSlots
        var catalog = ScenarioRunner.DefaultActionCatalog with { Rhythm = null, RoutineSlots = SlotTable };
        int hoursPerDay = ScenarioRunner.DefaultCalendar.HoursPerDay;
        var professions = new ProfessionType?[] { null, new ProfessionType(1), new ProfessionType(2), new ProfessionType(99) };

        foreach (var profession in professions)
            foreach (var stage in Enum.GetValues<LivingWorld.Domain.Population.Body.LifeStage>())
                for (int hour = 0; hour < hoursPerDay; hour++)
                {
                    Assert.Equal(
                        catalog.RoutineOf(profession, stage, hour),
                        RoutineBoundaries.RoutineAt(catalog, profession, stage, hour, hoursPerDay));

                    // horas até a rotina mudar: a primeira hora seguinte cuja ação difere, ou o dia todo
                    int expected = 1;
                    while (expected < hoursPerDay
                        && catalog.RoutineOf(profession, stage, (hour + expected) % hoursPerDay) == catalog.RoutineOf(profession, stage, hour))
                        expected++;
                    Assert.Equal(expected, RoutineBoundaries.HoursUntilChange(catalog, profession, stage, hour, hoursPerDay));
                }
    }

    /// <summary>Uma tabela de rotina com faixas por ofício, por fase da vida e que viram a meia-noite (a dos períodos autorados).</summary>
    private static readonly IReadOnlyList<RoutineSlot> SlotTable =
    [
        new(ProfessionId: 1, LivingWorld.Domain.Population.Body.LifeStage.Adult, HourStart: 6, HourEnd: 14, ActionType.Work),
        new(ProfessionId: 2, LivingWorld.Domain.Population.Body.LifeStage.Adult, HourStart: 7, HourEnd: 15, ActionType.Work),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Adult, HourStart: 8, HourEnd: 16, ActionType.Work),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Adult, HourStart: 18, HourEnd: 20, ActionType.Socialize),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Adult, HourStart: 22, HourEnd: 23, ActionType.Sleep),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Adult, HourStart: 0, HourEnd: 5, ActionType.Sleep),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Child, HourStart: 20, HourEnd: 23, ActionType.Sleep),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Child, HourStart: 0, HourEnd: 6, ActionType.Sleep),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Elder, HourStart: 21, HourEnd: 23, ActionType.Sleep),
        new(ProfessionId: null, LivingWorld.Domain.Population.Body.LifeStage.Elder, HourStart: 0, HourEnd: 6, ActionType.Sleep),
    ];

    [Fact]
    public void Personal_rhythm_memo_gives_the_same_routine_in_any_query_order()
    {
        // #282: o plano do dia de cada pessoa fica numa memória de uma entrada; a resposta não pode depender da ordem das perguntas
        var (world, clock) = ScenarioRunner.Create(7, initialPopulation: 80);
        clock.Run(world, 50);
        var people = world.Npcs.Where(n => n.IsAlive).OrderBy(n => n.Id.Value).Take(40).ToList();
        long now = world.CurrentDate.TotalHours;
        (ActionType, int) Ask(Npc npc, long hour)
        {
            var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
            var profession = npc.Profession == ProfessionType.None ? (ProfessionType?)null : npc.Profession;
            return (LivingWorld.Simulation.Careers.CareerRoutine.At(world, npc, world.ActionCatalog, profession, stage, hour),
                LivingWorld.Simulation.Careers.CareerRoutine.HoursUntilChange(world, npc, world.ActionCatalog, profession, stage, hour));
        }

        var sequential = new Dictionary<(long, long), (ActionType, int)>();
        foreach (var npc in people)
            for (long h = now - 12; h < now + 36; h++) sequential[(npc.Id.Value, h)] = Ask(npc, h);
        Assert.True(sequential.Values.Select(v => v.Item1).Distinct().Count() >= 3, "a rotina tem de variar no intervalo");
        for (long h = now + 35; h >= now - 12; h--) // de trás para a frente, pessoa a pessoa: a memória troca a cada pergunta
            foreach (var npc in people)
                Assert.Equal(sequential[(npc.Id.Value, h)], Ask(npc, h));
    }

    // --- Alcançabilidade por componente conexa ---

    [Fact]
    public void Reachability_by_connected_component_matches_the_shortest_path_search()
    {
        var map = ScenarioRunner.DefaultMap(7);
        var cells = new List<CellCoord>();
        for (int x = 0; x < map.Width; x += 11)
            for (int y = 0; y < map.Height; y += 9)
                cells.Add(new CellCoord(x, y));
        cells.AddRange([new(-1, 0), new(0, -1), new(map.Width, 0), new(0, map.Height), new(999, 999)]);

        foreach (var from in cells)
            foreach (var to in cells)
                Assert.Equal(
                    MapPathfinder.ShortestCost(map, from, to).IsSuccess, MapPathfinder.IsReachable(map, from, to));
    }

    // --- Cama por domicílio ---

    [Fact]
    public void Bed_index_matches_the_linear_scan_with_beds_added_between_queries()
    {
        var (world, _) = ScenarioRunner.Create(7);
        var households = world.Households.Take(3).Select(h => h.Id).ToList();
        long nextId = 1000;

        void AddPlace(RestPlaceKind kind, HouseholdId owner, long id) =>
            world.AddRestPlace(new RestPlace(new RestPlaceId(id), kind, new CellCoord(1, 1), owner));

        void AssertIndexMatchesScan()
        {
            foreach (var household in households)
            {
                var expected = world.RestPlaces
                    .Where(place => place.Kind == RestPlaceKind.Bed && place.OwnerHousehold == household)
                    .OrderBy(place => place.Id.Value)
                    .FirstOrDefault();
                Assert.Same(expected, world.BedOf(household));
            }
        }

        AssertIndexMatchesScan();
        AddPlace(RestPlaceKind.Bed, households[0], nextId + 5);
        AddPlace(RestPlaceKind.Dwelling, households[1], nextId + 1);
        AssertIndexMatchesScan();
        AddPlace(RestPlaceKind.Bed, households[0], nextId + 2); // id menor que a cama já indexada
        AddPlace(RestPlaceKind.Bed, households[1], nextId + 9);
        AddPlace(RestPlaceKind.Bed, households[0], nextId + 7);
        AssertIndexMatchesScan();
        Assert.Equal(nextId + 2, world.BedOf(households[0])!.Id.Value);
        Assert.Null(world.BedOf(households[2]));
    }

    // --- Menor custo memoizado ---

    [Fact]
    public void Memoized_shortest_cost_equals_a_fresh_maps_uncached_result()
    {
        var cached = ScenarioRunner.DefaultMap(11);
        var fresh = ScenarioRunner.DefaultMap(11);
        var start = new CellCoord(1, 1);

        foreach (var goal in new[] { new CellCoord(4, 6), new CellCoord(9, 2), new CellCoord(1, 1) })
        {
            var first = MapPathfinder_ShortestCost(cached, start, goal);
            var second = MapPathfinder_ShortestCost(cached, start, goal);
            var reference = MapPathfinder_ShortestCost(fresh, start, goal);

            Assert.Equal(reference, first);
            Assert.Equal(reference, second);
        }

        Assert.Equal(
            MapPathfinder_ShortestCost(fresh, start, new CellCoord(-5, -5)),
            MapPathfinder_ShortestCost(cached, start, new CellCoord(-5, -5)));
    }

    private static string MapPathfinder_ShortestCost(
        LivingWorld.Domain.Geography.Map.WorldMap map, CellCoord start, CellCoord goal)
    {
        var result = LivingWorld.Domain.Geography.Map.MapPathfinder.ShortestCost(map, start, goal);
        return result.IsSuccess ? $"ok:{result.Value:R}" : $"fail:{result.Error}";
    }

    // --- Campo de temperatura ---

    [Fact]
    public void Temperature_field_equals_the_brute_force_sum_across_ticks_adjustment_changes_and_expiry()
    {
        var world = ScenarioRunner.Create(seed: 21, initialPopulation: 0).World;
        var regions = world.Map.Regions.Take(3).Select(r => r.Id).ToList();
        world.AddEnvironmentTemperatureAdjustment(new EnvironmentTemperatureAdjustment(regions[0], 2.5f, UntilTick: 100));
        world.AddEnvironmentTemperatureAdjustment(new EnvironmentTemperatureAdjustment(regions[0], -0.7f, UntilTick: 250));
        world.AddEnvironmentTemperatureAdjustment(new EnvironmentTemperatureAdjustment(regions[1], 1.1f, UntilTick: long.MaxValue));

        foreach (long tick in new long[] { 0, 1, 99, 100, 101, 249, 250, 251, 5_000 })
        {
            AssertTemperatureMatchesBruteForce(world, tick);

            // Muda a lista no meio da sequência: o memo precisa notar.
            if (tick == 101)
                world.AddEnvironmentTemperatureAdjustment(new EnvironmentTemperatureAdjustment(regions[2], 3.3f, UntilTick: 400));
        }

        AssertTemperatureMatchesBruteForce(world, 100); // tick que volta no tempo
    }

    private static void AssertTemperatureMatchesBruteForce(WorldState world, long tick)
    {
        foreach (var cell in world.Map.Cells)
        {
            float delta = 0;
            var region = world.Map.RegionOf(cell.Coord);
            foreach (var adjustment in world.EnvironmentTemperatureAdjustments)
            {
                if (adjustment.Region != region || adjustment.UntilTick <= tick)
                    continue;
                delta += adjustment.Delta;
            }

            Assert.Equal(cell.Temperature + delta, EnvironmentTemperatureMechanic.EffectiveTemperature(world, cell.Coord, tick));
        }
    }

    // --- Colocação derivada de prédios ---

    [Fact]
    public void Placement_plan_matches_the_ascending_reference_pass_as_buildings_are_added()
    {
        var world = BuildWorldWithMap(width: 40, height: 40, seed: 31);
        var city = new City(world.NextCityId(), new CellCoord(20, 20), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(city);
        var bounds = new CityBounds(new CellCoord(17, 17), 7, 7);

        // Mistura de autorados e derivados; tipos variados (3x3, 4x4 e L) para exercitar o overflow.
        int[] typeIds = [-1, 1, 2, 3, 7, 14, 4, 5, 1, 2, 3, 6, 8, 7, 14, 1, 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 15, 16, 17];
        for (int i = 0; i < typeIds.Length; i++)
        {
            CellCoord? authored = i % 7 == 3 ? new CellCoord(17 + i % 5, 17 + (i / 5) % 5) : null;
            world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), city.Id, typeIds[i], 0, authored));

            var buildings = world.Buildings.Where(b => b.City == city.Id).OrderBy(b => b.Id.Value).ToList();
            foreach (var placing in buildings.Select(b => b.Id).Append(new BuildingId(buildings[^1].Id.Value + 1)))
            {
                var expected = ReferenceOccupied(world, city, bounds, placing);
                var actual = CityOccupancy.OccupiedCellsOfCity(world, city, bounds, placing);
                Assert.True(expected.SetEquals(actual), $"ocupação difere (prédios={buildings.Count}, placing={placing.Value})");
            }
        }

        // Resolução final de um prédio novo sem posição: busca a partir do marco == busca desde o raio 1.
        int overflowed = 0;
        for (int round = 0; round < 40; round++)
        {
            // Poucos tipos repetidos: o marco de overflow de cada forma é reaproveitado várias vezes.
            var next = new Building(world.NextBuildingIdAndAdvance(), city.Id, new[] { -1, 3, 4 }[round % 3], 0);
            var expected = ReferencePlacement(ReferenceGround(world, city, bounds, next.Id), world, city, bounds, next)?.Item1;

            var resolved = BuildingPlacementResolver.Resolve(next, city, world, bounds);

            Assert.Equal(expected, resolved?.Position);
            if (resolved is { Position: var rp } && !bounds.Contains(rp)) overflowed++;
            world.AddBuilding(new Building(next.Id, city.Id, next.BuildingTypeId, 0, resolved?.Position));
        }

        Assert.True(overflowed >= 20, $"overflow não foi exercitado o bastante ({overflowed}/40)");
    }

    [Fact]
    public void Incremental_occupancy_and_boxes_match_the_from_scratch_definition_under_changing_bounds()
    {
        var world = BuildWorldWithMap(width: 60, height: 60, seed: 41);
        var city = new City(world.NextCityId(), new CellCoord(30, 30), 0, null, AggregatePopulationPool.Empty);
        var other = new City(world.NextCityId(), new CellCoord(5, 5), 0, null, AggregatePopulationPool.Empty);
        world.AddCity(city);
        world.AddCity(other);

        CellCoord? derived = null;
        BuildingId spare = default;
        Building? visitor = null;
        for (int i = 0; i < 45; i++)
        {
            if (i == 11) visitor!.JoinCity(city.Id);
            if (i == 28) spare = world.NextBuildingIdAndAdvance();
            // Bounds que alternam entre dois valores e crescem, como população × bounds crescidos.
            var bounds = i % 2 == 0
                ? new CityBounds(new CellCoord(26, 26), 8, 8)
                : new CityBounds(new CellCoord(24 - i % 3, 25), 12 + i % 4, 10);

            // Prédio de outra cidade no meio (muda a lista do mundo sem mudar esta cidade).
            if (i % 5 == 2)
                world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), other.Id, 1, 0, new CellCoord(2 + i % 4, 2)));

            // Prédio que troca de cidade no meio (a lista da cidade encolhe e depois volta a crescer).
            if (i == 20) world.Buildings.First(b => b.City == city.Id).JoinCity(other.Id);
            if (i == 38) world.Buildings.First(b => b.City == other.Id && b.Position is { X: < 8 }).JoinCity(city.Id);

            // Autorados, exceto um no meio que depende da busca (derivado); depois dele, com os mesmos
            // bounds, cada autorado cai exatamente em cima da posição que o derivado ocupava, empurrando-o.
            CellCoord? authored = i == 30 ? null : new CellCoord(8 + (i * 3) % 40, 8 + (i * 7) % 40);
            if (i > 30 && i < 38 && derived is { } spot) authored = spot;
            if (i >= 30) bounds = i < 40 ? new CityBounds(new CellCoord(26, 26), 8, 8) : new CityBounds(new CellCoord(20, 20), 16, 16);
            if (i == 33 && derived is { } early)
            {
                // Id menor que o de todos os já posicionados depois dele: entra no meio da ordem por Id.
                world.AddBuilding(new Building(spare, city.Id, 2, 0, early));
            }
            world.AddBuilding(new Building(world.NextBuildingIdAndAdvance(), city.Id, 1 + i % 3, 0, authored));
            if (i == 10)
            {
                // Visitante de outra cidade, o mais novo do mundo; entra na cidade na rodada seguinte com Id
                // maior que todo irmão atual, mas posição ANTIGA na lista do mundo.
                visitor = new Building(world.NextBuildingIdAndAdvance(), other.Id, 1, 0, new CellCoord(50, 50));
                world.AddBuilding(visitor);
            }

            var actualBoxes = CityOccupancy.OwnedBuildingFootprintBoxesWithOwners(world, city, bounds).ToList();
            var expectedBoxes = new List<(Building, CityBounds)>();
            foreach (var building in world.Buildings.Where(b => b.City == city.Id))
            {
                CellCoord? position = building.Position
                    ?? BuildingPlacementResolver.Resolve(building, city, world, bounds)?.Position;
                if (position is null) continue;
                var cells = BuildingFootprintGenerator.Generate(building)
                    .Select(c => new CellCoord(c.Cell.X + position.Value.X, c.Cell.Y + position.Value.Y)).ToList();
                if (cells.Count == 0) continue;
                int minX = cells.Min(c => c.X), minY = cells.Min(c => c.Y);
                expectedBoxes.Add((building, new CityBounds(new CellCoord(minX, minY), cells.Max(c => c.X) - minX + 1, cells.Max(c => c.Y) - minY + 1)));
            }

            Assert.Equal(expectedBoxes, actualBoxes);

            // As caixas vêm antes da ocupação: é a ordem do posicionamento real, em que as caixas do passo
            // anterior ainda estão memoizadas quando o prédio novo chega.
            var placing = new BuildingId(world.Buildings.Max(b => b.Id.Value) + 1);
            Assert.True(
                ReferenceOccupied(world, city, bounds, placing).SetEquals(CityOccupancy.OccupiedCellsOfCity(world, city, bounds, placing)),
                $"ocupação difere na rodada {i}");

            if (i >= 30 && i < 37)
                derived = BuildingPlacementResolver.Resolve(world.Buildings.First(b => b.Position is null && b.City == city.Id), city, world, bounds)?.Position;
        }
    }

    private static readonly GeographyCatalog TinyCatalog = new(
        TerrainIds: new HashSet<int> { 1 }, BiomeIds: new HashSet<int> { 1 }, ResourceIds: new HashSet<int>());

    private static readonly CostWeights TinyCostWeights = new(
        Base: 1.0, AltitudeWeight: 0.5, TerrainWeight: new Dictionary<int, double> { [1] = 1.0 });

    private static WorldState BuildWorldWithMap(int width, int height, ulong seed)
    {
        var map = LivingWorld.Domain.Geography.Map.MapGenerator
            .Generate(seed, width, height, Math.Max(width, height), TinyCatalog, TinyCostWeights, [])
            .Value ?? throw new InvalidOperationException("mapa de teste inválido");
        return new WorldState(
            ScenarioRunner.DefaultCalendar, seed, map, ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules,
            ScenarioRunner.DefaultActionCatalog, ScenarioRunner.DefaultLifeStageRules);
    }

    /// <summary>Definição direta anterior à memoização: passe ascendente que recomputa tudo (AD-173: o chão inteiro —
    /// plantas, passagens e quintais).</summary>
    private static HashSet<CellCoord> ReferenceOccupied(WorldState world, City city, CityBounds bounds, BuildingId placingId) =>
        ReferenceGround(world, city, bounds, placingId).Occupied;

    private static LivingWorld.Simulation.Cities.Layout.CityGround ReferenceGround(WorldState world, City city, CityBounds bounds, BuildingId placingId)
    {
        var ground = new LivingWorld.Simulation.Cities.Layout.CityGround();
        var network = CityStreets.Of(world, city);
        var rules = world.CityRules.EffectiveLayout();
        var siblings = world.Buildings
            .Where(b => b.City == city.Id)
            .Where(b => b.Id.Value != placingId.Value)
            .Where(b => b.Position is not null || b.Id.Value < placingId.Value);

        foreach (var building in siblings.OrderBy(b => b.Id.Value))
        {
            var lot = building.Position is { } p ? (p, building.CroftCells ?? 0) : ReferencePlacement(ground, world, city, bounds, building);
            if (lot is not { } found) continue;
            ground.Add(BuildingFootprintGenerator.Generate(building), found.Item1, found.Item2, network, world.Map, rules);
        }

        return ground;
    }

    /// <summary>Definição direta dos degraus (AD-173): 0–2 de frente para a rua ou com caminho a pé curto (o mais perto do largo,
    /// quintal só se não afasta mais que <c>CroftDetourCells</c>), buscas desde o começo; 3–5 os degraus antigos, varrendo os bounds
    /// e depois o anel, sem cair em rua nem passagem e com a soleira livre.</summary>
    private static (CellCoord, int)? ReferencePlacement(
        LivingWorld.Simulation.Cities.Layout.CityGround ground, WorldState world, City city, CityBounds bounds, Building building)
    {
        var map = world.Map;
        var network = CityStreets.Of(world, city);
        var rules = world.CityRules.EffectiveLayout();
        int orientation = BuildingFootprintGenerator.DerivedOrientation(building.Id, building.BuildingTypeId);
        var footprint = BuildingFootprintGenerator.Generate(building.Id, building.BuildingTypeId, orientation);
        LivingWorld.Simulation.Cities.Layout.LotPlanner.Option[] options = [new(orientation, footprint)];
        var profile = CityOccupancy.DerivedProfile(world, building.BuildingTypeId);
        int Distance((CellCoord Origin, int Croft, int Orientation)? l) =>
            l is { } v ? Math.Max(Math.Abs(v.Origin.X - city.Location.X), Math.Abs(v.Origin.Y - city.Location.Y)) : int.MaxValue;
        (CellCoord Origin, int Croft, int Orientation)? Street(int level)
        {
            var onStreet = LivingWorld.Simulation.Cities.Layout.LotPlanner.Find(ground, network, map, rules, options, profile, level, 0, out _);
            var viaPath = LivingWorld.Simulation.Cities.Layout.LotPlanner.FindViaPath(ground, network, map, rules, options, profile, level, 0, out _);
            return Distance(viaPath) < Distance(onStreet) ? viaPath : onStreet;
        }

        if (network.Count > 0)
            for (int level = 0; level < PlacementPolicy.StreetLevels; level++)
            {
                var lot = Street(level);
                if (lot is { Croft: > 0 } && level == 0 && Street(1) is { } bare && Distance(bare) + rules.CroftDetourCells < Distance(lot))
                    return (bare.Origin, bare.Croft);
                if (lot is { } found) return (found.Origin, found.Croft);
            }

        var shape = footprint.Select(c => c.Cell).ToList();
        var (door, facing) = LivingWorld.Simulation.Cities.Layout.LotGeometry.DoorOf(footprint);
        var doorstep = new CellCoord(door.X + facing.X, door.Y + facing.Y);
        // #659 (AD-421): no degrau com folga, a frente e o fundo (o vão entre fileiras) também
        var rows = LivingWorld.Simulation.Cities.Layout.LotGeometry.RowStrips([.. shape], [.. shape], facing, rules.EffectiveRowGap());
        for (int loose = 0; loose < 3; loose++)
        {
            // a mesma guarda do motor: a soleira no mapa (#214: com prédios em metros a busca chega à borda do mapa)
            var guard = loose < 2 && network.Count > 0 ? new GroundGuard(network.Set, ground.Passages, doorstep, map.Width, map.Height,
                    clearance: loose == 0 ? ground.Clearance : null, rows: loose == 0 ? rows : null)
                : network.Count > 0 && world.StreetsOn ? GroundGuard.DoorOnMap(doorstep, map.Width, map.Height) : null;
            var found = ReferenceScan(ground.Occupied, bounds, shape, map, loose, guard)
                ?? OverflowPlacer.ResolveOverflowPositionGiven(
                    ground.Occupied, bounds, building.Id, shape, map.Width, map.Height, 1, out _, PlacementPolicy.For(map, loose), guard);
            if (found is { } at) return (at, 0);
        }
        return null;
    }

    private static CellCoord? ReferenceScan(
        HashSet<CellCoord> occupied, CityBounds bounds, IReadOnlyList<CellCoord> shape, LivingWorld.Domain.Geography.Map.WorldMap map,
        int level, GroundGuard? guard)
    {
        int gap = level == 0 ? CityOccupancy.MinGap : 0;
        for (int y = bounds.Origin.Y; y < bounds.Origin.Y + bounds.Height; y++)
            for (int x = bounds.Origin.X; x < bounds.Origin.X + bounds.Width; x++)
            {
                var candidate = shape.Select(c => new CellCoord(c.X + x, c.Y + y)).ToList();
                bool touching = candidate.Any(c => Enumerable.Range(-gap, 2 * gap + 1)
                    .Any(dx => Enumerable.Range(-gap, 2 * gap + 1)
                        .Any(dy => occupied.Contains(new CellCoord(c.X + dx, c.Y + dy)))));
                bool onWater = level < 2 && candidate.Any(c => map.TryGetCell(c, out var cell) && cell.HasWater);
                var water = level < 2 ? map.Cells.Where(c => c.HasWater).Select(c => c.Coord).ToHashSet() : null;
                bool guarded = guard is null || guard.Allows(shape, new CellCoord(x, y), occupied, water);
                if (candidate.All(bounds.Contains) && !touching && !onWater && guarded)
                    return new CellCoord(x, y);
            }

        return null;
    }
}
