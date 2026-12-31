using System.Globalization;
using LivingWorld.Domain.Multiverse;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>O que não passou numa chegada. <paramref name="Kind"/>: profession, skill, resource ou power; <paramref name="Quantity"/>: quanto, só do recurso.</summary>
public sealed record LeftBehind(string Kind, int Id, string? Name = null, long Quantity = 0)
{
    /// <summary>Em frase, para quem viajou; nulo = passou tudo.</summary>
    public static string? Tell(IReadOnlyList<LeftBehind> lost)
    {
        if (lost.Count == 0) return null;
        var parts = new List<string>();
        foreach (var trade in lost.Where(l => l.Kind == Profession)) parts.Add(trade.Name is { } name ? $"o ofício ({name})" : "o ofício");
        var skills = lost.Where(l => l.Kind == Skill).ToList();
        if (skills.Count > 0)
            parts.Add((skills.Count == 1 ? "uma habilidade" : $"{skills.Count} habilidades") + (skills.All(s => s.Name is not null) ? $" ({string.Join(", ", skills.Select(s => s.Name))})" : ""));
        foreach (var thing in lost.Where(l => l.Kind == Resource)) parts.Add(thing.Name is { } name ? $"{thing.Quantity} de {name}" : $"a carga ({thing.Quantity})");
        var powers = lost.Where(l => l.Kind == Power).ToList();
        if (powers.Count > 0) parts.Add($"{(powers.Count == 1 ? "o poder" : "os poderes")} ({string.Join(", ", powers.Select(p => p.Name))})");
        return $"Não existe aqui e ficou para trás: {string.Join("; ", parts)}.";
    }

    public const string Profession = "profession", Skill = "skill", Resource = "resource", Power = "power";
}

/// <summary>O que a pessoa sabe e o universo onde ela está não conhece: <paramref name="Kept"/> espera até ela chegar onde aquilo exista, e
/// <paramref name="Lent"/> é o que lhe serve de parecido enquanto isso.</summary>
public sealed record ForeignKnowledge(IReadOnlyList<KeptSkill> Kept, IReadOnlyList<LentSkill> Lent);

public sealed record KeptSkill(string Key, double Value);

/// <summary>A habilidade <paramref name="Id"/> valia <paramref name="Own"/>, e passou a <paramref name="From"/> por emprestar de outra parecida: só o
/// que ela crescer daí em diante é aprendizado desta. Senão, ir e voltar ensinaria sozinho.</summary>
public sealed record LentSkill(int Id, double Own, double From);

/// <summary>De um catálogo para outro, pela chave (#756). Só existe quando os dois mundos declaram <c>Multiverse.Words</c>.</summary>
internal sealed class WordTranslation(CatalogWords from, CatalogWords to)
{
    internal static WordTranslation? Between(TravelerCapsule capsule, CatalogWords? here) => capsule.Words is { } from && here is not null ? new(from, here) : null;

    internal int? Profession(int id) => Map(from.Professions, to.Professions, id);
    internal int? Resource(int id) => Map(from.Resources, to.Resources, id);

    private static int? Map(IReadOnlyList<CatalogWord> there, IReadOnlyList<CatalogWord> here, int id) =>
        there.FirstOrDefault(w => w.Id == id)?.Key is { } key ? (Direct(here, key) ?? Near(here, key))?.Id : null;

    private static CatalogWord? Direct(IReadOnlyList<CatalogWord> words, string key) => words.FirstOrDefault(w => w.Key == key);
    private static CatalogWord? Near(IReadOnlyList<CatalogWord> words, string key) => words.FirstOrDefault(w => w.Nearest?.Contains(key) == true);

    internal string? NameOfProfession(int id) => Name(from.Professions, id);
    internal string? NameOfResource(int id) => Name(from.Resources, id);

    private static string? Name(IReadOnlyList<CatalogWord> words, int id) => words.FirstOrDefault(w => w.Id == id) is { } word ? word.Name ?? word.Key : null;

    /// <summary>O que ela sabe, dito nas habilidades daqui. O que existe aqui passa inteiro; o que não existe espera e, se houver um parecido
    /// declarado, empresta a ele o que vale. <paramref name="own"/>: o que o corpo que ela deixou aqui já sabia.</summary>
    internal (SortedDictionary<int, double> Skills, ForeignKnowledge? Waiting) Skills(
        IEnumerable<KeyValuePair<int, double>> skills, ForeignKnowledge? waiting, IEnumerable<KeyValuePair<int, double>> own, List<LeftBehind>? lost)
    {
        var known = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var kept in waiting?.Kept ?? []) known[kept.Key] = kept.Value;
        foreach (var (id, value) in skills.OrderBy(s => s.Key))
        {
            var lent = waiting?.Lent.FirstOrDefault(l => l.Id == id);
            double learned = lent is null ? value : lent.Own + Math.Max(0, value - lent.From);
            if (learned <= 0) continue;
            if (from.Skills.FirstOrDefault(w => w.Id == id) is { } word) known[word.Key] = Math.Max(learned, known.GetValueOrDefault(word.Key));
            else lost?.Add(new LeftBehind(LeftBehind.Skill, id));
        }

        var here = new SortedDictionary<int, double>(own.ToDictionary());
        var away = new List<KeptSkill>();
        foreach (var (key, value) in known)
            if (Direct(to.Skills, key) is { } same) here[same.Id] = value;
            else away.Add(new KeptSkill(key, value));
        var borrowed = new SortedDictionary<int, LentSkill>();
        foreach (var (key, value) in away)
            if (Near(to.Skills, key) is { } alike)
            {
                double had = here.GetValueOrDefault(alike.Id);
                if (value <= had) continue;
                borrowed[alike.Id] = new LentSkill(alike.Id, borrowed.GetValueOrDefault(alike.Id)?.Own ?? had, value);
                here[alike.Id] = value;
            }
            else lost?.Add(new LeftBehind(LeftBehind.Skill, from.Skills.FirstOrDefault(w => w.Key == key)?.Id ?? -1, from.Skills.FirstOrDefault(w => w.Key == key)?.Name ?? key));
        return (here, away.Count == 0 ? null : new ForeignKnowledge(away, [.. borrowed.Values]));
    }

    /// <summary>O que ficou para trás, como o fato da chegada o guarda.</summary>
    internal static string Log(IEnumerable<LeftBehind> lost) =>
        string.Join(',', lost.Select(l => string.Create(CultureInfo.InvariantCulture, $"{l.Kind}:{l.Id}:{l.Quantity}")));
}
