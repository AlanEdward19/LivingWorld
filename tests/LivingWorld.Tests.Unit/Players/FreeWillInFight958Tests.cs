using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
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
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#958: com o livre-arbítrio ligado, soltar as teclas conta como "sem ordem". No meio de uma luta, ou com uma forma ativa, o corpo conduzido fica onde está até o jogador mandar; o que o está
/// matando vence. Quem ninguém conduz não muda.</summary>
public class FreeWillInFight958Tests
{
    private const string Shape = "maior";

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static long Ms(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>A casa do sandbox às 14 h, no passo fino: Dona Lúcia à toa, com um poder que tem uma forma sem custo nem prazo, e outra pessoa.</summary>
    private static (WorldState World, WorldClock Clock, Npc Who, Npc Other) Load(bool player = true)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 11;
        root["StartHour"] = 14;
        root["Extraordinary"] = JsonNode.Parse($$"""
            { "Enabled": true, "Descriptors": [ { "Id": "brasa", "Source": "teste", "Mode": "Active", "Reliability": "Guaranteed", "Effects": ["attribute.strength:1"], "Costs": [],
              "Forms": [ { "Id": "{{Shape}}", "Effects": ["attribute.strength:2"], "Powers": [] } ] } ] }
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

    private static void Take(WorldState world, Npc npc) => Assert.True(PowerForms.Switch(world, Ctx(world), npc, Shape).IsSuccess);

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

    /// <summary>A forma sem custo pode durar dias: a necessidade que já tira saúde vence nela. Numa luta de segundos, não.</summary>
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
        Assert.True(CareerViews.Of(world, who)!.FreeWill);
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
        int Warned() => world.Careers!.Notices.Count(n => n.Npc == who.Id.Value && n.Kind == CriticalNeeds.NoticeKind);
        void Run(double hours, Func<bool> until)
        {
            long end = Ms(world) + (long)(hours * WorldMillis.PerHour);
            for (int i = 0; i < 200_000 && Ms(world) < end && !until(); i++)
            {
                foreach (var need in new[] { "hunger", "thirst", "sleep", "hygiene", "bladder", "social" })
                    if (HomeLife.Value(world, who, need, Ms(world)) < 50) Set(world, who, need, 95);
                host.Cycle(service);
            }
        }

        Assert.DoesNotContain(CriticalNeeds.NoticeKind, CareerViews.Of(world, who)!.StopKinds!); // sem forma, ele se cuida: o tempo não desce
        Take(world, who);
        Assert.Contains(CriticalNeeds.NoticeKind, CareerViews.Of(world, who)!.StopKinds!);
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

    /// <summary>O fim da luta volta igual nas duas formas de gravar, e quem não lutou não grava nada novo.</summary>
    [Fact]
    public void The_end_of_the_fight_is_saved_only_for_who_fought()
    {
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
