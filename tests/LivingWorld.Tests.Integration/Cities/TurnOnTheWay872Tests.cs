using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#872: no passo fino (Δ 2 s) quem larga a ida no meio (outro destino, o chamado do turno, o sono) segue da célula em que está. Antes a ida nova guardava a origem e a saída da antiga: a pessoa
/// aparecia até 36 m adiante no tick seguinte, já no caminho novo ou na chegada dele. A mudança é provocada em quem está mesmo no meio do caminho, sem depender de a semente trazer uma.</summary>
[Trait("Category", "Scenario")]
public class TurnOnTheWay872Tests
{
    private const int DeltaMs = 2000;
    private const double MaxMps = 3; // ninguém anda a isto (#660: o passo largo é 1,75 m/s)
    private const int PerSeed = 5;

    public enum Change { NearerWorkplace, FartherWorkplace, CalledToPost, Exhausted }

    /// <summary>As oito sementes da issue, das 5 h até depois das 9 h (a hora medida nela é das 8 h às 9 h) e até cinco pessoas por semente terem recebido a mudança no meio da ida. Além delas, vale para
    /// quem larga a ida por conta própria nesse tempo.</summary>
    [Theory]
    [InlineData(Change.NearerWorkplace)]
    [InlineData(Change.FartherWorkplace)]
    [InlineData(Change.CalledToPost)]
    [InlineData(Change.Exhausted)]
    public void Who_breaks_off_a_trip_goes_on_from_where_the_body_is(Change change)
    {
        int brokeOff = 0;
        var jumps = new List<string>();
        foreach (ulong seed in new ulong[] { 1, 2, 3, 5, 7, 11, 42, 4242 })
        {
            var (world, clock) = AtFive(seed);
            var last = new Dictionary<long, Seen>();
            var changed = new HashSet<long>();
            for (int t = 0; t < 24 * 3600 * 1000 / DeltaMs && (changed.Count < PerSeed || world.CurrentDate.Hour is >= 5 and < 9); t++)
            {
                var now = new HashSet<long>();
                if (changed.Count < PerSeed)
                    foreach (var npc in world.AliveNpcIndex.Alive.ToList())
                        if (changed.Count < PerSeed && !changed.Contains(npc.Id.Value) && last.ContainsKey(npc.Id.Value) && MidWay(world, npc) && Provoke(world, npc, change))
                        {
                            changed.Add(npc.Id.Value);
                            now.Add(npc.Id.Value);
                        }

                clock.Run(world, 1, DeltaMs);
                foreach (var npc in world.AliveNpcIndex.Alive)
                {
                    var seen = See(world, npc);
                    if (last.TryGetValue(npc.Id.Value, out var was) && BrokeOff(was, seen))
                    {
                        if (now.Contains(npc.Id.Value)) brokeOff++;
                        double meters = Meters(was.Pose, seen.Pose);
                        if (meters / (DeltaMs / 1000.0) > MaxMps)
                            jumps.Add($"semente {seed}, pessoa {npc.Id.Value} ({(now.Contains(npc.Id.Value) ? "provocada" : "por conta própria")}, {was.Purpose} -> {seen.Action}/{seen.Purpose}): {meters:F0} m");
                    }

                    last[npc.Id.Value] = seen;
                }
            }

            Assert.True(changed.Count == PerSeed, $"semente {seed}: só {changed.Count} pessoas no meio de uma ida em um dia");
        }

        Assert.True(brokeOff >= 8 * PerSeed / 2, $"só {brokeOff} das {8 * PerSeed} mudanças fizeram a pessoa largar a ida");
        Assert.True(jumps.Count == 0, $"{jumps.Count} saltos num tick; mudanças que pegaram: {brokeOff}: {string.Join("; ", jumps.Take(8))}");
    }

    /// <summary>De onde a pessoa virou é do mundo, não da memória do processo: salvo logo depois da virada e reaberto, ela segue pelas mesmas células e chega no mesmo instante.</summary>
    [Fact]
    public void Who_turned_on_the_way_goes_on_from_the_same_place_after_saving_and_reopening()
    {
        var (world, clock) = AtFive(7);
        Npc? walker = null;
        for (int t = 0; t < 24 * 3600 * 1000 / DeltaMs && walker is null; t++)
        {
            clock.Run(world, 1, DeltaMs);
            if (world.AliveNpcIndex.Alive.FirstOrDefault(n => MidWay(world, n) && n.TravelPurpose == ActionType.Work) is not { } npc) continue;
            var heading = npc.TravelLegTo;
            if (!Provoke(world, npc, Change.FartherWorkplace)) continue;
            clock.Run(world, 1, DeltaMs);
            if (npc.CurrentAction == ActionType.Travel && npc.TravelLegTo != heading) walker = npc;
        }

        Assert.True(walker is not null, "ninguém virou no caminho em um dia");
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        var way = Way(world, clock, walker!);
        Assert.True(way.Distinct().Count() > 3, "a pessoa não andou depois de virar");
        Assert.Equal(way, Way(reopened, clock, reopened.FindNpc(walker!.Id)!));
    }

    private static (WorldState World, WorldClock Clock) AtFive(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 5) clock.Run(world, 1);
        clock.Run(world, 1, DeltaMs);
        return (world, clock);
    }

    /// <summary>Já andou 6 células ou mais e ainda tem 20 s de caminho pela frente.</summary>
    private static bool MidWay(WorldState world, Npc npc) =>
        npc.CurrentAction == ActionType.Travel && npc.TravelLegTo is not null && npc.ControllerId is null
        && npc.TravelLegEndMs - world.CurrentDate.TotalMilliseconds > 10 * DeltaMs
        && Meters(npc.CurrentLocation, PlayerGround.PoseOf(world, npc)) >= 6 * WorldScale.CellMeters;

    /// <summary>Dá à pessoa um motivo para largar a ida e a acorda no próximo tick; falso se a mudança não cabe nela.</summary>
    private static bool Provoke(WorldState world, Npc npc, Change change)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        bool toWork = npc.TravelPurpose == ActionType.Work;
        switch (change)
        {
            case Change.NearerWorkplace or Change.FartherWorkplace:
                if (!toWork || npc.Employer is null) return false;
                var others = world.Workplaces.Where(w => w.Location != npc.TravelLegTo && w.Location != npc.CurrentLocation)
                    .OrderBy(w => Meters(npc.CurrentLocation, w.Location)).ThenBy(w => w.Id.Value).ToList();
                if (others.Count == 0) return false;
                npc.Hire((change == Change.NearerWorkplace ? others[0] : others[^1]).Id);
                break;
            case Change.CalledToPost:
                if (toWork || npc.Employer is not { } employer || world.FindWorkplace(employer) is not { } post || post.Location == npc.TravelLegTo) return false;
                BehaviorDecisionSystem.GoToWorkNow(world, new TickContext(world, world.Rng, world.Scheduler), npc);
                return true;
            default:
                if (npc.TravelPurpose == ActionType.Sleep) return false;
                npc.SetSleep(1, world.CurrentDate.TotalHours);
                break;
        }

        world.ReplaceNpcWakeAtMs(npc.Id.Value, now + DeltaMs);
        return true;
    }

    /// <summary>As células por onde a pessoa passa, tick a tick, até a hora da chegada gravada na perna.</summary>
    private static List<CellCoord> Way(WorldState world, WorldClock clock, Npc npc)
    {
        long end = npc.TravelLegEndMs;
        var cells = new List<CellCoord> { PlayerGround.PoseOf(world, npc) };
        while (world.CurrentDate.TotalMilliseconds < end)
        {
            clock.Run(world, 1, DeltaMs);
            cells.Add(PlayerGround.PoseOf(world, npc));
        }

        return cells;
    }

    private sealed record Seen(CellCoord Pose, ActionType? Action, ActionType? Purpose, CellCoord? To, CellCoord Place);

    private static Seen See(WorldState world, Npc npc) => new(PlayerGround.PoseOf(world, npc), npc.CurrentAction, npc.TravelPurpose, npc.TravelLegTo, npc.CurrentLocation);

    /// <summary>Estava em viagem e, sem ter chegado, já não vai para lá.</summary>
    private static bool BrokeOff(Seen was, Seen now) =>
        was.Action == ActionType.Travel && was.To is not null && now.Place != was.To && (now.Action != ActionType.Travel || now.To != was.To);

    private static double Meters(CellCoord a, CellCoord b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) * WorldScale.CellMeters;
}
