using System.Globalization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Pool;

/// <summary>A lembrança do que a cidade viveu (<see cref="CityYears"/>) em quem morava lá e tinha idade (#212). Dada quando alguém sai do agregado;
/// não há sorteio: quem viveu, lembra.</summary>
internal static class CityMemories
{
    /// <summary>Dá a cada um de <paramref name="people"/> as lembranças do que a cidade dele viveu desde que ele tinha idade. Quem nasceu antes
    /// da cidade morava na cidade-mãe até a fundação.</summary>
    public static void Give(WorldState world, PoolMemoryRules rules, City city, IReadOnlyList<Npc> people)
    {
        var parent = city.FoundedFromCityId is { } from ? world.FindCity(from) : null;
        var lived = CityYears.Remarkable(world, rules, city.Id, parent?.Id);
        if (lived.Count == 0) return;
        var asked = people.Select(n => n.Id).ToHashSet();
        var known = world.CanonicalMemories.Concat(world.VolatileMemories).Where(m => asked.Contains(m.OwnerId)).Select(m => (m.OwnerId, m.OriginTick, m.Importance)).ToHashSet();
        foreach (var npc in people)
        {
            long remembersFrom = npc.BirthDate.TotalHours + rules.MinAgeYears * (long)world.Calendar.HoursPerYear;
            var mine = lived.Where(e => e.Tick >= remembersFrom && (e.City is null || (e.City == city.Id ? e.Tick >= city.FoundedAtTick : e.Tick < city.FoundedAtTick))).ToList();
            foreach (var e in mine.Skip(Math.Max(0, mine.Count - rules.MaxPerPerson)))
            {
                var place = e.City == city.Id || (e.City is null && e.Tick >= city.FoundedAtTick) || parent is null ? city : parent;
                if (known.Contains((npc.Id, e.Tick, e.Rule.Importance))) continue; // voltou do agregado: já guarda esta
                string text = e.Rule.Text.Replace("{ano}", e.Year.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                    .Replace("{cidade}", place.Name, StringComparison.Ordinal).Replace("{n}", e.Count.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
                world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, $"{npc.Name} {text}", e.Rule.Importance, e.Tick, [], place.Location,
                    LlmRules.Default.CanonicalMemoryImportanceThreshold);
                if (e.Rule.Feeling is { } feeling && Enum.Parse<LifeEventKind>(feeling) is var kind)
                    PsycheMechanic.Remember(world, npc, kind, 0, e.Tick, world.NeedsRules.Psyche.ImpactOf(kind).Salience);
            }
        }
    }
}
