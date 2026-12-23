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
    private static Scene Build(SignalRules? signals, CellCoord where, InventionRules? rules = null)
    {
        var world = new WorldState(
            Calendar, 7, ScenarioRunner.DefaultMap(1, ScenarioRunner.RegionalCostWeights), ScenarioRunner.DefaultPopulationCatalog,
            ScenarioRunner.DefaultPopulationRules, ScenarioRunner.DefaultNeedsRules, ScenarioRunner.DefaultActionCatalog,
            ScenarioRunner.DefaultLifeStageRules, economyRules: Economy, familyRules: ScenarioRunner.DefaultFamilyRules,
            economyCatalog: new EconomyCatalog(new Dictionary<int, ProductionRecipe>(), [1], new Dictionary<int, int>()));
        world.UseInvention((rules ?? ScenarioRunner.DefaultInventionRules) with { Signals = signals });
        world.AddWorkplace(new Workplace(
            world.NextWorkplaceIdAndAdvance(), new LocationType(1), Home, 5, employees: [],
            stock: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1000, [new ResourceType(2)] = 1000 },
            treasury: Money.Zero, prices: new Dictionary<ResourceType, long> { [new ResourceType(1)] = 1, [new ResourceType(2)] = 1 }));

        var relative = Person(world, "mãe", 60, where, wallet: 100_000);
        var needy = Person(world, "filha", 30, Home, mother: relative.Id);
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
        }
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

    /// <summary>Um mundo gravado pela <c>main</c> de antes da #187 reabre com o mesmo hash e segue sem recado: todos sabem na hora, como nasceu.</summary>
    [Fact]
    public void A_world_saved_before_messages_reopens_with_the_same_hash_and_goes_on_without_them()
    {
        var world = OldSaves.Open(OldSaves.Village);

        Assert.Equal(OldSaves.VillageHash, WorldSnapshot.CanonicalHash(world));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 5);
        Assert.Null(world.InventionRules!.Signals);
        Assert.Null(world.Invention!.Signals);
        Assert.Equal(0, world.InventionTally.MessagesOnFoot);
    }
}
