using LivingWorld.Domain.Naming;
using LivingWorld.Domain.Population;

namespace LivingWorld.Api.Visual.Observable;

/// <summary>#732: o que o cenário de um mundo escreve diferente do período dele, e os nomes do período com isso por cima.</summary>
public static class DeclaredNames
{
    /// <summary>Só o que difere; nulo quando o cenário diz o mesmo que o período (o mundo salvo fica como era).</summary>
    public static WorldNames? Of(PresentationNames own, PresentationNames period)
    {
        // o par inteiro quando uma das formas muda: o nome novo nunca fica com o feminino do nome antigo
        var trades = own.Professions.Where(p => p.Value != period.Profession(p.Key) || own.Profession(p.Key, Sex.Female) != period.Profession(p.Key, Sex.Female))
            .ToDictionary(p => p.Key, p => p.Value);
        var names = new WorldNames(
            trades.Count > 0 ? trades : null,
            trades.Count > 0 ? trades.ToDictionary(p => p.Key, p => own.Profession(p.Key, Sex.Female)!) : null,
            Different(own.Skills, period.Skills), Different(own.LocationTypes, period.LocationTypes),
            Different(own.BuildingTypes, period.BuildingTypes), Different(own.Resources, period.Resources), Different(own.Cultures, period.Cultures));
        return names.IsEmpty ? null : names;
    }

    public static PresentationNames Over(PresentationNames period, WorldNames own) => new(
        Both(period.Professions, own.Professions), Both(period.BuildingTypes, own.BuildingTypes), Both(period.LocationTypes, own.LocationTypes),
        Both(period.Resources, own.Resources), Both(period.Skills, own.Skills), Both(period.ProfessionsFemale, own.ProfessionsFemale),
        Both(period.Cultures, own.Cultures));

    private static Dictionary<int, string>? Different(IReadOnlyDictionary<int, string>? own, IReadOnlyDictionary<int, string>? period)
    {
        var different = own?.Where(p => p.Value != period?.GetValueOrDefault(p.Key)).ToDictionary(p => p.Key, p => p.Value);
        return different is { Count: > 0 } ? different : null;
    }

    private static IReadOnlyDictionary<int, string> Both(IReadOnlyDictionary<int, string>? period, IReadOnlyDictionary<int, string>? own)
    {
        if (own is null) return period ?? new Dictionary<int, string>();
        var both = new Dictionary<int, string>(period ?? new Dictionary<int, string>());
        foreach (var (id, name) in own) both[id] = name;
        return both;
    }
}
