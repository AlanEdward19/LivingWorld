using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Tests.Unit.Observation;

/// <summary>Issue #143: os dois mundos de mentira que cercam a faixa do mundo real. No ocioso, ninguém faz nada, ninguém se conhece e nada
/// acontece; no de ruído, cada hora, laço, motivo, mês e ano sai ao acaso.</summary>
internal static class SyntheticVillages
{
    private const int People = 30, Days = LivelinessObserver.WindowDays, Years = 10, Dimensions = 5;
    private static readonly int Actions = Enum.GetValues<ActionType>().Length;

    public static IReadOnlyDictionary<string, double> Idle() => Build(
        hour: () => 1 + (int)ActionType.Idle, bonds: 0, motive: () => DecisionMotive.Routine, eventsPerPersonMonth: 0, state: _ => 0);

    public static IReadOnlyDictionary<string, double> Noise()
    {
        var random = new Random(143);
        return Build(
            hour: () => 1 + random.Next(Actions), bonds: People - 1, motive: () => (DecisionMotive)random.Next(Enum.GetValues<DecisionMotive>().Length),
            eventsPerPersonMonth: 1, state: dimension => random.Next(dimension == 0 ? 4 : 2)); // o ofício tem várias opções; os outros são sim ou não
    }

    private static SortedDictionary<string, double> Build(
        Func<int> hour, int bonds, Func<DecisionMotive> motive, int eventsPerPersonMonth, Func<int, long> state)
    {
        var tally = new LivelinessTally(Actions, 24);
        for (int day = 0; day < Days; day++)
        {
            var people = Enumerable.Range(1, People).Select(id => new PersonDay(id, 1, Enumerable.Range(0, 24).Select(_ => (byte)hour()).ToArray())).ToList();
            tally.AddDay(day, people);
            foreach (byte did in people.SelectMany(p => p.Hours)) tally.AddHealthyHour(did == 1 + (int)ActionType.Idle); // ninguém de cama nem de luto
        }
        for (int i = 0; i < People; i++) tally.AddNetwork(bonds, bonds);
        for (int i = 0; i < 1000; i++) tally.AddMotive(motive(), 1);
        tally.AddPersonYears(People * Years);
        for (int i = 0; i < People * Years * 12 * eventsPerPersonMonth; i++) tally.AddMark((LifeMark)(i % Enum.GetValues<LifeMark>().Length));
        tally.AddLives(Enumerable.Range(1, People).Select(id => (IReadOnlyList<LifeYear>)Enumerable.Range(0, Years)
            .Select(_ => new LifeYear(id, Enumerable.Range(0, Dimensions).Select(state).ToList())).ToList()).ToList());
        return tally.Compute();
    }
}
