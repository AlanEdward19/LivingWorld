using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cosmos.CosmosFixtures;

namespace LivingWorld.Tests.Unit.Cosmos;

/// <summary>#697 (ADR-0076): alguém enviado de um mundo que acaba cai aqui, é achado e criado por uma família. Cada elo lê o de antes.</summary>
public sealed class StrangerTests(ITestOutputHelper output)
{
    private sealed class Log : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public Action<WorldEvent>? On { get; set; }
        public void Record(WorldEvent evt) { Events.Add(evt); On?.Invoke(evt); }
        public WorldEvent One(WorldEventKind kind) => Assert.Single(Events, e => e.Kind == kind);
        public bool Any(WorldEventKind kind) => Events.Any(e => e.Kind == kind);
    }

    /// <summary>O cenário acelerado: um vizinho do mesmo sol, com gente que viaja, que acaba no dia 12. De lá aqui são dias.</summary>
    internal static CosmosRules Doomed(int stage = 4, bool ends = true, double massEarths = 2, Func<ExodusRules, ExodusRules>? change = null, FallRules? falls = null, double atDay = 12, double warningDays = 8)
    {
        var exodus = new ExodusRules { PerEnd = 1, Capsule = [new DesignPart(PartShape.Capsule, 2100, 1100, 1100, 12, 5, 0, JointKind.Fixed, -1, 0, 0, 0)] };
        return new CosmosRules
        {
            Home = new HomeSystemRules
            {
                Bodies = [new BodySpec
                {
                    Id = "neighbour", Kind = BodyKind.Rocky, SemiMajorAxisKm = 2.3e8, MassKg = massEarths * 5.9722e24, RadiusKm = 6371, RotationHours = 24,
                    Civilization = new Civilization("sp-far", 8e9, stage),
                }],
            },
            Events = new CosmosEventRules
            {
                Eclipses = false,
                Impacts = new ImpactRules { PerYearAbove1Kt = 0 },
                Storms = new SolarStormRules { PerYear = 0 },
                Supernovae = new SupernovaRules { PerCentury = 0 },
                Ends = new WorldEndRules
                {
                    PerCentury = 0,
                    Declared = ends ? [new WorldEndSpec { Id = "far", Target = "home_neighbour", Cause = WorldEndCause.GiantImpact, AtDay = atDay, WarningDays = warningDays, ImpactorMassKg = 6e23 }] : [],
                },
                Exodus = change?.Invoke(exodus) ?? exodus,
                Falls = falls,
            },
        };
    }

    private static (WorldState World, WorldClock Clock, Log Log) Village(CosmosRules? cosmos, ulong seed = 1)
    {
        var log = new Log();
        var (world, _) = ScenarioRunner.Create(seed: seed, initialPopulation: 40, historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 });
        world.UseCosmos(cosmos);
        return (world, new WorldClock(ScenarioRunner.DefaultSystems(), sink: log), log);
    }

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, new EventScheduler());

    private static void TickUntil((WorldState World, WorldClock Clock, Log Log) v, WorldEventKind kind)
    {
        for (int h = 0; h < 60 * 24 && !v.Log.Any(kind); h++) v.Clock.Tick(v.World);
        Assert.True(v.Log.Any(kind));
    }

    private static void Days((WorldState World, WorldClock Clock, Log Log) v, int days)
    {
        for (int h = 0; h < days * 24; h++) v.Clock.Tick(v.World);
    }

    /// <summary>A primeira semente em que exatamente um foge: o sorteio é da semente, não do teste.</summary>
    internal static ulong SeedWithOne(CosmosRules rules) => SeedWhere(rules, all => all.Count == 1 && all[0].Voyage.ArriveMs > all[0].End.StartMs);

    private static ulong SeedWhere(CosmosRules rules, Func<IReadOnlyList<Castaway>, bool> fits) =>
        Enumerable.Range(1, 200).Select(s => (ulong)s).First(s => fits(Of(rules, s).Events.Castaways(0, 40 * Day)));

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_child_of_a_dying_world_falls_is_found_and_is_raised_with_every_link_on_record()
    {
        var rules = Doomed();
        ulong seed = SeedWithOne(rules);
        var v = Village(rules, seed);
        Days(v, 40);

        var ended = v.Log.One(WorldEventKind.DistantWorldEnded);
        var fell = v.Log.One(WorldEventKind.StrangerFell);
        var found = v.Log.One(WorldEventKind.StrangerFound);
        var raised = v.Log.One(WorldEventKind.StrangerRaised);
        var id = new NpcId(long.Parse(found.Payload.Split('|')[0]));
        var taken = Assert.Single(v.Log.Events, e => e.Kind == WorldEventKind.OrphanTakenIn && e.Payload.StartsWith($"{id.Value}|", StringComparison.Ordinal));
        Assert.Equal((ended.EventId, fell.EventId, found.EventId, taken.EventId), (fell.CauseEventId, found.CauseEventId, taken.CauseEventId, raised.CauseEventId));
        foreach (var kind in new[] { ended.Kind, fell.Kind, found.Kind, raised.Kind }) Assert.Contains(v.World.Facts, f => f.Kind == kind);

        var child = v.World.FindNpc(id)!;
        Assert.True(child.IsAlive);
        Assert.InRange(child.AgeYears(v.World.CurrentDate), 0, 2);
        Assert.Null(child.MotherId);
        var home = v.World.FindHousehold(child.Household!.Value)!;
        Assert.Contains(home.Members, m => m != id && v.World.FindNpc(m)!.AgeYears(v.World.CurrentDate) >= 18);
        var caregiver = v.World.FindNpc(new NpcId(long.Parse(raised.Payload.Split('|')[1])))!;
        Assert.Equal(caregiver.FamilyName, child.FamilyName);
        var origin = Assert.Single(v.World.Sky!.Strangers!);
        Assert.Equal(("home_neighbour", "sp-far"), (origin.Body, origin.Species));
        Assert.Equal(2, origin.GravityG, 1);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("nada acaba")]
    [InlineData("não viajam")]
    [InlineData("desligado")]
    public void Without_the_cause_nobody_comes(string change)
    {
        ulong seed = SeedWithOne(Doomed());
        var v = Village(change switch
        {
            "nada acaba" => Doomed(ends: false),
            "não viajam" => Doomed(stage: 3),
            _ => Doomed(change: e => e with { PerEnd = 0 }),
        }, seed);
        Days(v, 40);
        Assert.False(v.Log.Any(WorldEventKind.StrangerFell));
        Assert.Null(v.World.Sky!.Strangers);
    }

    /// <summary>Ninguém viu, ninguém vai: a criança espera onde caiu, com a fome e a sede dela, e morre ali.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Nobody_goes_and_the_child_waits_hungry_until_it_dies()
    {
        var rules = Doomed(falls: new FallRules { SeenKm = 0, NoticeKm = 0 });
        var v = Village(rules, SeedWithOne(rules));
        TickUntil(v, WorldEventKind.StrangerFell);
        var fall = Assert.Single(v.World.Sky!.Falls!);
        var child = v.World.FindNpc(new NpcId(fall.Npc!.Value))!;
        var (place, thirst) = (child.CurrentLocation, child.ThirstAt(v.World.CurrentDate.TotalHours));
        Assert.Equal((new CellCoord(fall.X, fall.Y), SkyFallStage.Waiting), (place, fall.Stage));
        for (int h = 0; h < 12 && child.IsAlive; h++) v.Clock.Tick(v.World);
        Assert.Equal((place, null), (child.CurrentLocation, child.Household));
        Assert.True(child.ThirstAt(v.World.CurrentDate.TotalHours) < thirst);
        Days(v, 25);
        Assert.False(child.IsAlive);
        Assert.Equal(fall.Event, v.Log.One(WorldEventKind.StrangerLost).CauseEventId);
        Assert.False(v.Log.Any(WorldEventKind.StrangerFound));
        Assert.Equal(SkyFallStage.Done, v.World.Sky!.Falls![0].Stage);
    }

    /// <summary>Quem decide ir é quem anda até lá, quem acha e quem leva a criança a pé até a casa que a acolhe.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_one_who_decided_to_go_walks_there_finds_and_carries_the_child_home()
    {
        var rules = Doomed();
        var v = Village(rules, SeedWithOne(rules));
        CosmosEvent InTheSky() => Assert.Single(Landings.Window(v.World, 0, 40 * Day, k => k == CosmosEventKind.Arrival));
        for (int h = 0; h < 40 * 24 && InTheSky().Data.Cell is null; h++) v.Clock.Tick(v.World);
        Assert.True(InTheSky().StartMs - v.World.CurrentDate.TotalMilliseconds >= Day, $"#904: o lugar é conhecido um dia antes: {InTheSky().StartMs / 3.6e6:0.0} h, agora {v.World.CurrentDate.TotalHours}");
        Assert.Null(InTheSky().Data.LeavingId);
        Assert.InRange(InTheSky().Data.DiameterM!.Value, 2, 2.2);
        TickUntil(v, WorldEventKind.StrangerFell);
        SkyFall Fall() => v.World.Sky!.Falls![0];
        Assert.Equal([Fall().X, Fall().Y], InTheSky().Data.Cell!);
        Assert.Equal(Fall().Leaving, InTheSky().Data.LeavingId);
        for (int h = 0; h < 48 && Fall().Seeker is null; h++) v.Clock.Tick(v.World);
        var seeker = v.World.FindNpc(new NpcId(Fall().Seeker!.Value))!;
        var place = new CellCoord(Fall().X, Fall().Y);
        Assert.NotEqual(place, seeker.CurrentLocation);
        Assert.False(v.Log.Any(WorldEventKind.StrangerFound), "ninguém acha sem ir");
        var steps = new List<CellCoord>();
        void Seen(WorldEvent e) { if (e.Kind == WorldEventKind.StrangerFound) steps.Add(seeker.CurrentLocation); }
        v.Log.On = Seen;
        for (int h = 0; h < 48 && Fall().Stage != SkyFallStage.Done; h++) v.Clock.Tick(v.World);
        Assert.Equal([place], steps); // estava lá quando achou
        var found = v.Log.One(WorldEventKind.StrangerFound).Payload.Split('|');
        Assert.Equal(seeker.Id.Value.ToString(), found[1]);
        var child = v.World.FindNpc(new NpcId(long.Parse(found[0])))!;
        var house = v.World.FindHousehold(child.Household!.Value)!;
        // em casa ou, se quem mora lá já saiu, nos braços dele (#201: a pequena não fica só)
        if (child.CarriedBy is { } carrier) Assert.Contains(new NpcId(carrier), house.Members);
        else Assert.Equal(house.Location, child.CurrentLocation);

        // o casco fica lá, ninguém o leva, e continua depois de salvar e abrir
        var hull = Assert.Single(v.World.Invention!.Leavings!, l => l.Id == Fall().Leaving);
        Days(v, 30);
        var copy = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(v.World, out _));
        Assert.Contains(hull, copy.Invention!.Leavings!);
        Assert.Equal(v.World.Sky!.Falls, copy.Sky!.Falls);
        Assert.Equal(v.World.Sky.Ended, copy.Sky.Ended);
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World))));
    }

    /// <summary>No tempo de quem joga: a ida é vista passo a passo, e a criança volta nos braços, célula a célula, com quem a achou.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_the_time_of_who_plays_the_walk_there_and_back_is_seen()
    {
        var rules = Doomed(falls: new FallRules { GoChance = 1, NoticeKm = 5 });
        var v = Village(rules, SeedWithOne(rules));
        TickUntil(v, WorldEventKind.StrangerFell);
        SkyFall Fall() => v.World.Sky!.Falls![0];
        long start = v.World.CurrentDate.TotalMilliseconds;
        CellCoord At(Npc n) => LivingWorld.Simulation.Behavior.Decision.TravelPose.CellAt(v.World, n, v.World.CurrentDate.TotalMilliseconds);
        var (there, together) = (new HashSet<CellCoord>(), new HashSet<CellCoord>());
        for (int m = 0; m < 24 * 3600 && Fall().Stage != SkyFallStage.Done; m++)
        {
            v.Clock.Tick(v.World, 1000);
            if (Fall().Seeker is not { } id) continue;
            var (seeker, child) = (v.World.FindNpc(new NpcId(id))!, v.World.FindNpc(new NpcId(Fall().Npc!.Value))!);
            if (Fall().Stage == SkyFallStage.Waiting) there.Add(At(seeker));
            else if (At(seeker) == At(child)) together.Add(At(child));
        }
        Assert.Equal(SkyFallStage.Done, Fall().Stage);
        Assert.True(v.Log.Any(WorldEventKind.StrangerRaised));
        Assert.True(there.Count > 1, $"ida: {there.Count} células");
        Assert.True(together.Count > 1, $"volta: {together.Count} células; levou {(v.World.CurrentDate.TotalMilliseconds - start) / 60_000} min");
    }

    /// <summary>Dois fogem do mesmo mundo: ele acaba uma vez no registro, e é a causa das duas quedas.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_who_flee_the_same_world_share_one_ending()
    {
        var rules = Doomed();
        var v = Village(rules, SeedWhere(rules, all => all.Count == 2 && all.All(c => c.Voyage.ArriveMs > c.End.StartMs)));
        Days(v, 40);
        var ended = v.Log.One(WorldEventKind.DistantWorldEnded);
        var falls = v.Log.Events.Where(e => e.Kind == WorldEventKind.StrangerFell).ToList();
        Assert.Equal(2, falls.Count);
        Assert.All(falls, f => Assert.Equal(ended.EventId, f.CauseEventId));
        Assert.Equal(2, v.World.Sky!.Falls!.Select(f => (f.X, f.Y)).Distinct().Count());
    }

    /// <summary>Quem parte no primeiro aviso chega antes do fim: o registro só diz que o mundo acabou no dia em que acaba.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Who_arrives_before_the_end_does_not_announce_it()
    {
        var rules = Doomed(atDay: 30, warningDays: 28);
        ulong seed = SeedWhere(rules, all => all.Count == 1 && all[0].Voyage.ArriveMs < 25 * Day);
        var v = Village(rules, seed);
        TickUntil(v, WorldEventKind.StrangerFell);
        Assert.Null(v.Log.One(WorldEventKind.StrangerFell).CauseEventId);
        Assert.False(v.Log.Any(WorldEventKind.DistantWorldEnded));
        Days(v, 35);
        var ended = v.Log.One(WorldEventKind.DistantWorldEnded);
        Assert.InRange(ended.Tick, 30 * 24, 30 * 24 + 1);
    }

    /// <summary>Só vai quem está acordado, livre e é dono do próprio corpo.</summary>
    [Fact]
    public void Who_sleeps_and_who_a_player_drives_do_not_go()
    {
        var v = Village(Doomed(falls: new FallRules { GoChance = 1, WillWeight = 0, BusyShare = 1 }));
        var tick = Ctx(v.World);
        var fall = Landings.Aim(v.World, "teste", CosmosEventKind.Fall, 0, 5, 5, "pedra") with { Stage = SkyFallStage.Waiting };
        SkyFall Again() { Landings.Open(v.World, tick, Landings.Put(v.World, fall), 15); return v.World.Sky!.Falls![0]; }
        var grown = v.World.Npcs.Where(n => n.AgeYears(v.World.CurrentDate) >= 18 && n.Household is not null).ToList();
        foreach (var n in v.World.Npcs) n.SetCurrentAction(ActionType.Sleep, 0);
        Assert.Null(Again().Seeker);
        var one = grown[^1];
        one.SetCurrentAction(ActionType.Idle, 0);
        Assert.Equal(one.Id.Value, Again().Seeker);
        Assert.True(new LivingWorld.Simulation.Players.PlayerService(new Log()).Incarnate(v.World, one.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.Null(Again().Seeker);
    }

    /// <summary>O jogador vai se quiser: chega perto, toma a criança nos braços, ela anda com ele, e em casa passa a ser dele.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_player_can_find_the_child_and_take_it_home()
    {
        var rules = Doomed(falls: new FallRules { SeenKm = 0, NoticeKm = 0 });
        var v = Village(rules, SeedWithOne(rules));
        TickUntil(v, WorldEventKind.StrangerFell);
        var fall = v.World.Sky!.Falls![0];
        var npc = v.World.Npcs.First(n => n.IsAlive && n.AgeYears(v.World.CurrentDate) is >= 20 and < 50 && n.Household is { } h && !v.World.FindHousehold(h)!.IsHomeless);
        var service = new LivingWorld.Simulation.Players.PlayerService(v.Log);
        Assert.True(service.Incarnate(v.World, npc.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.DoesNotContain(LivingWorld.Simulation.Players.PlayerService.Reach(v.World, "alan")!, o => o.Kind == "fallen");

        npc.MoveTo(new CellCoord(fall.X, fall.Y), v.World.CurrentDate.TotalHours);
        var offer = LivingWorld.Simulation.Players.PlayerService.Reach(v.World, "alan")!.Single(o => o.Kind == "fallen");
        Assert.DoesNotContain(LivingWorld.Simulation.Players.PlayerService.Reach(v.World, "alan")!, o => o.Kind == "leaving" && o.Id == fall.Leaving);
        Assert.True(service.Interact(v.World, "alan", "fallen", offer.Id, "carry").IsSuccess);
        var child = v.World.FindNpc(new NpcId(offer.Id))!;
        Assert.Equal((SkyFallStage.Carried, null), (v.World.Sky.Falls[0].Stage, child.Household));

        npc.MoveTo(v.World.FindHousehold(npc.Household!.Value)!.Location, v.World.CurrentDate.TotalHours);
        Landings.WalkedBy(v.World, Ctx(v.World), npc);
        Assert.Equal((npc.Household, npc.CurrentLocation), (child.Household, child.CurrentLocation));
        Assert.Equal(SkyFallStage.Done, v.World.Sky.Falls[0].Stage);
    }

    /// <summary>Mira em qualquer lugar e cai em chão livre: fora do mapa, num prédio ou em cima de alguém, a célula livre mais perto.</summary>
    [Fact]
    public void It_lands_on_open_ground()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 1);
        var house = world.Buildings.First(b => b.Position is not null).Position!.Value;
        var someone = world.Npcs[0].CurrentLocation;
        int n = 0;
        foreach (var (x, y) in new[] { (-500L, 9_999L), (house.X, house.Y), (someone.X, someone.Y) })
        {
            var fall = Landings.Aim(world, $"t{n++}", CosmosEventKind.Fall, 0, x, y, "pedra");
            var cell = new CellCoord(fall.X, fall.Y);
            Assert.True(world.Map.TryGetCell(cell, out _));
            Assert.Null(LivingWorld.Simulation.Players.PlayerGround.BuildingIdAt(world, cell));
            Assert.Empty(world.AliveNpcIndex.At(cell));
        }
    }

    /// <summary>A mesma pessoa, de um mundo com o dobro da gravidade: mais músculo e menos altura, pelos expoentes do dado, e assim fica depois
    /// de um ano crescendo aqui.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_body_is_made_for_the_gravity_it_came_from()
    {
        ulong seed = SeedWithOne(Doomed());
        (Npc Child, WorldState World) Raise(double earths)
        {
            var v = Village(Doomed(massEarths: earths), seed);
            Days(v, 400);
            return (v.World.FindNpc(new NpcId(Assert.Single(v.World.Sky!.Strangers!).Npc))!, v.World);
        }
        var (light, _) = Raise(1);
        var (heavy, world) = Raise(2);
        Assert.Equal((light.Id, light.Sex, light.StatureGene), (heavy.Id, heavy.Sex, heavy.StatureGene));
        Assert.Equal(Math.Pow(2, -0.1), heavy.AdultHeight / light.AdultHeight, 2);
        Assert.InRange(heavy.MuscleMass / heavy.Weight / (light.MuscleMass / light.Weight), 1.3, 1.5); // 2^0,5 = 1,41
        Assert.True(heavy.IsAlive && heavy.Height > 0.6, $"{heavy.Height:0.00} m");

        var here = world.AliveNpcIndex.Alive.First(n => n.Sex != heavy.Sex);
        Assert.Equal((1.0, 0.0, 1.0), (Strangers.Fertility(world, here, here), Strangers.Fertility(world, heavy, here), Strangers.Fertility(world, heavy, heavy)));
        var (mother, father) = heavy.Sex == Sex.Female ? (heavy, here) : (here, heavy);
        var baby = new NpcId(world.NextNpcId);
        Strangers.OnBirth(world, baby, mother, father);
        var half = world.Sky!.Strangers![^1];
        Assert.Equal((baby.Value, "sp-far", 0L), (half.Npc, half.Species, half.FoundEvent));
        Assert.Equal(1.5, half.GravityG, 2); // metade de cada um

        string saved = WorldSnapshot.Serialize(world);
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(saved)));
        var binary = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _));
        Assert.Equal(world.Sky.Strangers, binary.Sky!.Strangers); // o formato dos saves
    }

    /// <summary>O mundo como o jogador cria pelo menu, sem pacote nem dado do teste, na primeira semente em que uma criança chega no primeiro ano.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void It_happens_in_a_world_made_from_the_menu()
    {
        var (seed, who) = MenuSkies.FirstChild("vila-pequena");
        var (world, clock) = MenuWorlds.Load("vila-pequena", seed);
        clock.Run(world, (int)(who.EndMs / Day + 15) * 24);
        WorldEventKind[] links = [WorldEventKind.DistantWorldEnded, WorldEventKind.StrangerFell, WorldEventKind.StrangerFound, WorldEventKind.StrangerRaised];
        Assert.Equal(links, world.Facts.Where(f => links.Contains(f.Kind)).OrderBy(f => f.Id.Value).Select(f => f.Kind));
        var stranger = Assert.Single(world.Sky!.Strangers!);
        var child = world.FindNpc(new NpcId(stranger.Npc))!;
        Assert.True(child.IsAlive);
        Assert.NotNull(child.Household);
        Assert.Equal((who.From.Id, who.From.GravityMs2 / Strangers.EarthGravity), (stranger.Body, stranger.GravityG)); // o corpo é do mundo de onde veio
    }

    /// <summary>O mundo salvo antes de o bloco existir segue como era: a mesma semente do menu, sem o bloco, não recebe ninguém.</summary>
    [Fact]
    public void Without_the_block_nobody_comes()
    {
        const long century = 36525L * Day;
        ulong seed = MenuSkies.FirstSeed("vila-pequena", "alguém que chega em cem anos", sky => sky.Events.Castaways(0, century).Count > 0);
        var cosmos = MenuWorlds.Load("vila-pequena", seed).World.Cosmos!;
        Assert.NotEmpty(cosmos.Events.Castaways(0, century));
        var without = cosmos.Rules with { Events = cosmos.Rules.Events with { Exodus = null } };
        Assert.Empty(Of(without, seed).Events.Castaways(0, century));
    }

    /// <summary>Enquanto ninguém chega, ter a regra ligada não muda a vida de ninguém.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Until_someone_comes_the_world_is_the_same()
    {
        ulong seed = SeedWithOne(Doomed());
        var on = Village(Doomed(), seed);
        var off = Village(Doomed(change: e => e with { PerEnd = 0 }), seed);
        long arrives = Of(Doomed(), seed).Events.Castaways(0, 40 * Day)[0].Voyage.ArriveMs;
        int before = (int)(arrives / Day) - 1;
        Days(on, before);
        Days(off, before);
        string Life(WorldState w) => string.Join(';', w.Npcs.Select(n => $"{n.Id.Value},{n.CurrentLocation},{n.Weight},{n.Wallet.Amount},{n.Health}"));
        Assert.Equal(Life(off.World), Life(on.World));
        Days(on, 10);
        Days(off, 10);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(off.World), WorldSnapshot.CanonicalHash(on.World));
        Assert.Equal(off.World.Npcs.Count + 1, on.World.Npcs.Count);
    }

    [Fact]
    public void The_sky_lists_who_is_coming_and_the_same_window_gives_the_same_answer()
    {
        var rules = Doomed();
        ulong seed = SeedWithOne(rules);
        var events = Of(rules, seed).Events;
        var who = Assert.Single(events.Castaways(0, 40 * Day));
        var arrival = Assert.Single(events.Window(0, 40 * Day, k => k == CosmosEventKind.Arrival));
        Assert.Equal(("home_neighbour", "giantImpact", who.Voyage.ArriveMs), (arrival.Data.SourceId, arrival.Data.Type, arrival.StartMs));
        Assert.Null(arrival.Lat); // onde cai depende de onde houver gente no dia
        Assert.InRange(who.Voyage.DepartMs, 4 * Day, 12 * Day); // entre o aviso e o fim
        Assert.True(who.Voyage.ArriveMs > who.Voyage.DepartMs);
        Assert.Equal(who, Of(rules, seed).Events.Castaways(0, 40 * Day)[0] with { End = who.End, From = who.From, People = who.People });
        Assert.Single(events.Castaways(who.Voyage.ArriveMs, who.Voyage.ArriveMs + 1));
        Assert.Empty(events.Castaways(who.Voyage.ArriveMs + 1, 40 * Day));
    }

    [Theory]
    [InlineData("{\"PerEnd\":-1}", "Events.Exodus.PerEnd")]
    [InlineData("{\"AgeYears\":{\"Min\":5,\"Max\":2}}", "Events.Exodus.AgeYears")]
    [InlineData("{\"AimErrorKm\":-1}", "Events.Exodus.AimErrorKm")]
    [InlineData("{\"Capsule\":[]}", "Events.Exodus.Capsule")]
    [InlineData("{\"Interfertility\":2}", "Events.Exodus.Interfertility")]
    public void Bad_data_is_refused_with_the_field(string exodus, string field)
    {
        var loaded = CosmosScenarioBlock.Load($"{{\"Cosmos\":{{\"Events\":{{\"Exodus\":{exodus}}}}}}}");
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    [Fact]
    public void How_often_it_happens_in_normal_worlds()
    {
        const long century = 36525L * Day;
        var rules = new CosmosRules { Events = new() { Exodus = new() } };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        int worlds = 0, people = 0;
        for (ulong seed = 1; seed <= 20; seed++)
        {
            var found = new CosmosWorld(rules, seed, PlanetRules.Earth, PlanetAstronomy.Calendar(PlanetRules.Earth)).Events.Castaways(0, century);
            if (found.Count > 0) worlds++;
            people += found.Count;
            foreach (var c in found) output.WriteLine($"{seed}: {c.Id} {c.Voyage.DistanceLy:0} al, {c.Voyage.ShipYears:0.0} anos a bordo, {c.From.GravityMs2:0.0} m/s2, chega no ano {c.Voyage.ArriveMs / Voyage.YearMs:0.0} com {c.ArriveAgeYears:0.0}");
        }
        output.WriteLine($"{people} em {worlds} de 20 mundos; {watch.ElapsedMilliseconds / 20.0:0.0} ms por mundo");
        Assert.InRange(worlds, 1, 10); // raro, não impossível
    }
}
