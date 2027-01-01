using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

// Parte de HomePlanLoader — #297 (AD-326): o gosto pelo passatempo (caráter, aspiração, prática), a saída de casa e o nome das habilidades que só os passatempos exercitam.
public static partial class HomePlanLoader
{
    private static readonly string[] OutingPlaces = [PastimeOuting.Walk, PastimeOuting.Shop, PastimeOuting.Square, PastimeOuting.Fair, PastimeOuting.Trip, PastimeOuting.Venue, PastimeOuting.Town];

    /// <summary><c>taste: {traits?: {traço: peso -20..20}, aspirations?: {id: pontos 0..100}, skill?: id, perSkill?: 0..10, faith?: -100..100}</c>; ausente, nulo.</summary>
    private static bool ParseTaste(JsonNode? node, string at, out PlanTaste? taste, out string? error)
    {
        taste = null;
        error = null;
        if (node is null) return true;
        if (node is not JsonObject t) { error = $"{at}: {{traits?, aspirations?, skill?, perSkill?, faith?}}"; return false; }
        Dictionary<string, double>? traits = null, aspirations = null;
        if (t["traits"] is { } tn)
        {
            if (tn is not JsonObject to) { error = $"{at}.traits: {{traço: peso}}"; return false; }
            traits = [];
            foreach (var (key, value) in to)
            {
                if (!HomeLifeLoader.Traits.Contains(key) || !Number(value, out var w) || w is < -20 or > 20) { error = $"{at}.traits.{key}: traço conhecido com peso de -20 a 20"; return false; }
                traits[key] = w;
            }
        }

        if (t["aspirations"] is { } an)
        {
            if (an is not JsonObject ao) { error = $"{at}.aspirations: {{aspiração: pontos}}"; return false; }
            aspirations = [];
            foreach (var (key, value) in ao)
            {
                if (key.Length is 0 or > 32 || !Number(value, out var w) || w is < 0 or > 100) { error = $"{at}.aspirations.{key}: id de aspiração com pontos de 0 a 100"; return false; }
                aspirations[key] = w;
            }
        }

        double skill = 0, perSkill = 0, faith = 0;
        if (!Opt(t, "faith", -100, 100, ref faith, $"{at}.faith: peso de -100 a 100", out error)) return false; // #305
        if (!Opt(t, "skill", 0, 10_000, ref skill, $"{at}.skill: id de habilidade", out error) || !Opt(t, "perSkill", 0, 10, ref perSkill, $"{at}.perSkill: de 0 a 10", out error)) return false;
        if (perSkill > 0 && skill <= 0) { error = $"{at}.skill: perSkill pede a habilidade"; return false; }
        taste = new PlanTaste(traits, aspirations, (int)skill, perSkill, faith);
        return true;
    }

    /// <summary><c>outing: {place: walk|shop|square|fair|trip|venue|town, stayMin: [mín, máx], effects[], practice[]?, walkMin?, store? (shop), daylight?, dry?, minAge?}</c>.</summary>
    private static bool ParseOuting(JsonNode? node, string at, Func<string, bool> knownNeed, out PlanOuting? outing, out string? error)
    {
        outing = null;
        error = null;
        if (node is not JsonObject o || !Text(o["place"], out var place) || !OutingPlaces.Contains(place))
        { error = $"{at}: {{place ({string.Join("|", OutingPlaces)}), stayMin [mín, máx], effects[]}}"; return false; }
        if (o["stayMin"] is not JsonArray sa || sa.Count != 2 || !Number(sa[0], out var smin) || !Number(sa[1], out var smax) || smin < 1 || smax < smin || smax > 480 || smin != Math.Floor(smin) || smax != Math.Floor(smax))
        { error = $"{at}.stayMin: [mínimo, máximo] em minutos inteiros de 1 a 480"; return false; }
        var effects = new List<UseEffect>();
        if (o["effects"] is JsonArray ea)
            for (int i = 0; i < ea.Count; i++)
            {
                if (ea[i] is not JsonObject e || !Text(e["need"], out var need) || !knownNeed(need) || !Number(e["perHour"], out var ph) || ph is < -200 or > 200)
                { error = $"{at}.effects[{i}]: {{need (conhecida), perHour -200..200}}"; return false; }
                effects.Add(new UseEffect(need, ph));
            }
        else if (o["effects"] is not null) { error = $"{at}.effects: lista"; return false; }

        List<UsePractice>? practice = null;
        if (o["practice"] is JsonArray pa)
        {
            practice = [];
            for (int i = 0; i < pa.Count; i++)
            {
                if (pa[i] is not JsonObject p || !Number(p["skill"], out var sk) || sk <= 0 || sk != Math.Floor(sk) || !Number(p["perHour"], out var pph) || pph is <= 0 or > 50)
                { error = $"{at}.practice[{i}]: {{skill (id), perHour 0..50}}"; return false; }
                practice.Add(new UsePractice((int)sk, pph));
            }
        }
        else if (o["practice"] is not null) { error = $"{at}.practice: lista"; return false; }

        double walk = 10, store = 0, age = 0;
        if (!Opt(o, "walkMin", 1, 120, ref walk, $"{at}.walkMin: minutos de 1 a 120", out error) || !Opt(o, "store", 0, 10_000, ref store, $"{at}.store: tipo de lugar da loja", out error)
            || !Opt(o, "minAge", 0, 120, ref age, $"{at}.minAge: idade de 0 a 120", out error)) return false;
        if (place == PastimeOuting.Fair && store <= 0) { error = $"{at}.store: a feira (tipo de lugar) em que a pessoa vai passear"; return false; }
        if (place == PastimeOuting.Shop && store <= 0) { error = $"{at}.store: a loja (tipo de lugar) que a pessoa vai olhar"; return false; }
        if (place == PastimeOuting.Venue && store <= 0) { error = $"{at}.store: o lugar (tipo de lugar) em que a pessoa vai passar o tempo"; return false; }
        bool daylight = true, dry = true;
        if (o["daylight"] is not null && (o["daylight"] is not JsonValue dv || !dv.TryGetValue(out daylight))) { error = $"{at}.daylight: verdadeiro ou falso"; return false; }
        if (o["dry"] is not null && (o["dry"] is not JsonValue yv || !yv.TryGetValue(out dry))) { error = $"{at}.dry: verdadeiro ou falso"; return false; }
        outing = new PlanOuting(place, (int)smin, (int)smax, effects, practice, (int)walk, (int)store, daylight, dry, (int)age);
        return true;
    }

    /// <summary><c>skills: {"7": "Culinária"}</c>: o nome da habilidade que só um passatempo exercita (a de carreira tem o nome da carreira).</summary>
    private static bool ParseSkillNames(JsonNode? node, string at, out Dictionary<int, string>? names, out string? error)
    {
        names = null;
        error = null;
        if (node is null) return true;
        if (node is not JsonObject so) { error = $"{at}: {{id: nome}}"; return false; }
        names = [];
        foreach (var (key, value) in so)
        {
            if (!int.TryParse(key, out var id) || id <= 0 || !Text(value, out var name) || name.Length is 0 or > 40) { error = $"{at}.{key}: id de habilidade (número) com nome de até 40 caracteres"; return false; }
            names[id] = name;
        }

        return true;
    }
}
