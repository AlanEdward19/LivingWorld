using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Pool;

public enum PoolRole { Head, Spouse, Child }

/// <summary>O lugar de uma pessoa na casa dela no agregado: o papel, a ordem entre os filhos e os ids da casa que ainda estão no agregado
/// (ela incluída).</summary>
public sealed record PoolTie(PoolRole Role, int ChildIndex, int Children, NpcId Head, NpcId? Spouse, IReadOnlyList<NpcId> Members);

/// <summary>As casas do agregado (#212), só leitura e sem estado: a linha dos ids é cortada em blocos e cada bloco em casas, por sorteio de chave
/// fixa do bloco. O mesmo id cai sempre na mesma casa; quem saiu (emigrou, nunca foi do agregado) deixa a casa menor.</summary>
internal sealed class PoolHouseholds(WorldState world, PoolFamilyRules rules, City city)
{
    /// <summary>Tamanho do bloco de ids que se corta em casas de uma vez.</summary>
    private const int Block = 64;

    private readonly HashSet<NpcId> _pool = [.. city.PoolNpcIds];
    private readonly Dictionary<long, long[]> _starts = [];

    /// <summary>Com quem o id reservado <paramref name="id"/> mora; nulo para quem mora só.</summary>
    public PoolTie? Of(NpcId id)
    {
        long block = id.Value / Block;
        var starts = _starts.TryGetValue(block, out var known) ? known : _starts[block] = Cut(block);
        int at = Array.BinarySearch(starts, id.Value);
        if (at < 0) at = ~at - 1;
        long first = starts[at], end = at + 1 < starts.Length ? starts[at + 1] : (block + 1) * Block;

        var members = new List<NpcId>();
        for (long i = first; i < end; i++) if (_pool.Contains(new NpcId(i))) members.Add(new NpcId(i));
        if (members.Count < 2) return null;
        bool couple = world.Rng.OneShot($"pool-couple-{first}").NextDouble() < rules.CoupleShare;
        int children = members.Count - (couple ? 2 : 1), index = members.IndexOf(id);
        var spouse = couple ? members[1] : (NpcId?)null;
        return index == 0 ? new PoolTie(PoolRole.Head, 0, children, members[0], spouse, members)
            : couple && index == 1 ? new PoolTie(PoolRole.Spouse, 0, children, members[0], spouse, members)
            : new PoolTie(PoolRole.Child, index - (couple ? 2 : 1), children, members[0], spouse, members);
    }

    private long[] Cut(long block)
    {
        var rng = world.Rng.OneShot($"pool-houses-{block}");
        double total = rules.SizeWeights.Sum();
        var starts = new List<long>();
        for (long at = block * Block, end = at + Block; at < end;)
        {
            starts.Add(at);
            double draw = rng.NextDouble() * total;
            int size = 1;
            while (size < rules.SizeWeights.Count && (draw -= rules.SizeWeights[size - 1]) >= 0) size++;
            at += size;
        }
        return [.. starts];
    }

    /// <summary>O sexo e a idade que a casa pede de <paramref name="id"/>. Quem a encabeça vale o próprio sorteio, com idade para ter os filhos que tem;
    /// o cônjuge fica em volta dela; o filho cabe nos anos em que a mãe (ou quem o cria) pôde tê-lo.</summary>
    public (Sex Sex, int AgeYears) Fit(Construction.MaterializationPrior prior, PoolTie tie, NpcId id, Sex sex, int ageYears)
    {
        var (headSex, headAge) = prior.Drawn(tie.Head);
        bool alone = tie.Spouse is null;
        int weaned = alone && headSex == Sex.Male ? WeanedYears : 0; // sem mãe na casa, o bebê de colo não teria quem o amamentasse
        if (tie.Children > 0) headAge = Math.Max(headAge, ParentFloor(tie.Children) + weaned);
        if (tie.Role == PoolRole.Head) return (headSex, headAge);
        int spouseAge = tie.Spouse is { } spouse ? SpouseAge(headAge, world.Rng.OneShot($"pool-spouse-age-{spouse.Value}").NextDouble(), tie.Children) : headAge;
        if (tie.Role == PoolRole.Spouse) return (headSex == Sex.Female ? Sex.Male : Sex.Female, spouseAge);
        int parentAge = alone || headSex == Sex.Female ? headAge : spouseAge;
        double age = ChildAge(parentAge, tie.ChildIndex, tie.Children, weaned, world.Rng.OneShot($"pool-child-age-{id.Value}").NextDouble());
        return (sex, (int)(age + 1e-9));
    }

    /// <summary>O dinheiro da casa: o de cada criança (até a maioridade) está com quem encabeça a família; a soma é a de todos.</summary>
    public long WealthOf(Construction.MaterializationPrior prior, PoolTie tie, int ageYears, long perHead)
    {
        if (tie.Role == PoolRole.Child) return ageYears < Construction.MaterializationPrior.AdultYears ? 0 : perHead;
        if (tie.Role == PoolRole.Spouse) return perHead;
        int minors = 0;
        for (int i = tie.Members.Count - tie.Children; i < tie.Members.Count; i++)
        {
            var child = tie with { Role = PoolRole.Child, ChildIndex = i - (tie.Members.Count - tie.Children) };
            if (Fit(prior, child, tie.Members[i], Sex.Female, 0).AgeYears < Construction.MaterializationPrior.AdultYears) minors++;
        }
        return perHead * (1 + minors);
    }

    private const int WeanedYears = 3;

    /// <summary>A menor idade de quem tem <paramref name="children"/> filhos: um a cada dois anos desde a primeira idade.</summary>
    private int ParentFloor(int children) => children == 0 ? 0 : rules.ParentMinAge + 2 * children + 2;

    /// <summary>A idade do cônjuge, em volta da de quem encabeça a casa.</summary>
    private int SpouseAge(int headAge, double draw, int children)
    {
        int oldest = Math.Max(Construction.MaterializationPrior.AdultYears + 1, world.PopulationRules.LifeTable.MaxLongevityYears - 1);
        int age = headAge + (int)Math.Round((draw * 2 - 1) * rules.SpouseAgeSpread, MidpointRounding.AwayFromZero);
        return Math.Max(Math.Max(Construction.MaterializationPrior.AdultYears, ParentFloor(children)), Math.Min(age, oldest));
    }

    /// <summary>A idade do filho: os anos em que a mãe pôde tê-lo, repartidos entre os irmãos com pelo menos dois anos de um ao outro. O primeiro é o
    /// mais novo; como o dia do aniversário é sorteado à parte, dois irmãos ficam sempre a mais de uma gravidez um do outro.</summary>
    private double ChildAge(int motherAge, int index, int children, int from, double draw)
    {
        double most = motherAge - rules.ParentMinAge - 1; // um ano a menos: o dia do aniversário de cada um é sorteado à parte
        double youngest = Math.Max(from, Math.Min(motherAge - rules.ParentMaxAge, most - 2 * children));
        double oldest = Math.Min(most, Math.Max(youngest + 2 * children, rules.ChildMaxAge));
        double slice = (oldest - youngest) / children;
        return youngest + slice * index + Math.Max(0, slice - 2) * draw;
    }
}
