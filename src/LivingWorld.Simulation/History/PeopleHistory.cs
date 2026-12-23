using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Simulation.History;

/// <summary>A história é de gente (#856). Bicho e planta têm numeração própria: o animal 7 não é a pessoa 7, e a cria de um não pode entrar
/// na vida do outro. O evento deles fica no log; não vira <see cref="Fact"/>.</summary>
public static class PeopleHistory
{
    /// <summary>O que se sabe de um número de gente: se dá para saber, e a hora em que a vida dela acabou (nulo = não acabou).</summary>
    public readonly record struct Life(bool Known, long? EndTick);

    /// <summary>O evento fala de bicho ou de planta: os números dele não são de gente.</summary>
    public static bool IsOfCreature(string sourceSystem) =>
        sourceSystem is FaunaLifecycleSystem.SystemName or FloraLifecycleSystem.SystemName;

    /// <summary>Os fatos de bicho e de planta de um mundo salvo antes da #856.</summary>
    internal static HashSet<FactId> OfCreatures(IEnumerable<Fact> facts, WorldState world)
    {
        bool archived = world.ColdArchive is { AllNpcSummaries.Count: > 0 }; // com o arquivo frio, quem não está em lugar nenhum não morreu aqui
        return OfCreatures(facts, world.NextNpcId, id =>
            world.FindNpc(new NpcId(id)) is { } npc ? new Life(true, npc.DeathDate?.TotalHours)
            : archived ? new Life(true, world.ColdArchive!.Lookup(id)?.DeathDate?.TotalHours)
            : default);
    }

    /// <summary>O fato não guarda quem o gravou; o que entrega o bicho é a forma do registro. Nascimento de gente tem quatro campos (filho, mãe,
    /// pai e casa); a ninhada tem três e a muda, dois. A morte de bicho traz só o número, como a de gente por fome: vale a hora em que a pessoa
    /// morreu. Quando <paramref name="life"/> não a sabe (o arquivo frio não vai no snapshot), quem fala são os outros fatos: ela já não vivia
    /// quando aquele foi escrito, já tinha chegado ao mundo, e só morre uma vez, na morte que só gente tem ou na primeira que sobra.</summary>
    public static HashSet<FactId> OfCreatures(IEnumerable<Fact> facts, long nextNpcId, Func<long, Life> life)
    {
        var creatures = new HashSet<FactId>();
        var doubts = new List<(Fact Fact, long Id)>();
        var births = new List<(long Id, long Tick)>();
        var ends = new Dictionary<long, long>();
        foreach (var fact in facts)
        {
            if (IsBreeding(fact)) creatures.Add(fact.Id);
            else if (fact.Kind == WorldEventKind.Birth)
            {
                if (Number(fact.Payload.Split('|')[0]) is { } child) births.Add((child, fact.Tick));
            }
            else if (IsBareDeath(fact))
            {
                long id = Number(fact.Payload)!.Value;
                var known = life(id);
                if (!known.Known) doubts.Add((fact, id));
                else if (known.EndTick != fact.Tick) creatures.Add(fact.Id);
            }
            else if (DemographyDeath.IsNpcDeath(fact.Kind) && Number(fact.Payload.Split('|')[0]) is { } dead)
                ends[dead] = Math.Min(fact.Tick, ends.GetValueOrDefault(dead, long.MaxValue));
        }
        if (doubts.Count == 0) return creatures;

        births.Sort(); // o número de gente só cresce: quem tem um número maior que o de um recém-nascido chegou depois dele
        var could = doubts.Where(d => d.Id < nextNpcId && !SignificanceCalculator.WrittenWhileAlive(d.Fact) && d.Fact.Tick >= Arrival(births, d.Id)).ToList();
        foreach (var first in could.GroupBy(d => d.Id)) ends.TryAdd(first.Key, first.Min(d => d.Fact.Tick));
        var hers = could.Where(d => ends[d.Id] == d.Fact.Tick).Select(d => d.Fact.Id).ToHashSet();
        creatures.UnionWith(doubts.Select(d => d.Fact.Id).Where(id => !hers.Contains(id)));
        return creatures;
    }

    /// <summary>O fato pode ser de bicho: só a forma do registro, sem olhar ninguém.</summary>
    internal static bool MayBeOfCreature(Fact fact) => IsBreeding(fact) || IsBareDeath(fact);

    private static bool IsBreeding(Fact fact) => fact.Kind == WorldEventKind.Birth && fact.Payload.Count(c => c == '|') is (1 or 2);

    private static bool IsBareDeath(Fact fact) => fact.Kind is (WorldEventKind.Death or WorldEventKind.Starvation) && Number(fact.Payload) is not null;

    private static long? Number(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number : null;

    private static long Arrival(List<(long Id, long Tick)> births, long id)
    {
        int at = births.BinarySearch((id, long.MaxValue));
        int last = at >= 0 ? at : ~at - 1;
        return last < 0 ? 0 : births[last].Tick;
    }
}
