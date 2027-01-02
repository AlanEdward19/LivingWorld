using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#323: a curva de um efeito da gravidez pela semana da gestação (contada da última menstruação, como o médico conta): sobe em linha de <c>From</c> a <c>Peak</c>, fica até
/// <c>Hold</c> e cai em linha até <c>To</c>. Fora dela, 0.</summary>
public sealed record PregnancyWeeks(double From, double Peak, double Hold, double To)
{
    public double ShareAt(double week)
    {
        if (week <= From || week >= To) return 0;
        if (week < Peak) return (week - From) / (Peak - From);
        if (week <= Hold) return 1;
        return (To - week) / (To - Hold);
    }
}

/// <summary>#323: o cheiro que piora o enjoo: alguém no mesmo prédio num destes usos (o fogão) soma <c>Add</c> × a curva do mal ao primeiro sintoma do pico (a náusea).</summary>
public sealed record PregnancySmell(IReadOnlyList<string> Uses, double Add);

/// <summary>#323: um mal da gravidez sentido pelo corpo como sintoma (#320), sem estado guardado: o pico de cada sintoma vezes a curva pela semana (<c>Weeks</c>), pela hora do dia
/// (<c>Hours</c>, pontos [hora, fração]: o enjoo é mais forte de manhã) e pela força do dia (de <c>DayMin</c> a <c>DayMax</c>, sorteada pela semente do mundo para cada pessoa e dia: há manhã
/// pior e manhã melhor; sem valor padrão: o save omite o 0). <c>Smell</c>: o cheiro que piora.</summary>
public sealed record PregnancyEffect(
    string Id, IReadOnlyList<SymptomPeak> Peaks, PregnancyWeeks Weeks,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StartPoint>? Hours,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double DayMin,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double DayMax,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancySmell? Smell = null);

/// <summary>#323: um ritmo do corpo que a gravidez muda pela semana: <c>Target</c> é a bexiga (<c>bladder</c>, enche mais depressa), a fome ou o sono de vigília (<c>hunger</c>, <c>sleep</c>: caem mais
/// depressa), o passo (<c>walk</c>: o fator do passo) ou o descanso da noite (<c>rest</c>: o quanto o sono sobe dormindo). O fator vale <c>1 + (Factor − 1) × curva</c>.</summary>
public sealed record PregnancyFactor(string Target, double Factor, PregnancyWeeks Weeks);

/// <summary>#323: a licença do trabalho perto do parto: a partir da semana <c>FromWeek</c> a gestante empregada avisa e não vai mais; o empregador paga a fração <c>Pay</c> do turno.</summary>
public sealed record PregnancyLeave(double FromWeek, double Pay);

/// <summary>#323: as consultas de pré-natal no posto de saúde (o médico do bloco <c>Illness</c>, no horário dele): uma em cada semana de <c>Weeks</c>, a partir dela, até a próxima.
/// <c>Fee</c>: o que paga (0 = de graça); <c>ConsultMin</c>: quanto dura.</summary>
public sealed record PregnancyPrenatal(IReadOnlyList<int> Weeks, long Fee, int ConsultMin);

/// <summary>#323: a casa reage. <c>CookBelow</c>: com a fome dela abaixo disso e sem refeição pronta em casa, o parceiro (o cônjuge em casa e livre) cozinha para ela, com fome ou não;
/// <c>ChoresFromWeek</c>: daí em diante (e nos dias de enjoo forte) os afazeres da casa ficam com ele.</summary>
public sealed record PregnancyPartner(double CookBelow, double ChoresFromWeek);

/// <summary>#323: a pose da gestante parada em pé com o sintoma do dado (a dor nas costas) a partir de <c>Above</c>: o cliente desenha <c>Id</c> (as mãos nas costas) com o rótulo <c>Label</c>.</summary>
public sealed record PregnancyPose(string Id, string Symptom, double Above, string Label);

/// <summary>#420 (AD-361): as aversões da gravidez: <c>Count</c> tipos de comida (sorteados pela semente uma vez por gravidez, pelo peso de <c>Kinds</c>) que ela recusa nas semanas de
/// <c>Weeks</c> (a curva acima de zero): no prato vai outra coisa; só come o que enjoa sem nada mais em casa e com fome apertando (a regra do estragado).</summary>
public sealed record PregnancyAversions(PregnancyWeeks Weeks, int Count, IReadOnlyDictionary<string, double> Kinds);

/// <summary>#420 (AD-361): o desejo de comida da gravidez. A cada dia, com a chance <c>Chance</c> × a curva de <c>Weeks</c> (sorteada pela semente por pessoa e dia), ela quer um tipo de comida
/// (<c>Kinds</c>, pelo peso). Sem ele em casa, o parceiro sai para comprar <c>Buy</c> unidades (a ida rápida do mercado) e, se vai ao fogão, faz a refeição dele; ela come o desejado antes
/// (o uso que o serve pesa <c>Weight</c> na escolha) e o desejo atendido soma <c>Fun</c> à diversão. <c>EatBelow</c>: com o desejado que não vai ao fogão em casa (o sorvete, a fruta) e a fome
/// abaixo disso, ela vai comê-lo (o lanche da geladeira), com fome de refeição ou não; 0 = só quando come. <c>Aversions</c>: o que enjoa.</summary>
public sealed record PregnancyCravings(PregnancyWeeks Weeks, double Chance, IReadOnlyDictionary<string, double> Kinds, int Buy, double Fun, double Weight,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyAversions? Aversions = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double EatBelow = 0);

/// <summary>#323: o bloco <c>Pregnancy</c> do catálogo da casa: a gravidez do motor (<c>ReproductiveState</c>) vivida no corpo, a mesma regra para o jogador e o NPC. <c>WeekOffset</c>: semanas
/// somadas à idade da concepção (a idade gestacional conta da última menstruação). A barriga é a do contrato de sempre (<c>pregnancy</c> do NPC observável). <c>Texts</c>: <c>leave</c>,
/// <c>prenatal</c>, <c>cooked</c>.</summary>
public sealed record PregnancyRules(
    IReadOnlyList<PregnancyEffect> Effects, IReadOnlyList<PregnancyFactor> Factors,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyLeave? Leave = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyPrenatal? Prenatal = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyPartner? Partner = null,
    double WeekOffset = 2,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyPose? Pose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PregnancyCravings? Cravings = null);
