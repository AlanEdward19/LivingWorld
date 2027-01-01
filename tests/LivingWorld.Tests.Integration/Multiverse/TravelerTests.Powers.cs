using LivingWorld.Api.Players;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;

namespace LivingWorld.Tests.Integration.Multiverse;

// Parte de TravelerTests: o poder (recarga, energia, forma, objeto que o dá) atravessa com o corpo, e quem morre longe não prende o jogador.
public partial class TravelerTests
{
    private const long MinuteMs = 60_000;
    private const string Form = "brasa", Ring = "aro";

    /// <summary>O poder que atravessa, com recarga de um minuto, reserva que não se refaz sozinha e uma forma de dez minutos.</summary>
    private static PowerDescriptor Timed => new(JumpPower, "test", ["multiverse.jump:3600", "multiverse.cross"], "Active", [], "Guaranteed", [], [], [], [],
        Energy: new PowerEnergyDescriptor(50, []), Forms: [new PowerFormDescriptor(Form, [], [], [], [], [], DurationMs: 10 * MinuteMs)],
        Cast: new PowerCastDescriptor(null, CooldownMs: MinuteMs));

    private static ExtraordinaryScenarioData Worn() => new(true, [Timed])
    {
        Origins = new PowerOriginRules(PowerEnvironment.Usual, [], [], [new PowerArtifact(Ring,
            [new DesignPart(PartShape.Cylinder, 8, 25, 25, 3, 1, 0, JointKind.Fixed, -1, 0, 0, 0)], [JumpPower], "touch", false, 50_000, 0, 500, null)]),
    };

    private static (long Ready, long Energy, string? Form, long FormLeft) Clockwork(WorldState world, NpcId id)
    {
        var carrier = world.CarrierOf(id)!;
        long now = world.CurrentDate.TotalMilliseconds;
        return (PowerCasts.ReadyInMs(world, carrier, "power:" + JumpPower), PowerEnergy.NowMilli(world, carrier), carrier.Runtime!.FormId,
            carrier.Runtime.FormSinceMs + 10 * MinuteMs - now);
    }

    /// <summary>Para o corpo não passou tempo nenhum: o que faltava de recarga, energia e forma é o que falta, indo para trás e voltando.</summary>
    [Fact]
    public void Cooldown_energy_and_form_cross_with_what_was_left_of_them_going_and_returning()
    {
        using var host = new MultiverseHost(rules: Easy, powers: new(true, [Timed]));
        host.Live(10);
        var me = Embodied(host);
        Give(host.World, me);
        var home = host.Library.CurrentId;
        PowerEnergy.Add(host.World, Context(host.World), me, -20);
        Assert.True(PowerCommands.Form(host.World, Context(host.World), me, Form).IsSuccess);
        void Cast(NpcId id)
        {
            var carrier = host.World.CarrierOf(id)!;
            long now = host.World.CurrentDate.TotalMilliseconds;
            host.World.UpsertExtraordinaryCarrier(carrier with { Runtime = PowerCasts.WithTimer(carrier.Runtime!, "power:" + JumpPower, now + MinuteMs, now) });
        }
        Cast(me.Id);
        var left = Clockwork(host.World, me.Id);
        Assert.Equal((MinuteMs, 30_000L, Form, 10 * MinuteMs), left);

        var jump = host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var abroad = new NpcId(jump.NpcId!.Value);
        Assert.Equal(left, Clockwork(host.World, abroad));
        Assert.Contains("form|" + abroad.Value, string.Join(' ', host.World.Scheduler.Snapshot().Select(e => e.Payload)), StringComparison.Ordinal);

        host.Live(1);
        Assert.Equal(0, Clockwork(host.World, abroad).Ready); // passou o minuto: dá para sair dali
        Assert.Null(host.World.CarrierOf(abroad)!.Runtime!.FormId); // e a forma acabou no prazo dela
        Assert.True(PowerCommands.Form(host.World, Context(host.World), Body(host), Form).IsSuccess);
        Cast(abroad);
        left = Clockwork(host.World, abroad);
        host.Library.Save(host.World);

        Assert.Equal(me.Id.Value, Send(host, host.Library.CurrentId, abroad, home));
        Assert.Equal(left, Clockwork(host.World, me.Id));
        host.Live(1);
        Assert.Equal((0, null), (Clockwork(host.World, me.Id).Ready, host.World.CarrierOf(me.Id)!.Runtime!.FormId));
    }

    /// <summary>#984: quem abre a passagem de cima do telhado volta à rua, ao lado da casa, com o mundo gravado e reaberto no meio.</summary>
    [Fact]
    public void Who_left_from_a_roof_comes_back_to_the_street_beside_the_house()
    {
        using var host = new MultiverseHost(rules: Easy, powers: new(true, [Timed]));
        host.Live(4);
        var me = Embodied(host);
        Give(host.World, me);
        var home = host.Library.CurrentId;
        var house = host.World.Buildings.First(b => b.Position is not null && b.UnderWork is null);
        var roof = PlayerGround.DoorOf(house)!.Value.Door;
        long now = host.World.CurrentDate.TotalMilliseconds;
        int cm = (int)(PowerMobility.ObstacleM(host.World, roof) * 100);
        me.MoveTo(roof, host.World.CurrentDate.TotalHours);
        var carrier = host.World.CarrierOf(me.Id)!;
        host.World.UpsertExtraordinaryCarrier(carrier with { Runtime = (carrier.Runtime ?? new()) with { Air = new PowerAir(JumpPower, PowerAir.Climb, now, now, cm, cm) { ClimbMps = 1, AnchorBuilding = house.Id.Value } } });
        Assert.Null(PlayerGround.InsideBuilding(host.World, me));

        var jump = host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var waiting = host.Library.LoadDormant(home);
        Assert.True(waiting.FindNpc(me.Id)!.IsAway);
        Assert.Equal(0, PowerMobility.ObstacleM(waiting, waiting.FindNpc(me.Id)!.CurrentLocation));
        Assert.Equal(me.Id.Value, Send(host, host.Library.CurrentId, new NpcId(jump.NpcId!.Value), home));
        var back = host.World.FindNpc(me.Id)!;
        Assert.True(back.IsAlive);
        Assert.Null(PowerMobility.AirOf(host.World, back));
        Assert.Null(PlayerGround.InsideBuilding(host.World, back));
    }

    /// <summary>#825: o que a pessoa aprendeu vai com ela mesmo sem poder nenhum, e volta com o que aprendeu lá.</summary>
    [Fact]
    public void What_was_learned_crosses_with_who_has_no_power_left()
    {
        using var host = new MultiverseHost(rules: Easy, powers: new(true, [Timed]));
        host.Live(4);
        var me = Embodied(host);
        var home = host.Library.CurrentId;
        void Learn(NpcId id, int mastery)
        {
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(host.World, Context(host.World), id, JumpPower).IsSuccess);
            var carrier = host.World.CarrierOf(id)!;
            Assert.Equal(mastery - 10_000, carrier.Runtime?.MasteryMilli ?? 0); // o que já trazia
            host.World.UpsertExtraordinaryCarrier(carrier with { Runtime = (carrier.Runtime ?? new()) with { MasteryMilli = mastery } });
            Assert.True(ExtraordinaryStateSystem.RevokeAuthored(host.World, Context(host.World), id, JumpPower).IsSuccess);
        }
        Learn(me.Id, 10_000);
        var jump = host.Service.Jump(3 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var abroad = new NpcId(jump.NpcId!.Value);
        Learn(abroad, 20_000);
        host.Library.Save(host.World);
        Assert.Equal(me.Id.Value, Send(host, host.Library.CurrentId, abroad, home));
        Learn(me.Id, 30_000);
    }

    /// <summary>Quem ganhou corpo novo em casa (o de antes foi retomado sem ele) é, dali em diante, esse corpo: sai e volta como qualquer um.</summary>
    [Fact]
    public void New_body_at_home_goes_out_again_and_comes_back_with_coin_and_cargo()
    {
        using var host = new MultiverseHost(rules: Easy);
        var t = AwayWithCargo(host);
        PlayerAway.Return(host.World, Context(host.World), t.AtHome);
        t.AtHome.Reappear();
        host.Library.Save(host.World);
        var second = ComeHome(host, t.Line, t.Body, t.Home);
        Assert.NotEqual(t.AtHome.Id, second);
        long supply = Supply(host.World);

        var abroad = new NpcId(Send(host, t.Home, second, t.Line));
        Assert.Equal(second.Value, Send(host, t.Line, abroad, t.Home));
        var body = host.World.FindNpc(second)!;
        Assert.Equal((t.Coin, Relic, 2L), (body.Wallet.Amount, body.CarriedResourceId, body.CarriedQuantity));
        Assert.Equal(0, Supply(host.World) - supply);
        Assert.True(host.World.FindNpc(t.AtHome.Id)!.IsAlive);
        Assert.Empty(host.World.Multiverse!.Absent);
    }

    /// <summary>Quem morre em outro universo não volta: o jogador fica sabendo, e segue com outra pessoa. A casa não muda por isso.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // a linha vive a virada do dia antes de ele sair de lá
    public void Player_learns_the_character_died_abroad_and_moves_on(bool dayTurns)
    {
        using var host = new MultiverseHost(rules: Easy);
        var t = AwayWithCargo(host);
        string before = WorldSnapshot.Serialize(host.World);
        Assert.True(host.Enter(t.Line).Entered);
        Assert.True(host.Gateway.Embody(Player, t.Body, PossessionMode.Common));
        var abroad = Body(host);
        NpcDeath.Apply(host.World, Context(host.World), abroad, WorldEventKind.Death, "teste");
        if (dayTurns) host.Live(1);
        Assert.True(host.Enter(t.Home).Entered);

        var refused = host.Gateway.Execute(Player, new PlayerCommandRequest(PlayerCommandKind.Incarnate, NpcId: t.AtHome.Id.Value));
        Assert.Equal(409, refused.Status);
        Assert.Contains("morreu em outro universo (", refused.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("volte por lá", refused.Error, StringComparison.Ordinal);
        var registry = host.Service.Registry()!;
        Assert.Empty(registry.Crossings);
        var told = Assert.Single(registry.Journal, e => e.Kind == "died");
        Assert.Equal([t.Line, t.Home], told.Universes);
        Assert.Equal(t.AtHome.Name, told.Payload);
        if (!dayTurns) Assert.Equal(before, WorldSnapshot.Serialize(host.World)); // a casa não sabe: a mãe não muda pela filha

        var next = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20);
        Assert.Equal(200, host.Gateway.Execute(Player, new PlayerCommandRequest(PlayerCommandKind.Incarnate, NpcId: next.Id.Value)).Status);
    }

    /// <summary>#217: morreu em outro universo e alguém de lá o trouxe de volta. O registro sabe das duas coisas: ninguém o dá por perdido, a casa
    /// dele e aquela linha voltam a se segurar por ele, e ele pode voltar para casa.</summary>
    [Theory]
    [InlineData(true, true)] // a virada do dia vê a morte, e outra vê a volta
    [InlineData(true, false)] // a volta só é sabida quando o jogador sai de lá
    [InlineData(false, false)] // morto e de volta entre duas gravações: não chegou a constar
    public void Who_died_abroad_and_was_brought_back_there_is_not_lost_and_gets_home(bool deathKnown, bool returnKnown)
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("soul.restore:40", "soul.restore-within:720"));
        var t = AwayWithCargo(host);
        Assert.True(host.Enter(t.Line).Entered);
        Assert.True(host.Gateway.Embody(Player, t.Body, PossessionMode.Common));
        var abroad = Body(host);
        NpcDeath.Apply(host.World, Context(host.World), abroad, WorldEventKind.Death, "teste");
        if (deathKnown) host.Live(1);
        Assert.Equal(deathKnown ? (1, 0) : (0, 1), (host.Service.Registry()!.Lost.Count, host.Service.Registry()!.Crossings.Count));

        var healer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20);
        Give(host.World, healer);
        var cast = ExtraordinaryInvocationEngine.Invoke(host.World, Context(host.World), new ExtraordinaryInvocation(host.World.NextEventId, healer.Id, JumpPower, abroad.Id));
        Assert.True(cast.IsSuccess, cast.Error);
        if (returnKnown) host.Live(1);
        Assert.True(abroad.IsAlive);
        Assert.True(host.Enter(t.Home).Entered);

        var registry = host.Service.Registry()!;
        Assert.Empty(registry.Lost);
        var open = Assert.Single(registry.Crossings);
        Assert.Equal((t.Home, t.AtHome.Id, t.Line), (open.Home, open.Person, open.To));
        Assert.Contains("traveler", host.View(t.Line).AnchorKinds);
        Assert.Contains("homeOfTraveler", host.View(t.Home).AnchorKinds);
        Assert.Equal(deathKnown ? ["died", "returned"] : [], registry.Journal.Where(e => e.Kind is "died" or "returned").Select(e => e.Kind));
        Assert.All(registry.Journal.Where(e => e.Kind == "returned"), e => Assert.Equal((t.AtHome.Name, t.Line, t.Home), (e.Payload, e.Universes[0], e.Universes[1])));
        var refused = host.Gateway.Execute(Player, new PlayerCommandRequest(PlayerCommandKind.Incarnate, NpcId: t.AtHome.Id.Value));
        Assert.Contains("volte por lá", refused.Error, StringComparison.Ordinal);
        Assert.DoesNotContain("morreu", refused.Error, StringComparison.Ordinal);

        Assert.Equal(t.AtHome.Id, ComeHome(host, t.Line, t.Body, t.Home));
        Assert.True(host.World.FindNpc(t.AtHome.Id)!.IsAlive);
        Assert.Empty(host.World.Multiverse!.Absent);
        Assert.Empty(host.Service.Registry()!.Crossings);
    }

    /// <summary>#985: o save do dia em que ele estava morto só acaba depois da virada que já o viu vivo: a morte não se conta duas vezes.</summary>
    [Fact]
    public void Save_that_ends_after_the_next_turn_does_not_kill_again_who_came_back()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("soul.restore:40", "soul.restore-within:720"));
        var t = AwayWithCargo(host);
        Assert.True(host.Enter(t.Line).Entered);
        Assert.True(host.Gateway.Embody(Player, t.Body, PossessionMode.Common));
        var abroad = Body(host);
        NpcDeath.Apply(host.World, Context(host.World), abroad, WorldEventKind.Death, "teste");
        host.Live(1); // a virada o deu por morto, e o save desse dia segue por confirmar
        var healer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20);
        Give(host.World, healer);
        Assert.True(ExtraordinaryInvocationEngine.Invoke(host.World, Context(host.World), new ExtraordinaryInvocation(host.World.NextEventId, healer.Id, JumpPower, abroad.Id)).IsSuccess);
        for (int h = 0; h < MultiverseHost.Day; h++) host.Host.Clock.Tick(host.World); // ninguém o confirma até a virada seguinte
        host.Library.FinishDailySave(wait: true);
        host.Library.Save(host.World);
        Assert.Equal(["died", "returned"], host.Service.Registry()!.Journal.Where(e => e.Kind is "died" or "returned").Select(e => e.Kind));
    }

    /// <summary>#217: trazido de volta e já de partida, sem gravação no meio: sai de lá vivo, não perdido.</summary>
    [Fact]
    public void Who_was_brought_back_and_leaves_at_once_is_not_lost()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("soul.restore:40", "soul.restore-within:720"));
        var t = AwayWithCargo(host);
        Assert.True(host.Enter(t.Line).Entered);
        Assert.True(host.Gateway.Embody(Player, t.Body, PossessionMode.Common));
        var abroad = Body(host);
        NpcDeath.Apply(host.World, Context(host.World), abroad, WorldEventKind.Death, "teste");
        host.Live(1);
        Assert.Single(host.Service.Registry()!.Lost);
        var healer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20);
        Give(host.World, healer);
        Assert.True(ExtraordinaryInvocationEngine.Invoke(host.World, Context(host.World), new ExtraordinaryInvocation(host.World.NextEventId, healer.Id, JumpPower, abroad.Id)).IsSuccess);

        Assert.Equal(t.AtHome.Id.Value, Send(host, t.Line, t.Body, t.Home));

        Assert.True(host.World.FindNpc(t.AtHome.Id)!.IsAlive);
        Assert.Empty(host.Service.Registry()!.Lost);
        Assert.Empty(host.Service.Registry()!.Crossings);
    }

    /// <summary>#217: quem morreu antes de a linha nascer morreu nas duas. Trazido de volta na filha, vive nela, com o livro dos mortos que ela
    /// herdou; na mãe segue morto, e a mãe não muda.</summary>
    [Fact]
    public void Who_is_brought_back_in_a_line_lives_only_in_that_line()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Powers("soul.restore:40", "soul.restore-within:720"));
        host.Live(3);
        Embodied(host);
        var dead = host.World.Npcs.First(n => n.IsAlive && n.ControllerId is null && n.AgeYears(host.World.CurrentDate) > 20);
        NpcDeath.Apply(host.World, Context(host.World), dead, WorldEventKind.Death, "teste");
        host.Live(2);
        var home = host.Library.CurrentId;
        Assert.True(host.Service.Jump(4 * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Ok);
        var line = host.Library.CurrentId;
        Assert.NotEqual(home, line);
        Assert.True(host.Enter(home).Entered);
        string mother = WorldSnapshot.Serialize(host.World);
        Assert.True(host.Enter(line).Entered);

        var there = host.World.FindNpc(dead.Id)!;
        Assert.False(there.IsAlive);
        Assert.NotNull(host.World.Afterlife!.FallenOf(dead.Id.Value));
        var healer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20);
        Give(host.World, healer);
        var cast = ExtraordinaryInvocationEngine.Invoke(host.World, Context(host.World), new ExtraordinaryInvocation(host.World.NextEventId, healer.Id, JumpPower, dead.Id));
        Assert.True(cast.IsSuccess, cast.Error);
        host.Library.Save(host.World); // sem viver outro dia: a mãe alcançaria o relógio comum, e a comparação abaixo é dela
        Assert.Null(host.World.FindNpc(dead.Id)!.DeathDate);
        Assert.Null(host.World.Afterlife?.FallenOf(dead.Id.Value));

        Assert.True(host.Enter(home).Entered);
        Assert.Equal(mother, WorldSnapshot.Serialize(host.World));
        Assert.NotNull(host.World.FindNpc(dead.Id)!.DeathDate);
        Assert.Empty(host.Service.Registry()!.Lost);
    }

    private static Npc Wearer(MultiverseHost host)
    {
        // o jogador assume assim que o aro dá o poder, e não no terceiro dia: quem o usa pode querer partir por conta própria antes disso (#150)
        bool Powered() => host.World.PowerOrigins is { Artifacts: [{ BearerId: >= 0 } worn] } && host.World.CarrierOf(new NpcId(worn.BearerId)) is not null;
        int day = 0;
        for (; day < 3 && !Powered(); day++) host.Live(1);
        var aro = Assert.Single(host.World.PowerOrigins!.Artifacts);
        var me = host.World.FindNpc(new NpcId(aro.BearerId))!;
        Assert.Equal([JumpPower], host.World.CarrierOf(me.Id)!.PowerIds);
        me.MarkPlayerCharacter(Player);
        me.ChooseCare(true); // o cuidado do corpo ligado (#1187): sem ele o personagem conduzido não bebe sem ordem (#1299) e morre de sede antes do salto
        Assert.True(host.Gateway.Embody(Player, me.Id, PossessionMode.Common));
        if (day < 3) host.Live(3 - day);
        return host.World.FindNpc(me.Id)!;
    }

    private static CraftedItem? RingOf(WorldState world, NpcId bearer) =>
        world.PowerOrigins!.Artifacts.FirstOrDefault(a => a.BearerId == bearer.Value) is { } state ? world.Invention!.Items.Single(i => i.Id == state.ItemId) : null;

    /// <summary>O objeto vai no corpo, gasta lá o tempo de lá, e volta: um só, na casa de sempre.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(0)] // o instante em que o mundo ainda não pôs os objetos dele: põe depois, sem apagar o que veio
    public void Object_that_gives_the_power_travels_on_the_body_and_returns_with_the_life_it_has_left(int toDay)
    {
        using var host = new MultiverseHost(rules: Easy, powers: Worn());
        var me = Wearer(host);
        var home = host.Library.CurrentId;
        var ring = RingOf(host.World, me.Id)!.Value;
        long life = ring.ExpiresTick - host.World.CurrentDate.TotalHours;

        var jump = host.Service.Jump(toDay * DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var abroad = new NpcId(jump.NpcId!.Value);
        Assert.Equal(life, RingOf(host.World, abroad)!.Value.ExpiresTick - host.World.CurrentDate.TotalHours);
        host.Live(2);
        Assert.Equal(2, host.World.PowerOrigins!.Artifacts.Count); // o dele e o do outro eu
        Assert.Contains(JumpPower, host.World.CarrierOf(abroad)!.PowerIds);
        Assert.Equal(life - 48, RingOf(host.World, abroad)!.Value.ExpiresTick - host.World.CurrentDate.TotalHours);

        Assert.Equal(me.Id.Value, Send(host, host.Library.CurrentId, abroad, home));
        Assert.Equal((ring.Id, ring.HouseholdId, life - 48), (RingOf(host.World, me.Id)!.Value.Id, RingOf(host.World, me.Id)!.Value.HouseholdId,
            RingOf(host.World, me.Id)!.Value.ExpiresTick - host.World.CurrentDate.TotalHours));
        host.Live(1);
        Assert.Equal((1, true), (host.World.PowerOrigins!.Artifacts.Count, host.World.CarrierOf(me.Id)!.PowerIds.Contains(JumpPower)));
    }

    /// <summary>#825: a mesma pessoa vive nas duas linhas. O poder, a forma aprendida e o objeto que ela ganha na filha ficam na filha: a mãe
    /// parada não muda, e retomada é o mundo que seria sem filha nenhuma.</summary>
    [Fact]
    public void Power_won_in_a_child_line_never_reaches_the_same_person_in_the_mother()
    {
        const string won = "ganho", learned = "nova";
        var gift = new PowerDescriptor(won, "test", ["attribute.strength:2"], "Active", ["energy.spend:1"], "Guaranteed", [], [], [], [],
            Energy: new PowerEnergyDescriptor(50, [], MasteryPerUse: 5), Forms: [new PowerFormDescriptor(learned, [], [], [], ["training:5"], [])]);
        var laws = new ExtraordinaryScenarioData(true, [Timed, gift]) { Origins = Worn().Origins };
        using var alone = new MultiverseHost(rules: Easy, powers: laws);
        using var host = new MultiverseHost(rules: Easy, powers: laws);
        alone.Live(4);
        host.Live(4);
        var (mother, before) = (host.Library.CurrentId, WorldSnapshot.CanonicalHash(host.World));
        var aro = Assert.Single(host.World.PowerOrigins!.Artifacts);
        var who = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is > 20 and < 45 && n.Id.Value != aro.BearerId).Id;
        Assert.Null(host.World.CarrierOf(who));

        Assert.True(host.Service.Jump(2 * DayMs, enter: true, null, "admin").Ok);
        var (child, there) = (host.Library.CurrentId, host.World.FindNpc(who)!);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(host.World, Context(host.World), who, won).IsSuccess);
        Assert.True(PowerCommands.Use(host.World, Context(host.World), there, won, null, null).Value!.Applied);
        host.Live(1);
        Assert.Contains(learned, host.World.CarrierOf(who)!.Runtime!.LearnedForms!);
        host.World.SetPowerOrigins(host.World.PowerOrigins! with { Artifacts = [host.World.PowerOrigins!.Artifacts[0] with { BearerId = who.Value, Granted = null }] });
        host.World.Invention!.GiveItem(aro.ItemId, there.Household!.Value.Value, there.City);
        host.Live(4);
        Assert.Equal([won, JumpPower], host.World.CarrierOf(who)!.PowerIds.Order(StringComparer.Ordinal));

        var asleep = host.Library.LoadDormant(mother);
        Assert.Equal(before, WorldSnapshot.CanonicalHash(asleep));
        Assert.Null(asleep.CarrierOf(who));
        host.Enter(mother);
        alone.Live((int)(host.World.CurrentDate.TotalHours - alone.World.CurrentDate.TotalHours) / MultiverseHost.Day);
        Assert.Null(host.World.CarrierOf(who));
        Assert.Equal(aro.BearerId, Assert.Single(host.World.PowerOrigins!.Artifacts).BearerId);
        Assert.Equal(WorldSnapshot.CanonicalHash(alone.World), WorldSnapshot.CanonicalHash(host.World));
        Assert.Contains(won, host.Library.LoadDormant(child).CarrierOf(who)!.PowerIds);
    }

    /// <summary>Perdido lá, está perdido: nem ele nem o poder reaparecem em casa.</summary>
    [Fact]
    public void Object_lost_abroad_does_not_come_back_and_neither_does_its_power()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Worn());
        var me = Wearer(host);
        var home = host.Library.CurrentId;
        var jump = host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var abroad = new NpcId(jump.NpcId!.Value);
        var items = host.World.Invention!.Items;
        long lost = RingOf(host.World, abroad)!.Value.Id;
        int at = items.FindIndex(i => i.Id == lost);
        items[at] = items[at] with { ExpiresTick = host.World.CurrentDate.TotalHours }; // gastou-se
        host.Live(1);
        Assert.Null(RingOf(host.World, abroad));

        Assert.Equal(me.Id.Value, Send(host, host.Library.CurrentId, abroad, home));
        Assert.Null(host.World.CarrierOf(me.Id));
        Assert.Empty(host.World.PowerOrigins!.Artifacts);
    }

    /// <summary>Onde as leis não conhecem o objeto nem o poder, ele chega sem nenhum dos dois; em casa, estão com ele de novo.</summary>
    [Fact]
    public void Object_and_power_unknown_to_a_universe_wait_at_home()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Worn());
        var me = Wearer(host);
        var home = host.Library.CurrentId;
        var ring = RingOf(host.World, me.Id)!.Value;
        var there = Foreign(host, 1);
        var abroad = new NpcId(Send(host, home, me.Id, there));
        Assert.Null(host.World.CarrierOf(abroad));

        Assert.Equal(me.Id.Value, Send(host, there, abroad, home));
        Assert.Equal(ring.Id, RingOf(host.World, me.Id)!.Value.Id);
        Assert.Equal([JumpPower], host.World.CarrierOf(me.Id)!.PowerIds);
        host.Live(1);
        Assert.Contains(JumpPower, host.World.CarrierOf(me.Id)!.PowerIds);
    }

    /// <summary>Em casa podem dá-lo por morto; o objeto segue com ele, e a família não ganha um segundo.</summary>
    [Fact]
    public void Object_of_a_traveler_given_up_for_dead_at_home_does_not_turn_into_two()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Worn());
        var me = Wearer(host);
        var ring = RingOf(host.World, me.Id)!.Value;
        var capsule = Crossing.Leave(host.World, Context(host.World), me, 1);
        Crossing.Settle(host.World, capsule.CrossingId);
        me.MarkPresumedDead(host.World.CurrentDate.TotalHours);
        host.Live(1);
        Assert.Equal(ring.Id, RingOf(host.World, me.Id)!.Value.Id);
        Assert.DoesNotContain(host.World.Invention!.Leavings ?? [], l => l.ItemId == ring.Id);
        Assert.DoesNotContain(host.World.Npcs, n => n.IsAlive && host.World.CarrierOf(n.Id)?.PowerIds.Contains(JumpPower) == true);
    }

    /// <summary>O estranho não tem casa: a peça está no corpo. Se ele arranja uma, a peça é dela, e nada se perde na mudança.</summary>
    [Fact]
    public void Traveler_who_settles_abroad_keeps_the_object()
    {
        using var host = new MultiverseHost(rules: Easy, powers: Worn());
        Wearer(host);
        var jump = host.Service.Jump(DayMs, true, null, Player, host.Service.VoyagerOf(Player)! with { ByOrder = true }).Value!;
        var body = host.World.FindNpc(new NpcId(jump.NpcId!.Value))!;
        Assert.Equal(-1, RingOf(host.World, body.Id)!.Value.HouseholdId);
        var home = host.World.Households.First(h => !h.IsEmpty);
        body.JoinHousehold(home.Id);
        home.AddMember(body.Id);
        host.Live(1);
        Assert.Equal((home.Id.Value, true), (RingOf(host.World, body.Id)!.Value.HouseholdId, host.World.CarrierOf(body.Id)!.PowerIds.Contains(JumpPower)));
    }

    /// <summary>O poder que o destino não conhece espera em casa, e o que ele conhece vai e volta; a dose está no corpo.</summary>
    [Fact]
    public void Power_the_destination_does_not_know_is_not_lost_and_the_dose_goes_along()
    {
        PowerDescriptor Plain(string id) => new(id, "test", [], "Passive", [], "Guaranteed", [], [], [], []);
        var origins = new PowerOriginRules(PowerEnvironment.Usual, [], [new PowerExposure("raio", 1000, ["a"], 0, 0)], []);
        using var host = new MultiverseHost(rules: Easy, powers: new(true, [Plain("a"), Plain("b")]) { Origins = origins });
        using var there = new MultiverseHost(rules: Easy, seed: 691, powers: new(true, [Plain("a")]) { Origins = origins });
        host.Live(3);
        there.Live(1);
        var (home, abroad) = (host.World, there.World);
        var me = Adult(home);
        home.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(me.Id, ["a", "b"], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        home.SetPowerOrigins(new PowerOriginState([], [new PowerDose(me.Id.Value, "raio", 700, home.CurrentDate.TotalHours - 2)]));

        var gone = Crossing.Leave(home, Context(home), me, abroad.Seed);
        Crossing.Settle(home, gone.CrossingId);
        var body = Crossing.Arrive(abroad, Context(abroad), gone);
        Assert.Equal(["a"], abroad.CarrierOf(body.Id)!.PowerIds);
        var dose = Assert.Single(abroad.PowerOrigins!.Doses, d => d.NpcId == body.Id.Value);
        Assert.Equal((700, abroad.CurrentDate.TotalHours - 2), (dose.Milli, dose.Tick));
        dose.Milli = 900;

        var back = Crossing.Arrive(home, Context(home), Crossing.Leave(abroad, Context(abroad), body, home.Seed));
        Assert.Equal((me.Id, 900L), (back.Id, Assert.Single(home.PowerOrigins!.Doses, d => d.NpcId == me.Id.Value).Milli));
        Assert.Equal(["a", "b"], home.CarrierOf(me.Id)!.PowerIds);
    }
}
