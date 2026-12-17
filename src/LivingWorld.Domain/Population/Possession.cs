using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population;

/// <summary>Como o controlador conduz o corpo (AD-197e, decisão do dono de 2026-11-23). A mesma base serve para o jogador que
/// encarna um NPC e, no futuro, para a possessão dentro do jogo (inclusive de um personagem de jogador).</summary>
public enum PossessionMode
{
    /// <summary>Posse comum (sem admin): a pessoa segue com vontade própria e recusa ordens específicas que ferem muito o que ela
    /// valoriza (ex.: ferir alguém de quem ela gosta muito). Ordem recusada não muda o mundo.</summary>
    Common = 0,

    /// <summary>Posse plena (admin): a pessoa vira personagem do jogador e não recusa nada. Ela continua existindo presa
    /// (<see cref="CaptiveMind"/>), vendo o que o corpo faz e reagindo pelos próprios valores.</summary>
    Full = 1,
}

/// <summary>A pessoa presa no próprio corpo durante a posse plena (AD-197e). Estado canônico: <see cref="Objections"/> conta as
/// ordens que ela não daria, <see cref="Distress"/> (0..100) é o quanto o que o corpo fez a feriu, pelo vínculo com quem foi
/// atingido. Consumidor: ao ser solta, ela vive a posse (lembrança e emoção na psique, na medida do sofrimento), que molda a rotina
/// depois (AD-138). <see cref="LastObjectionTarget"/> é a pessoa atingida na última ordem contra a vontade dela (−1 = nenhuma).</summary>
public sealed record CaptiveMind(long SinceTick, int Objections = 0, int Distress = 0, long LastObjectionTarget = -1, long LastObjectionTick = -1);

/// <summary>A disputa de vontade da posse comum (AD-197f). <see cref="Resistance"/> (0..100) é a força que a pessoa ainda tem contra o
/// controle no tick <see cref="AtTick"/>: sob controle (<see cref="Controlled"/>) cansa com o tempo, na medida da força do controle;
/// solta, recupera até a força de vontade dela. <see cref="SinceTick"/> é o começo da posse atual (a força do controle cresce com
/// ela); <see cref="Struggle"/> conta as checagens seguidas em que a vontade passou do controle (expulsa ao chegar ao limite);
/// <see cref="LastPersuadedTick"/> limita a persuasão a uma por hora; <see cref="LastCheckTick"/> é a última checagem de expulsão
/// (feita quando o possuído desperta). Lido preguiçosamente, sem passo por tick. ADR-0050: os instantes são guardados em ms
/// (<c>…Ms</c>; no save e no hash, com os nomes e as horas de antes na hora cheia, e "nunca" = a hora -1); as leituras do
/// motor são por hora (<c>…Tick</c>, piso).</summary>
public sealed record WillContest(
    [property: JsonPropertyName("SinceTick"), JsonConverter(typeof(HourCompatibleMillisJsonConverter))] long SinceMs,
    double Resistance,
    [property: JsonPropertyName("AtTick"), JsonConverter(typeof(HourCompatibleMillisJsonConverter))] long AtMs,
    bool Controlled,
    int Struggle = 0,
    [property: JsonPropertyName("LastPersuadedTick"), JsonConverter(typeof(HourCompatibleMillisJsonConverter))] long LastPersuadedMs = WillContest.Never,
    [property: JsonPropertyName("LastCheckTick"), JsonConverter(typeof(HourCompatibleMillisJsonConverter))] long LastCheckMs = WillContest.Never,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Dazed = false)
{
    // #63 (AD-366): Dazed = o jogador saiu e a pessoa ficou sem vontade para retomar o corpo (resistência 0): o corpo fica à toa,
    // sem a escolha do motor, até a vontade voltar na checagem da posse (PossessionContest.OnWake).

    /// <summary>"Nunca": a hora -1 em ms (no save, -1 como antes).</summary>
    public const long Never = -WorldMillis.PerHour;

    [JsonIgnore] public long SinceTick => WorldMillis.ToHourFloor(SinceMs);
    [JsonIgnore] public long AtTick => WorldMillis.ToHourFloor(AtMs);
    [JsonIgnore] public long LastPersuadedTick => WorldMillis.ToHourFloor(LastPersuadedMs);
    [JsonIgnore] public long LastCheckTick => WorldMillis.ToHourFloor(LastCheckMs);
}
