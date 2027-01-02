using System.Text.Json.Serialization;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population.Family;

/// <summary>Família como unidade: residência, membros e chefe. Nascimento entra,
/// morte remove; sem membros, <see cref="IsEmpty"/> sinaliza dissolução para quem gerencia a
/// lista em <c>WorldState</c> — o tipo em si não se autodestrói (não tem acesso à coleção que
/// o contém).</summary>
public sealed class Household
{
    private static long s_locationVersion = 1;

    /// <summary>#353: contador monotônico, de todo o processo, incrementado quando uma casa nasce, muda de célula ou de cidade. Serve só para
    /// invalidar caches derivados de onde as casas estão (o índice de células com casa de <c>WorldState</c>), como
    /// <c>Building.LayoutVersion</c>.</summary>
    public static long LocationVersion => Volatile.Read(ref s_locationVersion);

    /// <summary>#353: avisa os caches de onde as casas estão (a casa entrou na lista do mundo).</summary>
    public static void TouchLocationVersion() => Interlocked.Increment(ref s_locationVersion);

    private static long s_residentsVersion = 1;

    /// <summary>#182: contador monotônico, de todo o processo, incrementado quando muda quem mora com quem ou o que decide a cama de cada um: alguém entra ou sai de uma casa, casa, morre ou sai do
    /// mundo. Serve só para invalidar caches derivados, como <see cref="LocationVersion"/>.</summary>
    public static long ResidentsVersion => Volatile.Read(ref s_residentsVersion);

    public static void TouchResidents() => Interlocked.Increment(ref s_residentsVersion);

    public HouseholdId Id { get; }
    public CellCoord Location { get; private set; }

    private readonly List<NpcId> _members;
    public IReadOnlyList<NpcId> Members => _members;
    public NpcId Head { get; private set; }

    /// <summary>Derivado de <see cref="Members"/> — <see cref="JsonIgnoreAttribute"/> porque é
    /// computado, não estado: entrar no snapshot só duplicaria <c>Members.Count</c> (e um bool
    /// solto quebraria o mutador genérico de teste, que só sabe mexer em long/int/string).</summary>
    [JsonIgnore]
    public bool IsEmpty => _members.Count == 0;

    // Estoque de comida/água da residência — de onde Eat retira antes de restaurar
    // Hunger/Thirst. Sem capacidade declarada (EconomyRules só declara capacidade por
    // (ResourceType, LocationType) de Workplace) — residência não tem teto.
    private readonly Dictionary<ResourceType, long> _stock;
    public IReadOnlyDictionary<ResourceType, long> Stock => _stock;

    /// <summary>Cidade onde o household reside. Mutável só por
    /// <see cref="JoinCity"/> — mesmo espírito de <see cref="Npc.City"/>.</summary>
    public CityId City { get; private set; }

    /// <summary>Destino de migração em andamento — enquanto
    /// preenchido, <see cref="City"/> continua sendo a origem até todos os membros chegarem.</summary>
    public CityId? PendingRelocationCity { get; private set; }

    /// <summary>Prédio onde o household mora; <c>null</c> quando nasceu sem casa (casamento,
    /// redistribuição). <see cref="Location"/> continua sendo a célula de sono, dentro deste prédio.</summary>
    public BuildingId? Dwelling { get; private set; }

    /// <summary>Meses seguidos em que o chefe não pagou o aluguel da hospedagem; zera ao pagar.</summary>
    public int RentArrearsMonths { get; private set; }

    /// <summary>Tick do despejo; <c>null</c> enquanto nunca foi despejado ou já voltou a morar.
    /// Despejado e sem <see cref="Dwelling"/> = sem teto.</summary>
    public long? EvictedAtTick { get; private set; }

    /// <summary>#831: tick em que a família sem casa levantou o abrigo improvisado, em <see cref="Location"/>; <c>null</c> sem abrigo
    /// (e fora do snapshot, para o mundo sem ninguém nessa situação seguir igual).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ShelterSinceTick { get; private set; }

    /// <summary>#831: tick em que a família que perdeu a casa foi acolhida na de outra; <c>null</c> fora disso (e fora do snapshot). Enquanto vale, ela procura
    /// ou ergue a própria casa.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? HostedSinceTick { get; private set; }

    /// <summary>#831: ficou sem casa por conta própria (vendeu, abandonou a família) ou porque o cenário manda à rua: ninguém a acolhe, só o abrigo. <c>null</c> = pode ser
    /// acolhida (e fora do snapshot).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? OnItsOwn { get; private set; }

    /// <summary>Perdeu a casa e ainda não tem outra, com ou sem abrigo.</summary>
    [JsonIgnore]
    public bool LostHome => EvictedAtTick is not null && Dwelling is null;

    /// <summary>Sem casa nem abrigo: a família não tem lugar, está onde estiver. No abrigo (#831) ela tem para onde voltar: dorme,
    /// guarda água e come ali, como em casa.</summary>
    [JsonIgnore]
    public bool IsHomeless => LostHome && ShelterSinceTick is null;

    public Household(
        HouseholdId id, CellCoord location, NpcId head, IReadOnlyList<NpcId> members,
        IReadOnlyDictionary<ResourceType, long>? stock = null, CityId city = default, CityId? pendingRelocationCity = null,
        BuildingId? dwelling = null, int rentArrearsMonths = 0, long? evictedAtTick = null,
        long foodStallRetryTick = 0, int foodStallEmptyVisits = 0, long? shelterSinceTick = null, long? hostedSinceTick = null, bool? onItsOwn = null)
    {
        if (!members.Contains(head))
            throw new ArgumentException("Head precisa estar entre os Members", nameof(head));
        Id = id;
        Location = location;
        TouchLocationVersion();
        Head = head;
        _members = members.ToList();
        _stock = new Dictionary<ResourceType, long>(stock ?? new Dictionary<ResourceType, long>());
        City = city;
        PendingRelocationCity = pendingRelocationCity;
        Dwelling = dwelling;
        RentArrearsMonths = rentArrearsMonths;
        EvictedAtTick = evictedAtTick;
        ShelterSinceTick = shelterSinceTick;
        HostedSinceTick = hostedSinceTick;
        OnItsOwn = onItsOwn;
        FoodStallRetryTick = foodStallRetryTick;
        FoodStallEmptyVisits = foodStallEmptyVisits;
    }

    /// <summary>AD-148: quem da casa achou a banca de comida vazia volta só a partir deste tick (0 = sem espera).</summary>
    public long FoodStallRetryTick { get; private set; }

    /// <summary>AD-148: idas seguidas que acharam a banca vazia; a espera dobra a cada uma e zera na primeira compra de comida.</summary>
    public int FoodStallEmptyVisits { get; private set; }

    /// <summary>A banca não tinha comida: espera <paramref name="baseHours"/> e o dobro a cada ida vazia seguida, até
    /// <paramref name="maxHours"/>.</summary>
    public void FoundFoodStallEmpty(long now, int baseHours, int maxHours)
    {
        FoodStallEmptyVisits++;
        long wait = baseHours;
        for (int i = 1; i < FoodStallEmptyVisits && wait < maxHours; i++) wait *= 2;
        FoodStallRetryTick = now + Math.Min(wait, maxHours);
    }

    /// <summary>Comprou comida: a lembrança da banca vazia some.</summary>
    public void BoughtFood()
    {
        FoodStallEmptyVisits = 0;
        FoodStallRetryTick = 0;
    }

    public void LiveIn(BuildingId building)
    {
        Dwelling = building;
        ArrivedRooflessAtTick = null;
        TouchLocationVersion();
    }

    /// <summary>Aluguel pago: zera o atraso.</summary>
    public void PayRent() => RentArrearsMonths = 0;

    /// <summary>Aluguel não pago neste mês; devolve o atraso acumulado.</summary>
    public int RecordUnpaidRent() => ++RentArrearsMonths;

    /// <summary>Perde a moradia por atraso: sem <see cref="Dwelling"/>, marcado como despejado em <paramref name="tick"/>; com <paramref name="onItsOwn"/>, ninguém a acolhe
    /// (<see cref="OnItsOwn"/>).</summary>
    public void Evict(long tick, bool onItsOwn = false)
    {
        Dwelling = null;
        TouchLocationVersion();
        RentArrearsMonths = 0;
        EvictedAtTick = tick;
        OnItsOwn = onItsOwn ? true : null;
        ShelterSinceTick = null;
        HostedSinceTick = null;
    }

    /// <summary>#1426: o tick em que a família chegou sem casa à cidade em que está; nulo para quem mora numa casa ou não veio de outra cidade.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? ArrivedRooflessAtTick { get; set; }

    /// <summary>#1426: deixa a moradia porque quis (mudou de cidade): não é despejo.</summary>
    public void LeaveDwelling()
    {
        Dwelling = null;
        TouchLocationVersion();
        RentArrearsMonths = 0;
        HostedSinceTick = null;
    }

    /// <summary>#831: sem casa, passa a viver no abrigo levantado em <paramref name="place"/>.</summary>
    public void TakeShelter(CellCoord place, long tick)
    {
        if (!LostHome) return;
        ShelterSinceTick = tick;
        Location = place;
        TouchLocationVersion(); // #1020: mesmo sem sair do lugar, volta a ser uma casa com teto
    }

    /// <summary>#894: o tick em que a família foi morar numa casa em que já havia outra; nulo para quem estava ali primeiro (ou num mundo sem a cama de cada um, onde a ordem não importa).
    /// Quem chegou depois fica com as camas que sobram.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? JoinedHomeAtTick { get; set; }

    /// <summary>Passa a morar em <paramref name="building"/>, dormindo em <paramref name="interior"/>; encerra o despejo.</summary>
    public void MoveIn(BuildingId building, CellCoord interior)
    {
        Dwelling = building;
        JoinedHomeAtTick = null;
        ArrivedRooflessAtTick = null;
        Location = interior;
        TouchLocationVersion();
        RentArrearsMonths = 0;
        EvictedAtTick = null;
        OnItsOwn = null;
        ShelterSinceTick = null;
        HostedSinceTick = null;
    }

    /// <summary>#831: a casa em que acabou de entrar é a de quem a acolheu: mora de favor até ter a sua.</summary>
    public void MarkHosted(long tick) => HostedSinceTick = tick;

    /// <summary>#210: sem teto e sem poder dormir onde morava (a casa queimou): passa a noite em <paramref name="cell"/>.</summary>
    public void CampAt(CellCoord cell)
    {
        Location = cell;
        TouchLocationVersion();
    }

    /// <summary>Sem capacidade declarada nesta fase — devolve sempre 0 de perda
    /// (<see cref="ResourceStock.Deposit"/> com capacidade ilimitada).</summary>
    public long Deposit(ResourceType resource, long amount) => ResourceStock.Deposit(_stock, resource, amount, long.MaxValue);

    public Result<long> Withdraw(ResourceType resource, long amount) => ResourceStock.Withdraw(_stock, resource, amount);

    public void AddMember(NpcId npc)
    {
        if (_members.Contains(npc)) return;
        _members.Add(npc);
        TouchResidents();
    }

    /// <summary>Remove o membro; se era o chefe e ainda sobra alguém, promove o próximo por id
    /// (determinístico — nunca "o primeiro da lista" por ordem de inserção acidental).</summary>
    public void RemoveMember(NpcId npc)
    {
        _members.Remove(npc);
        if (Head == npc && _members.Count > 0)
            Head = _members.OrderBy(m => m.Value).First();
        TouchResidents();
    }

    /// <summary>Passa a chefia a um membro da casa (#192: a de quem mora nela por família, não a de quem serve).</summary>
    public void PassHeadTo(NpcId npc)
    {
        if (!_members.Contains(npc)) throw new ArgumentException("Head precisa estar entre os Members", nameof(npc));
        Head = npc;
    }

    /// <summary>Muda a cidade do household — mesmo SPEC_DEVIATION de
    /// <see cref="Npc.JoinCity"/>: sem lista de membros a limpar, um único mutador basta.</summary>
    public void JoinCity(CityId city)
    {
        City = city;
        TouchLocationVersion();
    }

    /// <summary>Muda a cidade e fixa a residência estável do household no novo assentamento.</summary>
    public void JoinCity(CityId city, CellCoord residence)
    {
        City = city;
        Location = residence;
        ShelterSinceTick = null; // o abrigo ficou para trás
        TouchLocationVersion();
    }

    /// <summary>Redireciona origem/destino de migração quando uma cidade é absorvida.</summary>
    public void ReplaceCityReference(CityId from, CityId to)
    {
        if (City == from) { City = to; TouchLocationVersion(); }
        if (PendingRelocationCity == from) PendingRelocationCity = to;
        if (PendingRelocationCity == City) PendingRelocationCity = null;
    }

    /// <summary>Inicia migração para <paramref name="destination"/> sem mudar <see cref="City"/>
    /// até a chegada.</summary>
    public void BeginRelocation(CityId destination) => PendingRelocationCity = destination;

    /// <summary>Conclui migração após chegada de todos os membros vivos.</summary>
    public void CompleteRelocation(CityId destination)
    {
        City = destination;
        TouchLocationVersion();
        PendingRelocationCity = null;
    }

    /// <summary>Conclui migração e atualiza a residência usada por sono, água e decisões futuras.</summary>
    public void CompleteRelocation(CityId destination, CellCoord residence)
    {
        City = destination;
        Location = residence;
        ShelterSinceTick = null;
        TouchLocationVersion();
        PendingRelocationCity = null;
    }
}
