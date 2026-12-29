using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Lineages;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Naming;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Lineages;

/// <summary>Povo isolado que vira linhagem própria (#61, fase 24). Uma vez por ano, com o bloco <c>Lineages</c>: conta quem chegou de fora a cada cidade;
/// a que passa <see cref="LineageRules.IsolationYears"/> quase sem ninguém novo e cujos genes já estão longe dos do resto separa-se. Entre linhagens
/// diferentes nascem menos filhos (ou nenhum), o que a mantém separada.</summary>
[LivingCapability("LINEAGES", Events = [WorldEventKind.LineageSplit], Consumers = ["natality.conception", "timeline.lineages"])]
[RunsAfter(typeof(NatalitySystem))]
public sealed class LineageSystem : ISimulationSystem
{
    public const string SystemName = "lineages";

    /// <summary>Os ids ficam longe do 0, que é a linhagem de todos.</summary>
    private const int FirstId = 1_000_000, IdRange = 1_000_000;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    private readonly record struct Group(Settlement Place, List<Npc> Here, List<Npc> Elsewhere);

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.LineageRules is not { } rules) return;
        if (world.LineageBook is { } last && ctx.CurrentTick - last.LastCountTick < world.Calendar.HoursPerYear) return;
        var book = world.LineagesToWrite();
        var byCity = Residents(world);
        CountArrivals(world, rules, book, byCity);
        book.LastCountTick = ctx.CurrentTick;

        foreach (int lineage in world.AliveNpcIndex.Alive.Where(n => n.IsAlive).Select(n => n.Lineage).Distinct().Order().ToList())
        {
            var groups = book.Settlements.Where(s => s.IsolatedYears >= rules.IsolationYears)
                .Select(s => new Group(s, Of(byCity[s.City], lineage), byCity.Where(c => c.Key != s.City).SelectMany(c => Of(c.Value, lineage)).ToList()))
                .Where(g => g.Here.Count >= rules.MinMembers && g.Elsewhere.Count >= rules.MinMembers)
                .OrderBy(g => g.Here.Count).ThenBy(g => g.Place.City.Value).ToList(); // o grupo menor é o que se separa
            foreach (var group in groups)
                if (Split(world, ctx, rules, book, lineage, group)) break; // o resto mudou: a próxima conta olha de novo
        }
    }

    private static List<Npc> Of(List<Npc> people, int lineage) => people.Where(n => n.Lineage == lineage).ToList();

    private static SortedDictionary<CityId, List<Npc>> Residents(WorldState world)
    {
        var byCity = new SortedDictionary<CityId, List<Npc>>(Comparer<CityId>.Create((a, b) => a.Value.CompareTo(b.Value)));
        foreach (var npc in world.AliveNpcIndex.Alive) // em ordem de id
        {
            if (!npc.IsAlive) continue;
            if (!byCity.TryGetValue(npc.City, out var people)) byCity[npc.City] = people = [];
            people.Add(npc);
        }
        return byCity;
    }

    /// <summary>De fora = mora aqui, não morava na última conta e não nasceu depois dela.</summary>
    private static void CountArrivals(WorldState world, LineageRules rules, LineageBook book, SortedDictionary<CityId, List<Npc>> byCity)
    {
        var before = book.Settlements.ToDictionary(s => s.City);
        book.Settlements = byCity.Select(city =>
        {
            var residents = city.Value.ConvertAll(n => n.Id.Value);
            if (!before.TryGetValue(city.Key, out var old)) return new Settlement { City = city.Key, Residents = residents };
            int arrived = city.Value.Count(n => n.BirthDate.TotalHours <= book.LastCountTick && old.Residents.BinarySearch(n.Id.Value) < 0);
            bool isolated = arrived * 1000L <= (long)rules.MaxInflowPm * residents.Count;
            return new Settlement { City = city.Key, Residents = residents, IsolatedYears = isolated ? old.IsolatedYears + 1 : 0 };
        }).ToList();
    }

    private static bool Split(WorldState world, TickContext ctx, LineageRules rules, LineageBook book, int parent, Group group)
    {
        int[] here = Frequencies(world, group.Here), elsewhere = Frequencies(world, group.Elsewhere);
        int distance = Distance(here, elsewhere);
        if (distance < rules.MinDistancePm) return false;
        var rng = ctx.OneShot(FormattableString.Invariant($"lineage-{parent}-{group.Place.City.Value}-{ctx.CurrentTick}"));
        int id;
        do id = FirstId + (int)(rng.NextDouble() * IdRange); while (book.Find(id) is not null);
        book.Lineages.Add(new PeopleLineage(id, parent, group.Place.City, ctx.CurrentTick, group.Here.Count, distance, here, elsewhere));
        foreach (var npc in group.Here) npc.SetLineage(npc.LineageGenome, id);
        ctx.LogEvent(WorldEventKind.LineageSplit, FormattableString.Invariant($"{id}|{parent}|{group.Place.City.Value}|{group.Here.Count}|{distance}"), SystemName);
        foreach (var npc in group.Here) Denominating.AtBirth(world, ctx, Denominating.OfLineage(id), npc.Culture.Id, npc.Id.Value);
        return true;
    }

    /// <summary>Frequência do alelo 1 em cada locus, em milésimos.</summary>
    internal static int[] Frequencies(WorldState world, IReadOnlyList<Npc> people)
    {
        var copies = new int[LineageGenes.Loci];
        foreach (var npc in people)
        {
            ulong genome = LineageGenes.Of(world, npc);
            for (int i = 0; i < copies.Length; i++) copies[i] += PowerGenome.Copies(genome, i);
        }
        for (int i = 0; i < copies.Length; i++) copies[i] = copies[i] * 500 / people.Count;
        return copies;
    }

    internal static int Distance(int[] a, int[] b) => a.Zip(b, (x, y) => Math.Abs(x - y)).Sum() / a.Length;
}
