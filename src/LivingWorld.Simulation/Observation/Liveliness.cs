namespace LivingWorld.Simulation.Observation;

/// <summary>O dia de uma pessoa: a ação de cada hora (código da ação + 1; 0 = nenhuma) e o grupo de comparação (ofício × fase da vida).</summary>
public readonly record struct PersonDay(long Id, long Group, byte[] Hours);

/// <summary>Um ano da vida de uma pessoa em estados (ofício, emprego, união…): cada posição é uma dimensão, o valor é a categoria.</summary>
public sealed record LifeYear(long Id, IReadOnlyList<long> States);

/// <summary>Por que uma decisão saiu como saiu (issue #143). Os termos da utilidade (<c>UtilityTerm</c>) caem em um destes.</summary>
public enum DecisionMotive : byte
{
    Routine,
    Urgency,
    Planning,
    Memory,
    Emotion,
    Self,
}

/// <summary>Eventos de vida contados por pessoa-década.</summary>
public enum LifeMark : byte
{
    Marriage,
    Separation,
    CraftChange,
    Move,
    Mourning,
    Venture,
    CrimeSuffered,
}

/// <summary>A conta do índice de vivacidade (issue #143), sem mundo dentro: recebe dias, laços, motivos, eventos e anos de vida e devolve
/// uma métrica por nome (<c>docs/domain/npc-liveliness.md</c>). Quem colhe do mundo é <see cref="LivelinessObserver"/>; os testes a
/// alimentam com mundos sintéticos (todo mundo ocioso; tudo ao acaso) para provar que cada métrica reprova dos dois lados.
/// Custo linear nas pessoas: os pares são os <see cref="Neighbours"/> seguintes na ordem de id, nunca todos contra todos.</summary>
public sealed class LivelinessTally(int actions, int hoursPerDay)
{
    /// <summary>Distância maior entre dias comparados (N contra N−7): quem amostra precisa de janelas com um dia a mais que isto.</summary>
    public const int WeekLag = 7;

    /// <summary>Com quantas pessoas seguintes do grupo cada pessoa é comparada (o anel evita o custo quadrático).</summary>
    public const int Neighbours = 8;

    private readonly long[] _hoursByAction = new long[actions + 1];
    private readonly Queue<(long Day, Dictionary<long, byte[]> People)> _recent = new();
    private readonly double[] _motives = new double[Enum.GetValues<DecisionMotive>().Length];
    private readonly long[] _marks = new long[Enum.GetValues<LifeMark>().Length];
    private Mean _entropy, _yesterday, _lastWeek, _peers, _syncPeak, _degree, _outside, _isolated, _lives;
    private double _personYears;
    private long _idleUnexplained, _healthyHours;

    private struct Mean
    {
        private double _sum;
        private long _count;
        public void Add(double value) { _sum += value; _count++; }
        public readonly double Value => _count == 0 ? 0 : _sum / _count;
    }

    /// <summary>Um dia inteiro. As pessoas entram em ordem de id (a soma de double não pode depender da ordem).</summary>
    public void AddDay(long day, IReadOnlyList<PersonDay> people)
    {
        while (_recent.Count > 0 && _recent.Peek().Day < day - WeekLag) _recent.Dequeue();
        var yesterday = _recent.FirstOrDefault(d => d.Day == day - 1).People;
        var lastWeek = _recent.FirstOrDefault(d => d.Day == day - WeekLag).People;
        var today = new Dictionary<long, byte[]>(people.Count);
        Span<int> counts = stackalloc int[actions + 1];
        var switches = new int[hoursPerDay];
        foreach (var person in people)
        {
            today[person.Id] = person.Hours;
            counts.Clear();
            for (int h = 0; h < hoursPerDay; h++)
            {
                counts[person.Hours[h]]++;
                _hoursByAction[person.Hours[h]]++;
                if (h > 0 && person.Hours[h] != person.Hours[h - 1]) switches[h]++;
            }

            _entropy.Add(Entropy(counts, hoursPerDay));
            if (yesterday is not null && yesterday.TryGetValue(person.Id, out var before))
            {
                _yesterday.Add(Distance(person.Hours, before));
                if (person.Hours[0] != before[^1]) switches[0]++;
            }

            if (lastWeek is not null && lastWeek.TryGetValue(person.Id, out var week)) _lastWeek.Add(Distance(person.Hours, week));
        }

        foreach (var group in people.GroupBy(p => p.Group).OrderBy(g => g.Key))
            Ring(group.ToList(), (a, b) => Distance(a.Hours, b.Hours), ref _peers);
        if (people.Count > 0) _syncPeak.Add((double)switches.Max() / people.Count);
        _recent.Enqueue((day, today));
    }

    /// <summary>Uma hora de adulto são, sem luto: ociosa ou não. Doença e luto explicam ficar parado; o resto é ócio sem motivo.</summary>
    public void AddHealthyHour(bool idle)
    {
        _healthyHours++;
        if (idle) _idleUnexplained++;
    }

    /// <summary>Os laços fortes de um adulto: quantos ao todo e quantos com quem não é de casa, da família nem do trabalho.</summary>
    public void AddNetwork(int bonds, int outside)
    {
        _degree.Add(bonds);
        _outside.Add(outside);
        _isolated.Add(bonds == 0 ? 1 : 0);
    }

    /// <summary>Peso de um motivo numa decisão; os pesos de uma decisão somam 1.</summary>
    public void AddMotive(DecisionMotive motive, double weight) => _motives[(int)motive] += weight;

    public void AddMark(LifeMark mark) => _marks[(int)mark]++;

    public void AddPersonYears(double years) => _personYears += years;

    /// <summary>Um bloco de anos das mesmas pessoas (<paramref name="lives"/>: uma lista de anos por pessoa, em ordem de id). A distância entre
    /// duas vidas é a fração de anos × dimensões em que o estado difere: a comparação de pares de <see cref="TrajectoryDiversity"/>,
    /// para categorias em vez de números (ofício 3 não é "maior" que o ofício 1, e o acaso total é o teto da medida).</summary>
    public void AddLives(IReadOnlyList<IReadOnlyList<LifeYear>> lives) => Ring(lives, LifeDistance, ref _lives);

    public SortedDictionary<string, double> Compute()
    {
        var result = new SortedDictionary<string, double>(StringComparer.Ordinal);
        long hours = _hoursByAction.Sum();
        for (int i = 0; i <= actions; i++)
            result["time_" + ActionName(i)] = hours == 0 ? 0 : (double)_hoursByAction[i] / hours;
        result["time_evenness"] = Entropy(_hoursByAction);
        result["idle_unexplained"] = _healthyHours == 0 ? 0 : (double)_idleUnexplained / _healthyHours;
        result["day_entropy"] = _entropy.Value;
        result["day_distance_1"] = _yesterday.Value;
        result["day_distance_7"] = _lastWeek.Value;
        result["peer_distance"] = _peers.Value;
        result["sync_peak"] = _syncPeak.Value;
        result["bonds"] = _degree.Value;
        result["bonds_outside"] = _outside.Value;
        result["isolated"] = _isolated.Value;
        double motives = _motives.Sum();
        foreach (var motive in Enum.GetValues<DecisionMotive>())
            result["motive_" + motive.ToString().ToLowerInvariant()] = motives <= 0 ? 0 : _motives[(int)motive] / motives;
        result["motive_evenness"] = Entropy(_motives);
        foreach (var mark in Enum.GetValues<LifeMark>())
            result["life_" + SnakeCase(mark.ToString())] = PerDecade(_marks[(int)mark]);
        result["life_events"] = PerDecade(_marks.Sum());
        result["life_diversity"] = _lives.Value;
        return result;
    }

    private double PerDecade(long count) => _personYears <= 0 ? 0 : count / (_personYears / 10);

    private static string ActionName(int code) =>
        code == 0 ? "none" : SnakeCase(((Domain.Behavior.ActionType)(code - 1)).ToString());

    private static string SnakeCase(string name) =>
        string.Concat(name.Select((c, i) => char.IsUpper(c) && i > 0 ? "_" + char.ToLowerInvariant(c) : char.ToLowerInvariant(c).ToString()));

    private static void Ring<T>(IReadOnlyList<T> people, Func<T, T, double> distance, ref Mean mean)
    {
        for (int i = 0; i < people.Count; i++)
            for (int step = 1; step <= Math.Min(Neighbours, people.Count - 1 - i); step++)
                mean.Add(distance(people[i], people[i + step]));
    }

    private static double Distance(byte[] a, byte[] b)
    {
        int differ = 0;
        for (int h = 0; h < a.Length; h++) if (a[h] != b[h]) differ++;
        return (double)differ / a.Length;
    }

    private static double LifeDistance(IReadOnlyList<LifeYear> a, IReadOnlyList<LifeYear> b)
    {
        int years = Math.Min(a.Count, b.Count), differ = 0, total = 0;
        for (int y = 0; y < years; y++)
            for (int d = 0; d < a[y].States.Count; d++)
            {
                total++;
                if (a[y].States[d] != b[y].States[d]) differ++;
            }

        return total == 0 ? 0 : (double)differ / total;
    }

    /// <summary>Logaritmo na base 2 com os mesmos bits em toda máquina: a régua gravada é comparada em Windows e Linux.</summary>
    private static double Log2(double x) => Domain.Shared.DeterministicMath.Log(x) / 0.6931471805599453;

    /// <summary>Entropia de Shannon em bits: 0 = uma coisa só, log2(n) = n coisas em partes iguais.</summary>
    private static double Entropy(ReadOnlySpan<int> counts, int total)
    {
        double sum = 0;
        foreach (int c in counts)
            if (c > 0) sum -= (double)c / total * Log2((double)c / total);
        return sum;
    }

    private static double Entropy(long[] counts) => Entropy(counts.Select(c => (double)c).ToArray());

    private static double Entropy(double[] weights)
    {
        double total = weights.Sum(), sum = 0;
        if (total <= 0) return 0;
        foreach (double w in weights)
            if (w > 0) sum -= w / total * Log2(w / total);
        return sum;
    }
}
