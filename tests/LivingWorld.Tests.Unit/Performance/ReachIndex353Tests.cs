using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Performance;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Performance;

/// <summary>#353 (custo): o alcance da conversa (<see cref="SocialInteractions.AnyoneInReach"/>) olha as células perto e os grupos de quem está dentro de prédio, e o
/// prédio da célula (<see cref="PlayerGround.BuildingIdAt"/>) sai do índice de células. As respostas têm de ser as da varredura de antes (todos os vivos, todos os
/// prédios), hora a hora, no sandbox (gente dentro de casa e no turno) e no mundo de escala.</summary>
public class ReachIndex353Tests
{
    [Fact]
    public void Reach_and_building_lookups_answer_like_the_full_scan_in_the_sandbox()
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 263UL;
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        AssertSameAsScan(world, clock, hours: 72);
    }

    [Fact]
    public void Reach_and_building_lookups_answer_like_the_full_scan_in_the_scale_world()
    {
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, 200);
        AssertSameAsScan(world, clock, hours: 48);
    }

    private static void AssertSameAsScan(WorldState world, WorldClock clock, int hours)
    {
        int reached = 0, inside = 0;
        for (int h = 0; h < hours; h++)
        {
            clock.Tick(world);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                bool scan = ScanReach(world, npc);
                Assert.Equal(scan, SocialInteractions.AnyoneInReach(world, npc));
                if (scan) reached++;
                var at = PlayerGround.PoseOf(world, npc);
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        var cell = new CellCoord(at.X + dx, at.Y + dy);
                        long? expected = ScanBuilding(world, cell);
                        Assert.Equal(expected, PlayerGround.BuildingIdAt(world, cell));
                        if (expected is not null) inside++;
                    }
            }
        }
        Assert.True(reached > 0 && inside > 0, $"o teste precisa de gente ao alcance ({reached}) e de células com prédio ({inside})");
    }

    private static bool ScanReach(WorldState world, LivingWorld.Domain.Population.Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        bool known = false;
        long? inside = null;
        foreach (var other in world.AliveNpcIndex.Alive)
            if (SocialInteractions.InReach(world, npc, at, other, ref known, ref inside)) return true;
        return false;
    }

    private static long? ScanBuilding(WorldState world, CellCoord cell)
    {
        long now = world.CurrentDate.TotalHours;
        foreach (var building in world.Buildings)
        {
            if (building.Position is not { } origin || building.CompletedAtTick > now) continue;
            if (BuildingLayoutCache.Of(building).CoversGround(new CellCoord(cell.X - origin.X, cell.Y - origin.Y))) return building.Id.Value;
        }
        return null;
    }
}
