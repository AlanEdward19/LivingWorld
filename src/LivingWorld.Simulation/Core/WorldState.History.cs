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
        TechnologiesVersion++;
    }

    internal void ReplaceTechnology(int index, LivingWorld.Domain.Emergence.Technology technology)
    {
        _technologies[index] = technology;
        TechnologiesVersion++;
    }

    /// <summary>Carimbo das tecnologias (descoberta ou adoção, AD-167): só memória volátil, não entra no snapshot nem no hash.</summary>
    internal long TechnologiesVersion { get; private set; }

    /// <summary>Bônus de passo por cidade (<see cref="Emergence.Mobility.BonusPct"/>) da versão <see cref="TechnologiesVersion"/>;
    /// trocado inteiro (cópia) a cada cidade nova, então a leitura nunca vê o dicionário no meio de uma escrita.</summary>
    internal PaceBonusByCity? PaceBonusMemo { get; set; }

    internal sealed record PaceBonusByCity(long Version, Dictionary<CityId, int> ByCity);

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

    internal void AddFact(Fact fact)
    {
        _facts.Add(fact);
        HistoryIndex.OnFactAdded(fact);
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
        IReadOnlyList<NpcId> participants, CellCoord location, int canonicalImportanceThreshold)
    {
        var memory = new NpcMemory(_nextMemoryId++, ownerId, category, content, importance, originTick, participants, location);
        if (importance >= canonicalImportanceThreshold)
            _canonicalMemories.Add(memory);
        else
            _volatileMemories.Add(memory);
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
    }
}
