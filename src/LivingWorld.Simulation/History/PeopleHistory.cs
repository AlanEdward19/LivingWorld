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
    internal static HashSet<FactId> OfCreatures(IEnumerable<Fact> facts, WorldState world) =>
        OfCreatures(facts, world.NextNpcId, world.Calendar, id =>
            world.FindNpc(new NpcId(id)) is { } npc ? new Life(true, npc.DeathDate?.TotalHours)
            : world.ColdArchive?.Lookup(id) is { } dead ? new Life(true, dead.DeathDate?.TotalHours)
            : default); // em nenhum dos dois: o arquivo frio é gravado depois do banco e pode faltar o último que entrou

    /// <summary>O fato não guarda quem o gravou; o que entrega o bicho é a forma do registro. Nascimento de gente tem quatro campos (filho, mãe,
    /// pai e casa); a ninhada tem três e a muda, dois. A morte de bicho traz só o número, como a de gente por fome: vale a hora em que a pessoa
    /// morreu. Quando <paramref name="life"/> não a sabe (o arquivo frio não vai no snapshot, ou está incompleto), quem fala são os outros fatos: ela já não vivia
    /// quando aquele foi escrito nem viveu depois dele, já tinha chegado ao mundo, e só morre uma vez, na morte que só gente tem ou na primeira que sobra.</summary>
    public static HashSet<FactId> OfCreatures(IEnumerable<Fact> facts, long nextNpcId, WorldCalendar calendar, Func<long, Life> life)
    {
        var creatures = new HashSet<FactId>();
        var deaths = new List<(Fact Fact, long Id)>();
        var returns = new HashSet<(long Id, long Tick, long Days)>();
        var doubts = new List<(Fact Fact, long Id)>();
        var births = new List<(long Id, long Tick)>();
        var certain = new List<(Fact Fact, long Id)>();
        foreach (var fact in facts)
        {
            if (IsBreeding(fact)) creatures.Add(fact.Id);
            else if (fact.Kind == WorldEventKind.Birth)
            {
                if (Number(fact.Payload.Split('|')[0]) is { } child) births.Add((child, fact.Tick));
            }
            else if (IsBareDeath(fact))
            {
                deaths.Add((fact, Number(fact.Payload)!.Value));
            }
            else if (fact.Kind == WorldEventKind.DeadReturned)
            {
                if (fact.Payload.Split('|') is [var who, _, var days, ..] && Number(who) is { } risen && Number(days) is { } gone) returns.Add((risen, fact.Tick, gone));
            }
            else if (DemographyDeath.IsNpcDeath(fact.Kind) && Number(fact.Payload.Split('|')[0]) is { } dead)
                certain.Add((fact, dead));
        }
        // quem voltou à vida (#217) já não guarda a data daquela morte; a volta diz há quantos dias ela foi
        var back = returns.ToLookup(r => r.Id);
        bool Undone(Fact fact, long id) => back[id].Any(r => r.Tick >= fact.Tick && (r.Tick - fact.Tick) / calendar.HoursPerDay == r.Days);
        foreach (var (fact, id) in deaths)
        {
            if (Undone(fact, id)) continue;
            var known = life(id);
            if (!known.Known) doubts.Add((fact, id));
            else if (known.EndTick != fact.Tick) creatures.Add(fact.Id);
        }
        if (doubts.Count == 0) return creatures;

        births.Sort(); // o número de gente só cresce: quem tem um número maior que o de um recém-nascido chegou depois dele
        var ends = certain.Where(d => !Undone(d.Fact, d.Id)).GroupBy(d => d.Id).ToDictionary(g => g.Key, g => g.Min(d => d.Fact.Tick));
        // ela ainda vivia quando voltou à vida e em todo registro escrito com ela viva: a morte dela veio depois
        var alive = returns.Select(r => (r.Id, r.Tick)).Concat(doubts.Where(d => SignificanceCalculator.WrittenWhileAlive(d.Fact)).Select(d => (d.Id, d.Fact.Tick)))
            .GroupBy(a => a.Id).ToDictionary(g => g.Key, g => g.Max(a => a.Tick));
        var could = doubts.Where(d => d.Id < nextNpcId && !SignificanceCalculator.WrittenWhileAlive(d.Fact)
            && d.Fact.Tick >= Math.Max(Arrival(births, d.Id), alive.GetValueOrDefault(d.Id))).ToList();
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
