using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Economy.Mining;

namespace LivingWorld.Tests.Unit.Geography.Relief;

/// <summary>#700 com #772: no passo fino, a ida ao posto de trabalho na serra paga a subida e a volta nos prédios, no mesmo caminho em que o corpo é visto.</summary>
public class HillCommute772Tests
{
    [Fact]
    public void The_walk_to_the_stand_on_the_hill_costs_the_climb_and_the_body_follows_it_cell_by_cell()
    {
        var (world, clock) = MountainVillage.Load();
        clock.Run(world, 30);
        world.UsePlayers(LivingWorld.Domain.Population.PlayerRules.Default);
        clock.Run(world, 1, 500); // o passo fino
        Assert.True(world.FineTime);
        var ctx = new TickContext(world, world.Rng, world.Scheduler);
        var geology = world.Map.Geology!;
        int walked = 0, uphill = 0;
        var crew = world.Npcs.Where(n => n.IsAlive && n.Employer is not null && n.Household is not null
            && world.FindHousehold(n.Household.Value)!.Location != world.FindWorkplace(n.Employer.Value)!.Location).ToList();
        foreach (var npc in crew) // a turma inteira em casa antes da primeira ida: quem já estivesse no canteiro tomaria a vaga da encosta
        {
            if (npc.Interior is not null) npc.ExitBuilding();
            npc.SetTravelStand(null);
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            npc.MoveTo(world.FindHousehold(npc.Household!.Value)!.Location, world.CurrentDate.TotalHours);
        }

        foreach (var npc in crew)
        {
            var home = npc.CurrentLocation;
            BehaviorDecisionSystem.GoToWorkNow(world, ctx, npc);
            if (npc.TravelLegTo is not { } end) continue;
            walked++;
            long start = npc.ActionStartedAtMs, ms = npc.TravelLegEndMs - start;
            var route = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Get(world, home, end);
            double climb = Math.Abs(geology.HeightM(end) - geology.HeightM(home));
            Assert.True(ms >= LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, npc, home, end, LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, npc)));
            if (climb > 1)
            {
                uphill++;
                // entre as mesmas pontas, no sentido que sobe custa mais (contra a reta plana, a ida pela terra batida custa menos com ou sem morro)
                var back = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Get(world, end, home);
                var (up, down) = geology.HeightM(end) > geology.HeightM(home) ? (route, back) : (back, route);
                Assert.True(up.Cost > down.Cost, $"a subida saiu de graça: {home} a {end}, sobe {up.Cost}, desce {down.Cost}");
            }

            var last = home;
            for (int i = 0; i <= 2000; i++)
            {
                var at = TravelPose.CellAt(world, npc, start + ms * i / 2000);
                if (TravelPose.PathOf(world, home, end).Count < 1500) Assert.True(Math.Max(Math.Abs(at.X - last.X), Math.Abs(at.Y - last.Y)) <= 1, $"saltou de {last} para {at}");
                last = at;
            }

            Assert.Equal(end, last);
        }

        Assert.True(walked >= 5 && uphill >= 1, $"{walked} idas, {uphill} com subida");
    }
}
