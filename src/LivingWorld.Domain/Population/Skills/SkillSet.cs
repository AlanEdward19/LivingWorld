using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace LivingWorld.Domain.Population.Skills;

/// <summary>Habilidades de um <c>Npc</c> — catálogo aberto por id
/// (mesmo padrão de <see cref="PopulationCatalog.ProfessionWeights"/>). Cada uma um <c>double</c>
/// em <c>[0, cap]</c>, habilidade nunca gerada vale 0 (nunca lança exceção, nunca precisa de lista
/// prévia de ids). Imutável: todo ganho passa por <see cref="WithGain"/>, que devolve uma nova
/// instância.</summary>
public sealed class SkillSet
{
    // #147 (custo): depois do primeiro ganho os níveis ficam aqui mesmo; a vista de dicionário só nasce se alguém a lê (gravação, hash), não a cada ganho
    private int[]? _ids;
    // Até duas habilidades cabem na própria cópia. Só o excedente precisa de outro objeto.
    private const int Capacity = 2;
    [System.Runtime.CompilerServices.InlineArray(Capacity)]
    private struct Levels
    {
        private double _first;
    }

    private Levels _levels;
    // #1554: dois níveis e nenhum objeto auxiliar no caso comum. Antes de expor Values,
    // só o excedente ocupa este campo. Depois, a vista mantém o mesmo vetor vivo.
    private object? _storage;
    private double[]? Overflow => _storage switch
    {
        double[] levels => levels,
        Table view => view.Tail,
        _ => null,
    };

    private ref double Level(int at)
    {
        if (at < Capacity) return ref _levels[at];
        return ref Overflow![at - Capacity];
    }

    /// <summary>Público — permite ao <c>System.Text.Json</c> reidratar via construtor único
    /// (mesmo padrão de round-trip usado por <see cref="Npc"/>/<see cref="Personality"/>): o
    /// binding por construtor parametrizado do System.Text.Json exige uma propriedade pública
    /// com o mesmo nome do parâmetro.</summary>
    public IReadOnlyDictionary<int, double> Values
    {
        get
        {
            if (_storage is IReadOnlyDictionary<int, double> view) return view;
            var table = new Table(_ids!, this, Overflow);
            _storage = table;
            return table;
        }
    }

    public SkillSet(IReadOnlyDictionary<int, double> values) => _storage = values;

    private SkillSet(int[] ids) => _ids = ids;

    /// <summary>Nenhuma habilidade ainda ganhada — <see cref="Get"/> devolve 0 pra qualquer id.
    /// Substitui o antigo <c>SkillSet.Initial(0)</c>: sem catálogo fechado, não há
    /// lista de ids pra pré-popular.</summary>
    public static readonly SkillSet Empty = new(new Dictionary<int, double>());

    public double Get(SkillType type)
    {
        if (_ids is not { } ids) return Values.GetValueOrDefault(type.Id, 0.0);
        int at = Array.IndexOf(ids, type.Id);
        return at >= 0 ? Level(at) : 0.0;
    }

    /// <summary>O maior nível entre as habilidades (0 sem nenhuma), sem montar a vista nem o enumerador dela.</summary>
    public double Best()
    {
        double best = 0;
        if (_ids is { } ids) for (int i = 0; i < ids.Length; i++) best = Math.Max(best, Level(i));
        else if (_storage is Dictionary<int, double> known) foreach (var pair in known) best = Math.Max(best, pair.Value);
        else foreach (var pair in Values) best = Math.Max(best, pair.Value);
        return best;
    }

    /// <summary>Aplica <paramref name="delta"/> à habilidade <paramref name="type"/>, clampado em
    /// <c>[0, cap]</c> — ganho no teto é absorvido sem exceção e sem efeito colateral em outra
    /// habilidade. Devolve uma nova instância; as demais habilidades são
    /// preservadas.</summary>
    public SkillSet WithGain(SkillType type, double delta, double cap)
    {
        var copy = Copy();
        copy.Gain(type.Id, delta, cap);
        return copy;
    }

    /// <summary>Vários ganhos de uma vez, uma única cópia (cada um clampado em <c>[0, cap]</c>, aplicados na ordem dada).
    /// Mesmo resultado de encadear <see cref="WithGain"/>; existe para o aprendizado diário não alocar um dicionário por
    /// fonte.</summary>
    public SkillSet WithGains(IReadOnlyList<(SkillType Type, double Delta)> deltas, double cap)
    {
        var copy = Copy();
        for (int i = 0; i < deltas.Count; i++) // #413: por índice; o foreach pela interface encaixotava o enumerador da lista a cada aprendiz
        {
            var (type, delta) = deltas[i];
            copy.Gain(type.Id, delta, cap);
        }

        return copy;
    }

    /// <summary>#153: as habilidades por índice, na ordem em que apareceram (a mesma do dicionário e do JSON gravado). O ganho de todo
    /// dia é numa habilidade que a pessoa já tem: copia só os valores e reaproveita os ids. O dicionário novo por ganho era um terço
    /// dos bytes alocados por tick. Uma pessoa tem poucas habilidades: a busca linear ganha da tabela de dispersão.</summary>
    private SkillSet Copy()
    {
        if (_ids is not null)
            return new SkillSet(_ids) { _levels = _levels, _storage = Overflow?.Clone() };
        var source = Values;
        var ids = new int[source.Count];
        var copy = new SkillSet(ids);
        if (ids.Length > Capacity) copy._storage = new double[ids.Length - Capacity];
        int i = 0;
        foreach (var (id, value) in source)
        {
            ids[i] = id;
            copy.Level(i++) = value;
        }

        return copy;
    }

    /// <summary>Só na cópia ainda não entregue a ninguém.</summary>
    private void Gain(int id, double delta, double cap)
    {
        int at = Array.IndexOf(_ids!, id);
        if (at >= 0)
        {
            ref double level = ref Level(at);
            level = Math.Clamp(level + delta, 0.0, cap);
            return;
        }

        _ids = [.. _ids!, id];
        if (_ids.Length > Capacity)
        {
            var tail = Overflow;
            Array.Resize(ref tail, _ids.Length - Capacity);
            _storage = tail;
        }
        Level(_ids.Length - 1) = Math.Clamp(0.0 + delta, 0.0, cap);
    }

    /// <summary>A vista de dicionário dos dois vetores, só leitura.</summary>
    private sealed class Table(int[] _ids, SkillSet owner, double[]? tail) : IReadOnlyDictionary<int, double>
    {
        internal readonly double[]? Tail = tail;
        public int Count => _ids.Length;
        public IEnumerable<int> Keys => _ids.AsEnumerable();
        public IEnumerable<double> Values => this.Select(pair => pair.Value);
        public double this[int key] => TryGetValue(key, out double value) ? value : throw new KeyNotFoundException($"habilidade {key}");
        public bool ContainsKey(int key) => Array.IndexOf(_ids, key) >= 0;

        public bool TryGetValue(int key, [MaybeNullWhen(false)] out double value)
        {
            int at = Array.IndexOf(_ids, key);
            value = at >= 0 ? owner.Level(at) : 0.0;
            return at >= 0;
        }

        public IEnumerator<KeyValuePair<int, double>> GetEnumerator()
        {
            for (int i = 0; i < _ids.Length; i++) yield return new KeyValuePair<int, double>(_ids[i], owner.Level(i));
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
