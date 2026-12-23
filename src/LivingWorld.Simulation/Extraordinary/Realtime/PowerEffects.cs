using LivingWorld.Domain.Extraordinary;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: os poderes e os efeitos que valem agora para o portador: os dele, os que a forma ativa dá e os da própria
/// forma. Todo leitor de efeito passivo (atributo, gravidade, resistência) lê daqui, então trocar de forma muda todos juntos.</summary>
public static class PowerEffects
{
    public static PowerDescriptor? Find(WorldState world, string powerId)
    {
        var all = world.Extraordinary.Descriptors;
        for (int i = 0; i < all.Count; i++)
            if (string.Equals(all[i].Id, powerId, StringComparison.Ordinal)) return all[i];
        return null;
    }

    /// <summary>A forma ativa, ou nulo.</summary>
    public static PowerFormDescriptor? ActiveForm(WorldState world, ExtraordinaryCarrierState carrier) =>
        carrier.Runtime?.FormId is { } id ? PowerForms.Find(world, carrier, id)?.Form : null;

    /// <summary>O portador tem o poder agora: é dele ou a forma ativa o dá.</summary>
    public static bool Has(WorldState world, ExtraordinaryCarrierState carrier, string powerId) =>
        carrier.PowerIds.Contains(powerId, StringComparer.Ordinal)
        || ActiveForm(world, carrier)?.Powers.Contains(powerId, StringComparer.Ordinal) == true;

    /// <summary>Os descritores que valem agora, em ordem de id.</summary>
    public static IReadOnlyList<PowerDescriptor> Powers(WorldState world, ExtraordinaryCarrierState carrier)
    {
        var granted = ActiveForm(world, carrier)?.Powers;
        var list = new List<PowerDescriptor>();
        foreach (var descriptor in world.Extraordinary.Descriptors)
            if (carrier.PowerIds.Contains(descriptor.Id, StringComparer.Ordinal)
                || granted?.Contains(descriptor.Id, StringComparer.Ordinal) == true) list.Add(descriptor);
        list.Sort(static (a, b) => string.CompareOrdinal(a.Id, b.Id));
        return list;
    }

    /// <summary>Os tokens de efeito que valem agora: os dos poderes, em ordem de id, e por último os da forma ativa.</summary>
    public static IEnumerable<string> Of(WorldState world, ExtraordinaryCarrierState carrier)
    {
        if (carrier.Runtime?.WeakenedBy is not null) yield break; // o que o enfraquece cala tudo que age sozinho
        foreach (var descriptor in Powers(world, carrier))
            foreach (string effect in descriptor.Effects) yield return effect;
        if (ActiveForm(world, carrier) is not { } form) yield break;
        foreach (string effect in form.Effects) yield return effect;
    }
}
