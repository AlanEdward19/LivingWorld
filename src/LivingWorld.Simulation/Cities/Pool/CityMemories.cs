using System.Globalization;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Simulation.Cities.Pool;

/// <summary>O que uma cidade viveu, tirado do registro histórico (<see cref="WorldState.Facts"/>), e a lembrança disso em quem morava lá e tinha
/// idade (#212). Lido quando alguém sai do agregado; não há sorteio: quem viveu, lembra.</summary>
internal static class CityMemories
{
    private sealed record Lived(CityId? City, PoolMemoryEvent Rule, long Year, int Count, long Tick);

    /// <summary>Dá a cada um de <paramref name="people"/> as lembranças do que a cidade dele viveu desde que ele tinha idade. Quem nasceu antes
    /// da cidade morava na cidade-mãe até a fundação.</summary>
    public static void Give(WorldState world, PoolMemoryRules rules, City city, IReadOnlyList<Npc> people)
    {
        var parent = city.FoundedFromCityId is { } from ? world.FindCity(from) : null;
        var lived = Events(world, rules, city.Id, parent?.Id);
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

    /// <summary>Os anos marcantes das duas cidades, do mais antigo ao mais novo.</summary>
    private static List<Lived> Events(WorldState world, PoolMemoryRules rules, CityId city, CityId? parent)
    {
        var watched = new Dictionary<WorldEventKind, List<PoolMemoryEvent>>();
        foreach (var rule in rules.Events)
        {
            var kind = Enum.Parse<WorldEventKind>(rule.Kind);
            if (!watched.TryGetValue(kind, out var list)) watched[kind] = list = [];
            list.Add(rule);
        }
        var years = new Dictionary<(CityId? City, WorldEventKind Kind, long Year), (int Count, long Tick)>();
        var dead = new HashSet<(WorldEventKind Kind, NpcId Who)>();
        foreach (var fact in world.Facts)
        {
            if (!watched.ContainsKey(fact.Kind)) continue;
            CityId? where = FromTheSky(fact.Kind) ? null : fact.Location; // o que vem do céu é de todas as cidades
            if (where is { } place ? place != city && place != parent : !FromTheSky(fact.Kind)) continue; // o resto só conta com lugar
            // morte conta gente, uma vez: o surto registra a dele e a da pessoa, e o bicho morto de fome entra no registro com o número dele
            if (DemographyDeath.IsNpcDeath(fact.Kind) && (Died(world, fact) is not { } who || !dead.Add((fact.Kind, who)))) continue;
            var key = (where, fact.Kind, fact.Tick / world.Calendar.HoursPerYear);
            var seen = years.GetValueOrDefault(key);
            years[key] = (seen.Count + 1, Math.Max(seen.Tick, fact.Tick));
        }
        return years.SelectMany(y => watched[y.Key.Kind].Where(r => y.Value.Count >= r.MinPerYear)
                .Select(r => new Lived(y.Key.City, r, y.Key.Year, y.Value.Count, y.Value.Tick)))
            .OrderBy(e => e.Tick).ThenBy(e => e.Rule.Kind, StringComparer.Ordinal).ThenBy(e => e.Rule.Text, StringComparer.Ordinal).ThenBy(e => e.City?.Value).ToList();
    }

    private static bool FromTheSky(WorldEventKind kind) => kind is WorldEventKind.SkySign or WorldEventKind.AsteroidImpact
        or WorldEventKind.GridFailure or WorldEventKind.WorldEnded;

    /// <summary>A pessoa que morreu neste fato; nulo se quem morreu não foi ela (um bicho de mesmo número). De quem já foi para o arquivo frio, que
    /// não vai no snapshot, vale o que o fato guarda: ela já não vivia quando ele foi escrito.</summary>
    private static NpcId? Died(WorldState world, Fact fact)
    {
        if (fact.Participants.Count == 0) return null;
        var who = fact.Participants[0];
        bool hers = world.FindNpc(who) is { } npc ? npc.DeathDate?.TotalHours == fact.Tick : !SignificanceCalculator.WrittenWhileAlive(fact);
        return hers ? who : null;
    }
}
