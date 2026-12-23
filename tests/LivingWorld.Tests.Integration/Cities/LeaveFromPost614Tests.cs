using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#614: no passo fino (Δ 2 s, o do observador a 60×) quem sai do posto no campo parte de onde está, e quem muda de destino no caminho vira ali: o motor, a pose e a rota que o cliente
/// desenha saem do mesmo lugar, e a chegada desenhada é a do motor.</summary>
[Trait("Category", "Scenario")]
public class LeaveFromPost614Tests
{
    /// <summary>Na versão de antes a rota começava na célula do lugar de trabalho, a 20–22 células do posto na média (até 44): o boneco andava esse trecho depois da saída do motor e chegava até ~50 s atrasado.
    /// Quem mudou de destino no caminho saltava até 50 células.</summary>
    [Theory]
    [InlineData("grande-metropole", 4242, 14, 150)]
    [InlineData("cidade-media", 7, 24, 60)]
    [InlineData("cidade-media", 4242, 24, 60)]
    public void Who_leaves_a_field_post_starts_the_trip_where_the_body_is_and_is_drawn_arriving_on_time(string period, int seed, int hours, int atLeast)
    {
        const int delta = 2000;
        var (world, clock) = MenuWorlds.Load(period, (ulong)seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        var last = new Dictionary<long, (CellCoord Pose, bool Field)>();
        int leftField = 0, jumps = 0;
        double worstLateSeconds = 0, worstPace = 0, worstJump = 0;
        for (int t = 0; t < hours * 3600 * 1000L / delta; t++)
        {
            clock.Run(world, 1, delta);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var pose = PlayerGround.PoseOf(world, npc);
                if (npc.CurrentAction == ActionType.Travel && last.TryGetValue(npc.Id.Value, out var was))
                {
                    double moved = Cells(was.Pose, pose);
                    worstJump = Math.Max(worstJump, moved);
                    if (moved > 4) jumps++; // 6 m em 2 s: ninguém anda a 3 m/s
                    if (was.Field && npc.TravelLegTo is not null)
                    {
                        leftField++;
                        var drawn = LivingScopeProjector.Build(world, new VisualScope(VisualScopeKind.City, npc.City!.Value.ToString())).Npcs.Single(n => n.Id == npc.Id);
                        Assert.Equal(npc.TravelLegEndMs, drawn.RouteArrivalAtMs);
                        double meters = 0;
                        for (int i = 1; i < drawn.Route!.Count; i++) meters += Cells(drawn.Route[i - 1], drawn.Route[i]) * WorldScale.CellMeters;
                        double pace = meters / ((drawn.RouteArrivalAtMs!.Value - drawn.RouteDepartedAtMs!.Value) / 1000.0);
                        worstPace = Math.Max(worstPace, pace);
                        worstLateSeconds = Math.Max(worstLateSeconds, Cells(was.Pose, drawn.Route[0]) * WorldScale.CellMeters / pace); // route_walk.gd (#597): o trecho até o começo da rota, no passo da perna
                    }
                }

                last[npc.Id.Value] = (pose, npc.Interior is not null && PlayerGround.InsideBuilding(world, npc) is null);
            }
        }

        Assert.True(leftField >= atLeast, $"só {leftField} saídas de posto no campo");
        Assert.True(worstLateSeconds == 0, $"a chegada desenhada atrasa até {worstLateSeconds:F0} s da do motor");
        Assert.True(worstPace <= 1.75, $"a perna que conta o trecho do posto sai a {worstPace:F2} m/s"); // o teto do passo largo (#660)
        Assert.True(jumps == 0, $"{jumps} saltos de quem viaja, o maior de {worstJump:F0} células em 2 s");
    }

    /// <summary>O lugar de onde a pessoa partiu é do mundo, não da memória do processo: salvo no meio do caminho e reaberto, ela segue do mesmo ponto e chega na mesma hora.</summary>
    [Fact]
    public void A_walker_saved_on_the_way_from_the_post_goes_on_from_the_same_place()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        for (int t = 0; t < 6 * 1800 && !world.Npcs.Any(n => n.TravelFrom is not null && n.TravelLegEndMs - world.CurrentDate.TotalMilliseconds > 10_000); t++) clock.Run(world, 1, 2000);
        var walker = world.Npcs.First(n => n.TravelFrom is not null);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        var again = reopened.FindNpc(walker.Id)!;
        Assert.Equal(walker.TravelFrom, again.TravelFrom);
        var arrivals = new List<(long Ms, CellCoord At)>();
        foreach (var (w, who) in new[] { (world, walker), (reopened, again) })
        {
            var poses = new List<CellCoord>();
            while (who.CurrentAction == ActionType.Travel && poses.Count < 1800)
            {
                clock.Run(w, 1, 2000);
                poses.Add(PlayerGround.PoseOf(w, who));
            }
            arrivals.Add((w.CurrentDate.TotalMilliseconds, poses[0])); // a primeira pose do caminho e o instante em que chegou
        }

        Assert.Equal(arrivals[0], arrivals[1]);
    }

    private static double Cells(CellCoord a, CellCoord b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2));
}
