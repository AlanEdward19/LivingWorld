using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#660 (AD-418): na Vila do menu, de manhã a 1× em passo fino (Δ 2 s), cada perna de ida é desenhada pela rota do motor
/// (<see cref="StreetRoutes.PathOf"/>, a mesma da API e da pose de quem viaja) no tempo da perna. O passo que a tela mostra é o
/// comprimento dessa rota sobre esse tempo: tem de ser passo de gente.</summary>
public class WalkPace660WorldTests
{
    /// <summary>Controle: com a escada de 4 vizinhos de antes (dx + dy passos retos no tempo da hipotenusa), 6% das pernas saíam acima de
    /// 1,6 m/s e até 2,45 m/s (a diagonal de 12 m desenhada como 17 m).</summary>
    [Fact]
    public void Every_walking_leg_of_the_village_morning_is_drawn_at_a_human_pace()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        clock.Run(world, 24);
        while (world.CurrentDate.Hour != 8) clock.Run(world, 1);
        const int delta = 2000;
        var seen = new HashSet<(long, long)>();
        var paces = new List<double>();
        for (long t = 0; t < 3600L * 1000 / delta; t++)
        {
            clock.Run(world, 1, delta);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is not { } to || to == npc.CurrentLocation
                    || npc.TravelLegEndMs <= npc.ActionStartedAtMs || !seen.Add((npc.Id.Value, npc.TravelLegEndMs)))
                    continue;
                var path = StreetRoutes.PathOf(world, npc.CurrentLocation, to);
                double cells = 0;
                for (int i = 1; i < path.Count; i++)
                    cells += Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
                paces.Add(cells * WorldScale.CellMeters / ((npc.TravelLegEndMs - npc.ActionStartedAtMs) / 1000.0));
            }
        }
        Assert.True(paces.Count > 200, $"a manhã da Vila tem idas: {paces.Count}");
        paces.Sort();
        double p95 = paces[(int)(paces.Count * 0.95)];
        int brisk = paces.Count(p => p > 1.75); // o passo largo do jogador na rua calçada (PlayerWalk: 1,4 m/s com o piso de 0,8)
        Assert.True(paces.Count(p => p > 3.0) == 0, $"ninguém corre andando: o maior passo é {paces[^1]:F2} m/s");
        Assert.True(brisk * 100 < paces.Count, $"acima do passo largo (1,75 m/s): {brisk} de {paces.Count} pernas; p95 {p95:F2}, máx {paces[^1]:F2}");
        Assert.True(p95 <= 1.6, $"p95 do passo desenhado {p95:F2} m/s (andar é 1,2–1,6)");
    }
}
