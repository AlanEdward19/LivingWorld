using System.Globalization;
using LivingWorld.Api.Visual.Catalogs;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Trajectory;

namespace LivingWorld.Api.Narrative;

/// <summary>#1458: a crônica da cidade como quem conta a história: na ordem em que aconteceu, com o nome, a causa e o que ficou depois (quem
/// deixou filhos pequenos, o filho de quem se casou no mesmo período). Só o que o registro e a família dizem; a escolha da frase sai do número
/// do fato, então o mesmo período conta sempre igual. Crime segue sem nome, como em <see cref="FactText"/>. Só leitura.</summary>
public static class ChronicleProse
{
    private const int SmallChildYears = 14;

    private static readonly IReadOnlyDictionary<WorldEventKind, string[]> Deaths = new Dictionary<WorldEventKind, string[]>
    {
        [WorldEventKind.Death] = ["morreu", "faleceu"],
        [WorldEventKind.Starvation] = ["morreu de fome", "não resistiu à fome"],
        [WorldEventKind.Dehydration] = ["morreu de sede", "não resistiu à sede"],
        [WorldEventKind.Exhaustion] = ["morreu de exaustão", "não resistiu ao cansaço"],
        [WorldEventKind.Disease] = ["morreu de doença", "não resistiu à doença"],
        [WorldEventKind.Accident] = ["morreu num acidente", "perdeu a vida num acidente"],
        [WorldEventKind.OldAge] = ["morreu de velhice", "morreu, de velhice"],
        [WorldEventKind.MaternalDeath] = ["morreu no parto", "não resistiu ao parto"],
    };

    /// <summary>Os rótulos que começam por "Alguém" ou "Um jovem" e falam da primeira pessoa do fato: o nome dela entra no lugar.</summary>
    private static readonly HashSet<WorldEventKind> FirstPerson =
    [
        WorldEventKind.VentureFounded, WorldEventKind.RetiredFromWork, WorldEventKind.HuntingAccident, WorldEventKind.DesignPrototyped,
        WorldEventKind.PieceInvented, WorldEventKind.VocationChosen,
    ];

    /// <param name="facts">Os fatos escolhidos, em qualquer ordem.</param>
    public static string Of(WorldState world, IEnumerable<Fact> facts)
    {
        // quem morre de doença ganha dois registros da mesma morte (o da doença e o do óbito): fica o que diz mais
        var told = facts.OrderByDescending(f => f.Payload.Count(c => c == '|')).ThenBy(f => f.Id.Value)
            .DistinctBy(f => Deaths.ContainsKey(f.Kind) && f.Participants.Count > 0 ? (f.Participants[0].Value, f.Tick) : (-1 - f.Id.Value, f.Tick))
            .OrderBy(f => f.Tick).ThenBy(f => f.Id.Value).ToList();
        var sentences = new List<string>();
        WorldDate? before = null;
        bool ownDays = false; // a frase anterior deu um dia a cada pessoa: "no mesmo dia" não diria qual
        for (int i = 0; i < told.Count;)
        {
            int next = i + 1;
            while (next < told.Count && Together(world, told[i], told[next])) next++;
            var group = told.GetRange(i, next - i);
            var (when, last) = (WorldDate.FromHours(world.Calendar, group[0].Tick), WorldDate.FromHours(world.Calendar, group[^1].Tick));
            bool spread = when.Day != last.Day;
            string body = group.Count > 1 ? Several(world, group, spread) : One(world, group[0], told.Take(i).ToList());
            sentences.Add($"{(spread ? WhenInMonth(before, when) : When(before, when, ownDays))}, {body}.");
            (before, ownDays) = (last, spread);
            i = next;
        }
        return string.Join(" ", sentences);
    }

    /// <summary>A mesma coisa com gente diferente, no mesmo mês, cabe numa frase só.</summary>
    private static bool Together(WorldState world, Fact first, Fact other)
    {
        if (first.Kind != other.Kind || !(first.Kind == WorldEventKind.Birth || Deaths.ContainsKey(first.Kind))) return false;
        var (a, b) = (WorldDate.FromHours(world.Calendar, first.Tick), WorldDate.FromHours(world.Calendar, other.Tick));
        return a.Year == b.Year && a.Month == b.Month && NamesOf(world, first).Count > 0 && NamesOf(world, other).Count > 0;
    }

    private static string When(WorldDate? before, WorldDate now, bool ownDays) => before switch
    {
        null => $"No dia {now.Day + 1} do mês {now.Month + 1} do ano {CalendarText.ShownYear(now.Year)}",
        { } last when last.Year != now.Year => $"No mês {now.Month + 1} do ano {CalendarText.ShownYear(now.Year)}",
        { } last when last.Month != now.Month => $"No mês {now.Month + 1}",
        { } last when last.Day != now.Day || ownDays => $"No dia {now.Day + 1} do mesmo mês",
        _ => "No mesmo dia",
    };

    /// <summary>O começo de uma frase que junta dias diferentes: só o mês, porque o dia vem com cada pessoa.</summary>
    private static string WhenInMonth(WorldDate? before, WorldDate now) =>
        before is not { } last || last.Year != now.Year ? $"No mês {now.Month + 1} do ano {CalendarText.ShownYear(now.Year)}"
        : last.Month != now.Month ? $"No mês {now.Month + 1}" : "No mesmo mês";

    private static string Several(WorldState world, List<Fact> facts, bool spread)
    {
        var names = facts.Select(f => NamesOf(world, f)[0] + (spread ? $" (dia {WorldDate.FromHours(world.Calendar, f.Tick).Day + 1})" : "")).ToList();
        return facts[0].Kind switch
        {
            WorldEventKind.Birth => $"nasceram {Join(names)}",
            WorldEventKind.Starvation => $"a fome levou {Join(names)}",
            WorldEventKind.Dehydration => $"a sede levou {Join(names)}",
            WorldEventKind.Disease => $"a doença levou {Join(names)}",
            WorldEventKind.Accident => $"acidentes mataram {Join(names)}",
            WorldEventKind.OldAge => $"morreram de velhice {Join(names)}",
            WorldEventKind.Exhaustion => $"morreram de exaustão {Join(names)}",
            WorldEventKind.MaternalDeath => $"morreram no parto {Join(names)}",
            _ => $"a cidade enterrou {Join(names)}",
        };
    }

    private static string One(WorldState world, Fact fact, List<Fact> earlier)
    {
        string label = Lower(LivingEventPresentationCatalog.Describe(fact));
        var names = NamesOf(world, fact);
        if (names.Count == 0) return label;
        string first = names[0];
        string by(string male, string female) => SexOf(world, PeopleOf(fact)[0]) is { } sex ? Gendered.Pick(male, female, sex) : male;

        if (Deaths.TryGetValue(fact.Kind, out var ways)) return Death(world, fact, first, ways, earlier);
        switch (fact.Kind)
        {
            case WorldEventKind.Birth when names.Count > 1:
                bool ofTheCouple = names.Count > 2 && earlier.Any(f => f.Kind == WorldEventKind.Marriage && PeopleOf(fact).Skip(1).All(f.Participants.Contains));
                if (ofTheCouple) return $"o casal {Join(names.Skip(1))} teve {by("um filho", "uma filha")}, {first}";
                return Pick(fact, $"nasceu {first}, {by("filho", "filha")} de {Join(names.Skip(1))}", $"nasceu {by("o filho", "a filha")} de {Join(names.Skip(1))}, {first}");
            case WorldEventKind.Birth:
                return $"nasceu {first}";
            case WorldEventKind.Marriage when names.Count > 1:
                return Pick(fact, $"{first} e {names[1]} se casaram", $"foi celebrado o casamento de {first} e {names[1]}");
            case WorldEventKind.CourtshipSucceeded when names.Count > 1:
                return $"{first} e {names[1]} se acertaram e começaram a namorar";
            case WorldEventKind.OutbreakStarted:
                return $"um surto de doença começou na cidade; {first} foi a primeira pessoa a adoecer";
            case WorldEventKind.StillBirth:
                return $"{first} perdeu o bebê que esperava";
            case WorldEventKind.Emigrated:
                return $"sem trabalho, {first} foi embora buscar a vida longe dali";
            case WorldEventKind.CharacterArrived:
                return $"{first} chegou e se instalou na cidade";
            case WorldEventKind.PlayerDisappeared:
                return $"{first} desapareceu sem deixar rastro";
            case WorldEventKind.Returned:
                return $"{first} voltou para casa {Away(world, fact)}{by("desaparecido", "desaparecida")}";
            case WorldEventKind.OrphanTakenIn:
                return $"{first}, sem família, foi {by("acolhido", "acolhida")} por um adulto";
            case WorldEventKind.WorkplaceBankrupt:
                return $"a oficina de {first} faliu e fechou as portas";
            case WorldEventKind.Evicted:
                return $"a família de {first} perdeu a moradia por falta de pagamento";
            case WorldEventKind.BuildingBurned:
                return $"o fogo destruiu a casa de {Join(names)}";
            case var kind when FirstPerson.Contains(kind) && (label.StartsWith("alguém ", StringComparison.Ordinal) || label.StartsWith("um jovem ", StringComparison.Ordinal)):
                return first + label[(label.StartsWith("alguém", StringComparison.Ordinal) ? "alguém" : "um jovem").Length..];
            default:
                return $"{label} ({Join(names)})";
        }
    }

    private static string Death(WorldState world, Fact fact, string name, string[] ways, List<Fact> earlier)
    {
        var id = fact.Participants[0];
        string way = Pick(fact, ways);
        var outbreak = OutbreakOf(world, fact, earlier);
        if (outbreak is not null) way = "não resistiu ao surto";
        var about = new List<string>();
        if (world.FindNpc(id) is { } dead && Years(world, dead.BirthDate.TotalHours, fact.Tick) is > 0 and var age)
            about.Add($"de {age} {(age == 1 ? "ano" : "anos")}");
        // quem o mesmo texto já citou não volta como desconhecido: o que nasceu nele, o primeiro doente do surto
        string by(string male, string female) => SexOf(world, id) is { } sex ? Gendered.Pick(male, female, sex) : male;
        if (earlier.LastOrDefault(f => f.Kind == WorldEventKind.Birth && PeopleOf(f)[0] == id) is { } birth && about.Count == 0)
        {
            var born = WorldDate.FromHours(world.Calendar, birth.Tick);
            if (fact.Tick - birth.Tick < world.Calendar.HoursPerMonth) name = $"{by("o recém-nascido", "a recém-nascida")} {name}";
            else if (born.Year == WorldDate.FromHours(world.Calendar, fact.Tick).Year) about.Add($"{by("nascido", "nascida")} no mês {born.Month + 1}");
        }
        if (outbreak is { Participants.Count: > 0 } && outbreak.Participants[0] == id)
            about.Add(by("o primeiro a adoecer", "a primeira a adoecer"));
        string text = about.Count == 0 ? $"{name} {way}" : $"{name}, {string.Join(", ", about)}, {way}";
        var left = world.Npcs.Where(n => (n.MotherId == id || n.FatherId == id) && n.BirthDate.TotalHours <= fact.Tick
            && (n.DeathDate is null || n.DeathDate.Value.TotalHours > fact.Tick) && Years(world, n.BirthDate.TotalHours, fact.Tick) < SmallChildYears)
            .OrderBy(n => n.Id.Value).Select(n => n.GivenName).ToList();
        return left.Count switch
        {
            0 => text,
            1 => $"{text} e deixou uma criança pequena, {left[0]}",
            <= 3 => $"{text} e deixou {left.Count} crianças pequenas: {Join(left)}",
            _ => $"{text} e deixou {left.Count} crianças pequenas",
        };
    }

    /// <summary>O surto já contado que matou esta pessoa: a mesma doença (<c>pessoa|doença</c>), na cidade dela, enquanto ele durava. O fim do
    /// surto não é registrado, então ele dura até um curso da doença depois do começo ou da última morte por ela na cidade. Na dúvida, nenhum.</summary>
    private static Fact? OutbreakOf(WorldState world, Fact death, List<Fact> earlier)
    {
        if (IllnessOf(world, death) is not { } fatal) return null;
        var outbreak = earlier.LastOrDefault(f => f.Kind == WorldEventKind.OutbreakStarted && f.Payload.Split('|') is [var started, _, var city, ..]
            && started == fatal.Disease && city == fatal.Town);
        if (outbreak is null || !int.TryParse(fatal.Disease, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || world.FindDisease(id) is not { } illness) return null;
        // a doença lenta (anos de incubação) não estica o surto além de um ano sem ninguém morrer
        long course = Math.Min(world.Calendar.HoursPerYear,
            (long)(illness.IncubationDays + illness.IncubationJitterDays + illness.DurationDays) * world.Calendar.HoursPerDay);
        long last = outbreak.Tick;
        foreach (long tick in world.Facts.Where(f => f.Tick > outbreak.Tick && f.Tick < death.Tick && IllnessOf(world, f) == fatal).Select(f => f.Tick).Order())
        {
            if (tick - last > course) return null;
            last = tick;
        }
        return death.Tick - last <= course ? outbreak : null;
    }

    /// <summary>De que doença e em que cidade foi a morte; nulo quando o registro não diz a doença.</summary>
    private static (string Disease, string? Town)? IllnessOf(WorldState world, Fact death) =>
        death.Kind == WorldEventKind.Disease && death.Participants.Count > 0 && death.Payload.Split('|') is [_, var disease, ..]
            ? (disease, (death.Location ?? world.FindNpc(death.Participants[0])?.City)?.Value.ToString()) : null;

    /// <summary>Quanto tempo sumiu, como o registro guarda (<c>pessoa|dias|…</c>).</summary>
    private static string Away(WorldState world, Fact fact)
    {
        if (fact.Payload.Split('|') is not [_, var text, ..] || !int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int days) || days < 1) return "depois de um tempo ";
        long year = world.Calendar.HoursPerYear / world.Calendar.HoursPerDay;
        return days < year ? $"depois de {days} {(days == 1 ? "dia" : "dias")} " : $"depois de {days / year} {(days / year == 1 ? "ano" : "anos")} ";
    }

    private static long Years(WorldState world, long from, long to) => (to - from) / world.Calendar.HoursPerYear;

    /// <summary>Os nomes de quem o fato cita, na ordem dele; vazio no crime e quando o número não é de gente (<see cref="FactPeople"/>).</summary>
    private static List<string> NamesOf(WorldState world, Fact fact) =>
        !FactPeople.AreRight(fact, world) || CrimeEventNarrator.Describe(world, new WorldEvent(fact.Tick, fact.Kind, fact.Payload)) is not null
        || fact.Participants.Count == 0 || NameOf(world, PeopleOf(fact)[0]) is null ? []
        : [.. PeopleOf(fact).Distinct().Select(id => NameOf(world, id)).OfType<string>()]; // pai e filho de mesmo nome são dois

    /// <summary>As pessoas do fato, com quem ele é primeiro: no nascimento o registro guarda o pai na frente, e quem nasceu é o primeiro campo.</summary>
    private static IReadOnlyList<NpcId> PeopleOf(Fact fact) =>
        fact.Kind == WorldEventKind.Birth && long.TryParse(fact.Payload.Split('|')[0], NumberStyles.None, CultureInfo.InvariantCulture, out long born)
            && fact.Participants.Contains(new NpcId(born))
            ? [new NpcId(born), .. fact.Participants.Where(p => p.Value != born)] : fact.Participants;

    private static string? NameOf(WorldState world, NpcId id) => world.FindNpc(id)?.Name ?? world.ColdArchive.Lookup(id.Value)?.Name;

    private static Sex? SexOf(WorldState world, NpcId id) => world.FindNpc(id)?.Sex ?? world.ColdArchive.Lookup(id.Value)?.Sex;

    private static string Pick(Fact fact, params string[] ways) => ways[(int)(fact.Id.Value % ways.Length)];

    private static string Lower(string text) => text.Length == 0 ? text : char.ToLowerInvariant(text[0]) + text[1..];

    private static string Join(IEnumerable<string> names)
    {
        var all = names.ToList();
        return all.Count < 2 ? string.Concat(all) : string.Join(", ", all.Take(all.Count - 1)) + " e " + all[^1];
    }
}
