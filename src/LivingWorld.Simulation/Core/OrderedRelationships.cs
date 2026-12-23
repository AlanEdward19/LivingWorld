using System.Collections;
using System.Diagnostics.CodeAnalysis;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Population.Family;

namespace LivingWorld.Simulation.Core;

/// <summary>Visão das relações na ordem em que foram criadas, estável a remoções (AD-128). O <c>Dictionary</c> reaproveita
/// a vaga de quem saiu, então depois de uma remoção a ordem de enumeração dependia do histórico em memória: o mundo
/// reaberto do snapshot enumerava (e fazia o hash) diferente do que seguiu rodando. Aqui quem sai deixa um buraco e quem
/// entra vai para o fim; sem remoção nenhuma a ordem é a mesma do dicionário, então os hashes antigos não mudam. A busca por par
/// vai pelas relações de quem gosta, em ordem de quem é gostado: não há um dicionário do mundo inteiro, que dobrava ao crescer (#144).</summary>
internal sealed class OrderedRelationships : IReadOnlyDictionary<RelationshipKey, Relationship>
{
    /// <summary>Em blocos: crescer não copia as relações já guardadas nem dobra a memória (#144, a vila que se conhece mais).</summary>
    private const int BlockBits = 8, BlockSize = 1 << BlockBits;

    private readonly List<(RelationshipKey Key, Relationship? Value)[]> _blocks = [];
    private int _length;
    private int _holes;

    /// <summary>As relações de uma pessoa: <c>Targets[i]</c> é quem, <c>Values[i]</c> a relação, por Id crescente. Fica mesmo vazio: a versão nunca volta atrás.</summary>
    private sealed class Owner
    {
        /// <summary>Quantos conhecidos cabem antes de a lista crescer: quase todos passam disto no primeiro mês (#144).</summary>
        private const int FirstAcquaintances = 16;

        public readonly List<NpcId> Targets = new(FirstAcquaintances);
        public readonly List<Relationship> Values = new(FirstAcquaintances);
        public readonly RelationshipAxesStamp Stamp = new();

        /// <summary>A posição de <paramref name="to"/>, ou o complemento de onde entraria.</summary>
        public int IndexOf(NpcId to)
        {
            int lo = 0, hi = Targets.Count;
            while (lo < hi)
            {
                int mid = (lo + hi) >>> 1;
                if (Targets[mid].Value < to.Value) lo = mid + 1; else hi = mid;
            }
            return lo < Targets.Count && Targets[lo] == to ? lo : ~lo;
        }
    }

    private readonly Dictionary<NpcId, Owner> _owners = [];

    /// <summary>Quem já teve alguma relação, em ordem qualquer.</summary>
    public IReadOnlyCollection<NpcId> Owners => _owners.Keys;

    public IReadOnlyList<NpcId> TargetsOf(NpcId from) => _owners.TryGetValue(from, out var owner) ? owner.Targets : [];

    public List<Relationship>? ValuesOf(NpcId from) => _owners.TryGetValue(from, out var owner) && owner.Values.Count > 0 ? owner.Values : null;

    public long VersionOf(NpcId from) => _owners.TryGetValue(from, out var owner) ? owner.Stamp.Version : 0;

    private ref (RelationshipKey Key, Relationship? Value) At(int slot) => ref _blocks[slot >> BlockBits][slot & (BlockSize - 1)];

    /// <summary>Acrescenta o par, se ainda não existe, e liga a relação ao carimbo do dono.</summary>
    public bool TryAdd(RelationshipKey key, Relationship value)
    {
        if (!_owners.TryGetValue(key.From, out var owner)) _owners[key.From] = owner = new Owner();
        int index = owner.IndexOf(key.To);
        if (index >= 0) return false;
        owner.Targets.Insert(~index, key.To);
        owner.Values.Insert(~index, value);
        value.OwnerStamp = owner.Stamp;
        owner.Stamp.Touch();
        if (_length >> BlockBits == _blocks.Count) _blocks.Add(new (RelationshipKey, Relationship?)[BlockSize]);
        value.OrderSlot = _length;
        At(_length++) = (key, value);
        return true;
    }

    public bool Remove(RelationshipKey key)
    {
        if (!_owners.TryGetValue(key.From, out var owner) || owner.IndexOf(key.To) is not (>= 0 and var index)) return false;
        At(owner.Values[index].OrderSlot) = default;
        owner.Targets.RemoveAt(index);
        owner.Values.RemoveAt(index);
        owner.Stamp.Touch();
        if (owner.Targets.Count == 0)
        {
            owner.Targets.TrimExcess();
            owner.Values.TrimExcess();
        }
        _holes++;
        if (_holes >= 64 && _holes * 2 >= _length) Compact();
        return true;
    }

    private void Compact()
    {
        // Sem mudar a ordem relativa.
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

    public int Count => _length - _holes;
    public Relationship this[RelationshipKey key] => TryGetValue(key, out var value) ? value : throw new KeyNotFoundException($"sem relação {key}");
    public bool ContainsKey(RelationshipKey key) => TryGetValue(key, out _);

    public bool TryGetValue(RelationshipKey key, [MaybeNullWhen(false)] out Relationship value)
    {
        if (_owners.TryGetValue(key.From, out var owner) && owner.IndexOf(key.To) is >= 0 and var index)
        {
            value = owner.Values[index];
            return true;
        }
        value = null;
        return false;
    }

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
