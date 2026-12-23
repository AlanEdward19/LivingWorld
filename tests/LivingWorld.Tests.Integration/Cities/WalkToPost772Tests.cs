using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#772: no passo fino (Δ 2 s, o do observador a 60×) quem vai ao trabalho anda até o posto dele, na lavoura também: não salta da porta do lugar para o canteiro no tick da chegada.</summary>
[Trait("Category", "Scenario")]
public class WalkToPost772Tests
{
    private const int Delta = 2000;

    /// <summary>Na versão de antes a Vila 4242 tinha 78 saltos na chegada, de 20 células em média, e a Cidade 214, até 44 células (66 m).</summary>
    [Theory]
    [InlineData("cidade-media", 4242, 24, 60)]
    [InlineData("cidade-media", 7, 24, 60)]
    [InlineData("cidade-media", 11, 14, 40)]
    [InlineData("grande-metropole", 4242, 14, 150)]
    public void Who_arrives_at_work_walks_to_the_post_and_no_post_holds_more_than_its_limit(string period, int seed, int hours, int atLeast)
    {
        var (world, clock) = MenuWorlds.Load(period, (ulong)seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        var last = new Dictionary<long, (CellCoord Pose, bool ToWork)>();
        int atField = 0, jumps = 0, crowded = 0;
        double worst = 0;
        var worstOf = "";
        for (int t = 0; t < hours * 3600 * 1000L / Delta; t++)
        {
            clock.Run(world, 1, Delta);
            var onPlot = new Dictionary<CellCoord, int>();
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var pose = PlayerGround.PoseOf(world, npc);
                bool field = npc.Interior is not null && PlayerGround.InsideBuilding(world, npc) is null;
                if (field && npc.CurrentAction == ActionType.Work && npc.Employer is { } at && WorkStands.IsField(world.FindWorkplace(at)!)) onPlot[pose] = onPlot.GetValueOrDefault(pose) + 1;
                if (last.TryGetValue(npc.Id.Value, out var was) && was.ToWork && npc.CurrentAction != ActionType.Travel)
                {
                    if (field && npc.CurrentAction == ActionType.Work) atField++;
                    double moved = Math.Sqrt(Math.Pow(was.Pose.X - pose.X, 2) + Math.Pow(was.Pose.Y - pose.Y, 2));
                    if (moved > 4) jumps++; // 6 m em 2 s
                    if (moved > worst) (worst, worstOf) = (moved, $"{npc.Id} {npc.CurrentAction} {was.Pose}→{pose} {world.CurrentDate}");
                }

                last[npc.Id.Value] = (pose, npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work);
            }

            crowded = Math.Max(crowded, onPlot.Count == 0 ? 0 : onPlot.Values.Max());
        }

        Assert.True(atField >= atLeast, $"só {atField} chegadas a posto no campo");
        Assert.True(jumps == 0, $"{jumps} saltos na chegada, o maior de {worst:F0} células em 2 s: {worstOf}");
        Assert.True(crowded == 1, $"{crowded} lavradores no mesmo canteiro"); // #253: um por canteiro
    }

    /// <summary>O posto guardado é do mundo, não da memória do processo: salvo com gente a caminho e reaberto, cada um chega ao mesmo posto na mesma hora. E o mundo salvo antes do campo existir abre igual.</summary>
    [Fact]
    public void A_walker_saved_on_the_way_to_the_post_arrives_at_the_same_post()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        Assert.DoesNotContain("TravelStand", WorldSnapshot.Serialize(world), StringComparison.OrdinalIgnoreCase); // sem ninguém a caminho no passo fino o campo não aparece
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        Assert.DoesNotContain("TravelStand", WorldSnapshot.Serialize(world), StringComparison.OrdinalIgnoreCase); // nem de hora em hora
        for (int t = 0; t < 6 * 1800 && world.Npcs.Count(n => n.TravelStand is not null && n.CurrentAction == ActionType.Travel) < 3; t++) clock.Run(world, 1, Delta);
        var walkers = world.Npcs.Where(n => n.TravelStand is not null && n.CurrentAction == ActionType.Travel).Select(n => n.Id).ToList();
        Assert.True(walkers.Count >= 3);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        for (int t = 0; t < 900; t++)
        {
            clock.Run(world, 1, Delta);
            clock.Run(reopened, 1, Delta);
            foreach (var id in walkers)
                Assert.Equal(PlayerGround.PoseOf(world, world.FindNpc(id)!), PlayerGround.PoseOf(reopened, reopened.FindNpc(id)!));
        }

        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
    }
}
