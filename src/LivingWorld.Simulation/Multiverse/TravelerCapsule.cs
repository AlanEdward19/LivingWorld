using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Uma pessoa entre dois universos: quem ela é (<paramref name="HomeSeed"/> e <paramref name="Home"/>, a identidade que não muda),
/// de onde saiu agora e tudo o que leva. <paramref name="Body"/> é o NPC como o snapshot o grava (habilidades, genoma, feridas, roupa,
/// carga); a moeda (<paramref name="Coin"/>) saiu do universo de origem e só entra no de destino ao chegar.
/// <paramref name="SplitAt"/>: nulo = a própria pessoa; senão, a cópia dela que nasceu com essa linha (<see cref="TravelerLink"/>).</summary>
public sealed record TravelerCapsule(
    string CrossingId, ulong HomeSeed, NpcId Home, ulong FromSeed, NpcId FromBody, string FromPeriod, long LeftAtMs, long Coin, JsonObject Body,
    IReadOnlyList<CapsuleMemory> Memories, IReadOnlyList<CapsuleBond> Bonds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExtraordinaryCarrierState? Carrier = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? HomeLineage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? FromLineage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? SplitAt = null);

/// <summary>Uma lembrança que vai junto; <paramref name="Lasting"/>: marcante (canônica) ou das que se apagam.</summary>
public sealed record CapsuleMemory(NpcMemory Memory, bool Lasting);

/// <summary>O que o viajante sente por alguém. Nome e nascimento dizem se quem tem este id no destino é a mesma pessoa.</summary>
public sealed record CapsuleBond(NpcId To, string Name, long BornMs, Relationship Feeling);
