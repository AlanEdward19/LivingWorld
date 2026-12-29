using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>#185: quanto o dia de um adulto difere do dia de outro do mesmo ofício (a medida de variedade da AD-142): distância L1 média entre os
/// perfis hora do dia × ação, por par. 0 = todos iguais, 2 = nada em comum. Só observa.</summary>
internal sealed class DayVarietyTally(WorldState world)
{
    private static readonly int Actions = Enum.GetValues<LivingWorld.Domain.Behavior.ActionType>().Length;
    private readonly SortedDictionary<long, (int Profession, int[] Hours)> _people = [];

    public void SampleHour()
    {
        int hours = world.Calendar.HoursPerDay, hour = (int)(world.CurrentDate.TotalHours % hours);
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Profession == ProfessionType.None || npc.CurrentAction is not { } action || npc.AgeYears(world.CurrentDate) < 16) continue;
            if (!_people.TryGetValue(npc.Id.Value, out var person)) _people[npc.Id.Value] = person = (npc.Profession.Id, new int[hours * Actions]);
            person.Hours[hour * Actions + (int)action]++;
        }
    }

    public double Mean()
    {
        double sum = 0;
        long pairs = 0;
        foreach (var trade in _people.Values.GroupBy(p => p.Profession).OrderBy(g => g.Key))
        {
            var days = trade.Select(p => { double total = Math.Max(1, p.Hours.Sum()); return Array.ConvertAll(p.Hours, h => h / total); }).ToList();
            for (int i = 0; i < days.Count; i++)
                for (int j = i + 1; j < days.Count; j++, pairs++)
                    for (int k = 0; k < days[i].Length; k++) sum += Math.Abs(days[i][k] - days[j][k]);
        }

        return pairs == 0 ? 0 : sum / pairs;
    }
}
