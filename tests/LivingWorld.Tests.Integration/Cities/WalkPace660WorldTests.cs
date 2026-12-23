using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#660 (AD-418): na Vila do menu, de manhã a 1× em passo fino (Δ 2 s), cada perna de ida é desenhada pela rota do motor
/// (<see cref="StreetRoutes.PathOf"/>, a mesma da API e da pose de quem viaja) no tempo da perna. O passo que a tela mostra é o
/// comprimento dessa rota sobre esse tempo: tem de ser passo de gente.</summary>
public class WalkPace660WorldTests(Xunit.Abstractions.ITestOutputHelper output)
{
    /// <summary>Controle: com a escada de 4 vizinhos de antes (dx + dy passos retos no tempo da hipotenusa, a diagonal de 12 m desenhada
    /// como 17 m) e com o chão de dentro do lote fora do tempo da ida (da porta da roça até o posto, 10–20 células desenhadas e não
    /// contadas, #664), o p95 era 1,96 m/s e a maior 3,4 m/s.</summary>
    [Fact]
    public void Every_walking_leg_of_the_village_morning_is_drawn_at_a_human_pace()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 8) clock.Run(world, 1);
        const int delta = 2000;
        var seen = new HashSet<(long, long)>();
        var paces = new List<double>();
        var at = new Dictionary<long, CellCoord>(); // a sonda da #660: onde o motor diz que cada pessoa está, tick a tick
        int moves = 0, fast = 0;
        double fastest = 0;
        for (long t = 0; t < 3600L * 1000 / delta; t++)
        {
            clock.Run(world, 1, delta);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                var here = TravelPose.CellAt(world, npc, world.CurrentDate.TotalMilliseconds);
                if (at.TryGetValue(npc.Id.Value, out var was) && was != here)
                {
                    double mps = Math.Sqrt(Math.Pow(here.X - was.X, 2) + Math.Pow(here.Y - was.Y, 2)) * WorldScale.CellMeters / (delta / 1000.0);
                    moves++;
                    if (mps > 3) fast++;
                    fastest = Math.Max(fastest, mps);
                }
                at[npc.Id.Value] = here;
                if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to || to == npc.CurrentLocation
                    || npc.TravelLegEndMs <= npc.ActionStartedAtMs || !seen.Add((npc.Id.Value, npc.TravelLegEndMs)))
                    continue;
                var path = StreetRoutes.PathOf(world, npc.CurrentLocation, to, TravelPose.HourlyLeg(npc));
                double cells = 0;
                for (int i = 1; i < path.Count; i++)
                    cells += Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
                paces.Add(cells * WorldScale.CellMeters / ((npc.TravelLegEndMs - npc.ActionStartedAtMs) / 1000.0));
            }
        }
        Assert.True(moves > 1000 && fast < moves * 0.01, $"acima de 3 m/s entre dois ticks: {fast} de {moves} mudanças de célula; máx {fastest:F1} m/s");
        Assert.True(paces.Count > 200, $"a manhã da Vila tem idas: {paces.Count}");
        paces.Sort();
        double p95 = paces[(int)(paces.Count * 0.95)], p50 = paces[paces.Count / 2];
        int brisk = paces.Count(p => p > 1.75);
        Assert.True(brisk == 0, $"acima do passo largo (1,75 m/s, o teto do jogador na rua calçada): {brisk} de {paces.Count} pernas; máx {paces[^1]:F2}");
        Assert.True(p95 <= 1.6, $"p95 do passo desenhado {p95:F2} m/s, p50 {p50:F2} (andar é 1,2–1,6)");
        output.WriteLine($"pernas={paces.Count} p50={p50:F2} p95={p95:F2} máx={paces[^1]:F2}; mudanças={moves} acima de 3 m/s={fast} máx={fastest:F2}");
    }
}
