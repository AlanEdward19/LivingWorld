using System.Text.Json.Serialization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Economy.Relief;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o socorro na carestia (#191): as regras do cenário, as cozinhas abertas e as casas socorridas há pouco.
public sealed partial class WorldState
{
    private DearthLedger? _dearth;

    /// <summary>As regras do socorro. Nulo = o mundo de antes, com o mesmo hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DearthRules? DearthRules { get; private set; }

    /// <summary>As cozinhas abertas e as casas socorridas. Nulo em ano normal.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DearthLedger? Dearth => _dearth is { IsEmpty: false } ? _dearth : null;

    internal DearthLedger DearthBook => _dearth ??= new DearthLedger();

    /// <summary>Contagens do socorro para os relatórios: refeições servidas, refeições levadas para casa, casas distintas no dia. Fora do hash.</summary>
    [Volatile, JsonIgnore] public long DearthMealsServed { get; internal set; }
    [Volatile, JsonIgnore] public long DearthMealsTakenHome { get; internal set; }

    /// <summary>Liga (ou desliga, com nulo) o socorro neste mundo; <paramref name="ledger"/> vem do snapshot.</summary>
    public void UseDearth(DearthRules? rules, DearthLedger? ledger = null)
    {
        DearthRules = rules is { Any: true } ? rules : null;
        _dearth = ledger;
        CanonicalHashCache.MarkPropertyDirty(nameof(DearthRules));
        CanonicalHashCache.MarkPropertyDirty(nameof(Dearth));
    }
}
