using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Invention;

/// <summary>Peso (g) que a pessoa traz e que já está na conta de outro lugar (a compra entra na despensa na banca): só pesa no passo e no
/// desgaste, até ela chegar em casa (#179).</summary>
public readonly record struct TripLoad(long NpcId, long Grams);

/// <summary>O que alguém sabe de lidar com animal de tração (‰, #179).</summary>
public readonly record struct Drover(long NpcId, short SkillPm);

/// <summary>Capim em pé no pasto comum de uma cidade (kg de matéria seca, #179).</summary>
public readonly record struct Pasture(CityId City, long Kg);

/// <summary>Uma encomenda de insumo entre oficinas (#179): do que, quanto falta trazer, de quem (<see cref="From"/>), para que oficina
/// (<see cref="To"/>; -1 = o depósito da cidade), o empregado que traz, se já pegou a carga desta ida e quando andou pela última vez.</summary>
public readonly record struct FreightOrder(long Id, int ResourceId, long Units, long From, long To, CityId City, long CarrierId, bool Loaded, long Tick);

// #179: rebanho de tração, peso da compra na volta, saber de lidar com animal, pasto e frete. Tudo nulo enquanto a regra não liga: o
// snapshot antigo abre igual.
public sealed partial class InventionLedger
{
    /// <summary>O rebanho, em ordem de id; nulo até a primeira virada de mês com a regra ligada.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DraftAnimal>? Herd { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long LastAnimalId { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<TripLoad>? TripLoads { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Drover>? Drovers { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Pasture>? Pastures { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<FreightOrder>? FreightOrders { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long LastFreightId { get; set; }

    private Dictionary<long, List<int>>? _herdByHousehold;
    private HashSet<long>? _leaders;
    private Dictionary<int, PullProfile>? _pull;

    internal void TouchHerd()
    {
        _herdByHousehold = null;
        _leaders = null;
        Version++;
    }

    /// <summary>A pessoa leva um animal ou traz peso de compra (uma consulta; o caso comum é não).</summary>
    internal bool Leads(long npcId)
    {
        if (Herd is not { Count: > 0 } && TripLoads is not { Count: > 0 }) return false;
        if (_leaders is null)
        {
            _leaders = [];
            if (Herd is not null) foreach (var a in Herd) if (a.HolderId >= 0) _leaders.Add(a.HolderId);
            if (TripLoads is not null) foreach (var l in TripLoads) _leaders.Add(l.NpcId);
        }
        return _leaders.Contains(npcId);
    }

    /// <summary>Os índices no rebanho dos animais da casa (nulo = nenhum).</summary>
    internal List<int>? HerdOf(long householdId)
    {
        if (Herd is not { Count: > 0 } herd) return null;
        if (_herdByHousehold is null)
        {
            _herdByHousehold = [];
            for (int i = 0; i < herd.Count; i++)
            {
                if (!_herdByHousehold.TryGetValue(herd[i].HouseholdId, out var list)) _herdByHousehold[herd[i].HouseholdId] = list = [];
                list.Add(i);
            }
        }
        return _herdByHousehold.GetValueOrDefault(householdId);
    }

    internal DraftAnimal? LedBy(long npcId)
    {
        if (!Leads(npcId) || Herd is null) return null;
        foreach (var a in Herd) if (a.HolderId == npcId) return a;
        return null;
    }

    internal long TripGrams(long npcId)
    {
        if (TripLoads is not { Count: > 0 } loads) return 0;
        foreach (var l in loads) if (l.NpcId == npcId) return l.Grams;
        return 0;
    }

    internal void AddTripGrams(long npcId, long grams)
    {
        if (grams <= 0) return;
        TripLoads ??= [];
        int i = 0;
        while (i < TripLoads.Count && TripLoads[i].NpcId < npcId) i++;
        if (i < TripLoads.Count && TripLoads[i].NpcId == npcId) TripLoads[i] = new TripLoad(npcId, TripLoads[i].Grams + grams);
        else TripLoads.Insert(i, new TripLoad(npcId, grams));
        _leaders?.Add(npcId); // o índice segue a mudança: refazê-lo a cada compra custava mais que a compra
        Version++;
    }

    internal void Lead(long npcId, long animalId)
    {
        int i = Herd!.FindIndex(a => a.Id == animalId);
        if (i < 0) return;
        Herd[i] = Herd[i] with { HolderId = npcId };
        _leaders = null; // quem o conduzia antes pode ter ficado sem nada
        Version++;
    }

    /// <summary>Em casa (ou morto): o animal volta ao curral e o peso da compra sai das costas.</summary>
    internal void Unlead(long npcId)
    {
        if (!Leads(npcId)) return;
        if (Herd is not null)
            for (int i = 0; i < Herd.Count; i++) if (Herd[i].HolderId == npcId) Herd[i] = Herd[i] with { HolderId = -1 };
        for (int i = (TripLoads?.Count ?? 0) - 1; i >= 0; i--) if (TripLoads![i].NpcId == npcId) TripLoads.RemoveAt(i); // sem função anônima: ela alocaria a cada chegada
        if (TripLoads is { Count: 0 }) TripLoads = null;
        _leaders?.Remove(npcId);
        Version++;
    }

    internal int DroverSkill(long npcId)
    {
        if (Drovers is null) return 0;
        foreach (var d in Drovers) if (d.NpcId == npcId) return d.SkillPm;
        return 0;
    }

    internal void PutDrover(long npcId, int skillPm)
    {
        Drovers ??= [];
        int i = 0;
        while (i < Drovers.Count && Drovers[i].NpcId < npcId) i++;
        var row = new Drover(npcId, (short)Math.Clamp(skillPm, 0, 1000));
        if (i < Drovers.Count && Drovers[i].NpcId == npcId) Drovers[i] = row; else Drovers.Insert(i, row);
        Version++;
    }

    /// <summary>A peça para quem a puxa, medida uma vez por design (volátil: recomputável).</summary>
    internal PullProfile PullOf(Design design, InventionRules rules)
    {
        _pull ??= [];
        if (!_pull.TryGetValue(design.Id, out var p)) _pull[design.Id] = p = PhysicsEvaluator.Pull(design.Parts, rules);
        return p;
    }

    /// <summary>Os veículos em uso da casa que esta pessoa pode levar: o que já puxa ou, em casa, os que ninguém levou.</summary>
    internal List<(CraftedItem Item, PullProfile Pull)> VehiclesFor(long npcId, long householdId, InventionRules rules, bool atHome)
    {
        var found = new List<(CraftedItem, PullProfile)>();
        if (!BestHauler(householdId, rules).Exists && HeldItemsOf(npcId).Count == 0) return found;
        foreach (var item in Items)
        {
            if (item.ForSale || FunctionOf(item.DesignId) != 2 || FindDesign(item.DesignId) is not { } design) continue;
            bool mine = Holds(npcId, item.Id);
            if (!mine && (!atHome || item.HouseholdId != householdId || OutOfHouse(item.Id))) continue;
            if (PullOf(design, rules) is { Works: true } pull) found.Add((item, pull));
        }
        return found;
    }

    /// <summary>Gasta a vida de uma peça em <paramref name="ticks"/> (ou a devolve, negativo).</summary>
    internal void Wear(long itemId, long ticks)
    {
        int i = Items.FindIndex(x => x.Id == itemId);
        if (i < 0 || ticks == 0) return;
        Items[i] = Items[i] with { ExpiresTick = Items[i].ExpiresTick - ticks };
        Version++;
    }
}
