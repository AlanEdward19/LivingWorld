using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cognition.Aspirations;

/// <summary>#148: o que a pessoa persegue agora (<see cref="Id"/> nulo: nada) e quando ela torna a pesar a própria vida. Um objeto por pessoa que já pesou; nulo antes disso
/// (fora do snapshot e do hash).</summary>
public sealed record AspirationState(long NextReviewTick)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Id { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long SinceTick { get; init; }

    /// <summary>O ofício que ela quis dominar (o de quando começou a querer); 0 nas outras metas.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Craft { get; init; }

    /// <summary>A cidade em que vivia quando começou a querer (a de onde quer sair, nas metas de mudar).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public Guid City { get; init; }

    /// <summary>As horas a mais que a meta pede no posto (cópia do dado, para o plano do dia não procurar o catálogo).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int ExtraHours { get; init; }

    /// <summary>As horas a mais que ela já fez de fato; nulo enquanto não fez nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ExtraStay? Stay { get; init; }

    /// <summary>O evento em que ela começou a querer isto: a causa do desfecho.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long EventId { get; init; }

    /// <summary>A última meta de que desistiu: não volta a ela na escolha seguinte.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Dropped { get; init; }
}

/// <summary>#148: o que ela ficou além do turno no posto <paramref name="Post"/>: até que instante já se contou, quanto (ms) falta entrar na folha e quanto foi no último dia
/// em que ficou. A folha e o rendimento saem daqui, e não da vontade: o dia em que não ficou não paga nem rende.</summary>
public sealed record ExtraStay(long Post, long UntilMs, long UnpaidMs, long LastMs);
