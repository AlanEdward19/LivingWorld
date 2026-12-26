using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>A colisão como um dos mundos a vive (parte do estado canônico, ADR-0069): o hospedeiro a põe aqui quando ela começa e quando
/// acaba; daí em diante as etapas correm pela data deste mundo. As etapas vêm copiadas do registro: os dois lados vivem as mesmas.</summary>
/// <param name="Told">Quantas etapas já foram anunciadas ao povo daqui.</param>
/// <param name="CauseHere">A causa está neste universo; <paramref name="CauseNpc"/> é quem.</param>
/// <param name="ScarUntilMs">Até quando a cicatriz se vê (nulo = sem cicatriz).</param>
/// <param name="EventId">O evento da última etapa anunciada: a causa do que cai por ela.</param>
public sealed record WorldIncursion(
    string Id, string CauseId, string CauseName, ulong OtherSeed, string OtherName, long StartMs, CellCoord Spot, IReadOnlyList<IncursionStage> Stages, int Told = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CauseHere = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? CauseNpc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CauseGone = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IncursionOutcomeKind? Outcome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EndMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ScarUntilMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EventId = null)
{
    [JsonIgnore] public bool Over => EndMs is not null;

    /// <summary>A etapa em curso em <paramref name="nowMs"/>.</summary>
    public IncursionStage StageAt(long nowMs, long dayMs) => Stages[IncursionTimes.StageAt(Stages, nowMs - StartMs, dayMs)];

    /// <summary>O raio em que os dois mundos se tocam agora: o da etapa; a cicatriz guarda a metade do último.</summary>
    public int RadiusAt(long nowMs, long dayMs) => !Over ? StageAt(nowMs, dayMs).Radius : ScarUntilMs > nowMs ? Stages[^1].Radius / 2 : 0;

    public bool Covers(CellCoord cell, int radius)
    {
        long dx = cell.X - Spot.X, dy = cell.Y - Spot.Y;
        return dx * dx + dy * dy <= (long)radius * radius;
    }
}

/// <summary><see cref="Wear"/>: desgastou a fronteira. <see cref="Tear"/>: abriu uma incursão. <see cref="Mend"/> e <see cref="Study"/>: tiraram força
/// dela. <see cref="CauseGone"/>: o que a sustentava acabou.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum IncursionDeedKind { Wear, Tear, Mend, Study, CauseGone }

/// <summary>Um ato deste mundo sobre a fronteira, à espera do hospedeiro. <paramref name="AlsoSeed"/>: o outro universo que ele também desgasta.
/// <paramref name="Number"/>: a ordem dele entre os atos deste mundo, para que um dia revivido não o conte de novo.</summary>
public sealed record IncursionDeed(
    IncursionDeedKind Kind, double Amount, long AtMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CauseId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? IncursionId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? Npc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? AlsoSeed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long Number = 0);
