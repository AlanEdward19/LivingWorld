using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Emergencies;

/// <summary>#1369: uma linha aérea do cenário: o avião que cruza o mapa em hora certa. O desgaste de cada voo só some com a revisão, que a cidade paga a uma
/// oficina (o tipo de lugar <see cref="Workshop"/>) com gente trabalhando; sem dinheiro ou sem oficina, ele segue voando gasto, e é daí que vem a pane.</summary>
public sealed record FlightLine(string Id, string Name, IReadOnlyList<int> From, IReadOnlyList<int> To)
{
    public double HeightM { get; init; } = 160;
    public double Mps { get; init; } = 60;

    /// <summary>As horas do dia (0–23) em que ele passa.</summary>
    public IReadOnlyList<int> Hours { get; init; } = [9, 17];

    /// <summary>Pessoas a bordo: gente de fora do mapa.</summary>
    public int Aboard { get; init; } = 12;

    /// <summary>Quantos milésimos de desgaste cada voo soma, e a partir de quanto a pane pode vir.</summary>
    public int WearPm { get; init; } = 6;
    public int FailsFromPm { get; init; } = 400;

    /// <summary>Quanto custa a revisão, de quantos em quantos dias ela vence e o tipo de lugar que a faz.</summary>
    public int ServicePrice { get; init; } = 60;
    public int ServiceDays { get; init; } = 30;
    public int Workshop { get; init; } = -1;
    public double MassKg { get; init; } = 9000;

    /// <summary>#1504: o que cruza o céu: nulo é avião; <see cref="Airship"/> é dirigível, lento e baixo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Craft { get; init; }

    public const string Airship = "airship";
}

/// <summary>#1426: a gaveta e o risco. <c>CounterDays</c> e <c>BackDays</c>: quantos dias de folha ficam no prédio de quem vende no balcão e de quem não vende; o resto está no banco. O risco soma
/// <c>StaffRisk</c> por pessoa que trabalha ali, <c>GuardRisk</c> se há um posto da guarda a até <c>GuardCells</c>, e <c>AlertRisk</c> para quem acabou de ser roubado, sumindo em <c>AlertDays</c>;
/// <c>StreetRisk</c> é o de alguém só na rua, à noite. Risco 1 = pego metade das vezes. <c>StakeDays</c>: quanto a pena vale, em dias de salário, para quem for pego; outro tanto para quem tem emprego e outro para quem tem família.</summary>
public sealed record TillRules
{
    public static TillRules Default { get; } = new();

    public double CounterDays { get; init; } = 4;
    public double BackDays { get; init; } = 0.1;
    public double StaffRisk { get; init; } = 0.2;
    public double GuardRisk { get; init; } = 1;
    public int GuardCells { get; init; } = 40;
    public double AlertRisk { get; init; } = 3;
    public int AlertDays { get; init; } = 90;
    public double StreetRisk { get; init; } = 0.3;
    public double StakeDays { get; init; } = 3;

    /// <summary>Quantos dias do próprio ganho uma pessoa carrega na rua: o assalto só leva isso. Sem o valor, leva sete décimos do que ela tem (o mundo em que não se guarda dinheiro fora do corpo).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? PocketDays { get; init; }

    /// <summary>Os tipos de lugar que fogem à regra: o banco e a joalheria guardam mais e são mais vigiados; a delegacia é o posto da guarda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TillType>? Types { get; init; }

    public string? Problem()
    {
        if (CounterDays is < 0 or > 365 || BackDays is < 0 or > 365 || StakeDays is < 0 or > 3650 || AlertDays is < 0 or > 365 || GuardCells < 0) return "Emergencies.Tills: CounterDays, BackDays e AlertDays vão de 0 a 365, StakeDays de 0 a 3650 e GuardCells a partir de 0";
        if (PocketDays is < 0 or > 365) return "Emergencies.Tills: PocketDays vai de 0 a 365";
        if (StaffRisk is < 0 or > 1000 || GuardRisk is < 0 or > 1000 || AlertRisk is < 0 or > 1000 || StreetRisk is < 0 or > 1000) return "Emergencies.Tills: StaffRisk, GuardRisk, AlertRisk e StreetRisk vão de 0 a 1000";
        var types = Types ?? [];
        return types.Any(t => t.LocationType < 0 || t.Days is < 0 or > 365 || t.Coins < 0 || t.Risk is < 0 or > 1000) || types.GroupBy(t => t.LocationType).Any(g => g.Count() > 1)
            ? "Emergencies.Tills.Types: cada tipo de lugar uma vez, com Days 0–365, Coins a partir de 0 e Risk 0–1000" : null;
    }
}

/// <summary>#1426: um tipo de lugar que guarda no prédio outra quantia: <c>Days</c> de folha mais <c>Coins</c> moedas de cofre; <c>Risk</c> é a vigilância, e <c>Guard</c> diz que ali fica a guarda.</summary>
public sealed record TillType(int LocationType)
{
    public double? Days { get; init; }
    public long Coins { get; init; }
    public double Risk { get; init; }
    public bool Guard { get; init; }
}

/// <summary>#1369: as emergências em que alguém pode ajudar (bloco opcional <c>Emergencies</c>; ausente = nada muda no mundo nem no hash). Nenhuma nasce do nada: o assalto vem da fome, da
/// dívida ou da falta de dinheiro de quem o temperamento leva a isso; quem sobe a um telhado está de luto fundo; o avião cai por desgaste. As taxas são por ano de quem já está nessa situação.</summary>
public sealed record EmergencyRules
{
    public bool Enabled { get; init; } = true;

    /// <summary>Quem passa aperto sem ser pobre de tudo: tem no bolso menos que esta parte do que um adulto da cidade tem em média.</summary>
    public double FarBelowMean { get; init; } = 0.25;

    /// <summary>Assalto à mão armada na rua: chance por ano (vezes o aperto e o temperamento), quanto a vítima precisa ter no bolso e quanto a cena dura.</summary>
    public double HoldupPerYear { get; init; } = 6;
    public int HoldupPurse { get; init; } = 10;
    public int HoldupSeconds { get; init; } = 90;

    /// <summary>Roubo a caixa com gente dentro: de quem está endividado ou vive disso; quanto se imagina que haja na gaveta para valer o risco, quanto dela se leva e quanto dura.</summary>
    public double RobberyPerYear { get; init; } = 2;
    public int RobberyTill { get; init; } = 150;
    public double RobberyShare { get; init; } = 0.6;
    public int RobberyMinutes { get; init; } = 7;

    /// <summary>#1426: o que fica na gaveta e quanto o risco pesa para quem escolhe onde roubar. Sem dado, os valores de <see cref="TillRules"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public TillRules? Tills { get; init; }
    [JsonIgnore] public TillRules TillsOr => Tills ?? TillRules.Default;

    /// <summary>Alguém no alto de um prédio: chance por ano de quem tem o luto acima do mínimo, de que altura para cima e quanto tempo há para chegar até ele.</summary>
    public double LedgePerYear { get; init; } = 3.0;
    public double LedgeGrief { get; init; } = 0.55;
    public int LedgeFloors { get; init; } = 3;
    public int LedgeMinutes { get; init; } = 25;

    /// <summary>Até onde (células) um vizinho ouve e pode acudir.</summary>
    public int HelpCells { get; init; } = 25;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<FlightLine>? Flights { get; init; }

    public string? Problem()
    {
        if (HoldupPerYear < 0 || RobberyPerYear < 0 || LedgePerYear < 0) return "Emergencies: as chances por ano não podem ser negativas";
        if (HoldupSeconds is < 20 or > 3600 || RobberyMinutes is < 1 or > 120 || LedgeMinutes is < 2 or > 240) return "Emergencies: a duração das cenas está fora do domínio (HoldupSeconds 20–3600, RobberyMinutes 1–120, LedgeMinutes 2–240)";
        if (FarBelowMean is < 0 or > 1 || RobberyShare is < 0 or > 1 || LedgeGrief is <= 0 or > 1 || LedgeFloors < 2 || HelpCells < 0) return "Emergencies: FarBelowMean e RobberyShare vão de 0 a 1, LedgeGrief acima de 0 até 1, LedgeFloors a partir de 2 e HelpCells a partir de 0";
        if (Tills?.Problem() is { } tills) return tills;
        foreach (var line in Flights ?? [])
        {
            if (string.IsNullOrWhiteSpace(line.Id) || line.From is not { Count: 2 } || line.To is not { Count: 2 }) return "Emergencies.Flights: cada linha tem Id, Name, From [x, y] e To [x, y]";
            if (line.HeightM is < 40 or > 2000 || line.Mps is < 2 or > 400 || line.Craft is not (null or FlightLine.Airship) || line.Hours.Any(h => h is < 0 or > 23) || line.WearPm < 0 || line.FailsFromPm is < 1 or > 1000 || line.ServiceDays < 1 || line.MassKg <= 0)
                return $"Emergencies.Flights '{line.Id}': HeightM 40–2000, Mps 2–400, Craft ausente ou airship, Hours 0–23, WearPm a partir de 0, FailsFromPm 1–1000, ServiceDays a partir de 1 e MassKg acima de 0";
        }
        return (Flights ?? []).GroupBy(f => f.Id).Any(g => g.Count() > 1) ? "Emergencies.Flights: Id repetido" : null;
    }
}
