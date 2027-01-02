namespace LivingWorld.Domain.Organizations;

/// <summary>#1504: a família do crime empresta a juro alto (<c>Organizations.Types[].Racket.Loans</c>). Procura-a quem trabalha e ficou sem dinheiro para a comida da casa; a moeda sai da caixa dela e volta em
/// parcelas. Nulo = a família não empresta.</summary>
public sealed record SharkLoanRules
{
    /// <summary>O acréscimo por mês de prazo, sobre o que se pegou, e em quantos meses se devolve.</summary>
    public double MonthlyCharge { get; init; } = 0.2;
    public int TermMonths { get; init; } = 5;

    /// <summary>O acréscimo e as multas nunca passam de tantas vezes o que se pegou: a dívida para de crescer.</summary>
    public double MaxCharge { get; init; } = 2;

    /// <summary>A parte do que a família tem (a caixa mais o que já emprestou) que pode estar na rua.</summary>
    public double FundShare { get; init; } = 0.4;

    /// <summary>Pega quem tem em casa menos moeda do que tantos dias de comida de todos, e pega o bastante para tantos dias.</summary>
    public int NeedDays { get; init; } = 15;
    public int AskDays { get; init; } = 45;

    /// <summary>A cobrança leva o que houver na carteira, menos tantos dias de comida da casa.</summary>
    public int LeaveDays { get; init; } = 3;

    /// <summary>Depois de tantos meses seguidos sem a parcela inteira, quem cobra vai atrás, e volta a cada tantos meses.</summary>
    public int ViolentAfter { get; init; } = 2;

    public string? Validate() =>
        !(MonthlyCharge is >= 0 and <= 2) ? "MonthlyCharge: fora de [0,2]"
        : TermMonths is < 1 or > 60 ? "TermMonths: fora de [1,60]"
        : !(MaxCharge is >= 0 and <= 10) ? "MaxCharge: fora de [0,10]"
        : MonthlyCharge * TermMonths > MaxCharge ? "MaxCharge: menor que o acréscimo do prazo inteiro"
        : !(FundShare is >= 0 and <= 1) ? "FundShare: fora de [0,1]"
        : NeedDays < 1 || AskDays < 1 || LeaveDays < 0 ? "NeedDays/AskDays/LeaveDays: valor inválido"
        : ViolentAfter < 1 ? "ViolentAfter: deve ser >= 1" : null;
}

/// <summary>#1504: o que alguém deve à família. <see cref="Balance"/> é o que falta: o que pegou, mais o acréscimo e as multas, menos o pago.</summary>
public sealed class SharkDebt
{
    public long Npc { get; set; }
    public long Principal { get; set; }
    public long Balance { get; set; }
    public long Installment { get; set; }
    public long Charged { get; set; }
    public long Paid { get; set; }
    public long Tick { get; set; }

    /// <summary>Meses seguidos sem a parcela inteira.</summary>
    public int Missed { get; set; }
}
