using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Queries;
using LivingWorld.Simulation.History.Towns;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>Um caso que os moradores contam: do que se trata, quando dizem que foi, o tamanho que dão a ele. Sem o id
/// do fato nem a data, o lugar ou os nomes verdadeiros: quem lê isto sabe o que a cidade sabe.</summary>
public sealed record SocietyTale(long ReportId, string Kind, long ToldTick, double ToldMagnitude)
{
    /// <summary>O marco da cidade ("famine"), quando o caso é do ano inteiro e não de uma pessoa (#827).</summary>
    public string? Milestone { get; init; }
}

/// <summary>A trajetória de uma cidade como os moradores a contam (issue #125): o cânone vivo dela, por <see cref="HistoryBeliefQuery"/>,
/// na ordem em que eles dizem que aconteceu. Fato que ninguém dali conhece não tem relato no cânone e não aparece; nem o que a memória atribui à pessoa ou à cidade errada
/// (<see cref="FactPeople"/>). A versão verdadeira
/// é outra consulta (<see cref="SocietyTrajectoryQuery"/>), com escopo de motor; as duas nunca se misturam.</summary>
public static class SocietyTaleQuery
{
    public static Result<IReadOnlyList<SocietyTale>> Of(WorldState world, CityId city)
    {
        if (world.FindCity(city) is not { } home) return Result<IReadOnlyList<SocietyTale>>.Fail("City: não existe");
        var tales = new List<SocietyTale>();
        foreach (var slot in home.CanonSlots)
        {
            var belief = HistoryBeliefQuery.BeliefOf(world, city, slot.OriginFactId);
            if (!belief.IsSuccess || world.FindFact(slot.OriginFactId) is not { } origin || !FactPeople.AreRight(origin, world)) continue;
            var told = belief.Value!;
            tales.Add(new SocietyTale(told.ReportId.Value, origin.Kind.ToString(), told.DistortedTick, told.DistortedMagnitude) { Milestone = TownHistory.SeriesOf(origin) });
        }

        return Result<IReadOnlyList<SocietyTale>>.Ok(tales.OrderBy(t => t.ToldTick).ThenBy(t => t.ReportId).ToList());
    }

    /// <summary>#987: de cada crime que <paramref name="city"/> conta com a pessoa certa, a cidade de quem o fez, se é outra. Só a cidade: o nome não sai daqui.</summary>
    internal static IEnumerable<CityId> CrimesFromElsewhere(WorldState world, City city)
    {
        foreach (var slot in city.CanonSlots)
            if (world.FindFact(slot.OriginFactId) is { } fact && CulpritOf(fact) is { } who && world.FindNpc(who) is { } culprit && culprit.City != city.Id
                && HistoryBeliefQuery.BeliefOf(world, city.Id, fact.Id).IsSuccess && FactPeople.AreRight(fact, world)) yield return culprit.City;
    }

    private static NpcId? CulpritOf(Fact fact) => fact.Kind switch
    {
        WorldEventKind.Assault or WorldEventKind.SexualAssault or WorldEventKind.TheftCommitted when fact.Participants.Count > 0 => fact.Participants[0],
        WorldEventKind.Kidnapped when fact.Participants.Count > 1 => fact.Participants[1], // a vítima vem primeiro
        _ => null,
    };
}
