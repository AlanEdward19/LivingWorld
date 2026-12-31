using System.Globalization;
using LivingWorld.Api.Visual.Observable;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History;

namespace LivingWorld.Api.Visual.Events;

/// <summary>#1465: quem conta sabe o quê: tudo (quem administra) ou a versão de um personagem.</summary>
/// <param name="Person">O número da pessoa daquele campo do acontecimento, na versão de quem conta; nulo = não se sabe.</param>
/// <param name="Field">O texto cru daquele campo; nulo = não se sabe.</param>
/// <param name="NameOf">Como chamar a pessoa, e se dá para ir até ela.</param>
/// <param name="KnowsPlace">Sabe onde foi.</param>
/// <param name="Then">O fato guardado, quando se conta o que já passou: o lugar é a cidade que ele guardou, não a de onde a pessoa mora hoje.</param>
/// <param name="First">De quem se fala, quando o acontecimento só traz o número da casa.</param>
internal sealed record EventVoice(Func<int, long?> Person, Func<int, string?> Field, Func<Someone, (string Name, bool Known)> NameOf, bool KnowsPlace, long? First = null, Fact? Then = null);

/// <summary>Uma pessoa do mundo ou do arquivo.</summary>
internal sealed record Someone(long Id, string Name, Sex Sex, WorldDate BirthDate, ProfessionType Trade, Npc? Npc);

/// <summary>#1465: monta a frase de um acontecimento pelo dado (<see cref="EventSentences"/>). Só lê o mundo.</summary>
public static class EventTeller
{
    private const int AdultYears = 18;

    /// <summary>A frase de quem vê tudo.</summary>
    public static EventTold Tell(WorldState world, WorldEvent evt, EventInvolved involved, PresentationNames names)
    {
        var f = evt.Payload.Split('|');
        return Tell(world, evt, involved, names, new EventVoice(
            i => i < f.Length && IdOf(f[i]) is { } id ? id : null, i => i < f.Length ? f[i] : null, who => (who.Name, true), KnowsPlace: true),
            Math.Clamp((int)Math.Round(SignificanceCalculator.Compute(evt, world, world.HistoryRules with { Enabled = true }) * 100), 0, 100));
    }

    internal static EventTold Tell(WorldState world, WorldEvent evt, EventInvolved involved, PresentationNames names, EventVoice voice, int weight)
    {
        var data = EventSentences.Default;
        var (sentence, group) = Pick(world, evt, involved, voice, data);
        var people = new List<long>();
        string text = sentence.Template.Render(slot => Fill(world, evt, involved, names, voice, people, slot), Missing);
        return new EventTold(text, sentence.Topic, weight, group, sentence.Many)
        {
            Small = sentence.Small ?? weight < data.SmallBelow,
            People = people.Count == 0 ? null : new ValueList<long>([.. people.Distinct()]),
        };
    }

    /// <summary>A frase que vale e o grupo dela.</summary>
    private static (EventSentence Sentence, string Group) Pick(WorldState world, WorldEvent evt, EventInvolved involved, EventVoice voice, EventSentences data)
    {
        var kind = data.Kinds[evt.Kind];
        // só registro: o crime diz apenas que houve um; o que não é crime (#164: saiu de casa, a gravidez, a criança) diz a frase dele, que não cita ninguém
        if (involved.RecordOnly) return kind.Main.Topic == data.Record.Topic ? (data.Record, "registro") : (kind.Main, evt.Kind.ToString());
        if (Shields(world, evt, kind, voice)) return (kind.Young!.Sentence, kind.Young.Sentence.Many == kind.Main.Many ? evt.Kind.ToString() : "reservado");
        for (int i = 0; i < kind.Variants.Count; i++)
            if (Holds(kind.Variants[i].When, evt, voice)) return (kind.Variants[i].Sentence, $"{evt.Kind}:{i}");
        return (kind.Main, evt.Kind.ToString());
    }

    /// <summary>O acontecimento é de namoro, casamento ou gravidez, e cita alguém que era menor de idade: pela verdade do mundo ou na versão de quem
    /// conta, que o boato pode ter trocado.</summary>
    internal static bool Shields(WorldState world, WorldEvent evt, KindSentences kind, EventVoice voice)
    {
        if (kind.Young is not { } young || SignificanceCalculator.IsOfNature(evt.SourceSystem)) return false;
        var f = evt.Payload.Split('|');
        foreach (int i in young.Who)
            if ((i < f.Length && IsYoung(IdOf(f[i]))) || IsYoung(voice.Person(i))) return true;
        return false;

        bool IsYoung(long? id) => id is { } who && Find(world, who) is { } person && AgeAt(person, evt.Tick) < AdultYears;
    }

    private static bool Holds(string when, WorldEvent evt, EventVoice voice)
    {
        int cut = when.IndexOf('=');
        string field = when[..cut], value = when[(cut + 1)..];
        return field switch
        {
            "source" => evt.SourceSystem == value,
            "last" => evt.Payload.AsSpan(evt.Payload.LastIndexOf('|') + 1).SequenceEqual(value),
            _ => voice.Field(int.Parse(field, CultureInfo.InvariantCulture)) == value,
        };
    }

    /// <summary>O que se diz quando falta quem a frase precisa dizer.</summary>
    private static string Missing(string slot) => slot.Split(' ')[0] switch
    {
        _ when slot.IndexOf('~') is > 0 and var instead => slot[(instead + 1)..],
        "casa" => "uma família",
        "obra" => "um prédio",
        "recurso" => "mantimentos",
        _ => slot.All(c => char.IsAsciiDigit(c) || c == '&') || slot.StartsWith("morador", StringComparison.Ordinal) ? "alguém" : "",
    };

    private static string? Fill(WorldState world, WorldEvent evt, EventInvolved involved, PresentationNames names, EventVoice voice, List<long> people, string slot)
    {
        if (slot == "onde") return voice.KnowsPlace ? PlaceOf(world, evt, involved, voice) : null;
        if (slot.IndexOf('~') is > 0 and var instead) slot = slot[..instead];
        if (slot[0] == '$') return voice.Field(Number(slot[1..])) is { } raw && raw.Any(char.IsLetter) ? raw : null;
        if (slot[0] == '@') return City(world, voice.Field(Number(slot[1..])));
        int space = slot.IndexOf(' ');
        if (space > 0 && !slot.Contains('=') && !slot.Contains(':'))
            return Thing(world, evt, names, voice, people, slot[..space], Number(slot[(space + 1)..]));
        int colon = slot.IndexOf(':'), equals = slot.IndexOf('=');
        if (equals > 0 && (colon < 0 || equals < colon)) return Choice(voice.Field(Number(slot[..equals])), slot[(equals + 1)..]);
        if (colon > 0)
        {
            string[] forms = slot[(colon + 1)..].Split('|');
            return Someone(world, voice, Number(slot[..colon])) is { } who ? Gendered.Pick(forms[0], forms[1], who.Sex) : forms.Length > 2 ? forms[2] : forms[0];
        }

        var said = slot.Split('&').Select(i => Someone(world, voice, Number(i))).Where(someone => someone is not null).Select(someone => Say(voice, people, someone!)).ToList();
        return said.Count == 0 ? null : string.Join(" e ", said);
    }

    /// <summary><c>casa:um prédio;*:outra coisa</c>: o texto do valor; <c>*</c> é qualquer outro, <c>?</c> quando quem conta não sabe.</summary>
    private static string? Choice(string? value, string options)
    {
        string? any = null, unknown = null;
        foreach (string option in options.Split(';'))
        {
            int cut = option.IndexOf(':');
            string key = option[..cut], text = option[(cut + 1)..];
            if (key == "*") any = text;
            else if (key == "?") unknown = text;
            else if (key == value) return text;
        }

        return value is null ? unknown ?? any : any;
    }

    private static string? Thing(WorldState world, WorldEvent evt, PresentationNames names, EventVoice voice, List<long> people, string what, int field)
    {
        string? raw = voice.Field(field);
        int? number = int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) && n >= 0 ? n : null;
        switch (what)
        {
            case "casa" or "morador":
                // quem só ouviu contar sabe de uma das pessoas da casa, não o número dela
                var head = raw is null && EventPeople.OfHouse(evt.Kind) && voice.First is { } told ? Find(world, told) : number is { } home ? HeadOf(world, home) : null;
                return head is null ? null : (what == "casa" ? "a família de " : "") + Say(voice, people, head);
            case "oficina":
                return number is { } shop && world.FindWorkplace(new WorkplaceId(shop)) is { } place && names.LocationType(place.LocationType.Id) is { Length: > 0 } type
                    ? $"{(IsFeminine(type) ? "na" : "no")} {Lower(type)}" : null;
            case "recurso":
                return number is { } good && names.Resource(good) is { Length: > 0 } called ? Lower(called) : null;
            case "oficio":
                return number is { } trade && voice.Person(0) is { } id && Find(world, id) is { } who && names.Profession(trade, who.Sex) is { Length: > 0 } job ? Lower(job) : null;
            case "obra":
                return raw is null ? null : raw switch
                {
                    "casa" => "uma casa",
                    "oficina" => "uma oficina",
                    "reforma" => "uma casa em reforma",
                    "poco" => "um poço",
                    "chafariz" => "um chafariz",
                    "calcamento" => "uma rua calçada",
                    "ponte" => "uma ponte",
                    _ when raw.StartsWith("predio-", StringComparison.Ordinal) && int.TryParse(raw.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out int b)
                        && names.BuildingType(b) is { Length: > 0 } building => $"{(IsFeminine(building) ? "uma" : "um")} {Lower(building)}",
                    _ => null,
                };
            default:
                throw new FormatException($"lacuna desconhecida: {what}");
        }
    }

    /// <summary>«em Vila Nova»: a cidade que o acontecimento diz; senão, a que o fato guardou ou, na hora em que acontece, a de quem o vive; sem nenhuma, nada (não se fala do lugar que não há).</summary>
    private static string? PlaceOf(WorldState world, WorldEvent evt, EventInvolved involved, EventVoice voice)
    {
        if (SignificanceCalculator.IsOfNature(evt.SourceSystem)) return null;
        var city = EventPeople.CityOf(evt) ?? (Guid.TryParse(involved.CityId, out var said) ? new CityId(said) : null);
        if (city is null && involved.WorkplaceId is { } shop) city = world.FindWorkplace(new WorkplaceId(shop))?.City;
        if (city is null && voice.Then is { } then) city = then.Location;
        else if (city is null)
            foreach (long id in EventInvolvementReader.People(involved))
                if (world.FindNpc(new NpcId(id))?.City is { } home) { city = home; break; }
        return city is { } at ? City(world, at.Value.ToString()) is { } name ? $"em {name}" : null : null;
    }

    private static string? City(WorldState world, string? id) =>
        Guid.TryParse(id, out var city) && world.FindCity(new CityId(city)) is { Name: { Length: > 0 } name } ? name : null;

    private static Someone? HeadOf(WorldState world, long household) =>
        world.FindHousehold(new HouseholdId(household)) is { } home
            ? home.Members.Select(m => Find(world, m.Value)).Where(m => m is not null).OrderBy(m => m!.BirthDate.TotalHours).ThenBy(m => m!.Id).FirstOrDefault() : null;

    private static Someone? Someone(WorldState world, EventVoice voice, int field) => voice.Person(field) is { } id ? Find(world, id) : null;

    private static string Say(EventVoice voice, List<long> people, Someone who)
    {
        var (name, known) = voice.NameOf(who);
        if (known) people.Add(who.Id);
        return name;
    }

    internal static Someone? Find(WorldState world, long id) =>
        world.FindNpc(new NpcId(id)) is { } npc ? new(id, npc.Name, npc.Sex, npc.BirthDate, npc.Profession, npc)
        : world.ColdArchive.Lookup(id) is { } old ? new(id, old.Name, old.Sex, old.BirthDate, old.Profession, null) : null;

    internal static long AgeAt(Someone who, long tick) => (tick - who.BirthDate.TotalHours) / who.BirthDate.Calendar.HoursPerYear;

    /// <summary>Quem não se conhece pelo nome: «um menino», «uma lavradora», «um idoso».</summary>
    internal static string Describe(Someone who, long tick, PresentationNames names)
    {
        long age = AgeAt(who, tick);
        string noun = age < 13 ? Gendered.Pick("menino", "menina", who.Sex)
            : age < AdultYears ? "jovem"
            : age >= 65 ? Gendered.Pick("idoso", "idosa", who.Sex)
            : names.Profession(who.Trade.Id, who.Sex) is { Length: > 0 } trade ? Lower(trade) : Gendered.Pick("homem", "mulher", who.Sex);
        return $"{Gendered.Pick("um", "uma", who.Sex)} {noun}";
    }

    /// <summary>O número da pessoa, ou da primeira de uma lista; −1 é ninguém.</summary>
    private static long? IdOf(string field) =>
        long.TryParse(field.AsSpan(0, field.IndexOf(',') is >= 0 and var cut ? cut : field.Length), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id >= 0 ? id : null;

    private static int Number(string text) => int.Parse(text, CultureInfo.InvariantCulture);

    private static string Lower(string name) => char.ToLowerInvariant(name[0]) + name[1..];

    private static bool IsFeminine(string name)
    {
        string first = name.Split(' ')[0];
        return first.EndsWith('a') || first.EndsWith("ção", StringComparison.Ordinal) || first.EndsWith("dade", StringComparison.Ordinal) || first.EndsWith("gem", StringComparison.Ordinal);
    }
}
