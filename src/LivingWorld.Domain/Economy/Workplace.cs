using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Economy;

/// <summary>Local de produção/estoque/mercado — uma única entidade cobre
/// casa de trabalho, celeiro, loja, mercado e oficina; o papel é decidido pelo
/// <see cref="LocationType"/> do catálogo do cenário, não por subclasse. Mesmo molde de
/// <see cref="Household"/> (lista + construtor único de reidratação).</summary>
public sealed class Workplace
{
    public WorkplaceId Id { get; }
    public LocationType LocationType { get; }
    public CellCoord Location { get; }
    public int MaxVacancies { get; }

    /// <summary>Cidade proprietária deste workplace (dynamic-city-growth, ghost-town fix) — mesmo
    /// molde de <see cref="Building.City"/>/<see cref="Npc.City"/>. Default (Guid vazio) para
    /// workplaces autorados em cenário sem cidade associada, mesmo comportamento de antes desta
    /// mudança.</summary>
    public CityId City { get; private set; }

    /// <summary>Prédio onde este local funciona; <c>null</c> para workplace legado sem edifício.
    /// <see cref="Location"/> é a origem do footprint desse prédio.</summary>
    public BuildingId? Building { get; private set; }

    /// <summary>Dono da oficina (estate-inheritance, AD-144): recebe o lucro acima da reserva de giro, e quem herda o espólio
    /// dele herda também a oficina. Entra pela regra de fundação (o mestre do ofício), por autoria do cenário ou por herança;
    /// <c>null</c> é oficina sem dono (terra comum, obra da cidade), cujo excedente vai ao tesouro da cidade.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NpcId? Owner { get; private set; }

    private readonly List<NpcId> _employees;
    public IReadOnlyList<NpcId> Employees => _employees;

    private readonly Dictionary<ResourceType, long> _stock;
    public IReadOnlyDictionary<ResourceType, long> Stock => _stock;

    public Money Treasury { get; private set; }

    private readonly Dictionary<ResourceType, long> _prices;

    /// <summary>Só relevante quando <see cref="LocationType"/> está em
    /// <see cref="EconomyCatalog.MarketLocationTypeIds"/> — vazio caso contrário.</summary>
    public IReadOnlyDictionary<ResourceType, long> Prices => _prices;

    public Workplace(
        WorkplaceId id, LocationType locationType, CellCoord location, int maxVacancies,
        IReadOnlyList<NpcId> employees, IReadOnlyDictionary<ResourceType, long> stock, Money treasury,
        IReadOnlyDictionary<ResourceType, long> prices, CityId city = default, BuildingId? building = null,
        NpcId? owner = null, bool payrollFailed = false, IReadOnlyList<BoardDebt>? board = null,
        IReadOnlyList<WorkplaceStake>? partners = null, bool closed = false, bool rationedSale = false)
    {
        Closed = closed;
        RationedSale = rationedSale;
        _partners = partners is null ? [] : partners.Where(p => p.Basis > 0).OrderBy(p => p.Npc.Value).ToList();
        _board = board is null ? [] : board.Where(d => d.Owed > 0).OrderBy(d => d.Npc.Value).ToList();
        Id = id;
        LocationType = locationType;
        Location = location;
        MaxVacancies = maxVacancies;
        _employees = employees.ToList();
        _stock = new Dictionary<ResourceType, long>(stock);
        Treasury = treasury;
        _prices = new Dictionary<ResourceType, long>(prices);
        City = city;
        Building = building;
        Owner = owner;
        PayrollFailed = payrollFailed;
    }

    /// <summary>A última folha não fechou (AD-128): enquanto for verdade, quem trabalha aqui procura outro emprego e ninguém
    /// novo entra. Oficina recém-aberta nasce sem a marca, então contrata mesmo sem caixa: só perde gente se não pagar.</summary>
    public bool PayrollFailed { get; private set; }

    public void SetPayrollFailed(bool failed) => PayrollFailed = failed;

    /// <summary>Fechada por falência (AD-155): o estoque foi vendido, o caixa foi aos credores e a gente saiu. Não contrata, não
    /// paga folha e a cidade não a cobre; o prédio segue de quem ficou com ele (o dono, ou o credor que tinha a garantia), que
    /// pode reabrir com capital novo. Falso fica fora do snapshot (o de antes fica igual).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Closed { get; private set; }

    /// <summary>AD-182 (08c item 148): o celeiro desta venda solta menos do que ela pediria (carestia): o vendedor reparte, cada
    /// compra de comida leva no máximo a ração de poucos dias da casa (<c>AgricultureRules.DearthSaleDays</c>). Falso fica fora do
    /// snapshot.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool RationedSale { get; private set; }

    public void SetRationedSale(bool rationed) => RationedSale = rationed;

    /// <summary>#168: quando o celeiro daqui foi reformado pela obra da cidade (guarda melhor o grão até se gastar); 0 = nunca, fora do
    /// snapshot.</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public long GranaryTick { get; private set; }

    public void RenewGranary(long tick) => GranaryTick = Math.Max(1, tick);

    /// <summary>#170: o que a oficina paga, em milésimos do salário da tabela (1000 = a tabela).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int WagePm => 1000 + WageOffPm;

    /// <summary>A distância da tabela, que é o que o snapshot guarda (0 fica fora dele).</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int WageOffPm { get; private set; }

    public void SetWagePm(int pm) => WageOffPm = pm - 1000;

    /// <summary>#170: a parte de cada empregado na folha, em volta de 1, pela habilidade e pelo gosto; nulo = todos iguais.</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SortedDictionary<long, double>? WageShares { get; private set; }

    public double WageShareOf(NpcId npc) => WageShares is { } shares && shares.TryGetValue(npc.Value, out double share) ? share : 1;
    public void SetWageShare(NpcId npc, double share) => (WageShares ??= [])[npc.Value] = share;
    public void ClearWageShares() => WageShares = null;

    /// <summary>#170: meses seguidos com mais mãos do que a encomenda paga.</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int SlackMonths { get; private set; }

    public void SetSlackMonths(int months) => SlackMonths = months;

    /// <summary>#170: o preço da comida a que a freguesia desta venda está acostumada (0 = ainda nenhum).</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public double UsualFoodPrice { get; private set; }

    public void SetUsualFoodPrice(double price) => UsualFoodPrice = price;

    public void SetClosed(bool closed)
    {
        Closed = closed;
        if (closed) PayrollFailed = true;
    }

    private readonly List<BoardDebt> _board;

    /// <summary>Caderneta das refeições dadas pelo empregador (AD-151): o que cada pessoa comeu do estoque daqui e ainda não foi
    /// descontado do salário, em moeda, em ordem de id. Nulo quando vazia (snapshot de antes fica igual).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BoardDebt>? Board => _board.Count == 0 ? null : _board;

    public long BoardOwedBy(NpcId npc)
    {
        int i = BoardIndex(npc);
        return i >= 0 ? _board[i].Owed : 0;
    }

    /// <summary>Soma (ou, negativo, abate) o que <paramref name="npc"/> deve de refeições; zero sai da caderneta.</summary>
    public void AddBoard(NpcId npc, long amount)
    {
        if (amount == 0) return;
        int i = BoardIndex(npc);
        long owed = (i >= 0 ? _board[i].Owed : 0) + amount;
        if (owed < 0) throw new InvalidOperationException("Board: abatimento maior que a dívida");
        if (i >= 0)
        {
            if (owed == 0) _board.RemoveAt(i);
            else _board[i] = new BoardDebt(npc, owed);
        }
        else if (owed > 0) _board.Insert(~i, new BoardDebt(npc, owed));
    }

    private int BoardIndex(NpcId npc)
    {
        int lo = 0, hi = _board.Count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            long v = _board[mid].Npc.Value;
            if (v == npc.Value) return mid;
            if (v < npc.Value) lo = mid + 1; else hi = mid - 1;
        }
        return ~lo;
    }

    /// <summary>Falha quando <see cref="Employees"/> já está no teto de
    /// <see cref="MaxVacancies"/> — nunca aceita além da vaga declarada.</summary>
    public Result<Unit> Hire(NpcId npc)
    {
        if (_employees.Count >= MaxVacancies)
            return Result<Unit>.Fail("Employees: MaxVacancies atingido");

        if (!_employees.Contains(npc))
            _employees.Add(npc);
        return Result<Unit>.Ok(Unit.Value);
    }

    public void Fire(NpcId npc) => _employees.Remove(npc);

    public void JoinCity(CityId city) => City = city;

    public void AssignOwner(NpcId? owner) => Owner = owner;

    private readonly List<WorkplaceStake> _partners;

    /// <summary>Sócios que puseram dinheiro na abertura (AD-152) e a cota de cada um no lucro, em décimos de milésimo
    /// (<see cref="WorkplaceStake.Whole"/> = tudo); o dono leva o resto. Nulo quando não há sócio (snapshot de antes fica igual).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<WorkplaceStake>? Partners => _partners.Count == 0 ? null : _partners;

    /// <summary>Troca as cotas inteiras (abertura, ou a cota de um sócio morto que passa aos herdeiros): soma por pessoa, ordem de id,
    /// cota zero sai. Recusa somar mais que o todo.</summary>
    public void SetPartners(IEnumerable<WorkplaceStake> stakes)
    {
        var merged = stakes.Where(s => s.Basis > 0).GroupBy(s => s.Npc.Value)
            .Select(g => new WorkplaceStake(g.First().Npc, g.Sum(s => s.Basis))).OrderBy(s => s.Npc.Value).ToList();
        if (merged.Sum(s => (long)s.Basis) > WorkplaceStake.Whole)
            throw new InvalidOperationException("Partners: cotas somam mais que o todo");
        _partners.Clear();
        _partners.AddRange(merged);
    }

    /// <summary>Soma até o limite de <see cref="EconomyRules.CapacityOf"/>; devolve as unidades
    /// perdidas por excesso de capacidade — nunca descartadas em silêncio, o chamador
    /// é quem decide registrar a perda como evento.</summary>
    public long Deposit(ResourceType resource, long amount, EconomyRules rules) =>
        ResourceStock.Deposit(_stock, resource, amount, rules.CapacityOf(resource, LocationType));

    /// <summary>Falha sem mutar o estoque quando insuficiente — nunca fica negativo.</summary>
    public Result<long> Withdraw(ResourceType resource, long amount) => ResourceStock.Withdraw(_stock, resource, amount);

    /// <summary>Recalculado pelo <c>MarketPricingSystem</c> — só relevante quando este
    /// <see cref="Workplace"/> é mercado (<see cref="EconomyCatalog.MarketLocationTypeIds"/>).</summary>
    public void SetPrice(ResourceType resource, long price) => _prices[resource] = price;

    /// <summary>#1504: o que entrou no caixa desde a última cobrança de uma família do crime. Nulo (e fora do snapshot) onde ninguém cobra proteção.</summary>
    [System.Text.Json.Serialization.JsonInclude]
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? TakenIn { get; private set; }

    public void CountTakings() => TakenIn = 0;

    public void CreditTreasury(Money amount)
    {
        Treasury += amount;
        if (TakenIn is { } sum) TakenIn = sum + amount.Amount;
    }

    /// <summary>Delega a <see cref="Money.TryDebit"/> — falha deixa <see cref="Treasury"/>
    /// byte-idêntica ao estado anterior.</summary>
    public Result<Money> TryDebitTreasury(Money amount)
    {
        var result = Treasury.TryDebit(amount);
        if (result.IsSuccess)
            Treasury = result.Value;
        return result;
    }
}

/// <summary>Cota de um sócio no lucro de uma oficina (AD-152), em décimos de milésimo do todo.</summary>
public readonly record struct WorkplaceStake(NpcId Npc, int Basis)
{
    public const int Whole = 10_000;
}

/// <summary>Uma linha da caderneta de refeições (AD-151): quem comeu e quanto deve, em moeda.</summary>
public readonly record struct BoardDebt(NpcId Npc, long Owed);
