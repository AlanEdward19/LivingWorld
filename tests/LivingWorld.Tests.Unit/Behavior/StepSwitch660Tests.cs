using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#660: o mundo troca de passo (o jogador chega perto, ou pula o tempo) com gente no meio do caminho. Quem anda segue do ponto
/// onde está: a mesma rota, sem salto maior que um passo e sem parar dentro de um prédio que a rota não atravessa. Controle: com a forma
/// da rota presa ao passo do mundo (escada de hora em hora, diagonal no fino), a pose trocava de rota no meio da ida.</summary>
public class StepSwitch660Tests(Xunit.Abstractions.ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private const int Fine = 2000;

    private static int Steps(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    private static CellCoord Pose(WorldState world, Npc npc) => world.AliveNpcIndex.PoseOf(npc) ?? npc.CurrentLocation;

    private static List<Npc> Midway(WorldState world, long marginMs) => world.AliveNpcIndex.Alive.Where(n =>
        n.CurrentAction == ActionType.Travel && n.TravelLegTo is { } to && to != n.CurrentLocation
        && n.ActionStartedAtMs < world.CurrentDate.TotalMilliseconds
        && n.TravelLegEndMs > world.CurrentDate.TotalMilliseconds + marginMs).ToList();

    /// <summary>De hora em hora para o passo fino, no mesmo caminho: cada célula seguinte é vizinha, a rota é a que ele vinha fazendo.</summary>
    [Fact]
    public void Someone_halfway_on_an_hourly_trip_goes_on_from_where_he_is_when_the_world_enters_fine_time()
    {
        var (world, clock) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights);
        int seen = 0, diagonal = 0;
        for (int hour = 0; hour < 24 * 6 && (seen < 5 || diagonal == 0); hour++)
        {
            clock.Run(world, 1);
            var midway = Midway(world, 10 * Fine);
            if (seen == 0) Assert.All(midway, n => Assert.True(TravelPose.HourlyLeg(n), "a perna de hora em hora se reconhece pelo que ficou gravado"));
            midway.RemoveAll(n => !TravelPose.HourlyLeg(n)); // as que já saíram no passo fino são do outro teste
            if (midway.Count == 0) continue;
            var before = midway.ToDictionary(n => n, n => (Cell: Pose(world, n), Leg: (n.CurrentLocation, n.TravelLegTo, n.TravelLegEndMs)));
            foreach (var npc in midway)
            {
                var stairs = StreetRoutes.PathOf(world, npc.CurrentLocation, npc.TravelLegTo!.Value, stairs: true);
                if (stairs.Count != StreetRoutes.PathOf(world, npc.CurrentLocation, npc.TravelLegTo!.Value).Count) diagonal++;
                Assert.Contains(before[npc].Cell, stairs);
            }
            clock.Run(world, 1, Fine);
            Assert.True(world.FineTime);
            foreach (var npc in midway.Where(n => before[n].Leg == (n.CurrentLocation, n.TravelLegTo, n.TravelLegEndMs) && n.CurrentAction == ActionType.Travel))
            {
                Assert.True(Steps(before[npc].Cell, Pose(world, npc)) <= 1, $"{npc.Id.Value}: {before[npc].Cell} → {Pose(world, npc)} em {Fine} ms");
                Assert.Contains(Pose(world, npc), StreetRoutes.PathOf(world, npc.CurrentLocation, npc.TravelLegTo!.Value, stairs: true));
                seen++;
            }
            clock.Run(world, (int)((Hour - world.CurrentDate.MillisecondOfHour) / Fine), Fine);
        }
        output.WriteLine($"no meio do caminho: {seen}, rotas com trecho em diagonal: {diagonal}");
        Assert.True(seen >= 5 && diagonal > 0, $"poucos no meio do caminho: {seen}, {diagonal}");
    }

    /// <summary>A mesma pessoa, no mesmo instante, está na mesma célula nos dois passos, em cada minuto da ida: não há salto em instante
    /// nenhum da troca. E a rota de um passo e a do outro são diferentes de verdade (senão o teste não diria nada).</summary>
    [Fact]
    public void At_every_minute_of_a_trip_the_step_of_the_world_does_not_change_the_cell()
    {
        var (world, clock) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights);
        int legs = 0, apart = 0;
        for (int hour = 0; hour < 24 * 6 && (legs < 5 || apart == 0); hour++)
        {
            clock.Run(world, 1);
            foreach (var npc in Midway(world, 0))
            {
                long start = npc.ActionStartedAtMs, end = npc.TravelLegEndMs;
                var stairs = StreetRoutes.PathOf(world, npc.CurrentLocation, npc.TravelLegTo!.Value, stairs: true);
                var straight = StreetRoutes.PathOf(world, npc.CurrentLocation, npc.TravelLegTo!.Value);
                for (long t = start; t <= end; t += WorldMillis.PerMinute)
                {
                    world.TickDeltaMs = (int)Hour;
                    Assert.False(world.FineTime);
                    var hourly = TravelPose.CellAt(world, npc, t);
                    world.TickDeltaMs = Fine;
                    Assert.True(world.FineTime);
                    Assert.Equal(hourly, TravelPose.CellAt(world, npc, t));
                    if (stairs[(int)((stairs.Count - 1) * (t - start) / (end - start))] != straight[(int)((straight.Count - 1) * (t - start) / (end - start))]) apart++;
                }
                world.TickDeltaMs = (int)Hour;
                legs++;
            }
        }
        output.WriteLine($"idas: {legs}, minutos em que as duas rotas divergem: {apart}");
        Assert.True(legs >= 5 && apart > 0, $"idas {legs}, divergentes {apart}");
    }

    /// <summary>Do passo fino para hora em hora: na hora seguinte ele está mais adiante na mesma rota, na célula do tempo passado, e o
    /// mundo reaberto o põe na mesma célula.</summary>
    [Fact]
    public void Someone_halfway_on_a_fine_trip_is_further_along_the_same_route_when_the_world_goes_back_to_the_hour()
    {
        var (world, clock) = ScenarioRunner.Create(3, costWeights: ScenarioRunner.RegionalCostWeights);
        clock.Run(world, 5);
        int seen = 0;
        List<Npc> walking = [];
        for (int hour = 0; hour < 48 && (seen < 5 || walking.Count == 0); hour++)
        {
            clock.Run(world, (int)(Hour / 60000) - 1, 60000); // até um minuto antes da hora cheia
            var midway = Midway(world, Hour + Hour / 10).Where(n => !TravelPose.HourlyLeg(n)).ToList();
            var before = midway.ToDictionary(n => n, n => (Cell: Pose(world, n), Leg: (n.CurrentLocation, n.TravelLegTo, n.TravelLegEndMs)));
            clock.Run(world, 1); // a hora cheia: um minuto depois
            Assert.False(world.FineTime);
            foreach (var npc in midway.Where(n => before[n].Leg == (n.CurrentLocation, n.TravelLegTo, n.TravelLegEndMs) && n.CurrentAction == ActionType.Travel))
            {
                Assert.True(Steps(before[npc].Cell, Pose(world, npc)) <= 1, $"{npc.Id.Value}: {before[npc].Cell} → {Pose(world, npc)} em 1 min");
                seen++;
            }
            clock.Run(world, 1); // uma hora inteira adiante
            long now = world.CurrentDate.TotalMilliseconds;
            walking = midway.Where(n => before[n].Leg == (n.CurrentLocation, n.TravelLegTo, n.TravelLegEndMs)
                && n.CurrentAction == ActionType.Travel && n.TravelLegEndMs > now).ToList();
            foreach (var npc in walking) Assert.Equal(TravelPose.CellAt(world, npc, now), Pose(world, npc));
        }
        var reopened = AliveNpcIndex.RebuildFrom(world).HourlyLegs; // só no fim: o índice novo fica com os avisos das pessoas
        Assert.NotEmpty(walking);
        Assert.All(walking, n => Assert.Contains(n, reopened));
        Assert.True(seen >= 5, $"poucos no meio do caminho: {seen}");
    }
}
