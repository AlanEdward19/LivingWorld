using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#955: os prazos das propostas que a vida faz a quem um jogador conduz. Escolhas do modelo; o cenário troca (<c>Players.Offers</c>).</summary>
public sealed record LifeOfferRules
{
    public static readonly LifeOfferRules Default = new();

    /// <summary>Dias para responder ao que pode esperar (casar, mudar, uma sociedade).</summary>
    public int AnswerDays { get; init; } = 7;

    /// <summary>Dias para responder ao que não espera (o peixe do vizinho, um dia de trabalho, a peça exposta).</summary>
    public int UrgentDays { get; init; } = 1;

    /// <summary>Dias sem repetir a mesma proposta depois de recusada ou vencida.</summary>
    public int QuietDays { get; init; } = 90;

    /// <summary>Meses que vale a decisão de tentar ter um filho.</summary>
    public int ChildMonths { get; init; } = 12;

    /// <summary>Dias que vale o sim dado a quem ainda vai abrir o negócio (o dinheiro só sai quando ele abre).</summary>
    public int PledgeDays { get; init; } = 60;

    /// <summary>Meses que vale o sim a receber gente na casa que serve mesa ou aluga cama (#186); depois a pergunta volta. Nulo: <see cref="HostMonthsOrDefault"/>, e fica fora do salvo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? HostMonths { get; init; }

    /// <summary>O prazo que vale quando o cenário não diz: um ano.</summary>
    [JsonIgnore]
    public int HostMonthsOrDefault => HostMonths ?? 12;

    /// <summary>O campo fora da faixa, com o nome dele; nulo se tudo vale.</summary>
    public string? Problem() =>
        AnswerDays is < 1 or > 365 ? "AnswerDays: deve ficar entre 1 e 365"
        : UrgentDays is < 1 or > 30 ? "UrgentDays: deve ficar entre 1 e 30"
        : QuietDays is < 0 or > 3650 ? "QuietDays: deve ficar entre 0 e 3650"
        : ChildMonths is < 1 or > 120 ? "ChildMonths: deve ficar entre 1 e 120"
        : HostMonths is < 1 or > 120 ? "HostMonths: deve ficar entre 1 e 120"
        : PledgeDays is < 1 or > 365 ? "PledgeDays: deve ficar entre 1 e 365" : null;
}
