namespace LivingWorld.Domain.Population.Family;

/// <summary>Motivo auditável de rejeição de cortejo — enum fechado, nunca
/// string livre (evita typo silencioso). Checado nesta ordem por <c>CourtshipSystem.Reject</c>:
/// <see cref="Incesto"/> antes de <see cref="ForaDaFaixaEtaria"/>, antes de qualquer score de
/// atração (<see cref="SemAfinidade"/>) — incesto deve reprovar mesmo com score
/// compatível.</summary>
public enum CourtshipRejectionReason
{
    Incesto,
    ForaDaFaixaEtaria,
    SemAfinidade,

    /// <summary>Quer o outro, mas sem trabalho nem economias o casal não tem como montar casa e a prudência adia (AD-145).</summary>
    SemMeios,

    /// <summary>Os dois se querem, mas o mesmo nome de família sem ascendente comum conhecido pesa como sinal de parentesco
    /// (AD-183; <c>NameBondRules.SameFamilyCourtshipFactor</c>).</summary>
    MesmoNome,

    /// <summary>#923: o noivado parou porque um jogador conduz um dos dois e não o solta; quem esperava desistiu (<c>UnionRules.EngagementWaitMonths</c>).</summary>
    SemResposta,

    /// <summary>#165: o noivado se desfez pela má fama de um dos dois (<c>CourtRules.MarriageRefusal</c>).</summary>
    MaFama,

    /// <summary>Os dois se querem e têm meios, mas um deles é novo demais para o costume, ou prefere a vida de solteiro (#192).</summary>
    NaoQuerCasar,
}
