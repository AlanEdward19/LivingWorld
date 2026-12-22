using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#618 (AD-407): o pulo do tempo ("6 · Pular") acaba quando o jogador age, não quando o cliente só pergunta a pose. O cliente manda o
/// passo de rumo zero a cada 1,5 s perto de prédio e ao fim de uma ação; na gravação da vila o pulo parava em ~35 min com motivo "comando".</summary>
public class SkipPoseQuery618Tests
{
    [Fact]
    public void A_zero_walk_pose_query_keeps_the_skip_and_a_real_step_ends_it()
    {
        var arm = Village(5618, initialPopulation: 20);
        var players = new PlayerService(arm.Sink);
        Assert.True(players.Incarnate(arm.World, Pick(arm.World).Id, "ana").IsSuccess);
        Assert.True(players.Accelerate(arm.World, "ana").IsSuccess);

        players.Walk(arm.World, "ana", 0, 0, seq: 1); // a pose, sem mudar o rumo (o corpo já está parado no pulo)
        Assert.NotNull(players.Skip);
        Assert.Null(players.LastWakeReason);

        players.Walk(arm.World, "ana", 1000, 0, seq: 2); // WASD: o jogador agiu
        Assert.Null(players.Skip);
        Assert.Equal("comando", players.LastWakeReason);
    }
}
