using System.Text.Json.Serialization;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — o que se inventou no sandbox (#304).
public sealed partial class WorldState
{
    /// <summary>Quem inventou o quê, quem sabe fazer, os protótipos na bancada e as horas andadas. Nulo sem o bloco <c>Making</c> ou enquanto nada aconteceu: omitido do snapshot e do hash.</summary>
    [Canonical, JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MakingLedger? Makings { get; private set; }

    internal MakingLedger MakingsLedger() => Makings ??= new MakingLedger();

    internal void MakingsChanged() => CanonicalHashCache.MarkPropertyDirty(nameof(Makings));

    internal void RestoreMakings(MakingLedger? ledger)
    {
        Makings = ledger;
        MakingsChanged();
    }

    /// <summary>A peça nova entra no catálogo do mundo: o objeto, a venda, o peso e o desejo de quem sente a falta que ela resolve. O catálogo é trocado inteiro (os índices e as plantas em cache são por
    /// instância); nenhum id é redefinido.</summary>
    internal void AddKind(ObjectDescriptor piece, HomeItem item, HomeHeft heft, PlanGoal wish)
    {
        var catalog = ObjectCatalog!;
        var home = catalog.Home! with { Items = [.. catalog.Home!.Items, item] };
        if (home.Haul is { } haul) home = home with { Haul = haul with { Heft = new Dictionary<string, HomeHeft>(haul.Heft) { [piece.Id] = heft } } };
        var needs = catalog.Needs;
        if (needs?.DayPlan is { Goals: { } goals } plan) needs = needs with { DayPlan = plan with { Goals = goals with { Items = [.. goals.Items, wish] } } };
        ObjectCatalog = catalog with { Objects = [.. catalog.Objects, piece], Home = home, Needs = needs };
        CanonicalHashCache.MarkPropertyDirty(nameof(ObjectCatalog));
    }
}
