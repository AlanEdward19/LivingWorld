using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.History.Distortion;

/// <summary>Payload estruturado intermediário para operadores de distorção —
/// transformado hop a hop por <c>DistortionEngine</c>. #145: <see cref="Kind"/> atravessa a distorção; o texto não decide.</summary>
public sealed record DistortedPayload(
    IReadOnlyList<NpcId> Participants,
    double Magnitude,
    long Tick,
    string Payload,
    string MoralSeed,
    double DistanceFromFact,
    KnowledgeKind Kind = KnowledgeKind.None);
