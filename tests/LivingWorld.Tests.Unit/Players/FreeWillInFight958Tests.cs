using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;
using LivingWorld.Tests.Shared.Snapshot;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#958: com o livre-arbítrio ligado, soltar as teclas conta como "sem ordem". No meio de uma luta, ou com uma forma ativa, o corpo conduzido fica onde está até o jogador mandar; o que o está
/// matando vence. Quem ninguém conduz não muda.</summary>
public class FreeWillInFight958Tests
{
    private const string Shape = "maior", Outfit = "manto", Burning = "brasa-viva";

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static long Ms(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>A casa do sandbox às 14 h, no passo fino: Dona Lúcia à toa, com um poder que tem três formas (com prazo de um dia, ligada como uma roupa, que gasta a reserva), e outra pessoa.</summary>
    private static (WorldState World, WorldClock Clock, Npc Who, Npc Other) Load(bool player = true, bool selfCare = true, bool pastimes = true)
    {
        var root = SandboxFixtures.Parse();
        if (!pastimes) SandboxFixtures.WithoutPastimeSessions(root)["DayPlan"]!.AsObject().Remove("pastimes"); // fica mesmo à toa
        if (!selfCare) root["SelfCare"] = new JsonObject { ["Enabled"] = false };
        root["Seed"] = 11;
        root["StartHour"] = 14;
        SmallMaps.OldNeighborhood(root); // #468: numa planta em cada cinco a pia não cabe e ninguém bebe em casa; no bairro de hoje, na semente 11, é a da Dona Lúcia
        root["Extraordinary"] = JsonNode.Parse($$"""
            { "Enabled": true, "Descriptors": [ { "Id": "brasa", "Source": "teste", "Mode": "Active", "Reliability": "Guaranteed", "Effects": ["attribute.strength:1"], "Costs": [],
              "Energy": { "Max": 100, "Start": 0.5, "ChargePerSecond": 1 },
              "Forms": [ { "Id": "{{Shape}}", "Effects": ["attribute.strength:2"], "Powers": [], "DurationMs": 86400000 },
                         { "Id": "{{Outfit}}", "Effects": ["attribute.strength:2"], "Powers": [] },
                         { "Id": "{{Burning}}", "Effects": ["attribute.strength:2"], "Powers": [], "DrainPerSecond": 0.01 } ] } ] }
            """);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        clock.Tick(world, 1000);
        var who = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        ObjectUsage.Stop(world, Ctx(world), who);
        who.SetUseQueue(null);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, Ctx(world), who.Id, "brasa").IsSuccess);
        if (player) Assert.True(PlayerCommands.Incarnate(world, Ctx(world), who.Id, "alan").IsSuccess);
        who.SetCurrentActionAtMs(ActionType.Idle, Ms(world));
        foreach (var need in new[] { "hunger", "thirst", "sleep", "hygiene", "bladder", "fun", "social" }) Set(world, who, need, 95);
        return (world, clock, who, world.Npcs.First(n => n.IsAlive && n.Id != who.Id && n.AgeYears(world.CurrentDate) >= 18));
    }

    private static void Set(WorldState world, Npc npc, string need, double level) =>
        HomeLife.Add(world, npc, need, level - HomeLife.Value(world, npc, need, Ms(world))!.Value, Ms(world));

    /// <summary>Um golpe de verdade, pelo caminho do impacto de um poder.</summary>
    private static void Blow(WorldState world, Npc from, Npc to) => PowerCombat.Hit(world, Ctx(world), from, to, "fogo", 3, Ms(world));

    private static void Take(WorldState world, Npc npc, string form = Shape) => Assert.True(PowerForms.Switch(world, Ctx(world), npc, form).IsSuccess);

    /// <summary>O que o cliente lê do corpo. Quem não tem emprego, conta nem aviso não tem visão nenhuma: um aviso qualquer a abre, como o crítico faz no jogo.</summary>
    private static CareerView View(WorldState world, Npc npc)
    {
        if (CareerViews.Of(world, npc) is { } view) return view;
        world.Careers!.Notify(Ms(world), npc.Id.Value, npc.Household?.Value ?? 0, "teste", "teste", 0, null, 40);
        return CareerViews.Of(world, npc)!;
    }

    private static bool Wakes(WorldState world, Npc npc) => CriticalNeeds.OnWake(world, Ctx(world), npc, Ms(world));

    private static bool Serves(WorldState world, Npc npc, string need) =>
        npc.BodyTask is { Action: ObjectUsage.Action, Use: { } use } task
        && ObjectUsage.Resolve(world, task.Building, task.Piece, use).Value!.Use.Effects.Any(e => e.Need == need && e.PerHour > 0);

    /// <summary>O controle: sem luta nem forma, a mesma necessidade leva o corpo.</summary>
    [Fact]
    public void Without_a_fight_or_a_form_the_body_goes_to_care_for_itself()
    {
        var (world, _, who, _) = Load();
        Set(world, who, "bladder", 3);
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "bladder"));
    }

    /// <summary>#1010: parado há mais de 2 h (o fim da ação "à toa" já passou), a necessidade que cruza a linha de procura leva o corpo no passo em que cruza. Sem a regra, só no olhar de hora em hora.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Idle_for_more_than_two_hours_it_goes_in_the_step_the_need_crosses_the_line(bool selfCare)
    {
        var (world, clock, who, _) = Load(selfCare: selfCare, pastimes: false);
        const int Step = 10_000;
        who.SetControlledAction(ActionType.Idle);
        long start = Ms(world), crossed = 0;
        double line = Math.Max(CriticalNeeds.RulesOf(world)!.Below["hygiene"], CriticalNeeds.RulesOf(world)!.Seek!["hygiene"]);
        double perHour = CriticalNeeds.LazyOf(who, "hygiene")!.Value.DecayRatePerHour;
        while (Ms(world) < start + 4 * WorldMillis.PerHour && !ObjectUsage.Active(who))
        {
            foreach (var need in new[] { "hunger", "thirst", "sleep", "bladder", "fun", "social" }) Set(world, who, need, 100);
            if (Ms(world) == start) Set(world, who, "hygiene", line + 2.6 * perHour); // cruza 2 h 36 min depois
            clock.Tick(world, Step);
            if (crossed == 0 && HomeLife.Value(world, who, "hygiene", Ms(world)) < line) crossed = Ms(world);
        }

        Assert.True(crossed > start + 2 * WorldMillis.PerHour && Serves(world, who, "hygiene"), $"{(Ms(world) - start) / 60000} min, {crossed - start} {who.BodyTask?.Use} {string.Join(' ', new[] { "hunger", "thirst", "sleep", "hygiene", "bladder", "fun", "social" }.Select(n => $"{n}={HomeLife.Value(world, who, n, Ms(world)):F0}"))}");
        if (selfCare) Assert.InRange(Ms(world) - crossed, 0, Step);
        else Assert.True(Ms(world) - crossed > 10 * Step, $"{(Ms(world) - crossed) / 1000} s");
    }

    /// <summary>O golpe dado e o recebido seguram o corpo, com a necessidade crítica que não mata; um minuto sem golpe devolve o livre-arbítrio, e ele vai na hora, sem esperar a próxima olhada.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_a_fight_the_body_stays_and_when_it_ends_the_free_will_comes_back(bool strikes)
    {
        var (world, clock, who, other) = Load();
        Set(world, who, "bladder", 3);
        if (strikes) Blow(world, who, other); else Blow(world, other, who);

        Assert.True(who.Combat!.FightUntilMs > Ms(world));
        Assert.False(Wakes(world, who));
        Assert.True(CriticalNeeds.FreeWillOn(world, who)); // o botão segue ligado
        while (Ms(world) + 1000 < who.Combat.FightUntilMs)
        {
            clock.Tick(world, 1000);
            Assert.False(ObjectUsage.Active(who), $"largou a luta para {who.BodyTask?.Use}");
        }

        long over = who.Combat.FightUntilMs;
        while (Ms(world) < over + 5000 && !ObjectUsage.Active(who)) clock.Tick(world, 1000);
        Assert.True(Serves(world, who, "bladder"), $"acabada a luta, fez {who.BodyTask?.Use ?? "nada"}");
    }

    /// <summary>Quem mata de um golpe não tem revide nem despertar por perto: o fim da luta o acorda mesmo assim.</summary>
    [Fact]
    public void Who_only_strikes_also_wakes_when_the_fight_ends()
    {
        var (world, clock, who, other) = Load();
        Set(world, who, "bladder", 3);
        other.SetHealth(1);
        world.ReplaceNpcWakeAtMs(who.Id.Value, Ms(world) + 5 * WorldMillis.PerHour);

        Blow(world, who, other);

        Assert.False(other.IsAlive);
        long over = who.Combat!.FightUntilMs;
        Assert.InRange(world.PendingWakeMsOf(who.Id.Value)!.Value, Ms(world), over);
        while (Ms(world) < over + 5000 && !ObjectUsage.Active(who)) clock.Tick(world, 1000);
        Assert.True(Serves(world, who, "bladder"), $"acabada a luta, fez {who.BodyTask?.Use ?? "nada"}");
    }

    /// <summary>A forma sem gasto nem prazo é uma roupa: não muda o livre-arbítrio (senão ele nunca dormiria nem iria ao trabalho). Vestido assim, só a luta segura.</summary>
    [Fact]
    public void A_form_that_never_ends_does_not_hold_the_body_but_a_fight_in_it_does()
    {
        var (world, _, who, other) = Load();
        Take(world, who, Outfit);
        Assert.True(CriticalNeeds.FreeWill(world, who));
        Assert.DoesNotContain(CriticalNeeds.NoticeKind, View(world, who).StopKinds!);

        Set(world, who, "bladder", 3);
        Blow(world, other, who);
        Assert.False(CriticalNeeds.FreeWill(world, who));
        Assert.False(Wakes(world, who));

        who.SetCombat(null);
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "bladder"));
    }

    /// <summary>Carregando a reserva numa forma que gasta, o fim da forma some da agenda; o corpo segue parado, sem largar a carga, mesmo despertando no meio. O sono crítico ainda vence, e encerra a carga.</summary>
    [Fact]
    public void Charging_in_a_form_that_drains_still_holds_the_body()
    {
        var (world, clock, who, _) = Load();
        PowerRuntime Runtime() => world.CarrierOf(who.Id)!.Runtime!;
        Take(world, who, Burning);
        Assert.True(Runtime().FormUntilMs > 0);
        Assert.True(PowerCommands.Charge(world, Ctx(world), who, true).IsSuccess);
        Assert.Equal(0, Runtime().FormUntilMs);

        Set(world, who, "bladder", 13);
        Set(world, who, "fun", 3);
        for (int i = 0; i < 20; i++)
        {
            PlayerCommands.WakeNow(world, who);
            clock.Tick(world, 1000);
            Assert.False(ObjectUsage.Active(who), $"largou a carga para {who.BodyTask?.Use}");
            Assert.NotNull(Runtime().ChargeFromMs);
        }

        Set(world, who, "bladder", 95);
        Set(world, who, "sleep", 5);
        Assert.True(Wakes(world, who));
        Assert.Null(Runtime().ChargeFromMs);
    }

    /// <summary>Com a reserva cheia a carga acaba na hora, sem o jogador soltar a tecla e sem outro despertar por perto, e a necessidade crítica leva o corpo. Pedir a carga de novo, cheia, não a religa.</summary>
    [Fact]
    public void A_full_reserve_ends_the_charge_and_frees_the_body()
    {
        var (world, clock, who, _) = Load();
        ExtraordinaryCarrierState State() => world.CarrierOf(who.Id)!;
        Set(world, who, "bladder", 13);
        world.ReplaceNpcWakeAtMs(who.Id.Value, Ms(world) + 5 * WorldMillis.PerHour);
        Assert.True(PowerCommands.Charge(world, Ctx(world), who, true).IsSuccess);
        long full = PowerCommands.FullAtMs(world, who)!.Value;
        Assert.Equal(50_000, full - Ms(world), 1000.0);

        while (Ms(world) + 1000 < full)
        {
            clock.Tick(world, 1000);
            Assert.False(ObjectUsage.Active(who), $"largou a carga para {who.BodyTask?.Use}");
        }
        for (int i = 0; i < 5 && !ObjectUsage.Active(who); i++) clock.Tick(world, 1000);

        Assert.Null(State().Runtime!.ChargeFromMs);
        Assert.Equal(PowerEnergy.MaxMilli(world, State()), PowerEnergy.NowMilli(world, State()));
        Assert.True(Serves(world, who, "bladder"), $"cheia a reserva, fez {who.BodyTask?.Use ?? "nada"}");
        string hash = WorldSnapshot.CanonicalHash(world);
        for (int i = 0; i < 3; i++) Assert.False(PowerCommands.Charge(world, Ctx(world), who, true).IsSuccess);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));
    }

    /// <summary>A reserva que enche no meio de um uso não acorda o corpo a cada tique: ele desperta no fim do uso, e aí a carga acaba. Salvo e reaberto no meio, o próximo despertar é o mesmo.</summary>
    [Fact]
    public void A_reserve_that_fills_during_a_use_waits_for_the_end_of_it()
    {
        var (world, clock, who, _) = Load();
        Set(world, who, "fun", 5);
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "fun"));
        for (int i = 0; i < 60 && who.BodyTask is { Doing: false }; i++) clock.Tick(world, 1000); // a ida até a peça
        long ends = who.BodyTask!.UntilMs;
        Assert.True(PowerCommands.Charge(world, Ctx(world), who, true).IsSuccess);
        long full = PowerCommands.FullAtMs(world, who)!.Value;
        Assert.InRange(full, Ms(world) + 1, ends - 60_000);

        while (Ms(world) < full + 2000) clock.Tick(world, 1000);
        PowerRuntime Runtime() => world.CarrierOf(who.Id)!.Runtime!;
        long max = PowerEnergy.MaxMilli(world, world.CarrierOf(who.Id)!), wake = world.PendingWakeMsOf(who.Id.Value)!.Value;
        Assert.True(ObjectUsage.Active(who));
        Assert.NotNull(Runtime().ChargeFromMs);
        Assert.Equal(max, PowerEnergy.NowMilli(world, world.CarrierOf(who.Id)!));
        Assert.InRange(wake, Ms(world) + 1001, ends); // além do tique seguinte
        foreach (var reopened in new[] { WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) })
            Assert.Equal(wake, reopened.PendingWakeMsOf(who.Id.Value));

        int wakes = 0;
        for (long seen = wake; Ms(world) < ends + 2000 && Runtime().ChargeFromMs is not null;)
        {
            clock.Tick(world, 1000);
            Assert.True(PowerEnergy.NowMilli(world, world.CarrierOf(who.Id)!) <= max);
            if (world.PendingWakeMsOf(who.Id.Value) is { } next && next != seen) (seen, wakes) = (next, wakes + 1);
        }
        Assert.Null(Runtime().ChargeFromMs);
        Assert.InRange(Ms(world), ends, ends + 2000);
        Assert.InRange(wakes, 1, 5); // o laço dava um por tique
    }

    /// <summary>Parado há mais horas do que dura o "à toa", o corpo segue olhando na hora marcada (o fim da luta, a reserva cheia), mesmo depois de outro despertar no meio, e não de hora em hora.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Idle_for_hours_it_still_wakes_at_the_marked_moment(bool fights)
    {
        var (world, clock, who, other) = Load();
        who.SetCurrentActionAtMs(ActionType.Idle, Ms(world) - 5 * WorldMillis.PerHour);
        if (fights) Blow(world, who, other); else Assert.True(PowerCommands.Charge(world, Ctx(world), who, true).IsSuccess);
        long marked = fights ? who.Combat!.FightUntilMs : PowerCommands.FullAtMs(world, who)!.Value;
        PlayerCommands.WakeNow(world, who);
        clock.Tick(world, 1000);

        Assert.InRange(world.PendingWakeMsOf(who.Id.Value)!.Value, Ms(world), marked);
        while (Ms(world) < marked + 1000) clock.Tick(world, 1000);
        Assert.False(PlayerStance.Holds(world, who));
    }

    /// <summary>Quem já carregava por conta própria e é assumido para: o jogador não pediu a carga.</summary>
    [Fact]
    public void Taking_a_body_that_was_charging_on_its_own_ends_the_charge()
    {
        var (world, _, who, _) = Load(player: false);
        Assert.True(PowerCommands.Charge(world, Ctx(world), who, true).IsSuccess);
        Assert.True(PlayerCommands.Incarnate(world, Ctx(world), who.Id, "alan").IsSuccess);

        Assert.Null(world.CarrierOf(who.Id)!.Runtime!.ChargeFromMs);
        Assert.False(PlayerStance.Holds(world, who));
        Set(world, who, "bladder", 13);
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "bladder"));
    }

    /// <summary>O sono crítico vence qualquer forma.</summary>
    [Theory]
    [InlineData(Shape)]
    [InlineData(Outfit)]
    public void Critical_sleep_wins_in_any_form(string form)
    {
        var (world, clock, who, _) = Load();
        Take(world, who, form);
        Set(world, who, "sleep", 5);
        Assert.True(Wakes(world, who));
        for (int i = 0; i < 1200 && who.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, 1000);
        Assert.Equal(ActionType.Sleep, who.CurrentAction);
    }

    /// <summary>O que está matando libera só o cuidado: o turno, a compra e o lazer perguntam pelo livre-arbítrio, que segue parado.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void What_kills_frees_the_care_and_not_the_rest_of_the_life(bool fight)
    {
        var (world, _, who, other) = Load();
        if (fight) Blow(world, other, who); else Take(world, who);
        Set(world, who, "thirst", 10);
        Set(world, who, "fun", 3);

        Assert.True(PlayerStance.Holds(world, who));
        Assert.False(CriticalNeeds.FreeWill(world, who));
        Assert.False(CriticalNeeds.FreeBody(world, who));
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "thirst"));
        Assert.True(who.UseQueue is not { Count: > 0 }); // nada mais entrou na fila
    }

    /// <summary>Com a forma ativa o corpo não sai do lugar; ao voltar ao corpo de sempre, vai.</summary>
    [Fact]
    public void With_a_form_on_the_body_stays_until_the_form_ends()
    {
        var (world, clock, who, _) = Load();
        Set(world, who, "bladder", 13);
        Take(world, who);
        PlayerCommands.WakeNow(world, who);
        for (int i = 0; i < 20; i++)
        {
            clock.Tick(world, 30_000);
            Assert.False(ObjectUsage.Active(who), $"largou a forma para {who.BodyTask?.Use}");
        }

        Assert.True(PowerCommands.Form(world, Ctx(world), who, null).IsSuccess);
        clock.Tick(world, 1000);
        Assert.True(Serves(world, who, "bladder"), $"fez {who.BodyTask?.Use ?? "nada"}");
    }

    /// <summary>A sede que ainda não mata espera; a que mata vence, na luta e na forma.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Moderate_thirst_waits_and_deadly_thirst_wins(bool fight)
    {
        var (world, _, who, other) = Load();
        if (fight) Blow(world, other, who); else Take(world, who);

        Set(world, who, "thirst", 40);
        Assert.False(Wakes(world, who));
        Assert.Null(who.BodyTask);

        Set(world, who, "thirst", 10);
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "thirst"), $"fez {who.BodyTask?.Use ?? "nada"}");
    }

    /// <summary>A forma pode durar horas: a necessidade que já tira saúde vence nela. Numa luta de segundos, não.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void What_already_takes_health_wins_in_a_long_form_but_not_in_a_fight(bool fight, bool goes)
    {
        var (world, _, who, other) = Load();
        if (fight) Blow(world, other, who); else Take(world, who);
        Set(world, who, "bladder", 3);
        Assert.Equal(goes, Wakes(world, who));
    }

    /// <summary>Quem ia para casa por vontade para quando apanha; a andada que o jogador mandou segue.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_blow_stops_the_walk_home_the_body_chose_but_not_the_one_the_player_ordered(bool ordered)
    {
        var (world, _, who, other) = Load();
        var street = PlayerWalkTests.OpenRun(world, who, 2);
        PlayerControlTests.Place(world, who, street);
        if (ordered) Assert.True(PlayerGo.Begin(world, Ctx(world), who, new PlayerGo.Target(new(street.X + 2, street.Y), null), "Ali").IsSuccess);
        else
        {
            Set(world, who, "bladder", 3);
            Assert.True(Wakes(world, who));
        }
        Assert.Equal((PlayerGo.Action, !ordered), (who.BodyTask!.Action, who.BodyTask.Auto));

        Blow(world, other, who);

        Assert.Equal(ordered, who.BodyTask is { Action: PlayerGo.Action });
    }

    /// <summary>Quem ninguém conduz: luta e forma não mudam a decisão, e nada novo é guardado nele.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Nothing_changes_for_who_nobody_conducts(bool fight)
    {
        var (world, _, who, other) = Load(player: false);
        Set(world, who, "bladder", 3);
        if (fight) Blow(world, other, who); else Take(world, who);

        Assert.False(PlayerStance.Holds(world, who));
        Assert.Equal((0L, 0L), (who.Combat?.FightUntilMs ?? 0, other.Combat?.FightUntilMs ?? 0));
        Assert.True(Wakes(world, who));
        Assert.True(Serves(world, who, "bladder"));
    }

    /// <summary>O corpo ainda reage sozinho a cada golpe no meio da luta (o revide, o recuo ou a fuga do motor), e a ficha segue mostrando o botão ligado.</summary>
    [Fact]
    public void The_body_still_reacts_to_a_blow_and_the_button_still_shows_on()
    {
        var (world, clock, who, other) = Load();
        Blow(world, other, who);
        clock.Tick(world, 5000);
        who.SetCombat(who.Combat! with { Reaction = CombatReaction.None, ReactionUntilMs = 0, RetaliateAtMs = 0 });
        Assert.True(PlayerStance.Holds(world, who));

        Blow(world, other, who);

        Assert.NotEqual(CombatReaction.None, who.Combat!.Reaction);
        Assert.True(View(world, who).FreeWill);
    }

    private static List<string> Warnings(WorldState world, Npc npc) =>
        world.Careers!.Notices.Where(n => n.Npc == npc.Id.Value && n.Kind == CriticalNeeds.NoticeKind).Select(n => n.Text).ToList();

    /// <summary>Passa até <paramref name="hours"/> horas de mundo pelo laço do jogo, com só <paramref name="falling"/> caindo.</summary>
    private static void Pass(WorldState world, SimulationHost host, PlayerService service, Npc npc, string falling, double hours, Func<bool> until)
    {
        long end = Ms(world) + (long)(hours * WorldMillis.PerHour);
        for (int i = 0; i < 200_000 && Ms(world) < end && !until(); i++)
        {
            foreach (var need in new[] { "hunger", "thirst", "sleep", "hygiene", "bladder", "fun", "social" })
                if (need != falling && HomeLife.Value(world, npc, need, Ms(world)) < 50) Set(world, npc, need, 95);
            host.Cycle(service);
        }
    }

    /// <summary>Com o botão desligado o corpo nunca se cuida: avisa ao cruzar a linha crítica, avisa de novo na hora em que passa a tirar saúde, e mais nada até alguém cuidar dela; aí, cruzando outra
    /// vez, avisa de novo. A velocidade que o jogador escolheu fica.</summary>
    [Fact]
    public void With_the_button_off_it_warns_at_the_line_and_again_when_health_starts_to_go()
    {
        var (world, clock, who, _) = Load();
        var service = new PlayerService(new AllEvents());
        var host = new SimulationHost(new WorldHost(world, clock));
        double harm = HomeLife.HealthLine(world, "hygiene")!.Value, line = CriticalNeeds.RulesOf(world)!.Below["hygiene"];
        Assert.True(harm < line);
        double Now() => HomeLife.Value(world, who, "hygiene", Ms(world))!.Value;
        CriticalNeeds.SetFreeWill(world, who, false);
        Assert.Contains(CriticalNeeds.NoticeKind, View(world, who).StopKinds!);
        Assert.True(service.SetSpeed(world, host, "alan", world.Players.Time.MaxPlayerSpeed).IsSuccess);

        Set(world, who, "hygiene", line + 1);
        PlayerCommands.WakeNow(world, who);
        Pass(world, host, service, who, "hygiene", 2, () => Warnings(world, who).Count > 0);
        Assert.DoesNotContain("saúde", Assert.Single(Warnings(world, who)));
        Assert.InRange(Now(), harm, line);

        Pass(world, host, service, who, "hygiene", 6, () => Warnings(world, who).Count > 1);
        Assert.Equal(2, Warnings(world, who).Count);
        Assert.Contains("saúde", Warnings(world, who)[1]);
        Assert.InRange(Now(), harm - 1, harm); // na hora em que cruzou, não na olhada seguinte

        long start = Ms(world);
        Pass(world, host, service, who, "hygiene", 5, () => false);
        Assert.True(Ms(world) - start >= 4 * WorldMillis.PerHour);
        Assert.Equal(2, Warnings(world, who).Count);

        Set(world, who, "hygiene", 95);
        Set(world, who, "hygiene", line + 1);
        PlayerCommands.WakeNow(world, who);
        Pass(world, host, service, who, "hygiene", 2, () => Warnings(world, who).Count > 2);
        Assert.Equal(3, Warnings(world, who).Count);
        Assert.DoesNotContain("saúde", Warnings(world, who)[2]);
    }

    /// <summary>A necessidade atendida e caída de novo longe dos olhos (no trabalho, dormindo) é outro cruzamento; já tirando saúde, sai um aviso só, o da saúde.</summary>
    [Fact]
    public void Cared_for_and_fallen_past_the_health_line_out_of_sight_gives_one_warning()
    {
        var (world, _, who, _) = Load();
        CriticalNeeds.SetFreeWill(world, who, false);
        Set(world, who, "bladder", 13);
        Wakes(world, who);
        Wakes(world, who);
        Assert.Single(Warnings(world, who));

        Set(world, who, "bladder", 95);
        Set(world, who, "bladder", 3);
        Wakes(world, who);
        Wakes(world, who);
        Assert.Equal(2, Warnings(world, who).Count);
        Assert.Contains("saúde", Warnings(world, who)[1]);

    }

    /// <summary>O livro guarda poucos avisos, os da vila toda: cheio de avisos dos outros, a necessidade que segue crítica não avisa de novo.</summary>
    [Fact]
    public void A_book_full_of_other_peoples_notices_does_not_bring_the_warning_back()
    {
        var (world, _, who, other) = Load();
        int keep = CareerWork.CatalogOf(world)!.Rules.NoticeKeep;
        CriticalNeeds.SetFreeWill(world, who, false);
        void Flood()
        {
            for (int i = 0; i < keep; i++) world.CareersLedger().Notify(Ms(world), other.Id.Value, 0, "paid", "Pagamento", 1, null, keep);
            Assert.Empty(Warnings(world, who));
        }
        void Look(double hours) => CriticalNeeds.OnWake(world, Ctx(world), who, Ms(world) + (long)(hours * WorldMillis.PerHour));

        Set(world, who, "hygiene", 13);
        Look(0);
        Assert.Single(Warnings(world, who));
        Flood();
        Look(0.1);
        Assert.Empty(Warnings(world, who));

        Look(4); // já tira saúde: o segundo aviso, também uma vez só
        Assert.Contains("saúde", Assert.Single(Warnings(world, who)));
        Flood();
        Look(5);
        Assert.Empty(Warnings(world, who));
    }

    /// <summary>O que já se avisou volta igual nas duas formas de gravar, só o corpo que não se cuida o guarda, e some com quem conduz. O mundo gravado antes do campo abre com o hash dele.</summary>
    [Fact]
    public void What_was_warned_is_saved_only_while_it_matters()
    {
        AWorldSavedBeforeOpensTheSame("WarnedNeeds");
        var (world, _, who, _) = Load();
        Set(world, who, "bladder", 13);
        Wakes(world, who);
        Assert.Null(who.WarnedNeeds); // com o livre-arbítrio agindo, nada novo é gravado

        CriticalNeeds.SetFreeWill(world, who, false);
        Set(world, who, "hygiene", 13);
        Set(world, who, "bladder", 3);
        Wakes(world, who);
        NeedWarning[] warned = [new("bladder", true), new("hygiene", false)];
        string json = WorldSnapshot.Serialize(world), hash = WorldSnapshot.CanonicalHash(world);
        foreach (var reopened in new[] { world, WorldSnapshot.Deserialize(json), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.Equal(warned, reopened.FindNpc(who.Id)!.WarnedNeeds);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        }

        Set(world, who, "bladder", 95);
        Assert.Equal(new NeedWarning("hygiene", false), Assert.Single(who.WarnedNeeds!));
        who.ReleaseController();
        Assert.Null(who.WarnedNeeds);
    }

    /// <summary>Um sandbox gravado de verdade pela <c>main</c> antes deste campo: abre e volta a ser gravado, em JSON e posicional, com o hash que ela gravou.</summary>
    private static void AWorldSavedBeforeOpensTheSame(string field)
    {
        var old = OldSaves.Open(OldSaves.Sandbox);
        string json = WorldSnapshot.Serialize(old);
        Assert.DoesNotContain(field, json, StringComparison.OrdinalIgnoreCase);
        foreach (var reopened in new[] { old, WorldSnapshot.Deserialize(json), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(old, out _)) })
            Assert.Equal(OldSaves.SandboxHash, OldSaves.HashBeforeConversion(reopened));
    }

    /// <summary>Na forma o aviso crítico pede tempo normal uma vez. Se o jogador acelera de novo, o motor mantém a velocidade e não repete o aviso, nem depois de <c>repeatHours</c>, enquanto a
    /// necessidade segue na mesma faixa; atendida e crítica outra vez, avisa de novo.</summary>
    [Fact]
    public void In_a_form_the_critical_notice_comes_once_per_crossing_and_the_chosen_speed_stays()
    {
        var (world, clock, who, _) = Load();
        var service = new PlayerService(new AllEvents());
        var host = new SimulationHost(new WorldHost(world, clock));
        int fast = world.Players.Time.MaxPlayerSpeed;
        int Warned() => Warnings(world, who).Count;
        void Run(double hours, Func<bool> until) => Pass(world, host, service, who, "fun", hours, until);

        Assert.DoesNotContain(CriticalNeeds.NoticeKind, View(world, who).StopKinds!); // sem forma, ele se cuida: o tempo não desce
        Take(world, who);
        Assert.Contains(CriticalNeeds.NoticeKind, View(world, who).StopKinds!);
        Set(world, who, "fun", 10.5);
        PlayerCommands.WakeNow(world, who);
        Assert.True(service.SetSpeed(world, host, "alan", fast).IsSuccess);
        Run(3, () => Warned() > 0);
        Assert.Equal(1, Warned());

        Assert.True(service.SetSpeed(world, host, "alan", fast).IsSuccess); // o cliente desceu o tempo; o jogador acelera de novo
        long start = Ms(world);
        Run(4.5, () => false);
        Assert.True(Ms(world) - start >= 4 * WorldMillis.PerHour);
        Assert.Equal(1, Warned());
        Assert.True(host.PlayerSpeed == fast || world.Careers!.Notices.Any(n => n.Kind == Visits.DoorbellKind)); // só a campainha desce o tempo no motor

        Set(world, who, "fun", 10.5); // alguém o distraiu, e a diversão volta a cair
        PlayerCommands.WakeNow(world, who);
        Run(3, () => Warned() > 1);
        Assert.Equal(2, Warned());
    }

    /// <summary>O fim da luta volta igual nas duas formas de gravar, e quem não lutou não grava nada novo. O mundo gravado antes do campo abre com o hash dele.</summary>
    [Fact]
    public void The_end_of_the_fight_is_saved_only_for_who_fought()
    {
        AWorldSavedBeforeOpensTheSame("FightUntilMs");
        var (world, _, who, other) = Load();
        Assert.DoesNotContain("FightUntilMs", WorldSnapshot.Serialize(world), StringComparison.OrdinalIgnoreCase);
        Blow(world, other, who);
        string json = WorldSnapshot.Serialize(world), hash = WorldSnapshot.CanonicalHash(world);
        foreach (var reopened in new[] { WorldSnapshot.Deserialize(json), PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(world, out _)) })
        {
            Assert.Equal(who.Combat!.FightUntilMs, reopened.FindNpc(who.Id)!.Combat!.FightUntilMs);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(reopened));
        }
    }
}
