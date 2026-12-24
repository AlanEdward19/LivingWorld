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

    /// <summary>As idas de quem saiu tendo em casa uma peça que voa, por pessoa: o vento da saída decide o meio até a chegada. A linha vale até a
    /// saída seguinte.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<AirTrip>? AirTrips { get; set; }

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

    private int AirTripIndex(long npcId)
    {
        int lo = 0, hi = (AirTrips?.Count ?? 0) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = AirTrips![mid].NpcId;
            if (id == npcId) return mid;
            if (id < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal AirTrip? AirTripOf(long npcId) => AirTripIndex(npcId) is >= 0 and var i ? AirTrips![i] : null;

    internal void PutAirTrip(AirTrip trip)
    {
        AirTrips ??= [];
        int i = AirTripIndex(trip.NpcId);
        if (i >= 0) AirTrips[i] = trip; else AirTrips.Insert(~i, trip);
        Version++;
    }

    internal void ForgetAirTrip(long npcId)
    {
        if (AirTripIndex(npcId) is not (>= 0 and var i)) return;
        AirTrips!.RemoveAt(i);
        if (AirTrips.Count == 0) AirTrips = null;
        Version++;
    }

    internal void ForgetAir(long npcId)
    {
        ForgetAirTrip(npcId);
        if (AirMindIndex(npcId) is not (>= 0 and var i)) return;
        AirMinds!.RemoveAt(i);
        if (AirMinds.Count == 0) AirMinds = null;
        Version++;
    }

    private Dictionary<long, List<(CraftedItem Item, Design Design)>>? _flyersByHousehold;

    /// <summary>As peças que voam de uma casa, fora as que estão à venda, na ordem de <see cref="Items"/>; nulo se não há nenhuma. Só memória,
    /// refeita quando as peças mudam: todo trajeto com água pergunta isto, e quase nenhuma casa tem uma.</summary>
    internal List<(CraftedItem Item, Design Design)>? FlyersAt(long householdId)
    {
        if (AirDesigns is not { Count: > 0 }) return null;
        if (_flyersByHousehold is null)
        {
            _flyersByHousehold = [];
            foreach (var item in Items)
            {
                if (item.ForSale || !IsAir(item.DesignId) || FindDesign(item.DesignId) is not { } design) continue;
                if (!_flyersByHousehold.TryGetValue(item.HouseholdId, out var list)) _flyersByHousehold[item.HouseholdId] = list = [];
                list.Add((item, design));
            }
        }
        return _flyersByHousehold.GetValueOrDefault(householdId);
    }

    /// <summary>A peça serve a esta pessoa agora: ela a leva ou, em casa (<paramref name="atHome"/>), ninguém a levou. Sem <paramref name="npcId"/>,
    /// serve à casa.</summary>
    internal bool FlyerServes(CraftedItem item, long? npcId, bool atHome) =>
        !InLeaving(item.Id) && (npcId is not { } who || Holds(who, item.Id) || (atHome && !IsHeld(item.Id)));

    /// <summary>A casa tem uma peça que voa e que não ficou no chão.</summary>
    internal bool HasFlyer(long householdId)
    {
        if (FlyersAt(householdId) is not { } all) return false;
        foreach (var (item, _) in all) if (!InLeaving(item.Id)) return true;
        return false;
    }
}

/// <summary>#178: a saída de quem tem peça que voa: quando e de onde saiu, o vento daquela hora (velocidade negativa = mundo sem tempo do dia) e
/// a primeira peça que ainda não existia.</summary>
public readonly record struct AirTrip(long NpcId, long StartMs, int FromX, int FromY, int WindDecims, int WindFromDeg, long NextItemId);
