using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.History.Towns;

/// <summary>Na virada do ano, o que cada cidade sofreu em série vira um fato só (issue #827): "a fome do ano 12", com a contagem.</summary>
[LivingCapability("TOWN_HISTORY", Events = [], Consumers = ["timeline.knowledge"])]
public sealed class TownHistorySystem : ISimulationSystem
{
    public const string SystemName = "town-history";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
        TownHistory.CloseYear(world, ctx);
        Trajectory.CityYearbook.Write(world); // #1195: como cada cidade está nesta virada
    }
}
