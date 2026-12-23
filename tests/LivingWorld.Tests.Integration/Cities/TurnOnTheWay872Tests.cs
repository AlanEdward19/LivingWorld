using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#872: no passo fino (Δ 2 s) quem muda de destino no meio da ida vira ali, da célula em que está. Antes a ida nova guardava a origem e a saída da antiga, e a pessoa aparecia até 36 m adiante, já no
/// caminho novo (ou na chegada dele).</summary>
[Trait("Category", "Scenario")]
public class TurnOnTheWay872Tests
{
    private const int DeltaMs = 2000;
    private const double MaxMps = 3; // ninguém anda a isto (#660: o passo largo é 1,75 m/s)

    /// <summary>As oito sementes da medida da issue, das 8 h às 9 h. O controle é a contagem de quem virou: sem ninguém virando, zero salto não prova nada.</summary>
    [Fact]
    public void Who_changes_destination_on_the_way_turns_there_in_eight_seeds()
    {
        int turns = 0;
        var jumps = new List<string>();
        foreach (ulong seed in new ulong[] { 1, 2, 3, 5, 7, 11, 42, 4242 })
        {
            var (world, clock) = AtEight(seed);
            var last = new Dictionary<long, Seen>();
            for (int t = 0; t < 3600 * 1000 / DeltaMs; t++)
            {
                clock.Run(world, 1, DeltaMs);
                foreach (var npc in world.AliveNpcIndex.Alive)
                {
                    var now = See(world, npc);
                    if (last.TryGetValue(npc.Id.Value, out var was) && Turned(was, now))
                    {
                        turns++;
                        double mps = Meters(was.Pose, now.Pose) / (DeltaMs / 1000.0);
                        if (mps > MaxMps) jumps.Add($"semente {seed}, pessoa {npc.Id.Value}: {mps * DeltaMs / 1000:F0} m num tick");
                    }

                    last[npc.Id.Value] = now;
                }
            }
        }

        Assert.True(turns >= 8, $"só {turns} mudanças de destino no caminho em oito sementes");
        Assert.True(jumps.Count == 0, $"{jumps.Count} saltos em {turns} mudanças de destino: {string.Join("; ", jumps.Take(8))}");
    }

    /// <summary>De onde a pessoa virou é do mundo, não da memória do processo: salvo logo depois da virada e reaberto, ela segue pelas mesmas células e chega no mesmo instante.</summary>
    [Fact]
    public void Who_turned_on_the_way_goes_on_from_the_same_place_after_saving_and_reopening()
    {
        var (world, clock) = AtEight(7);
        var last = new Dictionary<long, Seen>();
        Npc? walker = null;
        for (int t = 0; t < 4 * 3600 * 1000 / DeltaMs && walker is null; t++)
        {
            clock.Run(world, 1, DeltaMs);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var now = See(world, npc);
                if (last.TryGetValue(npc.Id.Value, out var was) && Turned(was, now) && npc.TravelLegEndMs - world.CurrentDate.TotalMilliseconds > 10 * DeltaMs) walker ??= npc;
                last[npc.Id.Value] = now;
            }
        }

        Assert.True(walker is not null, "ninguém virou no caminho em quatro horas");
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(Way(world, clock, walker!), Way(reopened, clock, reopened.FindNpc(walker!.Id)!));
    }

    private static (WorldState World, WorldClock Clock) AtEight(ulong seed)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 8) clock.Run(world, 1);
        return (world, clock);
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

    private sealed record Seen(CellCoord Pose, bool Travels, CellCoord? To, CellCoord Place);

    private static Seen See(WorldState world, Npc npc) => new(PlayerGround.PoseOf(world, npc), npc.CurrentAction == ActionType.Travel, npc.TravelLegTo, npc.CurrentLocation);

    /// <summary>Continuou em viagem, sem ter chegado, e o destino é outro.</summary>
    private static bool Turned(Seen was, Seen now) => was.Travels && now.Travels && was.Place == now.Place && was.To is not null && now.To is not null && was.To != now.To;

    private static double Meters(CellCoord a, CellCoord b) => Math.Sqrt(Math.Pow(a.X - b.X, 2) + Math.Pow(a.Y - b.Y, 2)) * WorldScale.CellMeters;
}
