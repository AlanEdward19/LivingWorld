using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Cultures;

/// <summary>Um eixo de valor coletivo (#115): id livre, declarado pelo cenário (nunca <c>enum</c>). <see cref="Default"/> é a norma
/// da época do cenário: o valor em que os parâmetros dele (pressão da vocação, separação, herança) valem como escritos.
/// <see cref="Temperament"/> diz, por traço de personalidade, quanto o temperamento puxa a pessoa neste eixo (−1 a 1).</summary>
public sealed record CultureAxis(
    string Id, double Default = 50, double Min = 0, double Max = 100, IReadOnlyDictionary<string, double>? Temperament = null);

/// <summary>Perfil inicial de uma cultura: valor por eixo, na faixa do eixo; eixo ausente = o <see cref="CultureAxis.Default"/>.</summary>
public sealed record CultureProfile(int Culture, IReadOnlyDictionary<string, double> Values);

/// <summary>Consumidor causal: o eixo pesa <see cref="Weight"/> no alvo (<see cref="CultureTargets"/>). O alvo é multiplicado por
/// <c>1 + Σ peso × (valor − norma) / meia faixa</c>, nunca abaixo de zero: valor na norma = parâmetro do cenário intacto.</summary>
public sealed record CultureEffect(string Target, string Axis, double Weight);

/// <summary>Experiência coletiva: cada <see cref="Event"/> do ano empurra os eixos de <see cref="Push"/> (pontos da faixa 0–100) em
/// quem mora na cidade onde ele aconteceu. <see cref="Of"/> diz onde achar a cidade no payload: <c>npc:N</c>, <c>city:N</c> ou
/// <c>workplace:N</c> (N = campo). Evento de pessoa ou oficina conta por 100 moradores; evento da cidade conta inteiro.
/// <see cref="Source"/> restringe o sistema de origem (fauna e flora usam os mesmos tipos de morte).</summary>
public sealed record CultureExperience(string Event, string Of, IReadOnlyDictionary<string, double> Push, string? Source = null);

/// <summary>Cultura como estado (#115): eixos, perfil inicial de cada cultura, como a pessoa ganha e muda os próprios valores, como a
/// cidade segue os moradores, o contato entre cidades, a experiência do ano, a cisão de uma cultura nova e os consumidores.
/// Nulo no mundo = bloco ausente (nada muda, hash de antes). Taxas são frações por ano.</summary>
public sealed record CultureRules
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<CultureAxis> Axes { get; init; } = MedievalCulture.Axes;
    public IReadOnlyList<CultureProfile> Cultures { get; init; } = [];
    public IReadOnlyList<CultureEffect> Effects { get; init; } = MedievalCulture.Effects;
    public IReadOnlyList<CultureExperience> Experiences { get; init; } = MedievalCulture.Experiences;

    /// <summary>Quanto (pontos de 0–100) o temperamento extremo afasta a pessoa do que lhe ensinaram.</summary>
    public double TemperamentShift { get; init; } = 15;

    /// <summary>Acaso (± pontos, uniforme) do valor de cada pessoa quando ele nasce.</summary>
    public double PersonalSpread { get; init; } = 4;

    /// <summary>Fração da distância a quem a cria que a criança percorre por ano.</summary>
    public double UpbringingPerYear { get; init; } = 0.25;

    /// <summary>Fração da distância à cidade em que mora que o adulto percorre por ano.</summary>
    public double CityPerYear { get; init; } = 0.04;

    /// <summary>Fração da distância à gente de quem gosta que o adulto percorre por ano.</summary>
    public double PeersPerYear { get; init; } = 0.04;

    /// <summary>Afeto mínimo para alguém contar como par.</summary>
    public double PeerMinAffection { get; init; } = 30;

    /// <summary>A deriva: fração da distância aos moradores vivos que o perfil da cidade percorre por ano. 0 = perfil congelado.</summary>
    public double DriftPerYear { get; init; } = 0.2;

    /// <summary>Contato: até quantas horas de caminhada (em terreno plano) duas cidades se influenciam, e a fração da distância às
    /// vizinhas por ano (na distância zero; cai em linha reta até o alcance: um dia de viagem). Quem vive isolado diverge.</summary>
    public double ContactRangeHours { get; init; } = 10;
    public double ContactPerYear { get; init; } = 0.15;

    /// <summary>Teto (pontos por eixo por ano) do que a experiência empurra.</summary>
    public double MaxExperiencePerYear { get; init; } = 3;

    /// <summary>Cisão: a cidade cuja distância média (pontos) à referência da própria cultura passa de <see cref="SplitDistance"/> por
    /// <see cref="SplitYears"/> anos seguidos forma cultura nova, se tiver <see cref="SplitMinResidents"/> moradores. Os anos são
    /// uma geração: quem nasceu já no jeito novo é adulto. O mínimo de gente existe porque a média de um vilarejo oscila por acaso (#785).</summary>
    public double SplitDistance { get; init; } = 3;
    public int SplitYears { get; init; } = 25;
    public int SplitMinResidents { get; init; } = 50;

    /// <summary>A referência da cultura acompanha as cidades dela por esta fração ao ano: a cultura inteira muda sem se dividir.</summary>
    public double ReferencePerYear { get; init; } = 0.1;

    /// <summary>Dissonância (0–1, distância média dos adultos da casa ao perfil da cidade): na migração a nota da cidade vale
    /// <c>1 ÷ (1 + peso × dissonância)</c>; a casa cogita sair a partir da tolerância, com esta chance por ano no máximo dela. Medido na
    /// vila (#115): entre o próprio povo o temperamento já deixa a casa típica a 5 pontos do perfil, e 1 em 100 passa de 8 a 10; a
    /// tolerância fica logo acima da típica. Diante de um povo a 15 pontos, o peso faz a cidade dos seus valer ~40% mais, acima dos 15% que uma
    /// mudança exige.</summary>
    public double DissonanceWeight { get; init; } = 5;
    public double DissonanceTolerance { get; init; } = 0.06;
    public double DissonanceLeavePerYear { get; init; } = 2;

    /// <summary>Ideologias (#61). Nulo = nenhuma nasce e o campo fica fora do snapshot e do hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IdeologyRules? Ideologies { get; init; }

    /// <summary>A opinião sobre os outros povos (#1226). Nulo = ninguém tem, e o campo fica fora do snapshot e do hash.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public PeopleOpinionRules? Opinions { get; init; }

    /// <summary>Preset medieval: os 11 eixos de <c>docs/domain/society.md</c>.</summary>
    public static CultureRules Medieval { get; } = new();
}

/// <summary>Os alvos que o motor lê. Alvo novo (governo, comércio, revolta) = uma constante aqui e um
/// <see cref="CultureModel.Multiplier(CultureTarget?, int[])"/> no sistema que o consome.</summary>
public static class CultureTargets
{
    /// <summary><c>decision:Ação</c>: peso de uma ação de <see cref="Behavior.ActionType"/> na decisão (valores da pessoa).</summary>
    public const string DecisionPrefix = "decision:";
    /// <summary>Chance de socorrer uma casa em aperto (valores de quem ajuda).</summary>
    public const string AidGive = "aid.give";
    /// <summary>Pressão da casa na escolha do ofício (perfil da cidade).</summary>
    public const string VocationPressure = "norm.vocation-pressure";
    /// <summary>Chance de separação de quem deixou de amar (perfil da cidade).</summary>
    public const string Separation = "norm.separation";
    /// <summary>Parte do cônjuge na herança (perfil da cidade).</summary>
    public const string SpouseShare = "norm.spouse-share";
    /// <summary>#208: o quanto a pessoa crê que alguém possa ser possuído (valores de quem estranha, de quem procura e de quem trata).</summary>
    public const string PossessionBelief = "belief.possession";

    public static IReadOnlyList<string> Named { get; } = [AidGive, VocationPressure, Separation, SpouseShare, PossessionBelief];
}
