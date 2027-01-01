using LivingWorld.Domain.Population;
using LivingWorld.Domain.Railways;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Railways;

/// <summary>#1505: quem passeia de trem hoje. Uma vez por dia, um sorteio por morador; a conta cara só para quem ele escolhe. O resto são eventos: sem passageiro, nada roda.</summary>
[LivingCapability("RAILWAYS", Events = [], Consumers = ["family.ties", "economy.shops", "cognition.memory", "player.offers"])]
public sealed class RailSystem : ISimulationSystem
{
    public const string SystemName = "railways";
    internal const string Plan = "plan", Step = "step";
    private const int AdultYears = 18, FirstHour = 9, Hours = 2;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.RailRules is not { TripsPerYear: > 0 } rules) return;
        int hpd = world.Calendar.HoursPerDay;
        long today = ctx.CurrentTick - ctx.CurrentTick % hpd;
        double daily = rules.TripsPerYear * hpd / world.Calendar.HoursPerYear;
        var rng = ctx.OneShot($"railways-day-{ctx.CurrentTick / hpd}");
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            double luck = rng.NextDouble();
            if (luck >= daily * 2 || luck >= daily * npc.Personality.Openness / 50.0 || npc.ControllerId is not null || npc.AgeYears(world.CurrentDate) < AdultYears) continue;
            int hour = FirstHour + (int)(rng.NextDouble() * Hours);
            ctx.ScheduleEvent(today + (hour * hpd / 24 <= ctx.CurrentTick % hpd ? hpd : 0) + hour * hpd / 24, SystemName, $"{Plan}|{npc.Id.Value}");
        }
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.RailRules is not { } rules || evt.Payload?.Split('|') is not { Length: >= 2 } p || world.FindNpc(new NpcId(long.Parse(p[1]))) is not { } npc) return;
        if (p[0] == Plan) RailTrips.Plan(world, ctx, rules, npc);
        else if (p.Length == 3 && world.Railways!.Of(npc.Id.Value) is { } seat && seat.DueMs == long.Parse(p[2])) RailTrips.Step(world, ctx, rules, npc, seat);
    }
}
