namespace LivingWorld.Domain.Behavior.Needs;

/// <summary>#147: o catálogo de dentro virado em tabelas densas, para o acerto e a decisão não percorrerem listas: taxa por (ação, lugar,
/// necessidade), linha de cada uma e o que cada uma puxa.</summary>
public sealed class NeedTables
{
    /// <summary>Lugares em que se fica (o do amigo e o do passeio são destinos: quem está lá está em <see cref="NeedPlace.Elsewhere"/>).</summary>
    private const int Stands = (int)NeedPlace.Held + 1;
    private const int PlaceCount = (int)NeedPlace.Stroll + 1;
    public static int ActionCount { get; } = Enum.GetValues<ActionType>().Length;

    private readonly int[] _rate;
    private readonly bool[] _placeMatters = new bool[ActionCount];

    /// <summary>As necessidades de dentro, na ordem dos níveis.</summary>
    public NeedKind[] Inner { get; }

    public int Count => Inner.Length;

    /// <summary>A linha de cada uma, em milésimos.</summary>
    public int[] Low { get; }

    /// <summary>Peso de cada uma por ponto que falta (peso / linha / 1000).</summary>
    public double[] PerMissing { get; }

    /// <summary>Pontos de utilidade por (necessidade, ação) em zero.</summary>
    public double[] Pull { get; }

    /// <summary>Peso por (necessidade, destino) em zero.</summary>
    public double[] PlaceWeight { get; }

    /// <summary>Um bit por necessidade que muda cada decisão: quem lê filtra os bits baixos por aqui antes de fazer conta.</summary>
    public int PullsMask { get; }
    public int PlacesMask { get; }
    public int HoardMask { get; }
    public int AvoidMask { get; }
    public int OwnMask { get; }
    public int SkipMask { get; }
    public int VarietyMask { get; }
    public bool HasVenues { get; }

    /// <summary>Alguma necessidade ganha com a conversa.</summary>
    public bool HasCompany { get; }

    private readonly int[] _company;

    /// <summary>Alguma necessidade ganha com a visita recebida.</summary>
    public bool HasVisit { get; }

    /// <summary>Milésimos que uma conversa dá a cada necessidade: com qualquer um, mais o que dá ser um dos seus (<paramref name="own"/>) e o que dá
    /// ter vindo à casa dela (<paramref name="visit"/>).</summary>
    public ReadOnlySpan<int> CompanyGain(bool own, bool visit) => _company.AsSpan(((own ? 1 : 0) + (visit ? 2 : 0)) * Count, Count);

    public NeedTables(NeedCatalog catalog)
    {
        Inner = catalog.Needs.Where(n => !NeedCatalog.IsBody(n.Id)).ToArray();
        int n = Inner.Length;
        _rate = new int[ActionCount * Stands * n];
        _company = new int[4 * n];
        Low = new int[n];
        PerMissing = new double[n];
        Pull = new double[n * ActionCount];
        PlaceWeight = new double[n * PlaceCount];
        HasVenues = catalog.VenueLocationTypeIds.Count > 0;
        for (int i = 0; i < n; i++)
        {
            var need = Inner[i];
            Low[i] = Milli(need.Low);
            PerMissing[i] = need.Low > 0 ? need.Weight / Low[i] : 0;
            for (int a = 0; a < ActionCount; a++)
                for (int p = 0; p < Stands; p++)
                    _rate[Row(a, p) + i] = Milli(-need.DecayPerHour);
            foreach (var source in need.SatisfiedBy)
            {
                if (source.Company is { } with)
                {
                    HasCompany = true;
                    HasVisit |= with == NeedCompany.Visit;
                    for (int c = 0; c < 4; c++)
                        if (with == NeedCompany.Anyone || with == NeedCompany.Own && (c & 1) != 0 || with == NeedCompany.Visit && (c & 2) != 0)
                            _company[c * n + i] += Milli(source.Amount);
                    continue;
                }
                if (source.State is not null || source.Object is not null) continue;
                for (int a = 0; a < ActionCount; a++)
                {
                    if (source.Action is { } action && (int)action != a) continue;
                    if (source.Place is not null) _placeMatters[a] = true;
                    for (int p = 0; p < Stands; p++)
                        if (Matches(source.Place, (NeedPlace)p)) _rate[Row(a, p) + i] += Milli(source.PerHour);
                }
            }
            if (need.Actions is { Count: > 0 } pulls)
            {
                PullsMask |= 1 << i;
                foreach (var (action, points) in pulls) Pull[i * ActionCount + (int)action] = points;
            }
            if (need.Places is { Count: > 0 } places)
            {
                PlacesMask |= 1 << i;
                foreach (var (place, weight) in places) PlaceWeight[i * PlaceCount + (int)place] = weight;
            }
            if (need.HoardGain > 0) HoardMask |= 1 << i;
            if (need.Variety > 0) VarietyMask |= 1 << i;
            if (need.AvoidsHarmers > 0) AvoidMask |= 1 << i;
            if (need.OwnAppeal > 0) OwnMask |= 1 << i;
            if (need.SkipsWork > 0) SkipMask |= 1 << i;
        }
    }

    /// <summary>A ação tem fonte que depende do lugar (sem isso o acerto nem pergunta onde a pessoa está).</summary>
    public bool PlaceMatters(ActionType action) => _placeMatters[(int)action];

    /// <summary>Milésimos por hora de cada necessidade enquanto a pessoa faz <paramref name="action"/> em <paramref name="place"/>.</summary>
    public ReadOnlySpan<int> Rates(ActionType action, NeedPlace place) => _rate.AsSpan(Row((int)action, (int)place), Count);

    private int Row(int action, int place) => (action * Stands + place) * Inner.Length;

    private static bool Matches(NeedPlace? declared, NeedPlace at) =>
        declared is not { } place || place == at || place == NeedPlace.Home && at == NeedPlace.FamilyHome;

    public double PlaceWeightOf(int need, NeedPlace place) => PlaceWeight[need * PlaceCount + (int)place];

    public static int Milli(double value) => (int)Math.Round(value * 1000, MidpointRounding.AwayFromZero);
}
