using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Packs.Presentation;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>O que um pacote soma ao criador de poderes: cartões ("o que ele faz"), matérias e frases de origem.</summary>
public sealed record PowerMakerAddition(IReadOnlyList<MakerCard>? Cards = null, IReadOnlyList<MakerMatter>? Matters = null, IReadOnlyList<string>? Sources = null);

/// <summary>#1440: o bloco <c>PowerMaker</c> de um pacote. Só acrescenta ao do jogo, e só entra o que o motor executa: cada cartão é montado com os deslizantes no começo, na
/// partida e no fim e passa pelos mesmos leitores de um poder pronto, com a aparência junto.</summary>
public static class PowerMakerPack
{
    public const string Key = "PowerMaker";

    /// <summary>Quanto um pacote pode somar, e quantos deslizantes e efeitos cabem num cartão.</summary>
    public const int MostCards = 60, MostMatters = 40, MostSources = 60, MostControls = 10, MostEffects = 6;

    private static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    private static readonly string[] Fields = ["WindupMs", "CooldownMs"], Counted = ["", "dano", "cura"], White = ["ffffff"];

    /// <summary>O criador com o que o bloco soma; <c>Seen</c> é o que o motor leu dele, para a conferência de campo desconhecido.</summary>
    public static Result<(PowerMaker Maker, object? Seen)> Add(PowerMaker maker, JsonNode? block)
    {
        PowerMakerAddition? more;
        try { more = block.Deserialize<PowerMakerAddition>(Strict); }
        catch (JsonException e) { return Fail(e.Message); }
        if (more is null) return Result<(PowerMaker, object?)>.Ok((maker, null));

        if (more.Cards?.Count > MostCards) return Fail($"Cards: no máximo {MostCards}");
        if (more.Matters?.Count > MostMatters) return Fail($"Matters: no máximo {MostMatters}");
        if (more.Sources?.Count > MostSources) return Fail($"Sources: no máximo {MostSources}");
        var full = maker with
        {
            Matters = [.. maker.Matters, .. more.Matters ?? []],
            Cards = [.. maker.Cards, .. more.Cards ?? []],
            Sources = [.. maker.Sources.Concat(more.Sources ?? []).Distinct()],
        };
        if (full.Sources.Any(string.IsNullOrWhiteSpace)) return Fail("Sources: texto vazio");
        if (Twice(full.Matters.Select(m => m?.Id).Append(maker.Any.Id)) is { } matter) return Fail($"Matters: o id '{matter}' falta ou já existe");
        if (Twice(full.Cards.Select(c => c?.Id)) is { } card) return Fail($"Cards: o id '{card}' falta ou já existe");

        var seen = new List<object?>();
        foreach (var one in more.Matters ?? [])
        {
            string at = $"Matters/{one.Id}";
            if (string.IsNullOrWhiteSpace(one.Name) || string.IsNullOrWhiteSpace(one.Of) || string.IsNullOrWhiteSpace(one.Type) || one.Type.Contains(':')) return Fail($"{at}: Name, Of e Type são obrigatórios");
            if (one.Colors is not { Count: PresentationLoader.MaxColors }) return Fail($"{at}.Colors: {PresentationLoader.MaxColors} cores");
            var (look, wrong) = Look(new MakerShape("x", "x", "projectile", 0.5, 1), one, null);
            if (wrong is not null) return Fail($"{at}: {wrong}");
            seen.Add(one with { Sound = null });
            seen.Add(look);
        }
        foreach (var one in more.Cards ?? [])
        {
            var read = Read(full, one);
            if (!read.IsSuccess) return Fail($"Cards/{one.Id}{read.Error}");
            foreach (var other in full.Cards.TakeWhile(c => c.Id != one.Id))
            {
                if (string.Equals(other.Name.Trim(), one.Name.Trim(), StringComparison.OrdinalIgnoreCase)) return Fail($"Cards/{one.Id}.Name: já há um cartão chamado '{other.Name}'");
                if (Shape(other).SequenceEqual(Shape(one))) // ao reabrir o poder, não daria para saber de qual dos dois ele veio
                    return Fail($"Cards/{one.Id}.Effects: são os mesmos do cartão '{other.Name}'; escreva um dos números no efeito, no lugar do deslizante");
            }
            seen.Add(one with { Cast = null, With = null, Camera = null });
            seen.AddRange(read.Value!);
        }
        seen.Add(more.Sources);
        return Result<(PowerMaker, object?)>.Ok((full, seen));

        static Result<(PowerMaker, object?)> Fail(string why) => Result<(PowerMaker, object?)>.Fail($"{Key}: {why}");
    }

    /// <summary>Os efeitos do cartão sem os nomes dos deslizantes.</summary>
    private static IEnumerable<string> Shape(MakerCard card) =>
        card.Effects.Select(e => string.Join(':', e.Split(':').Select(field => field.Contains('{') && field != "{materia}" ? "{}" : field)));

    /// <summary>O campo é um texto escrito ou um deslizante só (com o sinal na frente, se tiver).</summary>
    private static bool Whole(string field) => !field.Contains('{') && !field.Contains('}') || field.TrimStart('+') is ['{', .. var name, '}'] && !name.Contains('{') && !name.Contains('}');

    private static string? Twice(IEnumerable<string?> ids)
    {
        var had = new HashSet<string>(StringComparer.Ordinal);
        foreach (string? id in ids) if (string.IsNullOrWhiteSpace(id) || !had.Add(id)) return id ?? "";
        return null;
    }

    /// <summary>O cartão como o motor o lê, nas pontas de cada deslizante.</summary>
    private static Result<List<object?>> Read(PowerMaker maker, MakerCard card)
    {
        if (string.IsNullOrWhiteSpace(card.Name) || string.IsNullOrWhiteSpace(card.Description) || string.IsNullOrWhiteSpace(card.Icon) || string.IsNullOrWhiteSpace(card.Call))
            return Fail(": Name, Description, Icon e Call são obrigatórios");
        if (card.Effects is not { Count: > 0 } || card.Effects.Any(string.IsNullOrWhiteSpace)) return Fail(".Effects: ao menos um efeito");
        if (card.Effects.Count > MostEffects) return Fail($".Effects: no máximo {MostEffects}");
        if (card.Effects.FirstOrDefault(e => !e.Split(':').All(Whole)) is { } glued) return Fail($".Effects: '{glued}' tem de ter um deslizante só em cada campo, separado por ':'");
        if (card.Mode is not ("Active" or "Passive")) return Fail(".Mode: Active ou Passive");
        if (!(card.Price >= 0) || !double.IsFinite(card.Price)) return Fail(".Price: número de 0 em diante");
        if (card.Matter is { } id && maker.Matters.All(m => m.Id != id)) return Fail($".Matter: '{id}' não existe");
        if (card.Matter is null && card.Effects.Any(e => e.Contains("{materia}", StringComparison.Ordinal))) return Fail(".Matter: falta, e um efeito a usa");
        if (card.Controls is null || Twice(card.Controls.Select(c => c?.Id)) is not null) return Fail(".Controls: lista de deslizantes com ids diferentes");
        if (card.With?.FirstOrDefault(p => p.Key is "Id" or "Source" or "Effects" or "Mode" or "Costs" or "Cast" or "Look").Key is { } mine) return Fail($".With.{mine}: isto o criador preenche");
        if (card.Controls.Count > MostControls) return Fail($".Controls: no máximo {MostControls}");
        foreach (var c in card.Controls)
        {
            string at = $".Controls/{c.Id}";
            if (string.IsNullOrWhiteSpace(c.Name) || c.Unit is null) return Fail($"{at}: Name e Unit são obrigatórios");
            if (!(c.Min >= 0 && c.Min <= c.Start && c.Start <= c.Max && c.Min < c.Max && c.Step > 0 && c.Scale > 0 && double.IsFinite(c.Max * c.Scale) && double.IsFinite(c.Weight)))
                return Fail($"{at}: precisa de 0 ≤ Min ≤ Start ≤ Max, com Step e Scale acima de 0");
            if (!Counted.Contains(c.Measure) && !maker.Measures.ContainsKey(c.Measure ?? "")) return Fail($"{at}.Measure: '{c.Measure}' não existe");
            if (c.Field != "" && (!Fields.Contains(c.Field) || card.Cast is null)) return Fail($"{at}.Field: {string.Join(" ou ", Fields)}, num cartão com Cast");
            if (c.Field == "" && card.Effects.All(e => !e.Contains($"{{{c.Id}}}", StringComparison.Ordinal))) return Fail($"{at}: nenhum efeito usa {{{c.Id}}}");
        }

        var seen = new List<object?>();
        foreach (var end in new Func<MakerControl, double>[] { c => c.Min, c => c.Start, c => c.Max })
        {
            var values = card.Controls.ToDictionary(c => c.Id, end);
            var tokens = maker.Tokens(card, values);
            if (tokens.FirstOrDefault(t => t.Contains('{')) is { } left) return Fail($".Effects: '{left}' cita um deslizante que não existe");
            var power = new JsonObject
            {
                ["Id"] = "x",
                ["Source"] = "x",
                ["Mode"] = card.Mode,
                ["Reliability"] = "Guaranteed",
                ["Effects"] = new JsonArray([.. tokens.Select(t => (JsonNode)t)]),
            };
            foreach (var (key, value) in card.With ?? []) power[key] = value?.DeepClone();
            if (card.Cast?.DeepClone() is JsonObject cast)
            {
                foreach (var c in card.Controls.Where(c => c.Field != "")) cast[c.Field] = (int)Math.Round(values[c.Id] * c.Scale);
                power["Cast"] = cast;
            }
            var read = ExtraordinaryScenarioLoader.Load(PowerParcel.Of(power).ToJsonString());
            if (!read.IsSuccess) return Fail($": {read.Error}");
            seen.Add(read.Value!.Descriptors);
        }

        var matter = maker.Matters.FirstOrDefault(m => m.Id == card.Matter);
        if (Twice((card.Shapes ?? []).Select(s => s?.Id)) is not null) return Fail(".Shapes: ids diferentes");
        if (card.From?.FirstOrDefault(f => !PresentationLoader.Sockets.Contains(f)) is { } from) return Fail($".From: '{from}' não existe");
        foreach (var shape in card.Shapes ?? [])
        {
            string at = $".Shapes/{shape.Id}";
            if (string.IsNullOrWhiteSpace(shape.Name)) return Fail($"{at}.Name: obrigatório");
            if (shape.ScaleBy is { } by && card.Controls.All(c => c.Id != by)) return Fail($"{at}.ScaleBy: '{by}' não é um deslizante");
            var (look, wrong) = Look(shape, matter, card.Camera);
            if (wrong is not null) return Fail($"{at}: {wrong}");
            seen.Add(look);
        }
        return Result<List<object?>>.Ok(seen);

        static Result<List<object?>> Fail(string why) => Result<List<object?>>.Fail(why);
    }

    private static (WorldPresentation? Value, string? Error) Look(MakerShape shape, MakerMatter? matter, JsonObject? camera)
    {
        var one = new JsonObject { ["id"] = "x", ["colors"] = new JsonArray([.. (matter?.Colors ?? White).Select(c => (JsonNode?)c)]) };
        if (shape.Run is { } run) one["form"] = run;
        else
        {
            (one["kind"], one["width"], one["scale"]) = (shape.Kind, shape.Width, shape.Scale);
            if (matter is not null) (one["noise"], one["light"], one["intensity"], one["sound"]) = (matter.Noise, matter.Light, matter.Intensity, matter.Sound?.DeepClone());
            one["camera"] = camera?.DeepClone();
        }
        var read = PresentationLoader.Load(new JsonObject { [PresentationLoader.Block] = new JsonObject { [shape.Run is null ? "effects" : "runs"] = new JsonArray(one) } });
        return (read.IsSuccess ? read.Value : null, read.Error);
    }
}
