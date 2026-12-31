using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;

namespace LivingWorld.Domain.Extraordinary;

/// <summary>ADR-0073: de onde vem um poder, além da herança: o ambiente, o que emana de uma substância, lugar, animal ou objeto, e o
/// objeto que o dá. Bloco opcional do cenário; nulo = nada disto existe no mundo.</summary>
/// <param name="Environment">Nulo = o do planeta do mundo, se há cosmo (#697); declarado, vale ele.</param>
public sealed record PowerOriginRules(
    PowerEnvironment? Environment,
    IReadOnlyList<PowerEmitter> Emitters,
    IReadOnlyList<PowerExposure> Exposures,
    IReadOnlyList<PowerArtifact> Artifacts)
{
    /// <summary>#697 (ADR-0076): o que o corpo feito para outro lugar pode aqui, e o que o esforço desperta. Nulos = nada disto, e fora do JSON.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerBiology>? Biology { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerTraining>? Training { get; init; }

    /// <summary>#1155: o que cada tipo faz com quem é fraco a ele, e como os cortes se somam (nulo = vale o maior).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerWeaknessRule>? Weaknesses { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? WeaknessSum { get; init; }
}

/// <summary>#697: os poderes de quem tem o corpo feito para uma gravidade <see cref="GravityRatio"/> vezes a daqui, ou mais, e para uma estrela
/// <see cref="LightRatio"/> vezes mais fraca que a daqui, ou mais. 0 = essa razão não conta. Vale para qualquer pessoa: quem é daqui tem razão 1.</summary>
public sealed record PowerBiology(IReadOnlyList<string> Powers, double GravityRatio, double LightRatio, double FromAgeYears);

/// <summary>#697: o poder que o esforço desperta: chega a quem leva a habilidade <see cref="Skill"/> até <see cref="Level"/> (0 a 100), se a genética do
/// poder deixar.</summary>
public sealed record PowerTraining(string Power, int Skill, double Level);

/// <summary>#697: como o objeto chega ao mundo, quando não começa nele.</summary>
/// <param name="From"><c>stranger</c>: vem com quem fugiu de outro mundo; <c>fall</c>: cai do céu, da mesma chuva de pedras dos impactos;
/// <c>made:&lt;id&gt;</c>: alguém o faz do objeto com esse id, que se gasta nisso.</param>
/// <param name="Share"><c>stranger</c>: a fração de quem chega que o traz.</param>
/// <param name="PerKm2Year"><c>fall</c>: quantos caem por km² e por ano, na taxa de impactos da Terra.</param>
/// <param name="SeenKm"><c>fall</c>: até onde a queda é vista, e quem viu decide se vai (o resto da decisão é de <c>Cosmos.Events.Falls</c>).</param>
/// <param name="Hours"><c>made</c>: quanto tempo a peça de origem está na casa antes de alguém saber o que fazer dela.</param>
public sealed record PowerArrival(string From, double Share, double PerKm2Year, double SeenKm, int Skill, double Level, long Hours);

/// <summary>A gravidade (em g) e a luz da estrela (1 = a de costume) do lugar. <see cref="StarK"/> (#1156) é a temperatura dela, que lhe dá a cor;
/// nula = a da estrela do cosmo ou, sem ele, a do nosso Sol.</summary>
public sealed record PowerEnvironment(
    double GravityG, double Star, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? StarK = null)
{
    public static PowerEnvironment Usual { get; } = new(1, 1);
}

/// <summary>O que emana <see cref="Type"/> até <see cref="RadiusM"/>: enfraquece quem é vulnerável ao tipo e, com dose, altera quem fica
/// perto. <see cref="Source"/> é um token (<c>resource:</c>, <c>place:</c>, <c>near:town:</c>, <c>animal:</c>, <c>artifact:</c> ou <c>sky:</c>, que não tem
/// raio: vale onde o evento se vê).</summary>
public sealed record PowerEmitter(string Id, string Type, string Source, double RadiusM, double DosePerHour);

/// <summary>O que a dose acumulada de um tipo faz com qualquer pessoa: passado o limiar (a genética o aproxima ou afasta), os poderes; e o
/// quanto fere.</summary>
public sealed record PowerExposure(string Type, double Threshold, IReadOnlyList<string> Powers, double HealthPerDose, double DecayPerDay)
{
    /// <summary>#1323: a doença que a dose dá; nulo = só o dano dela, que sozinho não mata.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerSicknessRule? Sickness { get; init; }
}

/// <summary>#1323: a doença da dose.</summary>
/// <param name="From">A dose a partir da qual a pessoa adoece.</param>
/// <param name="HealthPerDay">A saúde que perde por dia doente; pode matar.</param>
/// <param name="NoticePercent">A chance por dia de o doente desconfiar do que lhe faz mal; cada adulto da casa tem metade dela.</param>
/// <param name="MistakePercent">Quanto dessas vezes a desconfiança cai na coisa errada.</param>
/// <param name="AvoidDays">Por quantos dias quem descobriu fica longe.</param>
public sealed record PowerSicknessRule(double From, double HealthPerDay, double NoticePercent, double MistakePercent, double AvoidDays, PowerCareRule? Care);

/// <summary>#1323: quem trata: a habilidade e o nível que pede, a paga e quanto da dose tira quem sabe tudo (quem sabe metade tira metade disso).</summary>
public sealed record PowerCareRule(int Skill, double Level, long Fee, double CutsPercent);

/// <summary>Um objeto que dá poder a quem o porta: peça comum do mundo, com casa dona, desgaste e furto.</summary>
/// <param name="Bond">Quem o objeto aceita: <c>touch</c>, <c>hours:&lt;n&gt;</c> ou <c>genotype</c>.</param>
/// <param name="At">A célula em que nasce no chão; nulo (e sem <paramref name="Near"/>) = na primeira casa.</param>
/// <param name="Near">#825: nasce no chão a tantas células da cidade (<c>near:town:&lt;n&gt;</c>), em vez de numa célula do mapa.</param>
/// <param name="Keeps">O poder fica com a pessoa depois que ela perde o objeto.</param>
public sealed record PowerArtifact(
    string Id, IReadOnlyList<DesignPart> Parts, IReadOnlyList<string> Powers, string Bond, bool Keeps, long LifeHours, long WearHoursPerUse,
    long Value, CellCoord? At,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Near = null)
{
    /// <summary>#697: nulo = começa no mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public PowerArrival? Arrival { get; init; }
}

/// <summary>Um desses objetos no mundo: a peça, quem o porta (-1 = ninguém) desde quando, se já aceitou a pessoa e o que deu a ela.</summary>
public sealed record PowerArtifactState(
    long ItemId, string ArtifactId, long BearerId = -1, long SinceTick = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Granted = null)
{
    [JsonIgnore] public bool Bonded => Granted is not null;

    /// <summary>#697: o registro de como chegou, causa do que ele fizer; nulo = começou no mundo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? Event { get; init; }
}

/// <summary>A dose acumulada de um tipo numa pessoa, em milésimos, no último acerto. Quem fica perto a soma de hora em hora, no lugar.</summary>
public sealed record PowerDose(long NpcId, string Type, long Milli, long Tick)
{
    public long Milli { get; set; } = Milli;
    public long Tick { get; set; } = Tick;

    /// <summary>#1323: está doente dela; o emissor de que desconfia (<c>?</c> = de outra coisa) e desde quando.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Ill { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Blames { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long BlamedTick { get; set; }

    /// <summary>#1323: o emissor de que ela veio da última vez, quando a dose adoece: o que uma desconfiança certa aponta.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? From { get; set; }

    /// <summary>#1323: a última vez que quem é conduzido pagou para ser tratado dela: uma vez por dia, como os outros.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public long? TreatedTick { get; set; }
}

/// <summary>O que as origens guardam no mundo: os objetos já postos e as doses (em ordem de pessoa e tipo).</summary>
public sealed record PowerOriginState(IReadOnlyList<PowerArtifactState> Artifacts, IReadOnlyList<PowerDose> Doses)
{
    /// <summary>Os objetos do cenário já foram postos no mundo (uma vez só: o que gastou não volta).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Placed { get; init; }

    /// <summary>#1012: os emissores ligados a um evento do céu que dura agora, na ordem do dado; nulo = nenhum.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerSkyNow>? Sky { get; init; }

    /// <summary>#825: o que aprendeu quem ficou sem poder nenhum, em ordem de pessoa; nulo = ninguém.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<PowerPractice>? Practice { get; init; }
}

/// <summary>#1012: o evento do céu que faz o emissor agir, e o registro de quando começou.</summary>
public sealed record PowerSkyNow(string EmitterId, string EventId, long LogId);

/// <summary>#825: o domínio (milésimos) e as formas que a pessoa aprendeu e guarda sem ter poder: o corpo não desaprende. Voltam com o próximo.</summary>
public sealed record PowerPractice(
    long NpcId, int MasteryMilli, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Forms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? EnergyMilli = null, // #1368: a energia que restava a quem deixou de ter poder dado
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? BreathMilli = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PowerPath>? Paths = null); // #1361: e o fôlego
