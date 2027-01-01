using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs.Presentation;

public static partial class PresentationLoader
{
    public const int MaxBones = 40, MaxFlesh = 80, MaxCreatureParts = 40, MaxCreatureColors = 6;

    public static readonly IReadOnlyList<string> CreatureSkins = ["hide", "scales", "rock", "slime", "bark", "crystal", "ember", "shell", "void", "circuit"];
    public static readonly IReadOnlyList<string> CreatureGaits = ["two", "four", "none"];
    public static readonly IReadOnlyList<string> CreatureMoves = ["sway", "flap", "copy", "still"];
    public static readonly IReadOnlyList<string> CreatureShapes = ["eye", "horn", "crystal", "wing", "petal", "sphere", "box", "ring", "cylinder", "blade"];
    public static readonly IReadOnlyList<string> CreatureJoints = ["hip", "chest", "neck", "head", "jaw", "eyes", "arm", "elbow", "hand", "leg", "knee", "foot"];

    /// <summary>#1370: o corpo inteiro da forma. Todo osso citado tem de existir antes de ser usado, e toda cor tem de estar na lista.</summary>
    private static FormCreature Creature(JsonObject o, string at)
    {
        Only(o, at, "skin", "gait", "hover", "colors", "joints", "bones", "flesh", "parts");
        if (o["colors"] is not JsonArray { Count: >= 1 and <= MaxCreatureColors } list) throw new Invalid($"{at}.colors: lista de 1 a {MaxCreatureColors} cores");
        var colors = list.Select((node, i) => ColorAndGlow(node, $"{at}.colors[{i}]")).ToList();
        if (o["joints"] is not JsonObject raw || raw["hip"] is null) throw new Invalid($"{at}.joints: objeto com as juntas, ao menos hip");
        Only(raw, $"{at}.joints", [.. CreatureJoints]);
        if (raw.FirstOrDefault(j => j.Value is null).Key is { } empty) throw new Invalid($"{at}.joints.{empty}: três números");
        var joints = raw.ToDictionary(j => j.Key, j => Vector(raw, j.Key, $"{at}.joints", -3, 3, 0));
        var known = new HashSet<string>(joints.Keys, StringComparer.Ordinal);
        var paired = new HashSet<string>(["arm", "elbow", "hand", "leg", "knee", "foot"], StringComparer.Ordinal); // existem dos dois lados
        var bones = List(o["bones"], $"{at}.bones", MaxBones, (b, path) =>
        {
            Only(b, path, "id", "on", "at", "move", "of", "swing", "rate", "mirror");
            string on = OnBone(b, "on", path, known), move = OneOf(b, "move", path, CreatureMoves, "sway");
            string? of = move == "copy" ? OnBone(b, "of", path, known) : null;
            string id = Id(b, path);
            bool both = Mirror(b, path);
            if (!both && (paired.Contains(on) || of is not null && paired.Contains(of))) throw new Invalid($"{path}.mirror: precisa ser true, porque '{(paired.Contains(on) ? on : of)}' existe dos dois lados do corpo");
            if (both) paired.Add(id);
            if (!known.Add(id)) throw new Invalid($"{path}.id: '{id}' duplicado");
            return new CreatureBone(id, on, Vector(b, "at", path, -3, 3, 0), move, of, Number(b, "swing", path, 0, 180, 10), Number(b, "rate", path, 0, 20, 0.5), both);
        });
        var flesh = List(o["flesh"], $"{at}.flesh", MaxFlesh, (f, path) =>
        {
            Only(f, path, "on", "from", "to", "r", "flat", "color", "mirror");
            var from = Vector(f, "from", path, -3, 3, 0);
            if (f["r"] is not JsonArray { Count: 1 or 2 } r || !r.All(n => n is JsonValue v && v.TryGetValue(out double d) && d is >= 0.005 and <= 1.5))
                throw new Invalid($"{path}.r: um ou dois raios, de 0.005 a 1.5");
            return new CreatureFlesh(OnBone(f, "on", path, known), from, f["to"] is null ? from : Vector(f, "to", path, -3, 3, 0), r.Select(n => n!.GetValue<double>()).ToList(),
                Vector(f, "flat", path, 0.2, 3, 1), Whole(f, "color", path, 0, colors.Count - 1, 0), Mirror(f, path));
        });
        if (flesh.Count == 0) throw new Invalid($"{at}.flesh: ao menos uma massa");
        var parts = List(o["parts"], $"{at}.parts", MaxCreatureParts, (p, path) =>
        {
            Only(p, path, "on", "shape", "at", "size", "rot", "bend", "color", "mirror");
            return new CreaturePart(OnBone(p, "on", path, known), OneOf(p, "shape", path, CreatureShapes, "horn"), Vector(p, "at", path, -3, 3, 0), Vector(p, "size", path, 0.005, 3, 0.1),
                Vector(p, "rot", path, -360, 360, 0), Number(p, "bend", path, -1, 1, 0), Whole(p, "color", path, 0, colors.Count - 1, 0), Mirror(p, path));
        });
        return new FormCreature(OneOf(o, "skin", at, CreatureSkins, "hide"), OneOf(o, "gait", at, CreatureGaits, "two"), Number(o, "hover", at, 0, 2, 0), colors, joints, bones, flesh, parts);
    }

    private static string OnBone(JsonObject o, string key, string at, HashSet<string> known) =>
        Text(o[key]) is { } name && known.Contains(name) ? name : throw new Invalid($"{at}.{key}: use uma junta ou um osso já declarado ({string.Join("|", known)})");

    /// <summary>Só a cor, ou <c>{color, glow}</c>.</summary>
    private static CreatureColor ColorAndGlow(JsonNode? node, string at)
    {
        if (node is not JsonObject o) return new CreatureColor(ColorOf(node, at), 0);
        Only(o, at, "color", "glow");
        return new CreatureColor(ColorOf(o["color"], $"{at}.color"), Number(o, "glow", at, 0, 4, 0));
    }
}
