using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>Lê <c>Presentation.effects</c> e <c>Presentation.forms</c> do cenário (com ou sem pacote). Os outros campos do bloco são do menu
/// (<c>Name</c>, <c>Era</c>, <c>Wardrobe</c>…) e não passam por aqui. Sem os dois, nulo: o mundo fica idêntico ao de antes.
/// Campo desconhecido ou fora da faixa é recusado com o caminho dele.</summary>
public static class PresentationLoader
{
    public const string Block = "Presentation";
    public const int MaxEffects = 500, MaxForms = 200, MaxParts = 64, MaxColors = 8;

    public static readonly IReadOnlyList<string> Kinds =
        ["aura", "beam", "projectile", "burst", "trail", "tether", "transform", "shield", "eyes", "ground", "sky", "portal"];
    public static readonly IReadOnlyList<string> Waves = ["sine", "square", "saw", "triangle", "noise"];
    public static readonly IReadOnlyList<string> Anchors =
        ["body", "head", "torso", "back", "hips", "leftHand", "rightHand", "leftFoot", "rightFoot"];

    private static readonly Regex Color = new("^[0-9a-fA-F]{6}$", RegexOptions.Compiled);

    public static Result<WorldPresentation?> Load(JsonObject root)
    {
        if (root[Block] is null) return Result<WorldPresentation?>.Ok(null);
        if (root[Block] is not JsonObject block) return Result<WorldPresentation?>.Fail($"{Block}: precisa ser um objeto");
        if (block["effects"] is null && block["forms"] is null) return Result<WorldPresentation?>.Ok(null);
        try
        {
            var effects = List(block["effects"], $"{Block}.effects", MaxEffects, Effect);
            var forms = List(block["forms"], $"{Block}.forms", MaxForms, Form);
            Unique(effects.Select(e => e.Id), $"{Block}.effects");
            Unique(forms.Select(f => f.Id), $"{Block}.forms");
            for (int i = 0; i < forms.Count; i++)
                if (forms[i].AuraId is { } aura && effects.All(e => e.Id != aura || e.Kind != "aura"))
                    throw new Invalid($"{Block}.forms[{i}].auraId: '{aura}' não é um efeito de tipo aura em {Block}.effects");
            return Result<WorldPresentation?>.Ok(effects.Count + forms.Count == 0 ? null : new WorldPresentation(effects, forms));
        }
        catch (Invalid e)
        {
            return Result<WorldPresentation?>.Fail(e.Message);
        }
    }

    private static PresentationEffect Effect(JsonObject o, string at)
    {
        Only(o, at, "id", "kind", "colors", "width", "scale", "intensity", "noise", "light", "durationMs", "sound", "camera");
        string id = Id(o, at);
        string kind = OneOf(o, "kind", at, Kinds, null);
        if (o["colors"] is not JsonArray { Count: >= 1 and <= MaxColors } list) throw new Invalid($"{at}.colors: lista de 1 a {MaxColors} cores");
        var colors = list.Select((node, i) => ColorOf(node, $"{at}.colors[{i}]")).ToList();
        return new PresentationEffect(id, kind, colors,
            Number(o, "width", at, 0.01, 200, 1), Number(o, "scale", at, 0.01, 200, 1), Number(o, "intensity", at, 0, 20, 1),
            Number(o, "noise", at, 0, 1, 0), Number(o, "light", at, 0, 50, 0), Whole(o, "durationMs", at, 0, 600_000, 0),
            Child(o, "sound", at, Sound), Child(o, "camera", at, Camera));
    }

    private static EffectSound Sound(JsonObject o, string at)
    {
        Only(o, at, "id", "wave", "baseHz", "sweep", "noise", "gain");
        return new EffectSound(Id(o, at), OneOf(o, "wave", at, Waves, "sine"), Number(o, "baseHz", at, 20, 20_000, 220),
            Number(o, "sweep", at, -8, 8, 0), Number(o, "noise", at, 0, 1, 0), Number(o, "gain", at, 0, 1, 0.5));
    }

    private static EffectCamera Camera(JsonObject o, string at)
    {
        Only(o, at, "shake", "fov", "hitStopMs");
        return new EffectCamera(Number(o, "shake", at, 0, 1, 0), Number(o, "fov", at, -40, 40, 0), Whole(o, "hitStopMs", at, 0, 500, 0));
    }

    private static PresentationForm Form(JsonObject o, string at)
    {
        Only(o, at, "id", "scale", "tint", "hair", "eyes", "glow", "outfit", "parts", "auraId");
        return new PresentationForm(Id(o, at), Number(o, "scale", at, 0.1, 20, 1),
            OptionalColor(o, "tint", at), OptionalColor(o, "hair", at), OptionalColor(o, "eyes", at), OptionalColor(o, "glow", at),
            Child(o, "outfit", at, Outfit), List(o["parts"], $"{at}.parts", MaxParts, Part), o["auraId"] is null ? null : Id(o, at, "auraId"));
    }

    private static FormOutfit Outfit(JsonObject o, string at)
    {
        Only(o, at, "style", "primary", "secondary");
        int? style = o["style"] is null ? null : Whole(o, "style", at, 0, Appearance.OutfitCount - 1, 0);
        return new FormOutfit(style, OptionalColor(o, "primary", at), OptionalColor(o, "secondary", at));
    }

    private static FormPart Part(JsonObject o, string at)
    {
        Only(o, at, "shape", "size", "offset", "color", "symmetry", "anchor");
        var part = ObjectCatalogScenarioLoader.ParsePart(o, at);
        if (!part.IsSuccess) throw new Invalid(part.Error!);
        var p = part.Value!;
        return new FormPart(p.Shape, p.Size, p.Offset, p.Color, p.Symmetry, OneOf(o, "anchor", at, Anchors, "body"));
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
        Text(node) is { } text && Color.IsMatch(text) ? text.ToLowerInvariant() : throw new Invalid($"{at}: use 6 dígitos hexadecimais (ex.: 8a6a43)");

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
