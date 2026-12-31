using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Behavior.Needs;

/// <summary>#147: a conferência do bloco na borda. O erro nomeia o campo.</summary>
public static class NeedCatalogValidation
{
    /// <summary>A ação que serve cada necessidade do corpo é do motor (comer mata a fome e a sede, dormir o sono, conversar o convívio).</summary>
    private static ActionType EngineAction(string bodyId) => bodyId switch
    {
        "sleep" => ActionType.Sleep,
        "social" => ActionType.Socialize,
        _ => ActionType.Eat,
    };

    public static Result<NeedCatalog> Validate(this NeedCatalog catalog)
    {
        if (Check(catalog) is { } error) return Result<NeedCatalog>.Fail(error);
        return Result<NeedCatalog>.Ok(catalog);
    }

    private static string? Check(NeedCatalog catalog)
    {
        if (catalog.MinAgeYears is < 0 or > 120) return "NeedCatalog.MinAgeYears: fora de [0,120]";
        if (catalog.ReviewDays is < 1 or > 60) return "NeedCatalog.ReviewDays: fora de [1,60]";
        if (catalog.MoodDays is < 1 or > 60) return "NeedCatalog.MoodDays: fora de [1,60]";
        if (Out(catalog.PantryDaysFull, 0.1, 365)) return "NeedCatalog.PantryDaysFull: fora de [0.1,365]";
        if (catalog.ColdDegreesFull is { } cold && Out(cold, 0.1, 60)) return "NeedCatalog.ColdDegreesFull: fora de [0.1,60]";
        if (catalog.FriendsFull is < 1 or > 100) return "NeedCatalog.FriendsFull: fora de [1,100]";
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int inner = 0;
        foreach (var need in catalog.Needs)
        {
            if (string.IsNullOrWhiteSpace(need.Id)) return "NeedCatalog.Needs[].Id: campo obrigatório ausente";
            string at = $"NeedCatalog.Needs[{need.Id}]";
            if (!seen.Add(need.Id)) return $"{at}.Id: repetido";
            if (!NeedCatalog.IsBody(need.Id)) inner++;
            if (need.Name is { } name && string.IsNullOrWhiteSpace(name)) return $"{at}.Name: vazio";
            if (Out(need.DecayPerHour, 0, 100)) return $"{at}.DecayPerHour: fora de [0,100]";
            if (Out(need.Weight, 0, 5)) return $"{at}.Weight: fora de [0,5]";
            if ((NeedCatalog.IsBody(need.Id) ? CheckBody(need, at) : CheckInner(catalog, need, at)) is { } error) return error;
        }
        return inner > NeedCatalog.MaxInner ? $"NeedCatalog.Needs: no máximo {NeedCatalog.MaxInner} além das do corpo" : null;
    }

    private static string? CheckBody(NeedKind need, string at)
    {
        foreach (var source in need.SatisfiedBy)
            if (source != new NeedSource { Action = EngineAction(need.Id) })
                return $"{at}.SatisfiedBy: a necessidade do corpo é servida só pela ação {EngineAction(need.Id)}, sem taxa (a fisiologia é do motor)";
        if (need.Actions is not null || need.Places is not null || need.Mood is not null || need.HoardGain != 0 || need.Variety != 0 || need.AvoidsHarmers != 0
            || need.OwnAppeal != 0 || need.SkipsWork != 0)
            return $"{at}: a necessidade do corpo declara só DecayPerHour, SatisfiedBy e Weight";
        return null;
    }

    private static string? CheckInner(NeedCatalog catalog, NeedKind need, string at)
    {
        if (Out(need.Low, 1, 100)) return $"{at}.Low: fora de [1,100]";
        if (Out(need.Initial, 0, 100)) return $"{at}.Initial: fora de [0,100]";
        bool fills = false;
        for (int i = 0; i < need.SatisfiedBy.Count; i++)
        {
            var source = need.SatisfiedBy[i];
            if (CheckSource(catalog, source, $"{at}.SatisfiedBy[{i}]") is { } error) return error;
            fills |= source.PerHour > 0 || source.Amount > 0;
        }
        if (!fills) return $"{at}.SatisfiedBy: nada a enche (uma fonte com PerHour ou Amount positivo)";
        if (need.Actions is not null)
            foreach (var (action, points) in need.Actions)
            {
                if (!Enum.IsDefined(action)) return $"{at}.Actions: ação desconhecida";
                if (Out(points, -100, 100)) return $"{at}.Actions.{action}: fora de [-100,100]";
            }
        if (need.Places is not null)
            foreach (var (place, weight) in need.Places)
            {
                if (place is not (NeedPlace.Home or NeedPlace.Square or NeedPlace.Market or NeedPlace.Friend or NeedPlace.Stroll or NeedPlace.Venue))
                    return $"{at}.Places.{place}: não é destino do tempo livre";
                if (Out(weight, -500, 500)) return $"{at}.Places.{place}: fora de [-500,500]";
            }
        if (Out(need.HoardGain, 0, 5)) return $"{at}.HoardGain: fora de [0,5]";
        if (Out(need.Variety, 0, 100)) return $"{at}.Variety: fora de [0,100]";
        if (Out(need.AvoidsHarmers, 0, 1)) return $"{at}.AvoidsHarmers: fora de [0,1]";
        if (Out(need.OwnAppeal, 0, 100)) return $"{at}.OwnAppeal: fora de [0,100]";
        if (Out(need.SkipsWork, 0, 1)) return $"{at}.SkipsWork: fora de [0,1]";
        if (need.Mood is { } mood)
        {
            if (!Enum.IsDefined(mood.Emotion) || mood.Emotion == Emotion.Joy) return $"{at}.Mood.Emotion: o que falta não alegra";
            if (Out(mood.PerDay, 0, 1)) return $"{at}.Mood.PerDay: fora de [0,1]";
        }
        return null;
    }

    private static string? CheckSource(NeedCatalog catalog, NeedSource source, string at)
    {
        if (source.Action is null && source.Place is null && source.Object is null && source.State is null && source.Company is null)
            return $"{at}: declare Action, Place, Object, State ou Company";
        int alone = (source.State is null ? 0 : 1) + (source.Object is null ? 0 : 1) + (source.Company is null ? 0 : 1);
        if (alone > 1 || alone == 1 && (source.Action is not null || source.Place is not null))
            return $"{at}: State, Object e Company não se combinam com outra condição";
        if (source.Action is { } action && !Enum.IsDefined(action)) return $"{at}.Action: ação desconhecida";
        if (source.Company is { } company && !Enum.IsDefined(company)) return $"{at}.Company: companhia desconhecida";
        if (source.State is { } state && !Enum.IsDefined(state)) return $"{at}.State: estado desconhecido";
        if (source.Place is { } place)
        {
            if (!Enum.IsDefined(place) || place is NeedPlace.Friend or NeedPlace.Stroll) return $"{at}.Place: não é lugar onde se fica";
            if (place == NeedPlace.Venue && catalog.VenueLocationTypeIds.Count == 0) return $"{at}.Place: Venue exige NeedCatalog.VenueLocationTypeIds";
        }
        if (source.Company is not null)
            return source.PerHour != 0 ? $"{at}.PerHour: a conversa dá Amount por vez" : Out(source.Amount, -100, 100) || source.Amount == 0 ? $"{at}.Amount: fora de [-100,100] ou zero" : null;
        if (source.Amount != 0) return $"{at}.Amount: só vale com Company";
        return Out(source.PerHour, -100, 100) || source.PerHour == 0 ? $"{at}.PerHour: fora de [-100,100] ou zero" : null;
    }

    private static bool Out(double value, double min, double max) => !(value >= min && value <= max);
}
