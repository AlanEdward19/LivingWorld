using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;

using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#1187: o personagem próprio do jogador nunca decide sozinho: sem ordem ele espera, o aviso vem cedo e, para quem joga sozinho, o tempo para.</summary>
public class OwnCare1187Tests
{
    /// <summary>O que acontece com alguém sem que ele escolha: o corpo, o tempo, o que os outros fazem e o que a vida lhe pergunta. Um tipo de fato novo que
    /// apareça com o personagem próprio como autor derruba o teste até alguém dizer aqui que não é uma escolha (ou fechar o caminho).</summary>
    private static readonly HashSet<WorldEventKind> NotAChoice =
    [
        WorldEventKind.LifeProposalMade, WorldEventKind.LifeProposalAnswered, WorldEventKind.WageUnpaid, WorldEventKind.Fired, WorldEventKind.Disease,
        WorldEventKind.GaleInjury, WorldEventKind.UnionEnded, WorldEventKind.AffairDiscovered, WorldEventKind.EstateSettled, WorldEventKind.TheftDiscovered,
        WorldEventKind.HelpHeard, WorldEventKind.PlayerIncarnated, WorldEventKind.MilestoneRegressed, WorldEventKind.NpcInstantiated, WorldEventKind.Starvation, WorldEventKind.Dehydration,
    ];

    private sealed record Own(WorldState World, WorldClock Clock, AllEvents Sink, Npc Npc, PlayerService Service);

    private static Own Village(ulong seed)
    {
        var (arm, npc, service) = PlayerControlTests.Body(seed, rules: PlayerRules.Default);
        npc.MarkPlayerCharacter("alan");
        arm.Sink.Events.Clear();
        return new Own(arm.World, arm.Clock, arm.Sink, npc, service);
    }

    private static Own Sandbox()
    {
        var loaded = ScenarioLoaderV2.LoadWorld(SandboxFixtures.Parse().ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var (world, _) = loaded.Value;
        var sink = new AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        clock.Run(world, 24);
        var npc = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        var service = new PlayerService(sink);
        Assert.True(service.Incarnate(world, npc.Id, "alan").IsSuccess);
        npc.MarkPlayerCharacter("alan");
        sink.Events.Clear();
        return new Own(world, clock, sink, npc, service);
    }

    /// <summary>Só o bastante para não morrer: a necessidade fica urgente o tempo todo, que é quando o cuidado agiria.</summary>
    internal static void KeepAlive(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalHours, ms = world.CurrentDate.TotalMilliseconds;
        if (npc.ThirstAt(now) < 5) npc.SetThirst(15, now);
        if (npc.HungerAt(now) < 5) npc.SetHunger(15, now);
        if (npc.SleepAt(now) < 5) npc.SetSleep(15, now);
        if (npc.ExtraNeeds is { } extra)
            foreach (var (id, need) in extra.ToList())
                if (need.ValueAtMs(ms) < 5) npc.SetExtraNeed(id, new LazyNeed(15, ms, need.DecayRatePerHour));
        if (npc.Health < 50) npc.SetHealth(50);
    }

    [Theory]
    [InlineData("village")]
    [InlineData("sandbox")]
    public void Without_an_order_the_own_character_does_nothing_for_thirty_days(string which)
    {
        var own = which == "village" ? Village(1) : Sandbox();
        var (world, clock, sink, npc, _) = own;
        npc.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        var (city, job, home, spouse, wallet) = (npc.City, npc.Employer, npc.Household, npc.Spouse, npc.Wallet.Amount);
        var at = PlayerGround.PoseOf(world, npc);
        for (int h = 0; h < 30 * 24 && npc.IsAlive; h++)
        {
            KeepAlive(world, npc);
            clock.Run(world, 1);
            Assert.True(npc.CurrentAction is null or ActionType.Idle, $"hora {h}: {npc.CurrentAction}");
            Assert.Equal(at, PlayerGround.PoseOf(world, npc));
        }
        Assert.True(npc.IsAlive);
        Assert.Equal((city, home, spouse), (npc.City, npc.Household, npc.Spouse));
        Assert.True(npc.Employer == job || npc.Employer is null, "emprego novo sem ordem");
        Assert.True(npc.Wallet.Amount >= wallet || which == "sandbox", $"a carteira caiu de {wallet} para {npc.Wallet.Amount} sem ordem"); // no bairro, as contas da casa vencem
        var chosen = sink.Events.Where(e => EventPeople.FieldsOf(e.Kind) is { } f && f.Contains(0) && e.Payload.Split('|')[0] == $"{npc.Id.Value}" && !NotAChoice.Contains(e.Kind))
            .Select(e => $"{e.Kind} {e.Payload}").Distinct().ToList();
        Assert.True(chosen.Count == 0, "o motor escolheu por ele: " + string.Join("; ", chosen.Take(5)));
    }

    [Fact]
    public void Choosing_the_automatic_care_brings_back_the_care_of_any_driven_body_and_the_choice_survives_the_save()
    {
        var own = Village(1);
        Assert.True(BodyCare.Waits(own.World, own.Npc));
        own.Npc.ChooseCare(true);
        Assert.False(BodyCare.Waits(own.World, own.Npc));
        own.Npc.SetThirst(10, own.World.CurrentDate.TotalHours);
        bool cared = false;
        for (int h = 0; h < 12 && !cared; h++)
        {
            own.Clock.Run(own.World, 1);
            cared = own.Npc.ThirstAt(own.World.CurrentDate.TotalHours) > 50;
        }
        Assert.True(cared, "com a opção ligada o corpo bebe sozinho");
        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(own.World));
        Assert.True(restored.FindNpc(own.Npc.Id)!.CareChoice);
        Assert.Equal(WorldSnapshot.CanonicalHash(own.World), WorldSnapshot.CanonicalHash(restored));
        own.Npc.ChooseCare(false);
        Assert.True(BodyCare.Waits(own.World, own.Npc));
    }

    [Fact]
    public void The_life_of_someone_else_taken_by_possession_keeps_its_own_care()
    {
        var (arm, npc, _) = PlayerControlTests.Body(1, rules: PlayerRules.Default);
        Assert.False(BodyCare.IsOwn(npc));
        Assert.False(BodyCare.Waits(arm.World, npc));
        Assert.Empty(CareWatch.Of(arm.World, npc));
    }

    [Fact]
    public void A_world_without_a_player_saves_nothing_new()
    {
        string json = WorldSnapshot.Serialize(PlayerAbsenceTests.Village(3).World);
        foreach (string field in new[] { "CareChoice", "LifeOffers", "OwnCharacterCare", "EarlyNeedDeficit" }) Assert.DoesNotContain(field, json, StringComparison.Ordinal);
    }

    [Fact]
    public void Playing_alone_the_player_is_warned_before_each_danger_and_time_stops_until_an_order()
    {
        var own = Village(1);
        var host = new SimulationHost(new WorldHost(own.World, own.Clock));
        long now = own.World.CurrentDate.TotalHours;
        own.Npc.SetThirst(45, now);
        own.Npc.SetHunger(100, now);
        own.Npc.SetSleep(100, now);
        host.SetPlayerSpeed(300);
        bool warned = false;
        for (int i = 0; i < 400_000 && !host.PlayerPaused(own.World); i++)
        {
            host.Cycle(own.Service);
            if (CareWatch.Of(own.World, own.Npc).Any(c => c.Level == CareLevel.Early))
            {
                if (!warned) Assert.Equal(1, host.EffectiveSpeed(own.World)); // o primeiro aviso traz o tempo a 1×
                warned = true;
                Assert.Contains(BodyPeril.Of(own.World, own.Npc) ?? [], d => d.Early);
                host.SetPlayerSpeed(300); // o jogador insiste em correr
            }
        }
        Assert.True(warned, $"o aviso cedo vem antes do perigo: {own.World.CurrentDate}, sede {own.Npc.ThirstAt(own.World.CurrentDate.TotalHours)}, {host.LastPlan}, {string.Join(',', CareWatch.Of(own.World, own.Npc))}, parado {host.PlayerPaused(own.World)}");
        Assert.True(host.PlayerPaused(own.World) && host.HeldForCare);
        Assert.True(own.Npc.ThirstAt(own.World.CurrentDate.TotalHours) > 0, "o tempo parou antes de a sede tirar saúde");
        host.ReleaseCareHold();
        Assert.False(host.PlayerPaused(own.World));
    }

    [Fact]
    public void Sky_without_ozone_stops_time_once_for_who_plays_alone()
    {
        var own = Village(1);
        var host = new SimulationHost(new WorldHost(own.World, own.Clock));
        long now = own.World.CurrentDate.TotalHours;
        own.Npc.SetThirst(100, now);
        own.Npc.SetHunger(100, now);
        own.Npc.SetSleep(100, now);
        own.World.UseCosmos(new LivingWorld.Domain.Cosmos.CosmosRules());
        host.SetPlayerSpeed(300);
        host.Cycle(own.Service);
        Assert.False(host.PlayerPaused(own.World)); // com o céu inteiro, nada para
        own.World.SkyBook().Ozone = [new LivingWorld.Simulation.Cosmos.OzoneLoss { Id = "perto", StartMs = own.World.CurrentDate.TotalMilliseconds, Peak = 5000 }];
        host.Cycle(own.Service);
        Assert.Contains(("radiation", CareLevel.Danger), CareWatch.Of(own.World, own.Npc));
        Assert.True(host.PlayerPaused(own.World) && host.HeldForCare);
        host.ReleaseCareHold();
        for (int i = 0; i < 20; i++) host.Cycle(own.Service);
        Assert.False(host.PlayerPaused(own.World)); // avisado uma vez, o tempo não para de novo pelo mesmo céu
    }

    [Theory]
    [InlineData("{\"Time\":{\"EarlyNeedDeficit\":0}}", "Players.Time.EarlyNeedDeficit")]
    [InlineData("{\"Time\":{\"EarlyColdNightC\":-1}}", "Players.Time.EarlyColdNightC")]
    [InlineData("{\"Offers\":{\"AnswerDays\":0}}", "Players.Offers.AnswerDays")]
    [InlineData("{\"Offers\":{\"QuietDays\":-1}}", "Players.Offers.QuietDays")]
    public void A_wrong_value_in_the_scenario_is_refused_with_the_name_of_the_field(string players, string field)
    {
        var root = SandboxFixtures.Parse();
        root["Players"] = System.Text.Json.Nodes.JsonNode.Parse(players);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error, StringComparison.Ordinal);
    }
}
