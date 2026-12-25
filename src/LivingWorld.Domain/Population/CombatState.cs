using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#234: a guarda em curso do corpo (esquiva ou bloqueio).</summary>
public enum CombatGuard { None = 0, Dodge = 1, Block = 2 }

/// <summary>#234: o que a pessoa atingida decidiu fazer (decisão do motor a partir de traços, saúde, vínculo e força).</summary>
public enum CombatReaction { None = 0, Recoil = 1, Flee = 2, Retaliate = 3, CallHelp = 4 }

/// <summary>#234: o resultado do último golpe recebido, para o cliente animar (acertou, esquivou, bloqueou, errou).</summary>
public enum CombatOutcome { None = 0, Hit = 1, Dodged = 2, Blocked = 3, Missed = 4 }

/// <summary>ADR-0073: quem começou contra a pessoa, e até quando devolver nele é defesa.</summary>
public sealed record CombatAggressor(long Id, long UntilMs);

/// <summary>#234: estado de combate do corpo (tempos em ms de mundo). Omitido do JSON (e do hash) enquanto nulo: quem nunca lutou
/// não muda. Canônico: a recarga, a guarda e a reação pendente alimentam decisões do motor.</summary>
public sealed record CombatState
{
    /// <summary>Instante em que o corpo pode golpear de novo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long StrikeReadyAtMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public CombatGuard Guard { get; init; }

    /// <summary>Até quando a guarda vale.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long GuardUntilMs { get; init; }

    /// <summary>Início da guarda (a janela vale de <see cref="GuardFromMs"/> a <see cref="GuardUntilMs"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long GuardFromMs { get; init; }

    /// <summary>Instante em que a guarda pode ser levantada de novo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long GuardReadyAtMs { get; init; }

    /// <summary>A reação de quem foi atingido e até quando ela dura (o cliente anima recuo, fuga, revide, pedido de ajuda).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public CombatReaction Reaction { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ReactionUntilMs { get; init; }

    /// <summary>Revide pendente: quando o golpe sai (a janela de quem apanhou em que o agressor pode se defender) e contra quem.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RetaliateAtMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long RetaliateTarget { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public CombatOutcome LastIncoming { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int LastIncomingDamage { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastIncomingAtMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastIncomingBy { get; init; }

    /// <summary>ADR-0073: preso (agarrado ou atado) por <see cref="HeldBy"/> até este instante: não anda, não salta, não viaja.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HeldUntilMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HeldBy { get; init; }

    /// <summary>ADR-0073: a quem responde com poder (revide ou defesa de outra pessoa) e até quando isso é defesa, não agressão.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AnswersTo { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long AnswersUntilMs { get; init; }

    /// <summary>#1158: por quem vai à luta com um poder que cobra do corpo; 0 = por si.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Defends { get; init; }

    /// <summary>ADR-0073: quem começou contra esta pessoa, do ataque mais antigo ao mais recente. Quem só devolveu não entra.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<CombatAggressor>? Aggressors { get; init; }

    /// <summary>#958: até quando o corpo conduzido ainda está na luta (golpe dado ou recebido há pouco). Só o corpo do jogador guarda.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long FightUntilMs { get; init; }

    /// <summary>#1191: o impacto que está movendo o corpo, ou que o deixou no chão; nulo de pé.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ThrownBody? Thrown { get; init; }
}
