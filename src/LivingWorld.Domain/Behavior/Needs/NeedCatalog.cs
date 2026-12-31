using System.Text.Json.Serialization;
using LivingWorld.Domain.Cognition;

namespace LivingWorld.Domain.Behavior.Needs;

/// <summary>#147: onde a pessoa está, para o que o lugar dá à necessidade. <see cref="Home"/> no dado vale para a casa com a família e para a
/// de quem mora só; <see cref="FamilyHome"/>, só para a primeira. <see cref="Venue"/> é o tipo de local que o cenário declara lugar de lazer
/// (a taverna, o salão), por <see cref="NeedCatalog.VenueLocationTypeIds"/>.</summary>
public enum NeedPlace : byte
{
    Elsewhere,
    Home,
    FamilyHome,
    Square,
    Market,
    Work,
    Venue,
    Friend,
    Stroll,

    /// <summary>Preso, sequestrado, asilado ou escondido: a cela não é casa nem largo, esteja onde estiver.</summary>
    Held,
}

/// <summary>#147: com quem se conversou.</summary>
public enum NeedCompany : byte
{
    Anyone,

    /// <summary>Parente, da mesma casa ou alguém de quem gosta.</summary>
    Own,

    /// <summary>Alguém de fora que veio à casa dela.</summary>
    Visit,
}

/// <summary>#147: estado do mundo ou da pessoa (0..1) que enche ou gasta a necessidade. Lido uma vez por dia da pessoa, num despertar que já existe.</summary>
public enum NeedState : byte
{
    /// <summary>Medo sentido agora (AD-138).</summary>
    Fear,
    Shame,
    Grief,

    /// <summary>Lembrança de furto, traição, violência ou abandono.</summary>
    Harm,

    /// <summary>Lembrança de fome.</summary>
    Famine,

    /// <summary>Despensa da casa sobre a meta de dias.</summary>
    Pantry,
    Homeless,

    /// <summary>Mora com alguém.</summary>
    Family,

    /// <summary>Pessoas de quem gosta (<see cref="NeedCatalog.FriendsFull"/> ou mais = 1).</summary>
    Friends,

    /// <summary>A melhor habilidade sobre o teto.</summary>
    Skill,

    /// <summary>Dono de um local de trabalho.</summary>
    Owner,

    /// <summary>Respeito médio que os conhecidos têm por ela.</summary>
    Respect,
    Employed,

    /// <summary>Tem filho vivo na casa.</summary>
    Parent,

    /// <summary>Largou o trabalho porque o corpo não dá mais (#151).</summary>
    Retired,

    /// <summary>Tem neto criança na casa.</summary>
    Grandparent,

    /// <summary>Em casa, depois de parar, ensina a criança que mora ali (#151).</summary>
    Teaching,

    /// <summary>Cuida de um velho ou cobre a gestante da casa (#151).</summary>
    Caregiver,

    /// <summary>O frio que sente dentro de casa (#189): os graus que faltam, já com a roupa, sobre <see cref="NeedCatalog.ColdDegreesFull"/>.</summary>
    Cold,

    /// <summary>Perdeu a casa e vive num abrigo levantado às pressas (#831).</summary>
    Shelter,
}

/// <summary>#147: uma fonte da necessidade. As condições declaradas valem juntas: a ação, o lugar, o objeto da casa, a companhia ou o estado.
/// Com <see cref="Company"/>, <see cref="Amount"/> pontos por conversa; com <see cref="State"/>, <see cref="PerHour"/> × o estado, a toda hora;
/// nas outras, <see cref="PerHour"/> enquanto a ação e o lugar durarem. Negativo gasta (o trabalho braçal cansa).</summary>
public sealed record NeedSource
{
    public ActionType? Action { get; init; }
    public NeedPlace? Place { get; init; }

    /// <summary>Id do objeto (catálogo de objetos do cenário) na mobília da casa em que a pessoa está.</summary>
    public string? Object { get; init; }
    public NeedState? State { get; init; }
    public NeedCompany? Company { get; init; }
    public double PerHour { get; init; }
    public double Amount { get; init; }
}

/// <summary>#147: quanto a emoção cresce por dia (0..1) com a necessidade em zero (proporcional ao que falta para a linha).</summary>
public sealed record NeedMood(Emotion Emotion, double PerDay);

/// <summary>#147: uma necessidade do catálogo do cenário. As do corpo (<see cref="NeedCatalog.BodyIds"/>) só declaram a queda, o peso e a ação que as serve
/// (a fisiologia é do motor); as outras declaram tudo aqui. Abaixo de <see cref="Low"/> ela pesa, na proporção do que falta (0 na linha, 1 em
/// zero), vezes <see cref="Weight"/>.</summary>
public sealed record NeedKind
{
    public required string Id { get; init; }

    /// <summary>O nome, a cor da barra e o aviso de quando falta, para a ficha da pessoa; sem nome, a ficha não a mostra.</summary>
    public string? Name { get; init; }
    public string? Color { get; init; }
    public string? Alert { get; init; }
    public double DecayPerHour { get; init; }
    public double Weight { get; init; } = 1;
    public IReadOnlyList<NeedSource> SatisfiedBy { get; init; } = [];

    /// <summary>Nível (0..100) abaixo do qual a necessidade pesa.</summary>
    public double Low { get; init; } = 40;
    public double Initial { get; init; } = 70;

    /// <summary>Pontos de utilidade que cada ação ganha (ou perde) com a necessidade em zero.</summary>
    public IReadOnlyDictionary<ActionType, double>? Actions { get; init; }

    /// <summary>Peso somado a cada destino do tempo livre com a necessidade em zero (a casa sem nada a pedir pesa 20 a 100; o largo, 10 a 60).</summary>
    public IReadOnlyDictionary<NeedPlace, double>? Places { get; init; }

    /// <summary>Fração a mais na meta de despensa da casa (0,5 = metade a mais).</summary>
    public double HoardGain { get; init; }

    /// <summary>Pontos contra repetir no tempo livre o que se acabou de fazer (quem está entediado troca a conversa pelo passeio e o ócio pela conversa).</summary>
    public double Variety { get; init; }

    /// <summary>Quanto evita ir aonde está quem lhe fez mal (0..1).</summary>
    public double AvoidsHarmers { get; init; }

    /// <summary>Apelo a mais de conversar com os seus (na escala do afeto, 0..100).</summary>
    public double OwnAppeal { get; init; }

    /// <summary>Chance de deixar o turno do dia (0..1).</summary>
    public double SkipsWork { get; init; }

    public NeedMood? Mood { get; init; }
}

/// <summary>#147: o catálogo de necessidades do cenário (bloco <c>NeedCatalog</c>). Ausente = só as quatro do corpo, como sempre; as quatro podem ser
/// declaradas aqui no lugar dos campos soltos (<c>HungerDecayPerHour</c>...). O nível é por pessoa (<see cref="NeedLevels"/>), acertado quando a
/// ação dela muda: nada por tick.</summary>
public sealed record NeedCatalog
{
    public const int MaxInner = 16;
    public static IReadOnlyList<string> BodyIds { get; } = ["hunger", "thirst", "sleep", "social"];

    public IReadOnlyList<NeedKind> Needs { get; init; } = [];

    /// <summary>Idade a partir da qual as necessidades de dentro existem.</summary>
    public int MinAgeYears { get; init; } = 12;

    /// <summary>Tipos de local de trabalho que são lugar de lazer.</summary>
    public IReadOnlyList<int> VenueLocationTypeIds { get; init; } = [];

    /// <summary>De quantos em quantos dias os estados (despensa, ofício, amigos, medo) de cada pessoa são lidos de novo.</summary>
    public int ReviewDays { get; init; } = 4;

    /// <summary>Dias seguidos de falta que entram juntos no humor.</summary>
    public int MoodDays { get; init; } = 8;

    /// <summary>Dias de comida por pessoa da casa com que a despensa conta como cheia (<see cref="NeedState.Pantry"/> = 1).</summary>
    public double PantryDaysFull { get; init; } = 4;

    /// <summary>Pessoas de quem gosta com que <see cref="NeedState.Friends"/> = 1.</summary>
    public int FriendsFull { get; init; } = 3;

    public const double DefaultColdDegrees = 10;

    /// <summary>Graus de frio sentidos em casa com que <see cref="NeedState.Cold"/> = 1; nulo: <see cref="DefaultColdDegrees"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public double? ColdDegreesFull { get; init; }

    private NeedTables? _tables;

    public NeedCatalog() { }

    // a cópia (with) monta as próprias tabelas: as do original são das necessidades dele
    private NeedCatalog(NeedCatalog from) =>
        (Needs, MinAgeYears, VenueLocationTypeIds, ReviewDays, MoodDays, PantryDaysFull, FriendsFull, ColdDegreesFull) =
        (from.Needs, from.MinAgeYears, from.VenueLocationTypeIds, from.ReviewDays, from.MoodDays, from.PantryDaysFull, from.FriendsFull, from.ColdDegreesFull);

    /// <summary>As tabelas prontas do catálogo (só leitura, montadas uma vez).</summary>
    [JsonIgnore]
    public NeedTables Tables => _tables ??= new NeedTables(this);

    /// <summary>A necessidade do corpo declarada no catálogo, ou nulo.</summary>
    public NeedKind? Body(string id)
    {
        foreach (var need in Needs)
            if (need.Id == id) return need;
        return null;
    }

    public static bool IsBody(string id) => id is "hunger" or "thirst" or "sleep" or "social";

    // As tabelas são derivadas: dois catálogos iguais seguem iguais tenham ou não montado as suas.
    public bool Equals(NeedCatalog? other) =>
        other is not null && ReferenceEquals(Needs, other.Needs) && MinAgeYears == other.MinAgeYears && ReviewDays == other.ReviewDays
        && MoodDays == other.MoodDays && PantryDaysFull == other.PantryDaysFull && FriendsFull == other.FriendsFull && ColdDegreesFull == other.ColdDegreesFull && ReferenceEquals(VenueLocationTypeIds, other.VenueLocationTypeIds);

    public override int GetHashCode() => HashCode.Combine(Needs, MinAgeYears, VenueLocationTypeIds);
}
