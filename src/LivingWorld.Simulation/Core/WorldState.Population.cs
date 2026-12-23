using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Simulation.Snapshot;

namespace LivingWorld.Simulation.Core;

// Parte de WorldState — operações sobre NPCs, domicílios, relações, despertares e camas. O estado (campos e propriedades) fica em WorldState.cs.
public sealed partial class WorldState
{
    /// <summary>Único ponto de criação de uma <see cref="Relationship"/> — cria só na
    /// primeira chamada para a chave; chamadas seguintes devolvem a mesma instância.</summary>
    internal Relationship GetOrCreateRelationship(RelationshipKey key, long now)
    {
        if (FindRelationship(key.From, key.To) is { } known) return known;
        var relationship = Relationship.Initial(now);
        _relationships[key] = relationship;
        _relationshipOrder.Append(key, relationship);
        IndexRelationship(key, relationship);
        return relationship;
    }

    /// <summary>Uma relação que veio pronta de fora (o viajante, #690); não substitui a que já existe.</summary>
    internal void ImportRelationship(RelationshipKey key, Relationship relationship)
    {
        if (!_relationships.TryAdd(key, relationship)) return;
        _relationshipOrder.Append(key, relationship);
        IndexRelationship(key, relationship);
    }

    /// <summary>#525 (custo): a relação de <paramref name="from"/> para <paramref name="to"/>, a mesma de <see cref="Relationships"/>, pela lista curta do dono: quem pergunta por vários
    /// conhecidos da mesma pessoa não espera uma busca no dicionário do mundo inteiro por conhecido.</summary>
    internal Relationship? FindRelationship(NpcId from, NpcId to)
    {
        if (!_relationshipsByFrom.TryGetValue(from, out var owned)) return null;
        int at = FirstTarget(owned.Targets, to);
        return at < owned.Targets.Count && owned.Targets[at] == to ? owned.Relations[at] : null;
    }

    /// <summary>O índice de <paramref name="to"/> nos alvos em ordem de id, ou onde ele entraria.</summary>
    private static int FirstTarget(List<NpcId> targets, NpcId to)
    {
        int lo = 0, hi = targets.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (targets[mid].Value < to.Value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    /// <summary>Alvos das relações já existentes de <paramref name="from"/>, em ordem crescente de Id.</summary>
    internal IReadOnlyList<NpcId> RelationshipTargetsOf(NpcId from) =>
        _relationshipsByFrom.TryGetValue(from, out var owned) ? owned.Targets : [];

    /// <summary>Quantas pessoas têm lugar no índice de relações (para testes): só quem está no mundo.</summary>
    internal int RelationshipOwnerCount => _relationshipsByFrom.Count;

    /// <summary>As relações de <paramref name="from"/> na mesma ordem de <see cref="RelationshipTargetsOf"/>, sem busca por
    /// chave: quem só precisa varrer os eixos do dono (<c>"tem vínculo forte?"</c>) não paga um hash por relação.</summary>
    internal List<Relationship>? RelationshipsFrom(NpcId from) =>
        _relationshipsByFrom.TryGetValue(from, out var owned) && owned.Relations.Count > 0 ? owned.Relations : null;

    /// <summary>Põe a relação nova no índice do dono, liga-a ao carimbo dele e o avança (o conjunto de relações dele mudou).</summary>
    private void IndexRelationship(RelationshipKey key, Relationship relationship)
    {
        if (!_relationshipsByFrom.TryGetValue(key.From, out var owned)) _relationshipsByFrom[key.From] = owned = new OwnedRelationships(_relationshipVersionFloor);
        int at = FirstTarget(owned.Targets, key.To);
        owned.Targets.Insert(at, key.To);
        owned.Relations.Insert(at, relationship);
        relationship.OwnerStamp = owned.Stamp;
        relationship.To = key.To;
        relationship.Other = null;
        owned.Stamp.Touch();
        owned.Stamp.ListChanged(relationship);
    }

    /// <summary>Versão das relações de <paramref name="from"/>: igual à da última consulta = nenhuma relação dele foi
    /// criada, removida nem teve eixo alterado.</summary>
    internal long RelationshipAxesVersionOf(NpcId from) =>
        _relationshipsByFrom.TryGetValue(from, out var owned) ? owned.Stamp.Version : 0;

    /// <summary>#147 (custo): a pessoa do outro lado desta relação, sem buscar pelo id a cada volta pelos conhecidos.</summary>
    internal Npc? OtherOf(Relationship relationship) => relationship.Other ??= FindNpc(relationship.To);

    /// <summary>#147: a relação com quem <paramref name="from"/> mais gosta, afeto acima de zero, empate pelo menor id; nula sem ninguém.</summary>
    internal Relationship? DearestOf(NpcId from)
    {
        if (!_relationshipsByFrom.TryGetValue(from, out var row)) return null;
        if (row.Stamp.DearestKnown) return row.Stamp.Dearest;
        var owned = row.Relations;
        Relationship? best = null;
        for (int i = 0; i < owned.Count; i++)
            if (owned[i].Affection > (best?.Affection ?? 0)) best = owned[i]; // em ordem de id: no empate fica o primeiro
        row.Stamp.SetDearest(best);
        return best;
    }

    private void UnindexRelationship(RelationshipKey key)
    {
        if (!_relationshipsByFrom.TryGetValue(key.From, out var owned)) return;
        owned.Stamp.Touch();
        int index = owned.Targets.IndexOf(key.To);
        if (index < 0) return;
        owned.Stamp.ListChanged(owned.Relations[index]);
        owned.Targets.RemoveAt(index);
        owned.Relations.RemoveAt(index);
        if (owned.Targets.Count == 0) owned.Targets.Capacity = owned.Relations.Capacity = 0; // quem saiu do mundo não segura as listas
    }

    internal void AddNpcWake(Npc npc) => _npcWakeBatch.Add(npc);

    /// <summary>Agenda (ou move) o despertar do NPC para o começo da hora <paramref name="targetTick"/>. A sequência sai do
    /// contador de <see cref="NextEventId"/>, como quando o despertar era um <see cref="ScheduledEvent"/>: os ids dos outros
    /// eventos e a ordem do lote ficam iguais.</summary>
    internal void ReplaceNpcWake(long npcId, long targetTick) =>
        ReplaceNpcWakeAtMs(npcId, LivingWorld.Domain.Shared.WorldMillis.FromHours(targetTick));

    /// <summary>Agenda (ou move) o despertar do NPC para o instante <paramref name="targetMs"/> do mundo (ADR-0050).</summary>
    internal void ReplaceNpcWakeAtMs(long npcId, long targetMs) =>
        _npcWakes.Schedule(npcId, targetMs, NextEventIdAndAdvance());

    /// <summary>Monta <see cref="NpcWakeBatch"/> com os despertares vencidos em <paramref name="nowMs"/> (da hora corrente):
    /// vivos, por sequência decrescente. O despertar de quem morreu ou saiu do mundo é consumido sem acordar ninguém.</summary>
    internal void PrepareNpcWakeBatch(long nowMs)
    {
        _npcWakeBatch.Clear();
        _npcWakes.TakeDue(nowMs, _dueNpcWakeIds);
        foreach (var npcId in _dueNpcWakeIds)
            if (FindNpc(new NpcId(npcId)) is { IsAlive: true } npc)
                _npcWakeBatch.Add(npc);
    }

    /// <summary>Quem acordaria na hora cheia <paramref name="tick"/>, na ordem do lote, sem consumir — para testes e inspeção.</summary>
    internal IReadOnlyList<long> PeekDueNpcWakes(long tick) =>
        _npcWakes.PeekDue(LivingWorld.Domain.Shared.WorldMillis.FromHours(tick));

    /// <summary>Hora (piso) do despertar pendente do NPC, ou nulo se não houver.</summary>
    internal long? PendingWakeTickOf(long npcId) =>
        _npcWakes.MsOf(npcId) is { } ms ? LivingWorld.Domain.Shared.WorldMillis.ToHourFloor(ms) : null;

    /// <summary>Instante (milissegundos) do despertar pendente do NPC, ou nulo se não houver.</summary>
    internal long? PendingWakeMsOf(long npcId) => _npcWakes.MsOf(npcId);

    internal void RestoreNpcWakes(IEnumerable<PendingNpcWake> wakes) => _npcWakes.Restore(wakes);

    internal NpcId NextNpcIdAndAdvance() => new(_nextNpcId++);
    internal HouseholdId NextHouseholdIdAndAdvance() => new(_nextHouseholdId++);

    /// <summary>Reserva <paramref name="count"/> ids em lote — usado só na carga de
    /// cenário, pra dar a cada membro do <see cref="AggregatePopulationPool"/> autorado um
    /// <see cref="NpcId"/> estável antes de qualquer materialização. Mesmo contador de
    /// <see cref="NextNpcIdAndAdvance"/>, só avançado de uma vez em vez de um por vez.</summary>
    internal IReadOnlyList<NpcId> ReserveNpcIdBlock(long count)
    {
        var ids = new List<NpcId>();
        for (long i = 0; i < count; i++)
            ids.Add(NextNpcIdAndAdvance());
        return ids;
    }

    /// <summary>Sincroniza o contador depois de um lote gerado fora do tick (seed inicial),
    /// que consome ids diretamente do <see cref="PopulationGenerator"/> em vez de um por vez.</summary>
    internal void AdvanceNpcIdTo(long value)
    {
        _nextNpcId = Math.Max(_nextNpcId, value);
        MarkCanonicalPropertyDirty(nameof(NextNpcId));
    }

    internal void AdvanceHouseholdIdTo(long value)
    {
        _nextHouseholdId = Math.Max(_nextHouseholdId, value);
        MarkCanonicalPropertyDirty(nameof(NextHouseholdId));
    }

    internal void AddNpc(Npc npc)
    {
        npc.CanonicalMutationNotifier = MarkNpcCanonicalDirty;
        _npcs.Add(npc);
        _npcById[npc.Id] = npc;
        Household.TouchResidents();
        AliveNpcIndex.OnBorn(npc);
        CanonicalHashCache.MarkNpcsStructureDirty();
    }

    /// <summary>Troca o corpo de quem estava fora do mundo pelo que voltou, com o mesmo id e na mesma posição (#690).</summary>
    internal void ReplaceAwayNpc(Npc returned)
    {
        int at = _npcs.FindIndex(n => n.Id == returned.Id);
        if (at < 0 || !_npcs[at].IsAway) throw new InvalidOperationException($"NPC {returned.Id.Value} não está fora do mundo");
        returned.CanonicalMutationNotifier = MarkNpcCanonicalDirty;
        _npcs[at] = returned;
        _npcById[returned.Id] = returned;
        Household.TouchResidents(); // #182: o corpo que voltou pode não ter leito
        AliveNpcIndex.OnBorn(returned);
        CanonicalHashCache.MarkNpcsStructureDirty();
    }

    internal void AddHousehold(Household household)
    {
        _households.Add(household);
        _householdById[household.Id] = household;
        Household.TouchLocationVersion();
        MarkCanonicalPropertyDirty(nameof(Households));
    }

    private HomeCells? _homeCells;

    /// <summary>#353: há (ou houve, desde a última mudança) uma casa em <paramref name="cell"/>? Um superconjunto das células com casa, refeito
    /// quando uma casa nasce ou muda de célula (<see cref="Household.LocationVersion"/>): falso garante que ninguém mora lá, e quem pergunta
    /// "é a casa de um conhecido?" pula a volta pelas relações. Volátil: sai do estado canônico, não muda nenhuma decisão.</summary>
    internal bool MayBeHomeAt(LivingWorld.Domain.Geography.CellCoord cell)
    {
        long version = Household.LocationVersion; // lido antes de montar: a mudança no meio da montagem refaz na próxima pergunta
        var index = _homeCells;
        if (index is null || index.Version != version)
        {
            var cells = new HashSet<LivingWorld.Domain.Geography.CellCoord>(_households.Count);
            foreach (var household in _households) cells.Add(household.Location);
            _homeCells = index = new HomeCells(version, cells);
        }
        return index.Cells.Contains(cell);
    }

    private sealed record HomeCells(long Version, HashSet<LivingWorld.Domain.Geography.CellCoord> Cells);

    private readonly Dictionary<LivingWorld.Domain.Shared.CityId, HomeGrid> _homeGrids = [];

    /// <summary>#842: as casas de <paramref name="city"/> por bloco de células, para achar as mais perto. Volátil, como <see cref="MayBeHomeAt"/>.</summary>
    internal HomeGrid HomesNear(LivingWorld.Domain.Shared.CityId city)
    {
        long version = Household.LocationVersion; // lido antes de montar: a mudança no meio da montagem refaz na próxima pergunta
        if (_homeGrids.TryGetValue(city, out var grid) && grid.Version == version) return grid;
        var homes = new List<Household>();
        foreach (var household in _households) if (household.City == city) homes.Add(household);
        return _homeGrids[city] = new HomeGrid(version, homes);
    }

    private readonly Dictionary<BuildingId, Household[]> _homesByBuilding = [];
    private long _homesVersion = -1;
    [ThreadStatic] private static List<Household>? t_homesInOrder;

    /// <summary>#516: os domicílios que moram em <paramref name="building"/>, na ordem em que chegaram a ele (a família da casa antes de quem veio morar de favor, pela data da mudança). Índice refeito quando uma casa nasce ou
    /// muda (<see cref="Household.LocationVersion"/>). Volátil: sai do estado canônico.</summary>
    internal IReadOnlyList<Household> HouseholdsIn(BuildingId building)
    {
        long version = Household.LocationVersion; // lido antes de montar: a mudança no meio da montagem refaz na próxima pergunta
        if (_homesVersion != version)
        {
            IndexHomes();
            _homesVersion = version;
        }

        return _homesByBuilding.TryGetValue(building, out var found) ? found : [];
    }

    /// <summary>#182: uma mudança de casa toca um ou dois prédios: só a lista deles se refaz. Lista pronta nunca muda (quem já a tem na mão segue com a de antes); o que se atualiza é o índice.</summary>
    private void IndexHomes()
    {
        var order = t_homesInOrder ??= []; // rascunho por fio: só vive dentro desta conta
        order.Clear();
        for (int i = 0; i < _households.Count; i++)
            if (_households[i].Dwelling is not null) order.Add(_households[i]);
        order.Sort(ByHomeThenArrival);

        var homes = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(order);
        int lived = 0;
        for (int start = 0, end; start < homes.Length; start = end, lived++)
        {
            var dwelling = homes[start].Dwelling!.Value;
            for (end = start + 1; end < homes.Length && homes[end].Dwelling == dwelling;) end++;
            if (!_homesByBuilding.TryGetValue(dwelling, out var known) || !homes[start..end].SequenceEqual(known)) _homesByBuilding[dwelling] = homes[start..end].ToArray();
        }

        if (lived != _homesByBuilding.Count) // alguém deixou a última família: a casa vazia sai
            foreach (var dwelling in _homesByBuilding.Keys)
                if (!order.Exists(h => h.Dwelling == dwelling)) _homesByBuilding.Remove(dwelling);
        order.Clear();
    }

    private static readonly Comparison<Household> ByHomeThenArrival = static (a, b) =>
    {
        int home = a.Dwelling!.Value.Value.CompareTo(b.Dwelling!.Value.Value);
        if (home != 0) return home;
        int arrival = (a.JoinedHomeAtTick ?? long.MinValue).CompareTo(b.JoinedHomeAtTick ?? long.MinValue);
        return arrival != 0 ? arrival : a.Id.Value.CompareTo(b.Id.Value);
    };

    /// <summary>#894: a família vai morar em <paramref name="building"/>. Se já mora outra lá e o dado dá a cada um a sua cama, fica gravado desde quando: quem chegou depois fica com o que sobra.</summary>
    internal void MoveHousehold(Household household, BuildingId building, LivingWorld.Domain.Geography.CellCoord interior)
    {
        bool joins = FindBuilding(building) is { } home && ObjectCatalog?.FamilyBedsFor(home.BuildingTypeId) is not null
            && _households.Any(h => h.Dwelling == building && h.Id != household.Id && !h.IsEmpty);
        household.MoveIn(building, interior);
        if (!joins) return;
        household.JoinedHomeAtTick = CurrentDate.TotalHours;
        Household.TouchLocationVersion();
    }

    /// <summary>Household sem membros é dissolvido — sai da lista canônica.</summary>
    internal void RemoveHousehold(HouseholdId id)
    {
        _households.RemoveAll(h => h.Id == id);
        _householdById.Remove(id);
        Household.TouchLocationVersion();
        MarkCanonicalPropertyDirty(nameof(Households));
    }

    // SPEC_DEVIATION: design.md não previa remover uma linha de Npc — mas
    // Dematerialize (approach A) exige exatamente isso ("remover a linha do store"). Mirror de
    // RemoveHousehold; só MaterializationSystem chama.
    internal void RemoveNpc(NpcId id)
    {
        if (_npcById.TryGetValue(id, out var npc) && npc.IsAlive)
            AliveNpcIndex.OnDied(npc);
        _npcs.RemoveAll(n => n.Id == id);
        _npcById.Remove(id);
        // quem o conhece não segue apontando para a linha que saiu (a relação pode ficar: a pessoa desmaterializada volta com o mesmo id)
        foreach (var owned in _relationshipsByFrom.Values)
            if (FirstTarget(owned.Targets, id) is var slot && slot < owned.Targets.Count && owned.Targets[slot] == id) owned.Relations[slot].Other = null;
        Household.TouchResidents();
        LivingWorld.Simulation.Extraordinary.Realtime.PowerPractices.Forget(this, id); // #825
        CanonicalHashCache.MarkNpcsStructureDirty();
    }

    private void BindNpcCanonicalNotifiers()
    {
        foreach (var npc in _npcs)
            npc.CanonicalMutationNotifier = MarkNpcCanonicalDirty;
    }

    private void MarkNpcCanonicalDirty(NpcId id) => CanonicalHashCache.MarkNpcDirty(id.Value);

    internal void MarkCanonicalPropertyDirty(string propertyName) =>
        CanonicalHashCache.MarkPropertyDirty(propertyName);

    internal Npc? FindNpc(NpcId id) => _npcById.GetValueOrDefault(id);
    internal Household? FindHousehold(HouseholdId id) => _householdById.GetValueOrDefault(id);

    /// <summary>Remove toda relação de e para <paramref name="id"/>: usado quando o NPC deixa de existir no mundo (arquivo
    /// frio). Sem isso o par ficava para sempre apontando para quem já não está em <see cref="Npcs"/>, e a seção crescia
    /// com a idade do mundo, não com a população (#155, #157).</summary>
    internal int RemoveRelationshipsOf(NpcId id)
    {
        int removed = 0;
        if (_relationshipsByFrom.TryGetValue(id, out var mine))
            foreach (var to in mine.Targets.ToArray())
                if (RemoveRelationship(new RelationshipKey(id, to))) removed++;
        if (mine is not null) _relationshipVersionFloor = Math.Max(_relationshipVersionFloor, mine.Stamp.Version);
        _relationshipsByFrom.Remove(id); // #525: quem saiu do mundo não deixa dono vazio: o índice cresce com quem está, não com quem já viveu

        // Quem tinha relação com ele, em qualquer ordem: cada remoção só mexe no próprio par, e nenhuma tira dono do índice.
        foreach (var (from, owned) in _relationshipsByFrom)
        {
            int at = FirstTarget(owned.Targets, id);
            if (at < owned.Targets.Count && owned.Targets[at] == id && RemoveRelationship(new RelationshipKey(from, id))) removed++;
        }
        return removed;
    }

    /// <summary>#156: o que só vale para quem está no mundo sai com a pessoa para o arquivo frio: a ficha criminal (a linhagem só
    /// olha a dos vivos), as lembranças de lugar vazio e o que o emigrado sabia fazer (só o vivo ensina, constrói ou segura um
    /// design; quem morre já esquece na hora). Antes ficavam para sempre e os livros cresciam com a idade do mundo.</summary>
    internal void ForgetBooksOf(NpcId id)
    {
        Invention?.ForgetArchived(id.Value);
        if (Crime?.RecordOf(id.Value) is { } record)
        {
            Crime.Records.Remove(record);
            CanonicalHashCache.MarkPropertyDirty(nameof(Crime));
        }

        if (Careers?.RemoveOutingsOf(id.Value) is not true) return;
        CareersChanged();
        TrimCareers();
    }

    /// <summary>Remove um par orientado (o vínculo esquecido de A por B não apaga o de B por A).</summary>
    internal bool RemoveRelationship(RelationshipKey key)
    {
        if (!_relationships.Remove(key, out var removed)) return false;
        _relationshipOrder.Remove(removed);
        UnindexRelationship(key);
        return true;
    }

    internal int RemoveRelationshipsBetween(NpcId first, NpcId second)
    {
        int removed = 0;
        var forward = new RelationshipKey(first, second);
        var backward = new RelationshipKey(second, first);
        if (RemoveRelationship(forward)) removed++;
        if (RemoveRelationship(backward)) removed++;
        return removed;
    }

    internal RestPlaceId NextRestPlaceIdAndAdvance() => new(_nextRestPlaceId++);

    /// <summary>Cama de menor id do domicílio (a mesma que <c>Where(Bed &amp;&amp; dono).OrderBy(Id).First()</c>
    /// devolveria), sem varrer todas as camas. Índice derivado: <see cref="RestPlaces"/> só cresce por
    /// <see cref="AddRestPlace"/>, então basta indexar o que entrou desde a última consulta.</summary>
    internal RestPlace? BedOf(HouseholdId household)
    {
        for (; _bedsIndexedCount < _restPlaces.Count; _bedsIndexedCount++)
        {
            var place = _restPlaces[_bedsIndexedCount];
            if (place.Kind != RestPlaceKind.Bed) continue;
            if (!_bedByHousehold.TryGetValue(place.OwnerHousehold, out var known) || place.Id.Value < known.Id.Value)
                _bedByHousehold[place.OwnerHousehold] = place;
        }
        return _bedByHousehold.GetValueOrDefault(household);
    }

    public void AddRestPlace(RestPlace place)
    {
        _restPlaces.Add(place);
        _nextRestPlaceId = Math.Max(_nextRestPlaceId, place.Id.Value + 1);
    }
}
