namespace LivingWorld.Api.Multiverse;

/// <summary>Uma incursão em <c>GET /multiverse/incursions</c> (contrato do épico #687: até <c>Outcomes</c>; o resto é acréscimo para a tela da #695). As datas são
/// as do universo aberto. <c>Stage</c>: o id da etapa, ou <c>ended</c>; <c>Progress</c>: do começo ao prazo; <c>Grip</c>: a força que ainda junta os dois (zero os
/// solta); <c>Relief</c>: o que já foi tirado dela; <c>Sky</c>: quanto o outro mundo aparece no céu agora (0 a 1); <c>LostUniverseId</c>: o universo que acabou;
/// <c>Waiting</c>: o prazo passou e a colisão espera o outro universo viver o tempo que deve (o andamento está em <c>jobs/current</c>); <c>DaysLeft</c>: quantos dias
/// faltam para a colisão, contando esse tempo (o dia que corre conta inteiro); <c>Owing</c>: nem com o que vive por dia o outro lado chega ao prazo, e a colisão esperaria.</summary>
public sealed record IncursionView(
    string Id, IReadOnlyList<Guid> Universes, string CauseId, string Stage, double Progress, IReadOnlyList<IncursionContactView> Contact, long StartMs, long DeadlineMs,
    IReadOnlyList<IncursionOutcomeView> Outcomes, IncursionCauseView Cause, IReadOnlyList<IncursionStageView> Stages, double Grip, double Relief, double Sky, string StageName,
    string? OutcomeId, string? OutcomeKind, long? EndedMs, Guid? LostUniverseId, bool Waiting = false, long DaysLeft = 0, bool Owing = false);

/// <summary>Onde os dois mundos se tocam em cada universo já alcançado (célula e raio em células; raio 0 = ainda não se tocam).</summary>
public sealed record IncursionContactView(Guid UniverseId, int X, int Y, int Radius);

/// <summary>Um desfecho possível; <c>Likely</c>: é o que acontece no prazo se nada mudar.</summary>
public sealed record IncursionOutcomeView(string Id, string Name, string Kind, bool Likely);

/// <summary>Quem ou o que juntou os dois. <c>UniverseId</c> nulo: não está em nenhum mundo. <c>Gone</c>: já não existe, e a força dela acabou.</summary>
public sealed record IncursionCauseView(
    string Id, string Name, string Kind, Guid? UniverseId, long? NpcId, string? NpcName, bool Gone, string? Goal, string? Means, string? Weakness, IReadOnlyList<string> Clues);

public sealed record IncursionStageView(string Id, string Name, long AtMs, double Sky, int Radius);

/// <param name="UniverseId">Com quem colidir (admin); nulo = o mais próximo.</param>
/// <param name="CauseId">A causa declarada no cenário (admin); nulo = a de ordem.</param>
/// <param name="Force">A força (admin); nula = a da causa.</param>
/// <param name="PlayerId">Quem joga: rasga com o corpo que conduz.</param>
/// <param name="AsPlayer">O pedido vale como o do jogador (paga e rola), mesmo vindo com o token de admin (como em <see cref="JumpRequest"/>).</param>
public sealed record StartIncursionRequest(Guid? UniverseId = null, string? CauseId = null, double? Force = null, string? PlayerId = null, bool AsPlayer = false);

/// <param name="Amount">Quanto tirar da força (admin); nulo = tudo.</param>
/// <param name="AsPlayer">O pedido vale como o do jogador, com o que ele tem na mão ou no poder, mesmo vindo com o token de admin.</param>
public sealed record MendIncursionRequest(double? Amount = null, string? PlayerId = null, bool AsPlayer = false);

public sealed record EndIncursionRequest(string OutcomeId);

/// <summary>Como um universo acabou: a ficha que fica no lugar dele.</summary>
public sealed record UniverseEndView(long AtMs, string IncursionId, string OutcomeId, int Population, int Refugees, int Dead, long Coin, long Goods);
