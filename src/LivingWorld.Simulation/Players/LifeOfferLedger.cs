using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Players;

/// <summary>#955: uma proposta da vida a quem um jogador conduz. <c>Text</c> e <c>Change</c> trazem <c>{who}</c> no lugar do nome de quem propõe (o jogador
/// pode ainda não o saber, #209). <c>Subject</c>, <c>Place</c>, <c>Amount</c> e <c>Months</c> são os dados que a resposta usa, conforme o tipo.</summary>
public sealed record LifeOffer(long Id, string Kind, long To, string Text, string Change, long AtTick, long UntilTick)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? From { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Subject { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Place { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Amount { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Months { get; init; }

    /// <summary>O jogador já foi avisado (o evento saiu e o tempo voltou a 1×).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Told { get; init; }

    /// <summary>O jogador pediu para ver depois: segue aberta até o prazo, sem ficar à frente das outras.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Later { get; init; }
}

/// <summary>Uma resposta que ainda vale: o não (<c>Yes</c> falso) cala a mesma proposta; o sim deixa quem propôs contar com ela, até <c>UntilTick</c>.</summary>
public sealed record LifeAnswer(long Npc, string Key, bool Yes, long Amount, long UntilTick);

/// <summary>As propostas abertas e as respostas que ainda valem. Nulo no mundo enquanto ninguém conduzido recebeu nenhuma: o mundo sem jogador fica com o hash de antes.</summary>
public sealed class LifeOfferLedger
{
    public long NextId { get; set; } = 1;
    public List<LifeOffer> Open { get; set; } = [];
    public List<LifeAnswer> Answers { get; set; } = [];
}
