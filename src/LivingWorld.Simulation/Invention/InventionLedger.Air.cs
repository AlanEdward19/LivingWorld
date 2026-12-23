using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;

namespace LivingWorld.Simulation.Invention;

/// <summary>O livro do que voa (#178): os designs concebidos para ir pelo ar e a ideia de ar de cada pessoa. Nulos enquanto vazios: o
/// snapshot só ganha o campo quando alguém pensa em ir por cima.</summary>
public sealed partial class InventionLedger
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? AirDesigns { get; set; }

    /// <summary>A ideia de ar de quem perde tempo na água, por id: o que já tentou, como falhou e a água mais larga que cruzou
    /// (<see cref="InventionMind.NeedMl"/>, aqui em metros).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<InventionMind>? AirMinds { get; set; }

    private readonly Dictionary<int, Flight> _flight = [];

    internal bool IsAir(int designId) => AirDesigns is { Count: > 0 } air && air.BinarySearch(designId) >= 0;

    internal void MarkAirDesign(int designId)
    {
        AirDesigns ??= [];
        int i = AirDesigns.BinarySearch(designId);
        if (i >= 0) return;
        AirDesigns.Insert(~i, designId);
        Touch();
    }

    /// <summary>No ar, medido com a natureza, memorizado por id (volátil: recomputável).</summary>
    internal Flight FlightOf(Design design, InventionRules rules)
    {
        if (!_flight.TryGetValue(design.Id, out var f)) _flight[design.Id] = f = PhysicsEvaluator.Fly(design.Parts, rules, rules.AllMaterials);
        return f;
    }

    private int AirMindIndex(long npcId)
    {
        int lo = 0, hi = (AirMinds?.Count ?? 0) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = AirMinds![mid].NpcId;
            if (id == npcId) return mid;
            if (id < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal InventionMind? AirMindOf(long npcId) => AirMindIndex(npcId) is >= 0 and var i ? AirMinds![i] : null;

    internal void PutAirMind(InventionMind mind)
    {
        AirMinds ??= [];
        int i = AirMindIndex(mind.NpcId);
        if (i >= 0) AirMinds[i] = mind; else AirMinds.Insert(~i, mind);
        Version++;
    }

    internal void ForgetAir(long npcId)
    {
        if (AirMindIndex(npcId) is not (>= 0 and var i)) return;
        AirMinds!.RemoveAt(i);
        if (AirMinds.Count == 0) AirMinds = null;
        Version++;
    }

    /// <summary>As peças de ar que esta pessoa pode usar agora: as que ela leva e, em casa (<paramref name="atHome"/>), as que ninguém levou.
    /// Sem <paramref name="npcId"/>, as da casa.</summary>
    internal IEnumerable<(CraftedItem Item, Design Design)> FlyersOf(long? npcId, long householdId, bool atHome)
    {
        if (AirDesigns is not { Count: > 0 }) yield break;
        foreach (var item in Items)
        {
            if (item.HouseholdId != householdId || item.ForSale || !IsAir(item.DesignId) || InLeaving(item.Id)) continue;
            if (npcId is { } who && !Holds(who, item.Id) && (!atHome || IsHeld(item.Id))) continue;
            if (FindDesign(item.DesignId) is { } design) yield return (item, design);
        }
    }
}
