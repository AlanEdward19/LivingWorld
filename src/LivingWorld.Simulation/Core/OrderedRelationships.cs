using System.Collections;
using System.Diagnostics.CodeAnalysis;
using LivingWorld.Domain.Population.Family;

namespace LivingWorld.Simulation.Core;

/// <summary>Visão das relações na ordem em que foram criadas, estável a remoções (AD-128). O <c>Dictionary</c> reaproveita
/// a vaga de quem saiu, então depois de uma remoção a ordem de enumeração dependia do histórico em memória: o mundo
/// reaberto do snapshot enumerava (e fazia o hash) diferente do que seguiu rodando. Aqui quem sai deixa um buraco e quem
/// entra vai para o fim; sem remoção nenhuma a ordem é a mesma do dicionário, então os hashes antigos não mudam. As buscas
/// continuam no dicionário.</summary>
internal sealed class OrderedRelationships : IReadOnlyDictionary<RelationshipKey, Relationship>
{
    /// <summary>Em blocos: crescer não copia as relações já guardadas nem dobra a memória (#144, a vila que se conhece mais).</summary>
    private const int BlockBits = 8, BlockSize = 1 << BlockBits;

    private readonly List<(RelationshipKey Key, Relationship? Value)[]> _blocks = [];
    private int _length;
    private int _holes;

    internal Dictionary<RelationshipKey, Relationship> Map { get; set; } = [];

    private ref (RelationshipKey Key, Relationship? Value) At(int slot) => ref _blocks[slot >> BlockBits][slot & (BlockSize - 1)];

    public void Append(RelationshipKey key, Relationship value)
    {
        if (_length >> BlockBits == _blocks.Count) _blocks.Add(new (RelationshipKey, Relationship?)[BlockSize]);
        value.OrderSlot = _length;
        At(_length++) = (key, value);
    }

    public void Remove(Relationship value)
    {
        At(value.OrderSlot) = default;
        _holes++;
        if (_holes < 64 || _holes * 2 < _length) return;

        // Compacta sem mudar a ordem relativa.
        int write = 0;
        for (int read = 0; read < _length; read++)
        {
            if (At(read) is not { Value: { } kept } entry) continue;
            kept.OrderSlot = write;
            At(write++) = entry;
        }

        for (int slot = write; slot < _length; slot++) At(slot) = default;
        _length = write;
        int blocks = (write + BlockSize - 1) >> BlockBits;
        _blocks.RemoveRange(blocks, _blocks.Count - blocks);
        _holes = 0;
    }

    public int Count => Map.Count;
    public Relationship this[RelationshipKey key] => Map[key];
    public bool ContainsKey(RelationshipKey key) => Map.ContainsKey(key);
    public bool TryGetValue(RelationshipKey key, [MaybeNullWhen(false)] out Relationship value) => Map.TryGetValue(key, out value);

    public IEnumerable<RelationshipKey> Keys
    {
        get
        {
            for (int slot = 0; slot < _length; slot++)
                if (At(slot) is { Value: not null } entry) yield return entry.Key;
        }
    }

    public IEnumerable<Relationship> Values
    {
        get
        {
            for (int slot = 0; slot < _length; slot++)
                if (At(slot).Value is { } value) yield return value;
        }
    }

    public IEnumerator<KeyValuePair<RelationshipKey, Relationship>> GetEnumerator()
    {
        for (int slot = 0; slot < _length; slot++)
            if (At(slot) is { Value: { } value } entry) yield return new KeyValuePair<RelationshipKey, Relationship>(entry.Key, value);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
