using System.Text.Json.Nodes;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerRealtimeLoader;
using static LivingWorld.Simulation.Extraordinary.Culture.PowerStudyLoader;

namespace LivingWorld.Simulation.Extraordinary.Culture;

/// <summary>#1371: o bloco opcional <c>Extraordinary.Study.Society</c>. Estrito: o erro cita o campo.</summary>
internal static class PowerSocietyLoader
{
    private const string Root = $"{PowerStudyLoader.Root}.Society";

    internal static StudySociety? Load(JsonNode? node, PowerStudyRules study, IReadOnlyList<PowerDescriptor> powers)
    {
        if (node is null) return null;
        var block = Object(node, Root, "Kin", "Coin", "Schools", "Exams", "Match", "Council", "Circle", "Curses", "Passages", "Wands", "Paper", "Founding", "Line", "Night");
        var society = new StudySociety(List(block, Root, "Schools", School), List(block, Root, "Curses", Curse), Kin(Part("Kin")), Coin(Part("Coin")), Exams(Part("Exams")), Match(Part("Match")),
            Council(Part("Council")), Circle(Part("Circle")), Passages(Part("Passages")), Wands(Part("Wands")), Paper(Part("Paper")), Founding(Part("Founding")), Line(Part("Line")), Night(Part("Night")));
        Unique(society.Schools.Select(s => s.Id), "Society.Schools", "Id");
        Unique(society.Schools.SelectMany(s => s.Houses).Select(h => h.Id), "Society.Schools[].Houses", "Id");
        Unique(society.Schools.SelectMany(s => s.Classes), "Society.Schools[].Classes", "Id");
        Unique(society.Curses.Select(c => c.Id), "Society.Curses", "Id");
        if (society.Match is not null && society.Schools.All(s => s.Houses.Count < 2)) throw new FieldError($"{Root}.Match: nenhuma escola tem duas casas para jogar");
        if (society.Circle is not null && society.Council is null) throw new FieldError($"{Root}.Circle: diga em Council.Forbidden o que ele usa");
        return society;

        (JsonNode Node, string At)? Part(string field) => block[field] is { } part ? (part, $"{Root}.{field}") : null;

        StudySchool School(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Id", "Name", "Place", "Letter", "Houses", "Classes");
            string id = Need(o, at, "Id");
            var classes = Texts(o, at, "Classes");
            if (classes.FirstOrDefault(c => study.Classes.All(k => k.Id != c)) is { } unknown) throw new FieldError($"{at}.Classes: turma ausente '{unknown}'");
            return new StudySchool(id, Text(o, at, "Name") ?? id, Int(o, at, "Place", 0, 0, short.MaxValue), Text(o, at, "Letter") ?? "", List(o, at, "Houses", House), classes);
        }

        StudyCurse Curse(JsonNode? entry, string at)
        {
            var o = Object(entry, at, "Id", "Name", "Power", "Form", "MoonPm", "FromHour", "ToHour", "Bite", "BitePm", "Remedy", "RemedyHours", "StartPm");
            string id = Need(o, at, "Id"), power = Need(o, at, "Power"), form = Need(o, at, "Form");
            if (powers.FirstOrDefault(p => p.Id == power) is not { } rule) throw new FieldError($"{at}.Power: poder ausente '{power}'");
            if (rule.Forms?.Any(f => f.Id == form) != true) throw new FieldError($"{at}.Form: '{power}' não tem a forma '{form}'");
            string? remedy = Text(o, at, "Remedy");
            if (remedy is not null && study.Brew(remedy) is null) throw new FieldError($"{at}.Remedy: poção ausente '{remedy}'");
            return new StudyCurse(id, Text(o, at, "Name") ?? id, power, form, Int(o, at, "MoonPm", 970, 1, 1000), Int(o, at, "FromHour", 20, 0, 23), Int(o, at, "ToHour", 5, 0, 23),
                Int(o, at, "Bite", 15, 1, 100), Int(o, at, "BitePm", 500, 0, 1000), remedy, Int(o, at, "RemedyHours", 120, 1, 8760), Int(o, at, "StartPm", 0, 0, 1000));
        }

        StudyMatch? Match((JsonNode Node, string At)? part)
        {
            if (part is not var (raw, at)) return null;
            var o = Object(raw, at, "Name", "Kit", "Days", "Hour", "Hours", "Team", "FromAgeYears", "ToAgeYears", "WinPoints", "FallPm");
            string kit = Need(o, at, "Kit");
            if (study.Kits.FirstOrDefault(k => k.Artifact == kit) is not { Ride: true }) throw new FieldError($"{at}.Kit: '{kit}' não é peça de montar (Kits[].Ride)");
            int hour = Int(o, at, "Hour", 15, 1, 22), hours = Int(o, at, "Hours", 2, 1, 6);
            if (hour + hours > 24) throw new FieldError($"{at}.Hours: o jogo passa da meia-noite");
            return new StudyMatch(Need(o, at, "Name"), kit, Days(o, at), hour, hours, Int(o, at, "Team", 4, 1, 30), Int(o, at, "FromAgeYears", 12, 5, 120), Int(o, at, "ToAgeYears", 55, 5, 120), Int(o, at, "WinPoints", 30, 0, 10_000),
                Int(o, at, "FallPm", 60, 0, 1000));
        }

        StudyCouncil? Council((JsonNode Node, string At)? part)
        {
            if (part is not var (raw, at)) return null;
            var o = Object(raw, at, "Name", "Forbidden", "TrialHour", "JailDays", "Prison", "PrisonName");
            var forbidden = Texts(o, at, "Forbidden");
            if (forbidden.FirstOrDefault(f => study.Spell(f) is null) is { } unknown) throw new FieldError($"{at}.Forbidden: '{unknown}' não é feitiço deste bloco");
            return new StudyCouncil(Need(o, at, "Name"), forbidden, Int(o, at, "TrialHour", 10, 0, 23), Int(o, at, "JailDays", 30, 1, 36_500),
                Int(o, at, "Prison", 0, 0, short.MaxValue), Text(o, at, "PrisonName") ?? "a prisão");
        }

        StudyLine? Line((JsonNode Node, string At)? part)
        {
            if (part is not var (raw, at)) return null;
            var o = Object(raw, at, "Name", "Platform", "From", "To", "Start", "End", "EveryMinutes", "RideSeconds", "Price", "School", "ReachCells", "WorthCells");
            LivingWorld.Domain.Geography.CellCoord Cell(string field) => o[field] is JsonArray { Count: 2 } xy && xy[0] is JsonValue a && a.TryGetValue(out int x) && xy[1] is JsonValue b && b.TryGetValue(out int y)
                ? new(x, y) : throw new FieldError($"{at}.{field}: use [x, y]");
            int every = Int(o, at, "EveryMinutes", 3, 1, 1440), ride = Int(o, at, "RideSeconds", 18, 1, 86_400);
            if (ride * 2 >= every * 60) throw new FieldError($"{at}.RideSeconds: a ida e a volta não cabem em EveryMinutes");
            return new StudyLine(Need(o, at, "Name"), Text(o, at, "Platform") ?? "a plataforma", Cell("From"), Cell("To"), Cell("Start"), Cell("End"), every, ride,
                Int(o, at, "Price", 0, 0, 1_000_000), Int(o, at, "School", 0, 0, short.MaxValue), Int(o, at, "ReachCells", 6, 1, 100), Int(o, at, "WorthCells", 20, 0, 10_000));
        }

        StudyPassages? Passages((JsonNode Node, string At)? part)
        {
            if (part is not var (raw, at)) return null;
            var o = Object(raw, at, "Name", "Price", "Stops");
            var stops = List(o, at, "Stops", static (entry, where) => entry is JsonValue value && value.TryGetValue(out int id) && id is > 0 and <= short.MaxValue ? id : throw new FieldError($"{where}: use o id de um tipo de lugar"));
            return new StudyPassages(Need(o, at, "Name"), Int(o, at, "Price", 0, 0, 1_000_000), stops.Count > 0 ? stops : throw new FieldError($"{at}.Stops: ao menos um lugar"));
        }

        StudyWands? Wands((JsonNode Node, string At)? part)
        {
            if (part is not var (raw, at)) return null;
            var o = Object(raw, at, "Artifact", "Woods", "Cores", "BestPm", "BreakPm");
            string artifact = Need(o, at, "Artifact");
            if (study.Kits.All(k => k.Artifact != artifact)) throw new FieldError($"{at}.Artifact: '{artifact}' não está em Kits");
            var woods = List(o, at, "Woods", static (entry, where) =>
            {
                var wood = Object(entry, where, "Name", "Trait");
                return new StudyWood(Need(wood, where, "Name"), Trait(wood, where));
            });
            var cores = Texts(o, at, "Cores");
            if (woods.Count == 0 || cores.Count == 0) throw new FieldError($"{at}: ao menos uma madeira (Woods) e um miolo (Cores)");
            return new StudyWands(artifact, woods, cores, Int(o, at, "BestPm", 100, 0, 1000), Int(o, at, "BreakPm", 10, 0, 1000));
        }
    }

    private static StudyNight? Night((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Place", "Days", "Hour", "Hours", "Seats", "FromAgeYears", "ToAgeYears", "GoPm", "KeepCoins");
        int hour = Int(o, at, "Hour", 20, 1, 23), hours = Int(o, at, "Hours", 2, 1, 6);
        if (hour + hours > 24) throw new FieldError($"{at}.Hours: a noite passa da meia-noite");
        int place = Int(o, at, "Place", 0, 0, short.MaxValue);
        if (place == 0) throw new FieldError($"{at}.Place: use o id de um tipo de lugar");
        int from = Int(o, at, "FromAgeYears", 18, 5, 120), to = Int(o, at, "ToAgeYears", 90, 5, 120);
        if (to < from) throw new FieldError($"{at}.ToAgeYears: vem antes de FromAgeYears");
        return new StudyNight(place, Days(o, at), hour, hours, Int(o, at, "Seats", 8, 2, 100), from, to,
            Int(o, at, "GoPm", 300, 0, 1000), Int(o, at, "KeepCoins", 20, 0, 1_000_000));
    }

    private static string Trait(JsonObject o, string at)
    {
        string raw = Need(o, at, "Trait");
        return MindMechanic.TryCanonicalTrait(raw, out string trait) ? trait : throw new FieldError($"{at}.Trait: traço desconhecido '{raw}'");
    }

    private static StudyHouse House(JsonNode? entry, string at)
    {
        var o = Object(entry, at, "Id", "Name", "Trait", "Motto");
        string id = Need(o, at, "Id");
        return new StudyHouse(id, Text(o, at, "Name") ?? id, Trait(o, at), Text(o, at, "Motto") ?? "");
    }

    private static StudyKin? Kin((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Old", "Mixed", "First", "Outside", "OldPm", "MixedPm", "ScornPm");
        int old = Int(o, at, "OldPm", 400, 0, 1000), mixed = Int(o, at, "MixedPm", 400, 0, 1000);
        if (old + mixed > 1000) throw new FieldError($"{at}.MixedPm: com OldPm passa de 1000");
        return new StudyKin(Need(o, at, "Old"), Need(o, at, "Mixed"), Need(o, at, "First"), Need(o, at, "Outside"), old, mixed, Int(o, at, "ScornPm", 100, 0, 1000));
    }

    private static StudyCoin? Coin((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Pieces", "PerCoin", "Place", "FeePm");
        var pieces = List(o, at, "Pieces", static (entry, where) =>
        {
            var piece = Object(entry, where, "Name", "Plural", "Worth");
            string name = Need(piece, where, "Name");
            return new StudyPiece(name, Text(piece, where, "Plural") ?? name + "s", Int(piece, where, "Worth", 1, 1, 1_000_000));
        }).OrderByDescending(p => p.Worth).ToList();
        if (pieces.Count == 0 || pieces[^1].Worth != 1) throw new FieldError($"{at}.Pieces: a menor peça vale 1");
        return new StudyCoin(pieces, Int(o, at, "PerCoin", 1, 1, 1_000_000), Int(o, at, "Place", 0, 0, short.MaxValue), Int(o, at, "FeePm", 20, 0, 500));
    }

    private static StudyExams? Exams((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "EveryDays", "PassPm", "Grades", "PassPoints", "CupEvery", "Cup");
        var grades = List(o, at, "Grades", static (entry, where) =>
        {
            var grade = Object(entry, where, "Name", "FromPm");
            return new StudyGrade(Need(grade, where, "Name"), Int(grade, where, "FromPm", 0, 0, 1000));
        }).OrderByDescending(g => g.FromPm).ToList();
        if (grades.Count == 0 || grades[^1].FromPm != 0) throw new FieldError($"{at}.Grades: o menor conceito começa em FromPm 0");
        return new StudyExams(Int(o, at, "EveryDays", 60, 1, 3650), Int(o, at, "PassPm", 400, 0, 1000), grades, Int(o, at, "PassPoints", 10, 0, 10_000), Int(o, at, "CupEvery", 3, 1, 100), Text(o, at, "Cup") ?? "a Taça das Casas");
    }

    private static StudyCircle? Circle((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Name", "Most", "FromAgeYears", "JoinPm", "DeedPm", "RaidPm");
        return new StudyCircle(Need(o, at, "Name"), Int(o, at, "Most", 5, 1, 1000), Int(o, at, "FromAgeYears", 18, 18, 120), Int(o, at, "JoinPm", 100, 0, 1000), Int(o, at, "DeedPm", 2, 0, 1000), Int(o, at, "RaidPm", 20, 0, 1000));
    }

    private static StudyFounding? Founding((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Pupils", "FromAgeYears", "Cost", "BuildDays");
        var usual = StudyFounding.Default;
        return new StudyFounding(Int(o, at, "Pupils", usual.Pupils, 0, 10_000), Int(o, at, "FromAgeYears", usual.FromAgeYears, 18, 120), Int(o, at, "Cost", (int)usual.Cost, 0, int.MaxValue), Int(o, at, "BuildDays", usual.BuildDays, 0, 3650));
    }

    private static StudyPaper? Paper((JsonNode Node, string At)? part)
    {
        if (part is not var (raw, at)) return null;
        var o = Object(raw, at, "Name", "Keep");
        return new StudyPaper(Need(o, at, "Name"), Int(o, at, "Keep", 12, 1, 200));
    }
}
