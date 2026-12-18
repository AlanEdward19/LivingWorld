namespace LivingWorld.Domain.Objects;

/// <summary>#262: momentos (moodlets), emoções, aspirações e desejos como catálogo do cenário (<c>scenarios/catalog/moods.json</c>). O código só conhece
/// mecanismos genéricos (gatilho, peso, duração, empilhar, efeito, condição de desejo); nome, número e frase são dado. Nulo = cenário sem humor (omitido do snapshot e do hash).</summary>
public sealed record MoodCatalog(
    MoodRules Rules,
    IReadOnlyList<MoodEmotion> Emotions,
    IReadOnlyList<MomentDef> Moments,
    IReadOnlyList<AspirationDef> Aspirations,
    IReadOnlyList<WishDef> Wishes)
{
    public MomentDef? Moment(string id) => IndexOf(this).Moments.GetValueOrDefault(id);
    public MoodEmotion? Emotion(string id) => IndexOf(this).Emotions.GetValueOrDefault(id);
    public AspirationDef? Aspiration(string id) => IndexOf(this).Aspirations.GetValueOrDefault(id);
    public WishDef? Wish(string id) => IndexOf(this).Wishes.GetValueOrDefault(id);

    // índices fora do record (a igualdade compararia campos privados): a leitura do humor roda por NPC e por hora, sem varrer lista nem alocar
    private sealed record Index(Dictionary<string, MomentDef> Moments, Dictionary<string, MoodEmotion> Emotions, Dictionary<string, AspirationDef> Aspirations, Dictionary<string, WishDef> Wishes);

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<MoodCatalog, Index> Indexes = new();

    private static Index IndexOf(MoodCatalog c) => Indexes.GetValue(c, static m => new Index(
        Pick(m.Moments, x => x.Id), Pick(m.Emotions, x => x.Id), Pick(m.Aspirations, x => x.Id), Pick(m.Wishes, x => x.Id)));

    private static Dictionary<string, T> Pick<T>(IReadOnlyList<T> list, Func<T, string> id)
    {
        var map = new Dictionary<string, T>(list.Count);
        foreach (var item in list) map.TryAdd(id(item), item); // o primeiro de um id repetido vale (a validação do carregador reprova repetido)
        return map;
    }
}

/// <summary><c>ScorePerWeight</c>: pontos da nota de humor (0–100) por ponto de peso dos momentos; <c>PsycheWeight</c>: o peso (em pontos de momento) da emoção
/// da psique no máximo; <c>ScoreSwing</c> (#267): amplitude máxima, em pontos, que os momentos movem a nota (curva suave, 0 = linear de antes: a nota não satura em 20 minutos);
/// <c>EmotionCap</c>: teto, em pontos de peso, da soma dos momentos de uma mesma emoção (0 = sem teto); <c>WishDailyPool</c>: quantos desejos do catálogo valem por dia para cada
/// pessoa (rotação diária pelo RNG do mundo; 0 = todos); <c>WishCooldownHours</c>: horas até um desejo cumprido poder voltar; <c>WishSlots</c>/<c>WishHours</c>: quantos desejos de cada vez e por quanto tempo valem; <c>WishPoints</c>: pontos de satisfação padrão;
/// <c>NeedReasonLowest</c> e <c>NeedNames</c> (#274): sem momento nem necessidade abaixo de <c>NeedReasonBelow</c>, a causa é a necessidade mais baixa de todas (também fome, sede, sono e convívio, pelos nomes de <c>NeedNames</c>), no texto de <c>NeedReasonLowest</c>:
/// o humor nunca fica sem causa. <c>PsycheReason</c> (#275): com a nota abaixo de 50 e nenhum momento que a explique, se o que mais a puxa para baixo é a psique (e não uma necessidade), a causa é a emoção dela neste texto ("{emotion}"), em vez da barra mais baixa que quase não pesa. <c>RewardMoment</c>: momento que o desejo cumprido dá; <c>GoalUrgency</c>: urgência do desejo na lista de metas; <c>Calm</c>: emoção quando nada pesa.</summary>
public sealed record MoodRules(
    double ScorePerWeight = 4, double PsycheWeight = 4, int WishSlots = 3, int WishHours = 6, int WishPoints = 10, string? RewardMoment = null,
    int GoalUrgency = 25, string? Calm = null, int MaxMoments = 16, double EmotionMin = 1, double AspirationBoost = 3,
    double ScoreSwing = 0, double EmotionCap = 0, int WishDailyPool = 0, int WishCooldownHours = 0,
    string? NeedReason = null, double NeedReasonBelow = 60,
    string? NeedReasonLowest = null, IReadOnlyDictionary<string, string>? NeedNames = null, string? PsycheReason = null);

/// <summary>Emoção do humor: <c>Face</c> é a emoção da psique que o rosto do boneco já sabe desenhar (joy, grief, fear, anger, shame, loneliness); <c>Psyche</c> liga a emoção
/// da psique a esta (a mais forte entra no humor); <c>Icon</c> é o nome do ícone do cliente. #534: <c>NameFemale</c> é a forma do nome para a mulher ("Tranquila"; nula = a mesma).</summary>
public sealed record MoodEmotion(string Id, string Name, string Icon, string? Face = null, string? Psyche = null, string? Color = null, int? ScoreMin = null, int? ScoreMax = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? NameFemale = null)
{
    /// <summary>#534: o nome no gênero da pessoa, pelo dado (nunca por regra de terminação).</summary>
    public string NameFor(LivingWorld.Domain.Population.Sex sex) => Gendered.Pick(Name, NameFemale, sex);
}

/// <summary>#534: a forma de um texto que concorda com o gênero da pessoa vem do dado (<c>nameFemale</c>, <c>textFemale</c>, <c>titleFemale</c>); sem a forma feminina, a
/// mesma para os dois ("Triste", "Com frio"). Só apresentação: o motor decide por id.</summary>
public static class Gendered
{
    public static string Pick(string text, string? female, LivingWorld.Domain.Population.Sex sex) =>
        sex == LivingWorld.Domain.Population.Sex.Female && !string.IsNullOrEmpty(female) ? female : text;
}

/// <summary>Quando o momento surge (#268: <c>MinBed</c> (#275, só em <c>action</c> Sleep): o extra mínimo da melhor cama da casa (o <c>sleep</c> do descritor) para o momento nascer: a cama melhor não encurta a noite, paga em humor; <c>Needs</c> = o id de um momento que quem o recebe precisa estar vivendo: "fez as pazes" só de quem brigou). <c>Kind</c>: <c>use</c> (fim natural do uso do catálogo), <c>action</c> (ação do motor concluída), <c>social</c> (interação aceita ou
/// recusada), <c>life</c> (fato da vida, <c>LifeEventKind</c>), <c>reward</c> (só o motor o dá: desejo cumprido, marco) ou <c>state</c> (enquanto a condição vale, sem estado guardado: necessidade abaixo ou acima de um nível, ou, #264, <c>Ambient</c>: uma medida do cômodo onde a pessoa está, hoje <c>beauty</c>; #316, <c>Clothes</c>: a roupa vestida, <c>dirt</c> (0–100 = limpa até suja) ou <c>condition</c> (conservação)).</summary>
public sealed record MomentTrigger(
    string Kind, string? Use = null, string? Action = null, string? Interaction = null, string? Category = null, string? Result = null, string? Side = null,
    string? Life = null, string? Need = null, double? Below = null, double? Above = null,
    string? Ambient = null, double? MinShare = null, string? Needs = null, double? MinBed = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Symptom = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Clothes = null);

/// <summary>Efeitos reais do momento: <c>UseRate</c> multiplica o que os usos de objeto entregam (rendimento); <c>SocialBias</c> multiplica a vontade de iniciar interações de cada
/// categoria (o que o NPC escolhe fazer).</summary>
public sealed record MomentEffects(double UseRate = 1, IReadOnlyDictionary<string, double>? SocialBias = null);

/// <summary>Um momento: o nome pode citar <c>{other}</c> (quem causou). <c>Weight</c> pode ser negativo; <c>DurationMin</c> (de mundo) só vale para os de evento;
/// <c>Stack</c> soma até <c>MaxStack</c> ocorrências (senão renova).</summary>
public sealed record MomentDef(
    string Id, string Name, string Emotion, double Weight, MomentTrigger Trigger, int DurationMin = 0, bool Stack = false, int MaxStack = 1,
    MomentEffects? Effects = null, double Falloff = 1,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? NameFemale = null)
{
    /// <summary>#534: "Aliviada", "Elogiada por {other}" para a mulher, pelo dado.</summary>
    public string NameFor(LivingWorld.Domain.Population.Sex sex) => Gendered.Pick(Name, NameFemale, sex);
}

public sealed record AspirationMilestone(int Points, string Name, string? Moment = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? NameFemale = null)
{
    public string NameFor(LivingWorld.Domain.Population.Sex sex) => Gendered.Pick(Name, NameFemale, sex);
}

/// <summary>Aspiração de vida: escolhida pela personalidade (<c>Affinity</c>: traço → peso, a soma de peso × (traço − 50)/50 mais alta vence); <c>Wishes</c> amplia o peso dos desejos
/// ligados a ela; <c>Milestones</c> são os marcos em pontos de satisfação.</summary>
public sealed record AspirationDef(
    string Id, string Name, string Text, IReadOnlyDictionary<string, double> Affinity, IReadOnlyList<AspirationMilestone> Milestones);

/// <summary>Condição de estado de um desejo ou de um momento: necessidade abaixo ou acima de um nível, e se tem cônjuge.</summary>
public sealed record WishWhen(string? Need = null, double? Below = null, double? Above = null, bool? Spouse = null);

/// <summary>Como o desejo se cumpre: pelo mesmo vocabulário dos gatilhos; <c>Target</c> (<c>spouse</c>|<c>housemate</c>) liga a uma pessoa e vale só com ela.</summary>
public sealed record WishFulfill(
    string Kind, string? Use = null, string? Interaction = null, string? Category = null, string? Action = null, string? Need = null, double? Above = null, double? MinShare = null);

/// <summary>Desejo curto: <c>Text</c> cita <c>{other}</c>; <c>When</c> é o estado que o faz surgir; <c>Aspirations</c> lista as que o favorecem (peso × <c>AspirationBoost</c>). #318: com <c>OnlyWhile</c> o desejo
/// só vive enquanto o <c>When</c> vale ("dormir abraçado" com sono: descansado de manhã, o desejo da noite some).</summary>
public sealed record WishDef(
    string Id, string Text, WishFulfill Fulfill, double Weight = 1, WishWhen? When = null, string? Target = null, int Points = 0,
    IReadOnlyList<string>? Aspirations = null, string? Reward = null, bool OnlyWhile = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? TextFemale = null)
{
    /// <summary>#534: "Dormir abraçada com {other}" para a mulher, pelo dado.</summary>
    public string TextFor(LivingWorld.Domain.Population.Sex sex) => Gendered.Pick(Text, TextFemale, sex);
}

/// <summary>Um momento vivo na pessoa: o id do catálogo, quando acaba (ms de mundo), quantas vezes empilhou e quem causou (id do NPC + 1; 0 = ninguém, porque o primeiro NPC tem id 0).</summary>
public readonly record struct MomentInstance(string Id, long UntilMs, int Count, long Other);

/// <summary>Um desejo ativo: o id, quem é o alvo (id do NPC + 1; 0 = ninguém) e desde quando (ms).</summary>
public readonly record struct WishInstance(string Id, long Other, long SinceMs);

/// <summary>Um desejo cumprido ou marco alcançado, para o aviso do cliente: texto já escrito, quando (ms) e pontos ganhos.</summary>
public readonly record struct WishDone(string Id, string Text, long AtMs, int Points, bool Milestone = false);

/// <summary>#262: o que a pessoa guarda do humor: momentos vivos, desejos ativos, pontos de satisfação e os últimos cumpridos. Nulo = nada ainda (omitido do snapshot e do hash).</summary>
public sealed record MoodState(
    IReadOnlyList<MomentInstance> Moments, IReadOnlyList<WishInstance> Wishes, int Points = 0, int Done = 0, IReadOnlyList<WishDone>? Recent = null)
{
    public static MoodState Empty { get; } = new([], []);
}
