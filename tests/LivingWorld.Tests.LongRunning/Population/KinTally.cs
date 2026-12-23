using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>#173: pares de irmãos que passaram a infância juntos ou separados e o tamanho de cada cidade-filha no dia em que nasceu.</summary>
public sealed record KinTally(int SiblingPairs, int SiblingPairsApart, int[] FoundedSizes);

internal sealed class FoundedCitySink(WorldState world) : IWorldEventSink
{
    public List<int> Sizes { get; } = [];

    public void Record(WorldEvent evt)
    {
        if (evt.Kind != WorldEventKind.SettlementFounded) return;
        var city = new CityId(Guid.Parse(evt.Payload!.Split('|')[0]));
        Sizes.Add(world.AliveNpcIndex.Alive.Count(n => n.City == city));
    }
}
