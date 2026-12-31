using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Map;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Snapshot;

namespace LivingWorld.Tests.Unit.Invention;

/// <summary>#187: a informação como grandeza do motor. O pedido de socorro tem origem, destino, meio e tempo de viagem; quem mora longe só
/// ajuda depois de ouvir; e o meio que encurta a espera é inventado, a partir de um oco que alguém já conhecia.</summary>
public class MessageTests
{
    private static readonly WorldCalendar Calendar = new(24, 30, 12);
    private static readonly CellCoord Home = new(1, 1), Far = new(9, 1), Middle = new(5, 1); // célula de ~250 m: 2 km e 1 km
    private static readonly SignalRules Signals = SignalRules.Default with { ContactM = 500 };

    /// <summary>Ninguém mora perto o bastante para notar que a casa parou: vale só o recado de quem sai dela.</summary>
    private static readonly SignalRules Unnoticed = Signals with { NoticeRangeM = 0 };

    private static readonly EconomyRules Economy = EconomyRules.Create(
        enabled: true, foodResourceId: 1, waterResourceId: 2,
        capacityByResourceLocation: new Dictionary<(int, int), long>(), spoilagePerDayByResource: new Dictionary<int, double>(),
        wageByProfession: new Dictionary<int, long>(), priceFloor: new Dictionary<int, long> { [1] = 1, [2] = 1 },
        priceCeiling: new Dictionary<int, long> { [1] = 5, [2] = 5 }, priceSensitivity: 0,
        demandBaselinePerNpc: new Dictionary<int, double>()).Value!;

    /// <summary>Um tronco oco (madeira), do tamanho que se carrega.</summary>
    internal static readonly DesignPart[] Hollow = [new(PartShape.Cylinder, 600, 400, 400, 30, 1, 0, JointKind.Fixed, -1, 0, 0, 0)];

    private sealed class Sink : IWorldEventSink
    {
        public List<(WorldEvent Event, long Ms)> Events { get; } = [];
        public WorldState? World;
        public void Record(WorldEvent evt) => Events.Add((evt, World!.CurrentDate.TotalMilliseconds));
        public WorldEvent Only(WorldEventKind kind) => Events.Single(e => e.Event.Kind == kind).Event;
        public int Count(WorldEventKind kind) => Events.Count(e => e.Event.Kind == kind);
        public long MsOf(WorldEventKind kind) => Events.First(e => e.Event.Kind == kind).Ms;
    }

    private sealed record Scene(WorldState World, WorldClock Clock, Sink Sink, Npc Needy, Npc Relative, Household House, Household Distant);

    /// <summary>A casa necessitada (uma adulta e o filho) e a mãe dela, com moeda de sobra, em <paramref name="where"/>.</summary>
    private static Scene Build(SignalRules? signals, CellCoord where, InventionRules? rules = null, int needyAge = 30, bool water = false, bool byHand = false)
    {
        var world = new WorldState(
            Calendar, 7, ScenarioRunner.DefaultMap(1, ScenarioRunner.RegionalCostWeights), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: Economy, familyRules: ScenarioRunner.DefaultFamilyRules,
            economyCatalog: new EconomyCatalog(new Dictionary<int, ProductionRecipe>(), [1], new Dictionary<int, int>()),
            naturalWaterRules: water ? NaturalWaterRules.Default : null);
        if (byHand) world.UsePresence(LivingWorld.Domain.Population.Presence.PresenceRules.Default);
        world.UseInvention((rules ?? ScenarioRunner.DefaultInventionRules) with { Signals = signals });
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 5, employees: [],
            stock: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1000, [new ResourceType(2)] = 1000 },
            treasury: Money.Zero, prices: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1, [new ResourceType(2)] = 1 }));

        var relative = Person(world, "mãe", 60, where, wallet: 100_000);
        var needy = Person(world, "filha", needyAge, Home, mother: relative.Id);
        var child = Person(world, "neto", 5, Home, mother: needy.Id);
        var house = House(world, 1, Home, needy, child);
        var distant = House(world, 2, where, relative);
        var sink = new Sink { World = world };
        return new Scene(world, new WorldClock([new MutualAidSystem(), new InventionSystem()], 1000, sink), sink, needy, relative, house, distant);
    }

    private static Npc Person(WorldState world, string name, int age, CellCoord at, NpcId? mother = null, long wallet = 0)
    {
        var npc = new Npc(world.NextNpcIdAndAdvance(), name, Sex.Female, WorldDate.Epoch(Calendar).AddYears(-age), new CultureId(1), at,
            motherId: mother, fatherId: null, household: null, health: 100,
            personality: Personality.Create(100, 50, 50, 50, 50, 50, 50, 100, 50, 50).Value!, profession: new ProfessionType(1), currentLocation: at, wallet: new Money(wallet));
        world.AddNpc(npc);
        return npc;
    }

    private static Household House(WorldState world, long id, CellCoord at, params Npc[] members)
    {
        var house = new Household(new HouseholdId(id), at, members[0].Id, members.Select(m => m.Id).ToList());
        foreach (var m in members) m.JoinHousehold(house.Id);
        world.AddHousehold(house);
        return house;
    }

    private static Design Own(WorldState world, Npc owner, IReadOnlyList<DesignPart>? parts = null)
    {
        var design = Design.Create(parts ?? Hollow, owner.Id.Value, 0, 0, 0, DesignOrigin.Derived);
        world.Invention!.AddDesign(design);
        (world.Invention.Signals ??= new SignalLedger()).Mark(design.Id);
        InventionSystem.AddItem(world, owner, design, 100, 0);
        return design;
    }

    // ---------------- a física do som ----------------

    [Fact]
    public void A_hollow_body_is_heard_past_the_voice_and_a_solid_one_is_not()
    {
        var rules = InventionRules.Default;
        var hollow = PhysicsEvaluator.Sound(Hollow, rules, SignalRules.Default);
        var solid = PhysicsEvaluator.Sound([Hollow[0] with { WallMm = 0 }], rules, SignalRules.Default);

        Assert.True(hollow.Works, hollow.ToString());
        Assert.True(hollow.RangeM > SignalRules.Default.VoiceRangeM);
        Assert.Equal(343_000 / (2 * 540), hollow.Hertz); // meio comprimento de onda dentro da cavidade
        Assert.Equal(FailureMode.Faint, solid.Failure);
        Assert.Equal(0, solid.RangeM);
    }

    [Fact]
    public void A_heavier_wall_radiates_less_a_louder_world_hides_it_and_thick_air_swallows_the_high_note()
    {
        var rules = InventionRules.Default;
        long Range(DesignPart part, SignalRules s) => PhysicsEvaluator.Sound([part], rules, s).RangeM;
        var s = SignalRules.Default;

        Assert.True(Range(Hollow[0] with { WallMm = 60 }, s) < Range(Hollow[0], s));
        Assert.InRange(Range(Hollow[0], s with { AudiblePwM2 = s.AudiblePwM2 * 4 }) * 2, Range(Hollow[0], s) - 2, Range(Hollow[0], s) + 2); // lei do quadrado
        var small = Hollow[0] with { LengthMm = 100, WidthMm = 100, HeightMm = 100 };
        Assert.True(Range(small, s with { AirAbsorptionM = 1000 }) < Range(small, s with { AirAbsorptionM = 1_000_000 }));
        Assert.Equal(FailureMode.Breaks, PhysicsEvaluator.Sound(Hollow, rules, s with { StrikeLoadKg = 1000 }, rules.Materials.Select(m => m with { TensileMPa = 0 }).ToList()).Failure);
    }

    // ---------------- o recado e a decisão de quem ouve ----------------

    [Fact]
    public void Without_the_block_the_distant_mother_helps_at_once_and_no_message_exists()
    {
        var scene = Build(null, Far);
        scene.Clock.Run(scene.World, 24);

        Assert.True(scene.Sink.Count(WorldEventKind.AidGiven) > 0);
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpAsked));
        Assert.Null(scene.World.Invention!.Signals);
        Assert.DoesNotContain("Signals", WorldSnapshot.Serialize(scene.World));
    }

    [Fact]
    public void Who_lives_near_knows_without_a_message()
    {
        var scene = Build(Signals, new CellCoord(2, 1));
        scene.Clock.Run(scene.World, 24);

        Assert.True(scene.Sink.Count(WorldEventKind.AidGiven) > 0);
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpAsked));
    }

    [Fact]
    public void On_foot_the_request_takes_the_walk_and_only_then_the_mother_helps()
    {
        var scene = Build(Signals, Far);
        scene.Clock.Run(scene.World, 48);

        var asked = scene.Sink.Only(WorldEventKind.HelpAsked);
        var heard = scene.Sink.Only(WorldEventKind.HelpHeard);
        var aid = scene.Sink.Events.First(e => e.Event.Kind == WorldEventKind.AidGiven);
        double hours = MapPathfinder.ShortestCost(scene.World.Map, Home, Far).Value;
        long traveled = scene.Sink.MsOf(WorldEventKind.HelpHeard) - scene.Sink.MsOf(WorldEventKind.HelpAsked);

        Assert.Contains("|a-pe|", asked.Payload);
        Assert.True(traveled >= (long)(hours * WorldMillis.PerHour), $"{traveled} ms para {hours} h");
        Assert.True(traveled < (long)(hours * WorldMillis.PerHour) + WorldMillis.PerHour);
        Assert.Equal(asked.EventId, heard.CauseEventId);
        Assert.Equal(heard.EventId, aid.Event.CauseEventId); // a decisão aponta para o recado
        Assert.True(aid.Ms >= scene.Sink.MsOf(WorldEventKind.HelpHeard));
    }

    [Fact]
    public void A_struck_hollow_with_an_agreed_code_carries_the_request_in_the_time_of_sound()
    {
        var foot = Build(Signals, Far);
        var struck = Build(Signals, Far);
        var design = Own(struck.World, struck.Needy);
        Assert.True(PhysicsEvaluator.Sound(design.Parts, struck.World.InventionRules!, Signals).RangeM > 0);
        var view = DesignQuery.Of(struck.World, design.Id).Value!; // #47: a ficha da peça diz como se usa e o mesmo alcance
        Assert.Equal(("signal", "strike"), (view.Function, view.UsePoints!.Single().Name));
        Assert.Equal((double)view.AudibleM, view.Measures!.Single().Magnitude);
        var loud = Signals with { AudiblePwM2 = 200 }; // noite quieta: o toque passa dos 2 km
        struck = Build(loud, Far);
        design = Own(struck.World, struck.Needy);
        struck.World.Invention!.Signals!.Agree(1, 2);
        foot.Clock.Run(foot.World, 48);
        struck.Clock.Run(struck.World, 48);

        var message = struck.World.Invention.Signals!.Messages.First();
        long meters = Messages.Meters(struck.World, Home, Far);
        Assert.Equal(design.Id, message.DesignId);
        Assert.Contains("|toque|", struck.Sink.Only(WorldEventKind.HelpAsked).Payload);
        long signs = message.ArriveMs - message.SentMs - meters * 1000 / loud.SoundMps;
        Assert.InRange(signs, 2 * 60_000L / loud.SignsPerMinute, 6 * 60_000L / loud.SignsPerMinute); // o som mais os sinais batidos
        var walked = foot.World.Invention!.Signals!.Messages.First();
        Assert.True((message.ArriveMs - message.SentMs) * 10 < walked.ArriveMs - walked.SentMs);
        Assert.Equal(struck.Sink.Only(WorldEventKind.HelpHeard).EventId, struck.Sink.Events.First(e => e.Event.Kind == WorldEventKind.AidGiven).Event.CauseEventId);
    }

    [Fact]
    public void Without_a_code_the_hollow_means_nothing_and_the_messenger_agrees_on_it()
    {
        var scene = Build(Signals with { AudiblePwM2 = 200 }, Far);
        Own(scene.World, scene.Needy);
        scene.Clock.Run(scene.World, 48);

        Assert.Contains("|a-pe|", scene.Sink.Events.First(e => e.Event.Kind == WorldEventKind.HelpAsked).Event.Payload);
        Assert.True(scene.World.Invention!.Signals!.Shares(1, 2));
    }

    [Fact]
    public void A_house_in_between_that_has_one_and_shares_codes_repeats_the_call()
    {
        HelpMessage Send(bool relay)
        {
            var scene = Build(Signals with { AudiblePwM2 = 3200 }, Far); // alcance entre 1 e 2 km: não chega direto
            Own(scene.World, scene.Needy);
            var between = Person(scene.World, "vizinha", 40, Middle);
            House(scene.World, 3, Middle, between);
            if (relay) Own(scene.World, between);
            var ledger = scene.World.Invention!.Signals!;
            ledger.Agree(1, 2); ledger.Agree(1, 3); ledger.Agree(3, 2);
            scene.Clock.Run(scene.World, 24);
            return ledger.Messages.First();
        }

        Assert.Equal((0, 0), (Send(relay: false).DesignId, Send(relay: false).Relays));
        var relayed = Send(relay: true);
        Assert.True(relayed.DesignId > 0);
        Assert.Equal(1, relayed.Relays);
    }

    // ---------------- quem está lá para ouvir e para bater ----------------

    private static Scene Struck(CellCoord? at = null)
    {
        var scene = Build(Signals with { AudiblePwM2 = 200 }, at ?? Far);
        Own(scene.World, scene.Needy);
        scene.World.Invention!.Signals!.Agree(1, 2);
        return scene;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nobody_hears_the_call_in_an_empty_house_and_it_has_to_be_sent_again(bool struck)
    {
        var scene = struck ? Struck() : Build(Signals, Far);
        scene.Relative.MoveTo(Middle, 0); // viajou
        scene.Clock.Run(scene.World, 24 * 3);

        Assert.True(scene.Sink.Count(WorldEventKind.HelpAsked) >= 2, "sem resposta, a casa manda outro");
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpHeard));
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.AidGiven));

        scene.Relative.MoveTo(Far, 0);
        scene.Clock.Run(scene.World, 24 * 3);
        Assert.True(scene.Sink.Count(WorldEventKind.HelpHeard) > 0);
        Assert.True(scene.Sink.Count(WorldEventKind.AidGiven) > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_is_away_is_told_on_the_way_back_by_whoever_stayed(bool struck)
    {
        var scene = struck ? Struck() : Build(Signals, Far);
        var stayed = Person(scene.World, "tio", 50, Far);
        scene.Distant.AddMember(stayed.Id);
        stayed.JoinHousehold(scene.Distant.Id);
        scene.Relative.MoveTo(Middle, 0);
        scene.Clock.Run(scene.World, 30);

        var kept = scene.World.Invention!.Signals!.Messages.Single(m => m.ReceiverId == scene.Relative.Id.Value);
        Assert.Equal(stayed.Id.Value, kept.KeeperId);
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpHeard));
        long back = scene.World.CurrentDate.TotalMilliseconds;
        scene.Relative.MoveTo(Far, 0);
        scene.Clock.Run(scene.World, 2);

        long heard = scene.Sink.MsOf(WorldEventKind.HelpHeard);
        Assert.InRange(heard, back, back + WorldMillis.PerHour);
        Assert.Equal(scene.Sink.Only(WorldEventKind.HelpHeard).EventId, scene.Sink.Events.First(e => e.Event.Kind == WorldEventKind.AidGiven).Event.CauseEventId);
        Assert.Equal(1, scene.Sink.Count(WorldEventKind.HelpAsked)); // o mesmo recado
    }

    [Fact]
    public void A_captive_does_not_hear_even_held_next_door()
    {
        var scene = Struck();
        scene.World.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default, new LivingWorld.Simulation.Crime.CrimeLedger());
        scene.World.Crime!.AddCaptivity(new LivingWorld.Simulation.Crime.Captivity { Victim = scene.Relative.Id.Value, Offender = 99, HoldX = Far.X, HoldY = Far.Y });
        scene.Clock.Run(scene.World, 48);

        Assert.True(scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpHeard));
    }

    /// <summary>Quem mora só não morre calado: o jovem e o idoso também andam até os seus. Só a criança não vai.</summary>
    [Theory]
    [InlineData(15, true)]
    [InlineData(83, true)]
    [InlineData(7, false)]
    public void Whoever_is_grown_and_on_their_feet_carries_the_message(int age, bool goes)
    {
        var scene = Build(Unnoticed, Far, needyAge: age);
        scene.Clock.Run(scene.World, 24 * 3);

        Assert.Equal(goes, scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
        Assert.Equal(goes, scene.Sink.Count(WorldEventKind.AidGiven) > 0);
    }

    /// <summary>Quem não tem mais ninguém pede ao vizinho: o de longe também precisa ser avisado, e o socorro dele aponta para o recado. Tem
    /// moeda e ainda não sabe comprar, como o órfão que fica com a casa: a ajuda vai em comida.</summary>
    [Fact]
    public void Someone_with_no_kin_left_sends_word_to_a_distant_neighbour_who_then_feeds_them()
    {
        var scene = Build(Signals, Far, needyAge: 15);
        var orphan = Person(scene.World, "órfão", 15, new CellCoord(1, 9));
        var alone = House(scene.World, 3, new CellCoord(1, 9), orphan);
        for (int i = 0; i < 4; i++)
            House(scene.World, 10 + i, new CellCoord(9, 9 + i), Person(scene.World, "vizinha", 40, new CellCoord(9, 9 + i))).Deposit(new ResourceType(1), 500);
        scene.Clock.Run(scene.World, 24 * 8);

        var given = scene.Sink.Events.FirstOrDefault(e => e.Event.Kind == WorldEventKind.AidGiven && e.Event.Payload.EndsWith("|food|vizinho", StringComparison.Ordinal)
            && e.Event.Payload.Split('|')[1] == $"{orphan.Id.Value}").Event;
        Assert.NotNull(given);
        var heard = scene.Sink.Events.Single(e => e.Event.EventId == given.CauseEventId).Event;
        Assert.Equal(WorldEventKind.HelpHeard, heard.Kind);
        Assert.Equal(given.Payload.Split('|')[0], heard.Payload.Split('|')[0]);
        Assert.True(alone.Stock.GetValueOrDefault(new ResourceType(1)) > 0);
    }

    [Theory]
    [InlineData(true)] // a dona do oco viajou: só a criança em casa
    [InlineData(false)] // só há criança na casa
    public void Without_a_grown_person_at_home_nobody_strikes_and_nobody_goes(bool away)
    {
        var scene = away ? Struck() : Build(Unnoticed with { AudiblePwM2 = 200 }, Far, needyAge: 7);
        if (away) scene.Needy.MoveTo(Middle, 0);
        else { Own(scene.World, scene.Needy); scene.World.Invention!.Signals!.Agree(1, 2); }
        scene.Clock.Run(scene.World, 48);

        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpAsked));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_house_in_between_only_repeats_the_call_with_someone_there_to_strike(bool home)
    {
        var scene = Build(Signals with { AudiblePwM2 = 3200 }, Far);
        Own(scene.World, scene.Needy);
        var between = Person(scene.World, "vizinha", 40, Middle);
        House(scene.World, 3, Middle, between);
        Own(scene.World, between);
        var ledger = scene.World.Invention!.Signals!;
        ledger.Agree(1, 3); ledger.Agree(3, 2);
        if (!home) between.MoveTo(new CellCoord(5, 9), 0);
        scene.Clock.Run(scene.World, 24);

        Assert.Equal(home, ledger.Messages.First().DesignId > 0);
    }

    // ---------------- a espera ----------------

    /// <summary>A espera é de quem pede, não de cada parente chamado: com um ou com três longe, o dia sem ninguém livre pesa um dia só.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void The_wait_counts_once_a_day_no_matter_how_many_relatives_are_called(int more)
    {
        var scene = Build(Signals, Far);
        for (int i = 0; i < more; i++)
        {
            var friend = Person(scene.World, "irmã", 40, new CellCoord(9, 2 + i), mother: scene.Relative.Id);
            House(scene.World, 10 + i, new CellCoord(9, 2 + i), friend);
            scene.World.GetOrCreateRelationship(new RelationshipKey(scene.Needy.Id, friend.Id), 0);
        }
        scene.Clock.Run(scene.World, 24); // um passo diário

        int waited = scene.World.Invention!.Signals!.Minds.Single(m => m.NpcId == scene.Needy.Id.Value).FrustrationMinutes;
        Assert.InRange(waited, 1, 24 * 60);
        if (more > 0) Assert.Equal(24 * 60, waited); // a única adulta já saiu: os outros esperam o dia
    }

    // ---------------- a água ----------------

    /// <summary>A água segue a mesma regra da comida: quem mora longe só manda se soube, e a remessa (ou a ida) aponta para o recado.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Water_from_far_away_also_waits_for_the_news(bool byHand)
    {
        Scene Dry(SignalRules? signals)
        {
            var scene = Build(signals, Far, needyAge: 7, water: true, byHand: byHand); // só crianças: ninguém busca água nem leva recado
            scene.Distant.Deposit(new ResourceType(2), 100);
            return scene;
        }
        int Water(Scene s) => s.Sink.Events.Count(e => e.Event.Kind == WorldEventKind.AidGiven && e.Event.Payload.EndsWith("|water", StringComparison.Ordinal))
            + (s.World.Encounters?.For(1).Count() ?? 0);

        var always = Dry(null);
        always.Clock.Run(always.World, 24 * 5);
        Assert.True(Water(always) > 0, "controle: sem o bloco a água vai na hora");

        var unaware = Dry(Unnoticed);
        unaware.Clock.Run(unaware.World, 24 * 5);
        Assert.Equal(0, Water(unaware));

        var told = Dry(Unnoticed);
        (told.World.Invention!.Signals ??= new SignalLedger()).Messages.Add(new HelpMessage(1, told.Needy.Id.Value, told.Relative.Id.Value, 0, 0, 0, 0, 0, EventId: 0));
        told.Clock.Run(told.World, 24 * 5);
        Assert.True(Water(told) > 0, "quem ouviu manda");
        if (!byHand) Assert.Equal(0, told.Sink.Events.First(e => e.Event.Payload.EndsWith("|water", StringComparison.Ordinal)).Event.CauseEventId);
    }

    /// <summary>A casa que parou (só crianças, ou todos de cama) não tem quem leve recado. Quem mora perto nota e vai ver: a água da
    /// casa dele, ou a de um parente a quem ele leva a notícia, chega a tempo. Longe de todos, ninguém nota.</summary>
    [Theory]
    [InlineData(5000, false, false, true)] // a avó, a 2 km, nota e vai
    [InlineData(1200, false, false, false)] // longe demais para notar
    [InlineData(1200, true, false, true)] // quem mora no meio do caminho nota e leva a notícia à avó
    [InlineData(1200, true, true, false)] // o do meio também está de cama
    public void A_house_where_nobody_can_leave_is_noticed_by_who_lives_near(int noticeRangeM, bool someoneBetween, bool alsoInBed, bool saved)
    {
        var scene = Build(Signals with { NoticeRangeM = noticeRangeM }, Far, water: true);
        InBed(scene.World, scene.Needy);
        scene.Distant.Deposit(new ResourceType(2), 100);
        if (someoneBetween)
        {
            var passer = Person(scene.World, "vizinho", 40, Middle);
            House(scene.World, 3, Middle, passer);
            if (alsoInBed) InBed(scene.World, passer);
        }
        scene.Clock.Run(scene.World, 24 * 2);

        var water = scene.Sink.Events.Where(e => e.Event.Kind == WorldEventKind.AidGiven && e.Event.Payload.Split('|') is [_, var to, _, "water"] && to == $"{scene.Needy.Id.Value}").ToList();
        Assert.Equal(saved, water.Count > 0);
        if (!saved) return;
        var heard = scene.Sink.Events.Single(e => e.Event.EventId == water[0].Event.CauseEventId).Event;
        Assert.Equal(WorldEventKind.HelpHeard, heard.Kind);
        var asked = scene.Sink.Events.Single(e => e.Event.EventId == heard.CauseEventId);
        Assert.Equal(WorldEventKind.HelpAsked, asked.Event.Kind);
    }

    /// <summary>Quem nota gasta a ida até a casa e a volta (o chão de cada sentido pesa diferente); o recado de quem sai dela, só a ida.</summary>
    [Fact]
    public void Going_to_see_takes_the_way_there_and_the_way_back()
    {
        long Minutes(bool inBed)
        {
            var scene = Build(Signals, Far, water: true);
            if (inBed) InBed(scene.World, scene.Needy);
            scene.Clock.Run(scene.World, 24 * 2);
            return long.Parse(scene.Sink.Events.First(e => e.Event.Kind == WorldEventKind.HelpAsked).Event.Payload.Split('|')[7], System.Globalization.CultureInfo.InvariantCulture);
        }

        long sent = Minutes(false);
        Assert.True(sent > 0);
        Assert.InRange(Minutes(true), sent * 3 / 2, sent * 5 / 2);
    }

    /// <summary>O vizinho mais perto está de cama: quem nota é o seguinte.</summary>
    [Fact]
    public void The_next_house_notices_when_the_nearest_is_in_bed_too()
    {
        var scene = Build(Signals with { NoticeRangeM = 1200 }, Far, water: true);
        InBed(scene.World, scene.Needy);
        var sick = Person(scene.World, "vizinho de cama", 40, new CellCoord(3, 1));
        House(scene.World, 3, new CellCoord(3, 1), sick);
        InBed(scene.World, sick);
        House(scene.World, 4, Middle, Person(scene.World, "vizinha", 40, Middle));
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.Contains(scene.Sink.Events, e => e.Event.Kind == WorldEventKind.HelpAsked && e.Event.Payload.StartsWith($"{scene.Needy.Id.Value}|", StringComparison.Ordinal));
    }

    private static void InBed(WorldState world, Npc npc) =>
        world.AddInfection(new LivingWorld.Domain.Health.Infection(npc.Id, 1, 24 * 60) { Symptomatic = true, Bedridden = true });

    // ---------------- quem não sai nem bate por outra razão ----------------

    private static void Hold(WorldState world, Npc npc, string by, LivingWorld.Simulation.Crime.CustodyKind kind = LivingWorld.Simulation.Crime.CustodyKind.Awaiting)
    {
        if (world.Crime is null) world.UseCrime(LivingWorld.Domain.Crime.CrimeRules.Default, new LivingWorld.Simulation.Crime.CrimeLedger());
        var at = npc.CurrentLocation; // preso ou cativo na porta de casa: é a prisão que o impede, não a distância
        if (by == "cativeiro")
            world.Crime!.AddCaptivity(new LivingWorld.Simulation.Crime.Captivity { Victim = npc.Id.Value, Offender = 99, HoldX = at.X, HoldY = at.Y });
        else
        {
            var court = world.Crime!.Court ??= new LivingWorld.Simulation.Crime.CourtLedger();
            court.Custody.Add(new LivingWorld.Simulation.Crime.Custody { Npc = npc.Id.Value, Kind = kind, X = at.X, Y = at.Y });
        }
        Assert.True(world.IsHeld(npc.Id));
    }

    /// <summary>Quem está preso ou sequestrado não leva o recado nem bate o toque da casa.</summary>
    [Theory]
    [InlineData("cadeia", false)]
    [InlineData("cativeiro", false)]
    [InlineData("cadeia", true)]
    [InlineData("cativeiro", true)]
    [InlineData("esconderijo", false)] // o banido escondido está em casa, e não aparece
    [InlineData("esconderijo", true)]
    public void Who_is_held_neither_carries_nor_strikes(string by, bool struck)
    {
        var scene = struck ? StruckUnnoticed() : Build(Unnoticed, Far);
        Hold(scene.World, scene.Needy, by, by == "esconderijo" ? LivingWorld.Simulation.Crime.CustodyKind.Hidden : LivingWorld.Simulation.Crime.CustodyKind.Awaiting);
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpAsked));
        Assert.True(Sends(struck) > 0, "solta, a mesma pessoa avisa");
    }

    /// <summary>#165: quem está na cadeia não ouve o recado que chega à casa dele, mesmo com a cadeia ao lado; o banido escondido em casa ouve.</summary>
    [Theory]
    [InlineData(LivingWorld.Simulation.Crime.CustodyKind.Sentence, false)]
    [InlineData(LivingWorld.Simulation.Crime.CustodyKind.Hidden, true)]
    public void A_prisoner_does_not_hear_but_who_hides_at_home_does(LivingWorld.Simulation.Crime.CustodyKind kind, bool hears)
    {
        var scene = Build(Signals, Far);
        Hold(scene.World, scene.Relative, "cadeia", kind);
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.True(scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
        Assert.Equal(hears, scene.Sink.Count(WorldEventKind.HelpHeard) > 0);
    }

    /// <summary>A casa cujo único adulto está preso é notada por quem mora perto, que leva a notícia.</summary>
    [Fact]
    public void The_house_of_someone_held_is_noticed_like_the_house_in_bed()
    {
        var scene = Build(Signals with { NoticeRangeM = 1200 }, Far);
        Hold(scene.World, scene.Needy, "cadeia");
        House(scene.World, 3, Middle, Person(scene.World, "vizinha", 40, Middle));
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.True(scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
    }

    /// <summary>A água também: quem pede é a tia, não a chefe presa.</summary>
    [Fact]
    public void Who_asks_for_water_is_not_the_held_head()
    {
        var scene = Build(Signals, Far, water: true);
        scene.Distant.Deposit(new ResourceType(2), 100);
        var aunt = Person(scene.World, "tia", 40, Home);
        scene.House.AddMember(aunt.Id);
        aunt.JoinHousehold(scene.House.Id);
        InBed(scene.World, aunt);
        InBed(scene.World, scene.Needy); // presa e doente: ninguém da casa busca água, e quem pede é a tia
        Hold(scene.World, scene.Needy, "cadeia");
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.All(scene.Sink.Events.Where(e => e.Event.Kind == WorldEventKind.HelpAsked), e => Assert.StartsWith($"{aunt.Id.Value}|", e.Event.Payload));
        Assert.True(scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
    }

    /// <summary>Outro da casa, solto, pede no lugar de quem está preso, e a espera pesa em quem pede.</summary>
    [Fact]
    public void Another_grown_member_asks_in_place_of_the_held_head()
    {
        var scene = Build(Unnoticed, Far);
        var aunt = Person(scene.World, "tia", 40, Home);
        scene.House.AddMember(aunt.Id);
        aunt.JoinHousehold(scene.House.Id);
        Hold(scene.World, scene.Needy, "cadeia");
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.StartsWith($"{aunt.Id.Value}|", scene.Sink.Events.First(e => e.Event.Kind == WorldEventKind.HelpAsked).Event.Payload);
        Assert.Equal(aunt.Id.Value, Assert.Single(scene.World.Invention!.Signals!.Minds).NpcId);
    }

    /// <summary>#151: quem cuida de um idoso não sai para levar o recado; de casa, ainda bate o toque.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 1)]
    public void Who_cares_for_an_elder_does_not_leave_but_can_strike(bool struck, int calls)
    {
        var scene = struck ? StruckUnnoticed() : Build(Unnoticed, Far);
        var elder = Person(scene.World, "avô", 85, Home);
        scene.House.AddMember(elder.Id);
        elder.JoinHousehold(scene.House.Id);
        var care = scene.World.HouseholdCareBook.EnsureElder(elder.Id.Value, 0);
        (care.Dependent, care.Caregiver) = (true, scene.Needy.Id.Value);
        scene.World.HouseholdCareBook.Touch();
        scene.Clock.Run(scene.World, 24);

        Assert.Equal(calls, scene.Sink.Count(WorldEventKind.HelpAsked));
        Assert.True(Sends(struck) > 0, "sem ninguém a cuidar, a mesma pessoa avisa");
    }

    /// <summary>O corpo que o jogador conduz não sai nem bate sozinho; largado, volta a avisar como os outros.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_body_someone_drives_never_goes_nor_strikes_by_itself(bool struck)
    {
        var scene = struck ? StruckUnnoticed() : Build(Unnoticed, Far);
        scene.Needy.Incarnate("jogador");
        scene.Clock.Run(scene.World, 24 * 2);
        Assert.Equal(0, scene.Sink.Count(WorldEventKind.HelpAsked));

        scene.Needy.ReleaseController();
        scene.Clock.Run(scene.World, 24 * 2);
        Assert.True(scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
    }

    /// <summary>A casa de quem não pode sair é notada pelo vizinho, e o vizinho preso, cuidando de alguém ou conduzido não vai.</summary>
    [Theory]
    [InlineData("livre", true)]
    [InlineData("preso", false)]
    [InlineData("cuida", false)]
    [InlineData("conduzido", false)]
    public void The_neighbour_who_notices_must_also_be_free_to_go(string state, bool told)
    {
        var scene = Build(Signals with { NoticeRangeM = 1200 }, Far);
        InBed(scene.World, scene.Needy);
        var neighbour = Person(scene.World, "vizinha", 40, Middle);
        House(scene.World, 3, Middle, neighbour);
        if (state == "preso") Hold(scene.World, neighbour, "cadeia");
        if (state == "conduzido") neighbour.Incarnate("jogador");
        if (state == "cuida")
        {
            scene.World.HouseholdCareBook.EnsureElder(scene.Relative.Id.Value, 0).Caregiver = neighbour.Id.Value;
            scene.World.HouseholdCareBook.Touch();
        }
        scene.Clock.Run(scene.World, 24 * 2);

        Assert.Equal(told, scene.Sink.Count(WorldEventKind.HelpAsked) > 0);
    }

    private static Scene StruckUnnoticed()
    {
        var scene = Build(Unnoticed with { AudiblePwM2 = 200 }, Far);
        Own(scene.World, scene.Needy);
        scene.World.Invention!.Signals!.Agree(1, 2);
        return scene;
    }

    /// <summary>Quantos pedidos saem da mesma cena sem impedimento nenhum: o controle dos testes de cima.</summary>
    private static int Sends(bool struck)
    {
        var scene = struck ? StruckUnnoticed() : Build(Unnoticed, Far);
        scene.Clock.Run(scene.World, 24);
        return scene.Sink.Count(WorldEventKind.HelpAsked);
    }

    // ---------------- o livro dos recados ----------------

    [Fact]
    public void The_code_agreed_with_a_house_that_is_gone_is_forgotten()
    {
        var scene = Struck();
        var ledger = scene.World.Invention!.Signals!;
        ledger.Agree(1, 77); // casa que não existe mais
        Assert.True(ledger.Shares(77, 1));
        scene.Clock.Run(scene.World, Calendar.HoursPerDay * (Calendar.DaysPerMonth + 1));

        Assert.Equal([new SharedCode(1, 2)], ledger.Codes);
        Assert.False(ledger.Shares(1, 77));
    }

    [Fact]
    public void The_messages_of_a_house_are_found_by_house_and_person_in_any_order_of_sending()
    {
        var ledger = new SignalLedger();
        foreach (var (house, person) in new[] { (5L, 2L), (1L, 9L), (5L, 1L), (3L, 4L), (1L, 2L) })
        {
            Assert.True(ledger.IndexOf(house, person) < 0);
            ledger.Messages.Insert(~ledger.IndexOf(house, person), new HelpMessage(house, 0, person, 0, 0, 0, 1, 0));
        }
        Assert.Equal([(1L, 2L), (1L, 9L), (3L, 4L), (5L, 1L), (5L, 2L)], ledger.Messages.Select(m => (m.HouseholdId, m.ReceiverId)));
        Assert.Equal(3, ledger.FirstOf(5));
        Assert.Equal(1, ledger.IndexOf(1, 9));
    }

    /// <summary>O que o observador lê do evento, campo por campo: quem pede, quem ouve, a cidade, o meio, a peça e a célula da casa que pede.</summary>
    [Fact]
    public void The_events_carry_each_field_in_the_position_the_observer_reads()
    {
        var scene = Struck();
        scene.Clock.Run(scene.World, 25);
        var asked = scene.Sink.Only(WorldEventKind.HelpAsked);
        var heard = scene.Sink.Only(WorldEventKind.HelpHeard);
        var message = scene.World.Invention!.Signals!.Messages.Single();
        long minutes = (message.ArriveMs - message.SentMs) / 60_000;

        Assert.Equal($"{scene.Needy.Id.Value}|{scene.Relative.Id.Value}|{scene.House.City.Value}|toque|{Home.X}|{Home.Y}|{message.DesignId}|{minutes}", asked.Payload);
        Assert.Equal($"{scene.Relative.Id.Value}|{scene.Needy.Id.Value}|toque|{message.DesignId}|0|{minutes}", heard.Payload);
        var seen = LivingWorld.Api.Visual.Observable.EventInvolvementReader.Read(scene.World, asked);
        Assert.Equal((scene.Needy.Id.Value, scene.Relative.Id.Value, "toque", message.DesignId), (seen.SubjectId, seen.OtherId, seen.Outcome, seen.DesignId));
        Assert.Equal(Home, LivingWorld.Api.Visual.Observable.EventInvolvementReader.LocationOf(scene.World, asked, seen));
    }

    // ---------------- inventar o meio ----------------

    private static readonly InventionRules Eager = ScenarioRunner.DefaultInventionRules with { BaseAttemptChancePm = 1000, FrustrationThresholdMinutes = 30 };

    /// <summary>Faz a pessoa que espera tentar mês a mês, sem outra coisa no mundo.</summary>
    private static void Try(Scene scene, int months)
    {
        var ledger = scene.World.Invention!.Signals ??= new SignalLedger();
        for (int m = 0; m < months; m++)
        {
            int i = ledger.MindIndex(scene.Needy.Id.Value);
            var mind = i >= 0 ? ledger.Minds[i] : new InventionMind(scene.Needy.Id.Value, 0, 0, 0, 0, FailureMode.None, null, 0);
            ledger.Put(mind with { FrustrationMinutes = 5000, NeedMl = 6000 });
            scene.Clock.Run(scene.World, Calendar.HoursPerDay * Calendar.DaysPerMonth);
            AtTheBench(scene);
        }
    }

    /// <summary>#196: a peça só anda com a pessoa na bancada. Aqui não há rotina: põe quem inventa lá até acabar cada etapa.</summary>
    private static void AtTheBench(Scene scene)
    {
        var world = scene.World;
        var origin = scene.Needy.CurrentLocation;
        long now = world.CurrentDate.TotalHours;
        while (PrototypeBench.Of(world, scene.Needy) is { } work)
        {
            work.Steps[0] = work.Steps[0] with { MinutesLeft = 1, Indoors = true };
            scene.Needy.MoveTo(new CellCoord(work.Steps[0].X, work.Steps[0].Y), now);
            work.SessionTick = now - 2;
            PrototypeBench.Clock(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler, scene.Sink), scene.Needy, now - 2, now);
        }
        scene.Needy.MoveTo(origin, now);
    }

    /// <summary>O meio de avisar passa pela mesma bancada das outras peças: sem ninguém lá, ele não fica pronto.</summary>
    [Fact]
    public void The_signal_is_made_at_the_bench_and_not_by_the_calendar()
    {
        var scene = Build(Signals, Far, Eager);
        var world = scene.World;
        var container = Design.Create(Hollow, scene.Relative.Id.Value, 0, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(container);
        world.Invention.Learn(new KnownDesign(scene.Needy.Id.Value, container.Id, 1000, DesignOrigin.Taught, 0));
        (world.Invention.Signals ??= new SignalLedger()).Put(new InventionMind(scene.Needy.Id.Value, 5000, 0, 0, 0, FailureMode.None, null, 0, NeedMl: 6000));
        for (int m = 0; m < 12 && !PrototypeBench.Busy(world, scene.Needy.Id.Value); m++) scene.Clock.Run(world, Calendar.HoursPerDay * Calendar.DaysPerMonth);
        Assert.True(PrototypeBench.Busy(world, scene.Needy.Id.Value));
        scene.Clock.Run(world, 24 * 40);
        Assert.Empty(world.Invention.Signals.Designs);

        AtTheBench(scene);
        Assert.Single(world.Invention.Signals.Designs);
    }

    /// <summary>#156: quem emigrou e foi para o arquivo frio não fica esperando resposta no livro.</summary>
    [Fact]
    public void Who_left_for_the_archive_no_longer_waits_for_an_answer()
    {
        var scene = Build(Signals, Far, Eager);
        var ledger = scene.World.Invention!.Signals ??= new SignalLedger();
        ledger.Put(new InventionMind(scene.Needy.Id.Value, 100, 0, 0, 0, FailureMode.None, null, 0, NeedMl: 6000));

        scene.World.ForgetBooksOf(scene.Needy.Id);

        Assert.Empty(ledger.Minds);
    }

    [Fact]
    public void Without_anything_hollow_to_strike_there_is_no_idea()
    {
        var scene = Build(Signals, Far, Eager);
        Try(scene, 12);

        Assert.Empty(scene.World.Invention!.Signals!.Designs);
        Assert.True(scene.World.InventionTally.SignalNoBase > 0);
    }

    [Fact]
    public void Waiting_turns_a_known_hollow_into_a_signal_and_the_signal_into_a_better_one_with_the_chain_traceable()
    {
        var scene = Build(Signals, Far, Eager);
        var world = scene.World;
        var container = Design.Create(Hollow, scene.Relative.Id.Value, 0, 0, 0, DesignOrigin.Invented);
        world.Invention!.AddDesign(container);
        world.Invention.Learn(new KnownDesign(scene.Needy.Id.Value, container.Id, 1000, DesignOrigin.Taught, 0));
        Try(scene, 60);

        var chains = world.Invention.Signals!.Designs.Select(id => DesignQuery.Of(world, id).Value!).Where(v => v.Lineage is { Count: >= 3 }).ToList();
        Assert.NotEmpty(chains);
        var chain = chains[0];
        Assert.Equal("signal", chain.Function);
        Assert.Equal(container.Id, chain.Lineage![^1].Id);
        Assert.All(chain.Lineage, link => Assert.NotNull(world.FindNpc(new NpcId(link.InventorId)))); // cada elo tem quem o fez
        var ranges = chain.Lineage.Take(chain.Lineage.Count - 1).Select(l => PhysicsEvaluator.Sound(world.Invention.FindDesign(l.Id)!.Parts, world.InventionRules!, Signals).RangeM).ToList();
        Assert.Contains(scene.Sink.Events, e => e.Event.Kind == WorldEventKind.DesignPrototyped && e.Event.Payload.Split('|')[1] == chain.Id.ToString());
        Assert.True(ranges.Max() > ranges.Min());
    }

    [Fact]
    public void Same_seed_same_messages_and_the_snapshot_carries_them()
    {
        string Hash() { var s = Build(Signals, Far, Eager); s.Clock.Run(s.World, 24 * 40); return WorldSnapshot.CanonicalHash(s.World); }
        Assert.Equal(Hash(), Hash());

        var scene = Build(Signals, Far, Eager);
        scene.Clock.Run(scene.World, 24 * 10);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(scene.World));
        Assert.Equal(WorldSnapshot.CanonicalHash(scene.World), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(scene.World.Invention!.Signals!.Messages, back.Invention!.Signals!.Messages);
    }

    // ---------------- a borda ----------------

    [Theory]
    [InlineData("""{"Invention":{"Signals":{"ContactM":-1}}}""", "Invention.Signals.ContactM")]
    [InlineData("""{"Invention":{"Signals":{"NoticeRangeM":-1}}}""", "Invention.Signals.NoticeRangeM")]
    [InlineData("""{"Invention":{"Signals":{"SignsPerMinute":0}}}""", "Invention.Signals.SignsPerMinute")]
    [InlineData("""{"Invention":{"Signals":{"SoundMps":"x"}}}""", "Invention.Signals.SoundMps")]
    [InlineData("""{"Invention":{"Signals":{"Drum":1}}}""", "Drum")]
    [InlineData("""{"Invention":{"Signals":3}}""", "Invention.Signals")]
    public void The_scenario_block_is_checked_at_the_edge_and_the_error_names_the_field(string json, string field)
    {
        var read = SignalScenarioBlock.Read(json);
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error);
    }

    [Fact]
    public void An_absent_block_is_the_world_of_always_and_an_empty_one_the_defaults()
    {
        Assert.Null(SignalScenarioBlock.Read("{}").Value);
        Assert.Equal(SignalRules.Default, SignalScenarioBlock.Read("""{"Invention":{"Signals":{}}}""").Value);
        Assert.Equal(5, SignalScenarioBlock.Read("""{"Invention":{"Signals":{"newsDays":5}}}""").Value!.NewsDays);
    }

    /// <summary>Do arquivo do cenário até o mundo, com a carga (#176) e a química (#177) ao lado: um bloco não apaga o outro, e o erro chega a quem abre o cenário.</summary>
    [Fact]
    public void The_scenario_file_turns_signals_on_beside_cargo_and_chemistry()
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(Observation.ObservatoryFixture.RepoRoot(), "scenarios", "test-living-village.json")))!.AsObject();
        Assert.Null(ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World.InventionRules!.Signals);

        root["Invention"] = System.Text.Json.Nodes.JsonNode.Parse("""{"Cargo": {}, "Chemistry": {}, "Signals": {"NewsDays": 5}}""");
        var rules = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World.InventionRules!;
        Assert.NotNull(rules.Cargo);
        Assert.NotNull(rules.Chemistry);
        Assert.Equal(5, rules.Signals!.NewsDays);

        root["Invention"] = System.Text.Json.Nodes.JsonNode.Parse("""{"Signals": {"NewsDays": -1}}""");
        Assert.Contains("Invention.Signals.NewsDays", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    /// <summary>Um mundo gravado pela <c>main</c> de antes da #187 reabre com o mesmo hash e segue sem recado: todos sabem na hora, como nasceu.</summary>
    [Fact]
    public void A_world_saved_before_messages_reopens_with_the_same_hash_and_goes_on_without_them()
    {
        var world = OldSaves.Open(OldSaves.Village);

        Assert.Equal(OldSaves.VillageHash, OldSaves.HashBeforeConversion(world));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 5);
        Assert.Null(world.InventionRules!.Signals);
        Assert.Null(world.Invention!.Signals);
        Assert.Equal(0, world.InventionTally.MessagesOnFoot);
    }
}
