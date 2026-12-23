using System.Collections;
using System.Diagnostics.CodeAnalysis;

namespace LivingWorld.Domain.Population.Skills;

/// <summary>#525 (custo): os valores das habilidades em vetores curtos, na ordem em que cada uma entrou (a do dicionário que
/// substitui, e a do gravado). Uma pessoa tem poucas: a busca é linear. O aprendizado diário copia só os valores; os ids são os
/// mesmos de uma cópia para outra até entrar habilidade nova. Imutável por fora: só <see cref="SkillSet"/> monta uma cópia.</summary>
internal sealed class SkillValues : IReadOnlyDictionary<int, double>
{
    private int[] _ids;
    private double[] _values;

    private SkillValues(int[] ids, double[] values) => (_ids, _values) = (ids, values);

    /// <summary>Uma cópia para o ganho da vez (<see cref="Set"/>); o original não muda.</summary>
    internal static SkillValues CopyOf(IReadOnlyDictionary<int, double> from)
    {
        if (from is SkillValues known) return new SkillValues(known._ids, known._values.AsSpan().ToArray());
        var ids = new int[from.Count];
        var values = new double[from.Count];
        int i = 0;
        foreach (var (id, value) in from) (ids[i], values[i++]) = (id, value);
        return new SkillValues(ids, values);
    }

    /// <summary>Só na cópia que ainda não saiu de <see cref="SkillSet"/>.</summary>
    internal void Set(int id, double value)
    {
        int at = Array.IndexOf(_ids, id);
        if (at >= 0) { _values[at] = value; return; }
        _ids = [.. _ids, id]; // vetor novo: o antigo pode ser de outra cópia
        _values = [.. _values, value];
    }

    public int Count => _ids.Length;
    public IEnumerable<int> Keys => _ids;
    public IEnumerable<double> Values => _values;
    public double this[int key] => TryGetValue(key, out double value) ? value : throw new KeyNotFoundException();
    public bool ContainsKey(int key) => Array.IndexOf(_ids, key) >= 0;

    public bool TryGetValue(int key, [MaybeNullWhen(false)] out double value)
    {
        int at = Array.IndexOf(_ids, key);
        value = at >= 0 ? _values[at] : 0;
        return at >= 0;
    }

    public IEnumerator<KeyValuePair<int, double>> GetEnumerator()
    {
        for (int i = 0; i < _ids.Length; i++) yield return new KeyValuePair<int, double>(_ids[i], _values[i]);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
