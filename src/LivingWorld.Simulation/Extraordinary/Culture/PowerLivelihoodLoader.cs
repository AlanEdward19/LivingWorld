using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerStudyLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#1371: as partes <c>Trades</c>, <c>Crafts</c>, <c>Portkeys</c> e <c>Journey</c> de <c>Extraordinary.Study.Society</c>. Estrito: o erro cita o campo.</summary>
internal static class PowerLivelihoodLoader
{
    internal static StudyTrades? Trades((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Wage", "SharePm", "LevyPm", "LessonPay", "CompanyPerHour", "FromAgeYears", "Council", "Posts", "Wares");
        var posts = List(o, at, "Posts", static (entry, where) =>
        {
            var post = Object(entry, where, "Place", "Trait", "Public");
            return new StudyPost(Int(post, where, "Place", 0, 1, short.MaxValue), PowerSocietyLoader.Trait(post, where), Flag(post, where, "Public"));
        });
        Unique(posts.Select(p => p.Place.ToString(System.Globalization.CultureInfo.InvariantCulture)), "Society.Trades.Posts", "Place");
        var wares = List(o, at, "Wares", (entry, where) =>
        {
            var ware = Object(entry, where, "Place", "Name", "Price", "Trait");
            int place = Int(ware, where, "Place", 0, 1, short.MaxValue);
            if (posts.All(p => p.Place != place)) throw new FieldError($"{where}.Place: ninguém trabalha no lugar {place} (Posts)");
            return new StudyWare(place, Need(ware, where, "Name"), Int(ware, where, "Price", 1, 1, 1_000_000), PowerSocietyLoader.Trait(ware, where));
        });
        return new StudyTrades(Int(o, at, "Wage", 12, 0, 1_000_000), Int(o, at, "SharePm", 20, 0, 1000), Int(o, at, "LevyPm", 2, 0, 1000), Int(o, at, "LessonPay", 6, 0, 1_000_000),
            Int(o, at, "FromAgeYears", 16, 5, 120), Int(o, at, "Council", 0, 0, short.MaxValue), posts, wares)
        { CompanyPerHour = Int(o, at, "CompanyPerHour", 0, 0, 100) };
    }

    internal static IReadOnlyList<StudyCraft>? Crafts(JsonObject society, string at, PowerStudyRules study, StudyWardrobe? robes)
    {
        if (society["Crafts"] is null) return null;
        var crafts = List(society, at, "Crafts", (entry, where) =>
        {
            var o = Object(entry, where, "Artifact", "Place", "PerDay", "Keep", "Resource", "Parts");
            string artifact = Need(o, where, "Artifact");
            if (robes?.Name != artifact && study.Kits.All(k => k.Artifact != artifact)) throw new FieldError($"{where}.Artifact: '{artifact}' não está em Kits nem é a veste (Robes.Name)");
            var parts = List(o, where, "Parts", static (piece, spot) =>
            {
                var p = Object(piece, spot, "Name", "Beast");
                return new StudyPart(Need(p, spot, "Name"), Need(p, spot, "Beast"));
            });
            return new StudyCraft(artifact, Int(o, where, "Place", 0, 1, short.MaxValue), Int(o, where, "PerDay", 1, 1, 100), Int(o, where, "Keep", 6, 1, 200), Int(o, where, "Resource", 0, 0, short.MaxValue), parts);
        });
        Unique(crafts.Select(c => c.Artifact), "Society.Crafts", "Artifact");
        return crafts;
    }

    internal static StudyPortkeys? Portkeys((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Name", "Hours", "ReachCells", "Keys");
        var hours = List(o, at, "Hours", static (entry, where) => entry is JsonValue v && v.TryGetValue(out int hour) && hour is >= 0 and < 24 ? hour : throw new FieldError($"{where}: use uma hora de 0 a 23"));
        var keys = List(o, at, "Keys", static (entry, where) =>
        {
            var k = Object(entry, where, "Id", "Thing", "From", "FromName", "To", "ToName", "Form");
            CellCoord Cell(string field) => k[field] is JsonArray { Count: 2 } xy && xy[0] is JsonValue a && a.TryGetValue(out int x) && xy[1] is JsonValue b && b.TryGetValue(out int y)
                ? new(x, y) : throw new FieldError($"{where}.{field}: use [x, y]");
            return new StudyPortkey(Need(k, where, "Id"), Need(k, where, "Thing"), Cell("From"), Need(k, where, "FromName"), Cell("To"), Need(k, where, "ToName"), Text(k, where, "Form"));
        });
        Unique(keys.Select(k => k.Id), "Society.Portkeys.Keys", "Id");
        if (hours.Count == 0) throw new FieldError($"{at}.Hours: ao menos uma hora");
        return new StudyPortkeys(Need(o, at, "Name"), [.. hours.Distinct().Order()], Int(o, at, "ReachCells", 3, 1, 20), keys);
    }

    internal static StudyJourney? Journey((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Trust", "RetryDays", "PassPm", "Trait", "MasterPerHour", "MasterHour", "TeachFromAgeYears", "TeachPassed", "TeachSkillPm", "MaxMisses");
        return new StudyJourney(Int(o, at, "Trust", 45, 0, 100), Int(o, at, "RetryDays", 28, 1, 3650), Int(o, at, "PassPm", 500, 0, 1000), PowerSocietyLoader.Trait(o, at), Int(o, at, "MasterPerHour", 40, 1, 1000),
            Int(o, at, "MasterHour", 19, 1, 22), Int(o, at, "TeachFromAgeYears", 21, 18, 120), Int(o, at, "TeachPassed", 3, 0, 100), Int(o, at, "TeachSkillPm", 450, 0, 1000), Int(o, at, "MaxMisses", 3, 1, 100));
    }

    internal static StudyGallery? Gallery((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Wanted", "Walls", "Portraits");
        return new StudyGallery(Need(o, at, "Wanted"), List(o, at, "Walls", static (entry, where) => entry is JsonValue v && v.TryGetValue(out int place) && place is > 0 and <= short.MaxValue ? place
            : throw new FieldError($"{where}: é o número de um tipo de lugar")), Int(o, at, "Portraits", 8, 0, 24));
    }
}
