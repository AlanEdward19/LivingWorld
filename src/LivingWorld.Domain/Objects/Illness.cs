using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Objects;

/// <summary>#321: casos por pessoa por ano a partir de uma idade (a curva é em degraus: vale a última faixa cuja idade a pessoa já tem).</summary>
public sealed record IllnessAgeRate(int FromAge, double PerYear);

/// <summary>#321 (ADR-0060): uma doença do sandbox, em dado (<c>Illness.profiles</c>). O corpo a sente pelo episódio <c>Cause</c> do bloco <c>Symptoms</c> (o gancho da #320): a curva, os
/// sintomas e o que eles fazem (deitar, faltar, render menos) são de lá; aqui ficam o ciclo e o contágio. Pega do ambiente (<c>Ambient</c>, casos por ano pela idade, vezes o peso do mês em
/// <c>Season</c>) ou de alguém contagioso num contato do passo fino (<c>Contact</c>: chance por contato em cada via: <c>home</c> por hora sob o mesmo teto, <c>talk</c> por conversa,
/// <c>visit</c> por visita recebida, <c>work</c> por turno junto, <c>shop</c> por compra com quem atende). Incuba de <c>IncubationMinH</c> a <c>IncubationMaxH</c> horas; contagia de
/// <c>ContagiousBeforeH</c> antes do sintoma até <c>ContagiousAfterH</c> depois; a gravidade sorteada (<c>SeverityMin</c>–<c>SeverityMax</c>) escala o pico e a duração do episódio. Sarado,
/// fica imune <c>ImmunityDays</c>. <c>DoctorShorten</c>: a fração do resto da doença que o tratamento do médico tira; <c>SeeDoctor</c>: quem sente essa doença procura o médico logo.
/// <c>Neglect</c> (#1150): os casos a mais por ano de quem passasse o ano inteiro com a necessidade abaixo da linha do efeito <c>sickness</c> dela; corre só nas horas em que ela está lá.</summary>
public sealed record IllnessProfile(
    string Id, string Name, string Cause,
    int IncubationMinH, int IncubationMaxH,
    int ContagiousBeforeH, int ContagiousAfterH,
    IReadOnlyDictionary<string, double> Contact,
    IReadOnlyList<IllnessAgeRate> Ambient,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<double>? Season,
    int ImmunityDays, double SeverityMin, double SeverityMax,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] double DoctorShorten = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool SeeDoctor = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, double>? Neglect = null)
{
    /// <summary>Os casos por ano do ambiente para a idade <paramref name="age"/> (a última faixa alcançada; antes da primeira, 0).</summary>
    public double AmbientAt(int age)
    {
        double rate = 0;
        for (int i = 0; i < Ambient.Count; i++)
            if (age >= Ambient[i].FromAge) rate = Ambient[i].PerYear;
        return rate;
    }

    /// <summary>A chance por contato pela via (0 se o perfil não pega por ela).</summary>
    public double ContactChance(string via) => Contact.TryGetValue(via, out var chance) ? chance : 0;

    [JsonIgnore] public bool Contagious => Contact.Count > 0 && ContagiousBeforeH + ContagiousAfterH > 0;
}

/// <summary>#321: o remédio da loja do bairro. <c>Resource</c>: o recurso que a loja vende e a casa guarda (uma dose por unidade); <c>Use</c>: o uso da casa que toma a dose (gasta a unidade);
/// <c>Relief</c>: o episódio (de picos negativos) que a dose começa — alivia, não cura. Toma quando um dos sintomas de <c>Treats</c> passa de <c>TakeAbove</c> e a última dose foi há
/// <c>EveryH</c> horas ou mais. Sem remédio em casa, alguém vai comprar <c>BuyUnits</c> doses (quem cuida, ou o próprio doente que não precisa de cama) e fica <c>ShopMin</c> na loja.</summary>
public sealed record IllnessMedicine(int Resource, string Use, string Relief, IReadOnlyList<string> Treats, double TakeAbove, int EveryH, int BuyUnits, int ShopMin);

/// <summary>#321: o médico do bairro (o posto de saúde, fora do mapa como o turno fora do mapa). Quem não melhora (<c>AfterH</c> horas de sintoma com a doença ainda em <c>Above</c> ou mais),
/// quem desmaiou de novo ou quem tem a doença que pede médico vai à consulta no horário (<c>OpenHour</c>–<c>CloseHour</c>, nos dias <c>Days</c>): <c>TravelMin</c> de ida e de volta,
/// <c>ConsultMin</c> lá, paga <c>Fee</c> ao caixa da cidade. Sai com o tratamento (o <c>DoctorShorten</c> do perfil e o alívio <c>Relief</c>) e o atestado de <c>NoteDays</c> dias.</summary>
public sealed record IllnessDoctor(string Name, long Fee, int TravelMin, int ConsultMin, int OpenHour, int CloseHour,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? Days,
    int AfterH, double Above,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Relief, int NoteDays);

/// <summary>#321 (ADR-0060): o bloco <c>Illness</c> do catálogo da casa. <c>AvoidVisitAbove</c>: com a doença sentida nessa intensidade a pessoa não visita ninguém, e quem sabe (falou com
/// ela depois do sintoma) não a visita; <c>CarerFactor</c>: quem cuida (o cônjuge, que compra o remédio) pega o contágio da casa por esse fator; <c>DayFromHour</c>–<c>DayToHour</c>: o
/// doente de cama levanta para o remédio e o médico só nesse horário. <c>SickPayWithNote</c>/<c>SickPayWithout</c>: a fração do turno que o empregador paga a quem avisou que está doente,
/// com e sem atestado. <c>Texts</c>: <c>onset</c>, <c>bought</c>, <c>noMedicine</c>, <c>doctor</c>, <c>noDoctor</c>, <c>recovered</c>, <c>sickNote</c>.</summary>
public sealed record IllnessRules(
    IReadOnlyList<IllnessProfile> Profiles,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IllnessMedicine? Medicine,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IllnessDoctor? Doctor,
    double AvoidVisitAbove, double CarerFactor, int DayFromHour, int DayToHour,
    double SickPayWithNote, double SickPayWithout,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, string>? Texts = null)
{
    public IllnessProfile? Find(string id)
    {
        for (int i = 0; i < Profiles.Count; i++)
            if (Profiles[i].Id == id) return Profiles[i];
        return null;
    }
}
