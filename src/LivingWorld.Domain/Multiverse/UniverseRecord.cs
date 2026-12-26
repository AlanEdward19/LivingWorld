using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Multiverse;

/// <summary><see cref="Branch"/>: linha que saiu de outra. <see cref="Foreign"/>: universo de seed própria (a raiz é um deles).</summary>
public enum UniverseKind { Branch, Foreign }

/// <summary>O que segura um universo aberto (ADR-0068). Sem nenhuma, a linha se fecha depois do prazo do cenário.</summary>
public enum UniverseAnchor { Root, Active, Traveler, HomeOfTraveler, LivingBranch, Pinned, Incursion }

/// <summary>Ficha de um universo no registro: o que se sabe dele sem abri-lo. Relógio: o multiverso tem um tempo decorrido só, e
/// <paramref name="OffsetMs"/> diz que data ele mostra aqui; <paramref name="SimulatedToMs"/> é até onde a história já foi vivida de
/// verdade. A diferença é a dívida que a próxima visita simula; parado, custa zero.</summary>
/// <param name="Strain">Desgaste da linha, de 0 a 1 (escrito por quem causa: a incursão da #691); baixa a estabilidade.</param>
/// <param name="Ended">Preenchido quando ele acabou.</param>
/// <param name="Rewrite">Que fato o admin quis reescrever ao abrir esta linha; nulo nas outras.</param>
/// <param name="CosmosId">O universo físico em volta (o <c>universeId</c> de <c>/cosmos/universe</c>): as linhas da mesma origem dividem o céu. Nulo sem o bloco.</param>
public sealed record UniverseRecord(
    Guid Id, Guid? ParentId, UniverseKind Kind, string Name, ulong Seed, ulong OriginSeed, long DivergeMs, long OffsetMs, long SimulatedToMs,
    long LastVisitMs, IReadOnlyList<string> PackIds, bool Pinned = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double Strain = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CosmosId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] UniverseEnd? Ended = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FactRewrite? Rewrite = null);

/// <summary>Como um universo acabou (#691). O save dele continua legível; ninguém mais entra. <paramref name="Coin"/> e
/// <paramref name="Goods"/> são o dinheiro e os bens que ficaram lá: a perda registrada.</summary>
public sealed record UniverseEnd(long AtMs, string IncursionId, string Outcome, int Population, int Refugees, int Dead, long Coin, long Goods);

/// <summary>A gênese de uma linha aberta para reescrever um fato (#62, ADR-0015): quem mandou, que data era no mundo aberto e que fato a filha
/// ainda não viveu. Mora na ficha da filha, e só o console a lê.</summary>
public sealed record FactRewrite(string Actor, long OrderedAtMs, long FactId, string FactKind, long FactMs);

/// <summary>Um fato que pertence a mais de um universo (ramificação, travessia, coleta; a incursão da #691), com a data de cada lado em
/// <paramref name="AtMs"/>, na ordem de <paramref name="Universes"/>. Mora no registro, nunca no estado de um mundo: contar que uma
/// filha nasceu não pode mudar o hash da mãe. <paramref name="Who"/>: de quem ele fala, quando é de alguém; nulo nos gravados antes disso, que só têm o nome.</summary>
public sealed record MultiversalEvent(
    long Id, string Kind, IReadOnlyList<Guid> Universes, IReadOnlyList<long> AtMs, string Payload,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? CauseId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EventPerson? Who = null);

/// <summary>Uma pessoa, em qualquer linha: a linha de onde ela é, o número que tem lá e quando nasceu. Nome não serve: dois podem ter o mesmo.</summary>
public sealed record EventPerson(ulong HomeSeed, NpcId Home, long BornMs)
{
    /// <summary>A mesma pessoa, ou ela mesma na linha que se separou da dela: o número e o nascimento são os de antes da separação.</summary>
    public bool Same(EventPerson other) => Home == other.Home && (HomeSeed == other.HomeSeed || BornMs == other.BornMs);
}
