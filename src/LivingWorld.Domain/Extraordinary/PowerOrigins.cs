using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>ADR-0073: de onde vem um poder, além da herança: o ambiente, o que emana de uma substância, lugar, animal ou objeto, e o
/// objeto que o dá. Bloco opcional do cenário; nulo = nada disto existe no mundo.</summary>
public sealed record PowerOriginRules(
    PowerEnvironment Environment,
    IReadOnlyList<PowerEmitter> Emitters,
    IReadOnlyList<PowerExposure> Exposures,
    IReadOnlyList<PowerArtifact> Artifacts);

/// <summary>A gravidade (em g) e a luz da estrela (1 = a de costume) do lugar.</summary>
public sealed record PowerEnvironment(double GravityG, double Star)
{
    public static PowerEnvironment Usual { get; } = new(1, 1);
}

/// <summary>O que emana <see cref="Type"/> até <see cref="RadiusM"/>: enfraquece quem é vulnerável ao tipo e, com dose, altera quem fica
/// perto. <see cref="Source"/> é um token (<c>resource:</c>, <c>place:</c>, <c>near:town:</c>, <c>animal:</c> ou <c>artifact:</c>).</summary>
public sealed record PowerEmitter(string Id, string Type, string Source, double RadiusM, double DosePerHour);

/// <summary>O que a dose acumulada de um tipo faz com qualquer pessoa: passado o limiar (a genética o aproxima ou afasta), os poderes; e o
/// quanto fere.</summary>
public sealed record PowerExposure(string Type, double Threshold, IReadOnlyList<string> Powers, double HealthPerDose, double DecayPerDay);

/// <summary>Um objeto que dá poder a quem o porta: peça comum do mundo, com casa dona, desgaste e furto.</summary>
/// <param name="Bond">Quem o objeto aceita: <c>touch</c>, <c>hours:&lt;n&gt;</c> ou <c>genotype</c>.</param>
/// <param name="At">A célula em que nasce no chão; nulo (e sem <paramref name="Near"/>) = na primeira casa.</param>
/// <param name="Near">#825: nasce no chão a tantas células da cidade (<c>near:town:&lt;n&gt;</c>), em vez de numa célula do mapa.</param>
/// <param name="Keeps">O poder fica com a pessoa depois que ela perde o objeto.</param>
public sealed record PowerArtifact(
    string Id, IReadOnlyList<DesignPart> Parts, IReadOnlyList<string> Powers, string Bond, bool Keeps, long LifeHours, long WearHoursPerUse,
    long Value, CellCoord? At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Near = null);

/// <summary>Um desses objetos no mundo: a peça, quem o porta (-1 = ninguém) desde quando, se já aceitou a pessoa e o que deu a ela.</summary>
public sealed record PowerArtifactState(
    long ItemId, string ArtifactId, long BearerId = -1, long SinceTick = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Granted = null)
{
    [JsonIgnore] public bool Bonded => Granted is not null;
}

/// <summary>A dose acumulada de um tipo numa pessoa, em milésimos, no último acerto. Quem fica perto a soma de hora em hora, no lugar.</summary>
public sealed record PowerDose(long NpcId, string Type, long Milli, long Tick)
{
    public long Milli { get; set; } = Milli;
    public long Tick { get; set; } = Tick;
}

/// <summary>O que as origens guardam no mundo: os objetos já postos e as doses (em ordem de pessoa e tipo).</summary>
public sealed record PowerOriginState(IReadOnlyList<PowerArtifactState> Artifacts, IReadOnlyList<PowerDose> Doses)
{
    /// <summary>Os objetos do cenário já foram postos no mundo (uma vez só: o que gastou não volta).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Placed { get; init; }

    /// <summary>#825: o que aprendeu quem ficou sem poder nenhum, em ordem de pessoa; nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerPractice>? Practice { get; init; }
}

/// <summary>#825: o domínio (milésimos) e as formas que a pessoa aprendeu e guarda sem ter poder: o corpo não desaprende. Voltam com o próximo.</summary>
public sealed record PowerPractice(
    long NpcId, int MasteryMilli, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Forms = null);
