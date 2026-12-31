using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;
using LivingWorld.Simulation.History.Towns;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Simulation.Cities.Pool;

/// <summary>Os anos marcantes de uma cidade, tirados do registro histórico (<see cref="WorldState.Facts"/>, #212). Só lê: quem lembra o quê é com
/// <see cref="CityMemories"/>.</summary>
internal static class CityYears
{
    /// <summary>Um ano marcante. <see cref="City"/> nulo = de todas (veio do céu).</summary>
    internal sealed record Lived(CityId? City, PoolMemoryEvent Rule, long Year, int Count, long Tick);

    /// <summary>Os anos marcantes das duas cidades, do mais antigo ao mais novo.</summary>
    public static List<Lived> Remarkable(WorldState world, PoolMemoryRules rules, CityId city, CityId? parent)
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
            if (!watched.ContainsKey(fact.Kind) || !world.HistoryIndex.Reads(fact.Id)) continue;
            CityId? where = FromTheSky(fact.Kind) ? null : fact.Location; // o que vem do céu é de todas as cidades
            if (where is { } place ? place != city && place != parent : !FromTheSky(fact.Kind)) continue; // o resto só conta com lugar
            // morte conta gente, uma vez: o surto registra a dele e a da pessoa, e o bicho morto de fome entra no registro com o número dele
            if (DemographyDeath.IsNpcDeath(fact.Kind) && (Died(world, fact) is not { } who || !dead.Add((fact.Kind, who)))) continue;
            // o fato que resume o ano (#827) vale pelos casos dele; quem chegou não é quem partiu, embora o evento seja um só
            string? series = TownHistory.SeriesOf(fact);
            if (series == SocietyMilestones.Arrival) continue;
            int cases = series is null ? 1 : TownHistory.CasesOf(fact);
            var key = (where, fact.Kind, fact.Tick / world.Calendar.HoursPerYear);
            var seen = years.GetValueOrDefault(key);
            years[key] = (seen.Count + cases, Math.Max(seen.Tick, fact.Tick));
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
