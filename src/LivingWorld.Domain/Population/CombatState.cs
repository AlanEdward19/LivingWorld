using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#234: a guarda em curso do corpo (esquiva ou bloqueio).</summary>
public enum CombatGuard { None = 0, Dodge = 1, Block = 2 }

/// <summary>#234: o que a pessoa atingida decidiu fazer (decisão do motor a partir de traços, saúde, vínculo e força).
/// #1460: encolher-se (sem para onde fugir), discutir (tirar satisfação, ralhar com a criança que bateu), ficar de olho em quem bateu; e, de quem viu, parar e olhar
/// ou ir para junto de quem apanhou.</summary>
public enum CombatReaction
{
    None = 0, Recoil = 1, Flee = 2, Retaliate = 3, CallHelp = 4, Cower = 5, Argue = 6, Wary = 7, Watch = 8, Aid = 9,
    /// <summary>#1461: achou morto alguém de quem gostava: ajoelha e chora junto dele.</summary>
    Mourn = 10
}

/// <summary>#1460: o abalo de uma agressão, em quem apanhou ou em quem viu: largou o que fazia e só volta à vida dele quando passar. <see cref="By"/> é quem bateu;
/// tempos em ms de mundo. Só no passo fino (alguém está olhando); omitido enquanto nulo.</summary>
public sealed record ShakenState(long SinceMs, long UntilMs, long By, CombatReaction How)
{
    /// <summary>Quantas células ainda corre (a fuga, a ida até quem apanhou), e quando dá o próximo passo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Moves { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long NextMs { get; init; }

    /// <summary>De quem só viu: a pessoa que apanhou (ou o morto que achou); nulo = foi ele mesmo. A pessoa 0 existe: o zero não serve de "ninguém".</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Victim { get; init; }

    /// <summary>Até quando não volta ao trabalho; 0 = volta quando o abalo passar.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long OffWorkUntilMs { get; init; }
}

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

    /// <summary>#1446: quem joga segura a guarda: ela se renova sem recarga enquanto o botão fica apertado (<see cref="GuardUntilMs"/> é só o prazo do próximo sinal dele).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool GuardHeld { get; init; }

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

    /// <summary>#1426: o último golpe que feriu; o que ele esquivou ou aparou depois não o apaga.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastHurtAtMs { get; init; }

    /// <summary>ADR-0073: preso (agarrado ou atado) por <see cref="HeldBy"/> até este instante: não anda, não salta, não viaja.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HeldUntilMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long HeldBy { get; init; }

    /// <summary>#1426: o que o prende é gelo, desde <see cref="IcedAtMs"/>: só vale enquanto é igual a <see cref="HeldUntilMs"/> (outra mão que o segure já não é gelo).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long IcedUntilMs { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long IcedAtMs { get; init; }

    /// <summary>#1426: a última vez que quem joga forçou o gelo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long StruggleAtMs { get; init; }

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

    /// <summary>#1460: o abalo da última agressão que sofreu ou viu; nulo quando passou.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public ShakenState? Shaken { get; init; }
}
