using System.Collections;
using System.Diagnostics.CodeAnalysis;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;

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

    /// <summary>As relações de uma pessoa: <c>Targets[i]</c> é quem, <c>Values[i]</c> a relação, por Id crescente, e o carimbo de versão, que
    /// invalida só os caches dela. Sem relação, as listas ficam vazias e o carimbo segue contando. Um dicionário por dono, não três: com
    /// 10 mil pessoas cada consulta é uma espera de memória (#525).</summary>
    private sealed class Owner(long versionFloor)
    {
        /// <summary>Quantos conhecidos cabem antes de a lista crescer: quase todos passam disto no primeiro mês (#144).</summary>
        private const int FirstAcquaintances = 16;

        public readonly List<NpcId> Targets = new(FirstAcquaintances);
        public readonly List<Relationship> Values = new(FirstAcquaintances);
        public readonly RelationshipAxesStamp Stamp = new(versionFloor);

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

    /// <summary>#525: a maior versão de um dono que já saiu do índice. O carimbo novo parte dela: quem volta do agregado com o mesmo id nunca
    /// repete uma versão que uma resposta guardada conhece. Só sobe.</summary>
    private long _versionFloor;

    /// <summary>Quantas pessoas têm lugar no índice.</summary>
    public int OwnerCount => _owners.Count;

    public Relationship? Find(NpcId from, NpcId to) =>
        _owners.TryGetValue(from, out var owner) && owner.IndexOf(to) is >= 0 and var index ? owner.Values[index] : null;

    /// <summary>De quem <paramref name="from"/> gosta ou desgosta, por id crescente; só para ler. #167 (custo): a lista mesma, e não a interface dela: a conversa olha todos os
    /// conhecidos e pagava uma chamada indireta por item.</summary>
    public List<NpcId> TargetsOf(NpcId from) => _owners.TryGetValue(from, out var owner) ? owner.Targets : NoTargets;

    private static readonly List<NpcId> NoTargets = [];

    public List<Relationship>? ValuesOf(NpcId from) => _owners.TryGetValue(from, out var owner) && owner.Values.Count > 0 ? owner.Values : null;

    public long VersionOf(NpcId from) => _owners.TryGetValue(from, out var owner) ? owner.Stamp.Version : 0;

    /// <summary>#147: a relação de maior afeto (acima de zero, empate pelo menor id), varrida só quando a guardada deixou de valer.</summary>
    public Relationship? DearestOf(NpcId from)
    {
        if (!_owners.TryGetValue(from, out var owner)) return null;
        if (owner.Stamp.DearestKnown) return owner.Stamp.Dearest;
        Relationship? best = null;
        foreach (var value in owner.Values)
            if (value.Affection > (best?.Affection ?? 0)) best = value; // em ordem de id: no empate fica o primeiro
        owner.Stamp.SetDearest(best);
        return best;
    }

    /// <summary>#147: a linha de <paramref name="id"/> saiu do mundo e pode voltar com o mesmo id: ninguém segue apontando para o objeto antigo.</summary>
    public void ForgetPerson(NpcId id)
    {
        foreach (var owner in _owners.Values)
            if (owner.IndexOf(id) is >= 0 and var index) owner.Values[index].Other = null;
    }

    private ref (RelationshipKey Key, Relationship? Value) At(int slot) => ref _blocks[slot >> BlockBits][slot & (BlockSize - 1)];

    /// <summary>Acrescenta o par, se ainda não existe, e liga a relação ao carimbo do dono.</summary>
    public bool TryAdd(RelationshipKey key, Relationship value)
    {
        if (!_owners.TryGetValue(key.From, out var owner)) _owners[key.From] = owner = new Owner(_versionFloor);
        int index = owner.IndexOf(key.To);
        if (index >= 0) return false;
        owner.Targets.Insert(~index, key.To);
        owner.Values.Insert(~index, value);
        value.OwnerStamp = owner.Stamp;
        value.To = key.To;
        value.Other = null;
        owner.Stamp.Touch();
        owner.Stamp.ListChanged(value);
        if (_length >> BlockBits == _blocks.Count) _blocks.Add(new (RelationshipKey, Relationship?)[BlockSize]);
        value.OrderSlot = _length;
        At(_length++) = (key, value);
        return true;
    }

    public bool Remove(RelationshipKey key) => _owners.TryGetValue(key.From, out var owner) && Remove(owner, key.To);

    /// <summary>Tira tudo de e para <paramref name="id"/> e o lugar dela no índice, que cresce com quem está no mundo, não com quem já viveu (#525).</summary>
    public int RemoveEverythingOf(NpcId id)
    {
        int removed = 0;
        if (_owners.TryGetValue(id, out var mine))
        {
            foreach (var to in mine.Targets.ToArray())
                if (Remove(mine, to)) removed++;
            _versionFloor = Math.Max(_versionFloor, mine.Stamp.Version);
            _owners.Remove(id);
        }

        foreach (var (_, owner) in _owners) // em qualquer ordem: cada remoção só mexe no próprio par, e nenhuma tira dono do índice
            if (Remove(owner, id)) removed++;
        return removed;
    }

    private bool Remove(Owner owner, NpcId to)
    {
        if (owner.IndexOf(to) is not (>= 0 and var index)) return false;
        At(owner.Values[index].OrderSlot) = default;
        owner.Stamp.ListChanged(owner.Values[index]);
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

    public bool TryGetValue(RelationshipKey key, [MaybeNullWhen(false)] out Relationship value) => (value = Find(key.From, key.To)) is not null;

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
