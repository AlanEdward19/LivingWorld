using System.Text.Json.Nodes;

namespace LivingWorld.Simulation.Packs.Presentation;

/// <summary>#1369: <c>Presentation.films</c>, os filmes de abertura do mundo, plano a plano: céu, luz, câmera, peças que se movem, gente e efeitos do mesmo catálogo.
/// Só imagem: nenhum sistema lê, nada entra no save. Aqui se recusa o campo desconhecido e o fora da faixa; o que passa vai ao cliente como foi escrito
/// (<c>film_book.gd</c> tem as mesmas faixas e os padrões). Ver <c>docs/domain/films.md</c>.</summary>
public static partial class PresentationLoader
{
    public const int MaxFilms = 8, MaxShots = 16, MaxPieces = 60, MaxPeople = 14, MaxShotEffects = 12, MaxCopies = 400;
    private const double Far = 2000;

    public static readonly IReadOnlyList<string> FilmShapes = ["box", "sphere", "cylinder", "cone", "capsule", "ring", "dome", "model"];
    public static readonly IReadOnlyList<string> FilmModels = ["farmhouse", "barn", "silo", "windmill", "tractor", "pickup", "fence", "church", "water", "store", "cottage", "corn"];
    public static readonly IReadOnlyList<string> FilmSkins = ["plain", "metal", "planet", "rock", "windows", "cloud"];
    public static readonly IReadOnlyList<string> FilmPoses = ["stand", "walk", "run", "hold", "sit", "lie", "point", "cradle", "carried", "beside", "ground"];

    private static List<JsonObject>? Films(JsonNode? node, IReadOnlyList<PresentationEffect> effects)
    {
        if (node is null) return null;
        var films = List(node, $"{Block}.films", MaxFilms, (o, at) =>
        {
            Only(o, at, "id", "title", "order", "shots", "power", "people");
            Id(o, at);
            Line(o, "title", at, 80);
            Whole(o, "order", at, 0, 99, 0);
            Line(o, "power", at, 64); // #1505: só passa para quem tem este poder
            foreach (var who in o["people"] is null ? [] : o["people"] as JsonArray ?? throw new Invalid($"{at}.people: precisa ser uma lista de nomes"))
                if (who is not JsonValue name || !name.TryGetValue(out string? called) || called.Length is 0 or > 60) throw new Invalid($"{at}.people: cada nome tem de 1 a 60 letras");
            if (List(o["shots"], $"{at}.shots", MaxShots, (shot, path) => Shot(shot, path, effects)).Count == 0) throw new Invalid($"{at}.shots: de 1 a {MaxShots} planos");
            return (JsonObject)o.DeepClone();
        });
        Unique(films.Select(f => f["id"]!.GetValue<string>()), $"{Block}.films");
        return films.Count == 0 ? null : films;
    }

    private static bool Shot(JsonObject o, string at, IReadOnlyList<PresentationEffect> effects)
    {
        Only(o, at, "seconds", "text", "fade", "flash", "fog", "sky", "light", "camera", "pieces", "people", "fx");
        Numbers(o, at, ("seconds", 1, 30), ("fade", 0, 3), ("flash", 0, 30), ("fog", 0, 0.2));
        Line(o, "text", at, 160);
        Part(o, "sky", at, (sky, path) =>
        {
            Only(sky, path, "top", "low", "stars", "sun", "sunSize", "sunAt");
            Colors(sky, path, "top", "low", "sun");
            Numbers(sky, path, ("stars", 0, 2), ("sunSize", 0, 40));
            Places(sky, path, 1, "sunAt");
        });
        Part(o, "light", at, (light, path) =>
        {
            Only(light, path, "color", "energy", "from", "ambient");
            Colors(light, path, "color");
            Numbers(light, path, ("energy", 0, 6), ("ambient", 0, 3));
            Places(light, path, Far, "from");
        });
        Part(o, "camera", at, (camera, path) =>
        {
            Only(camera, path, "from", "to", "look", "lookTo", "fov", "shake", "blur");
            Numbers(camera, path, ("fov", 15, 100), ("shake", 0, 2), ("blur", 0, 1));
            Places(camera, path, Far, "from", "to", "look", "lookTo");
        });
        List(o["pieces"], $"{at}.pieces", MaxPieces, Piece);
        List(o["people"], $"{at}.people", MaxPeople, Person);
        List(o["fx"], $"{at}.fx", MaxShotEffects, (fx, path) =>
        {
            Only(fx, path, "effect", "at", "to", "t");
            string id = Id(fx, path, "effect");
            if (effects.All(e => e.Id != id)) throw new Invalid($"{path}.effect: '{id}' não está em {Block}.effects");
            Numbers(fx, path, ("t", 0, 30));
            Places(fx, path, Far, "at", "to");
            return true;
        });
        return true;
    }

    private static bool Piece(JsonObject o, string at)
    {
        Only(o, at, "shape", "model", "skin", "at", "to", "size", "grow", "rot", "turn", "color", "second", "glow", "alpha", "fadeTo", "crack", "crackTo", "grain", "from", "until", "copies");
        OneOf(o, "shape", at, FilmShapes, "box");
        OneOf(o, "model", at, FilmModels, "farmhouse");
        OneOf(o, "skin", at, FilmSkins, "plain");
        Colors(o, at, "color", "second");
        Numbers(o, at, ("glow", 0, 8), ("alpha", 0, 1), ("fadeTo", 0, 1), ("crack", 0, 1), ("crackTo", 0, 1), ("grain", 0.05, 40), ("from", 0, 30), ("until", 0, 99));
        Places(o, at, Far, "at", "to", "size", "grow", "rot", "turn");
        Part(o, "copies", at, (copies, path) =>
        {
            Only(copies, path, "count", "area", "clear", "vary", "seed", "fly");
            Whole(copies, "count", path, 1, MaxCopies, 10);
            Whole(copies, "seed", path, 0, 99_999, 1);
            Numbers(copies, path, ("clear", 0, 500), ("vary", 0, 1), ("fly", 0, 200));
            Places(copies, path, Far, "area");
        });
        return true;
    }

    private static bool Person(JsonObject o, string at)
    {
        Only(o, at, "age", "sex", "pose", "at", "to", "yaw", "size", "skin", "hair", "top", "pants", "cut", "dress");
        OneOf(o, "pose", at, FilmPoses, "stand");
        OneOf(o, "sex", at, ["Male", "Female"], "Male");
        Colors(o, at, "skin", "hair", "top", "pants");
        Numbers(o, at, ("age", 0, 100), ("yaw", -360, 360), ("size", 0.1, 20));
        Places(o, at, Far, "at", "to");
        if (o["cut"] is not null) Id(o, at, "cut");
        if (o["dress"] is { } dress && (dress is not JsonValue v || !v.TryGetValue(out bool _))) throw new Invalid($"{at}.dress: use true ou false");
        return true;
    }

    private static void Part(JsonObject o, string key, string at, Action<JsonObject, string> check) => Child(o, key, at, (child, path) =>
    {
        check(child, path);
        return child;
    });

    private static void Line(JsonObject o, string key, string at, int max)
    {
        if (o[key] is { } node && Text(node) is not { } text || Text(o[key])?.Length > max) throw new Invalid($"{at}.{key}: texto de até {max} letras");
    }

    private static void Numbers(JsonObject o, string at, params (string Key, double Min, double Max)[] fields)
    {
        foreach (var (key, min, max) in fields) Number(o, key, at, min, max, min);
    }

    private static void Places(JsonObject o, string at, double far, params string[] keys)
    {
        foreach (var key in keys) Vector(o, key, at, -far, far, 0);
    }

    private static void Colors(JsonObject o, string at, params string[] keys)
    {
        foreach (var key in keys) OptionalColor(o, key, at);
    }
}
