using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;

namespace LivingWorld.Domain.Cognition;

/// <summary>#144: o que uma pessoa sabe de um fato da história, porque viu (<see cref="Hops"/> 0) ou porque lhe contaram. É a versão
/// <b>dela</b>: quem (<see cref="Who"/>, <see cref="Whom"/>), quando e quão grave podem já ter chegado errados. Sem texto: a fala é
/// montada na apresentação. <see cref="Fact"/> só liga as versões do mesmo caso; o motor nunca o usa para ler a verdade.</summary>
public readonly record struct HeardFact(
    long Fact, WorldEventKind What, KnowledgeKind Kind, long Who, long Whom, long When, int Magnitude, int Hops, long From, long Tick, CellCoord? Place = null)
{
    /// <summary>#1155: o que enfraquece <see cref="Who"/>, no relato de uma fraqueza; também pode ter chegado errado.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? About { get; init; }

    /// <summary>#1566: saiu no jornal do povo escondido: não se conta a quem é de fora.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Folk { get; init; }

    /// <summary>#1566: a notícia diz quem é um mascarado: quem a soube passa a saber.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Reveals { get; init; }

    public Knowledge ToKnowledge() => new(Kind, Who, Place, Magnitude, When);
}

/// <summary>#144: com quem se conversa, o assunto da conversa, a testemunha imperfeita e a notícia da morte. Nulo em <see cref="PsycheRules"/> = <see cref="Default"/>.
/// O assunto só existe onde a história está ligada. A chance de ver e a de trocar a pessoa são as do crime (<c>JusticeRules</c>, AD-150), e
/// a distorção de cada passagem é a da tradição oral (Fase 10). Números sem fonte direta são escolha do modelo.</summary>
public sealed record GossipRules
{
    /// <summary>Cada conversa pode passar um relato que quem fala conhece.</summary>
    public bool Topic { get; init; } = true;

    /// <summary>Quem presenciou lembra com erro que cresce com o tempo e com a distância emocional.</summary>
    public bool WitnessError { get; init; } = true;

    /// <summary>A morte longe de casa só é sabida quando a notícia chega.</summary>
    public bool DeathNews { get; init; } = true;

    /// <summary>Quanto um desconhecido atrai a mais (o mais extrovertido) ou a menos (o menos) numa conversa, em pontos de afeto; quem está no
    /// meio da escala não muda.</summary>
    public double StrangerPull { get; init; } = 30;

    /// <summary>Chance de o mais extrovertido puxar conversa também com um desconhecido que está por perto; cai a zero no meio da escala.</summary>
    public double GreetChance { get; init; } = 0.5;

    /// <summary>Conversar sem alvo: atende a necessidade, não faz vínculo nem leva notícia. Só para medir o que a conversa com alguém faz
    /// pelo mundo.</summary>
    public bool TalkWithoutPartner { get; init; }

    /// <summary>Relatos que uma pessoa guarda; o mais fraco dá lugar.</summary>
    public int Capacity { get; init; } = 6;

    /// <summary>Quem estava na célula e não fazia parte do fato: até tantos podem ter visto.</summary>
    public int MaxWitnesses { get; init; } = 4;

    /// <summary>Chance de contar algo numa conversa: base e o que o afeto pleno (100) soma.</summary>
    public double TellBase { get; init; } = 0.3;

    public double TellPerAffection { get; init; } = 0.5;

    /// <summary>Meia-vida (dias) do interesse por um relato; abaixo de <see cref="ForgetBelow"/> (0–1) ele é esquecido.</summary>
    public double InterestHalfLifeDays { get; init; } = 60;

    public double ForgetBelow { get; init; } = 0.1;

    /// <summary>Meia-vida (dias) da precisão da testemunha próxima; quem não tem laço com a pessoa do fato perde duas vezes mais depressa.</summary>
    public double RecallHalfLifeDays { get; init; } = 365;

    /// <summary>Erro com a precisão toda perdida: fração do tempo passado (a data) e pontos de gravidade (0–100).</summary>
    public double DateErrorAtFullLoss { get; init; } = 0.5;

    public double MagnitudeErrorAtFullLoss { get; init; } = 40;

    /// <summary>Quanto a chance de trocar a pessoa cresce com a precisão toda perdida (1 + isto) vezes a do instante.</summary>
    public double ConfusionGrowth { get; init; } = 3;

    /// <summary>A até tantas células do corpo a pessoa vê a morte.</summary>
    public int SightCells { get; init; } = 1;

    /// <summary>Quem viu e não conhece a família leva tantas horas a mais até a notícia achar a casa.</summary>
    public int StrangerHours { get; init; } = 24;

    /// <summary>Sem ninguém por perto, a casa dá falta e sai à procura depois de tantas horas.</summary>
    public int SearchAfterHours { get; init; } = 24;

    /// <summary>A vila inteira já sabe depois de tantos dias.</summary>
    public int VillageKnowsDays { get; init; } = 7;

    public static GossipRules Default { get; } = new();

    /// <summary>A vila de antes: conversa sem assunto, testemunha exata, morte sabida na hora e a mesma escolha de com quem falar.</summary>
    public static GossipRules Disabled { get; } = new() { Topic = false, WitnessError = false, DeathNews = false, StrangerPull = 0, GreetChance = 0 };

    public string? Validate()
    {
        if (StrangerPull is not (>= 0 and <= 100)) return "Psyche.Gossip.StrangerPull: fora de [0,100]";
        if (GreetChance is not (>= 0 and <= 1)) return "Psyche.Gossip.GreetChance: fora de [0,1]";
        if (Capacity < 0) return "Psyche.Gossip.Capacity: deve ser >= 0";
        if (MaxWitnesses < 0) return "Psyche.Gossip.MaxWitnesses: deve ser >= 0";
        if (TellBase is < 0 or > 1 || TellPerAffection is < 0 or > 1) return "Psyche.Gossip: a chance de contar deve estar em [0,1]";
        if (InterestHalfLifeDays <= 0 || RecallHalfLifeDays <= 0) return "Psyche.Gossip: meia-vida deve ser > 0";
        if (ForgetBelow is < 0 or > 1) return "Psyche.Gossip.ForgetBelow: deve estar em [0,1]";
        if (DateErrorAtFullLoss is < 0 or > 1 || MagnitudeErrorAtFullLoss is < 0 or > 100 || ConfusionGrowth < 0) return "Psyche.Gossip: erro da testemunha fora da faixa";
        if (SightCells < 0 || StrangerHours < 0 || SearchAfterHours < 1 || VillageKnowsDays < 1) return "Psyche.Gossip: prazo da notícia fora da faixa";
        return null;
    }
}
