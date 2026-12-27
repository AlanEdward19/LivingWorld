using LivingWorld.Api.Players;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#1158: o risco que o jogador leu chega ao motor pelo canal persistente, e o motor recusa quando ele já subiu.</summary>
public class PowerRiskChannelTests
{
    private const string Player = "jogador", Power = "dom", Form = "brasa";

    [Theory]
    [InlineData($"\"command\":\"power\",\"powerId\":\"{Power}\"")]
    [InlineData($"\"command\":\"form\",\"formId\":\"{Form}\"")]
    public void The_risk_read_by_the_player_reaches_the_engine(string command)
    {
        using var host = new MultiverseHost(powers: new ExtraordinaryScenarioData(true, [new PowerDescriptor(Power, "test", ["attribute.strength:1"], "Active", [], "Guaranteed", [], [], [], [],
            Forms: [new PowerFormDescriptor(Form, [], [], [], [], [])], Toll: new PowerTollDescriptor(1, 0, 0, 0, 0, [new PowerHarmRule("wound:40", 0.25, 0, false, 0)]))]));
        host.Live(1);
        var npc = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is > 20 and < 45);
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        host.World.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(npc.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));
        npc.SetHealth(30);

        string Sent(double read) => PlayerChannelEndpoints.Handle(host.Gateway, Player, FormattableString.Invariant($"{{\"seq\":1,{command},\"seenDeathPercent\":{read}}}")).ToJsonString();
        Assert.Contains("seenDeathPercent: o risco de morrer subiu para 25%", Sent(0), StringComparison.Ordinal);
        Assert.Equal(30, npc.Health);
        Assert.DoesNotContain("seenDeathPercent", Sent(25), StringComparison.Ordinal);
    }
}
