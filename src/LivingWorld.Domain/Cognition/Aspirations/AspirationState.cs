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

    /// <summary>O evento em que ela começou a querer isto: a causa do desfecho.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long EventId { get; init; }

    /// <summary>A última meta de que desistiu: não volta a ela na escolha seguinte.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Dropped { get; init; }
}
