using LivingWorld.Api.Advance;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Integration.Multiverse;

/// <summary>#1466: «Voltar para antes do avanço»: o pulo do multiverso acha o mundo como era quando se pediu, com o corpo de quem jogava, e o que se passou fica na outra linha.</summary>
public class AdvanceReturnTests
{
    [Fact]
    [Trait("Speed", "Slow")]
    public void Going_back_finds_the_world_and_the_body_as_they_were_and_keeps_what_was_lived()
    {
        using var host = new MultiverseHost();
        host.LiveHours(29); // cinco horas dentro do dia: a gravação comum não tem este instante
        var me = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) >= 20);
        Assert.True(host.Players.Incarnate(host.World, me.Id, "p", PossessionMode.Full).IsSuccess);
        long at = host.World.CurrentDate.TotalMilliseconds;
        var advance = new AdvanceService(host.Host, host.Simulation, host.Gateway, host.Library, host.Sink);
        var asked = advance.Ask(new AdvanceRequest("p", UntilMs: at + 90 * MultiverseHost.DayMs, Stops: [], Body: AdvanceService.Watch), "p", admin: true);
        Assert.True(asked.Ok, asked.Error);
        string before = WorldSnapshot.CanonicalHash(host.World); // já sem o jogador
        for (int day = 0; day < 91 && advance.Running; day++)
            for (int hour = 0; hour < MultiverseHost.Day && advance.Running; hour++)
            {
                host.LiveHours(1);
                advance.AfterTick(host.World);
            }
        Assert.Equal("arrived", advance.View().Ended);
        var lived = host.Library.CurrentId;
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(host.World));

        var back = host.Service.Jump(advance.View().ReturnMs!.Value, enter: true, null, "admin");

        Assert.True(back.Ok, back.Error);
        Assert.Equal(at, host.World.CurrentDate.TotalMilliseconds);
        Assert.NotEqual(lived, host.Library.CurrentId);
        Assert.Contains(host.Library.List(), w => w.WorldId == lived);
        Assert.True(host.World.FindNpc(me.Id) is { IsAlive: true });
        Assert.Equal("none", advance.View().Phase); // o avanço era do outro mundo
        Assert.True(host.Players.Incarnate(host.World, me.Id, "p", PossessionMode.Full).IsSuccess);
    }
}
