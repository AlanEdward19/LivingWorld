using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Extraordinary.Catalog;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>Uma pessoa entre dois universos: quem ela é (<paramref name="HomeSeed"/> e <paramref name="Home"/>, a identidade que não muda),
/// de onde saiu agora e tudo o que leva. <paramref name="Body"/> é o NPC como o snapshot o grava (habilidades, genoma, feridas, roupa,
/// carga); a moeda (<paramref name="Coin"/>) saiu do universo de origem e só entra no de destino ao chegar.
/// <paramref name="SplitAt"/>: nulo = a própria pessoa; senão, a cópia dela que nasceu com essa linha (<see cref="TravelerLink"/>).
/// <paramref name="Words"/>: o que os números de lá querem dizer (#756); <paramref name="Waiting"/>: o que ela sabe e lá não se usava.
/// <paramref name="Passage"/>: por onde passou, se a travessia levou tempo (#1166); <paramref name="Undated"/>: saiu sem saber que dia era (#1167).
/// <paramref name="Faith"/>: quanto a fé dele ainda estava deslocada ao sair pelo que viveu (#305); nulo = nada.
/// <paramref name="Stranger"/>: o planeta e a espécie de que veio, se veio do céu (#1040).</summary>
public sealed record TravelerCapsule(
    string CrossingId, ulong HomeSeed, NpcId Home, ulong FromSeed, NpcId FromBody, string FromPeriod, long LeftAtMs, long Coin, JsonObject Body,
    IReadOnlyList<CapsuleMemory> Memories, IReadOnlyList<CapsuleBond> Bonds,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ExtraordinaryCarrierState? Carrier = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? HomeLineage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseLineage? FromLineage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? SplitAt = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CapsulePowers? Powers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CatalogWords? Words = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ForeignKnowledge? Waiting = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CapsulePassage? Passage = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Undated = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Faith = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Stranger? Stranger = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<DimensionalPocketEntry>? Pack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CapsuleSignature? Signature = null);

/// <summary>O que o poder leva além do portador: os objetos que o dão, as doses no corpo (nulo = de lá não se mede dose) e o que as leis de lá
/// conhecem (<paramref name="KnownPowers"/>, <paramref name="KnownObjects"/>). O que lá não existe não se perdeu na viagem: esperou em casa.
/// <paramref name="Practice"/>: o que ele aprendeu e guarda sem ter poder agora (#825). <paramref name="Gifts"/>: os poderes que lhe deram, que vão com ela (#1368).</summary>
public sealed record CapsulePowers(
    IReadOnlyList<CapsuleObject> Objects, IReadOnlyList<string> KnownPowers, IReadOnlyList<string> KnownObjects,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PowerDose>? Doses = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PowerPractice? Practice = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CarriedPowers? Gifts = null);

/// <summary>Um objeto que dá poder, no corpo do viajante: a vida que lhe resta, há quanto tempo ele o usa e o que o objeto lhe deu
/// (nulo = ainda não o aceitou); <paramref name="Keeps"/>: o que deu fica com a pessoa mesmo sem ele.</summary>
public sealed record CapsuleObject(
    string ArtifactId, long LifeHours, short QualityPm, long WornHours, bool Keeps,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Granted = null);

/// <summary>Uma lembrança que vai junto; <paramref name="Lasting"/>: marcante (canônica) ou das que se apagam. <paramref name="FromSeed"/> e
/// <paramref name="FromId"/>: onde ela foi vivida e o número dela lá, a identidade que não muda (ninguém compara o texto).</summary>
public sealed record CapsuleMemory(NpcMemory Memory, bool Lasting, ulong FromSeed, long FromId);

/// <summary>O que o viajante sente por alguém. Nome e nascimento dizem se quem tem este id no destino é a mesma pessoa.</summary>
public sealed record CapsuleBond(NpcId To, string Name, long BornMs, Relationship Feeling);
