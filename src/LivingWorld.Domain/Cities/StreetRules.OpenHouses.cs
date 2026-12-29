namespace LivingWorld.Domain.Cities;

/// <summary>#186: a casa que passa a atender gente de fora. Quem tem casa com espaço de sobra vê falta não atendida perto dela (gente
/// sozinha com moeda, gente apertada em casa cheia ou sem teto), faz a conta e decide; a casa ganha mesa ou cama por obra paga. O nome
/// e a função saem do que rende. Ver <c>docs/domain/open-houses.md</c>.</summary>
public sealed record OpenHouseRules
{
    /// <summary>Até onde, em células (de 1,5 m) entre as casas, se vê a falta dos outros e se vai à mesa de alguém.</summary>
    public int ReachCells { get; init; } = 24;
    /// <summary>A partir de quantas células de casa quem passa a noite fora procura cama de aluguel.</summary>
    public int LodgeCells { get; init; } = 200;
    /// <summary>Piso que cada morador ocupa, cada lugar à mesa e cada cama de aluguel, em células.</summary>
    public int CellsPerMember { get; init; } = 4;
    public int CellsPerSeat { get; init; } = 2;
    public int CellsPerBed { get; init; } = 4;
    /// <summary>Quantos lugares e camas a casa prepara no máximo de uma vez.</summary>
    public int MaxSeats { get; init; } = 8;
    public int MaxBeds { get; init; } = 3;
    /// <summary>Horas de obra e unidades de material (o da casa) por lugar e por cama.</summary>
    public int SeatHours { get; init; } = 8;
    public int BedHours { get; init; } = 16;
    public int UnitsPerPlace { get; init; } = 1;
    /// <summary>Preço da refeição servida, em milésimos do preço da comida no mercado: o que passa é o trabalho de quem serve.</summary>
    public int MealPricePm { get; init; } = 1500;
    /// <summary>Preço da comida levada da porta, em milésimos do preço do mercado.</summary>
    public int GoodsPricePm { get; init; } = 1200;
    /// <summary>Aluguel da cama por mês, em dias de jornal.</summary>
    public int BedRentDays { get; init; } = 4;
    /// <summary>Quantas vezes por mês quem está só volta à mesa, na conta de quem pensa em abrir.</summary>
    public int VisitsPerMonth { get; init; } = 6;
    /// <summary>Gente em falta, no mínimo, para alguém pensar em abrir.</summary>
    public int MinPeople { get; init; } = 2;
    /// <summary>Chance por mês de quem vê ganho igual a um mês de jornal, com ambição e gosto de risco no máximo.</summary>
    public double MonthlyChance { get; init; } = 0.5;
    /// <summary>Meses sem ninguém até fechar, e de aluguel atrasado até a cama ser pedida de volta.</summary>
    public int CloseMonths { get; init; } = 3;
    public int GraceMonths { get; init; } = 2;
    /// <summary>O escuro pesa menos contra ir a uma casa com luz e gente do que contra ir ao largo.</summary>
    public double DarkFactor { get; init; } = 0.6;
    /// <summary>Gente por andar a partir da qual o adulto solteiro procura cama fora (a mesma do aperto do bairro).</summary>
    public double CrowdPerFloor { get; init; } = 5;
    /// <summary>Quem abre oficina prepara a própria casa, ou divide uma oficina com espaço, se cabe: parte das horas da obra nova.</summary>
    public bool WorkshopInside { get; init; } = true;
    public int InsideHoursPm { get; init; } = 350;
    public int CellsPerWorker { get; init; } = 4;
    /// <summary>Dias de comida da própria família que a casa não vende nem serve enquanto a cozinha do celeiro está aberta (carestia, #191).</summary>
    public int DearthKeepDays { get; init; } = 8;
    /// <summary>Quem é da casa e está a estas células da entrada vê quem chega.</summary>
    public int HostCells { get; init; } = 6;
    /// <summary>Quanto a mesa aberta chama no tempo livre: o peso de sempre e quanto soma cada ponto de solidão (0–100).</summary>
    public double TableWeight { get; init; } = 10;
    public double TableLonely { get; init; } = 0.5;
    /// <summary>Quanto a mais a própria casa chama quem atende a mesa dela.</summary>
    public double KeeperHomeWeight { get; init; } = 30;
    /// <summary>Chance por mês de o único adulto sair para a cama alugada deixando crianças em casa, se não tivesse cuidado nem afeto por elas.</summary>
    public double LeaveChildrenChance { get; init; } = 0.2;
}

public sealed partial record StreetRules
{
    /// <summary>#186: a casa que atende gente de fora; nulo = nenhuma abre (o mundo de antes).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public OpenHouseRules? OpenHouses { get; init; }
}
