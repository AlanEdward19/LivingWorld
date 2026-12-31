using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Multiverse;

/// <summary>#1166: a travessia em etapas dentro do mundo: o que interrompe, o que se percebe de longe, salvar no meio e o bloco ausente.</summary>
public class PassageTests
{
    private const string Power = "power.caminho";
    private const int Step = 100, PrepareMs = 3000, OpenMs = 2000, PassMs = 1000;

    private static PassageBreaks Breaks(int injury, bool refund, bool swept = false) => new()
    {
        Injury = new PassageBreak { Injury = injury, Refund = refund, Swept = swept },
        Held = new PassageBreak { Injury = injury + 1, Refund = refund, Swept = swept },
        Energy = new PassageBreak { Injury = injury + 2, Refund = refund, Swept = swept },
        GiveUp = new PassageBreak { Injury = injury + 3, Refund = refund, Swept = swept },
    };

    /// <summary>Uma passagem com etapas curtas e consequências diferentes em cada uma; ninguém reage se o teste não pede.</summary>
    internal static PassageRules Passage(PassageReactions? reactions = null, double lightM = 0, double soundM = 0, double tremorM = 0) => new()
    {
        Id = "caminho",
        Prepare = new PassageStage { Ms = PrepareMs, LightM = lightM, SoundM = soundM, TremorM = tremorM, Breaks = Breaks(0, refund: true) },
        Open = new PassageStage { Ms = OpenMs, Costs = ["carrier.health:4"], Breaks = Breaks(10, refund: false) },
        Pass = new PassageStage { Ms = PassMs, Breaks = Breaks(20, refund: false, swept: true) },
        Arrive = new PassageStage { Ms = 1000, Breaks = new PassageBreaks { Injury = new PassageBreak { Injury = 1 } } },
        Reactions = reactions ?? new PassageReactions { Flee = 0, Stop = 0, Follow = 0 },
    };

    internal static MultiverseRules Rules(params PassageRules[] passages) => new()
    {
        Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 },
        Passages = passages.Length == 0 ? null : passages,
    };

    private static (WorldState World, WorldClock Clock, Npc Carrier) World(MultiverseRules rules, string effect = "multiverse.cross", PowerTollDescriptor? toll = null, string cost = "carrier.health:2")
    {
        var (world, clock) = ScenarioRunner.Create(9, initialPopulation: 8, extraordinary: new ExtraordinaryScenarioData(true,
            [new PowerDescriptor(Power, "test", [effect], "Active", [cost], "Guaranteed", [], [], [], [], Energy: toll is null ? null : new PowerEnergyDescriptor(1000, []), Toll: toll)]));
        world.UsePlayers(PlayerRules.Default);
        world.UseMultiverse(rules);
        clock.Run(world, 24 * 5 + 10);
        clock.Tick(world, Step);
        var carrier = Adult(world, 0);
        world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(carrier.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        Stand(world, carrier, ArrivalSpot.For(world, carrier).Cell);
        return (world, clock, carrier);
    }

    private static Npc Adult(WorldState world, int index) => world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) is > 20 and < 60).ElementAt(index);

    /// <summary>De pé, acordado e sem precisar de nada, na rua.</summary>
    private static void Stand(WorldState world, Npc npc, CellCoord cell)
    {
        npc.SetBodyTask(null);
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        if (npc.Interior is not null) npc.ExitBuilding();
        npc.MoveTo(cell, world.CurrentDate.TotalHours);
        npc.SetHealth(100);
        foreach (string need in new[] { "hunger", "thirst", "sleep" }) npc.SetBuiltinNeedAtMs(need, 100, world.CurrentDate.TotalMilliseconds);
        world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + 20 * WorldMillis.PerHour);
    }

    private static TickContext Context(WorldState world) => new(world, world.Rng, world.Scheduler);

    private static void Use(WorldState world, Npc carrier)
    {
        var used = ExtraordinaryInvocationEngine.InvokeAuthored(world, Context(world), carrier.Id, Power, carrier.Id);
        Assert.True(used.IsSuccess, used.Error);
    }

    private static void Go(WorldState world, WorldClock clock, int ms)
    {
        for (int at = 0; at < ms; at += Step) clock.Tick(world, Step);
    }

    [Fact]
    public void Each_stage_takes_its_time_and_only_the_end_asks_the_host()
    {
        var (world, clock, carrier) = World(Rules(Passage()), "multiverse.jump:2");
        Use(world, carrier);
        Assert.Equal(98, carrier.Health);
        PassageStep? Now() => world.Multiverse!.OngoingOf(carrier.Id)?.Step;
        Assert.Equal(PassageStep.Prepare, Now());
        Assert.Empty(world.Multiverse!.Requests);
        Go(world, clock, PrepareMs - Step);
        Assert.Equal(PassageStep.Prepare, Now());
        Go(world, clock, Step);
        Assert.Equal((PassageStep.Open, 94), (Now(), carrier.Health)); // a abertura cobra a parte dela
        Go(world, clock, OpenMs);
        Assert.Equal(PassageStep.Pass, Now());
        Go(world, clock, PassMs);
        Assert.Null(world.Multiverse!.Ongoing);
        var request = Assert.Single(world.Multiverse.Requests);
        Assert.Equal((carrier.Id, Power, "caminho", true, false), (request.Npc, request.Source, request.Passage, request.Rolled is { Opened: true }, request.Crooked));
        Assert.Equal(["carrier.health:2", "carrier.health:4"], request.Costs);
    }

    public static TheoryData<int, BreakCause> Interruptions()
    {
        var cases = new TheoryData<int, BreakCause>();
        foreach (int step in new[] { (int)PassageStep.Prepare, (int)PassageStep.Open, (int)PassageStep.Pass })
            foreach (var cause in Enum.GetValues<BreakCause>()) cases.Add(step, cause);
        return cases;
    }

    /// <summary>Aceite (a) da #1166: interromper em cada etapa dá o que o dado declara, e a pessoa continua uma só.</summary>
    [Theory]
    [MemberData(nameof(Interruptions))]
    public void Interrupting_any_stage_gives_what_the_data_declares(int during, BreakCause cause)
    {
        var step = (PassageStep)during;
        var passage = Passage();
        var (world, clock, carrier) = World(Rules(passage));
        int people = world.Npcs.Count(n => n.Id == carrier.Id);
        Use(world, carrier);
        Go(world, clock, step switch { PassageStep.Prepare => 500, PassageStep.Open => PrepareMs + 500, _ => PrepareMs + OpenMs + 300 });
        Assert.Equal(step, world.Multiverse!.OngoingOf(carrier.Id)!.Step);
        int before = carrier.Health, hurt = 0;
        switch (cause)
        {
            case BreakCause.Injury:
                carrier.SetHealth(before - (hurt = 9));
                break;
            case BreakCause.Held:
                carrier.SetCombat(new CombatState { HeldBy = Adult(world, 1).Id.Value, HeldUntilMs = world.CurrentDate.TotalMilliseconds + 60_000 });
                Passages.OnHeld(world, Context(world), carrier);
                break;
            case BreakCause.Energy:
                carrier.SetCurrentActionAtMs(ActionType.Sleep, world.CurrentDate.TotalMilliseconds);
                break;
            default:
                Assert.Null(Passages.GiveUp(world, Context(world), carrier));
                break;
        }
        Go(world, clock, 400);
        var declared = passage.Stage(step).Breaks.Of(cause)!;
        int refund = declared.Refund ? 2 : 0; // no preparo só o poder cobrou
        Assert.Equal(before - hurt - declared.Injury + refund, carrier.Health);
        Assert.Null(world.Multiverse!.Ongoing);
        Assert.Equal(declared.Swept, world.Multiverse.Requests.Any(r => r.Npc == carrier.Id && r.Crooked && r.Rolled is { Result: ResolutionResult.PartialSuccess }));
        Assert.Equal((people, true, false), (world.Npcs.Count(n => n.Id == carrier.Id), carrier.IsAlive, carrier.IsAway));
    }

    private static void Throw(WorldState world, Npc npc, Npc by, double mps = 8) =>
        Impacts.Push(world, Context(world), npc, 1, 0, Impacts.MassKg(world, npc) * mps, Impacts.Blow, by, defended: false);

    /// <summary>#691 com #1191: quem é lançado no meio da passagem não desistiu dela: vale o que o dado diz de quem é seguro, na hora, e o fato diz quem o lançou.</summary>
    [Theory]
    [InlineData((int)PassageStep.Prepare)]
    [InlineData((int)PassageStep.Open)]
    [InlineData((int)PassageStep.Pass)]
    public void Being_thrown_breaks_the_passage_as_being_held_and_not_as_giving_up(int during)
    {
        var (world, clock, carrier) = World(Rules(Passage()));
        world.UsePlayers(PlayerRules.Default with { Impact = new BodyImpactRules { HarmPerEnergy = 0, FaintMps = 200 } });
        var by = Adult(world, 1);
        Use(world, carrier);
        Go(world, clock, (PassageStep)during switch { PassageStep.Prepare => 500, PassageStep.Open => PrepareMs + 500, _ => PrepareMs + OpenMs + 300 });
        Assert.Equal((PassageStep)during, world.Multiverse!.OngoingOf(carrier.Id)!.Step);
        int before = carrier.Health;
        var said = new BufferingWorldEventSink();
        Impacts.Push(world, new TickContext(world, world.Rng, world.Scheduler, said), carrier, 1, 0, Impacts.MassKg(world, carrier) * 8, Impacts.Blow, by, defended: false);
        Assert.Null(world.Multiverse!.Ongoing);
        var broken = Assert.Single(said.Pending(), e => e.Kind == WorldEventKind.PassageBroken);
        Assert.StartsWith($"{carrier.Id.Value}|{BreakCause.Held}|", broken.Payload);
        Assert.EndsWith($"|{by.Id.Value}", broken.Payload);
        var held = Passage().Stage((PassageStep)during).Breaks.Held!;
        Assert.Equal(before - held.Injury + (held.Refund ? 2 : 0), carrier.Health);
        Assert.True(Impacts.Down(world, carrier)); // segue no ar: a passagem que se fecha não o põe de pé
    }

    /// <summary>#691 com #1191: quem parte com o corpo no ar deixa aqui um corpo em chão firme; se a travessia volta atrás, ele não fica preso no ar.</summary>
    [Fact]
    public void Leaving_in_mid_air_leaves_no_body_hanging()
    {
        var (world, clock, carrier) = World(Rules(Passage()));
        world.UsePlayers(PlayerRules.Default with { Impact = new BodyImpactRules { FaintMps = 200 } });
        Throw(world, carrier, Adult(world, 1), mps: 14);
        Go(world, clock, 200);
        var thrown = carrier.Combat!.Thrown!;
        Assert.True(!thrown.Landed && PowerMobility.HeightM(world, carrier) > 0);
        carrier.SetHealth(100);
        Assert.True(thrown.Harm > 0);
        Crossing.Leave(world, Context(world), carrier, 5);
        Assert.Null(carrier.Combat?.Thrown);
        Assert.Equal(100 - thrown.Harm, carrier.Health); // o choque que o esperava, inteiro
        Go(world, clock, 2000);
        var back = Crossing.Undo(world, Context(world), world.Multiverse!.Absent.Single(a => a.Home == carrier.Id));
        Assert.Equal((true, false), (back.IsAlive, PowerCombat.IsHeld(world, back)));
        Assert.Null(back.Combat?.Thrown);
        Assert.Equal(0, PowerMobility.HeightM(world, back));
        Assert.Equal(back.CurrentLocation, PlayerGround.PoseOf(world, back));
        Assert.True(world.Map.TryGetCell(back.CurrentLocation, out var ground) && !ground.HasWater);
    }

    /// <summary>#691 com #1191: partir não salva de uma queda que mata: ele morre aqui, com quem responde por ela, e não há quem parta.</summary>
    [Fact]
    public void Leaving_in_mid_air_does_not_save_from_a_deadly_fall()
    {
        var (world, clock, carrier) = World(Rules(Passage()));
        world.UsePlayers(PlayerRules.Default with { Impact = new BodyImpactRules { FaintMps = 200 } });
        var by = Adult(world, 1);
        Throw(world, carrier, by, mps: 14);
        Go(world, clock, 200);
        carrier.SetHealth(carrier.Combat!.Thrown!.Harm);
        var said = new BufferingWorldEventSink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, said);
        Assert.False(Crossing.Ready(world, ctx, carrier));
        Assert.Throws<InvalidOperationException>(() => Crossing.Leave(world, ctx, carrier, 5));
        Assert.True(carrier is { IsAway: false, DeathDate: not null });
        Assert.DoesNotContain(world.Multiverse!.Absent, a => a.Home == carrier.Id);
        Assert.Single(said.Pending(), e => e.Kind is WorldEventKind.Homicide or WorldEventKind.Death);
        Assert.Contains(said.Pending(), e => e.Kind == WorldEventKind.BodyThrown && e.Payload.StartsWith($"{carrier.Id.Value}|{by.Id.Value}|", StringComparison.Ordinal));
        Assert.DoesNotContain(said.Pending(), e => e.Kind is WorldEventKind.TravelerDeparted or WorldEventKind.PlayerDisappeared);
    }

    [Fact]
    public void Walking_away_gives_up_and_a_cause_without_consequence_changes_nothing()
    {
        var (world, clock, carrier) = World(Rules(Passage() with { Prepare = new PassageStage { Ms = PrepareMs, Breaks = new PassageBreaks { Energy = new(), GiveUp = new() } } }));
        Use(world, carrier);
        carrier.SetHealth(50); // o ferimento não está declarado no preparo
        Go(world, clock, 1000);
        Assert.NotNull(world.Multiverse!.OngoingOf(carrier.Id));
        carrier.MoveTo(new CellCoord(carrier.CurrentLocation.X + 1, carrier.CurrentLocation.Y), world.CurrentDate.TotalHours);
        Go(world, clock, 400);
        Assert.Null(world.Multiverse!.Ongoing);
        Assert.Empty(world.Multiverse.Requests);
    }

    // --- #165: abrir a passagem dentro da cela ---

    private static Custody Jail(WorldState world, Npc npc, CustodyKind kind, bool onFile = true)
    {
        if (world.Crime is null) world.UseCrime(CrimeRules.Default);
        long now = world.CurrentDate.TotalHours, id = world.Crime!.NextCaseId++;
        if (onFile) world.Crime.Cases.Add(new CrimeCase { Id = id, Kind = CrimeKind.Assault, Accused = npc.Id.Value, Offender = npc.Id.Value, City = npc.City.Value, Tick = now });
        CourtCustody.Put(world, npc, kind, id, PlayerGround.PoseOf(world, npc), kind == CustodyKind.Sentence ? now + 480 : null, now);
        npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        return world.Crime.Court!.CustodyOf(npc.Id.Value)!;
    }

    /// <summary>A hora da cela deitaria o preso, e quem dorme larga a passagem.</summary>
    [Fact]
    public void The_hour_in_the_cell_does_not_break_the_passage_of_a_prisoner()
    {
        var slow = Passage() with { Prepare = new PassageStage { Ms = (int)(2 * WorldMillis.PerHour), Breaks = Breaks(0, refund: true) } };
        var (world, clock, carrier) = World(Rules(slow));
        Jail(world, carrier, CustodyKind.Sentence);
        Use(world, carrier);
        world.ReplaceNpcWakeAtMs(carrier.Id.Value, world.CurrentDate.TotalMilliseconds + 1000);
        Go(world, clock, 3000);
        Assert.NotEqual(ActionType.Sleep, carrier.CurrentAction);
        Assert.NotNull(world.Multiverse!.OngoingOf(carrier.Id));
    }

    [Theory]
    [InlineData(CustodyKind.Awaiting, true, "fuga", CrimeKind.Assault)]
    [InlineData(CustodyKind.Sentence, false, "fuga", CrimeKind.Escape)]
    [InlineData(CustodyKind.Asylum, true, "fuga_asilo", CrimeKind.Assault)]
    public void Leaving_the_cell_through_a_passage_is_an_escape_the_court_knows(CustodyKind kind, bool onFile, string how, CrimeKind wanted)
    {
        var (world, _, carrier) = World(Rules(Passage()));
        var held = Jail(world, carrier, kind, onFile);
        var court = world.Crime!.Court!;
        court.Bonds.Add(new BailBond { Npc = carrier.Id.Value, CaseId = held.CaseId, Payer = Adult(world, 1).Id.Value, City = held.City, Coin = 5 });
        var sink = new BufferingWorldEventSink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        var capsule = Crossing.Leave(world, ctx, carrier, 77);
        Assert.False(world.Crime.Holds(carrier.Id.Value));
        Assert.Contains(sink.Pending(), e => e.Kind == WorldEventKind.Released && e.Payload == $"{carrier.Id.Value}|{held.CaseId}|{how}|0|0");
        Assert.Empty(court.Bonds); // a fiança não volta a quem pagou
        Assert.DoesNotContain(world.Crime.Cases, c => c.Id == held.CaseId && !c.Closed);
        CourtSession.Daily(world, ctx, 1, courtDay: true);
        Assert.Equal((carrier.Id.Value, wanted), (Assert.Single(court.Outlaws).Npc, court.Outlaws[0].Kind)); // fora do alcance, mas não esquecido

        var court1 = world.CrimeRules!.Court! with { OutlawSpottedPerDay = 1, OutlawPardonChance = 0, PardonBond = 0, PardonRegard = 0, PardonPaid = 0 };
        world.UseCrime(world.CrimeRules with { Court = court1 }, world.Crime);
        Crossing.Settle(world, capsule.CrossingId);
        var back = Crossing.Arrive(world, ctx, capsule);
        Assert.Equal((carrier.Id, true, false), (back.Id, back.IsAlive, world.Crime.Holds(back.Id.Value)));
        CourtSession.Daily(world, ctx, 2, courtDay: false);
        Assert.Equal(CustodyKind.Awaiting, court.CustodyOf(back.Id.Value)!.Kind); // reconhecido na rua
        CourtSession.Daily(world, ctx, 3, courtDay: true);
        Assert.True(back.Emigrated); // sem perdão, banido
    }

    [Fact]
    public void The_hidden_outlaw_who_crosses_stays_an_outlaw_and_the_kidnapped_one_escapes_alive()
    {
        var (world, _, carrier) = World(Rules(Passage()));
        Jail(world, carrier, CustodyKind.Hidden);
        var court = world.Crime!.Court!;
        court.Outlaws.Add(new Outlaw { Npc = carrier.Id.Value, Kind = CrimeKind.Theft, City = carrier.City.Value });
        var sink = new BufferingWorldEventSink();
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        Crossing.Leave(world, ctx, carrier, 77);
        Assert.False(world.Crime.Holds(carrier.Id.Value));
        Assert.Equal(CrimeKind.Theft, Assert.Single(court.Outlaws).Kind);
        Assert.DoesNotContain(sink.Pending(), e => e.Kind == WorldEventKind.Released); // a cidade nem sabia que ele estava ali

        var (victim, offender) = (Adult(world, 0), Adult(world, 1));
        var cell = victim.CurrentLocation;
        world.Crime.Captives = [new Captivity { Victim = victim.Id.Value, Offender = offender.Id.Value, StartTick = ctx.CurrentTick, Motive = "resgate", HoldX = cell.X, HoldY = cell.Y }];
        Crossing.Leave(world, ctx, victim, 77);
        Assert.False(world.Crime.Holds(victim.Id.Value));
        Assert.Contains(sink.Pending(), e => e.Kind == WorldEventKind.KidnappingEnded && e.Payload.StartsWith($"{victim.Id.Value}|{offender.Id.Value}|fuga|", StringComparison.Ordinal));
        Assert.Equal((null, cell), (victim.DeathDate, victim.CurrentLocation));
    }

    // --- #1158: o preço do corpo e as etapas ---

    private static PowerTollDescriptor Toll(double perMissing = 1, double strain = 0, double percent = 0, params PowerHarmRule[] harms) => new(strain, 0, percent, perMissing, 0, harms);

    private static int Energy(WorldState world, Npc npc) => (int)(PowerEnergy.NowMilli(world, world.CarrierOf(npc.Id)!) / 1000);

    [Fact]
    public void A_crossing_tires_and_wounds_once_and_each_stage_only_charges_its_own()
    {
        var rules = Passage() with { Prepare = new PassageStage { Ms = PrepareMs, Costs = ["energy.spend:5"], Breaks = Breaks(0, refund: true) }, Open = new PassageStage { Ms = OpenMs, Costs = ["energy.spend:7"], Breaks = Breaks(10, refund: false) } };
        var (world, clock, carrier) = World(Rules(rules with { HurtFrom = 50 }), toll: Toll(1, 10, 1, new PowerHarmRule("wound:9", 1, 0, false, 0)), cost: "energy.spend:10");
        int before = Energy(world, carrier);
        Use(world, carrier);
        Assert.Equal((91, before - 15), (carrier.Health, Energy(world, carrier)));
        Go(world, clock, PrepareMs + OpenMs);
        Assert.Equal(PassageStep.Pass, world.Multiverse!.OngoingOf(carrier.Id)!.Step);
        Assert.Equal((91, before - 15 - 8), (carrier.Health, Energy(world, carrier))); // 7 com 10% do cansaço de um uso, e nenhuma ferida nova
        Assert.Equal(10, PowerToll.StrainOf(world, world.CarrierOf(carrier.Id)!, world.Extraordinary.Descriptors[0]), 3);
    }

    [Fact]
    public void Dying_of_the_price_of_a_stage_ends_the_crossing_unseen()
    {
        var rules = Passage(lightM: 50) with { Open = new PassageStage { Ms = OpenMs, LightM = 50, Costs = ["energy.spend:2000"], Breaks = Breaks(10, refund: false) } };
        var (world, clock, carrier) = World(Rules(rules), toll: Toll(), cost: "energy.spend:1");
        Use(world, carrier);
        var sink = new BufferingWorldEventSink(); // só o fim do preparo, com quem lê a história
        Go(world, clock, PrepareMs - Step);
        new WorldClock([new PassageSystem()], sink: sink).Tick(world, Step);
        Assert.False(carrier.IsAlive);
        Assert.Null(world.Multiverse!.Ongoing);
        Assert.Empty(world.Multiverse.Requests);
        Assert.Contains(sink.Pending(), e => e.Kind == WorldEventKind.Death);
        Assert.DoesNotContain(sink.Pending(), e => e.Kind == WorldEventKind.PassageStage && e.Payload.Contains("|Open|", StringComparison.Ordinal));
    }

    [Fact]
    public void The_price_of_opening_is_not_an_attack()
    {
        var (world, clock, carrier) = World(Rules(Passage() with { HurtFrom = 1 }), toll: Toll(1, 0, 0, new PowerHarmRule("wound:20", 1, 0, false, 0)), cost: "energy.spend:1");
        Use(world, carrier);
        Assert.Equal(80, carrier.Health);
        Go(world, clock, PrepareMs - Step);
        Assert.Equal(PassageStep.Prepare, world.Multiverse!.OngoingOf(carrier.Id)?.Step);
        carrier.SetHealth(70); // esta, sim, veio de fora
        Go(world, clock, Step);
        Assert.Null(world.Multiverse.Ongoing);
    }

    [Theory]
    [InlineData("wound:100", 0)]    // a ferida do uso
    [InlineData("", 2000)]          // o preço do preparo
    public void Dying_to_open_leaves_nothing_open(string harm, int prepare)
    {
        var rules = Passage() with { Prepare = new PassageStage { Ms = PrepareMs, Costs = prepare == 0 ? [] : [$"energy.spend:{prepare}"], Breaks = Breaks(0, refund: true) } };
        var (world, clock, carrier) = World(Rules(rules), toll: harm == "" ? Toll() : Toll(1, 0, 0, new PowerHarmRule(harm, 1, 0, false, 0)), cost: "energy.spend:1");
        var begun = new CrossingMeans(Power, null, null).Begin(world, Context(world), carrier, null, null, null);
        Assert.False(carrier.IsAlive);
        Assert.Equal("npcId: o preço do poder matou quem ia atravessar", begun.Error);
        Assert.Null(world.Multiverse!.Ongoing);
        Assert.Empty(world.Multiverse.Requests);
        Go(world, clock, PrepareMs);
        Assert.Empty(world.Multiverse.Requests);
    }

    /// <summary>O preço lido é o que a travessia inteira cobra, e o risco de morrer conta todas as etapas.</summary>
    [Fact]
    public void The_price_shown_is_what_the_whole_crossing_charges()
    {
        var rules = Passage() with
        {
            HurtFrom = 100,
            Prepare = new PassageStage { Ms = PrepareMs, Costs = ["energy.spend:300"] },
            Open = new PassageStage { Ms = OpenMs, Costs = ["energy.spend:400"] },
            Pass = new PassageStage { Ms = PassMs, Costs = ["energy.spend:301"] },
        };
        (WorldState, WorldClock, Npc) Fresh() => World(Rules(rules), toll: Toll(1, 10, 1), cost: "energy.spend:20");
        var (world, clock, carrier) = Fresh();
        int before = Energy(world, carrier);
        var price = PowersView.Of(world, Context(world), carrier).Powers[0].Price!;
        Assert.Equal(["energy.spend:1092"], price.Costs); // 20 + 300 + 440 + 332
        Assert.Equal((1092 - before, 0.0, true), (price.Health, price.DeathPercent, price.Dangerous));
        Use(world, carrier);
        Go(world, clock, PrepareMs + OpenMs + Step);
        Assert.InRange(100 - carrier.Health, 1, price.Health);
        Assert.InRange(100 - carrier.Health, price.Health - 1, price.Health);

        (world, _, carrier) = Fresh();
        carrier.SetHealth(price.Health); // sozinho, o custo do poder não o fere
        Assert.Equal(100, PowersView.Of(world, Context(world), carrier).Powers[0].Price!.DeathPercent);
        Assert.Equal(1.0, PowerToll.Gauge(world, carrier, world.Extraordinary.Descriptors[0]).Danger); // e quem decide sozinho também o pesa
    }

    [Fact]
    public void A_stage_that_cannot_be_paid_runs_out_of_energy()
    {
        var rules = Passage() with { Open = new PassageStage { Ms = OpenMs, Costs = ["carrier.health:60"], Breaks = new PassageBreaks { Energy = new PassageBreak { Refund = true } } } };
        var (world, clock, carrier) = World(Rules(rules with { HurtFrom = 100 }));
        Use(world, carrier);
        carrier.SetHealth(40);
        Go(world, clock, PrepareMs + Step);
        Assert.Null(world.Multiverse!.Ongoing);
        Assert.Empty(world.Multiverse.Requests);
        Assert.Equal(42, carrier.Health); // o que o poder cobrou voltou
    }

    /// <summary>Aceite (b) da #1166: fechar no meio de qualquer etapa e abrir de novo dá o mesmo mundo.</summary>
    [Theory]
    [InlineData(1200)]
    [InlineData(PrepareMs + 700)]
    [InlineData(PrepareMs + OpenMs + 400)]
    public void Saving_and_opening_in_the_middle_of_a_stage_changes_nothing(int at)
    {
        string Run(bool reopen)
        {
            var (world, clock, carrier) = World(Rules(Passage(new PassageReactions(), lightM: 40, soundM: 60, tremorM: 20)));
            Beside(world, carrier, Adult(world, 1), 8);
            Use(world, carrier);
            Go(world, clock, at);
            Assert.NotNull(world.Multiverse!.Ongoing);
            if (reopen)
            {
                world = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
                clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary));
            }
            Go(world, clock, 8000);
            Assert.Null(world.Multiverse!.Ongoing);
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Run(false), Run(true));
    }

    /// <summary>De pé a <paramref name="cells"/> células do portador, na rua livre mais perto disso.</summary>
    private static void Beside(WorldState world, Npc carrier, Npc other, int cells)
    {
        var here = carrier.CurrentLocation;
        foreach (var (dx, dy) in new[] { (cells, 0), (-cells, 0), (0, cells), (0, -cells), (cells, cells), (-cells, cells), (cells, -cells), (-cells, -cells) })
            if (ArrivalSpot.Near(world, other, new CellCoord(here.X + dx, here.Y + dy)) is { } cell && PlayerGround.OpenNeighbour(world, other, cell, here) is not null)
            {
                Stand(world, other, cell);
                return;
            }
        Assert.Fail("sem rua livre perto do portador");
    }

    /// <summary>#1453: quem sai de uma passagem não surge colado em quem já estava ali: o lugar com folga mais perto, sempre o mesmo, na ida e na volta para casa.</summary>
    [Fact]
    public void Who_comes_out_of_a_passage_has_room_around()
    {
        var (world, _, carrier) = World(Rules(Passage()));
        var other = Adult(world, 1);
        Beside(world, carrier, other, 1);
        var (from, taken) = (PlayerGround.PoseOf(world, carrier), PlayerGround.PoseOf(world, other));
        static int Apart(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        Assert.Equal(1, Apart(from, taken));

        var capsule = Crossing.Leave(world, Context(world), carrier, world.Seed) with { Passage = new CapsulePassage(Passage(), from) };
        var there = PassageGround.SpotFor(world, Context(world), carrier, capsule);
        Assert.Equal(there, PassageGround.SpotFor(world, Context(world), carrier, capsule));
        var back = Crossing.Arrive(world, Context(world), capsule);
        Assert.Equal(carrier.Id, back.Id);
        foreach (var at in new[] { there, PlayerGround.PoseOf(world, back) })
        {
            Assert.InRange(Apart(from, at), 1, 4);
            Assert.All(world.Npcs.Where(n => n.IsAlive && n.Id != carrier.Id && PlayerGround.FloorOf(n) == 0), n => Assert.True(Apart(at, PlayerGround.PoseOf(world, n)) > 1));
            Assert.Null(PlayerGround.BuildingIdAt(world, at));
        }
    }

    /// <summary>Quem vê de novo não acumula lembranças para sempre: a decisão lê todas as que marcam, a cada escolha.</summary>
    [Fact]
    public void Seeing_it_again_does_not_pile_up_lasting_memories()
    {
        var reactions = new PassageReactions { Flee = 5, Stop = 0, Follow = 0, HoldMs = 5000 };
        var (world, clock, carrier) = World(Rules(Passage(reactions, lightM: 11) with { Prepare = new PassageStage { Ms = 20_000, LightM = 11, Breaks = Breaks(0, true) } }));
        var near = Adult(world, 1);
        (int Lasting, int Common, int Danger) Kept() => (world.CanonicalMemories.Count(m => m.OwnerId == near.Id), world.VolatileMemories.Count(m => m.OwnerId == near.Id),
            world.TypedMemoriesOf(near.Id).Count);
        void See()
        {
            Beside(world, carrier, near, 5);
            Use(world, carrier);
            Assert.Contains(world.Multiverse!.OngoingOf(carrier.Id)!.Witnesses ?? [], w => w.Npc == near.Id);
            Assert.Null(Passages.GiveUp(world, Context(world), carrier));
        }
        var before = Kept();
        See();
        Assert.Equal((before.Lasting + 1, before.Common, before.Danger + 1), Kept());
        See();
        Assert.Equal((before.Lasting + 1, before.Common, before.Danger + 1), Kept());
    }

    [Theory]
    [InlineData("Flee")]
    [InlineData("Follow")]
    public void Who_is_in_a_cell_sees_the_passage_but_does_not_run(string wish)
    {
        double Of(string name) => name == wish ? 5 : 0;
        var reactions = new PassageReactions { Flee = Of("Flee"), Stop = 0, Follow = Of("Follow") };
        var (world, clock, carrier) = World(Rules(Passage(reactions, lightM: 11)));
        var near = Adult(world, 1);
        Beside(world, carrier, near, 5);
        Jail(world, near, CustodyKind.Sentence);
        var cell = PlayerGround.PoseOf(world, near);
        Use(world, carrier);
        Assert.Contains(world.Multiverse!.OngoingOf(carrier.Id)!.Witnesses!, w => w.Npc == near.Id && w.Moves == 0);
        Go(world, clock, PrepareMs + OpenMs + PassMs);
        Assert.Equal(cell, PlayerGround.PoseOf(world, near));
        Assert.Null(Assert.Single(world.Multiverse.Requests).With);
    }

    /// <summary>Aceite (c) da #1166: quem está perto percebe e reage conforme o dado e o temperamento; quem está longe, não.</summary>
    [Theory]
    [InlineData("Flee")]
    [InlineData("Stop")]
    [InlineData("Follow")]
    [InlineData("Remember")]
    public void Who_is_near_notices_and_reacts_and_who_is_far_does_not(string expected)
    {
        double Of(string name) => name == expected ? 5 : 0;
        var reactions = new PassageReactions { Flee = Of("Flee"), Stop = Of("Stop"), Follow = Of("Follow"), HoldMs = 5000 };
        var (world, clock, carrier) = World(Rules(Passage(reactions, lightM: 11) with { Prepare = new PassageStage { Ms = 20_000, LightM = 11, Breaks = Breaks(0, true) } }));
        var (near, far) = (Adult(world, 1), Adult(world, 2));
        Beside(world, carrier, near, 5);
        Beside(world, carrier, far, 24);
        Assert.InRange(PlayerCombat.MetersBetween(world, far, carrier), 12, 60);
        int memories = world.CanonicalMemories.Count(m => m.OwnerId == far.Id);
        double Apart() => PlayerCombat.MetersBetween(world, near, carrier);
        double began = Apart();
        Use(world, carrier);
        var witnesses = world.Multiverse!.OngoingOf(carrier.Id)!.Witnesses ?? [];
        var seen = Assert.Single(witnesses, w => w.Npc == near.Id);
        Assert.Equal((PassageSense.Light, expected), (seen.Sense, seen.Reaction.ToString()));
        Assert.DoesNotContain(witnesses, w => w.Npc == far.Id);
        Assert.Contains(world.CanonicalMemories, m => m.OwnerId == near.Id && m.Participants.Contains(carrier.Id));
        Go(world, clock, 10_000);
        Assert.Equal(memories, world.CanonicalMemories.Count(m => m.OwnerId == far.Id));
        switch (expected)
        {
            case "Flee":
                Assert.True(Apart() > began, $"{Apart()} > {began}");
                break;
            case "Stop":
                // alcançou: quase sempre segura; a força dos dois diz quanto
                Assert.True(Apart() < began, $"{Apart()} < {began}");
                break;
            case "Follow":
                Go(world, clock, 10_000 + OpenMs + PassMs);
                Assert.Equal([near.Id], Assert.Single(world.Multiverse!.Requests).With);
                break;
            default:
                Assert.Equal(began, Apart());
                break;
        }
    }

    /// <summary>#201: a criança no colo vai com quem a leva: quem corre até a passagem, e quem para no meio do caminho para abri-la.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_child_in_arms_stays_with_who_runs_or_stops_for_the_passage(bool runs)
    {
        var (world, clock, carrier) = World(Rules(Passage(new PassageReactions { Flee = 0, Stop = 0, Follow = runs ? 5 : 0 }, lightM: 11) with { Prepare = new PassageStage { Ms = 20_000, LightM = 11, Breaks = Breaks(0, true) } }));
        var adult = runs ? Adult(world, 1) : carrier;
        if (runs) Beside(world, carrier, adult, 5);
        var began = adult.CurrentLocation;
        var child = new Npc(world.NextNpcIdAndAdvance(), "filho", Sex.Male, world.CurrentDate.AddYears(-1), new CultureId(1), began, adult.Id, null,
            household: null, health: 100, personality: adult.Personality, profession: new ProfessionType(1), currentLocation: began, city: adult.City);
        child.SetBody(0.8, 12, 4);
        world.AddNpc(child);
        world.FindHousehold(adult.Household!.Value)!.AddMember(child.Id);
        child.JoinHousehold(adult.Household.Value);
        child.SetCarriedBy(adult.Id.Value);
        adult.SetArms(new ArmsLoad([child.Id.Value], 12_000));
        if (!runs)
        {
            long now = world.CurrentDate.TotalMilliseconds;
            adult.SetCurrentActionAtMs(ActionType.Travel, now - 20_000);
            var far = world.Households.Select(h => h.Location).MaxBy(at => Math.Abs(at.X - began.X) + Math.Abs(at.Y - began.Y));
            adult.SetTravelLeg(far, now + 20_000); // metade do caminho
            Assert.NotEqual(began, PlayerGround.PoseOf(world, adult));
        }
        Use(world, carrier);
        Go(world, clock, 10_000);
        Assert.NotEqual(began, adult.CurrentLocation);
        Assert.Equal(adult.CurrentLocation, child.CurrentLocation);
        Assert.Equal(adult.Id.Value, child.CarriedBy);
    }

    [Fact]
    public void Who_reaches_the_traveler_holds_them_and_the_passage_breaks()
    {
        for (int trial = 0; trial < 6; trial++) // a pegada tem chance; em seis travessias, alguma segura
        {
            var rules = Rules(Passage(new PassageReactions { Flee = 0, Stop = 5, Follow = 0 }) with { Prepare = new PassageStage { Ms = 20_000, LightM = 15, Breaks = Breaks(0, true) } });
            var (world, clock, carrier) = World(rules);
            var near = Adult(world, 1);
            for (int skip = 0; skip < trial; skip++) world.TouchMultiverse().TakeCrossingNumber(); // outro número, outro sorteio
            Beside(world, carrier, near, 4);
            Use(world, carrier);
            Go(world, clock, 8000);
            if (world.Multiverse!.Ongoing is not null) continue;
            Assert.Equal(near.Id.Value, carrier.Combat!.HeldBy);
            Assert.Empty(world.Multiverse.Requests);
            return;
        }
        Assert.Fail("ninguém conseguiu segurar em seis tentativas");
    }

    [Fact]
    public void The_ground_shakes_who_sleeps_and_sound_does_not_wake()
    {
        PassageSense? Asleep(PassageRules passage)
        {
            var (world, _, carrier) = World(Rules(passage));
            var near = Adult(world, 1);
            Beside(world, carrier, near, 4);
            near.SetCurrentActionAtMs(ActionType.Sleep, world.CurrentDate.TotalMilliseconds);
            Use(world, carrier);
            return world.Multiverse!.OngoingOf(carrier.Id)!.Witnesses?.FirstOrDefault(w => w.Npc == near.Id)?.Sense;
        }
        Assert.Null(Asleep(Passage(lightM: 30, soundM: 30)));
        Assert.Equal(PassageSense.Tremor, Asleep(Passage(lightM: 30, soundM: 30, tremorM: 30)));
    }

    /// <summary>Aceite (d) da #1166: sem etapas no dado, o pedido é o de sempre e nada novo entra no mundo salvo.</summary>
    [Fact]
    public void Without_stages_the_crossing_is_the_one_of_before()
    {
        var (world, _, carrier) = World(Rules());
        Use(world, carrier);
        var request = Assert.Single(world.Multiverse!.Requests);
        Assert.Equal(new CrossingRequest(carrier.Id, world.CurrentDate.TotalMilliseconds, Power, null, request.Costs), request);
        string saved = WorldSnapshot.Serialize(world);
        foreach (string field in new[] { "\"Passages\"", "\"Ongoing\"", "\"Marks\"", "\"Passage\"", "\"Rolled\"", "\"Crooked\"" })
            Assert.DoesNotContain(field, saved, StringComparison.Ordinal);
    }

    [Fact]
    public void One_hour_step_walks_the_same_stages()
    {
        var (world, clock, carrier) = World(Rules(Passage()));
        Use(world, carrier);
        clock.Tick(world);
        Assert.Null(world.Multiverse!.Ongoing);
        var request = Assert.Single(world.Multiverse.Requests);
        Assert.Equal(PrepareMs + OpenMs + PassMs, request.AtMs - (world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour * WorldMillis.PerHour - WorldMillis.PerHour) - Step);
    }

    /// <summary>No passo de uma hora, quem alcançaria a pessoa antes do fim da etapa alcança: a ordem é a do instante, não a de quem foi agendado antes.</summary>
    [Fact]
    public void One_hour_step_lets_who_runs_arrive_before_the_stage_ends()
    {
        var (world, clock, carrier) = World(Rules(Passage(new PassageReactions { Flee = 0, Stop = 0, Follow = 5 }, lightM: 11)));
        var near = Adult(world, 1);
        Beside(world, carrier, near, 4);
        Use(world, carrier);
        clock.Tick(world);
        Assert.Equal([near.Id], Assert.Single(world.Multiverse!.Requests).With);
    }

    [Fact]
    public void A_mark_on_the_ground_makes_the_next_crossing_easier_until_it_fades()
    {
        var (world, clock, carrier) = World(Rules(Passage()) with { Travel = new TravelRules { BaseDifficulty = 12 } });
        int plain = CrossingRoll.Difficulty(world, null, carrier);
        long now = world.CurrentDate.TotalMilliseconds;
        world.TouchMultiverse().Marked(new GroundMark(carrier.CurrentLocation, 2, 5, now, now + 5000));
        Assert.Equal(plain - 5, CrossingRoll.Difficulty(world, null, carrier));
        Go(world, clock, 5000);
        Assert.Equal(plain, CrossingRoll.Difficulty(world, null, carrier));
    }

    [Theory]
    [InlineData("""[{"Id":""}]""", "Passages[0].Id")]
    [InlineData("""[{"Id":"a"}]""", "Passages[0].Prepare.Breaks.Energy")]
    [InlineData("""[{"Id":"a","Prepare":{"Ms":-1}}]""", "Passages[0].Prepare.Ms")]
    [InlineData("""[{"Id":"a","Prepare":{"LightM":-2}}]""", "Passages[0].Prepare.LightM")]
    [InlineData("""[{"Id":"a","Prepare":{"Costs":["nada:1"],"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}}}]""", "Passages[0].Prepare.Costs[0]")]
    [InlineData("""[{"Id":"a","Prepare":{"Breaks":{"Energy":{"Swept":true}}}}]""", "Passages[0].Prepare.Breaks.Energy.Swept")]
    [InlineData("""[{"Id":"a","Resources":[3],"Prepare":{"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}}}]""", "Passages[0].Resources")]
    [InlineData("""[{"Id":"a","Prepare":{"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}},"Reactions":{"Flee":9}}]""", "Passages[0].Reactions.Flee")]
    [InlineData("""[{"Id":"a","Prepare":{"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}},"Mark":{"Days":0}}]""", "Passages[0].Mark.Days")]
    [InlineData("""[{"Id":"a","Prepare":{"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}},"Arrive":{"Costs":["carrier.health:1"]}}]""", "Passages[0].Arrive.Costs")]
    public void Bad_data_is_refused_with_the_field(string passages, string field)
    {
        var read = MultiverseScenarioBlock.Read("{\"Multiverse\":{\"Passages\":" + passages + "}}");
        Assert.False(read.IsSuccess);
        Assert.Contains(field, read.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void The_client_listens_to_the_event_that_starts_each_stage()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.sln"))) dir = dir.Parent;
        string gate = File.ReadAllText(Path.Combine(dir!.FullName, "client", "godot", "Scenes", "multiverse", "multiverse_gate.gd"));
        Assert.Contains($"const PASSAGE_STAGE := {(int)WorldEventKind.PassageStage} ", gate, StringComparison.Ordinal);
        Assert.Contains($"const PORTAL_OPENED := {(int)WorldEventKind.PortalOpened} ", gate, StringComparison.Ordinal);
        Assert.Contains($"const GUARDIAN_ACTED := {(int)WorldEventKind.GuardianActed} ", gate, StringComparison.Ordinal);
        Assert.Contains($"const SELF_MET := {(int)WorldEventKind.SelfMet} ", gate, StringComparison.Ordinal);
    }

    [Fact]
    public void A_passage_names_powers_that_exist() =>
        Assert.Equal("Multiverse.Passages[0].Powers[1]: poder desconhecido 'y'", Rules(Passage() with { Powers = ["x", "y"] }).UnknownPower(["x"]));
}
