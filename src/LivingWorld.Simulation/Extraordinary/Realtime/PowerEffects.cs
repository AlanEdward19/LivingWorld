using System.Runtime.CompilerServices;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: os poderes e os efeitos que valem agora para o portador: os dele, os que a forma ativa dá e os da própria
/// forma. Todo leitor de efeito passivo (atributo, gravidade, resistência) lê daqui, então trocar de forma muda todos juntos.
/// O que sai do dado é montado uma vez por lista de poderes e forma: ler não aloca.</summary>
public static class PowerEffects
{
    /// <summary>O que vale para uma lista de poderes com uma forma, neste catálogo. Derivado do dado, fora do estado.</summary>
    private sealed record Sheet(IReadOnlyList<PowerDescriptor> Catalog, PowerFormDescriptor? Form, PowerDescriptor[] Powers, string[] Effects, string[] Weaknesses);

    private static readonly ConditionalWeakTable<IReadOnlyList<string>, Sheet> Sheets = [];

    public static PowerDescriptor? Find(WorldState world, string powerId)
    {
        var all = world.Extraordinary.Descriptors;
        for (int i = 0; i < all.Count; i++)
            if (string.Equals(all[i].Id, powerId, StringComparison.Ordinal)) return all[i];
        return null;
    }

    private static bool Lists(IReadOnlyList<string>? ids, string id)
    {
        for (int i = 0; ids is not null && i < ids.Count; i++)
            if (string.Equals(ids[i], id, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>A forma ativa, ou nulo.</summary>
    public static PowerFormDescriptor? ActiveForm(WorldState world, ExtraordinaryCarrierState carrier)
    {
        if (carrier.Runtime?.FormId is not { } id) return null;
        for (int i = 0; i < carrier.PowerIds.Count; i++)
            if (Find(world, carrier.PowerIds[i]) is { Forms: { } forms })
                for (int f = 0; f < forms.Count; f++)
                    if (string.Equals(forms[f].Id, id, StringComparison.Ordinal)) return forms[f];
        return null;
    }

    /// <summary>O portador tem o poder agora: é dele ou a forma ativa o dá.</summary>
    public static bool Has(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        Lists(carrier.PowerIds, powerId) || Lists(ActiveForm(world, carrier)?.Powers, powerId);

    private static Sheet SheetOf(WorldState world, ExtraordinaryCarrierState carrier)
    {
        var form = ActiveForm(world, carrier);
        var catalog = world.Extraordinary.Descriptors;
        if (Sheets.TryGetValue(carrier.PowerIds, out var had) && ReferenceEquals(had.Catalog, catalog) && ReferenceEquals(had.Form, form)) return had;
        return Build(catalog, carrier.PowerIds, form); // à parte: a captura dos lambdas alocaria também na leitura
    }

    private static Sheet Build(IReadOnlyList<PowerDescriptor> catalog, IReadOnlyList<string> ids, PowerFormDescriptor? form)
    {
        var powers = catalog.Where(d => Lists(ids, d.Id) || Lists(form?.Powers, d.Id)).OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
        var sheet = new Sheet(catalog, form, powers, [.. powers.SelectMany(p => p.Effects), .. form?.Effects ?? []],
            powers.SelectMany(p => p.IntrinsicVulnerabilities)
                .Select(v => ExtraordinaryMechanicSupport.TryParseVulnerability(v, out string type, out _) ? type : v)
                .Distinct(StringComparer.Ordinal).ToArray());
        Sheets.AddOrUpdate(ids, sheet);
        return sheet;
    }

    /// <summary>Os descritores que valem agora, em ordem de id.</summary>
    public static PowerDescriptor[] Powers(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Powers;

    /// <summary>Os tokens de efeito que valem agora: os dos poderes, em ordem de id, e por último os da forma ativa. O que enfraquece o portador
    /// cala tudo que age sozinho.</summary>
    public static string[] Of(WorldState world, ExtraordinaryCarrierState carrier) =>
        carrier.Runtime?.WeakenedBy is not null ? [] : SheetOf(world, carrier).Effects;

    /// <summary>Os tipos a que o portador é vulnerável agora.</summary>
    internal static string[] Weaknesses(WorldState world, ExtraordinaryCarrierState carrier) => SheetOf(world, carrier).Weaknesses;
}
