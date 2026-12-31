using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Population.Lineages;

/// <summary>Uma linhagem que se separou: <paramref name="ParentId"/> é a de onde saiu (0 = a de todos), <paramref name="Frequencies"/> a frequência de
/// cada alelo nela quando se separou e <paramref name="RestFrequencies"/> a do resto (‰). O registro fica mesmo depois do último descendente.</summary>
public sealed record PeopleLineage(
    int Id, int ParentId, CityId City, long SplitTick, int Members, int DistancePm, IReadOnlyList<int> Frequencies, IReadOnlyList<int> RestFrequencies);

/// <summary>Quem morava numa cidade na última conta e há quantos anos ela quase não recebe gente de fora.</summary>
public sealed class Settlement
{
    public CityId City { get; set; }
    public int IsolatedYears { get; set; }

    /// <summary>Ids em ordem.</summary>
    public List<long> Residents { get; set; } = [];
}

public sealed class LineageBook
{
    public List<PeopleLineage> Lineages { get; set; } = [];
    public List<Settlement> Settlements { get; set; } = [];
    public long LastCountTick { get; set; }

    public PeopleLineage? Find(int id) => Lineages.Find(l => l.Id == id);
}
