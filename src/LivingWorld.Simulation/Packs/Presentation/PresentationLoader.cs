using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>Lê <c>Presentation.effects</c> e <c>Presentation.forms</c> do cenário (com ou sem pacote). Os outros campos do bloco são do menu
/// (<c>Name</c>, <c>Era</c>, <c>Wardrobe</c>…) e não passam por aqui. Sem os dois, nulo: o mundo fica idêntico ao de antes.
/// Campo desconhecido ou fora da faixa é recusado com o caminho dele. Faixas e padrões são os do interpretador do cliente (#692): o que passa aqui é desenhado como escrito.</summary>
public static partial class PresentationLoader
{
    public const string Block = "Presentation";
    public const int MaxEffects = 500, MaxForms = 200, MaxParts = 12, MaxColors = 3, MaxRuns = 100;

    public static readonly IReadOnlyList<string> Kinds =
        ["aura", "beam", "projectile", "burst", "trail", "tether", "transform", "shield", "eyes", "ground", "sky", "portal", "breath"];
    public static readonly IReadOnlyList<string> Waves = ["sine", "square", "saw", "triangle", "noise"];
    public static readonly IReadOnlyList<string> Anchors =
        ["head", "torso", "back", "waist", "handL", "handR", "footL", "footR"];
    public static readonly IReadOnlyList<string> Shapes = ["box", "cylinder", "sphere", "capsule", "cone", "blade", "ring", "cape"];

    /// <summary>#1440: de que parte do corpo o efeito sai; sem isto, a de sempre do tipo dele.</summary>
    public static readonly IReadOnlyList<string> Sockets = ["hands", "eyes", "chest"];
    public const string PowerLook = "Look";

    public static readonly IReadOnlyList<string> RunForms = ["arc", "veil", "shard"];
    public static readonly IReadOnlyList<double> RunSteps = [9, 15, 22, 343]; // vento, imagens, descarga, estouro do som

    private static readonly Regex Color = new(@"^#?[0-9a-fA-F]{6}\z", RegexOptions.Compiled);

    /// <summary>A aparência do bloco e, somada a ela, a que cada poder traz em <c>Extraordinary.Descriptors[].Look</c> (#1440: o poder que o jogador cria
    /// anda com o próprio desenho). O mesmo id conta uma vez: vale o do bloco, depois o do primeiro poder.</summary>
    public static Result<WorldPresentation?> Load(JsonObject root)
    {
        if (root[Block] is { } given && given is not JsonObject) return Result<WorldPresentation?>.Fail($"{Block}: precisa ser um objeto");
        try
        {
            var all = root[Block] is JsonObject block ? Read(block, Block) : null;
            if ((root["Extraordinary"] as JsonObject)?["Descriptors"] is JsonArray powers)
                for (int i = 0; i < powers.Count; i++)
                    if ((powers[i] as JsonObject)?[PowerLook] is { } look) all = Join(all, LookOf(look, $"Extraordinary.Descriptors[{i}].{PowerLook}"));
            return Result<WorldPresentation?>.Ok(all);
        }
        catch (Invalid e)
        {
            return Result<WorldPresentation?>.Fail(e.Message);
        }
    }

    private static WorldPresentation? LookOf(JsonNode node, string at)
    {
        if (node is not JsonObject look) throw new Invalid($"{at}: precisa ser um objeto");
        Only(look, at, "effects", "runs");
        return Read(look, at);
    }

    private static WorldPresentation? Join(WorldPresentation? had, WorldPresentation? more)
    {
        if (had is null || more is null) return had ?? more;
        var runs = (had.Runs ?? []).Concat(more.Runs ?? []).DistinctBy(r => r.Id).ToList();
        return had with { Effects = [.. had.Effects.Concat(more.Effects).DistinctBy(e => e.Id)], Runs = runs.Count > 0 ? runs : null };
    }

    private static WorldPresentation? Read(JsonObject block, string at)
    {
        if (block["effects"] is null && block["forms"] is null && block["runs"] is null && block["films"] is null && block["fields"] is null && block["highways"] is null && block["stones"] is null && block["places"] is null && block["rails"] is null && block["plots"] is null && block["houseStyles"] is null && block["districts"] is null) return null;
        var effects = List(block["effects"], $"{at}.effects", MaxEffects, Effect);
        var forms = List(block["forms"], $"{at}.forms", MaxForms, Form);
        Unique(effects.Select(e => e.Id), $"{at}.effects");
        Unique(forms.Select(f => f.Id), $"{at}.forms");
        var runs = block["runs"] is null ? null : List(block["runs"], $"{at}.runs", MaxRuns, Run);
        Unique((runs ?? []).Select(r => r.Id), $"{at}.runs");
        var places = block["places"] is null ? null : List(block["places"], $"{at}.places", MaxPlaces, Place);
        Unique((places ?? []).Select(p => p.Type.ToString(System.Globalization.CultureInfo.InvariantCulture)), $"{at}.places");
        var rails = block["rails"] is null ? null : List(block["rails"], $"{at}.rails", MaxRails, Rail);
        for (int i = 0; i < forms.Count; i++)
            if (forms[i].AuraId is { } aura && effects.All(e => e.Id != aura || e.Kind != "aura"))
                throw new Invalid($"{at}.forms[{i}].auraId: '{aura}' não é um efeito de tipo aura em {at}.effects");
        var films = Films(block["films"], effects);
        var fields = block["fields"] is null ? null : List(block["fields"], $"{at}.fields", MaxFields, Field);
        var highways = block["highways"] is null ? null : List(block["highways"], $"{at}.highways", MaxHighways, Highway);
        var stones = block["stones"] is null ? null : List(block["stones"], $"{at}.stones", MaxStones, Stone);
        Unique((stones ?? []).Select(s => s.Type), $"{at}.stones");
        var plots = block["plots"] is null ? null : List(block["plots"], $"{at}.plots", MaxPlots, Plot);
        var styles = block["houseStyles"] is null ? null : HouseStylesOf(block["houseStyles"], $"{at}.houseStyles");
        var districts = block["districts"] is null ? null : List(block["districts"], $"{at}.districts", MaxDistricts, District);
        Unique((districts ?? []).Select(d => d.Id), $"{at}.districts");
        return effects.Count + forms.Count + (districts?.Count ?? 0) + (styles?.Count ?? 0) + (plots?.Count ?? 0) + (runs?.Count ?? 0) + (films?.Count ?? 0) + (fields?.Count ?? 0) + (highways?.Count ?? 0) + (stones?.Count ?? 0) + (places?.Count ?? 0) + (rails?.Count ?? 0) == 0 ? null
            : new WorldPresentation(effects, forms, runs is { Count: > 0 } ? runs : null, films, fields is { Count: > 0 } ? fields : null, highways is { Count: > 0 } ? highways : null, stones is { Count: > 0 } ? stones : null, places is { Count: > 0 } ? places : null, rails is { Count: > 0 } ? rails : null, Plots: plots is { Count: > 0 } ? plots : null, HouseStyles: styles is { Count: > 0 } ? styles : null, Districts: districts is { Count: > 0 } ? districts : null);
    }

    public const int MaxStones = 32;
    public static readonly IReadOnlyList<string> StoneFeels = ["pain", "euphoria", "numb", "hollow", "dread", "other"];

    private static PresentationStone Stone(JsonObject o, string at)
    {
        Only(o, at, "type", "colors", "sizeM", "light", "feel");
        if (o["colors"] is not JsonArray { Count: 3 } list) throw new Invalid($"{at}.colors: três cores (miolo, corpo, luz)");
        return new PresentationStone(Id(o, at, "type"), list.Select((c, i) => ColorOf(c, $"{at}.colors[{i}]")).ToList(), Number(o, "sizeM", at, 0.1, 6, 1), Number(o, "light", at, 0, 6, 1.5), OneOf(o, "feel", at, StoneFeels, "pain"));
    }

    public const int MaxFields = 400;
    public static readonly IReadOnlyList<string> Crops = ["corn", "grain", "soy", "sunflower", "hay"];

    private static PresentationField Field(JsonObject o, string at)
    {
        Only(o, at, "crop", "x", "y", "width", "depth", "along", "soil");
        return new PresentationField(OneOf(o, "crop", at, Crops, null), Whole(o, "x", at, 0, 100_000, 0), Whole(o, "y", at, 0, 100_000, 0), Whole(o, "width", at, 1, 400, 20),
            Whole(o, "depth", at, 1, 400, 20), OneOf(o, "along", at, ["x", "y"], "x"), o["soil"] is null ? null : Whole(o, "soil", at, 0, 1000, 0));
    }

    private static PresentationEffect Effect(JsonObject o, string at)
    {
        Only(o, at, "id", "kind", "colors", "width", "scale", "intensity", "noise", "light", "durationMs", "sound", "camera", "socket");
        string id = Id(o, at);
        string kind = OneOf(o, "kind", at, Kinds, null);
        if (o["colors"] is not JsonArray { Count: >= 1 and <= MaxColors } list) throw new Invalid($"{at}.colors: lista de 1 a {MaxColors} cores");
        var colors = list.Select((node, i) => ColorOf(node, $"{at}.colors[{i}]")).ToList();
        return new PresentationEffect(id, kind, colors,
            Number(o, "width", at, 0.02, 12, 0.5), Number(o, "scale", at, 0.1, 12, 1), Number(o, "intensity", at, 0, 4, 1),
            Number(o, "noise", at, 0, 1, 0.4), Number(o, "light", at, 0, 8, 1), Whole(o, "durationMs", at, 0, 600_000, 900),
            Child(o, "sound", at, (sound, path) => Sound(sound, path, id)), Child(o, "camera", at, Camera))
        { Socket = o["socket"] is null ? null : OneOf(o, "socket", at, Sockets, null) };
    }

    /// <summary>#1371: os feitios de prédio que o cliente sabe desenhar.</summary>
    private static readonly string[] PlaceKinds = ["castle", "shop", "vault", "tavern", "council", "prison", "station"];

    private const int MaxPlaces = 64, MaxRails = 4;

    private static PresentationPlace Place(JsonObject o, string at)
    {
        Only(o, at, "type", "kind", "sign", "fall");
        return new PresentationPlace(Whole(o, "type", at, 1, short.MaxValue, 0), OneOf(o, "kind", at, PlaceKinds, null),
            o["sign"] is null ? null : OneOf(o, "sign", at, Signs, null), o["fall"] is null ? null : Cell(o, "fall", at));
    }

    /// <summary>#1371: o que a loja vende, para a vitrine e a placa.</summary>
    private static readonly string[] Signs = ["wands", "brooms", "potions", "books", "coins", "lanterns", "cages", "sweets", "robes", "mugs"];

    private static IReadOnlyList<int> Cell(JsonObject o, string field, string at) =>
        (o[field] as JsonArray)?.Select(n => n is JsonValue v && v.TryGetValue(out int cell) ? cell : -1).ToList() is { Count: 2 } xy && xy.All(n => n >= 0)
            ? xy : throw new Invalid($"{at}.{field}: use [x, y]");

    private static PresentationRail Rail(JsonObject o, string at)
    {
        Only(o, at, "name", "platform", "from", "to", "start", "end", "everyMinutes", "rideSeconds");
        string Name(string field) => Text(o[field]) is { Length: > 0 and <= 80 } text ? text : throw new Invalid($"{at}.{field}: texto de 1 a 80 letras");
        return new PresentationRail(Name("name"), Name("platform"), Cell(o, "from", at), Cell(o, "to", at), Cell(o, "start", at), Cell(o, "end", at), Whole(o, "everyMinutes", at, 1, 1440, 3), Whole(o, "rideSeconds", at, 1, 86_400, 18));
    }

    private static PresentationRun Run(JsonObject o, string at)
    {
        Only(o, at, "id", "form", "colors", "width", "jag", "discharge", "lastsS", "light", "intensity", "bands", "steps");
        string id = Id(o, at);
        if (o["colors"] is not JsonArray { Count: >= 1 and <= MaxColors } list) throw new Invalid($"{at}.colors: lista de 1 a {MaxColors} cores");
        var steps = RunSteps;
        if (o["steps"] is { } node)
        {
            var read = (node as JsonArray)?.Select(n => n is JsonValue v && v.TryGetValue(out double d) ? d : double.NaN).ToList();
            if (read is not { Count: 4 } || !(read[0] >= 1) || !(read[3] <= 10_000) || !read.Zip(read.Skip(1)).All(p => p.First < p.Second))
                throw new Invalid($"{at}.steps: quatro velocidades crescentes, de 1 a 10000 m/s");
            steps = read;
        }
        return new PresentationRun(id, OneOf(o, "form", at, RunForms, null), list.Select((c, i) => ColorOf(c, $"{at}.colors[{i}]")).ToList(),
            Number(o, "width", at, 0.01, 0.4, 0.05), Number(o, "jag", at, 0, 1, 0.5), Number(o, "discharge", at, 0, 1, 0.5), Number(o, "lastsS", at, 0.1, 2, 0.7),
            Number(o, "light", at, 0, 6, 1.5), Number(o, "intensity", at, 0, 2, 1), Whole(o, "bands", at, 1, 8, 5), steps);
    }

    private static EffectSound Sound(JsonObject o, string at, string effectId)
    {
        Only(o, at, "id", "wave", "baseHz", "sweep", "noise", "gain");
        return new EffectSound(o["id"] is null ? effectId : Id(o, at), OneOf(o, "wave", at, Waves, "sine"), Number(o, "baseHz", at, 20, 4000, 160),
            Number(o, "sweep", at, -4, 4, 0), Number(o, "noise", at, 0, 1, 0.3), Number(o, "gain", at, 0, 1.5, 0.6));
    }

    private static EffectCamera Camera(JsonObject o, string at)
    {
        Only(o, at, "shake", "fov", "hitStopMs");
        return new EffectCamera(Number(o, "shake", at, 0, 1, 0), Number(o, "fov", at, -30, 30, 0), Whole(o, "hitStopMs", at, 0, 200, 0));
    }

    private static PresentationForm Form(JsonObject o, string at)
    {
        Only(o, at, "id", "name", "scale", "tint", "hair", "eyes", "glow", "outfit", "parts", "auraId", "creature");
        string id = Id(o, at);
        string name = o["name"] is null ? id : Text(o["name"]) is { Length: > 0 and <= 80 } text ? text : throw new Invalid($"{at}.name: texto de 1 a 80 letras");
        return new PresentationForm(id, name, Number(o, "scale", at, 0.2, 4, 1), OptionalColor(o, "tint", at), Hair(o["hair"], $"{at}.hair"),
            OptionalColor(o, "eyes", at), Glow(o["glow"], $"{at}.glow"), Outfit(o["outfit"], $"{at}.outfit"),
            List(o["parts"], $"{at}.parts", MaxParts, Part), o["auraId"] is null ? null : Id(o, at, "auraId"), Child(o, "creature", at, Creature));
    }

    /// <summary>Só a cor, ou <c>{color, style, lift, glow}</c>.</summary>
    private static FormHair? Hair(JsonNode? node, string at)
    {
        if (node is null) return null;
        if (node is not JsonObject o) return new FormHair(ColorOf(node, at), null, 0, 0);
        Only(o, at, "color", "style", "lift", "glow");
        return new FormHair(OptionalColor(o, "color", at), o["style"] is null ? null : Id(o, at, "style"), Number(o, "lift", at, 0, 1, 0), Number(o, "glow", at, 0, 4, 0));
    }

    /// <summary>Só a força (acende a cor da forma), só a cor, ou <c>{color, strength}</c>.</summary>
    private static FormGlow? Glow(JsonNode? node, string at)
    {
        if (node is null) return null;
        if (node is JsonValue v && v.GetValueKind() == JsonValueKind.Number)
            return v.TryGetValue(out double strength) && strength is >= 0 and <= 4 ? new FormGlow(null, strength) : throw new Invalid($"{at}: número de 0 a 4");
        if (node is not JsonObject o) return new FormGlow(ColorOf(node, at), 1);
        Only(o, at, "color", "strength");
        return new FormGlow(OptionalColor(o, "color", at), Number(o, "strength", at, 0, 4, 1));
    }

    /// <summary>Só a cor, ou <c>{color, glow}</c>.</summary>
    private static FormOutfit? Outfit(JsonNode? node, string at)
    {
        if (node is null) return null;
        if (node is not JsonObject o) return new FormOutfit(ColorOf(node, at), 0);
        Only(o, at, "color", "glow");
        return new FormOutfit(OptionalColor(o, "color", at), Number(o, "glow", at, 0, 4, 0));
    }

    private static FormPart Part(JsonObject o, string at)
    {
        Only(o, at, "shape", "anchor", "size", "at", "rot", "color", "glow", "mirror");
        return new FormPart(OneOf(o, "shape", at, Shapes, "box"), OneOf(o, "anchor", at, Anchors, "torso"),
            Vector(o, "size", at, 0.005, 2, 0.1), Vector(o, "at", at, -2, 2, 0), Vector(o, "rot", at, -360, 360, 0),
            OptionalColor(o, "color", at), Number(o, "glow", at, 0, 4, 0), Mirror(o, at));
    }

    private static bool Mirror(JsonObject o, string at)
    {
        bool mirror = false;
        if (o["mirror"] is { } flag && (flag is not JsonValue v || !v.TryGetValue(out mirror))) throw new Invalid($"{at}.mirror: use true ou false");
        return mirror;
    }

    private static IReadOnlyList<double> Vector(JsonObject o, string key, string at, double min, double max, double fallback)
    {
        if (o[key] is null) return [fallback, fallback, fallback];
        if (o[key] is JsonArray { Count: 3 } list && list.All(n => n is JsonValue v && v.TryGetValue(out double d) && d >= min && d <= max))
            return list.Select(n => n!.GetValue<double>()).ToList();
        throw new Invalid(FormattableString.Invariant($"{at}.{key}: [x, y, z], cada um de {min} a {max}"));
    }

    private sealed class Invalid(string message) : Exception(message);

    private static List<T> List<T>(JsonNode? node, string at, int max, Func<JsonObject, string, T> read)
    {
        if (node is null) return [];
        if (node is not JsonArray array) throw new Invalid($"{at}: precisa ser uma lista");
        if (array.Count > max) throw new Invalid($"{at}: no máximo {max} itens");
        return array.Select((item, i) => item is JsonObject o ? read(o, $"{at}[{i}]") : throw new Invalid($"{at}[{i}]: precisa ser um objeto")).ToList();
    }

    private static T? Child<T>(JsonObject o, string key, string at, Func<JsonObject, string, T> read) where T : class =>
        o[key] switch
        {
            null => null,
            JsonObject child => read(child, $"{at}.{key}"),
            _ => throw new Invalid($"{at}.{key}: precisa ser um objeto"),
        };

    private static void Unique(IEnumerable<string> ids, string at)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int i = 0;
        foreach (var id in ids)
        {
            if (!seen.Add(id)) throw new Invalid($"{at}[{i}].id: '{id}' duplicado");
            i++;
        }
    }

    private static void Only(JsonObject o, string at, params string[] known)
    {
        foreach (var (key, _) in o)
            if (Array.IndexOf(known, key) < 0) throw new Invalid($"{at}.{key}: campo desconhecido (use {string.Join(", ", known)})");
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    private static string Id(JsonObject o, string at, string key = "id") =>
        Text(o[key]) is { } id && PackIds.IsValid(id) ? id : throw new Invalid($"{at}.{key}: {PackIds.Rule}");

    private static string OneOf(JsonObject o, string key, string at, IReadOnlyList<string> known, string? fallback)
    {
        if (o[key] is null && fallback is not null) return fallback;
        return Text(o[key]) is { } text && known.Contains(text) ? text : throw new Invalid($"{at}.{key}: use {string.Join("|", known)}");
    }

    private static string ColorOf(JsonNode? node, string at) =>
        Text(node) is { } text && Color.IsMatch(text) ? text.TrimStart('#').ToLowerInvariant() : throw new Invalid($"{at}: use 6 dígitos hexadecimais (ex.: 8a6a43)");

    private static string? OptionalColor(JsonObject o, string key, string at) => o[key] is null ? null : ColorOf(o[key], $"{at}.{key}");

    private static double Number(JsonObject o, string key, string at, double min, double max, double fallback)
    {
        if (o[key] is null) return fallback;
        return o[key] is JsonValue v && v.TryGetValue(out double value) && value >= min && value <= max
            ? value : throw new Invalid(FormattableString.Invariant($"{at}.{key}: número de {min} a {max}"));
    }

    private static int Whole(JsonObject o, string key, string at, int min, int max, int fallback)
    {
        if (o[key] is null) return fallback;
        return o[key] is JsonValue v && v.TryGetValue(out int value) && value >= min && value <= max
            ? value : throw new Invalid(FormattableString.Invariant($"{at}.{key}: inteiro de {min} a {max}"));
    }
}
