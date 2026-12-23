using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Integration.Multiverse;

// Parte de TravelerTests: ninguém se duplica nem se perde pelo menu de mundos, e quem não foi recebe de volta o que pagou.
public partial class TravelerTests
{
    private const int Relic = 7;

    /// <summary>O personagem do jogador, com moeda e carga, numa linha; a casa reaberta sem ele.</summary>
    private static (Guid Home, Guid Line, Npc AtHome, NpcId Body, long Coin) AwayWithCargo(MultiverseHost host)
    {
        host.Live(3);
        var me = Embodied(host);
        me.CreditWallet(new Money(70));
        host.World.Mint(Context(host.World), new Money(70), "teste");
        me.TakeCarried();
        Assert.True(me.PickUp(new ResourceType(Relic), 2, 10).IsSuccess);
        host.Library.Save(host.World);
        var home = host.Library.CurrentId;
        var jump = host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var body = new NpcId(jump.NpcId!.Value);
        long coin = host.World.FindNpc(body)!.Wallet.Amount;
        var line = host.Library.CurrentId;
        Assert.True(host.Enter(home).Entered);
        return (home, line, host.World.FindNpc(me.Id)!, body, coin);
    }

    /// <summary>O jogador reabre a linha, retoma o corpo que deixou lá e volta com ele.</summary>
    private static NpcId ComeHome(MultiverseHost host, Guid line, NpcId body, Guid home)
    {
        Assert.True(host.Enter(line).Entered);
        Assert.True(host.Gateway.Embody(Player, body, PossessionMode.Common));
        var sent = host.Service.Enter(home, host.Service.VoyagerOf(Player)! with { ByOrder = true });
        Assert.True(sent.Ok, sent.Error);
        host.Wait();
        var job = host.Service.CurrentJob!;
        Assert.True(job.Entered, job.Error);
        return new NpcId(job.NpcId!.Value);
    }

    [Fact]
    public void Character_in_another_universe_cannot_be_taken_up_again_at_home()
    {
        using var host = new MultiverseHost(rules: Easy);
        var t = AwayWithCargo(host);
        Assert.False(host.Gateway.Embody(Player, t.AtHome.Id, PossessionMode.Common));
        var refused = PlayerCommands.Incarnate(host.World, Context(host.World), t.AtHome.Id, Player);
        Assert.StartsWith(PlayerCommands.Conflict, refused.Error, StringComparison.Ordinal);
        Assert.Contains("outro universo", refused.Error, StringComparison.Ordinal);
        Assert.True(host.World.FindNpc(t.AtHome.Id)!.IsAway);

        Assert.Equal(t.AtHome.Id, ComeHome(host, t.Line, t.Body, t.Home)); // e quem volta retoma o próprio corpo, com tudo
        var back = host.World.FindNpc(t.AtHome.Id)!;
        Assert.Equal((t.Coin, Relic, 2L), (back.Wallet.Amount, back.CarriedResourceId, back.CarriedQuantity));
    }

    /// <summary>Um save em que o corpo de casa já foi retomado enquanto o original estava fora: quem chega ganha corpo, não some.</summary>
    [Fact]
    public void Traveler_whose_home_body_was_taken_meanwhile_still_arrives_with_coin_and_cargo()
    {
        using var host = new MultiverseHost(rules: Easy);
        var t = AwayWithCargo(host);
        PlayerAway.Return(host.World, Context(host.World), t.AtHome);
        t.AtHome.Reappear();
        host.Library.Save(host.World);
        long supply = Supply(host.World);

        var arrived = ComeHome(host, t.Line, t.Body, t.Home);
        Assert.NotEqual(t.AtHome.Id, arrived);
        var body = host.World.FindNpc(arrived)!;
        Assert.Equal((t.Coin, Relic, 2L), (body.Wallet.Amount, body.CarriedResourceId, body.CarriedQuantity));
        Assert.Equal(t.Coin, Supply(host.World) - supply);
        Assert.True(host.World.FindNpc(t.AtHome.Id)!.IsAlive);
        Assert.Equal(t.AtHome.Id, host.World.Multiverse!.LinkOf(arrived)!.Counterpart);
        Assert.Empty(host.World.Multiverse.Absent); // a ausência acabou: o corpo de casa volta a sair e a entrar como qualquer outro
    }

    [Fact]
    public void Receiving_the_same_homecoming_twice_does_not_duplicate_anyone()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(2);
        var me = Adult(host.World);
        var capsule = Crossing.Leave(host.World, Context(host.World), me, 1);
        Crossing.Settle(host.World, capsule.CrossingId);
        var back = capsule with { CrossingId = "volta" };
        Assert.Null(Crossing.Here(host.World, back));
        Assert.Equal(me.Id, Crossing.Arrive(host.World, Context(host.World), back).Id);
        Assert.Equal(me.Id, Crossing.Here(host.World, back));
    }

    /// <summary>A raiz não é casa nem destino dele, mas é ela que guarda o registro por onde ele volta.</summary>
    [Fact]
    public void Root_is_not_deleted_while_someone_travels_between_two_other_universes()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(1);
        var root = host.Library.CurrentId;
        var (a, b) = (Foreign(host, 1), Foreign(host, 2));
        Assert.True(host.Enter(a).Entered);
        var npc = Adult(host.World);
        long away = Send(host, a, npc.Id, b);
        Assert.Equal(b, host.Library.CurrentId);

        Assert.Equal(409, host.Library.Delete(root));
        Assert.Equal(npc.Id.Value, Send(host, b, new NpcId(away), a));
        Assert.Equal(204, host.Library.Delete(root));
    }

    private static Guid Foreign(MultiverseHost host, int seed)
    {
        var scenario = JsonNode.Parse(File.ReadAllText(Path.Combine(MultiverseServiceTests.RepoRoot(), "scenarios", "default.json")))!;
        scenario["Seed"] = seed;
        var made = host.Service.CreateForeign(new(scenario.ToJsonString(), $"Longe {seed}"));
        Assert.True(made.Ok, made.Error);
        return made.Value!.Id;
    }

    /// <summary>O registro ainda dizia que a linha era o universo aberto quando ela foi apagada de dentro de outro mundo.</summary>
    [Fact]
    public void Line_last_visited_and_then_its_root_can_be_deleted_from_another_world()
    {
        using var host = new MultiverseHost(rules: Easy);
        host.Live(3);
        var root = host.Library.CurrentId;
        var line = host.Service.Jump(DayMs, true, null, "admin").Value!.Universe!.Id;
        Assert.Equal(line, host.Library.CurrentId);
        var (other, _) = ScenarioRunner.Create(691, initialPopulation: 5);
        Assert.True(host.Library.Create(host.Host, host.Simulation, other, host.ClockFor(other)));

        Assert.Equal(204, host.Library.Delete(line));
        Assert.True(host.Library.Load(root, host.Host, host.Simulation, host.ClockFor));
        var registry = host.Service.Registry()!;
        Assert.Equal(root, Assert.Single(registry.Universes).Id);
        Assert.Contains(registry.Journal, e => e.Kind == "collapsed" && e.Universes.Contains(line));
        line = host.Service.Jump(DayMs, true, null, "admin").Value!.Universe!.Id;
        Assert.True(host.Library.Load(LivingWorld.Api.World.WorldIdentity.WorldIdFor(691), host.Host, host.Simulation, host.ClockFor));
        Assert.Equal((204, 204), (host.Library.Delete(line), host.Library.Delete(root)));
    }

    private static ExtraordinaryScenarioData Paying(string? cost) => new(true,
        [new PowerDescriptor(JumpPower, "test", ["multiverse.jump:3600", "multiverse.cross"], "Active", cost is null ? [] : [cost], "Guaranteed", [], [], [], [],
            Energy: new PowerEnergyDescriptor(50, []))]);

    private static (int Health, long Energy, long Cargo) Purse(MultiverseHost host, Npc me) =>
        (me.Health, PowerEnergy.NowMilli(host.World, host.World.CarrierOf(me.Id)!), me.CarriedQuantity);

    private static void OtherPlayerJoins(MultiverseHost host)
    {
        var other = host.World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(host.World.CurrentDate) > 20);
        Assert.True(host.Gateway.Embody("outro", other.Id, PossessionMode.Common));
    }

    /// <summary>A visita se paga antes de o destino viver o que falta; se no fim a chegada é recusada, nada foi usado.</summary>
    [Theory]
    [InlineData("carrier.health:7")]
    [InlineData("energy.spend:20")]
    [InlineData(null)] // o artefato que se gasta
    public void Visit_refused_at_the_arrival_gives_back_what_it_cost(string? cost)
    {
        using var host = new MultiverseHost(rules: Easy with { Artifacts = [new TravelArtifact(Relic, Consumed: true)] },
            powers: cost is null ? Powers("multiverse.jump:3600") : Paying(cost));
        host.Live(3);
        var me = Embodied(host);
        if (cost is not null) Give(host.World, me);
        me.SetHealth(90);
        me.TakeCarried();
        Assert.True(me.PickUp(new ResourceType(Relic), 2, 10).IsSuccess);
        var line = host.Service.Jump(DayMs, false, null, "admin").Value!.Universe!.Id;
        host.Live(1);
        (int, long, long) Now() => cost is null ? (me.Health, 0, me.CarriedQuantity) : Purse(host, me);
        var before = Now();
        lock (host.Library.Gate)
        {
            Assert.True(host.Service.Enter(line, host.Service.VoyagerOf(Player)).Ok);
            Assert.NotEqual(before, Now());
            OtherPlayerJoins(host);
        }
        host.Wait();
        Assert.True(host.Service.CurrentJob!.Failed);
        Assert.Equal(before, Now());
    }

    [Fact]
    public void Jump_refused_after_the_line_opened_gives_back_what_it_cost()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Paying("carrier.health:7"));
        host.Live(3);
        var me = Embodied(host);
        Give(host.World, me);
        me.SetHealth(90);
        var voyager = host.Service.VoyagerOf(Player);
        var saved = host.Library.Saved!;
        host.Library.Saved = (id, world) => // agora também é um instante: ele é gravado depois de pagar e antes de partir
        {
            saved(id, world);
            if (me.Health == 90) return;
            host.Library.Saved = saved;
            OtherPlayerJoins(host);
        };
        var refused = host.Service.Jump(host.World.CurrentDate.TotalMilliseconds, true, null, Player, voyager);
        Assert.Equal(409, refused.Status);
        Assert.Contains("outro jogador", refused.Error, StringComparison.Ordinal);
        Assert.Equal((90, false), (me.Health, me.IsAway));
    }

    [Fact]
    public async Task Refused_crossing_opened_by_a_power_gives_back_the_energy()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Paying("energy.spend:20"));
        var (me, home, _) = OpenFromInside(host, me =>
        {
            Assert.Equal(30_000, Purse(host, me).Energy);
            OtherPlayerJoins(host);
        });
        await host.Service.Following;
        Assert.Equal(("refused", home), (host.Service.CurrentJob!.Stage, host.Library.CurrentId));
        Assert.Equal(50_000, Purse(host, me).Energy);
    }
}
