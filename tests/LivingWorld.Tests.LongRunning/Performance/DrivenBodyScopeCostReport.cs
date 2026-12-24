using System.Diagnostics;
using System.Globalization;
using System.Text;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Tests.Shared.Performance;

namespace LivingWorld.Tests.LongRunning.Performance;

/// <summary>#956, sob demanda (não é gate): quanto custa montar o retrato da cidade e o do mundo, por quadro, sem jogador e com corpos conduzidos.
/// <c>LW_SCOPE_COST_OUT=arquivo bash scripts/test.sh --project longrunning --filter DrivenBodyScopeCostReport</c> escreve uma linha por caso
/// (caso, retrato, pessoas, µs, KB). Não usa nada que só exista na #956: o mesmo arquivo compila na base, para comparar duas árvores em
/// processos alternados. <c>LW_SCOPE_COST_POP</c>, <c>LW_SCOPE_COST_HOURS</c> e <c>LW_SCOPE_COST_REPS</c> ajustam o tamanho.</summary>
[Collection(ScalePerformanceCollection.Name)]
[Trait("Category", "Scenario")]
[Trait("Category", "Measure")]
[Trait("Category", "Report")]
public sealed class DrivenBodyScopeCostReport
{
    /// <summary>Um caso: quantos corpos conduzidos e a que distância da borda da cidade, e quanta gente sem jogador perto deles.</summary>
    private sealed record Case(string Name, int Bodies, int BodyAway, int Crowd, int CrowdAway);

    private static readonly Case[] Cases =
    [
        new("sem-jogador", 0, 0, 0, 0),
        new("1-corpo-borda", 1, 3, 0, 0),
        new("6-corpos-borda", 6, 3, 0, 0),
        new("6-corpos-e-100-fora", 6, 3, 100, 6), // a cidade ganha os 100 que estão fora do limite, ao lado dos corpos
        new("6-corpos-campo-100-dentro", 6, 20, 100, -3), // o mundo ganha os 100 de dentro do limite, ao alcance de quem está no campo
    ];

    private static int Read(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) && value > 0 ? value : fallback;

    [Fact]
    public void Report()
    {
        int population = Read("LW_SCOPE_COST_POP", 500), hours = Read("LW_SCOPE_COST_HOURS", 24), reps = Read("LW_SCOPE_COST_REPS", 20);
        var (world, clock) = ScaleScenarioFixture.CreateWorld(42, population);
        VisualScope[] scopes = [new(VisualScopeKind.City, world.ActiveCities().First().Id.ToString()), new(VisualScopeKind.World, "")];
        var previous = new ScopeProjectionFrame?[Cases.Length, scopes.Length];
        var micros = new double[Cases.Length, scopes.Length];
        var bytes = new double[Cases.Length, scopes.Length];
        var people = new double[Cases.Length, scopes.Length];
        for (int t = 0; t < 48; t++) clock.Tick(world);

        const int warmup = 4; // as primeiras horas só aquecem o JIT
        var watch = new Stopwatch();
        for (int hour = 0; hour < warmup + hours; hour++)
        {
            clock.Tick(world);
            for (int c = 0; c < Cases.Length; c++)
            {
                var undo = Place(world, scopes[0], Cases[c]);
                for (int s = 0; s < scopes.Length; s++)
                {
                    double fastest = double.MaxValue; // o mais rápido das repetições: o que os outros processos da máquina não atrasaram
                    long allocated = 0;
                    ScopeProjectionFrame? frame = null;
                    int shown = 0;
                    for (int r = 0; r < reps; r++)
                    {
                        long before = GC.GetAllocatedBytesForCurrentThread();
                        watch.Restart();
                        frame = new ScopeProjectionFrame(world, previous: previous[c, s]); // como o laço: com a leitura da hora anterior
                        shown = LivingScopeProjector.Build(frame, scopes[s]).Npcs.Count;
                        watch.Stop();
                        allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                        fastest = Math.Min(fastest, watch.Elapsed.TotalMicroseconds);
                    }
                    previous[c, s] = frame;
                    if (hour < warmup) continue;
                    micros[c, s] += fastest / hours;
                    bytes[c, s] += (double)allocated / hours;
                    people[c, s] += (double)shown / hours;
                }
                undo();
            }
        }

        var text = new StringBuilder();
        for (int c = 0; c < Cases.Length; c++)
            for (int s = 0; s < scopes.Length; s++)
                text.Append(CultureInfo.InvariantCulture, $"{Cases[c].Name} {scopes[s].Kind} {people[c, s]:F1} {micros[c, s]:F1} {bytes[c, s] / 1024:F2}\n");
        File.WriteAllText(Environment.GetEnvironmentVariable("LW_SCOPE_COST_OUT") ?? Path.Combine(Path.GetTempPath(), "lw-driven-scope-cost.txt"), text.ToString());
        Assert.True(people[0, 0] > 0);
    }

    /// <summary>Põe os corpos e a gente do caso no lugar e devolve como desfazer: a hora seguinte anda igual em todos os casos e nas duas árvores.</summary>
    private static Action Place(WorldState world, VisualScope city, Case @case)
    {
        var bounds = new ScopeProjectionFrame(world).CityBounds[world.ActiveCities().First().Id];
        var chosen = LivingScopeProjector.Build(world, city).Npcs.OrderBy(n => n.Id.Value).Take(@case.Bodies + @case.Crowd).Select(n => world.FindNpc(n.Id)!).ToList();
        var homes = chosen.Select(n => n.CurrentLocation).ToList();
        for (int i = 0; i < chosen.Count; i++)
        {
            bool body = i < @case.Bodies;
            if (body) Assert.True(chosen[i].Incarnate($"p-{i}").IsSuccess);
            int spread = body ? i * 2 : i % 12;
            chosen[i].MoveTo(new CellCoord(bounds.Origin.X + bounds.Width - 1 + (body ? @case.BodyAway : @case.CrowdAway), bounds.Origin.Y + bounds.Height / 2 + spread), world.CurrentDate.TotalHours);
        }
        return () =>
        {
            for (int i = 0; i < chosen.Count; i++)
            {
                if (i < @case.Bodies) chosen[i].ReleaseController();
                chosen[i].MoveTo(homes[i], world.CurrentDate.TotalHours);
            }
        };
    }
}
