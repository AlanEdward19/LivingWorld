using System.Text.Json.Nodes;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Uma pessoa entre dois universos: o corpo e tudo o que ela leva, como o snapshot os grava. <paramref name="Body"/> é o NPC
/// inteiro (habilidades, genoma, feridas, roupa, carga, poderes de corpo); <paramref name="Memories"/> as lembranças dela;
/// <paramref name="Bonds"/> o que ela sente por quem ficou; <paramref name="Carrier"/> o estado extraordinário. A moeda da carteira sai
/// do universo de origem ao partir e entra no de destino ao chegar (<paramref name="Coin"/>).</summary>
public sealed record TravelerCapsule(
    string CrossingId, ulong FromSeed, NpcId Home, long LeftAtMs, long Coin, JsonObject Body,
    IReadOnlyList<JsonObject> Memories, IReadOnlyList<CapsuleBond> Bonds, JsonObject? Carrier = null);

/// <summary>O que o viajante sente por <paramref name="To"/> (os eixos da relação).</summary>
public sealed record CapsuleBond(NpcId To, JsonObject Axes);
