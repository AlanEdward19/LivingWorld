using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Tests.Shared.Cities;

/// <summary>#606: o que a noite deixa em quem dorme: o nível de sono ao levantar da noite (3 h seguidas ou mais), as horas dormidas por dia, a hora da
/// primeira hora de turno e a saúde. De hora em hora, dos que têm <paramref name="minAge"/> anos ou mais.</summary>
public sealed class SleepWatch(WorldState world, WorldClock clock, int minAge = 16)
{
    private readonly Dictionary<long, long> _sleeping = [];
    private readonly Dictionary<long, long> _lastWorkDay = [];
    private double _wakeSum, _healthSum, _arrivalSum;
    private long _asleep, _present, _arrivals;

    public int Wakes { get; private set; }
    /// <summary>Quantos levantaram com menos de 50 de sono.</summary>
    public int Tired { get; private set; }
    public double SleepOnWaking => _wakeSum / Math.Max(1, Wakes);
    public double HoursPerDay => 24.0 * _asleep / Math.Max(1, _present);
    public double Health => _healthSum / Math.Max(1, _present);
    public double Arrival => _arrivalSum / Math.Max(1, _arrivals);
    public double WorkDays => _arrivals;

    public SleepWatch Watch(int days)
    {
        for (long end = world.CurrentDate.TotalHours + days * 24L; world.CurrentDate.TotalHours < end;)
        {
            clock.Run(world, 1);
            long now = world.CurrentDate.TotalHours;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.AgeYears(world.CurrentDate) < minAge) continue;
                long id = npc.Id.Value;
                _present++;
                _healthSum += npc.Health;
                if (npc.CurrentAction == ActionType.Sleep) { _asleep++; _sleeping.TryAdd(id, now); continue; }
                if (_sleeping.Remove(id, out long since) && now - since >= 3)
                {
                    int level = npc.SleepAt(now);
                    Wakes++;
                    _wakeSum += level;
                    if (level < 50) Tired++;
                }
                if (npc.CurrentAction == ActionType.Work && npc.Employer is not null && _lastWorkDay.GetValueOrDefault(id, -1) != now / 24)
                {
                    _lastWorkDay[id] = now / 24;
                    _arrivals++;
                    _arrivalSum += now % 24;
                }
            }
        }
        return this;
    }
}
