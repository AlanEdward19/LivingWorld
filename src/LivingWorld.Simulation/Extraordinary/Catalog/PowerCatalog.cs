using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Catalog;

/// <summary>De onde vêm poderes: os blocos de um pacote.</summary>
public sealed record PowerSource(string Id, string Name, JsonObject Blocks);

/// <summary>Um poder do catálogo, pronto para a tela: o que faz, quanto custa e o que o enfraquece já em frases. <see cref="Kind"/>: <c>world</c>, <c>pack</c> ou
/// <c>own</c> (criado pelo jogador). <see cref="Brings"/>: o nome da reserva que vem junto se o corpo não tiver outra.</summary>
public sealed record PowerCatalogEntry(
    string Id, string Name, string Description, string Kind, string From, bool Passive, IReadOnlyList<string> Does, IReadOnlyList<string> Costs,
    IReadOnlyList<string> WeakTo, IReadOnlyList<string> Origins, bool Inherits,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Brings)
{
    /// <summary>O que o mundo precisa receber para ter este poder; nulo se já o tem.</summary>
    [JsonIgnore] public JsonObject? Parcel { get; init; }
}

/// <summary>#1368: todos os poderes que se pode dar neste mundo, numa lista só: os dele, os dos pacotes e os que o jogador criou. Só lê; a definição de cada um
/// continua onde está. O mesmo id conta uma vez: vale a do mundo, depois a do pacote.</summary>
public static class PowerCatalog
{
    public const string World = "world", Pack = "pack", Own = "own";

    public static IReadOnlyList<PowerCatalogEntry> Build(WorldState world, IEnumerable<PowerSource> packs, IEnumerable<JsonObject> own)
    {
        var data = PowerCatalogData.Embedded;
        var entries = new List<PowerCatalogEntry>();
        var taken = new HashSet<string>(data.Reserves.Select(r => r.Id), StringComparer.Ordinal); // a reserva vem sozinha, não se escolhe
        if (world.Extraordinary.Enabled)
            foreach (var power in world.Extraordinary.Descriptors)
                Add(power, World, world.Name ?? "", world.Extraordinary.InheritanceRules, null);
        foreach (var pack in packs)
            foreach (var item in (pack.Blocks["Extraordinary"] as JsonObject)?["Descriptors"] as JsonArray ?? [])
                if ((string?)item?["Id"] is { } id && !taken.Contains(id) && PowerParcel.Cut(pack.Blocks, id, data.NearTownCells) is { } parcel) FromParcel(id, Pack, pack.Name, parcel);
        foreach (var block in own)
            if ((string?)block["Id"] is { } id && !taken.Contains(id)) FromParcel(id, Own, "", PowerParcel.Of(block));
        return [.. entries.OrderBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Id, StringComparer.Ordinal)];

        void FromParcel(string id, string kind, string from, JsonObject parcel)
        {
            var read = PowerParcel.Read(parcel);
            if (read.IsSuccess && read.Value!.Descriptors.FirstOrDefault(d => d.Id == id) is { } power) Add(power, kind, from, read.Value.InheritanceRules, parcel);
        }

        void Add(PowerDescriptor power, string kind, string from, PowerInheritanceRules? rules, JsonObject? parcel)
        {
            if (!taken.Add(power.Id)) return;
            var label = data.Label(power.Id);
            double needs = PowerCatalogData.EnergyNeeded(power);
            entries.Add(new PowerCatalogEntry(
                power.Id, label?.Name ?? power.Name ?? Title(power.Id), label?.Description ?? power.Source, kind, from, power.Mode == "Passive",
                Lines(power.Effects), Lines(power.Costs), [.. power.IntrinsicVulnerabilities.Select(v => data.NameOf(PowerCatalogData.Head(v))).Distinct()],
                label?.Origins ?? [.. data.Origins.Select(o => o.Id)], rules?.PerPower?.GetValueOrDefault(power.Id) is { Penetrance: > 0 },
                needs > (power.Energy?.Max ?? 0) && data.ReserveFor(power) is { } reserve ? (string?)reserve.Power["Name"] : null)
            { Parcel = parcel });
        }

        IReadOnlyList<string> Lines(IReadOnlyList<string> tokens) => [.. tokens.Select(data.Say).Where(t => t.Length > 0)];
    }

    private static string Title(string id)
    {
        string text = id.Replace('-', ' ');
        return text.Length == 0 ? id : char.ToUpperInvariant(text[0]) + text[1..];
    }
}
