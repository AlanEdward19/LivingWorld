using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Transit;

/// <summary>#1367: o relógio do transporte. Uma vez por hora marca as saídas da hora; o resto são eventos de cada viagem e de cada passageiro. Sem o bloco <c>Transit</c>, sai na primeira linha.</summary>
[LivingCapability("TRANSIT", Events = [], Consumers = ["economy.jobs", "economy.fares", "behavior.pastimes", "traffic.cars", "player.offers"])]
public sealed class TransitSystem : ISimulationSystem
{
    public const string SystemName = "transit";
    internal const string Seat = "seat", Foot = "foot";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.TransitRules is not { } rules) return;
        foreach (var seat in world.Transit!.Seats) // quem foi pego, morreu ou voltou de outro jeito já não espera ônibus
        {
            if (seat.Own || world.FindNpc(new NpcId(seat.Who)) is { IsAlive: true } npc && Careers.CareerWork.IsAway(world, npc)) continue;
            TransitRides.Drop(world, seat.Who);
        }
        long hour = ctx.CurrentTick * WorldMillis.PerHour;
        foreach (var line in rules.Lines)
            foreach (var city in Served(world, line))
            {
                TransitRoutes.Of(world, line, city, hour / TransitBuses.DayMs(world)); // o poste está na rua desde o primeiro dia, com ou sem motorista
                foreach (long at in TransitBuses.Departures(world, line, hour))
                    if (at >= hour + WorldMillis.PerHour) break;
                    else ctx.ScheduleEventAtMs(at, SystemName, $"{TransitBuses.Start}|{line.Id}|{city.Id.Value:N}|{at}|0");
            }
    }

    /// <summary>As cidades com garagem desta linha, em ordem.</summary>
    private static List<Domain.Cities.City> Served(WorldState world, Domain.Transit.TransitLine line)
    {
        var served = new List<Domain.Cities.City>();
        foreach (var city in world.ActiveCities()) if (TransitBuses.GarageOf(world, line, city.Id) is not null) served.Add(city);
        if (served.Count > 1) served.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return served;
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.Transit is null || evt.Payload is not { } payload) return;
        var text = payload.AsSpan(); // cada viagem tem dezenas de momentos: lidos sem criar os pedaços
        Span<Range> p = stackalloc Range[6];
        if (text.Split(p, '|') is var parts && parts < 3 || KindOf(text[p[0]]) is not { } kind) return;
        if (kind is Seat or Foot)
        {
            if (world.FindNpc(new NpcId(long.Parse(text[p[1]]))) is { } npc && world.Transit.Of(npc.Id.Value) is { } seat) TransitRides.Step(world, ctx, npc, seat, kind, long.Parse(text[p[2]]));
            return;
        }

        if (parts < 5 || TransitBuses.LineOf(world, text[p[1]]) is not { } line || world.FindCity(new CityId(Guid.ParseExact(text[p[2]], "N"))) is not { } city) return;
        long now = evt.TargetMs, due = long.Parse(text[p[3]]); // num passo grande, cada evento na hora dele
        int at = int.Parse(text[p[4]]);
        if (kind == TransitBuses.Start) TransitBuses.Leave(world, ctx, line, city, due, at, now);
        else if (parts == 6 && world.Transit.RunOf(line.Id, city.Id.Value) is { } run && run.OutMs == due) TransitBuses.Beat(world, ctx, line, city, run, kind, at, text[p[5]] is "1", now);
    }

    private static string? KindOf(ReadOnlySpan<char> head) => head switch
    {
        Seat => Seat,
        Foot => Foot,
        TransitBuses.Start => TransitBuses.Start,
        TransitBuses.Off => TransitBuses.Off,
        TransitBuses.On => TransitBuses.On,
        TransitBuses.Town => TransitBuses.Town,
        TransitBuses.Back => TransitBuses.Back,
        TransitBuses.End => TransitBuses.End,
        _ => null,
    };
}
