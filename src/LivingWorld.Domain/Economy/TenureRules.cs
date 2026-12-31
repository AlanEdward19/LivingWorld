namespace LivingWorld.Domain.Economy;

/// <summary>#171: posse de casa e de terra arável. No começo a terra é da comuna e cada família é dona da casa em que mora. Os números são
/// estimativas de jogo com fonte a conferir (a terra vendida por anos de renda e a renda como parte da colheita são práticas medievais).
/// Nulo em <see cref="EconomyRules.Tenure"/>: ninguém é dono de casa nem de terra, como antes.</summary>
public sealed record TenureRules
{
    public static TenureRules Default { get; } = new();

    /// <summary>Material da obra da casa, como fração do trabalho dela.</summary>
    public double MaterialShare { get; init; } = 0.5;
    /// <summary>Área (células × andares) da casa que custa a obra de referência do cenário.</summary>
    public int ReferenceCells { get; init; } = 48;
    /// <summary>Anos em que a casa se gasta até o pior estado, e quanto ela ainda vale nele.</summary>
    public double HouseLifeYears { get; init; } = 60;
    public double WorstState { get; init; } = 0.4;
    /// <summary>Quanto o preço reage à procura: famílias sem casa menos casas vazias, por casa da cidade.</summary>
    public double DemandSensitivity { get; init; } = 2;
    public double MinDemand { get; init; } = 0.5;
    public double MaxDemand { get; init; } = 2;
    /// <summary>Aluguel do mês, como fração do preço, e a maior parte do salário da família que ele toma.</summary>
    public double RentYieldPerMonth { get; init; } = 0.008;
    public double MaxRentShare { get; init; } = 0.3;
    /// <summary>Meses de aluguel atrasado que o dono tolera, e dias que quem perde a casa tem para achar outra.</summary>
    public int GraceMonths { get; init; } = 3;
    public int NoticeDays { get; init; } = 30;

    /// <summary>Hectares e células de chão de uma parcela (as células são o lugar dela no mapa, em escala de desenho).</summary>
    public double ParcelHectares { get; init; } = 3.5;
    public int ParcelCells { get; init; } = 18;
    /// <summary>Renda anual da parcela, como parte da colheita dela, e quantos anos de renda ela custa.</summary>
    public double LandRentShare { get; init; } = 0.1;
    public double LandYears { get; init; } = 15;
    /// <summary>Até que parte da terra da cidade pode deixar de ser comum.</summary>
    public double MaxPrivateLand { get; init; } = 0.5;
    /// <summary>Hectares que uma família junta comprando da comuna ou de quem vende (a herança e a penhora não olham isto): por volta de uma
    /// <i>virgate</i>, o lote de uma família camponesa inteira na Inglaterra medieval (~12 ha), a conferir.</summary>
    public double MaxHoldingHectares { get; init; } = 14;

    /// <summary>Confiança que a casa ou a terra em garantia dá ao credor, e quanto do medo dele ela tira (0 a 1).</summary>
    public double PledgeTrust { get; init; } = 20;
    public double PledgeEase { get; init; } = 0.5;

    /// <summary>Corte (AD-150): dias de jornal devidos a partir dos quais o credor a procura, meses do pagamento que ela manda fazer e a
    /// maior parte da renda do devedor que a parcela toma. Meses 0 = a dívida não é caso de corte.</summary>
    public int CourtMinDays { get; init; } = 10;
    public int CourtMonths { get; init; } = 36;
    public double CourtIncomeShare { get; init; } = 0.25;

    /// <summary>Má fama de quem é levado à corte por dívida (0 a 100).</summary>
    public int CourtInfamy { get; init; } = 5;

    /// <summary>O primeiro número fora do domínio, ou nulo.</summary>
    public string? Invalid() =>
        !(MaterialShare >= 0) ? nameof(MaterialShare)
        : ReferenceCells < 1 ? nameof(ReferenceCells)
        : !(HouseLifeYears > 0) ? nameof(HouseLifeYears)
        : !(WorstState is > 0 and <= 1) ? nameof(WorstState)
        : !(DemandSensitivity >= 0) ? nameof(DemandSensitivity)
        : !(MinDemand > 0 && MinDemand <= 1) ? nameof(MinDemand)
        : !(MaxDemand >= 1) ? nameof(MaxDemand)
        : !(RentYieldPerMonth is > 0 and <= 1) ? nameof(RentYieldPerMonth)
        : !(MaxRentShare is > 0 and <= 1) ? nameof(MaxRentShare)
        : GraceMonths < 0 ? nameof(GraceMonths)
        : NoticeDays < 1 ? nameof(NoticeDays)
        : !(ParcelHectares > 0) ? nameof(ParcelHectares)
        : ParcelCells < 1 ? nameof(ParcelCells)
        : !(LandRentShare is > 0 and < 1) ? nameof(LandRentShare)
        : !(LandYears > 0) ? nameof(LandYears)
        : !(MaxPrivateLand is >= 0 and <= 1) ? nameof(MaxPrivateLand)
        : !(MaxHoldingHectares >= 0) ? nameof(MaxHoldingHectares)
        : !(PledgeTrust >= 0) ? nameof(PledgeTrust)
        : !(PledgeEase is >= 0 and <= 1) ? nameof(PledgeEase)
        : CourtMinDays < 0 ? nameof(CourtMinDays)
        : CourtMonths < 0 ? nameof(CourtMonths)
        : CourtInfamy is < 0 or > 100 ? nameof(CourtInfamy)
        : !(CourtIncomeShare is > 0 and <= 1) ? nameof(CourtIncomeShare) : null;
}
