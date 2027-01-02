using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Crime.CrimeTestWorld;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#164: o ladrão e a família andam de verdade, o espólio de que se sabe é alvo, a casa violenta faz fugir e marca quem cresce nela,
/// o resgate se negocia, a gravidez de violência tem consequência e a bebida é um bem do mundo que traz briga.</summary>
public class ConductTests
{
    private const int Seeds = 20, Enough = 18; // o aceite da issue: ≥ 18 de 20 pares da mesma semente
    private static readonly int Hpd = Calendar.HoursPerDay;
    private static readonly Personality Hot = Personality.Create(50, 10, 10, 10, 50, 50, 50, 10, 90, 20).Value!;

    /// <summary>Uma vila com lado de verdade (o mapa comum destes testes tem 10 células).</summary>
    private static readonly LivingWorld.Domain.Geography.Map.WorldMap Wide = ScenarioRunner.InitialMap(1, 100);

    private static CrimeRules Rules(JourneyRules? journey = null, AftermathRules? aftermath = null) => CrimeRules.Default with
    {
        Court = null,
        Justice = new JusticeRules { WitnessSeeChance = 0, SleepingSeeChance = 0 },
        Journey = journey ?? new JourneyRules(),
        Aftermath = aftermath ?? new AftermathRules(),
    };

    private static Npc Kid(WorldState world, Household home, Npc? mother, Npc? father, int age, Sex sex = Sex.Female)
    {
        var kid = new Npc(world.NextNpcIdAndAdvance(), "c", sex, WorldDate.Epoch(Calendar).AddYears(-age), new CultureId(1), home.Location,
            mother?.Id, father?.Id, household: home.Id, health: 100, personality: Average, profession: new ProfessionType(1), currentLocation: home.Location);
        world.AddNpc(kid);
        home.AddMember(kid.Id);
        return kid;
    }

    private static void Wed(Npc a, Npc b) { a.Marry(b.Id); b.Marry(a.Id); a.SetUnion(new UnionState()); b.SetUnion(new UnionState()); }

    /// <summary>Entrega os eventos do crime até <paramref name="hours"/> à frente, na ordem e no instante de cada um.</summary>
    private static void Run(WorldState world, IWorldEventSink sink, long hours, bool daily = false, Func<bool>? until = null)
    {
        var system = new CrimeSystem();
        long end = world.CurrentDate.TotalHours + hours;
        while (world.CurrentDate.TotalHours < end && until?.Invoke() != true)
        {
            var hour = world.CurrentDate;
            for (int guard = 0; guard < 1000; guard++)
            {
                var due = world.Scheduler.Snapshot().Where(e => e.SystemName == CrimeSystem.SystemName && e.TargetTick <= world.CurrentDate.TotalHours)
                    .OrderBy(e => e.TargetMs).ThenBy(e => e.Id).FirstOrDefault();
                if (due is null) break;
                world.Scheduler.Cancel(due.Id);
                if (due.TargetMs > world.CurrentDate.TotalMilliseconds) world.CurrentDate = world.CurrentDate.AddMilliseconds(due.TargetMs - world.CurrentDate.TotalMilliseconds);
                system.HandleEvent(world, Ctx(world, sink), due);
            }
            world.CurrentDate = hour; // o instante do evento é dentro da hora
            world.CurrentDate = world.CurrentDate.AddHours(1);
            if (daily && world.CurrentDate.TotalHours % Hpd == 0) system.Tick(world, Ctx(world, sink));
        }
    }

    // --- o ladrão anda ---

    [Fact]
    public void A_thief_walks_to_the_house_the_time_is_recorded_and_the_way_makes_them_suspected_more_often()
    {
        (bool Accused, long Walked, long Seen) Steal(ulong seed, JourneyRules? journey)
        {
            var world = New(crime: Rules() with { Journey = journey }, seed: seed, map: Wide);
            var thief = Add(world, Criminal, at: Here);
            Home(world, Here, thief);
            var there = new CellCoord(30, 1);
            var victim = Add(world, Average, wallet: 200, at: new CellCoord(60, 60));
            Home(world, there, victim);
            for (int i = 0; i < 8; i++) Add(world, Average, at: new CellCoord(5 + 2 * i, 2)); // gente na rua, longe da casa
            long coin = Coin(world);
            var sink = new Sink();
            var target = new TheftTarget(TheftTargetKind.House, victim, world.FindHousehold(victim.Household!.Value), null, 0, 0, 50, 50, there);
            Assert.True(TheftTrip.Go(world, Ctx(world, sink), thief, TheftMotive.Opportunity, target, world.Rng.OneShot("go")));
            if (journey is not null)
            {
                Assert.Empty(sink.Of(WorldEventKind.TheftCommitted)); // ainda a caminho
                Assert.Equal((ActionType.Travel, there), (thief.CurrentAction, thief.TravelLegTo));
            }
            Run(world, sink, 6);
            Assert.Equal(coin, Coin(world));
            var f = Assert.Single(sink.Of(WorldEventKind.TheftCommitted)).Payload.Split('|');
            if (journey is null) { Assert.Equal(10, f.Length); return (world.Crime!.Cases.Any(c => c.Accused == thief.Id.Value), 0, 0); }
            Assert.Equal(there, thief.CurrentLocation);
            Assert.Null(world.Crime!.Errands);
            return (world.Crime.Cases.Any(c => c.Accused == thief.Id.Value), long.Parse(f[10]), long.Parse(f[11]));
        }

        int walked = 0, abstractly = 0;
        for (ulong s = 1; s <= Seeds; s++)
        {
            var real = Steal(s, new JourneyRules());
            Assert.True(real.Walked > 0, "o caminho não foi medido");
            if (real.Accused) walked++;
            if (Steal(s, null).Accused) abstractly++;
        }
        Assert.True(walked > abstractly, $"suspeito com caminho em {walked}, sem caminho em {abstractly} de {Seeds}");
        Assert.True(walked >= Seeds / 2, $"visto por oito pessoas na rua e suspeito só em {walked} de {Seeds}");
    }

    [Fact]
    public void A_thief_who_arrives_and_finds_nothing_takes_nothing_and_goes_back_to_the_routine()
    {
        var world = New(crime: Rules());
        var thief = Add(world, Criminal);
        Home(world, Here, thief);
        var there = new CellCoord(20, 1);
        var victim = Add(world, Average, wallet: 200, at: new CellCoord(60, 60));
        var home = Home(world, there, victim);
        var sink = new Sink();
        TheftTrip.Go(world, Ctx(world, sink), thief, TheftMotive.Opportunity,
            new TheftTarget(TheftTargetKind.House, victim, home, null, 0, 0, 50, 50, there), world.Rng.OneShot("go"));
        Assert.True(victim.TryDebitWallet(new Money(200)).IsSuccess); // gastou enquanto ele andava
        Run(world, sink, 6);
        Assert.Empty(sink.Of(WorldEventKind.TheftCommitted));
        Assert.Null(world.Crime!.Errands);
        Assert.Equal(ActionType.Idle, thief.CurrentAction);
    }

    [Fact]
    public void The_walk_survives_a_snapshot_and_an_idle_world_keeps_no_trace_of_it()
    {
        var world = New(crime: Rules());
        Assert.DoesNotContain("Errands", WorldSnapshot.Serialize(world));
        var thief = Add(world, Criminal);
        Home(world, Here, thief);
        var there = new CellCoord(20, 1);
        var victim = Add(world, Average, wallet: 200, at: there);
        TheftTrip.Go(world, Ctx(world), thief, TheftMotive.Hunger,
            new TheftTarget(TheftTargetKind.House, victim, Home(world, there, victim), null, 0, 0, 50, 50, there), world.Rng.OneShot("go"));
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
        Assert.Equal(there.X, restored.Crime!.ErrandOf(thief.Id.Value)!.ToX);
    }

    // --- o espólio de que se sabe e a peça de outra casa ---

    [Fact]
    public void Goods_left_on_the_ground_are_stolen_sooner_when_someone_knows_of_them()
    {
        long? HoursToTheft(ulong seed, bool known)
        {
            var (world, _) = ScenarioRunner.Create(seed, costWeights: ScenarioRunner.RegionalCostWeights, inventionRules: ScenarioRunner.DefaultInventionRules,
                theftRules: TheftRules.Default with { OpportunityPerYear = 40 },
                crimeRules: Rules(new JourneyRules { KnownLeavings = known, MaxTheftHours = 12 }));
            var sink = new Sink();
            var dead = world.Npcs.Where(n => n.IsAlive && n.Household is not null && n.AgeYears(world.CurrentDate) >= 20).OrderBy(n => n.Id.Value).First();
            var at = new CellCoord(dead.CurrentLocation.X + 3, dead.CurrentLocation.Y);
            world.Invention!.Carry(dead.Id.Value, world.EconomyRules.FoodResourceId, 3);
            dead.MoveTo(at, world.CurrentDate.TotalHours);
            NpcDeath.Apply(world, Ctx(world, sink), dead, WorldEventKind.Accident);
            var leaving = Assert.Single(world.Invention.Leavings!);
            // quem mora perto e furta quando pode; sabe do que ficou no chão só no braço em que se sabe
            var near = new CellCoord(at.X + 8, at.Y + 8);
            var thief = new Npc(world.NextNpcIdAndAdvance(), "Rui", Sex.Male, world.CurrentDate.AddYears(-25), new CultureId(1), near, null, null,
                household: null, health: 100, personality: Criminal, profession: new ProfessionType(1), currentLocation: near, city: dead.City);
            world.AddNpc(thief);
            Home(world, near, thief).JoinCity(dead.City);
            KnownLeavings.Learn(world, leaving.Id, thief.Id.Value);
            long start = world.CurrentDate.TotalHours;
            Run(world, sink, 40 * Hpd, daily: true, until: () => sink.Of(WorldEventKind.TheftCommitted).Any(e => e.Payload.Contains("|espolio|")));
            return sink.Of(WorldEventKind.TheftCommitted).FirstOrDefault(e => e.Payload.Contains("|espolio|"))?.Tick - start;
        }

        int sooner = Enumerable.Range(1, Seeds).Count(s => HoursToTheft((ulong)s, true) is { } with && (HoursToTheft((ulong)s, false) is not { } without || with < without));
        Assert.True(sooner >= Enough, $"furtado antes quando se sabia em {sooner} de {Seeds}");
    }

    [Fact]
    public void A_crafted_piece_of_another_house_is_carried_off_and_changes_hands_only_with_the_rule()
    {
        long Owner(ulong seed, bool crafted, out long robbed, out long thiefHouse, out string good)
        {
            var world = New(crime: Rules(new JourneyRules { CraftedItems = crafted }), seed: seed);
            world.UseInvention(ScenarioRunner.DefaultInventionRules);
            var thief = Add(world, Criminal);
            thiefHouse = Home(world, Here, thief).Id.Value;
            var keeper = Add(world, Average, at: new CellCoord(6, 6));
            robbed = Home(world, new CellCoord(6, 6), keeper).Id.Value;
            world.Invention!.Items.Add(new CraftedItem(world.Invention.NextItemId++, 1, robbed, thief.City, 0, long.MaxValue, 1000));
            var sink = new Sink();
            if (Theft.FindTarget(world, thief, TheftMotive.Opportunity, rng: world.Rng.OneShot("alvo")) is { } target)
                TheftTrip.Go(world, Ctx(world, sink), thief, TheftMotive.Opportunity, target, world.Rng.OneShot("go"));
            Run(world, sink, 6);
            good = sink.Of(WorldEventKind.TheftCommitted).Select(e => e.Payload.Split('|')).Where(f => f[7] == "levou").Select(f => f[2] + "/" + f[4]).FirstOrDefault() ?? "";
            return Assert.Single(world.Invention.Items).HouseholdId;
        }

        int taken = 0;
        for (ulong s = 1; s <= Seeds; s++)
        {
            long owner = Owner(s, true, out long robbed, out long thiefHouse, out string good);
            Assert.Equal(good == "peca/peca" ? thiefHouse : robbed, owner);
            if (owner == thiefHouse) taken++;
            Assert.Equal(Owner(s, false, out robbed, out _, out good), robbed);
            Assert.Equal("", good);
        }
        Assert.True(taken > 0, "nenhuma peça foi levada");
    }

    [Fact]
    public void A_tame_animal_in_the_pen_of_another_house_is_led_away_only_with_the_rule()
    {
        (bool Taken, string Good, long Value) Steal(ulong seed, bool livestock, short trained = 1000, long holder = -1)
        {
            var world = New(crime: Rules(new JourneyRules { Livestock = livestock }), seed: seed);
            world.UseInvention(ScenarioRunner.DefaultInventionRules with { Haul = new LivingWorld.Domain.Invention.HaulRules() });
            var thief = Add(world, Criminal);
            long pen = Home(world, Here, thief).Id.Value;
            long robbed = Home(world, new CellCoord(6, 6), Add(world, Average, at: new CellCoord(6, 6))).Id.Value;
            world.Invention!.Herd = [new LivingWorld.Domain.Invention.DraftAnimal(1, world.InventionRules!.Haul!.Animals[0].Id, robbed, thief.City, -2000 * Hpd, true, trained, 1000, HolderId: holder)];
            world.Invention.TouchHerd();
            var sink = new Sink();
            if (Theft.FindTarget(world, thief, TheftMotive.Opportunity, rng: world.Rng.OneShot("alvo")) is { } target)
                TheftTrip.Go(world, Ctx(world, sink), thief, TheftMotive.Opportunity, target, world.Rng.OneShot("go"));
            Run(world, sink, 6);
            var done = sink.Of(WorldEventKind.TheftCommitted).Select(e => e.Payload.Split('|')).FirstOrDefault(f => f[7] == "levou");
            return (Assert.Single(world.Invention.Herd!).HouseholdId == pen, done is null ? "" : done[2] + "/" + done[4], done is null ? 0 : long.Parse(done[6]));
        }

        int taken = 0;
        for (ulong s = 1; s <= Seeds; s++)
        {
            var with = Steal(s, true);
            Assert.Equal(with.Good == "animal/animal", with.Taken);
            if (with.Taken) { taken++; Assert.True(with.Value > 1, "vale o preço de venda"); }
            Assert.False(Steal(s, false).Taken);
            Assert.False(Steal(s, true, trained: 0).Taken, "o que não obedece não sai do curral");
            Assert.False(Steal(s, true, holder: 999).Taken, "o que está com alguém não está no curral");
        }
        Assert.True(taken > 0, "nenhum animal foi levado");
    }

    // --- a busca a pé ---

    [Fact]
    public void A_captive_held_close_to_home_is_found_sooner_than_one_held_across_town()
    {
        int DaysToFind(ulong seed, bool near)
        {
            var world = New(crime: Rules(new JourneyRules { SearchHoursPerDay = 1, SpotChance = 1 }) with
            {
                Kidnapping = new KidnappingRules { EscapePerDay = 0, MaxHoldDays = 200, KillAtEndChance = 0 },
            }, seed: seed, map: Wide);
            var close = new CellCoord(3, 1);
            var far = new CellCoord(60, 1);
            var captor = Add(world, Average, at: near ? close : far);
            Home(world, near ? close : far, captor);
            var father = Add(world, Average);
            var home = Home(world, Here, father);
            var kid = Kid(world, home, null, father, 10);
            for (int i = 0; i < 28; i++) { var at = new CellCoord(5 + 2 * i, 1); Home(world, at, Add(world, Average, at: at)); }
            var sink = new Sink();
            Kidnapping.Abduct(world, Ctx(world, sink), captor, kid, "vinganca", 0, world.Rng.OneShot("k"));
            Run(world, sink, 60 * Hpd, daily: true, until: () =>
            {
                long now = world.CurrentDate.TotalHours; // ninguém come nem dorme aqui: só a busca importa
                father.SetHunger(100, now); father.SetThirst(100, now); father.SetSleep(100, now);
                kid.SetHunger(100, now); kid.SetThirst(100, now);
                return sink.Of(WorldEventKind.KidnappingEnded).Any();
            });
            var end = Assert.Single(sink.Of(WorldEventKind.KidnappingEnded)).Payload.Split('|');
            Assert.Equal("achada", end[2]);
            Assert.Equal(home.Location, kid.CurrentLocation);
            return int.Parse(end[3]);
        }

        int sooner = Enumerable.Range(1, Seeds).Count(s => DaysToFind((ulong)s, near: true) < DaysToFind((ulong)s, near: false));
        Assert.True(sooner >= Enough, $"o cativo de perto foi achado antes em {sooner} de {Seeds}");
    }

    // --- o resgate conversado ---

    [Fact]
    public void A_poor_family_settles_for_less_after_days_of_talk_and_no_coin_is_created()
    {
        (string Outcome, long Paid) End(RansomTalksRules? talks)
        {
            var world = New(crime: Rules(new JourneyRules { SpotChance = 0 }) with
            {
                RansomTalks = talks,
                Kidnapping = new KidnappingRules { RansomPayPerDay = 1, EscapePerDay = 0, SearchFindPerDay = 0, MaxHoldDays = 30, KillAtEndChance = 0 },
            });
            var captor = Add(world, Average, at: new CellCoord(6, 6));
            Home(world, new CellCoord(6, 6), captor);
            var father = Add(world, Average, wallet: 60); // não tem os 100 pedidos
            var kid = Kid(world, Home(world, Here, father), null, father, 10);
            long coin = Coin(world);
            var sink = new Sink();
            Kidnapping.Abduct(world, Ctx(world, sink), captor, kid, "resgate", 100, world.Rng.OneShot("k"));
            for (int day = 1; day <= 40 && world.Crime!.Captives is not null; day++)
            {
                world.CurrentDate = world.CurrentDate.AddHours(Hpd);
                Kidnapping.Daily(world, Ctx(world, sink), day);
            }
            Assert.Equal(coin, Coin(world));
            var f = Assert.Single(sink.Of(WorldEventKind.KidnappingEnded)).Payload.Split('|');
            return (f[2], long.Parse(f[4]));
        }

        var settled = End(new RansomTalksRules { BrokerPerDay = 0 });
        Assert.Equal("resgate", settled.Outcome);
        Assert.InRange(settled.Paid, 40, 60);
        Assert.Equal(("soltura", 0L), End(null)); // o tudo ou nada de antes
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o fundador de id 0 também serve de ponte
    public void A_trusted_go_between_brings_the_ask_down_faster_and_keeps_a_share_of_what_was_paid(bool founder)
    {
        var world = New(crime: Rules(new JourneyRules { SpotChance = 0 }) with
        {
            RansomTalks = new RansomTalksRules { BrokerPerDay = 1, BrokerShare = 0.1 },
            Kidnapping = new KidnappingRules { RansomPayPerDay = 1, RansomDemandAfterDays = 1, EscapePerDay = 0, SearchFindPerDay = 0 },
        });
        var first = founder ? Add(world, Average) : null;
        Assert.True(first is null || first.Id.Value == 0);
        var captor = Add(world, Average, at: new CellCoord(6, 6));
        Home(world, new CellCoord(6, 6), captor);
        var father = Add(world, Average, wallet: 500);
        var kid = Kid(world, Home(world, Here, father), null, father, 10);
        var friend = first ?? Add(world, Average);
        world.GetOrCreateRelationship(new RelationshipKey(captor.Id, friend.Id), 0);
        var trust = world.GetOrCreateRelationship(new RelationshipKey(father.Id, friend.Id), 0);
        for (int i = 0; i < 40; i++) trust.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        Assert.True(trust.Trust >= 40, $"confiança {trust.Trust}");
        long coin = Coin(world);
        var sink = new Sink();
        Kidnapping.Abduct(world, Ctx(world, sink), captor, kid, "resgate", 100, world.Rng.OneShot("k"));
        for (int day = 1; day <= 5 && world.Crime!.Captives is not null; day++)
        {
            world.CurrentDate = world.CurrentDate.AddHours(Hpd);
            Kidnapping.Daily(world, Ctx(world, sink), day);
        }
        var evt = Assert.Single(sink.Of(WorldEventKind.KidnappingEnded));
        var f = evt.Payload.Split('|');
        Assert.Equal(("resgate", "100", friend.Id.Value.ToString()), (f[2], f[6], f[7]));
        Assert.Equal((long)(long.Parse(f[4]) * 0.1), friend.Wallet.Amount);
        Assert.Equal(coin, Coin(world));
        Assert.Contains("fazendo a ponte", CrimeEventNarrator.Describe(world, evt));
    }

    // --- a casa violenta ---

    [Fact]
    public void Some_children_flee_a_violent_home_to_kin_within_the_ceiling_and_nobody_flees_a_peaceful_one()
    {
        const int homes = 200;
        var rules = new AftermathRules();
        int fled = 0;
        for (ulong s = 1; s <= homes; s++)
        {
            var world = New(crime: Rules(aftermath: rules), seed: s);
            var father = Add(world, Hot);
            var home = Home(world, Here, father);
            var kid = Kid(world, home, null, father, 12);
            var aunt = new CellCoord(4, 4);
            var grandmother = Add(world, Average, at: aunt, sex: Sex.Female, age: 60);
            var shelter = Home(world, aunt, grandmother);
            var tie = world.GetOrCreateRelationship(new RelationshipKey(kid.Id, grandmother.Id), 0);
            for (int i = 0; i < 40; i++) tie.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            var sink = new Sink();
            DomesticViolence.Assault(world, Ctx(world, sink), father, kid, "temperamento", world.Rng.OneShot("d"));
            if (!kid.IsAlive) continue;
            if (!sink.Of(WorldEventKind.FledHome).Any()) { Assert.Equal(home.Id, kid.Household); continue; }
            fled++;
            Assert.Equal(shelter.Id, kid.Household);
            Assert.DoesNotContain(kid.Id, home.Members);
            Assert.Contains("foi morar com", CrimeEventNarrator.Describe(world, sink.Of(WorldEventKind.FledHome).Single()));
        }
        Assert.InRange(fled / (double)homes, 0.02, rules.FleeMaxChance);

        // sem agressão ninguém foge: a casa pacífica passa dez anos inteira
        var quiet = New(crime: Rules() with { Domestic = null });
        var parent = Add(quiet, Average);
        Kid(quiet, Home(quiet, Here, parent), null, parent, 12);
        var log = new Sink();
        Run(quiet, log, 360L * Hpd, daily: true);
        Assert.Empty(log.Of(WorldEventKind.FledHome));
    }

    [Fact]
    public void Someone_who_grew_up_beaten_assaults_more_as_an_adult_than_the_same_person_from_a_quiet_home()
    {
        int Assaults(ulong seed, bool violentHome)
        {
            var world = New(theft: TheftRules.Disabled, crime: Rules() with
            {
                Domestic = null,
                Kidnapping = null,
                SexualViolence = null,
                Violence = new ViolenceRules { QuarrelPerYear = 0.1, GrudgeFightPerYear = 0, LethalChance = 0, HarmMean = 1 }, // longe do teto de uma briga por dia
            }, seed: seed);
            var grown = new List<Npc>();
            for (int i = 0; i < 12; i++) grown.Add(Add(world, Hot));
            var others = Enumerable.Range(0, 12).Select(_ => Add(world, Honest)).ToList();
            for (int i = 0; i < 12; i++) world.GetOrCreateRelationship(new RelationshipKey(grown[i].Id, others[i].Id), 0);
            if (violentHome) foreach (var g in grown) world.Crime!.AddMark(g.Id.Value, 100);
            var sink = new Sink();
            Run(world, sink, 720L * Hpd, daily: true);
            return sink.Of(WorldEventKind.Assault).Count(e => grown.Any(g => e.Payload.StartsWith($"{g.Id.Value}|", StringComparison.Ordinal)));
        }

        int more = Enumerable.Range(1, Seeds).Count(s => Assaults((ulong)s, true) > Assaults((ulong)s, false));
        Assert.True(more >= Enough, $"mais agressões de quem cresceu apanhando em {more} de {Seeds}");
    }

    [Fact]
    public void A_child_who_is_beaten_and_one_who_sees_it_keep_the_mark_and_it_only_weighs_on_the_adult()
    {
        var world = New(crime: Rules(aftermath: new AftermathRules { FleeChance = 0 }));
        var father = Add(world, Hot);
        var home = Home(world, Here, father);
        var beaten = Kid(world, home, null, father, 10);
        var witness = Kid(world, home, null, father, 8);
        DomesticViolence.Assault(world, Ctx(world), father, beaten, "temperamento", world.Rng.OneShot("d"));
        Assert.Equal((20, 10), ((int)world.Crime!.MarkOf(beaten.Id.Value), (int)world.Crime.MarkOf(witness.Id.Value)));
        Assert.Equal(1.0, Violence.Nurture(world, beaten, 0));
        world.CurrentDate = world.CurrentDate.AddYears(15);
        Assert.Equal(1.2, Violence.Nurture(world, beaten, world.CurrentDate.TotalHours), 6);
    }

    // --- a gravidez que veio de violência (só estado e consequência) ---

    [Fact]
    public void A_child_the_mother_does_not_accept_goes_to_another_house_and_without_one_stays()
    {
        (string Decision, bool Moved, Npc Child) Decide(double reject, bool otherHouse)
        {
            var world = New(crime: Rules(aftermath: new AftermathRules { RejectChance = reject, ShameNorm = 1 }));
            var offender = Add(world, Hot);
            var mother = Add(world, Hot, sex: Sex.Female);
            var home = Home(world, Here, mother);
            if (otherHouse) Home(world, new CellCoord(5, 5), Add(world, Honest, wallet: 500, at: new CellCoord(5, 5), sex: Sex.Female));
            var child = Kid(world, home, mother, offender, 3);
            world.Crime!.Unwanted = [new UnwantedConception { Mother = mother.Id.Value, Father = offender.Id.Value }];
            var sink = new Sink();
            UnwantedPregnancies.OnBirth(world, Ctx(world, sink), $"{child.Id.Value}|{mother.Id.Value}|{offender.Id.Value}");
            Run(world, sink, 12 * Hpd);
            var evt = Assert.Single(sink.Of(WorldEventKind.UnwantedChild));
            Assert.Null(world.Crime.Unwanted);
            Assert.True(child.IsAlive && child.Household is not null);
            return (evt.Payload.Split('|')[2], child.Household != home.Id, child);
        }

        Assert.Equal(("aceita", false), (Decide(0, true).Decision, Decide(0, true).Moved));
        Assert.Equal(("entregue", true), (Decide(1, true).Decision, Decide(1, true).Moved));
        Assert.Equal(("sem-quem-acolha", false), (Decide(1, false).Decision, Decide(1, false).Moved));
    }

    /// <summary>#923: quem o jogador conduz não entrega um filho por decisão do motor: a criança fica, e a pendência acaba.</summary>
    [Fact]
    public void The_engine_never_gives_away_the_child_of_a_mother_who_is_being_played()
    {
        var world = New(crime: Rules(aftermath: new AftermathRules { RejectChance = 1, ShameNorm = 1 }));
        var offender = Add(world, Hot);
        var mother = Add(world, Hot, sex: Sex.Female);
        var home = Home(world, Here, mother);
        Home(world, new CellCoord(5, 5), Add(world, Honest, wallet: 500, at: new CellCoord(5, 5), sex: Sex.Female));
        var child = Kid(world, home, mother, offender, 3);
        world.Crime!.Unwanted = [new UnwantedConception { Mother = mother.Id.Value, Father = offender.Id.Value }];
        var sink = new Sink();
        UnwantedPregnancies.OnBirth(world, Ctx(world, sink), $"{child.Id.Value}|{mother.Id.Value}|{offender.Id.Value}");
        Assert.True(mother.Incarnate("p").IsSuccess);
        Run(world, sink, 12 * Hpd);
        Assert.Empty(sink.Of(WorldEventKind.UnwantedChild));
        Assert.Null(world.Crime.Unwanted);
        Assert.Equal(home.Id, child.Household);
    }

    /// <summary>#165: quem está preso ou foi levado não está em casa para receber ninguém: nem a criança entregue, nem quem foge de apanhar.</summary>
    [Theory]
    [InlineData("livre", true)]
    [InlineData("preso", false)]
    [InlineData("levado", false)]
    [InlineData("jogador", false)] // receber alguém na casa de quem joga é decisão dele
    [InlineData("em chamas", false)] // #1338: ninguém é recebido numa casa que pega fogo
    [InlineData("casa do jogador", false)] // também quando quem abriria a porta é outro da casa
    public void Only_someone_who_is_at_large_takes_in_a_child_or_shelters_who_flees(string host, bool takesIn)
    {
        WorldState World(AftermathRules rules, ulong seed, out Npc parent, out Npc aunt, out Household shelter)
        {
            var world = New(crime: Rules(aftermath: rules) with { Court = new CourtRules() }, seed: seed);
            parent = Add(world, Hot, sex: Sex.Female);
            aunt = Add(world, Honest, wallet: 500, at: new CellCoord(5, 5), sex: Sex.Female, age: 60);
            shelter = Home(world, new CellCoord(5, 5), aunt);
            if (host == "preso") CourtCustody.Put(world, aunt, CustodyKind.Sentence, 0, Here, null, 0);
            if (host == "levado") world.Crime!.Captives = [new Captivity { Victim = aunt.Id.Value, Offender = parent.Id.Value }];
            if (host == "em chamas")
            {
                shelter.LiveIn(new BuildingId(7));
                world.UseFire(new LivingWorld.Domain.Fire.FireRules { Causes = [] });
                world.Fire!.Active.Add(new LivingWorld.Simulation.Fire.ActiveFire { Id = 1, Kind = LivingWorld.Simulation.Fire.FireTarget.Building, Target = 7 });
            }
            if (host == "jogador") Assert.True(aunt.Incarnate("p").IsSuccess);
            if (host == "casa do jogador")
            {
                var player = Add(world, Average, at: new CellCoord(5, 5));
                player.JoinHousehold(shelter.Id);
                shelter.AddMember(player.Id);
                Assert.True(player.Incarnate("p").IsSuccess);
            }
            Assert.Equal(host is "preso" or "levado", world.IsHeld(aunt.Id));
            return world;
        }

        var given = World(new AftermathRules { RejectChance = 1, ShameNorm = 1 }, 1, out var mother, out _, out var taker);
        var offender = Add(given, Hot);
        var own = Home(given, Here, mother);
        var child = Kid(given, own, mother, offender, 3);
        given.Crime!.Unwanted = [new UnwantedConception { Mother = mother.Id.Value, Father = offender.Id.Value, Child = child.Id.Value }];
        var sink = new Sink();
        UnwantedPregnancies.Decide(given, Ctx(given, sink), mother, child, again: true);
        Assert.Equal(takesIn ? "entregue" : "sem-quem-acolha", sink.Of(WorldEventKind.UnwantedChild).Single().Payload.Split('|')[2]);
        Assert.Equal(takesIn ? taker.Id : own.Id, child.Household);

        int fled = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var world = World(new AftermathRules { FleeChance = 1, FleeMaxChance = 1 }, seed, out var father, out var aunt, out var shelter);
            var kid = Kid(world, Home(world, Here, father), null, father, 12);
            var tie = world.GetOrCreateRelationship(new RelationshipKey(kid.Id, aunt.Id), 0);
            for (int i = 0; i < 40; i++) tie.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            HomeFlight.Consider(world, Ctx(world, new Sink()), father, kid, "filho", 50, repeated: true, world.Rng.OneShot("f"));
            if (kid.Household == shelter.Id) fled++;
        }
        Assert.Equal(takesIn ? 20 : 0, fled);
    }

    /// <summary>A pergunta "é parente?" da denúncia, sem montar a lista, responde o mesmo que a lista dos parentes vivos.</summary>
    [Fact]
    public void Asking_if_someone_is_kin_agrees_with_the_list_of_living_kin()
    {
        var (world, clock) = ScenarioRunner.Create(3);
        clock.Run(world, 2 * world.Calendar.HoursPerYear);
        var people = world.Npcs.ToList();
        int kin = 0;
        foreach (var one in people)
        {
            var list = Violence.KinOf(world, one).Select(n => n.Id).ToHashSet();
            kin += list.Count;
            Assert.All(people, other => Assert.Equal(list.Contains(other.Id), Violence.IsKin(one, other)));
        }
        Assert.True(kin > 50, $"só {kin} parentescos: nada foi medido");
    }

    /// <summary>#164: o crime, a busca e a taverna passam pela mesma porta: quem está de cama, o idoso que depende de cuidado e a parida no resguardo não saem.</summary>
    [Fact]
    public void Nobody_bedridden_dependent_or_lying_in_sets_out_on_foot()
    {
        bool Leaves(Action<WorldState, Npc>? state, int age = 25)
        {
            var world = New(crime: Rules());
            Assert.NotNull(LivingWorld.Simulation.Population.Family.HouseholdCare.Rules(world));
            world.CurrentDate = world.CurrentDate.AddHours(100 * Hpd);
            var thief = Add(world, Criminal, sex: Sex.Female, age: age);
            Home(world, Here, thief);
            var there = new CellCoord(6, 1);
            var victim = Add(world, Average, wallet: 200, at: there);
            var home = Home(world, there, victim);
            state?.Invoke(world, thief);
            bool went = TheftTrip.Go(world, Ctx(world, new Sink()), thief, TheftMotive.Opportunity,
                new TheftTarget(TheftTargetKind.House, victim, home, null, 0, 0, 50, 50, there), world.Rng.OneShot("go"));
            Assert.Equal(went, thief.CurrentAction == ActionType.Travel);
            return went;
        }

        void Elder(WorldState w, Npc n, bool dependent) => w.HouseholdCareBook.EnsureElder(n.Id.Value, w.CurrentDate.TotalHours).Dependent = dependent;
        void Birth(WorldState w, Npc n, int daysAgo)
        {
            w.HouseholdCareBook.EnsureMother(n.Id.Value);
            n.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(LastBirthTick: w.CurrentDate.TotalHours - daysAgo * Hpd));
        }

        Assert.True(Leaves(null));
        Assert.False(Leaves((w, n) => w.AddInfection(new LivingWorld.Domain.Health.Infection(n.Id, 1, w.CurrentDate.TotalHours + 500) { Symptomatic = true, Bedridden = true })));
        Assert.True(Leaves((w, n) => Elder(w, n, dependent: false), age: 70));
        Assert.False(Leaves((w, n) => Elder(w, n, dependent: true), age: 70));
        Assert.True(Leaves((w, n) => Birth(w, n, 90)));
        Assert.False(Leaves((w, n) => Birth(w, n, 1)));
    }

    /// <summary>#201: quem sai a pé com uma pequena que ficaria só leva-a no colo, e ela chega com quem a leva; à taverna ninguém vai deixando-a nem a levando.</summary>
    [Fact]
    public void Whoever_sets_out_takes_the_small_child_that_would_be_left_alone_and_nobody_goes_drinking_with_one()
    {
        (WorldState World, Npc Thief, Npc Child, Household There) Village()
        {
            var (world, _) = ScenarioRunner.Create(3, initialPopulation: 0);
            var thief = Add(world, Average, sex: Sex.Female);
            var home = Home(world, Here, thief);
            var child = Kid(world, home, thief, null, 1);
            child.SetBody(0.7, 8, 2);
            child.SetHunger(5, world.CurrentDate.TotalHours); // com fome: só, corre risco
            var there = new CellCoord(6, 1);
            return (world, thief, child, Home(world, there, Add(world, Average, wallet: 200, at: there)));
        }

        var (world, thief, child, target) = Village();
        Assert.True(LivingWorld.Simulation.Population.Family.ChildCare.WouldBeAlone(world, thief));
        Assert.True(TheftTrip.Go(world, Ctx(world, new Sink()), thief, TheftMotive.Opportunity,
            new TheftTarget(TheftTargetKind.House, world.FindNpc(target.Head)!, target, null, 0, 0, 50, 50, target.Location), world.Rng.OneShot("go")));
        Assert.Equal(thief.Id.Value, child.CarriedBy);
        var errand = world.Crime!.ErrandOf(thief.Id.Value)!;
        Errands.OnEvent(world, Ctx(world, new Sink()), thief, errand.DepartMs.ToString(System.Globalization.CultureInfo.InvariantCulture), world.Rng.OneShot("a"));
        Assert.Equal(target.Location, thief.CurrentLocation);
        Assert.Equal(target.Location, child.CurrentLocation);

        var (village, drinker, baby, _) = Village();
        village.CrimeRules = village.CrimeRules! with { Drink = new DrinkRules { ResourceId = 1, VenueLocationTypeIds = [1], KeepCoin = 0 } };
        drinker.CreditWallet(new Money(100));
        var tavern = Shop(village, 1, new CellCoord(5, 5), new() { [1] = 10 });
        Tavern.Leave(village, Ctx(village, new Sink()), drinker, tavern.Id.Value);
        Assert.Null(village.Crime!.ErrandOf(drinker.Id.Value));
        baby.SetCarriedBy(null);
        Home(village, Here, Add(village, Average)); // e com outro adulto em casa, vai
        village.FindHousehold(drinker.Household!.Value)!.AddMember(village.Npcs[^1].Id);
        village.Npcs[^1].JoinHousehold(drinker.Household.Value);
        Tavern.Leave(village, Ctx(village, new Sink()), drinker, tavern.Id.Value);
        Assert.NotNull(village.Crime.ErrandOf(drinker.Id.Value));
    }

    /// <summary>O corpo que caiu, foi agarrado ou desmaiou no caminho não chega: a ida acaba onde ele está.</summary>
    [Fact]
    public void Whoever_is_stopped_on_the_way_does_not_arrive()
    {
        var world = New(crime: Rules());
        var thief = Add(world, Criminal);
        Home(world, Here, thief);
        var there = new CellCoord(6, 1);
        var home = Home(world, there, Add(world, Average, wallet: 200, at: there));
        var ctx = Ctx(world, new Sink());
        Assert.True(TheftTrip.Go(world, ctx, thief, TheftMotive.Opportunity,
            new TheftTarget(TheftTargetKind.House, world.FindNpc(home.Head)!, home, null, 0, 0, 50, 50, there), world.Rng.OneShot("go")));
        long departed = world.Crime!.ErrandOf(thief.Id.Value)!.DepartMs;
        thief.SetCurrentAction(ActionType.Idle, ctx.CurrentTick); // algo tirou o corpo da viagem
        Errands.OnEvent(world, ctx, thief, departed.ToString(System.Globalization.CultureInfo.InvariantCulture), world.Rng.OneShot("a"));
        Assert.Equal(Here, thief.CurrentLocation);
        Assert.Null(world.Crime.ErrandOf(thief.Id.Value));
    }

    /// <summary>A ida de quem um jogador assumiu acaba na hora dela, mesmo que ele já tenha soltado o corpo quando a rotina olhar.</summary>
    [Fact]
    public void An_errand_ends_on_time_when_a_player_holds_the_body()
    {
        var world = New(crime: Rules());
        var thief = Add(world, Criminal);
        Home(world, Here, thief);
        var there = new CellCoord(6, 1);
        var home = Home(world, there, Add(world, Average, wallet: 200, at: there));
        var sink = new Sink();
        Assert.True(TheftTrip.Go(world, Ctx(world, sink), thief, TheftMotive.Opportunity,
            new TheftTarget(TheftTargetKind.House, world.FindNpc(home.Head)!, home, null, 0, 0, 50, 50, there), world.Rng.OneShot("go")));
        Assert.True(thief.Incarnate("p").IsSuccess);
        Run(world, sink, 6);
        Assert.Null(world.Crime!.Errands);
        Assert.Empty(sink.Of(WorldEventKind.TheftCommitted));
    }

    /// <summary>Quem tem sede e chega a pé leva os mesmos dias de água que planejou, e não as poucas unidades de um bem qualquer.</summary>
    [Fact]
    public void The_thirsty_thief_who_walks_carries_off_what_was_planned()
    {
        var world = New(crime: Rules());
        var water = new ResourceType(world.EconomyRules.WaterResourceId);
        var thief = Add(world, Criminal);
        var home = Home(world, Here, thief);
        for (int i = 0; i < 4; i++) Kid(world, home, null, thief, 5);
        var there = new CellCoord(6, 1);
        var other = Home(world, there, Add(world, Average, at: there));
        other.Deposit(water, 100);
        var target = Theft.FindTarget(world, thief, TheftMotive.Hunger, resourceId: world.EconomyRules.WaterResourceId)!.Value;
        Assert.True(target.Units > world.TheftRules.GoodsUnitsTaken);
        Assert.True(TheftTrip.Go(world, Ctx(world), thief, TheftMotive.Hunger, target, world.Rng.OneShot("go")));
        Assert.Equal(target.Units, Theft.Planned(world, thief, world.Crime!.ErrandOf(thief.Id.Value)!)!.Value.Units);
    }

    /// <summary>O faminto que não pode sair, ou que tem a comida longe demais, não escolhe furtar no lugar de comer ou comprar.</summary>
    [Fact]
    public void The_starving_only_choose_to_steal_what_they_can_reach()
    {
        bool Wants(JourneyRules journey, bool dependent)
        {
            var world = New(crime: Rules(journey));
            var thief = Add(world, Criminal, age: 70);
            Home(world, Here, thief);
            var there = new CellCoord(6, 1);
            Home(world, there, Add(world, Average, at: there)).Deposit(new ResourceType(world.EconomyRules.FoodResourceId), 100);
            world.HouseholdCareBook.EnsureElder(thief.Id.Value, world.CurrentDate.TotalHours).Dependent = dependent;
            thief.SetHunger(0, world.CurrentDate.TotalHours);
            return LivingWorld.Simulation.Behavior.Decision.TheftResolver.Wants(world, thief, world.CurrentDate.TotalHours);
        }

        Assert.True(Wants(new JourneyRules(), dependent: false));
        Assert.False(Wants(new JourneyRules(), dependent: true));
        Assert.True(Wants(new JourneyRules { Enabled = false }, dependent: true)); // sem o caminho, como antes
    }

    /// <summary>A criança que a mãe não aceita nunca vai para a casa do agressor, nem pela mão de um parente dele.</summary>
    [Fact]
    public void A_child_given_away_never_goes_to_the_house_of_the_offender()
    {
        var world = New(crime: Rules(aftermath: new AftermathRules { RejectChance = 1, ShameNorm = 1 }));
        var mother = Add(world, Hot, sex: Sex.Female);
        var own = Home(world, Here, mother);
        var there = new CellCoord(5, 5);
        var grandmother = Add(world, Honest, wallet: 500, at: there, sex: Sex.Female, age: 60);
        var offender = Add(world, Hot, at: there);
        Home(world, there, grandmother, offender);
        var child = Kid(world, own, mother, offender, 3);
        world.Crime!.Unwanted = [new UnwantedConception { Mother = mother.Id.Value, Father = offender.Id.Value, Child = child.Id.Value }];
        var sink = new Sink();
        UnwantedPregnancies.Decide(world, Ctx(world, sink), mother, child, again: true);
        Assert.Equal("sem-quem-acolha", sink.Of(WorldEventKind.UnwantedChild).Single().Payload.Split('|')[2]);
        Assert.Equal(own.Id, child.Household);
    }

    /// <summary>O rapto por posse exige dois adultos de 18 anos também quando já vinha marcado, ou em curso, de um mundo salvo antigo.</summary>
    [Theory]
    [InlineData(17, 30, false)]
    [InlineData(30, 17, false)]
    [InlineData(18, 18, true)]
    public void A_seizure_for_possession_from_an_old_save_never_involves_a_minor(int victimAge, int captorAge, bool holds)
    {
        var world = New(crime: Rules() with { Kidnapping = new KidnappingRules { EscapePerDay = 0, SearchFindPerDay = 0 } });
        var there = new CellCoord(5, 5);
        var captor = Add(world, Hot, at: there, age: captorAge);
        Home(world, there, captor);
        var victim = Add(world, Average, sex: Sex.Female, age: victimAge);
        Home(world, Here, victim);
        var sink = new Sink();
        Ctx(world, sink).ScheduleEvent(world.CurrentDate.TotalHours, CrimeSystem.SystemName, $"K|{captor.Id.Value}|{victim.Id.Value}|posse|0");
        Run(world, sink, 1);
        Assert.Equal(holds, world.Crime!.CaptivityOf(victim.Id.Value) is not null);

        world.Crime.Captives = [new Captivity { Victim = victim.Id.Value, Offender = captor.Id.Value, Motive = "posse", StartTick = world.CurrentDate.TotalHours }];
        Kidnapping.Daily(world, Ctx(world, sink), 1);
        Assert.Equal(holds, world.Crime.CaptivityOf(victim.Id.Value) is not null);
        Assert.DoesNotContain(world.Crime.Cases, c => !holds && c.Motive == "posse");
        if (!holds) Assert.Contains(world.Crime.Cases, c => c.Kind == CrimeKind.Kidnapping && c.Motive == "a-forca");
    }

    /// <summary>#1461: quem vai buscar um corpo para enterrar não sai para outra coisa.</summary>
    [Fact]
    public void Who_is_on_the_way_to_a_body_does_not_leave_on_an_errand()
    {
        var world = New(crime: Rules());
        var bearer = Add(world, Average);
        Assert.True(Errands.Free(world, bearer));
        world.SetLyingDead([new LivingWorld.Domain.Population.LyingBody(99, 0, long.MaxValue, 0, 0) { Taker = bearer.Id.Value }]);
        Assert.False(Errands.Free(world, bearer));
    }

    /// <summary>#192: o jovem que serve na casa de outro e apanha nela larga o serviço e volta para a casa dele.</summary>
    [Fact]
    public void A_servant_who_is_beaten_goes_back_to_their_own_family()
    {
        var world = New(crime: Rules(aftermath: new AftermathRules { FleeChance = 1, FleeMaxChance = 1 }));
        var master = Add(world, Hot);
        var house = Home(world, Here, master);
        var mother = Add(world, Average, at: new CellCoord(5, 5), sex: Sex.Female, age: 45);
        var origin = Home(world, new CellCoord(5, 5), mother);
        var youth = Kid(world, house, null, null, 16);
        youth.SetService(new LivingWorld.Domain.Population.Family.ServiceState(origin.Id.Value, 0, 0, 0));
        var sink = new Sink();
        HomeFlight.Consider(world, Ctx(world, sink), master, youth, "outro", 50, repeated: true, world.Rng.OneShot("f"));
        Assert.Equal(origin.Id, youth.Household);
        Assert.Null(youth.Service);
        Assert.Equal($"{youth.Id.Value}|{master.Id.Value}|outro|{origin.Id.Value}|parente|{mother.Id.Value}", Assert.Single(sink.Of(WorldEventKind.FledHome)).Payload);
    }

    /// <summary>#164: a gestação que acaba sem criança viva não deixa pendência: um filho posterior do mesmo casal não é tratado como o daquela gravidez. Dos gêmeos, a decisão vale para os dois.</summary>
    [Fact]
    public void A_lost_pregnancy_leaves_nothing_to_decide_and_twins_are_decided_together()
    {
        (WorldState World, Npc Mother, Npc Father, Sink Sink, Household Home) Start()
        {
            var world = New(crime: Rules(aftermath: new AftermathRules { RejectChance = 1, ShameNorm = 1 }));
            var father = Add(world, Hot);
            var mother = Add(world, Hot, sex: Sex.Female);
            var home = Home(world, Here, mother);
            Home(world, new CellCoord(5, 5), Add(world, Honest, wallet: 500, at: new CellCoord(5, 5), sex: Sex.Female));
            world.Crime!.Unwanted = [new UnwantedConception { Mother = mother.Id.Value, Father = father.Id.Value }];
            return (world, mother, father, new Sink(), home);
        }

        foreach (string marker in new[] { "", $"|{NatalitySystem.MiscarriageMarker}" })
        {
            var lost = Start();
            var ctx = Ctx(lost.World, lost.Sink);
            ctx.LogEvent(WorldEventKind.StillBirth, $"{lost.Mother.Id.Value}|{lost.Father.Id.Value}{marker}", sourceSystem: "NatalitySystem");
            Assert.Null(lost.World.Crime!.Unwanted);
            var later = Kid(lost.World, lost.Home, lost.Mother, lost.Father, 0);
            ctx.LogEvent(WorldEventKind.Birth, $"{later.Id.Value}|{lost.Mother.Id.Value}|{lost.Father.Id.Value}", sourceSystem: "NatalitySystem");
            Run(lost.World, lost.Sink, 12 * Hpd);
            Assert.Empty(lost.Sink.Of(WorldEventKind.UnwantedChild));
            Assert.Equal(lost.Home.Id, later.Household);
        }

        var pair = Start();
        var twins = new[] { Kid(pair.World, pair.Home, pair.Mother, pair.Father, 3), Kid(pair.World, pair.Home, pair.Mother, pair.Father, 3) };
        foreach (var twin in twins)
            Ctx(pair.World, pair.Sink).LogEvent(WorldEventKind.Birth, $"{twin.Id.Value}|{pair.Mother.Id.Value}|{pair.Father.Id.Value}", sourceSystem: "NatalitySystem");
        Run(pair.World, pair.Sink, 12 * Hpd);
        Assert.Equal(["entregue", "entregue"], pair.Sink.Of(WorldEventKind.UnwantedChild).Select(e => e.Payload.Split('|')[2]));
        Assert.All(twins, t => Assert.NotEqual(pair.Home.Id, t.Household));
        Assert.Null(pair.World.Crime!.Unwanted);
    }

    /// <summary>#1050: quem sai a pé para o furto deixa o cômodo; antes o prédio de onde saiu ia junto.</summary>
    [Fact]
    public void Whoever_sets_out_on_foot_is_no_longer_in_the_room_they_left()
    {
        var world = New(crime: Rules());
        var thief = Add(world, Criminal);
        Home(world, Here, thief);
        var there = new CellCoord(20, 1);
        var victim = Add(world, Average, wallet: 200, at: new CellCoord(60, 60));
        var home = Home(world, there, victim);
        thief.EnterBuilding(new BuildingId(1), LivingWorld.Domain.Geography.Spatial.FloorLevel.Ground, new CellCoord(0, 0));
        Assert.True(TheftTrip.Go(world, Ctx(world, new Sink()), thief, TheftMotive.Opportunity,
            new TheftTarget(TheftTargetKind.House, victim, home, null, 0, 0, 50, 50, there), world.Rng.OneShot("go")));
        Assert.Equal((ActionType.Travel, there), (thief.CurrentAction, thief.TravelLegTo));
        Assert.Null(thief.Interior);
    }

    [Fact]
    public void The_husband_who_does_not_accept_the_pregnancy_carries_it_into_the_union()
    {
        var seen = new HashSet<string>();
        for (ulong s = 1; s <= 40; s++)
        {
            var world = New(crime: Rules() with { SexualViolence = new SexualViolenceRules { DisclosureChance = 0, SingleActFecundability = 1000 } }, seed: s);
            var offender = Add(world, Hot);
            var mother = Add(world, Average, sex: Sex.Female, age: 24);
            var husband = Add(world, Average);
            Home(world, Here, mother, husband);
            Wed(mother, husband);
            var sink = new Sink();
            SexualViolence.Commit(world, Ctx(world, sink), offender, mother, world.Rng.OneShot("s"));
            if (world.Crime!.Unwanted is null) continue; // não concebeu: nada a contar
            UnwantedPregnancies.Shows(world, Ctx(world, sink), mother, offender);
            string reaction = Assert.Single(sink.Of(WorldEventKind.UnwantedPregnancy)).Payload.Split('|')[2];
            seen.Add(reaction);
            Assert.Equal(reaction == "marido-rejeita", husband.Union!.Grievance > 0);
        }
        Assert.Equal(["marido-aceita", "marido-rejeita"], seen.Order());
    }

    [Fact]
    public void An_imposed_union_needs_the_norm_and_two_free_adults_and_starts_with_a_grievance()
    {
        Assert.False(new AftermathRules().OffenderMustMarry);
        Assert.False(new AftermathRules().BrideAbduction);
        Assert.Contains("ImposedUnionMinAgeYears", new AftermathRules { ImposedUnionMinAgeYears = 15 }.Invalid());

        var world = New(crime: Rules(new JourneyRules { SpotChance = 0 }, new AftermathRules { BrideAbduction = true, FamilyYieldsPerDay = 1 }) with
        {
            Kidnapping = new KidnappingRules { EscapePerDay = 0, SearchFindPerDay = 0 },
        });
        var captor = Add(world, Hot, wallet: 100, at: new CellCoord(6, 6));
        Home(world, new CellCoord(6, 6), captor);
        var father = Add(world, Average, age: 50);
        var home = Home(world, Here, father);
        var woman = Kid(world, home, null, father, 22);
        var minor = Kid(world, home, null, father, 17);
        Assert.False(ImposedUnion.Possible(world, new AftermathRules { ImposedUnionMinAgeYears = 0 }, captor, minor));
        long coin = Coin(world);
        var sink = new Sink();
        Kidnapping.Abduct(world, Ctx(world, sink), captor, woman, "posse", 0, world.Rng.OneShot("k"));
        world.CurrentDate = world.CurrentDate.AddHours(6 * Hpd);
        Kidnapping.Daily(world, Ctx(world, sink), 6);
        Assert.Equal("casamento", Assert.Single(sink.Of(WorldEventKind.KidnappingEnded)).Payload.Split('|')[2]);
        Assert.Equal(captor.Id, woman.Spouse);
        Assert.Equal(60, woman.Union!.Grievance);
        Assert.Equal((40, coin), (father.Wallet.Amount, Coin(world)));
    }

    // --- a bebida ---

    [Fact]
    public void Where_there_is_a_tavern_people_fight_more_and_the_drink_is_paid_for_and_consumed()
    {
        const int drink = 7, tavern = 9;
        (int Fights, WorldState World, long Drunk) Town(ulong seed, bool withTavern)
        {
            var world = New(theft: TheftRules.Disabled, crime: Rules() with
            {
                Domestic = null,
                Kidnapping = null,
                SexualViolence = null,
                Violence = new ViolenceRules { QuarrelPerYear = 0.5, LethalChance = 0, HarmMean = 1 },
                Drink = new DrinkRules { ResourceId = drink, VenueLocationTypeIds = [tavern], OutingsPerWeek = 4, KeepCoin = 0, BrawlPerOuting = 0.004 },
            }, seed: seed);
            for (int i = 0; i < 40; i++) Home(world, new CellCoord(1 + i % 8, 1 + i / 8), Add(world, Average, wallet: 5000));
            foreach (var a in world.Npcs.ToList())
                world.GetOrCreateRelationship(new RelationshipKey(a.Id, new NpcId(world.Npcs[(world.Npcs.ToList().IndexOf(a) + 1) % 40].Id.Value)), 0);
            var shop = withTavern ? Shop(world, tavern, new CellCoord(9, 9), new() { [drink] = 100_000 }, prices: new() { [drink] = 2 }) : null;
            long coin = Coin(world);
            var sink = new Sink();
            Run(world, sink, 180L * Hpd, daily: true, until: () =>
            {
                long now = world.CurrentDate.TotalHours;
                if (now % 12 == 0) foreach (var n in world.Npcs) { n.SetHunger(100, now); n.SetThirst(100, now); n.SetSleep(100, now); }
                return false;
            });
            Assert.Equal(coin, Coin(world));
            long drunk = shop is null ? 0 : 100_000 - shop.Stock[new ResourceType(drink)];
            if (shop is not null) Assert.Equal(2 * drunk, shop.Treasury.Amount);
            return (sink.Of(WorldEventKind.Assault).Count(), world, drunk);
        }

        int more = 0;
        for (ulong s = 1; s <= Seeds; s++)
        {
            var with = Town(s, true);
            Assert.True(with.Drunk > 0, "ninguém bebeu");
            if (with.Fights > Town(s, false).Fights) more++;
        }
        Assert.True(more >= Enough, $"mais brigas com taverna em {more} de {Seeds}");
    }

    /// <summary>O mundo gravado antes dos blocos da #164 reabre igual, segue sem eles e o hash é o de quem nunca os teve.</summary>
    [Fact]
    public void A_world_saved_before_the_conduct_blocks_reopens_with_the_same_hash_and_stays_without_them()
    {
        var (world, clock) = ScenarioRunner.Create(1);
        clock.Run(world, 10 * Calendar.HoursPerDay);
        var (before, old) = ScenarioRunner.Create(1, crimeRules: CrimeRules.Default with { Journey = null, Aftermath = null, RansomTalks = null, Danger = null });
        old.Run(before, 10 * Calendar.HoursPerDay);
        var saved = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(CourtTests.Strip(saved["CrimeRules"], "Journey", "Aftermath", "RansomTalks", "Danger") >= 4); // o mundo novo grava os blocos

        var reopened = WorldSnapshot.Deserialize(saved.ToJsonString());

        var rules = reopened.CrimeRules!;
        Assert.True(rules is { Journey: null, Aftermath: null, RansomTalks: null, Danger: null });
        Assert.Equal(WorldSnapshot.CanonicalHash(before), WorldSnapshot.CanonicalHash(reopened));
    }

    // --- o perigo é quem agrediu; o cenário valida ---

    [Fact]
    public void People_shy_away_from_the_one_who_just_hit_someone_and_only_for_a_while()
    {
        var world = New(crime: Rules());
        var aggressor = Add(world, Hot);
        var victim = Add(world, Average);
        Violence.Fight(world, Ctx(world), aggressor, victim, "ofensa", world.Rng.OneShot("f"));
        long now = world.CurrentDate.TotalHours;
        Assert.True(CrimeLedger.Active(world.Crime!.Aggressors, aggressor.Id.Value, now));
        Assert.False(CrimeLedger.Active(world.Crime.Aggressors, victim.Id.Value, now));
        Assert.False(CrimeLedger.Active(world.Crime.Aggressors, aggressor.Id.Value, now + 3));

        // quem está ao lado foge do agressor; do ferido, não (V10: a vizinhança fugia do açoitado até morrer de sede)
        var neighbour = Add(world, Average);
        ActionType Seen() => LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.ApplyPerceptionWithin(world, neighbour, ActionType.Eat, 1);
        Assert.Equal(ActionType.Travel, Seen());
        world.CurrentDate = world.CurrentDate.AddHours(3);
        victim.SetHealth(AliveNpcIndex.EndangeredHealth);
        Assert.Equal(ActionType.Eat, Seen());
        world.CurrentDate = world.CurrentDate.AddHours(-3); // o agressor de novo à vista
        Assert.True(neighbour.Incarnate("p").IsSuccess);
        Assert.Equal(ActionType.Eat, Seen()); // quem joga foge se quiser: a ordem dele segue
        neighbour.ReleaseController();
        Assert.Equal(ActionType.Travel, Seen()); // e a regra desligada: ninguém larga a comida
        world.CrimeRules = world.CrimeRules! with { Danger = null };
        Assert.Equal(ActionType.Eat, Seen());
    }

    /// <summary>O que o marido sente, quando é de quem joga, não é o motor que sorteia.</summary>
    [Fact]
    public void The_engine_never_decides_how_a_played_husband_takes_the_pregnancy()
    {
        for (ulong s = 1; s <= 20; s++)
        {
            var world = New(crime: Rules() with { SexualViolence = new SexualViolenceRules { DisclosureChance = 0, SingleActFecundability = 1000 } }, seed: s);
            var offender = Add(world, Hot);
            var mother = Add(world, Average, sex: Sex.Female, age: 24);
            var husband = Add(world, Average);
            Home(world, Here, mother, husband);
            Wed(mother, husband);
            Assert.True(husband.Incarnate("p").IsSuccess);
            var sink = new Sink();
            SexualViolence.Commit(world, Ctx(world, sink), offender, mother, world.Rng.OneShot("s"));
            if (world.Crime!.Unwanted is null) continue;
            UnwantedPregnancies.Shows(world, Ctx(world, sink), mother, offender);
            Assert.Equal("marido", Assert.Single(sink.Of(WorldEventKind.UnwantedPregnancy)).Payload.Split('|')[2]);
            Assert.False(world.Crime.Unwanted.Single().Shunned);
            Assert.Equal(0, husband.Union!.Grievance);
            return;
        }
        Assert.Fail("nenhuma gravidez em 20 sementes");
    }

    /// <summary>Quem está de cama, ou depende de cuidado, não pega a estrada sozinho para outro povoado.</summary>
    [Theory]
    [InlineData("são", true)]
    [InlineData("de cama", false)]
    [InlineData("dependente", false)]
    public void Only_a_body_that_can_travel_flees_to_another_village(string body, bool leaves)
    {
        var world = New(crime: Rules(aftermath: new AftermathRules { FleeChance = 1, FleeMaxChance = 1 }), cities: LivingWorld.Domain.Cities.CityRules.Disabled with { Enabled = true });
        foreach (int x in new[] { 1, 9 })
            world.AddCity(new LivingWorld.Domain.Cities.City(world.NextCityId(), new CellCoord(x, x), 0, null, LivingWorld.Domain.Cities.AggregatePopulationPool.Empty));
        world.CurrentDate = world.CurrentDate.AddHours(100 * Hpd);
        var son = Add(world, Hot);
        var old = Add(world, Average, age: 70);
        var home = Home(world, Here, son, old);
        if (body == "de cama") world.AddInfection(new LivingWorld.Domain.Health.Infection(old.Id, 1, world.CurrentDate.TotalHours + 500) { Symptomatic = true, Bedridden = true });
        if (body == "dependente") world.HouseholdCareBook.EnsureElder(old.Id.Value, world.CurrentDate.TotalHours).Dependent = true;
        var sink = new Sink();
        HomeFlight.Consider(world, Ctx(world, sink), son, old, "pai", 50, repeated: true, world.Rng.OneShot("f"));
        Assert.Equal(leaves, sink.Of(WorldEventKind.FledHome).Any());
        Assert.Equal(leaves, old.Household != home.Id);
    }

    [Theory]
    [InlineData("""{ "Crime": { "Journey": { "NoticeChance": 2 } } }""", "Crime.Journey.NoticeChance")]
    [InlineData("""{ "Crime": { "Aftermath": { "ImposedUnionMinAgeYears": 16 } } }""", "Crime.Aftermath.ImposedUnionMinAgeYears")]
    [InlineData("""{ "Crime": { "RansomTalks": { "DeadlineDays": 0 } } }""", "Crime.RansomTalks.DeadlineDays")]
    [InlineData("""{ "Crime": { "Drink": { "OutingsPerWeek": 1 } } }""", "Crime.Drink.ResourceId")]
    public void A_scenario_block_out_of_range_names_the_field(string json, string field)
    {
        var loaded = WorldRulesScenarioLoader.LoadCrime(json);
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }
}
