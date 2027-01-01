using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1166: como alguém percebeu a passagem.</summary>
public enum PassageSense { Light, Sound, Tremor }

/// <summary>#1166: o que faz quem percebeu.</summary>
public enum PassageReaction { Remember, Flee, Stop, Follow }

/// <summary>Uma travessia em curso (#1166), parte do estado do mundo: fechar no meio de uma etapa e abrir de novo continua dali.</summary>
/// <param name="Number">O número dela neste mundo: evento agendado de outra não a toca.</param>
/// <param name="Source">O poder (id) ou <c>object:recurso</c> que a abriu.</param>
/// <param name="SinceMs">Quando a etapa começou.</param>
/// <param name="Cell">De onde não se pode sair: quem anda desiste.</param>
/// <param name="Health">A saúde no começo da etapa, para saber do ferimento.</param>
/// <param name="Costs">O que ela já cobrou, para devolver.</param>
/// <param name="Rolled">A história já cedeu (fim de <see cref="PassageStep.Open"/>).</param>
/// <param name="PausedMs">O personagem saiu do mundo com quem joga: o que faltava da etapa espera a volta dele.</param>
/// <param name="RunMs">Quando quem corre por causa dela dá o próximo passo; nulo = ninguém corre.</param>
/// <param name="Rules">A passagem de quem chegou: o mundo de onde ele veio a declara, e este pode não a conhecer.</param>
/// <param name="Portal">O portal por onde passa (#1453).</param>
/// <param name="Look">Para onde olha quem a abre, e de onde: do olho dele até o corpo, em centésimos de célula. Nulo = não se sabe.</param>
public sealed record OngoingCrossing(
    NpcId Npc, long Number, string Passage, string Source, PassageStep Step, long SinceMs, long EndsMs, CellCoord Cell, int Health,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ToMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ToSeed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LineName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Artifact = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Spent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Costs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CrossingAttempt? Rolled = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PassageWitness>? Witnesses = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? PausedMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? RunMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PassageRules? Rules = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Portal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CellCoord? Look = null)
{
    /// <summary>Já cobrou algo, que uma interrupção devolve ou faz perder.</summary>
    [JsonIgnore] public bool Paid => Costs is { Count: > 0 } || Spent is not null;
}

/// <summary>#1167: como uma travessia acabou deste lado. <paramref name="Cause"/> nulo: foi até o fim da abertura e a história não cedeu.
/// <paramref name="Injury"/>: a saúde que isso custou.</summary>
public sealed record PassageEnd(long AtMs, PassageStep Step, BreakCause? Cause, int Injury, bool Refund, bool Paid);

/// <summary>Quem percebeu e o que faz. <paramref name="Moves"/>: quantas células ainda pode correr por causa disso (0 = já não corre). <paramref name="BesideMs"/>:
/// quando chegou ao lado dela.</summary>
public sealed record PassageWitness(NpcId Npc, PassageSense Sense, PassageReaction Reaction,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Moves = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? BesideMs = null);

/// <summary>A marca que uma passagem deixou no chão: até <paramref name="UntilMs"/>, atravessar dali é mais fácil.</summary>
public sealed record GroundMark(CellCoord Cell, double RadiusM, int Ease, long MadeMs, long UntilMs);

/// <summary>O que a passagem leva para o outro lado além da pessoa. <paramref name="Rules"/>: como se chega; <paramref name="Cell"/>: de onde saiu;
/// <paramref name="Crooked"/>: foi levado à força e chega fora do lugar; <paramref name="Leads"/>: abriu a passagem (é dele a marca).</summary>
public sealed record CapsulePassage(PassageRules Rules, CellCoord Cell,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Crooked = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Leads = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<DraggedThing>? Dragged = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PortalEnd? Portal = null);

/// <summary>Uma coisa do chão que a passagem arrastou, com a casa de quem era.</summary>
public sealed record DraggedThing(int Resource, int Quantity, long House, long Heir, long Dead);
