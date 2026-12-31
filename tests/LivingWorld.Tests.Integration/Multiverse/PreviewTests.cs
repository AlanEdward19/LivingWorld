using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#695: olhar um instante, o custo e o risco antes de saltar. A prévia não muda nada.</summary>
public class PreviewTests
{
    private const long DayMs = MultiverseHost.DayMs;
    private const string Player = "viajante", Power = "power.volta";

    private static ExtraordinaryScenarioData Powers(string reliability = "Guaranteed") => new(true,
        [new PowerDescriptor(Power, "test", ["multiverse.jump:3600", "multiverse.cross"], "Active", ["carrier.health:7"], reliability, [], [], [], [])]);

    private static Npc Embodied(MultiverseHost host, bool gifted)
    {
        var npc = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is > 20 and < 45);
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        if (gifted) host.World.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(npc.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        return npc;
    }

    [Fact]
    public void Preview_tells_who_lived_then_and_changes_nothing()
    {
        using var host = new MultiverseHost();
        host.Live(4);
        var gone = host.World.Npcs.First(n => n.IsAlive);
        gone.Die(host.World.CurrentDate);
        host.Live(1);
        string before = WorldSnapshot.CanonicalHash(host.World);

        var view = host.Service.Preview(2 * DayMs + 5, null, null).Value!;

        Assert.Equal(2 * DayMs, view.AtMs); // o instante gravado que o salto usaria
        Assert.Contains(view.Gone, p => p.NpcId == gone.Id.Value && p.Name == gone.Name);
        Assert.Equal(view.PopulationNow + 1, view.Population);
        Assert.Null(view.Passage); // ninguém conduzido: nada a pagar
        Assert.Equal(before, WorldSnapshot.CanonicalHash(host.World));
        Assert.Equal(404, host.Service.Preview(-1, null, null).Status);
        Assert.Equal(404, host.Service.Preview(null, Guid.NewGuid(), null).Status);
        Assert.Equal(400, host.Service.Preview(0, host.Library.CurrentId, null).Status);
        using var off = new MultiverseHost(on: false);
        Assert.Equal(409, off.Service.Preview(0, null, null).Status);
    }

    [Fact]
    public void Preview_shows_what_the_passage_costs_and_risks()
    {
        using var host = new MultiverseHost(powers: Powers("ResolutionCheck"));
        host.Live(3);
        var me = Embodied(host, gifted: true);
        (int health, string hash) = (me.Health, WorldSnapshot.CanonicalHash(host.World));

        var passage = host.Service.Preview(DayMs, null, Player).Value!.Passage!;

        Assert.Equal(("power", Power, true, (string?)null), (passage.Means, passage.Name, passage.MayFizzle, passage.Refusal));
        Assert.Equal(["carrier.health:7"], passage.Costs);
        Assert.Equal(1, passage.Success + passage.Partial + passage.Failure + passage.Critical, 6);
        Assert.Equal(0.05, passage.Critical, 6);
        Assert.InRange(passage.Success, 0.05, 0.95);
        Assert.Equal((20, 30), (passage.Injury, passage.DriftDays));
        Assert.Equal((health, hash), (me.Health, WorldSnapshot.CanonicalHash(host.World)));
    }

    [Fact]
    public void Preview_without_means_says_why_not_and_the_visitor_knows_the_way_home()
    {
        using var host = new MultiverseHost(powers: Powers());
        host.Live(3);
        var home = host.Library.CurrentId;
        var me = Embodied(host, gifted: false);
        var refused = host.Service.Preview(DayMs, null, Player).Value!;
        Assert.Equal(("none", (Guid?)null), (refused.Passage!.Means, refused.HomeId));
        Assert.NotNull(refused.Passage.Refusal);

        Assert.True(host.Service.Jump(DayMs, true, null, "admin", new Voyager(me.Id, Player, ByOrder: true)).Ok);

        var away = host.Service.Preview(null, home, Player).Value!;
        Assert.Equal((home, (Guid?)home, (long?)null, 0), (away.UniverseId, away.HomeId, away.AtMs, away.Passage!.DriftDays));
    }

    private static ExtraordinaryScenarioData Only(string effect, string cost = "carrier.health:1") =>
        new(true, [new PowerDescriptor(Power, "test", [effect], "Active", [cost], "Guaranteed", [], [], [], [])]);

    private static Npc Self(MultiverseHost host) => PlayerCommands.ControlledBy(host.World, Player)!;

    private static void Go(MultiverseHost host, Func<Outcome<string>> ask)
    {
        var me = Self(host);
        me.SetHealth(100);
        var asked = ask();
        Assert.True(asked.Ok, asked.Error);
        host.Through(Player);
        host.Wait();
    }

    /// <summary>#1463: ir, voltar dentro da viagem e voltar para casa, com o poder que o corpo tem. O que só salta no tempo também serve para a volta.</summary>
    [Theory]
    [InlineData("multiverse.cross")]
    [InlineData("multiverse.jump:3600")]
    public void Whoever_left_and_is_alive_gets_home_from_a_line_inside_a_line(string wayBack)
    {
        using var host = new MultiverseHost(powers: Only(wayBack), name: "Isgard");
        host.Live(4);
        var home = host.Library.CurrentId;
        var me = Embodied(host, gifted: true);
        Assert.True(host.Service.Jump(2 * DayMs, true, null, "admin", new Voyager(me.Id, Player, ByOrder: true)).Ok);
        Assert.Equal("Isgard, 1ª mudança", host.World.Name);
        host.Live(1);
        Assert.True(host.Service.Jump(2 * DayMs, true, null, "admin", new Voyager(Self(host).Id, Player, ByOrder: true)).Ok);
        Assert.Equal("Isgard, 2ª mudança", host.World.Name); // nunca o nome da mãe com mais um pedaço

        var preview = host.Service.Preview(null, home, Player).Value!;
        Assert.Equal((home, (string?)null, "power", (string?)null), (preview.HomeId!.Value, preview.DiedIn, preview.Passage!.Means, preview.Passage.Refusal));
        Go(host, () => host.Service.Enter(home, host.Service.VoyagerOf(Player)) is { Ok: true } gone ? gone.Value!.Outcome : Outcome<string>.Refuse(409, "não foi"));

        Assert.Equal(home, host.Library.CurrentId);
        Assert.True(Self(host).IsAlive);
        Assert.Equal(me.Name, Self(host).Name);
    }

    [Fact]
    public void A_power_that_only_jumps_leads_to_no_line_but_home()
    {
        using var host = new MultiverseHost(powers: Only("multiverse.jump:3600"));
        host.Live(4);
        var me = Embodied(host, gifted: true);
        var other = host.Service.Jump(DayMs, false, "Outra", "admin").Value!.Universe!.Id;
        Assert.True(host.Service.Jump(2 * DayMs, true, null, "admin", new Voyager(me.Id, Player, ByOrder: true)).Ok);
        Assert.Equal("none", host.Service.Preview(null, other, Player).Value!.Passage!.Means);
    }

    /// <summary>#1463: quem está exausto lê o que fazer, e refeito o corpo a volta abre.</summary>
    [Fact]
    public void Who_cannot_pay_the_way_home_is_told_what_the_body_lacks()
    {
        using var host = new MultiverseHost(powers: Only("multiverse.cross", "carrier.sleep:25"));
        host.Live(4);
        var home = host.Library.CurrentId;
        var me = Embodied(host, gifted: true);
        Assert.True(host.Service.Jump(2 * DayMs, true, null, "admin", new Voyager(me.Id, Player, ByOrder: true)).Ok);
        Self(host).SetSleep(0, host.World.CurrentDate.TotalHours);
        Assert.Equal("Seu corpo não aguenta a passagem agora. Antes de partir: durma algumas horas.", host.Service.Preview(null, home, Player).Value!.Passage!.Refusal);
        Self(host).SetSleep(100, host.World.CurrentDate.TotalHours);
        Assert.Null(host.Service.Preview(null, home, Player).Value!.Passage!.Refusal);
    }

    /// <summary>#1463: morreu na primeira linha, e quem joga reabriu o dia de antes: o de lá está vivo, a tela diz o que houve com o outro, e ele volta.</summary>
    [Fact]
    public void Dying_in_a_line_leaves_the_one_from_before_alive_and_free_to_go_home()
    {
        using var host = new MultiverseHost(powers: Only("multiverse.cross"), name: "Isgard");
        host.Live(4);
        var home = host.Library.CurrentId;
        var me = Embodied(host, gifted: true);
        Assert.True(host.Service.Jump(2 * DayMs, true, null, "admin", new Voyager(me.Id, Player, ByOrder: true)).Ok);
        var died = Self(host);
        host.Live(1);
        died.Die(host.World.CurrentDate);
        host.Library.Save(host.World);
        Assert.True(host.Service.Jump(2 * DayMs, true, null, "admin").Ok); // a câmera de quem já não tem corpo
        Assert.True(host.Gateway.Embody(Player, died.Id, PossessionMode.Common));

        var preview = host.Service.Preview(null, home, Player).Value!;
        Assert.Equal(("Isgard, 1ª mudança", (string?)null), (preview.DiedIn, preview.Passage!.Refusal));
        Go(host, () => host.Service.Enter(home, host.Service.VoyagerOf(Player)) is { Ok: true } gone ? gone.Value!.Outcome : Outcome<string>.Refuse(409, "não foi"));

        Assert.Equal(home, host.Library.CurrentId);
        Assert.True(Self(host).IsAlive);
    }

    [Theory]
    [InlineData("Isgard · linha 1", "Isgard, 1ª mudança")]
    [InlineData("Isgard · linha 1 · linha 2", "Isgard, 2ª mudança")]
    [InlineData("Isgard · linha 1 · l · linha 3", "Isgard, 3ª mudança")]
    [InlineData("Isgard, 1ª mudança", "Isgard, 1ª mudança")]
    [InlineData("Vila · do Sul", "Vila · do Sul")]
    public void Old_line_names_read_like_the_new_ones(string saved, string shown) => Assert.Equal(shown, LineNames.Modern(saved));

    [Fact]
    public void Preview_refuses_before_the_attempt_when_the_body_cannot_pay()
    {
        using var host = new MultiverseHost(powers: Powers());
        host.Live(3);
        var me = Embodied(host, gifted: true);
        Assert.Null(host.Service.Preview(DayMs, null, Player).Value!.Passage!.Refusal);

        me.SetHealth(6); // o poder cobra 7

        string? refusal = host.Service.Preview(DayMs, null, Player).Value!.Passage!.Refusal;
        Assert.NotNull(refusal);
        Assert.DoesNotContain("Costs", refusal);
        Assert.False(host.Service.Jump(DayMs, true, null, "player", new Voyager(me.Id, Player, ByOrder: false)).Ok);
    }

    [Fact]
    public void Preview_never_calls_a_grown_traveler_not_yet_born()
    {
        using var host = new MultiverseHost(powers: Powers());
        host.Live(3);
        var home = host.Library.CurrentId;
        var me = Embodied(host, gifted: false);
        host.ClockFor(host.World).Run(host.World, 13, 50); // sai no meio da hora: a casa e o corpo não vivem o mesmo tempo
        var born = me.BirthDate;
        Assert.True(host.Service.Jump(DayMs, true, null, "admin", new Voyager(me.Id, Player, ByOrder: true)).Ok);
        host.Live(2); // envelhece fora: volta com outra data de nascimento

        var visited = host.Service.Preview(0, null, Player).Value!; // instante gravado pela mãe, antes de o viajante chegar aqui
        Assert.DoesNotContain(visited.NotBorn, p => p.AgeYears > 0);

        var visitor = host.World.Npcs.Single(n => n.PlayerCharacterOf == Player && n.IsAlive);
        var back = host.Service.Enter(home, new Voyager(visitor.Id, Player, ByOrder: true));
        Assert.True(back.Ok, back.Error);
        host.Wait();
        Assert.Equal(home, host.Library.CurrentId);

        Assert.NotEqual(born, host.World.Npcs.Single(n => n.PlayerCharacterOf == Player && n.IsAlive).BirthDate); // senão o teste não prova nada

        var past = host.Service.Preview(DayMs, null, Player).Value!;
        Assert.DoesNotContain(past.NotBorn, p => p.AgeYears > 0);
        Assert.DoesNotContain(past.Gone, p => p.Name == me.Name);
    }
}
