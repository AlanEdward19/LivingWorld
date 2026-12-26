using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Tests.Unit.Population.Family;

/// <summary>A pequena que ainda não anda e fica só quando quem a levava morre (#201): fica onde caiu, corre risco de verdade e só é achada por quem
/// passa, ouve o choro ou sai a procurar. Ninguém a salva de longe, e a regra dos órfãos espera que a achem.</summary>
public class StrandedChildTests
{
    private static Personality Of(int altruism, int risk = 50, int calm = 50) => Personality.Create(50, 50, 50, calm, 50, 50, 50, altruism, 50, risk).Value!;

    private sealed class Sink : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    /// <summary>Uma casa com o pai (se há) na vila, e a mãe morta com a pequena nos braços em <paramref name="offset"/> células a leste dela.</summary>
    private sealed class Scene
    {
        public required WorldState World;
        public required WorldClock Clock;
        public required Household Home;
        public required Npc Mother, Child;
        public Npc? Father;
        public required Sink Log;
        public CellCoord Place;

        public TickContext Ctx => new(World, World.Rng, World.Scheduler, Log);
        public StrandedChild? Entry => StrandedChildren.Of(World, Child.Id);
        public void Hour() => Clock.Run(World, 1);
        public bool Alone => Child.CarriedBy is null;
    }

    private static Npc Person(WorldState world, Sex sex, int age, Household? home, CellCoord at, Npc? mother = null, Personality? personality = null)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), "npc", sex, world.CurrentDate.AddYears(-age), new CultureId(1), at,
            mother?.Id, null, household: null, health: 100, personality: personality ?? Of(50), profession: new ProfessionType(1), currentLocation: at,
            city: world.ActiveCities().First().Id);
        npc.SetBody(age < 5 ? 0.8 : 1.7, age < 5 ? 10 : 65, age < 5 ? 3 : 28);
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        world.AddNpc(npc);
        world.ReplaceNpcWake(npc.Id.Value, world.CurrentDate.TotalHours + 1);
        if (home is null) return npc;
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        return npc;
    }

    private static Scene Build(bool father = true, int childAge = 1, CellCoord? place = null, bool dies = true, SmallChildRules? rules = null, bool news = true,
        LivingWorld.Domain.Climate.ClimateRules? climate = null)
    {
        var (world, clock) = ScenarioRunner.Create(7, familyRules: ScenarioRunner.DefaultFamilyRules with { SmallChild = rules ?? SmallChildRules.Default }, climateRules: climate,
            needsRules: news ? null : ScenarioRunner.DefaultNeedsRules with { Psyche = ScenarioRunner.DefaultNeedsRules.Psyche with { Gossip = LivingWorld.Domain.Cognition.GossipRules.Default with { DeathNews = false } } });
        var at = world.Households.First(h => !h.IsEmpty).Location;
        var mother = Person(world, Sex.Female, 30, null, at);
        var home = new Household(world.NextHouseholdIdAndAdvance(), at, mother.Id, [mother.Id],
            new Dictionary<ResourceType, long> { [new ResourceType(1)] = 200, [new ResourceType(2)] = 200 }, city: mother.City);
        world.AddHousehold(home);
        mother.JoinHousehold(home.Id);
        var child = Person(world, Sex.Male, childAge, home, at, mother);
        var man = father ? Person(world, Sex.Male, 35, home, at) : null;
        if (man is not null) { man.Marry(mother.Id); mother.Marry(man.Id); }
        var log = new Sink();
        var scene = new Scene { World = world, Clock = new WorldClock(clock.Systems, sink: log), Log = log, Home = home, Mother = mother, Child = child, Father = man, Place = place ?? new CellCoord(at.X + 20, at.Y) };
        long now = world.CurrentDate.TotalHours;
        ChildCare.Lift(world, mother, child, now);
        mother.MoveTo(scene.Place, now);
        ChildCare.OnMoved(world, mother, at, scene.Place, now, null);
        Assert.Equal((scene.Place, mother.Id.Value), (child.CurrentLocation, child.CarriedBy!.Value));
        if (dies) NpcDeath.Apply(world, scene.Ctx, mother, WorldEventKind.Accident);
        return scene;
    }

    /// <summary>O canto do mapa mais longe de toda casa e oficina: ninguém passa lá.</summary>
    private static CellCoord Wild()
    {
        var world = ScenarioRunner.Create(7).World;
        var places = world.Households.Select(h => h.Location).Concat(world.Workplaces.Select(w => w.Location)).ToList();
        return new[] { new CellCoord(2, 2), new CellCoord(world.Map.Width - 3, 2), new CellCoord(2, world.Map.Height - 3), new CellCoord(world.Map.Width - 3, world.Map.Height - 3) }
            .OrderByDescending(c => places.Min(p => Math.Max(Math.Abs(p.X - c.X), Math.Abs(p.Y - c.Y)))).First();
    }

    /// <summary>Morta quem a levava, ela fica na célula, não vai para casa nem para outra família, e quem a ouve da vila vai a pé até lá e a leva nos
    /// braços ao pai. Ela só muda de lugar com quem a leva.</summary>
    [Fact]
    public void Who_hears_the_crying_walks_there_and_carries_the_child_home()
    {
        var s = Build();
        Assert.Equal((s.Place, null, s.Home.Id), (s.Child.CurrentLocation, s.Child.CarriedBy, s.Child.Household!.Value));
        Npc? finder = null;
        for (int h = 0; h < 48 && s.World.Stranded is not null; h++)
        {
            var before = s.Child.CurrentLocation;
            var by = s.Child.CarriedBy;
            s.Hour();
            if (s.Child.CurrentLocation != before) Assert.True(by is not null || s.Child.CarriedBy is not null || s.World.Stranded is null, "andou só");
            if (s.Child.CarriedBy is { } id) finder = s.World.FindNpc(new NpcId(id));
            if (finder is not null && s.Child.CarriedBy is not null) Assert.Equal(finder.CurrentLocation, s.Child.CurrentLocation);
        }
        Assert.Null(s.World.Stranded);
        Assert.NotNull(finder);
        Assert.True(s.Child.IsAlive);
        Assert.Equal((s.Home.Id, s.Home.Location), (s.Child.Household!.Value, s.Child.CurrentLocation));
        var alone = s.Log.Events.Single(e => e.Kind == WorldEventKind.ChildStranded);
        var found = s.Log.Events.Single(e => e.Kind == WorldEventKind.ChildFound);
        Assert.Equal(s.Log.Events.Single(e => e.Kind == WorldEventKind.Accident).EventId, alone.CauseEventId);
        Assert.Equal(alone.EventId, found.CauseEventId);
        Assert.StartsWith($"{s.Child.Id.Value}|{finder!.Id.Value}|{s.Place.X}|{s.Place.Y}|", found.Payload);
    }

    /// <summary>#208: quem trata, chama ou é tratado num ritual não o larga pelo choro; acabado, vai.</summary>
    [Fact]
    public void Whoever_is_in_a_rite_does_not_leave_it_for_the_crying()
    {
        var s = Build();
        long until = s.World.CurrentDate.TotalMilliseconds + 6 * WorldMillis.PerHour;
        foreach (var npc in s.World.AliveNpcIndex.Alive)
            if (npc.Id != s.Child.Id) npc.SetBodyTask(new BodyTask(LivingWorld.Simulation.Players.PossessionTreatment.Action, s.World.CurrentDate.TotalMilliseconds, until));
        for (int h = 0; h < 5; h++)
        {
            s.Hour();
            Assert.Equal((null, null, s.Place), (s.Entry!.Seeker, s.Child.CarriedBy, s.Child.CurrentLocation));
        }
        foreach (var npc in s.World.AliveNpcIndex.Alive) npc.SetBodyTask(null);
        for (int h = 0; h < 48 && s.World.Stranded is not null; h++) s.Hour();
        Assert.Null(s.World.Stranded);
        Assert.True(s.Child.IsAlive);
    }

    /// <summary>Longe de todos e sem família que dê por falta, ninguém a acha: a regra dos órfãos não a leva, e ela morre ali da sede ou da fome.</summary>
    [Fact]
    public void Where_nobody_passes_the_child_stays_and_dies_of_its_needs()
    {
        var s = Build(father: false, place: Wild());
        for (int h = 0; h < 24 * 20 && s.Child.IsAlive; h++)
        {
            s.Hour();
            Assert.Equal((s.Place, null), (s.Child.CurrentLocation, s.Child.CarriedBy));
            if (s.Child.IsAlive) Assert.Equal(s.Home.Id, s.Child.Household!.Value);
        }
        Assert.False(s.Child.IsAlive);
        Assert.Null(s.World.Stranded);
        var death = s.Log.Events.Single(e => e.Kind is WorldEventKind.Dehydration or WorldEventKind.Starvation or WorldEventKind.Death or WorldEventKind.Disease
            or WorldEventKind.Accident or WorldEventKind.Exhaustion && e.Payload.Split('|')[0] == $"{s.Child.Id.Value}");
        Assert.True(death.Kind is WorldEventKind.Dehydration or WorldEventKind.Starvation, $"{death.Kind} {death.Payload}");
        Assert.DoesNotContain(s.Log.Events, e => e.Kind is WorldEventKind.ChildFound or WorldEventKind.OrphanTakenIn && e.Payload.StartsWith($"{s.Child.Id.Value}|", StringComparison.Ordinal));
    }

    /// <summary>Longe de todos, mas com o pai em casa: os dois não voltam, ele dá por falta deles (#144), vai a pé até lá e a traz.</summary>
    [Fact]
    public void The_family_that_misses_them_goes_looking_and_brings_the_child_back()
    {
        var s = Build(place: Wild());
        int found = -1, home = -1;
        for (int h = 0; h < 24 * 5 && home < 0 && s.Child.IsAlive; h++)
        {
            s.Hour();
            if (found < 0 && s.Child.CarriedBy == s.Father!.Id.Value) found = h;
            if (s.World.Stranded is null) home = h;
        }
        Assert.True(s.Child.IsAlive, $"morreu; achada com {found} h");
        Assert.True(found is >= 24 and <= 30, $"achada com {found} h: ninguém sabia antes de dar por falta"); // as 24 h de quem não volta, e o caminho
        Assert.InRange(home, found, found + 3);
        Assert.Equal(s.Home.Id, s.Child.Household!.Value);
        Assert.InRange(Math.Abs(s.Child.CurrentLocation.X - s.Home.Location.X) + Math.Abs(s.Child.CurrentLocation.Y - s.Home.Location.Y), 0, 2); // em casa, no cômodo onde ele a pôs
    }

    /// <summary>Sem família, quem a acha a leva para quem a acolhe, e só ali ela muda de casa, com o achado como causa.</summary>
    [Fact]
    public void Without_a_family_the_finder_takes_the_child_to_who_takes_it_in()
    {
        var s = Build(father: false);
        Assert.Equal(s.Home.Id, s.Child.Household!.Value);
        for (int h = 0; h < 72 && s.World.Stranded is not null; h++)
        {
            Assert.Equal(s.Home.Id, s.Child.Household!.Value);
            s.Hour();
        }
        Assert.Null(s.World.Stranded);
        Assert.NotEqual(s.Home.Id, s.Child.Household!.Value);
        Assert.Equal(s.World.FindHousehold(s.Child.Household.Value)!.Location, s.Child.CurrentLocation);
        var taken = s.Log.Events.Single(e => e.Kind == WorldEventKind.OrphanTakenIn && e.Payload.StartsWith($"{s.Child.Id.Value}|", StringComparison.Ordinal));
        Assert.Equal(s.Log.Events.Single(e => e.Kind == WorldEventKind.ChildFound).EventId, taken.CauseEventId);
    }

    /// <summary>Quem acha decide: entre os que ouvem, quem é medroso e pouco generoso não vai, e o parente vai mesmo assim. Quem não a ouve não vai.</summary>
    [Fact]
    public void Who_is_afraid_and_does_not_care_passes_by_and_kin_does_not()
    {
        var s = Build(father: false, place: Wild());
        var near = new CellCoord(s.Place.X + 5, s.Place.Y);
        long Sought() { StrandedChildren.Keep(s.World, s.Ctx, s.Child, s.World.CurrentDate.TotalHours); return s.Entry!.Seeker ?? -1; }
        Assert.Equal(-1, Sought()); // a vila não a ouve
        var coward = Person(s.World, Sex.Male, 40, null, near, personality: Of(altruism: 0, risk: 100, calm: 0));
        Assert.Equal(-1, Sought());
        var kin = Person(s.World, Sex.Male, 20, null, near, s.Mother, Of(altruism: 0, risk: 100, calm: 0));
        Assert.Equal(kin.Id.Value, Sought());
        kin.MoveTo(new CellCoord(s.Place.X, s.Place.Y + 5), 0);
        s.World.StrandedBook().Children[0].Seeker = null;
        kin.SetCurrentAction(ActionType.Sleep, 0);
        Assert.Equal(-1, Sought()); // dorme
        Assert.NotEqual(coward.Id.Value, Sought());
    }

    /// <summary>O personagem do jogador não é mandado: vê a pequena, escolhe tomá-la nos braços, e ela anda com ele até em casa.</summary>
    [Fact]
    public void The_player_sees_the_child_and_chooses()
    {
        var s = Build(place: Wild());
        var npc = Person(s.World, Sex.Female, 30, null, new CellCoord(s.Place.X + 1, s.Place.Y), personality: Of(100));
        var service = new PlayerService(s.Log);
        Assert.True(service.Incarnate(s.World, npc.Id, "alan", PossessionMode.Full).IsSuccess);
        for (int h = 0; h < 3; h++) s.Hour();
        Assert.Null(s.Entry!.Seeker);
        npc.MoveTo(new CellCoord(s.Place.X + 1, s.Place.Y), s.World.CurrentDate.TotalHours);
        var offer = PlayerService.Reach(s.World, "alan")!.Single(o => o.Kind == StrandedChildren.OfferKind);
        Assert.True(service.Interact(s.World, "alan", offer.Kind, offer.Id, "carry").IsSuccess);
        Assert.Equal(npc.Id.Value, s.Child.CarriedBy);
        Assert.DoesNotContain(PlayerService.Reach(s.World, "alan")!, o => o.Kind == StrandedChildren.OfferKind);

        var from = npc.CurrentLocation;
        npc.MoveTo(s.Home.Location, s.World.CurrentDate.TotalHours);
        ChildCare.Follow(s.World, npc, from, s.World.CurrentDate.TotalHours);
        Assert.Equal(npc.CurrentLocation, s.Child.CurrentLocation);
        s.Father!.MoveTo(s.Home.Location, s.World.CurrentDate.TotalHours);
        s.World.StrandedBook().Children[0].NotBeforeTick = 0;
        LivingWorld.Simulation.Cosmos.Landings.WalkedBy(s.World, s.Ctx, npc);
        Assert.Equal(npc.Id.Value, s.Child.CarriedBy); // chegar não é entregar
        GiveBack(service, s);
        Assert.Null(s.World.Stranded);
        Assert.Equal((null, null, s.Home.Id), (s.Child.CarriedBy, npc.Arms, s.Child.Household!.Value));
    }

    private static void GiveBack(PlayerService service, Scene s)
    {
        var offer = PlayerService.Reach(s.World, "alan")!.Single(o => o.Kind == StrandedChildren.OfferKind);
        Assert.Equal(["handover"], offer.Verbs);
        var done = service.Interact(s.World, "alan", offer.Kind, offer.Id, "handover");
        Assert.True(done.IsSuccess, done.Error);
    }

    /// <summary>Quem ia buscá-la passa a ser conduzido por um jogador: já não vai, pisar ao lado dela não a põe nos braços dele, e outro vai logo, e
    /// não só depois das 12 h de quem desiste.</summary>
    [Fact]
    public void Who_was_going_and_is_now_driven_by_a_player_does_not_take_the_child_and_another_goes()
    {
        var s = Build(father: false);
        for (int h = 0; h < 12 && s.Entry!.Seeker is null; h++) StrandedChildren.Keep(s.World, s.Ctx, s.Child, s.World.CurrentDate.TotalHours);
        var npc = s.World.FindNpc(new NpcId(s.Entry!.Seeker!.Value))!;
        Assert.False(s.Entry.Carried);
        Assert.True(new PlayerService(s.Log).Incarnate(s.World, npc.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.Null(s.Entry.Seeker);
        npc.MoveTo(s.Place, s.World.CurrentDate.TotalHours);
        s.Entry.Seeker = npc.Id.Value; // mesmo que ainda constasse como quem vai
        LivingWorld.Simulation.Cosmos.Landings.WalkedBy(s.World, s.Ctx, npc);
        Assert.Null(s.Child.CarriedBy);
        s.Entry.Seeker = null;
        npc.MoveTo(Wild(), s.World.CurrentDate.TotalHours);
        for (int h = 0; h < 6 && s.Child.CarriedBy is null; h++) s.Hour();
        Assert.True(s.Child.CarriedBy is { } by && by != npc.Id.Value, "ninguém mais foi");
    }

    /// <summary>Quem já a leva e passa a ser conduzido segue com ela nos braços: chegar à casa não a entrega, e o jogador a entrega quando quiser.</summary>
    [Fact]
    public void Who_was_carrying_and_is_now_driven_by_a_player_keeps_the_child_until_the_player_hands_it_over()
    {
        var s = Build();
        for (int h = 0; h < 24 && s.Entry is not { Carried: true }; h++) StepUntilTaken(s);
        var npc = s.World.FindNpc(new NpcId(s.Child.CarriedBy!.Value))!;
        var service = new PlayerService(s.Log);
        Assert.True(service.Incarnate(s.World, npc.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.Equal((true, npc.Id.Value), (s.Entry!.Carried, s.Child.CarriedBy!.Value));
        var from = npc.CurrentLocation;
        long now = s.World.CurrentDate.TotalHours;
        npc.MoveTo(s.Home.Location, now);
        ChildCare.Follow(s.World, npc, from, now);
        s.Father!.MoveTo(s.Home.Location, now);
        s.Entry.NotBeforeTick = 0;
        for (int i = 0; i < 3; i++) LivingWorld.Simulation.Cosmos.Landings.WalkedBy(s.World, s.Ctx, npc);
        Assert.Equal(npc.Id.Value, s.Child.CarriedBy);
        GiveBack(service, s);
        Assert.Null(s.World.Stranded);
        Assert.Equal((null, s.Home.Location), (s.Child.CarriedBy, s.Child.CurrentLocation));
    }

    /// <summary>Quem foi escolhido chega ao lado dela, e não mais que isso: o passo em que ela já está nos braços e ainda não em casa.</summary>
    private static void StepUntilTaken(Scene s)
    {
        StrandedChildren.Keep(s.World, s.Ctx, s.Child, s.World.CurrentDate.TotalHours);
        if (s.Entry!.Seeker is not { } id || s.World.FindNpc(new NpcId(id)) is not { } npc) return;
        npc.MoveTo(s.Place, s.World.CurrentDate.TotalHours);
        LivingWorld.Simulation.Cosmos.Landings.WalkedBy(s.World, s.Ctx, npc);
    }

    /// <summary>Quem a levava foi sequestrado, ou sumiu: ela não aparece em casa, fica onde estavam, e isso é a causa registrada.</summary>
    [Theory]
    [InlineData(WorldEventKind.Kidnapped)]
    [InlineData(WorldEventKind.PlayerDisappeared)]
    public void Who_is_taken_or_vanishes_leaves_the_child_where_they_were(WorldEventKind how)
    {
        var s = Build(place: Wild(), dies: false);
        if (how == WorldEventKind.Kidnapped)
        {
            var offender = s.World.AliveNpcIndex.Alive.First(n => n.Household is { } h && h != s.Home.Id && n.AgeYears(s.World.CurrentDate) >= 20);
            LivingWorld.Simulation.Crime.Kidnapping.Abduct(s.World, s.Ctx, offender, s.Mother, "posse", 0, s.World.Rng.OneShot("k"));
        }
        else Disappearance.Apply(s.World, s.Ctx, s.Mother);
        Assert.Equal((s.Place, null, s.Home.Id), (s.Child.CurrentLocation, s.Child.CarriedBy, s.Child.Household!.Value));
        Assert.NotNull(s.Entry);
        for (int h = 0; h < 20; h++)
        {
            s.Hour();
            Assert.Equal((s.Place, null), (s.Child.CurrentLocation, s.Entry!.Seeker)); // longe de todos, e ainda não deram por falta
        }
        for (int h = 20; h < 48 && s.Child.CarriedBy is null; h++) s.Hour();
        Assert.Equal(s.Father!.Id.Value, s.Child.CarriedBy);
        Assert.Equal(s.Log.Events.Single(e => e.Kind == how).EventId, s.Log.Events.Single(e => e.Kind == WorldEventKind.ChildStranded).CauseEventId);
    }

    /// <summary>Num mundo sem a regra da notícia, o pai longe dali também não sabe na hora: só ao dar por falta delas.</summary>
    [Fact]
    public void Without_the_news_rule_the_family_only_knows_when_it_misses_them()
    {
        var s = Build(place: Wild(), news: false);
        int gone = -1;
        for (int h = 0; h < 48 && gone < 0; h++)
        {
            s.Hour();
            if (s.Entry?.Seeker is not null) gone = h;
        }
        Assert.InRange(gone, 22, 36); // as 24 h de quem não volta e, se dorme, até acordar
        Assert.Equal(s.Father!.Id.Value, s.Entry!.Seeker);
    }

    /// <summary>A noite gelada a mata lá fora, tenha a família casa ou não; o irmãozinho em casa não sente nada.</summary>
    [Fact]
    public void A_freezing_night_outside_kills_the_child_whose_family_has_a_house()
    {
        var s = Build(father: false, place: Wild(), climate: LivingWorld.Domain.Climate.ClimateRules.Default with
        {
            Weather = LivingWorld.Domain.Climate.WeatherRules.Default with { RoughSleepDeathPerDegNight = 10, MeanTempC = Enumerable.Repeat(-8.0, 12).ToList() },
        });
        var brother = Person(s.World, Sex.Male, 2, s.Home, s.Home.Location, s.Mother);
        for (int h = 0; h < 30 && s.Child.IsAlive; h++) s.Hour(); // antes da sede (33 h)
        Assert.False(s.Child.IsAlive);
        Assert.True(brother.IsAlive);
        Assert.Equal($"{s.Child.Id.Value}|frio", s.Log.Events.Single(e => e.Kind == WorldEventKind.Death && e.Payload.StartsWith($"{s.Child.Id.Value}|", StringComparison.Ordinal)).Payload);
        Assert.Null(s.World.Stranded);
    }

    /// <summary>Morreu no meio do caminho: os dois ficam no caminho, e não na porta de onde ele saiu.</summary>
    [Fact]
    public void Who_dies_on_the_way_leaves_the_child_on_the_way()
    {
        var s = Build(place: Wild(), dies: false);
        long hour = s.World.CurrentDate.TotalMilliseconds;
        s.Mother.SetCurrentActionAtMs(ActionType.Travel, hour - WorldMillis.PerHour);
        s.Mother.SetTravelLeg(s.Home.Location, hour + WorldMillis.PerHour);
        NpcDeath.Apply(s.World, s.Ctx, s.Mother, WorldEventKind.Accident);
        Assert.NotEqual(s.Place, s.Child.CurrentLocation);
        Assert.NotEqual(s.Home.Location, s.Child.CurrentLocation);
        Assert.Equal(s.Mother.CurrentLocation, s.Child.CurrentLocation);
        Assert.NotNull(s.Entry);
    }

    /// <summary>A que já anda não é daqui: age conforme a idade. E sem ninguém só na rua o mundo não guarda nada.</summary>
    [Fact]
    public void Who_already_walks_is_not_left_waiting_and_an_ordinary_world_keeps_nothing()
    {
        Assert.Null(Build(childAge: 4).World.Stranded);
        var (world, clock) = ScenarioRunner.Create(7);
        clock.Run(world, 48);
        Assert.Null(world.Stranded);
        Assert.DoesNotContain("\"Stranded\"", WorldSnapshot.Serialize(world));
    }

    /// <summary>Salvar e abrir com ela só, e depois com ela nos braços de quem a achou, dá o mesmo mundo, nos dois formatos.</summary>
    [Fact]
    public void Saving_and_opening_with_a_child_alone_gives_the_same_world()
    {
        var s = Build();
        bool carried = false;
        for (int h = 0; h < 30 && s.World.Stranded is not null; h++)
        {
            string hash = WorldSnapshot.CanonicalHash(s.World);
            foreach (var back in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(s.World)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(s.World, out var _)) })
            {
                Assert.Equal(hash, WorldSnapshot.CanonicalHash(back));
                Assert.Equal(s.Entry!.Seeker, back.Stranded!.Children.Single().Seeker);
            }
            var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(s.World));
            s.Hour();
            s.Clock.Run(reopened, 1);
            Assert.Equal(WorldSnapshot.CanonicalHash(s.World), WorldSnapshot.CanonicalHash(reopened));
            carried |= s.Entry is { Carried: true };
        }
        Assert.True(carried);
    }
}
