using LivingWorld.Domain.Organizations;

namespace LivingWorld.Simulation.Organizations;

/// <summary>Livro das organizações do mundo (#116), em ordem de id, vivas e lápides. O índice pessoa → filiações é derivado: a morte
/// de alguém acha as organizações dele sem varrer as outras.</summary>
public sealed class OrganizationLedger
{
    private readonly List<Organization> _all;
    private readonly Dictionary<long, List<Organization>> _byMember = [];

    public long NextId { get; private set; }
    public IReadOnlyList<Organization> All => _all;

    public OrganizationLedger() : this(1, []) { }

    [System.Text.Json.Serialization.JsonConstructor]
    public OrganizationLedger(long nextId, IReadOnlyList<Organization> all)
    {
        NextId = nextId;
        _all = [.. all];
        foreach (var organization in _all)
            foreach (var member in organization.Members) Index(member.Npc, organization);
    }

    public Organization? Find(long id)
    {
        int low = 0, high = _all.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            if (_all[middle].Id == id) return _all[middle];
            if (_all[middle].Id < id) low = middle + 1; else high = middle - 1;
        }
        return null;
    }

    /// <summary>As filiações vivas de uma pessoa, em ordem de id da organização.</summary>
    public IReadOnlyList<Organization> Of(long npc) => _byMember.TryGetValue(npc, out var list) ? list : [];

    internal long TakeId() => NextId++;

    internal void Add(Organization organization)
    {
        _all.Add(organization);
        foreach (var member in organization.Members) Index(member.Npc, organization);
    }

    internal void Join(Organization organization, long npc, long tick)
    {
        organization.Add(npc, tick);
        Index(npc, organization);
    }

    internal void Receive(Organization organization, OrganizationMember member)
    {
        organization.Receive(member);
        Index(member.Npc, organization);
    }

    internal void Leave(Organization organization, long npc, long tick)
    {
        organization.Remove(npc, tick);
        if (!_byMember.TryGetValue(npc, out var list)) return;
        list.Remove(organization);
        if (list.Count == 0) _byMember.Remove(npc);
    }

    internal void End(Organization organization, long tick)
    {
        foreach (var member in organization.Members.ToList()) Leave(organization, member.Npc, tick);
        organization.End(tick);
    }

    private void Index(long npc, Organization organization)
    {
        if (!_byMember.TryGetValue(npc, out var list)) _byMember[npc] = list = [];
        if (list.Contains(organization)) return;
        int at = list.FindIndex(o => o.Id > organization.Id);
        list.Insert(at < 0 ? list.Count : at, organization);
    }
}
