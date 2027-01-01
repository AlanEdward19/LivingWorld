using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.History.Distortion;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.History;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — operações sobre fatos, relatos, livros e memórias. O estado (campos e propriedades) fica em WorldState.cs.
public sealed partial class WorldState
{
    internal void AddTechnology(LivingWorld.Domain.Emergence.Technology technology)
    {
        _technologies.Add(technology);
    }

    internal void ReplaceTechnology(int index, LivingWorld.Domain.Emergence.Technology technology)
    {
        _technologies[index] = technology;
    }

    internal FactId NextFactIdAndAdvance() => new(_nextFactId++);

    internal ReportId NextReportIdAndAdvance() => new(_nextReportId++);

    internal BookId NextBookIdAndAdvance() => new(_nextBookId++);

    internal void RegisterReport(ReportState report)
    {
        _reports.Add(report);
        HistoryIndex.OnReportAdded(report, this);
    }

    internal ReportState? FindReport(ReportId id)
    {
        foreach (var report in _reports)
        {
            if (report.Id == id)
                return report;
        }
        return null;
    }

    internal void AddBook(Book book) => _books.Add(book);

    internal Book? FindBook(BookId id)
    {
        foreach (var book in _books)
        {
            if (book.Id == id)
                return book;
        }
        return null;
    }

    internal void ReplaceBook(Book updated)
    {
        for (int i = 0; i < _books.Count; i++)
        {
            if (_books[i].Id == updated.Id)
            {
                _books[i] = updated;
                return;
            }
        }
    }

    /// <summary>Devolve o arquivo frio lido do disco. A história de um mundo antigo é relida quando ele pode dizer de quem era uma morte (#856).</summary>
    public void RestoreColdArchive(IReadOnlyDictionary<long, Population.Archive.ColdTierArchive.NpcSummary> entries)
    {
        ColdArchive.RestoreNpcSummaries(entries);
        if (entries.Count > 0 && HistoryIndex.HasDoubt) HistoryIndex = HistoryIndex.RebuildFrom(this);
    }

    internal void AddFact(Fact fact)
    {
        _facts.Add(fact);
        HistoryIndex.OnFactAdded(fact, this);
    }

    internal Fact? FindFact(FactId id)
    {
        int low = 0, high = _facts.Count - 1; // o id cresce a cada fato, e a lista guarda a ordem em que eles entraram
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_facts[middle].Id == id) return _facts[middle];
            if (_facts[middle].Id.Value < id.Value) low = middle + 1; else high = middle - 1;
        }
        foreach (var fact in _facts) // lista montada fora de ordem
        {
            if (fact.Id == id)
                return fact;
        }
        return null;
    }

    /// <summary>Único ponto de criação de <see cref="NpcMemory"/>
    /// — a classificação canônico/volátil é decidida aqui, uma vez, contra
    /// <paramref name="canonicalImportanceThreshold"/> (vem de <c>LlmRules</c> do cenário no
    /// chamador, mesmo padrão de <c>ConversationAvailabilityPolicy</c>: a regra nunca mora em
    /// <see cref="WorldState"/>, só o efeito de aplicá-la).</summary>
    internal void AddNpcMemory(
        NpcId ownerId, MemoryCategory category, string content, int importance, long originTick,
        IReadOnlyList<NpcId> participants, CellCoord location, int canonicalImportanceThreshold,
        LivingWorld.Domain.Cognition.KnowledgeKind kind = LivingWorld.Domain.Cognition.KnowledgeKind.None, NpcId? subject = null)
    {
        var memory = new NpcMemory(_nextMemoryId++, ownerId, category, content, importance, originTick, participants, location,
            kind == LivingWorld.Domain.Cognition.KnowledgeKind.None ? null : kind, subject);
        if (importance >= canonicalImportanceThreshold)
            _canonicalMemories.Add(memory);
        else
            _volatileMemories.Add(memory);
        if (memory.Kind is not null) _typedMemories = null; // sem tipo, não está no índice
    }

    /// <summary>#848: uma lembrança canônica renovada no lugar da que já havia, com o mesmo número; as de <paramref name="gone"/> saem.</summary>
    internal void RenewMemory(NpcMemory renewed, IReadOnlySet<long> gone)
    {
        int at = _canonicalMemories.FindIndex(m => m.Id == renewed.Id);
        if (at >= 0) _canonicalMemories[at] = renewed;
        if (gone.Count > 0) _canonicalMemories.RemoveAll(m => gone.Contains(m.Id));
        _typedMemories = null;
    }

    /// <summary>#848: lembranças canônicas que passam do teto saem.</summary>
    internal void ForgetMemories(IReadOnlySet<long> gone)
    {
        _canonicalMemories.RemoveAll(m => gone.Contains(m.Id));
        _typedMemories = null;
    }

    /// <summary>#690: uma lembrança vivida noutro universo entra neste, com número daqui. Devolve o número.</summary>
    internal long ImportMemory(NpcMemory lived, bool lasting)
    {
        (lasting ? _canonicalMemories : _volatileMemories).Add(lived with { Id = _nextMemoryId });
        _typedMemories = null;
        return _nextMemoryId++;
    }

    /// <summary>#145: índice, por dono, das memórias com tipo (as que a decisão lê). Derivado: refeito quando uma memória entra ou se funde.</summary>
    private Dictionary<long, List<NpcMemory>>? _typedMemories;

    internal IReadOnlyList<NpcMemory> TypedMemoriesOf(NpcId owner)
    {
        if (_canonicalMemories.Count == 0 && _volatileMemories.Count == 0) return Array.Empty<NpcMemory>();
        var index = Volatile.Read(ref _typedMemories);
        if (index is null)
        {
            index = [];
            foreach (var list in new[] { _canonicalMemories, _volatileMemories })
                foreach (var memory in list)
                    if (memory.Kind is not null)
                    {
                        if (!index.TryGetValue(memory.OwnerId.Value, out var owned)) index[memory.OwnerId.Value] = owned = [];
                        owned.Add(memory);
                    }
            Volatile.Write(ref _typedMemories, index);
        }
        return index.TryGetValue(owner.Value, out var mine) ? mine : Array.Empty<NpcMemory>();
    }

    /// <summary>Único ponto de mutação de <see cref="VolatileMemories"/> por compactação
    /// (<c>MemoryCompactionJob</c>) — troca um grupo de memórias
    /// voláteis por um resumo. Não passa por <see cref="AddNpcMemory"/>/<c>_nextMemoryId</c> de
    /// propósito: <see cref="NextMemoryId"/> é <see cref="CanonicalAttribute"/> e compactação
    /// precisa deixar o hash canônico intacto (spec.md, "hash canônico permanece idêntico"), por
    /// isso <paramref name="replacement"/> reaproveita o <see cref="NpcMemory.Id"/> de uma das
    /// memórias removidas em vez de tirar um id novo do contador compartilhado.</summary>
    internal void ReplaceVolatileMemories(IReadOnlyList<long> idsToRemove, NpcMemory replacement)
    {
        var idSet = idsToRemove.ToHashSet();
        _volatileMemories.RemoveAll(m => idSet.Contains(m.Id));
        _volatileMemories.Add(replacement);
        _typedMemories = null;
    }
}
