using LivingWorld.Api.Multiverse;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Multiverse;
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
