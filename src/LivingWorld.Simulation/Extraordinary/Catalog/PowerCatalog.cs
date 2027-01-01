using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>De onde vêm poderes: os blocos de um pacote.</summary>
public sealed record PowerSource(string Id, string Name, JsonObject Blocks);

/// <summary>Um poder do catálogo, pronto para a tela: o que faz, quanto custa e o que o enfraquece já em frases. <see cref="Kind"/>: <c>world</c>, <c>pack</c> ou
/// <c>own</c> (criado pelo jogador). <see cref="Brings"/>: o que vem junto com ele, se o corpo não tiver ("" = nada). <see cref="Type"/> e
/// <see cref="Icon"/> saem do efeito principal; <see cref="Find"/>: as palavras de quem procura por qualquer efeito dele. <see cref="Facts"/>: os números que decidem,
/// lidos da definição. <see cref="SameAs"/>: o poder que se oferece no lugar deste, que faz quase o mesmo ("" = é este mesmo).</summary>
public sealed record PowerCatalogEntry(
    string Id, string Name, string Description, string Kind, string From, bool Passive, IReadOnlyList<string> Does, IReadOnlyList<string> Costs,
    IReadOnlyList<string> WeakTo, IReadOnlyList<string> Origins, bool Inherits, string Brings,
    string Type, string Icon, IReadOnlyList<string> Find, IReadOnlyList<PowerFact> Facts, string SameAs)
{
    /// <summary>#1435: usar este poder ensina, então ele tem nível de domínio; o que age sozinho não tem.</summary>
    public bool Trains { get; init; }

    /// <summary>O que o mundo precisa receber para ter este poder; nulo se já o tem.</summary>
    [JsonIgnore] public JsonObject? Parcel { get; init; }
}

/// <summary>#1368: todos os poderes que se pode dar neste mundo, numa lista só: os dele, os dos pacotes e os que o jogador criou. Só lê; a definição de cada um
/// continua onde está. O mesmo id conta uma vez: vale a do mundo, depois a do pacote.</summary>
public static class PowerCatalog
{
    public const string World = "world", Pack = "pack", Own = "own";

    /// <param name="skipped">Recebe o que não deu para ler, com o motivo: um poder mal escrito não derruba os outros.</param>
    public static IReadOnlyList<PowerCatalogEntry> Build(WorldState world, IEnumerable<PowerSource> packs, IEnumerable<JsonObject> own, ICollection<string>? skipped = null)
    {
        var data = PowerCatalogData.Embedded;
        var entries = new List<PowerCatalogEntry>();
        var taken = new HashSet<string>(data.Reserves.Select(r => r.Id), StringComparer.Ordinal); // o que vem junto não se escolhe
        if (world.Extraordinary.Enabled)
            foreach (var power in world.Extraordinary.Descriptors)
                Add(power, World, world.Name ?? "", world.Extraordinary.InheritanceRules, null);
        foreach (var pack in packs)
        {
            var here = new HashSet<string>(StringComparer.Ordinal);
            if (pack.Blocks["Extraordinary"] is { } extra && (extra is not JsonObject || extra["Descriptors"] is not (null or JsonArray))) skipped?.Add($"{pack.Name}: a parte dos poderes não é uma lista; nenhum foi lido");
            foreach (var item in (pack.Blocks["Extraordinary"] as JsonObject)?["Descriptors"] as JsonArray ?? [])
                if (PowerParcel.IdOf(item) is not { } id) skipped?.Add($"{pack.Name}: um poder sem nome escrito como texto");
                else if (!here.Add(id)) skipped?.Add($"{pack.Name}: '{id}' aparece duas vezes; vale o primeiro");
                else FromParcel(id, Pack, pack.Name, () => PowerParcel.Cut(pack.Blocks, id, data.NearTownCells)!);
        }
        foreach (var block in own)
            if (PowerParcel.IdOf(block) is { } id) FromParcel(id, Own, "", () => PowerParcel.Of(block));
        return [.. entries.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal)];

        void FromParcel(string id, string kind, string from, Func<JsonObject> cut)
        {
            if (taken.Contains(id)) return;
            string? why;
            try
            {
                var parcel = cut();
                var read = PowerParcel.Read(parcel);
                why = read.IsSuccess ? PowerParcel.Problem(parcel) : read.Error;
                if (why is null && read.Value!.Descriptors.FirstOrDefault(d => d.Id == id) is { } power) Add(power, kind, from, read.Value.InheritanceRules, parcel);
            }
            catch (Exception e) when (e is InvalidOperationException or FormatException or ArgumentException or System.Text.Json.JsonException) // um campo com o tipo trocado
            {
                why = e.Message;
            }
            if (why is not null) skipped?.Add($"{(from.Length > 0 ? from + ": " : "")}'{id}': {why}");
        }

        void Add(PowerDescriptor power, string kind, string from, PowerInheritanceRules? rules, JsonObject? parcel)
        {
            if (data.ComesAlong(power.Id) || !taken.Add(power.Id)) return;
            var label = data.Label(power.Id);
            var sorts = data.SortsOf(power);
            entries.Add(new PowerCatalogEntry(
                power.Id, label?.Name ?? power.Name ?? Title(power.Id), label?.Description ?? power.Source, kind, from, power.Mode == "Passive",
                Lines(power.Effects), [.. power.Breath is null ? [] : Lines(["breath"]), .. Lines(power.Costs)], [.. power.IntrinsicVulnerabilities.Select(v => data.NameOf(PowerCatalogData.Head(v))).Distinct()],
                label?.Origins ?? [.. data.Origins.Select(o => o.Id)], rules?.PerPower?.GetValueOrDefault(power.Id) is { Penetrance: > 0 },
                string.Join(", ", data.Along([power], [power]).Select(r => (string?)r["Name"])),
                sorts.Count > 0 ? sorts[0].Type : PowerCatalogData.NoType, sorts.Count > 0 ? sorts[0].Icon : "", [.. sorts.SelectMany(s => s.Find).Distinct()],
                data.FactsOf(power, id => world.Presentation?.Forms.FirstOrDefault(f => f.Id == id)?.Name ?? FormName(parcel, id)), label?.SameAs ?? "")
            { Parcel = parcel, Trains = PowerMastery.Teaches(power) });
        }

        IReadOnlyList<string> Lines(IReadOnlyList<string> tokens) => [.. tokens.Select(data.Say).Where(t => t.Length > 0)];
    }

    /// <summary>O nome que o recorte dá à forma, na aparência que vem com ele.</summary>
    private static string? FormName(JsonObject? parcel, string id) =>
        ((parcel?["Presentation"] as JsonObject)?["forms"] as JsonArray)?.FirstOrDefault(f => (string?)f?["id"] == id)?["name"]?.GetValue<string>();

    /// <summary>O nome de um poder que este mundo pode não conhecer.</summary>
    internal static string NameOf(string id) => PowerCatalogData.Embedded.Label(id)?.Name ?? Title(id);

    private static string Title(string id)
    {
        string text = id.Replace('-', ' ');
        return text.Length == 0 ? id : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
