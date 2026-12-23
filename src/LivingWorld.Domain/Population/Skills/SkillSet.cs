using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace LivingWorld.Domain.Population.Skills;

/// <summary>Habilidades de um <c>Npc</c> — catálogo aberto por id
/// (mesmo padrão de <see cref="PopulationCatalog.ProfessionWeights"/>). Cada uma um <c>double</c>
/// em <c>[0, cap]</c>, habilidade nunca gerada vale 0 (nunca lança exceção, nunca precisa de lista
/// prévia de ids). Imutável: todo ganho passa por <see cref="WithGain"/>, que devolve uma nova
/// instância.</summary>
public class SkillSet
{
    /// <summary>Público — permite ao <c>System.Text.Json</c> reidratar via construtor único
    /// (mesmo padrão de round-trip usado por <see cref="Npc"/>/<see cref="Personality"/>): o
    /// binding por construtor parametrizado do System.Text.Json exige uma propriedade pública
    /// com o mesmo nome do parâmetro.</summary>
    public IReadOnlyDictionary<int, double> Values { get; }

    public SkillSet(IReadOnlyDictionary<int, double> values) => Values = values;

    /// <summary>Só para <see cref="Table"/>, que é as próprias habilidades.</summary>
    private SkillSet() => Values = (IReadOnlyDictionary<int, double>)this;

    /// <summary>Nenhuma habilidade ainda ganhada — <see cref="Get"/> devolve 0 pra qualquer id.
    /// Substitui o antigo <c>SkillSet.Initial(0)</c>: sem catálogo fechado, não há
    /// lista de ids pra pré-popular.</summary>
    public static readonly SkillSet Empty = new(new Dictionary<int, double>());

    public double Get(SkillType type) => Values is Table table ? table.Of(type.Id) : Values.GetValueOrDefault(type.Id, 0.0);

    /// <summary>Aplica <paramref name="delta"/> à habilidade <paramref name="type"/>, clampado em
    /// <c>[0, cap]</c> — ganho no teto é absorvido sem exceção e sem efeito colateral em outra
    /// habilidade. Devolve uma nova instância; as demais habilidades são
    /// preservadas.</summary>
    public SkillSet WithGain(SkillType type, double delta, double cap)
    {
        var copy = Table.CopyOf(Values);
        copy.Gain(type.Id, delta, cap);
        return copy;
    }

    /// <summary>Vários ganhos de uma vez, uma única cópia (cada um clampado em <c>[0, cap]</c>, aplicados na ordem dada).
    /// Mesmo resultado de encadear <see cref="WithGain"/>; existe para o aprendizado diário não alocar um dicionário por
    /// fonte.</summary>
    public SkillSet WithGains(IReadOnlyList<(SkillType Type, double Delta)> deltas, double cap)
    {
        var copy = Table.CopyOf(Values);
        for (int i = 0; i < deltas.Count; i++) // #413: por índice; o foreach pela interface encaixotava o enumerador da lista a cada aprendiz
        {
            var (type, delta) = deltas[i];
            copy.Gain(type.Id, delta, cap);
        }

        return copy;
    }

    /// <summary>#153: as habilidades em dois vetores, na ordem em que apareceram (a mesma do dicionário e do JSON gravado). O ganho de todo
    /// dia é numa habilidade que a pessoa já tem: copia só os valores e reaproveita os ids. O dicionário novo por ganho era um terço
    /// dos bytes alocados por tick. Uma pessoa tem poucas habilidades: a busca linear ganha da tabela de dispersão. #150: a tabela é o próprio
    /// <see cref="SkillSet"/>, e o ganho cria um objeto a menos.</summary>
    private sealed class Table : SkillSet, IReadOnlyDictionary<int, double>
    {
        private int[] _ids;
        private double[] _values;

        private Table(int[] ids, double[] values) => (_ids, _values) = (ids, values);

        public static Table CopyOf(IReadOnlyDictionary<int, double> source)
        {
            if (source is Table table) return new Table(table._ids, table._values.AsSpan().ToArray());
            var ids = new int[source.Count];
            var values = new double[source.Count];
            int i = 0;
            foreach (var (id, value) in source) (ids[i], values[i++]) = (id, value);
            return new Table(ids, values);
        }

        /// <summary>Só na cópia ainda não entregue a ninguém.</summary>
        public void Gain(int id, double delta, double cap)
        {
            int at = Array.IndexOf(_ids, id);
            if (at >= 0)
            {
                _values[at] = Math.Clamp(_values[at] + delta, 0.0, cap);
                return;
            }

            _ids = [.. _ids, id];
            _values = [.. _values, Math.Clamp(0.0 + delta, 0.0, cap)];
        }

        public double Of(int id) => Array.IndexOf(_ids, id) is >= 0 and var at ? _values[at] : 0.0;

        public int Count => _ids.Length;
        public IEnumerable<int> Keys => _ids.AsEnumerable();
        IEnumerable<double> IReadOnlyDictionary<int, double>.Values => _values.AsEnumerable();
        public double this[int key] => TryGetValue(key, out double value) ? value : throw new KeyNotFoundException($"habilidade {key}");
        public bool ContainsKey(int key) => Array.IndexOf(_ids, key) >= 0;

        public bool TryGetValue(int key, [MaybeNullWhen(false)] out double value)
        {
            int at = Array.IndexOf(_ids, key);
            value = at >= 0 ? _values[at] : 0.0;
            return at >= 0;
        }

        public IEnumerator<KeyValuePair<int, double>> GetEnumerator()
        {
            for (int i = 0; i < _ids.Length; i++) yield return new KeyValuePair<int, double>(_ids[i], _values[i]);
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
