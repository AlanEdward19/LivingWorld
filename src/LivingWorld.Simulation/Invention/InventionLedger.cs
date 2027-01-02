using System.Text.Json.Serialization;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Invention;

/// <summary>Estado de quem quer resolver a água (AD-141): frustração vivida em minutos perdidos (com o tick da última conta, decai por
/// mês), até quando está ocupado num protótipo ou numa construção, tentativas e falhas, a última falha e o protótipo que falhou
/// (de onde a próxima tentativa parte) e o material em que deixou de confiar (o que a falha ensinou).</summary>
/// <see cref="SeenDesignId"/>: a peça de outra casa que a pessoa viu em uso (AD-143), de onde vem a cópia; 0 = nenhuma.
/// <see cref="NeedsClosed"/> (#176): perdeu o que derramou no caminho ou estragou na despensa: precisa do que fecha.
/// <see cref="NeedMl"/> e <see cref="NeedsLiquid"/> (só no problema de carregar, AD-147): o volume que faltou levar e se era líquido.
public readonly record struct InventionMind(
    long NpcId, int FrustrationMinutes, long BusyUntilTick, int Attempts, int Failures, FailureMode LastFailure,
    string? LastTried, int DistrustedMaterial, int SeenDesignId = 0, int NeedMl = 0, bool NeedsLiquid = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    bool NeedsClosed = false);

/// <summary>Tudo o que a invenção guarda no mundo (canônico, ADR-0014): designs vivos em ordem de nascimento, lápides, quem sabe o
/// quê (ordenado por pessoa e design), instâncias e as mentes ocupadas com o problema (ordenadas por pessoa). Sem nada no tick 0:
/// o cenário não tem bloco de designs. Os índices são derivados e reconstruídos ao mudar.</summary>
public sealed partial class InventionLedger
{
    public List<Design> Designs { get; init; } = [];
    public List<DesignTombstone> Tombstones { get; init; } = [];
    public List<KnownDesign> Known { get; init; } = [];
    public List<CraftedItem> Items { get; init; } = [];
    public List<InventionMind> Minds { get; init; } = [];
    public long NextItemId { get; set; } = 1;

    /// <summary>Material guardado por casa (ordenado por casa e material), encomendas na oficina (por pessoa), quem quis comprar
    /// no mês (por casa), a demanda do mês passado e o peixe por cidade (AD-143).</summary>
    public List<HouseholdMaterial> Stored { get; init; } = [];
    public List<DesignOrder> Orders { get; init; } = [];
    public List<DesignWant> Wants { get; init; } = [];
    public List<DesignDemand> Demand { get; init; } = [];
    public List<FishStock> Fish { get; init; } = [];

    /// <summary>#176: o que a natureza em volta de cada cidade ainda tem de cada material; nulo até a primeira colheita.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<MaterialStock>? Nature { get; set; }

    /// <summary>O que cada pessoa leva consigo (por pessoa e recurso) e as mentes ocupadas com o problema de carregar: frustração
    /// de quem teve a compra cortada pelo que cabe nos braços ou ficou com sede ou fome longe de casa (AD-147, por pessoa).</summary>
    public List<CarriedLoad> Carried { get; init; } = [];
    public List<InventionMind> CarryMinds { get; init; } = [];

    /// <summary>O recipiente que cada pessoa levou consigo (AD-157, ordenado por pessoa): é dela até voltar para casa. Nulo enquanto
    /// ninguém levou nada: o snapshot antigo abre igual e o mundo com a carga desligada não ganha o campo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<HeldItem>? Held { get => _held; set { _held = value; _entriesByNpc = null; } }

    private List<HeldItem>? _held;

    /// <summary>AD-167: quantas linhas (carga e recipiente) cada pessoa tem, para a pergunta de toda decisão "leva alguma coisa?" sem
    /// duas buscas binárias. Só memória: montada na primeira pergunta a partir das listas e mantida por <see cref="Carry"/> e
    /// <see cref="Hold"/>, as únicas que as mudam.</summary>
    private Dictionary<long, int>? _entriesByNpc;

    internal bool CarriesOrHolds(long npcId)
    {
        if (Carried.Count == 0 && _held is not { Count: > 0 }) return false;
        return (_entriesByNpc ??= BuildEntries()).ContainsKey(npcId);
    }

    private Dictionary<long, int> BuildEntries()
    {
        var map = new Dictionary<long, int>();
        foreach (var load in Carried) map[load.NpcId] = map.GetValueOrDefault(load.NpcId) + 1;
        if (_held is not null) foreach (var held in _held) map[held.NpcId] = map.GetValueOrDefault(held.NpcId) + 1;
        return map;
    }

    private void CountEntry(long npcId, int delta)
    {
        if (_entriesByNpc is not { } map) return;
        int now = map.GetValueOrDefault(npcId) + delta;
        if (now <= 0) map.Remove(npcId); else map[npcId] = now;
    }

    /// <summary>Casas cuja última compra a carga cortou (AD-157b, ordenadas): o resto ficou na banca e a casa volta por ele. Nulo
    /// enquanto nenhuma: o snapshot antigo abre igual.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<long>? LeftAtMarket { get; set; }

    internal bool IsLeftAtMarket(long householdId) => LeftAtMarket is { Count: > 0 } left && left.BinarySearch(householdId) >= 0;

    /// <summary>AD-182 (08c item 147): quanto ficou na banca, por casa e recurso (ordenado). Nulo enquanto nada: o snapshot antigo
    /// abre igual, e a marca antiga sem unidades volta como antes (pela meta).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LeftAtMarketUnits>? LeftAtMarketQuantities { get; set; }

    /// <summary>Unidades de <paramref name="resourceId"/> que a casa deixou na banca na última compra (0 = nada guardado).</summary>
    internal long LeftUnitsAtMarket(long householdId, int resourceId)
    {
        if (LeftAtMarketQuantities is not { Count: > 0 } list) return 0;
        foreach (var e in list) if (e.HouseholdId == householdId && e.ResourceId == resourceId) return e.Units;
        return 0;
    }

    /// <summary>Guarda (ou apaga, com 0) o que a casa deixou de <paramref name="resourceId"/> na banca.</summary>
    internal void SetLeftUnitsAtMarket(long householdId, int resourceId, long units)
    {
        if (units <= 0 && LeftAtMarketQuantities is not { Count: > 0 }) return;
        LeftAtMarketQuantities ??= [];
        var list = LeftAtMarketQuantities;
        int i = 0;
        while (i < list.Count && (list[i].HouseholdId < householdId || (list[i].HouseholdId == householdId && list[i].ResourceId < resourceId))) i++;
        bool found = i < list.Count && list[i].HouseholdId == householdId && list[i].ResourceId == resourceId;
        if (units <= 0) { if (found) list.RemoveAt(i); else { if (list.Count == 0) LeftAtMarketQuantities = null; return; } }
        else if (found) { if (list[i].Units == units) return; list[i] = new LeftAtMarketUnits(householdId, resourceId, units); }
        else list.Insert(i, new LeftAtMarketUnits(householdId, resourceId, units));
        if (list.Count == 0) LeftAtMarketQuantities = null;
        Version++;
    }

    internal void LeaveAtMarket(long householdId, bool left)
    {
        if (!left && LeftAtMarketQuantities is { Count: > 0 } quantities)
            for (int q = quantities.Count - 1; q >= 0; q--)
                if (quantities[q].HouseholdId == householdId) SetLeftUnitsAtMarket(householdId, quantities[q].ResourceId, 0);
        if (!left && LeftAtMarket is not { Count: > 0 }) return;
        LeftAtMarket ??= [];
        int i = LeftAtMarket.BinarySearch(householdId);
        if (left && i < 0) LeftAtMarket.Insert(~i, householdId);
        else if (!left && i >= 0) LeftAtMarket.RemoveAt(i);
        else return;
        if (LeftAtMarket.Count == 0) LeftAtMarket = null;
        Version++;
    }

    /// <summary>Espólios no chão (AD-168, ordenados por id) e as unidades de cada um (por espólio e recurso). Nulos enquanto nenhum:
    /// o snapshot antigo abre igual. <see cref="LastLeavingId"/>: o último id dado (0 = nenhum ainda, fora do snapshot).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Leaving>? Leavings { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LeftLoad>? LeftLoads { get; set; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long LastLeavingId { get; set; }

    /// <summary>#196: protótipos em andamento na bancada (ordenados por pessoa). Nulo enquanto nenhum: o snapshot antigo abre igual.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<PrototypeWork>? Prototypes { get; set; }

    /// <summary>#1556: somente maquetes concluídas, mantidas até a expiração. Nulo quando não há nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<BuiltTransportModel>? TransportModels { get; set; }

    internal void TouchPrototypes() => Version++;
    /// <summary>#187: recados, códigos e quem espera. Nulo até o primeiro recado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SignalLedger? Signals { get; set; }

    /// <summary>AD-185: quem saiu para buscar água (ordenado por pessoa): a casa, a fonte, quando saiu e se já volta carregado. Nulo
    /// enquanto ninguém foi: o snapshot antigo abre igual.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<LivingWorld.Simulation.Economy.Supply.WaterTrip>? WaterTrips { get; set; }

    /// <summary>#176: quem pesca pela casa neste mês, por id; nulo sem ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Fisher>? Fishers { get; set; }

    internal int FisherIndex(long npcId)
    {
        if (Fishers is not { } list) return -1;
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long at = list[mid].NpcId;
            if (at == npcId) return mid;
            if (at < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void PutFisher(Fisher fisher)
    {
        Fishers ??= [];
        int i = FisherIndex(fisher.NpcId);
        if (i >= 0) Fishers[i] = fisher; else Fishers.Insert(~i, fisher);
        Version++;
    }

    internal void RemoveFisher(long npcId)
    {
        int i = FisherIndex(npcId);
        if (i < 0) return;
        Fishers!.RemoveAt(i);
        if (Fishers.Count == 0) Fishers = null;
        Version++;
    }

    /// <summary>Só os escolhidos do mês seguem pescando.</summary>
    internal void KeepFishers(HashSet<long> chosen)
    {
        if (Fishers is null || Fishers.RemoveAll(f => !chosen.Contains(f.NpcId)) == 0) return;
        if (Fishers.Count == 0) Fishers = null;
        Version++;
    }

    internal int WaterTripIndex(long npcId)
    {
        if (WaterTrips is not { } list) return -1;
        // AD-187: leitura no lugar (o indexador da lista copiava a ida inteira a cada passo da busca; é perguntado a cada decisão)
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list);
        int lo = 0, hi = span.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long at = span[mid].NpcId;
            if (at == npcId) return mid;
            if (at < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void PutWaterTrip(LivingWorld.Simulation.Economy.Supply.WaterTrip trip)
    {
        WaterTrips ??= [];
        int i = WaterTripIndex(trip.NpcId);
        if (i >= 0) WaterTrips[i] = trip; else WaterTrips.Insert(~i, trip);
        Version++;
    }

    internal void RemoveWaterTrip(long npcId)
    {
        int i = WaterTripIndex(npcId);
        if (i < 0) return;
        WaterTrips!.RemoveAt(i);
        if (WaterTrips.Count == 0) WaterTrips = null;
        Version++;
    }

    /// <summary>Tudo o que está no chão de um recurso (AD-168): estoque do mundo, entra na conservação.</summary>
    public long GroundTotal(int resourceId)
    {
        if (LeftLoads is not { Count: > 0 } loads) return 0;
        long total = 0;
        foreach (var load in loads) if (load.ResourceId == resourceId) total += load.Quantity;
        return total;
    }

    internal int LeavingIndex(long id)
    {
        if (Leavings is not { } list) return -1;
        int lo = 0, hi = list.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long at = list[mid].Id;
            if (at == id) return mid;
            if (at < id) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void PutLeaving(Leaving leaving)
    {
        Leavings ??= [];
        int i = LeavingIndex(leaving.Id);
        bool groundBefore = i >= 0 && Leavings[i].ItemId != 0;
        if (i >= 0) Leavings[i] = leaving; else Leavings.Insert(~i, leaving);
        if (groundBefore != (leaving.ItemId != 0)) Touch(); else Version++; // o recipiente no chão some (ou volta) das peças da casa
    }

    internal void RemoveLeaving(long id)
    {
        int i = LeavingIndex(id);
        if (i < 0) return;
        bool item = Leavings![i].ItemId != 0;
        Leavings.RemoveAt(i);
        if (Leavings.Count == 0) Leavings = null;
        if (LeftLoads is { } loads)
        {
            loads.RemoveAll(l => l.LeavingId == id);
            if (loads.Count == 0) LeftLoads = null;
        }
        if (item) Touch(); else Version++;
    }

    internal int LeftQuantity(long leavingId, int resourceId)
    {
        if (LeftLoads is not { } loads) return 0;
        foreach (var l in loads) if (l.LeavingId == leavingId && l.ResourceId == resourceId) return l.Quantity;
        return 0;
    }

    internal bool HasLoads(long leavingId)
    {
        if (LeftLoads is not { } loads) return false;
        foreach (var l in loads) if (l.LeavingId == leavingId) return true;
        return false;
    }

    /// <summary>Soma (ou tira) unidades de um espólio; linha vazia sai. Ordem por espólio e recurso.</summary>
    internal void Leave(long leavingId, int resourceId, int delta)
    {
        if (delta == 0) return;
        LeftLoads ??= [];
        int lo = 0, hi = LeftLoads.Count - 1, at = -1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var l = LeftLoads[mid];
            int cmp = l.LeavingId != leavingId ? l.LeavingId.CompareTo(leavingId) : l.ResourceId.CompareTo(resourceId);
            if (cmp == 0) { at = mid; break; }
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        int now = (at >= 0 ? LeftLoads[at].Quantity : 0) + delta;
        if (now <= 0) { if (at >= 0) LeftLoads.RemoveAt(at); }
        else if (at >= 0) LeftLoads[at] = LeftLoads[at] with { Quantity = now };
        else LeftLoads.Insert(lo, new LeftLoad(leavingId, resourceId, now));
        if (LeftLoads.Count == 0) LeftLoads = null;
        Version++;
    }

    /// <summary>O recipiente está num espólio (no chão ou a caminho de casa com quem não pode usá-lo): a casa não o tem.</summary>
    private bool InLeaving(long itemId)
    {
        if (Leavings is not { } list) return false;
        foreach (var l in list) if (l.ItemId == itemId) return true;
        return false;
    }

    /// <summary>#164: a peça não está na casa: no chão com um espólio ou na mão de alguém.</summary>
    internal bool IsOut(long itemId) => InLeaving(itemId) || IsHeld(itemId);

    /// <summary>Muda o dono de uma peça (o herdeiro que a buscou, o ladrão que a levou).</summary>
    internal void GiveItem(long itemId, long householdId, CityId city)
    {
        for (int i = 0; i < Items.Count; i++)
            if (Items[i].Id == itemId)
            {
                if (Items[i].HouseholdId == householdId) return;
                Items[i] = Items[i] with { HouseholdId = householdId, City = city };
                Touch();
                return;
            }
    }

    /// <summary>A peça exposta deixa de estar à venda; a que não estava fica como está.</summary>
    internal void TakeOffMarket(long itemId)
    {
        int i = Items.FindIndex(x => x.Id == itemId && x.ForSale);
        if (i < 0) return;
        Items[i] = Items[i] with { SellerId = 0, MarketId = null, Price = 0 };
        Touch();
    }

    /// <summary>Designs concebidos para carregar (ordenados): a função de um design é o problema de quem o concebeu (AD-147).</summary>
    public List<int> CarryDesigns { get; init; } = [];

    /// <summary>Designs concebidos para levar por terra (AD-153, ordenados): a sonda de terra mostrou que puxam mais que os braços.
    /// Nulo enquanto vazio: o snapshot só ganha o campo quando alguém inventa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<int>? HaulDesigns { get; set; }

    /// <summary>#61: os designs que são variação de outro (ordenados por id). Nulo sem o bloco <c>Novelty</c> ou enquanto nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<DesignVariation>? Variations { get; set; }

    internal bool IsVariation(int designId) => VariationIndex(designId) >= 0;

    /// <summary>A primeira invenção da linhagem deste design: ele mesmo, se não é variação.</summary>
    public int RootOf(int designId) => VariationIndex(designId) is >= 0 and var i ? Variations![i].RootId : designId;

    internal void MarkVariation(DesignVariation variation)
    {
        int i = VariationIndex(variation.DesignId);
        if (i >= 0) return;
        (Variations ??= []).Insert(~i, variation);
        Version++;
    }

    private int VariationIndex(int designId)
    {
        int lo = 0, hi = (Variations?.Count ?? 0) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1, at = Variations![mid].DesignId;
            if (at == designId) return mid;
            if (at < designId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    private Dictionary<int, Design>? _designById;
    private Dictionary<long, Craft>? _bestCraftByHousehold;
    private Dictionary<(long Market, byte Function), int>? _listingsByMarket;
    private Dictionary<long, Carrier>? _bestCarrierByHousehold;
    private Dictionary<long, List<(long ItemId, Carrier Carrier)>>? _carriersByHousehold;
    private Dictionary<long, Hauler>? _bestHaulerByHousehold;

    /// <summary>AD-151: memória volátil de <see cref="PersonalCarry.PantryOutOfReach"/> por (casa, cidade, célula).</summary>
    [JsonIgnore] internal Dictionary<long, ReachKnown> ReachMemo { get; } = [];

    /// <summary>A melhor peça que funciona de uma casa: velocidade (com a qualidade), carga útil com a pessoa de referência,
    /// estabilidade e o design (volátil, derivado dos itens).</summary>
    internal readonly record struct Craft(int SpeedMmS, long PayloadG, int MetacentricMm, int DesignId);
    private readonly Dictionary<int, Performance> _performance = [];
    private readonly Dictionary<int, Containment> _containment = [];
    private readonly Dictionary<int, Haulage> _haulage = [];

    /// <summary>O melhor veículo de terra que funciona de uma casa (AD-153): carga que uma pessoa puxa nele (com a qualidade), como toca
    /// o chão e o design (volátil, derivado dos itens).</summary>
    internal readonly record struct Hauler(long CapacityG, GroundMode Mode, int DesignId)
    {
        public bool Exists => DesignId != 0;
    }

    /// <summary>O melhor recipiente que funciona de uma casa (AD-147): carga que aguenta (com a qualidade), volume oco, a parte
    /// estanque, massa própria, se se prende ao corpo e o design (volátil, derivado dos itens).</summary>
    internal readonly record struct Carrier(long CapacityG, long InnerMl, long WatertightMl, long MassG, bool Worn, int DesignId, long ClosedMl = 0)
    {
        public bool Exists => DesignId != 0;
    }

    /// <summary>#177: remédios e contraceptivos (preparados, quem sabe, quem busca, quem usa). Nulo até alguém viver um problema do corpo
    /// num mundo com química: sem ela, o snapshot e o hash são os de antes.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ChemistryLedger? Chemistry { get; set; }

    private long _version;

    /// <summary>Muda a cada mudança do livro (a da química incluída): é o que invalida o hash guardado.</summary>
    [JsonIgnore] internal long Version { get => _version + (Chemistry?.Version ?? 0); private set => _version = value - (Chemistry?.Version ?? 0); }

    /// <summary>Quantas vezes os derivados das peças (embarcação, recipiente) foram invalidados: muda quando o trajeto da casa pode
    /// mudar; não muda com o que a pessoa leva (AD-151, memória do alcance da despensa).</summary>
    [JsonIgnore] internal long Touches { get; private set; }

    internal void Touch()
    {
        Version++;
        Touches++;
        _designById = null;
        _bestCraftByHousehold = null;
        _listingsByMarket = null;
        _bestCarrierByHousehold = null;
        _carriersByHousehold = null;
        _bestHaulerByHousehold = null;
        _itemsByHousehold = null;
        _flyersByHousehold = null;
        _functionByItem = null;
    }

    private Dictionary<long, List<CraftedItem>>? _itemsByHousehold;
    private Dictionary<long, byte>? _functionByItem;

    /// <summary>As peças de uma casa, na ordem de <see cref="Items"/>. Só memória, refeita quando as peças mudam: com muitas peças no mundo,
    /// a pergunta de uma pessoa não percorre as das outras casas.</summary>
    internal IReadOnlyList<CraftedItem> ItemsOf(long householdId)
    {
        if (_itemsByHousehold is null)
        {
            _itemsByHousehold = [];
            foreach (var item in Items)
            {
                if (!_itemsByHousehold.TryGetValue(item.HouseholdId, out var list)) _itemsByHousehold[item.HouseholdId] = list = [];
                list.Add(item);
            }
        }
        return _itemsByHousehold.TryGetValue(householdId, out var mine) ? mine : [];
    }

    public Design? FindDesign(int id)
    {
        _designById ??= Designs.ToDictionary(d => d.Id);
        return _designById.GetValueOrDefault(id);
    }

    /// <summary>Desempenho real com a pessoa de referência, memorizado por id (volátil: recomputável).</summary>
    internal Performance PerformanceOf(Design design, InventionRules rules)
    {
        if (!_performance.TryGetValue(design.Id, out var perf))
            _performance[design.Id] = perf = PhysicsEvaluator.Evaluate(design.Parts, rules, rules.ReferenceRiderKg);
        return perf;
    }

    /// <summary>Como coisa que se leva, medido com a natureza, memorizado por id (volátil: recomputável).</summary>
    internal Containment ContainmentOf(Design design, InventionRules rules)
    {
        if (!_containment.TryGetValue(design.Id, out var c))
            _containment[design.Id] = c = PhysicsEvaluator.Contain(design.Parts, rules);
        return c;
    }

    /// <summary>Por terra, medido com a natureza, memorizado por id (AD-153, volátil: recomputável).</summary>
    internal Haulage HaulageOf(Design design, InventionRules rules)
    {
        if (!_haulage.TryGetValue(design.Id, out var h))
            _haulage[design.Id] = h = PhysicsEvaluator.Haul(design.Parts, rules);
        return h;
    }

    /// <summary>Para que o design serve (AD-147): 1 = carregar (concebido para isso), 2 = levar por terra (AD-153), 0 = o resto (a
    /// travessia de antes).</summary>
    internal byte FunctionOf(int designId)
    {
        if (HaulDesigns is { Count: > 0 } haul && haul.BinarySearch(designId) >= 0) return 2;
        if (IsAir(designId)) return AirInvention.Function; // #178
        if (CarryDesigns.Count > 0 && CarryDesigns.BinarySearch(designId) >= 0) return 1;
        return Signals is { Designs.Count: > 0 } signals && signals.Designs.BinarySearch(designId) >= 0 ? SignalInvention.Function : (byte)0; // #187
    }

    internal void MarkHaulDesign(int designId)
    {
        HaulDesigns ??= [];
        int i = HaulDesigns.BinarySearch(designId);
        if (i >= 0) return;
        HaulDesigns.Insert(~i, designId);
        Touch();
    }

    /// <summary>O melhor veículo de terra em uso do domicílio (a maior carga); padrão = nenhum. Item exposto à venda não conta.</summary>
    internal Hauler BestHauler(long householdId, InventionRules rules)
    {
        if (Items.Count == 0 || HaulDesigns is not { Count: > 0 }) return default;
        if (_bestHaulerByHousehold is null)
        {
            _bestHaulerByHousehold = [];
            foreach (var item in Items)
            {
                if (item.ForSale || FunctionOf(item.DesignId) != 2 || FindDesign(item.DesignId) is not { } design || InLeaving(item.Id)) continue;
                var h = HaulageOf(design, rules);
                if (!h.Works) continue;
                long capacity = h.CapacityG * item.QualityPm / 1000;
                if (capacity > _bestHaulerByHousehold.GetValueOrDefault(item.HouseholdId).CapacityG)
                    _bestHaulerByHousehold[item.HouseholdId] = new Hauler(capacity, h.Mode, design.Id);
            }
        }
        return _bestHaulerByHousehold.GetValueOrDefault(householdId);
    }

    internal void MarkCarryDesign(int designId)
    {
        int i = CarryDesigns.BinarySearch(designId);
        if (i >= 0) return;
        CarryDesigns.Insert(~i, designId);
        Touch();
    }

    /// <summary>O melhor recipiente em uso do domicílio (a maior carga); padrão = nenhum. Item exposto à venda não conta.</summary>
    private static long Reach(long capacityG, bool worn, InventionRules rules) =>
        capacityG + (worn ? (long)rules.HandsVolumeMl * rules.WaterDensityKgM3 / 1000 : 0);

    internal Carrier BestCarrier(long householdId, InventionRules rules)
    {
        if (Items.Count == 0) return default;
        if (_bestCarrierByHousehold is null) BuildCarriers(rules);
        return _bestCarrierByHousehold!.GetValueOrDefault(householdId);
    }

    /// <summary>#176: o volume (ml) dos recipientes fechados da casa que estão em casa (ninguém os levou).</summary>
    internal long ClosedAtHomeMl(long householdId, InventionRules rules)
    {
        if (Items.Count == 0) return 0;
        if (_carriersByHousehold is null) BuildCarriers(rules);
        long ml = 0;
        if (_carriersByHousehold!.TryGetValue(householdId, out var list))
            foreach (var (item, carrier) in list) if (carrier.ClosedMl > 0 && !IsHeld(item)) ml += carrier.ClosedMl;
        return ml;
    }

    /// <summary>#176: a casa tem algum recipiente fechado (em casa ou com alguém dela).</summary>
    internal bool HasClosed(long householdId, InventionRules rules)
    {
        if (Items.Count == 0) return false;
        if (_carriersByHousehold is null) BuildCarriers(rules);
        return _carriersByHousehold!.TryGetValue(householdId, out var list) && list.Exists(c => c.Carrier.ClosedMl > 0);
    }

    private void BuildCarriers(InventionRules rules)
    {
        _bestCarrierByHousehold = [];
        _carriersByHousehold = [];
        foreach (var item in Items)
        {
            if (item.ForSale || FindDesign(item.DesignId) is not { } design || FunctionOf(design.Id) != 1 || InLeaving(item.Id)) continue;
            var c = ContainmentOf(design, rules);
            long capacity = c.CapacityG * item.QualityPm / 1000;
            var carrier = new Carrier(capacity, c.InnerMl, c.WatertightMl, c.MassG, c.Worn, design.Id, c.ClosedMl);
            // AD-149: a peça presa ao corpo vale também as mãos livres (o que elas ainda levam), como na pontuação da ideia
            var held = _bestCarrierByHousehold.GetValueOrDefault(item.HouseholdId);
            if (Reach(capacity, c.Worn, rules) > Reach(held.CapacityG, held.Worn, rules))
                _bestCarrierByHousehold[item.HouseholdId] = carrier;
            if (!_carriersByHousehold.TryGetValue(item.HouseholdId, out var list)) _carriersByHousehold[item.HouseholdId] = list = [];
            list.Add((item.Id, carrier));
        }
        // a melhor primeiro (empate: o item mais antigo), para quem sai pegar a melhor que ainda está em casa
        foreach (var list in _carriersByHousehold.Values)
            list.Sort((a, b) =>
            {
                int cmp = Reach(b.Carrier.CapacityG, b.Carrier.Worn, rules).CompareTo(Reach(a.Carrier.CapacityG, a.Carrier.Worn, rules));
                return cmp != 0 ? cmp : a.ItemId.CompareTo(b.ItemId);
            });
    }

    /// <summary>O recipiente de uma pessoa (AD-157): o que ela levou de casa ou, em casa, o melhor que ninguém da casa levou; padrão =
    /// nenhum (mãos nuas). <paramref name="itemId"/> é o item, para quem vai sair com ele. #176: com a peça num lugar só, quem não está
    /// em casa (<paramref name="atHome"/>) só tem o que trouxe; chame por <see cref="Gear.CarrierOf"/>, que sabe onde a pessoa está.</summary>
    internal Carrier CarrierFor(long npcId, long householdId, InventionRules rules, bool atHome, out long itemId)
    {
        itemId = 0;
        if (Items.Count == 0) return default;
        if (_carriersByHousehold is null) BuildCarriers(rules);
        if (!_carriersByHousehold!.TryGetValue(householdId, out var list)) return default;
        long mine = HeldBy(npcId);
        if (mine != 0 && rules.Cargo is not null && HeldFunction(mine) != 1) mine = 0; // #176: só puxa o veículo: as mãos seguem livres para o recipiente
        if (mine != 0)
        {
            foreach (var (id, c) in list) if (id == mine) { itemId = id; return c; }
            return default; // o que levou não é desta casa (mudou de casa) ou gastou
        }
        if (!atHome && rules.Cargo is not null) return default;
        foreach (var (id, c) in list)
            if (!IsHeld(id)) { itemId = id; return c; }
        return default;
    }

    /// <summary>AD-197n: as peças inventadas em uso de uma casa que se levam (recipiente, função 1) ou se puxam (veículo de terra, 2), em
    /// ordem de id; e quem está com cada uma (−1 = em casa: a pessoa 0 existe).</summary>
    internal List<(CraftedItem Item, byte Function, long HolderId)> UsableOf(long householdId)
    {
        var found = new List<(CraftedItem, byte, long)>();
        foreach (var item in ItemsOf(householdId))
        {
            if (item.ForSale || InLeaving(item.Id)) continue;
            byte function = FunctionOf(item.DesignId);
            if (function is not (1 or 2)) continue;
            long holder = -1;
            if (Held is { Count: > 0 } held) foreach (var h in held) if (h.ItemId == item.Id) holder = h.NpcId;
            found.Add((item, function, holder));
        }
        found.Sort((a, b) => a.Item1.Id.CompareTo(b.Item1.Id));
        return found;
    }

    /// <summary>#176: a melhor peça de outra função (2 = veículo de terra, 0 = embarcação) que esta pessoa tem consigo ou, estando em casa
    /// (<paramref name="atHome"/>), a melhor da casa que ninguém levou. A peça serve a quem a tem, não à casa inteira.</summary>
    internal (Hauler Hauler, Craft Craft, long ItemId) GearFor(long npcId, long householdId, InventionRules rules, byte function, bool atHome)
    {
        (Hauler, Craft, long) best = default;
        long top = 0;
        if (Items.Count == 0 || (function == 2 ? !BestHauler(householdId, rules).Exists : BestCraftSpeed(householdId, rules) <= 0)) return best;
        foreach (var item in ItemsOf(householdId))
        {
            if (item.ForSale || FindDesign(item.DesignId) is not { } design) continue;
            if (function == 2 && FunctionOf(design.Id) != 2) continue;
            if (!Holds(npcId, item.Id) && (!atHome || IsHeld(item.Id) || InLeaving(item.Id))) continue;
            if (function == 2)
            {
                var h = HaulageOf(design, rules);
                long capacity = h.Works ? h.CapacityG * item.QualityPm / 1000 : 0;
                if (capacity > top) { top = capacity; best = (new Hauler(capacity, h.Mode, design.Id), default, item.Id); }
            }
            else
            {
                var perf = PerformanceOf(design, rules);
                int speed = perf.Works ? (int)((long)perf.SpeedMmS * item.QualityPm / 1000) : 0;
                if (speed > top) { top = speed; best = (default, new Craft(speed, perf.PayloadG * item.QualityPm / 1000, perf.MetacentricMm, design.Id), item.Id); }
            }
        }
        return best;
    }

    /// <summary>AD-197n: o veículo de terra que a pessoa puxa (o item que ela levou, se é veículo que funciona); padrão = nenhum.</summary>
    internal Hauler HaulerHeldBy(long npcId, InventionRules rules)
    {
        if (HeldBy(npcId) == 0) return default;
        foreach (var item in Items)
            if (Holds(npcId, item.Id) && FunctionOf(item.DesignId) == 2 && FindDesign(item.DesignId) is { } design && HaulageOf(design, rules) is { Works: true } h)
                return new Hauler(h.CapacityG * item.QualityPm / 1000, h.Mode, design.Id);
        return default;
    }

    /// <summary>O item que a pessoa levou; 0 = nenhum. Com mais de um (#176), o recipiente, que é o que ela usa.</summary>
    internal long HeldBy(long npcId)
    {
        if (Held is not { Count: > 0 } held) return 0;
        int i = HeldIndex(held, npcId);
        if (i < 0) return 0;
        if (i + 1 < held.Count && held[i + 1].NpcId == npcId)
            for (int k = i; k < held.Count && held[k].NpcId == npcId; k++)
                if (HeldFunction(held[k].ItemId) == 1) return held[k].ItemId;
        return held[i].ItemId;
    }

    private byte HeldFunction(long itemId)
    {
        if (_functionByItem is null)
        {
            _functionByItem = [];
            foreach (var item in Items) _functionByItem[item.Id] = FunctionOf(item.DesignId);
        }
        return _functionByItem.GetValueOrDefault(itemId);
    }

    /// <summary>#176: todos os itens que a pessoa leva (o recipiente, o veículo, a embarcação), por id.</summary>
    internal List<long> HeldItemsOf(long npcId)
    {
        var mine = new List<long>();
        if (Held is not { Count: > 0 } held) return mine;
        int i = HeldIndex(held, npcId);
        for (; i >= 0 && i < held.Count && held[i].NpcId == npcId; i++) mine.Add(held[i].ItemId);
        return mine;
    }

    internal bool Holds(long npcId, long itemId)
    {
        if (Held is not { Count: > 0 } held) return false;
        for (int i = HeldIndex(held, npcId); i >= 0 && i < held.Count && held[i].NpcId == npcId; i++)
            if (held[i].ItemId == itemId) return true;
        return false;
    }

    /// <summary>#176: a pessoa leva mais este item além do que já leva.</summary>
    internal void HoldAlso(long npcId, long itemId)
    {
        if (itemId == 0 || Holds(npcId, itemId)) return;
        _held ??= [];
        int i = HeldIndex(_held, npcId);
        for (i = i >= 0 ? i : ~i; i < _held.Count && _held[i].NpcId == npcId && _held[i].ItemId < itemId; i++) { }
        _held.Insert(i, new HeldItem(npcId, itemId));
        CountEntry(npcId, 1);
        Version++;
    }

    /// <summary>#176: larga um item só (os outros seguem com ela); o de id 0, nada.</summary>
    internal void LetGo(long npcId, long itemId)
    {
        if (_held is not { Count: > 0 }) return;
        for (int i = HeldIndex(_held, npcId); i >= 0 && i < _held.Count && _held[i].NpcId == npcId; i++)
            if (_held[i].ItemId == itemId)
            {
                _held.RemoveAt(i);
                CountEntry(npcId, -1);
                if (_held.Count == 0) _held = null;
                Version++;
                return;
            }
    }

    /// <summary>#176: a peça não está na casa: alguém a leva, está à venda no mercado ou no chão.</summary>
    internal bool OutOfHouse(long itemId) => IsHeld(itemId) || InLeaving(itemId);

    private bool IsHeld(long itemId) => HolderOf(itemId) >= 0;

    /// <summary>Quem está com o item na mão; −1 = ninguém (a pessoa 0 existe).</summary>
    internal long HolderOf(long itemId)
    {
        if (Held is not { Count: > 0 } held) return -1;
        foreach (var h in held) if (h.ItemId == itemId) return h.NpcId; // poucos fora de casa ao mesmo tempo
        return -1;
    }

    /// <summary>O item sai da mão de quem o tinha, para passar a outro lugar ou a outra casa.</summary>
    internal void LetGo(long itemId)
    {
        if (HolderOf(itemId) is >= 0 and var holder) LetGo(holder, itemId); // #176: só ele; o resto do que a pessoa leva segue com ela
    }

    /// <summary>A pessoa sai com o item (<paramref name="itemId"/> &gt; 0) ou o devolve à casa (0).</summary>
    internal void Hold(long npcId, long itemId)
    {
        if (itemId == 0 && _held is not { Count: > 0 }) return;
        _held ??= [];
        int i = HeldIndex(_held, npcId);
        if (itemId == 0) { for (; i >= 0 && i < _held.Count && _held[i].NpcId == npcId;) { _held.RemoveAt(i); CountEntry(npcId, -1); } }
        else if (i >= 0) _held[i] = new HeldItem(npcId, itemId);
        else { _held.Insert(~i, new HeldItem(npcId, itemId)); CountEntry(npcId, 1); }
        if (_held.Count == 0) _held = null;
        Version++;
    }

    /// <summary>A primeira linha da pessoa, ou o complemento de onde ela entraria.</summary>
    private static int HeldIndex(List<HeldItem> held, long npcId)
    {
        int lo = 0, hi = held.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (held[mid].NpcId < npcId) lo = mid + 1; else hi = mid;
        }
        return lo < held.Count && held[lo].NpcId == npcId ? lo : ~lo;
    }

    /// <summary>Velocidade (mm/s) da melhor peça que funciona do domicílio; 0 = nenhuma.</summary>
    internal int BestCraftSpeed(long householdId, InventionRules rules) => BestCraft(householdId, rules).SpeedMmS;

    /// <summary>A melhor peça em uso do domicílio (a mais rápida); padrão = nenhuma. Item exposto à venda não conta.</summary>
    internal Craft BestCraft(long householdId, InventionRules rules)
    {
        if (Items.Count == 0) return default;
        if (_bestCraftByHousehold is null)
        {
            _bestCraftByHousehold = [];
            foreach (var item in Items)
            {
                if (item.ForSale || FindDesign(item.DesignId) is not { } design || InLeaving(item.Id)) continue;
                var perf = PerformanceOf(design, rules);
                if (!perf.Works) continue;
                int speed = (int)((long)perf.SpeedMmS * item.QualityPm / 1000);
                if (speed > _bestCraftByHousehold.GetValueOrDefault(item.HouseholdId).SpeedMmS)
                    _bestCraftByHousehold[item.HouseholdId] = new Craft(speed, perf.PayloadG * item.QualityPm / 1000, perf.MetacentricMm, design.Id);
            }
        }
        return _bestCraftByHousehold.GetValueOrDefault(householdId);
    }

    /// <summary>Peças expostas à venda num mercado (derivado). Com recipientes no mundo (AD-147), por função
    /// (<see cref="FunctionOf"/>).</summary>
    internal int ListingsAt(long marketId, byte function = 0)
    {
        if (_listingsByMarket is null)
        {
            _listingsByMarket = [];
            foreach (var item in Items)
                if (item.MarketId is { } m)
                {
                    var key = (m, FunctionOf(item.DesignId));
                    _listingsByMarket[key] = _listingsByMarket.GetValueOrDefault(key) + 1;
                }
        }
        return _listingsByMarket.GetValueOrDefault((marketId, function));
    }

    internal long StoredGrams(long householdId, int materialId)
    {
        int i = StoredIndex(householdId, materialId);
        return i >= 0 ? Stored[i].Grams : 0;
    }

    /// <summary>Soma (ou tira, com <paramref name="grams"/> negativo) material do estoque da casa; linha vazia sai.</summary>
    internal void Store(long householdId, int materialId, long grams)
    {
        if (grams == 0) return;
        int i = StoredIndex(householdId, materialId);
        long now = (i >= 0 ? Stored[i].Grams : 0) + grams;
        if (now <= 0) { if (i >= 0) Stored.RemoveAt(i); }
        else if (i >= 0) Stored[i] = Stored[i] with { Grams = now };
        else Stored.Insert(~i, new HouseholdMaterial(householdId, materialId, now));
        Version++;
    }

    /// <summary>#176: o material guardado de uma casa que acabou passa para <paramref name="to"/>; sem ninguém (-1), perde-se. Devolve
    /// os gramas perdidos.</summary>
    internal long MoveStored(long from, long to)
    {
        long lost = 0;
        foreach (var row in Stored.Where(r => r.HouseholdId == from).ToList())
        {
            Store(from, row.MaterialId, -row.Grams);
            if (to >= 0) Store(to, row.MaterialId, row.Grams);
            else lost += row.Grams;
        }
        return lost;
    }

    private int StoredIndex(long householdId, int materialId)
    {
        int lo = 0, hi = Stored.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var m = Stored[mid];
            int cmp = m.HouseholdId != householdId ? m.HouseholdId.CompareTo(householdId) : m.MaterialId.CompareTo(materialId);
            if (cmp == 0) return mid;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal int OrderIndex(long npcId)
    {
        int lo = 0, hi = Orders.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = Orders[mid].NpcId;
            if (id == npcId) return mid;
            if (id < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void PutOrder(DesignOrder order)
    {
        int i = OrderIndex(order.NpcId);
        if (i >= 0) Orders[i] = order; else Orders.Insert(~i, order);
        Version++;
    }

    /// <summary>Casa que quis comprar no mês (uma linha por casa e função; levar marca <see cref="DesignWant.Bought"/>).</summary>
    internal void Want(long householdId, CityId city, bool bought, byte function = 0)
    {
        int lo = 0, hi = Wants.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var w = Wants[mid];
            int cmp = w.HouseholdId != householdId ? w.HouseholdId.CompareTo(householdId) : w.Function.CompareTo(function);
            if (cmp == 0)
            {
                if (bought && !w.Bought) { Wants[mid] = w with { Bought = true }; Version++; }
                return;
            }
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        Wants.Insert(lo, new DesignWant(householdId, city, bought, function));
        Version++;
    }

    internal int DemandIn(CityId city, byte function = 0)
    {
        foreach (var d in Demand) if (d.City == city && d.Function == function) return d.Households;
        return 0;
    }

    // --- o que a pessoa leva (AD-147) ---

    internal int CarriedIndex(long npcId, int resourceId, byte owner = 0)
    {
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Carried); // AD-187: sem cópia por passo
        int lo = 0, hi = span.Length - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            ref readonly var c = ref span[mid];
            int cmp = c.NpcId != npcId ? c.NpcId.CompareTo(npcId) : c.ResourceId != resourceId ? c.ResourceId.CompareTo(resourceId) : c.Owner.CompareTo(owner);
            if (cmp == 0) return mid;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    /// <summary>#176: a linha do que a pessoa leva nas mãos (uma só por vez); negativo = mãos vazias.</summary>
    internal int HandsIndex(long npcId)
    {
        int i = CarriedIndex(npcId, int.MinValue);
        for (i = i >= 0 ? i : ~i; i < Carried.Count && Carried[i].NpcId == npcId; i++)
            if (Carried[i].Owner != Hands.Pack && !Hands.IsLaid(Carried[i].Owner)) return i;
        return -1;
    }

    /// <summary>#1228: a primeira linha do que a pessoa deixou pousado em casa, ou -1.</summary>
    internal int LaidIndex(long npcId)
    {
        int i = CarriedIndex(npcId, int.MinValue);
        for (i = i >= 0 ? i : ~i; i < Carried.Count && Carried[i].NpcId == npcId; i++)
            if (Hands.IsLaid(Carried[i].Owner)) return i;
        return -1;
    }

    internal int CarriedQuantity(long npcId, int resourceId)
    {
        if (Carried.Count == 0) return 0;
        int i = CarriedIndex(npcId, resourceId);
        return i >= 0 ? Carried[i].Quantity : 0;
    }

    internal bool CarriesAnything(long npcId)
    {
        if (Carried.Count == 0) return false;
        int i = CarriedIndex(npcId, int.MinValue);
        for (i = i >= 0 ? i : ~i; i < Carried.Count && Carried[i].NpcId == npcId; i++)
            if (Carried[i].Owner == Hands.Pack) return true;
        return false;
    }

    /// <summary>AD-179 (item 175): peso, em gramas, do que a pessoa leva (comida e água da viagem, o espólio recolhido).</summary>
    internal long CarriedGrams(long npcId, LivingWorld.Domain.Invention.InventionRules rules)
    {
        if (Carried.Count == 0) return 0;
        int i = CarriedIndex(npcId, int.MinValue);
        i = i >= 0 ? i : ~i;
        long grams = 0;
        var span = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(Carried);
        for (; i < span.Length && span[i].NpcId == npcId; i++)
            if (!Hands.IsLaid(span[i].Owner)) grams += (long)span[i].Quantity * rules.UnitGramsOf(span[i].ResourceId);
        return grams;
    }

    /// <summary>#176: o peso só do que é dela (sem o que leva nas mãos).</summary>
    internal long PackGrams(long npcId, LivingWorld.Domain.Invention.InventionRules rules)
    {
        long grams = CarriedGrams(npcId, rules);
        return grams > 0 && HandsIndex(npcId) is >= 0 and var i ? grams - (long)Carried[i].Quantity * rules.UnitGramsOf(Carried[i].ResourceId) : grams;
    }

    /// <summary>Tudo o que as pessoas levam de um recurso (AD-157b): é estoque do mundo, na carga de quem saiu, e entra na conservação.</summary>
    public long CarriedTotal(int resourceId)
    {
        long total = 0;
        foreach (var load in Carried) if (load.ResourceId == resourceId && Hands.Kind(load.Owner) != Hands.Work) total += load.Quantity; // o material de obra já saiu da conta ao ser pego
        return total;
    }

    /// <summary>Soma (ou tira) unidades do que a pessoa leva; linha vazia sai.</summary>
    internal void Carry(long npcId, int resourceId, int delta, byte owner = 0)
    {
        if (delta == 0) return;
        int i = CarriedIndex(npcId, resourceId, owner);
        int now = (i >= 0 ? Carried[i].Quantity : 0) + delta;
        if (now <= 0) { if (i >= 0) { Carried.RemoveAt(i); CountEntry(npcId, -1); } }
        else if (i >= 0) Carried[i] = Carried[i] with { Quantity = now };
        else { Carried.Insert(~i, new CarriedLoad(npcId, resourceId, now, owner)); CountEntry(npcId, 1); }
        Version++;
    }

    public int CarryMindIndex(long npcId)
    {
        int lo = 0, hi = CarryMinds.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = CarryMinds[mid].NpcId;
            if (id == npcId) return mid;
            if (id < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void RemoveCarryMind(int index)
    {
        CarryMinds.RemoveAt(index);
        Version++;
    }

    internal void PutCarryMind(InventionMind mind)
    {
        int index = CarryMindIndex(mind.NpcId);
        if (index >= 0) CarryMinds[index] = mind; else CarryMinds.Insert(~index, mind);
        Version++;
    }

    public int MindIndex(long npcId)
    {
        int lo = 0, hi = Minds.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            long id = Minds[mid].NpcId;
            if (id == npcId) return mid;
            if (id < npcId) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void PutMind(InventionMind mind)
    {
        int index = MindIndex(mind.NpcId);
        if (index >= 0) Minds[index] = mind; else Minds.Insert(~index, mind);
        Version++;
    }

    public bool Knows(long npcId, int designId) => KnownIndex(npcId, designId) >= 0;

    internal int KnownIndex(long npcId, int designId)
    {
        int lo = 0, hi = Known.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >> 1;
            var k = Known[mid];
            int cmp = k.NpcId != npcId ? k.NpcId.CompareTo(npcId) : k.DesignId.CompareTo(designId);
            if (cmp == 0) return mid;
            if (cmp < 0) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    internal void Learn(KnownDesign known)
    {
        int index = KnownIndex(known.NpcId, known.DesignId);
        if (index >= 0)
        {
            if (Known[index].FidelityPm < known.FidelityPm) Known[index] = known;
        }
        else Known.Insert(~index, known);
        Touch();
    }

    /// <summary>Tira as linhas de quem já não está no mundo, sem lápide: nenhuma delas segurava design algum (#156).</summary>
    internal void ForgetArchived(long npcId)
    {
        if (Known.RemoveAll(known => known.NpcId == npcId) > 0) Touch();
    }

    internal IEnumerable<KnownDesign> KnownBy(long npcId)
    {
        int index = KnownIndex(npcId, 0);
        for (int i = index >= 0 ? index : ~index; i < Known.Count && Known[i].NpcId == npcId; i++)
            yield return Known[i];
    }

    /// <summary>#148: ela já inventou algo? A mesma varredura de <see cref="KnownBy"/>, sem enumerador (pergunta-se de cada conhecido).</summary>
    internal bool InventedAny(long npcId)
    {
        int index = KnownIndex(npcId, 0);
        for (int i = index >= 0 ? index : ~index; i < Known.Count && Known[i].NpcId == npcId; i++)
            if (Known[i].Origin == DesignOrigin.Invented) return true;
        return false;
    }

    internal void AddDesign(Design design)
    {
        if (FindDesign(design.Id) is not null) return;
        Designs.Add(design);
        Touch();
    }
}

/// <summary>Uma resposta guardada do alcance da despensa (AD-157): onde a casa estava, a cidade, as peças e a tecnologia de então.</summary>
internal readonly record struct ReachKnown(LivingWorld.Domain.Geography.CellCoord Home, CityId City, long Touches, bool Out, int Craft = 0, bool Fine = false);

/// <summary>Contagem de medição (volátil e efêmera: só o relatório lê, nenhum sistema decide por ela).</summary>
public sealed class InventionTally
{
    [JsonIgnore] public ChemistryTally Chemistry { get; } = new(); // #177: só medida, fora até do hash volátil
    public long Attempts;
    public long IdeasDiscarded;
    public long PrototypeFailures;
    public long Sank, Capsized, Broke, TooSlow, Invalid;
    public long Inventions;
    public long Taught, Copied, ReverseEngineered;
    public long Built, BuildFailures;
    public long Lost;
    public long FootWaterTrips, CraftWaterTrips;
    public long HoursSavedX10;
    // AD-143
    public long FootCargoCapped, CraftCargoTrips, CargoUnitsCut;
    public long Listed, Sales, SaleCoins, SaleBuildFailures, Repriced;
    public long StockGramsUsed, MarketGramsBought, SalvagedGrams, GatherMinutesSaved;
    public long FishingMonths, FishGrams, FishFoodUnits;
    // #176: horas de pesca feitas, rações de peixe vendidas e estragadas e a moeda da venda
    public long FishingHours, FishSold, FishCoins, FishSpoiled;
    // #176: vezes em que alguém guardou na memória uma peça vista
    public long SightsRemembered;
    public long Sightings, CopiesFromSight;
    public long TombstonesWithAccounts, RumorBoosts;
    // AD-147: o que a pessoa leva
    public long CarryAttempts, CarryInventions, CarryPrototypeFailures, CarryIdeasDiscarded, CarryCopies, CarryTaught, CarryBuilt, CarrySales;
    public long PackTrips, PackUnits, PackEaten, PackDrunk, PackReturned, CriticalAwayFromPack;
    public long AteBeforeLeaving, DrankBeforeLeaving, SupperBeforeSleep, DrankBeforeSleep, MealTimeAtHome, WorkBreakMeals; // AD-157b: o desjejum e a ceia
    public long PantryMealsBesideUses; // #410: a refeição tirada da despensa por fora de um uso, por quem vive com os usos de objeto (o copo do pote, a ação Eat, o desjejum); com eatByUse, zero
    public long HomeForMealFromWork, HomeForMealFromOtherPlace, HomeForMealThirsty, HomeForMealFromOtherHome, HomeForMealSocial, HomeForMealIdle, HomeForMealTravel; // AD-157b: só diagnóstico
    public long HomeForMeal, CarrierCargoTrips, CarrierCargoGrams, CargoFrustrations, AwayFrustrations, StarvedAway, DehydratedAway;
    // AD-153: levar por terra
    public long SpilledUnits, SpoiledSavedUnits, LunchesCut, MaterialGramsGathered, MaterialGramsIn, MaterialGramsUsed, MaterialGramsLost, MaterialShort, OrdersDropped, OrdersRefused, LandCargoCapped, LandCargoGramsCut, HaulAttempts, HaulInventions, HaulPrototypeFailures, HaulTaught, HaulBuilt, HaulSales;
    public long HaulTrips, HaulGramsBeyondBody, HaulDrag, HaulSkid, HaulRoll;
    public long HaulerRouteBlocked; // AD-176: compras em que a rota tinha terreno sem caminho demais para o veículo de terra
    // AD-168: o espólio de quem morre longe (deixados, mortos em casa com carga, idas para buscar, recolhidos pela casa, achados sem
    // dono, furtados; unidades deixadas, recolhidas, furtadas e estragadas)
    public long LeavingsLeft, LeavingsAtHome, LeavingsFetches, LeavingsCollected, LeavingsFound, LeavingsStolen;
    public long LeftUnits, CollectedUnits, StolenUnits, SpoiledUnits;
    // AD-182: recipiente levado à compra sem lanche (111); voltas pelo resto da banca feitas e dispensadas por ser pouco (147);
    // água do espólio perdida ao relento (156)
    public long MarketCarrierHeld, ReturnsForLeft, ReturnsForLeftSkipped, GroundWaterLost;
    // AD-182 (08c item 113): saídas com lanche levando um recipiente, e saídas (com lanche ou à compra) com a peça presa ao corpo (tira)
    public long PackTripsWithCarrier, PackTripsWorn;
    // AD-186 (só medida): conversas terminadas sem ninguém por perto e com alguém; saídas atrás de companhia
    public long SocializedAlone, SocializedWithCompany, CompanyTrips;
    // #279 (15c, só medida): a intenção de companhia largada por outra ação e a que a conversa completou
    public long IntentsDropped, IntentsCompleted;
    // #398 (só medida): a ida (atrás de companhia ou de folga) que chegou e achou alguém para conversar, a que chegou e não achou ninguém,
    // e a desistência de quem esperou sem ninguém ao alcance no lugar de ver gente (SocialOuting.Look)
    public long TripsFoundCompany, TripsFoundNobody, OutingsGaveUp;
    // AD-186 (só medida): por que a conversa sozinha não virou saída — fora de casa, sem falta de gente, ainda sem solidão, sem aonde ir
    public long AloneAway, AloneContent, AloneNotLonely, AloneNowhere;
    // AD-185: buscar água andando (idas, chegadas em casa com água, unidades trazidas, goles na fonte, idas pela sede urgente,
    // idas de quem tem emprego, socorro de água a casa sem quem busque e unidades dele)
    /// <summary>#201: pequenas levadas na saída e as que ficaram sem ninguém em casa (por saída).</summary>
    public long ChildrenTaken, ChildrenLeftAlone;
    /// <summary>#201: as que ficaram sós fora de casa e as que alguém achou.</summary>
    public long ChildrenStranded, ChildrenFound;
    /// <summary>#194: horas de rota (ida e volta) das idas de água que chegaram em casa.</summary>
    public double WaterRouteHours;
    public long WaterTrips, WaterTripsHome, WaterUnitsHome, DrankAtSource, WaterTripsByThirst, WaterTripsByEmployed;
    public long WaterAidGiven, WaterAidUnits;
    /// <summary>#1262: pedidos de ajuda das casas em aperto (água, comida ou moeda), atendidos ou não: o que falta para dizer quantos ficam sem resposta.</summary>
    public long AidAsked;
    // #196: horas de gente na bancada, protótipos largados (morte, mudança, meses sem hora) e quem viu a peça sendo feita
    public long BenchHours, BenchesAbandoned, BenchSightings;
    public long ModelsStarted, ModelsBuilt, ModelsChangedChoice, ModelsKeptWalking;
    // #179: saídas de casa por meio (carro à mão, animal de carga, carro com animal), g × km levados com um meio, frete, rebanho e conserto
    public long HandcartTrips, PackAnimalTrips, TeamTrips, MeansKmGrams;
    public long FreightOrdered, FreightTrips, FreightUnits, FreightNoCarrier, FreightDropped;
    public long AnimalsBorn, AnimalsDied, AnimalsStarved, AnimalsSold, VehicleRepairs;
    // #178: ideias de ir pelo ar, protótipos e como falharam, designs que voam (e os que levam gente), travessias e quedas
    public long AirIdeas, AirIdeasDiscarded, AirAttempts, AirPrototypeFailures, AirBroke, AirTooHeavy, AirTooSmall, AirInventions, AirAboardDesigns;
    public long AirLineTrips, AirAboardTrips, AirFalls, AirDeaths;
    // #187: recados a pé e por peça, e a invenção do meio
    public long MessagesOnFoot, MessagesByDesign, SignalAttempts, SignalFailures, SignalInventions, SignalTaught, SignalNoBase, SignalChain;
}
