using System.Globalization;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Health;

/// <summary>Um dos dois futuros do "e se": quantos vivos no fim, mortes de doença e casos e mortes da doença solta.</summary>
public sealed record DiseaseFuture(int Alive, int DiseaseDeaths, int Cases, int Deaths, int SickNow);

/// <summary>"E se esta doença chegasse?": o mesmo mundo sem ela (<see cref="Without"/>) e com ela (<see cref="With"/>).</summary>
public sealed record DiseaseWhatIfResult(int Days, DiseaseIntroduced Introduced, DiseaseFuture Without, DiseaseFuture With);

/// <summary>"E se" de doença (#166), no molde do ADR-0026: roda duas cópias do mundo com as mesmas regras e a mesma semente, uma com
/// a intervenção. O mundo original não é tocado: só se lê o retrato dele.</summary>
public static class DiseaseWhatIf
{
    public const int MaxDays = 360;

    /// <summary>Tira o retrato (<see cref="WorldSnapshot.Serialize"/>) antes: assim quem chama segura o mundo só durante o retrato.</summary>
    public static Result<DiseaseWhatIfResult> Run(string snapshot, DiseaseIntroduction request, int days)
    {
        if (days is < 1 or > MaxDays) return Result<DiseaseWhatIfResult>.Fail($"days: entre 1 e {MaxDays}");
        var treated = WorldSnapshot.Deserialize(snapshot);
        var sink = new Tally();
        var introduced = DiseaseIntroductions.Apply(treated, new TickContext(treated, treated.Rng, treated.Scheduler, sink), request);
        if (!introduced.IsSuccess) return Result<DiseaseWhatIfResult>.Fail(introduced.Error!);
        int disease = introduced.Value!.DiseaseId;

        var control = WorldSnapshot.Deserialize(snapshot);
        var without = Advance(control, new Tally(), disease, days);
        // a doença feita à mão não existe no controle: se uma mutação de lá pegou o mesmo número, os casos são de outra
        if (request.Profile is not null) without = without with { Cases = 0, Deaths = 0, SickNow = 0 };
        var with = Advance(treated, sink, disease, days);
        return Result<DiseaseWhatIfResult>.Ok(new DiseaseWhatIfResult(days, introduced.Value, without, with));
    }

    private static DiseaseFuture Advance(WorldState world, Tally tally, int disease, int days)
    {
        // sistemas novos: os do relógio do mundo vivo guardam rascunho entre ticks e não podem servir a dois mundos
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: world.Extraordinary), sink: tally);
        var seen = new HashSet<(long, long)>();
        for (int day = 0; day < days; day++)
        {
            Count(world, disease, seen);
            clock.Run(world, world.Calendar.HoursPerDay);
        }

        Count(world, disease, seen);
        int sick = 0;
        foreach (var infection in world.Infections) if (infection.Disease == disease) sick++;
        return new DiseaseFuture(world.AliveNpcIndex.Alive.Count, tally.Deaths, seen.Count, tally.Of(disease), sick);
    }

    private static void Count(WorldState world, int disease, HashSet<(long, long)> seen)
    {
        foreach (var infection in world.Infections)
            if (infection.Disease == disease) seen.Add((infection.Npc.Value, infection.InfectedTick));
    }

    private sealed class Tally : IWorldEventSink
    {
        private readonly Dictionary<int, int> _byDisease = [];

        public int Deaths { get; private set; }
        public int Of(int disease) => _byDisease.GetValueOrDefault(disease);

        public void Record(WorldEvent evt)
        {
            // a morte por doença tem dois eventos: este, do surto, leva "pessoa|doença"
            if (evt.Kind != WorldEventKind.Disease || evt.SourceSystem != OutbreakSystem.SystemName) return;
            var parts = evt.Payload.Split('|');
            if (parts.Length < 2 || !int.TryParse(parts[1], CultureInfo.InvariantCulture, out int disease)) return;
            Deaths++;
            _byDisease[disease] = Of(disease) + 1;
        }
    }
}
