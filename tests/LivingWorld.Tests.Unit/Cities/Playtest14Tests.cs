using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#275 (épico #246): sobras da 11ª rodada de jogo do sandbox: o uso em curso não volta como oferta ("Fila" repetindo o banho que se toma).</summary>
public class Playtest14Tests
{
    private const int Fine = 250;

    [Fact]
    public void The_use_the_body_is_running_is_not_offered_again_so_the_queue_never_repeats_the_current_bath()
    {
        var root = SandboxFixtures.Parse();
        root["StartHour"] = 14;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        var service = new PlayerService(new AllEvents());
        Assert.True(service.SetTickDelta(world, "alan", Fine).IsSuccess);
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
        var shower = PlayerService.Reach(world, "alan")!.First(o => o.Kind == "object" && o.Uses!.Any(u => u.Id == "shower"));
        Assert.True(service.Interact(world, "alan", "object", shower.Id, "use:shower").IsSuccess);
        for (int i = 0; i < 40 && marina.BodyTask is not { Use: "shower" }; i++) clock.Tick(world, Fine);
        Assert.Equal("shower", marina.BodyTask?.Use);

        var again = PlayerService.Reach(world, "alan")!.Where(o => o.Kind == "object" && o.Id == shower.Id).ToList();
        Assert.DoesNotContain(again, o => o.Uses!.Any(u => u.Id == "shower")); // o banho em curso não se oferece nem entra na fila
        Assert.False(service.Interact(world, "alan", "object", shower.Id, "queue:shower").IsSuccess);
        Assert.Contains(PlayerService.Reach(world, "alan")!, o => o.Kind == "object" && o.Id != shower.Id); // as outras peças seguem à mão, para a fila
    }
}
