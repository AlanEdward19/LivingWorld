using LivingWorld.Domain.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Integration.Cities;

/// <summary>#607, o aceite: na Vila (cidade-media) em passo fino, por dois dias depois de semanas de hora em hora (gente com sono, fome e sede já urgentes), ninguém fica "em viagem" com a perna vencida: quem chega
/// é decidido no passo da chegada. Vale para a necessidade já urgente, para quem já viajava quando o passo ficou fino, para quem mudou de motivo no caminho e para a ida ao lugar onde a pessoa já está.
/// Antes, paradas: 68 de 14795 idas na 4242, 78 de 11975 na 11, 24 de 8688 na 2 e 26 de 7281 na 7 (a pior por 4 h 27).</summary>
[Trait("Category", "Scenario")]
public class ArrivalWake607Tests
{
    private const int StepMs = 2000;

    [Theory]
    [InlineData(4242UL, 120)]
    [InlineData(2UL, 10)]
    [InlineData(7UL, 10)]
    [InlineData(11UL, 60)]
    public void Nobody_stands_at_the_end_of_the_leg(ulong seed, int daysBefore)
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", seed);
        clock.Run(world, 24 * daysBefore);
        while (world.CurrentDate.Hour != 0) clock.Run(world, 1);
        var trips = new HashSet<(long, long)>();
        var overdue = new Dictionary<(long, long), int>(); // passos vistos depois do fim da perna
        for (int s = 0; s < 48 * 3600 / (StepMs / 1000); s++)
        {
            clock.Run(world, 1, StepMs);
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                if (npc.CurrentAction != ActionType.Travel || npc.TravelLegTo is null) continue;
                var trip = (npc.Id.Value, npc.ActionStartedAtMs);
                trips.Add(trip);
                if (now - npc.TravelLegEndMs > StepMs) overdue[trip] = overdue.GetValueOrDefault(trip) + 1;
            }
        }

        Assert.True(trips.Count > 5000, $"só {trips.Count} idas para medir");
        int worst = overdue.Count == 0 ? 0 : overdue.Values.Max();
        Assert.True(worst <= 1, $"{overdue.Values.Count(n => n > 1)} de {trips.Count} idas paradas no fim da perna, a pior por {worst * StepMs / 60_000} min"); // 1: o passo em que o motivo mudou no caminho
    }

    /// <summary>#151: quem conduz a mudança de cidade chega antes de a passada da hora cheia concluir a mudança. Nesse meio-tempo todo destino é o da mudança, onde a pessoa já está: quem quer ir trabalhar espera ali,
    /// em vez de ficar "em viagem" parada até o próximo despertar.</summary>
    [Fact]
    public void Who_reaches_the_new_city_before_the_move_is_done_waits_there()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 7);
        clock.Run(world, 24 * 10);
        while (world.CurrentDate.Hour != 9) clock.Run(world, 1);
        clock.Run(world, 1, StepMs);
        var movers = new List<LivingWorld.Domain.Population.Npc>();
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (npc.CurrentAction != ActionType.Work || npc.Employer is not { } work || npc.Household is not { } home || world.FindCity(npc.City) is not { } city) continue;
            if (world.FindWorkplace(work)!.Location == city.Location || movers.Any(m => m.Household == home)) continue;
            world.FindHousehold(home)!.BeginRelocation(city.Id);
            npc.MoveTo(city.Location, world.CurrentDate.TotalHours);
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
            world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + StepMs);
            movers.Add(npc);
        }
        Assert.True(movers.Count >= 5, $"só {movers.Count} de mudança");

        for (int s = 0; s < 1000; s++) // antes da hora cheia, que conclui a mudança
        {
            clock.Run(world, 1, StepMs);
            Assert.All(movers, npc => Assert.False(npc.CurrentAction == ActionType.Travel && world.FindCity(npc.City)!.Location == npc.CurrentLocation
                && (npc.TravelLegTo is null || npc.TravelLegTo == npc.CurrentLocation), $"{npc.Id.Value} em viagem para {npc.TravelPurpose} sem sair do lugar"));
        }
        while (world.CurrentDate.Hour != 11) clock.Run(world, 1, StepMs);
        Assert.Contains(movers, npc => npc.CurrentAction == ActionType.Work); // concluída a mudança, o dia segue
    }
}
