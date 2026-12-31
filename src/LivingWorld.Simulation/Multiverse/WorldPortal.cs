using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1453: um portal aberto, coisa do mundo: tem lugar, destino, dono e prazo, e fica até alguém o atravessar ou ele se fechar. Gravado com o mundo.</summary>
/// <param name="Number">O número dele neste mundo: evento agendado de outro não o toca.</param>
/// <param name="Link">O mesmo nos dois lados: quem volta por ele reencontra o lado de onde saiu, não abre outro.</param>
/// <param name="Building">O prédio em que foi aberto; nulo = na rua.</param>
/// <param name="ToMs">Volta no tempo que ainda não aconteceu: a primeira passagem cria a linha, e daí em diante ele dá para ela (<paramref name="ToSeed"/>).</param>
/// <param name="Costs">O que custou abri-lo e ainda se devolve se o destino deixar de existir; a primeira passagem o gasta.</param>
/// <param name="Used">Alguém já passou por ele: está se fechando.</param>
/// <param name="Rules">A passagem dele, quando este mundo não a declara (o outro lado de um portal aberto noutro mundo).</param>
/// <param name="Last">Quem passou por último: é por ele que alguém pode querer ir atrás.</param>
/// <param name="Onlookers">Quem daqui já o viu e decidiu (<see cref="PortalCrowd"/>).</param>
public sealed record WorldPortal(
    long Number, string Link, NpcId Owner, string Passage, string Source, CellCoord Cell, int Floor, long OpenedMs, long ClosesMs, CrossingAttempt Rolled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Building = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ToMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ulong? ToSeed = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? LineName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Costs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Spent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Used = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PassageRules? Rules = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NpcId? Last = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PortalOnlooker>? Onlookers = null);

/// <summary>#1453: o outro lado do portal por onde alguém passou. <paramref name="LeftMs"/>: quanto ele ainda fica aberto; <paramref name="BackSeed"/>: para onde se volta por ele.</summary>
public sealed record PortalEnd(string Link, long LeftMs, ulong BackSeed);
