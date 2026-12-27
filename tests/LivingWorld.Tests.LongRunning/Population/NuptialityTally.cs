using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Tests.LongRunning.Population;

/// <summary>Natalidade, idade da mulher no primeiro casamento e celibato definitivo de uma corrida (#192), depois do aquecimento de
/// <see cref="WarmupYears"/> anos. Só conta casamento e celibato de quem nasceu no mundo (o fundador já chega casado).</summary>
public sealed class NuptialityTally
{
    public const int WarmupYears = 10, CelibacyAge = 50;

    public long Births { get; set; }
    public long PersonYears { get; set; }
    public List<double> WomenFirstMarriageAges { get; set; } = [];
    public int AtCelibacyAge { get; set; }
    public int NeverMarried { get; set; }
    public int ServedBefore25 { get; set; }
}

internal sealed class NuptialitySink(WorldState world, NuptialityTally tally) : IWorldEventSink
{
    private readonly HashSet<long> _counted = [];
    private bool _measuring;

    public void Record(WorldEvent evt)
    {
        if (!_measuring) return;
        switch (evt.Kind)
        {
            case WorldEventKind.Birth when evt.SourceSystem == YearEventTally.BirthSource:
                tally.Births++;
                return;
            case WorldEventKind.ServiceBegan:
                tally.ServedBefore25++;
                return;
            case WorldEventKind.Marriage:
                foreach (string id in evt.Payload!.Split('|'))
                    if (world.FindNpc(new NpcId(long.Parse(id))) is { Sex: Sex.Female, Union.Unions: 1 } wife && wife.BirthDate.TotalHours >= 0)
                        tally.WomenFirstMarriageAges.Add((evt.Tick - wife.BirthDate.TotalHours) / (double)world.Calendar.HoursPerYear);
                return;
        }
    }

    public void EndOfYear(int year)
    {
        if (year > NuptialityTally.WarmupYears) tally.PersonYears += world.AliveNpcIndex.Alive.Count();
        _measuring = year >= NuptialityTally.WarmupYears;
        if (!_measuring) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.AgeYears(world.CurrentDate) != NuptialityTally.CelibacyAge || npc.BirthDate.TotalHours < 0 || !_counted.Add(npc.Id.Value)) continue;
            tally.AtCelibacyAge++;
            if (npc.Spouse is null && (npc.Union?.Unions ?? 0) == 0) tally.NeverMarried++;
        }
    }
}
