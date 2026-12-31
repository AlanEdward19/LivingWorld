using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Observation;

/// <summary>#184: quanto se anda de casa ao trabalho, pela rota que o motor usa, para comparar traçados e réguas de custo. Só lê o mundo.</summary>
public static class CommuteReport
{
    /// <summary>Minutos de ida, em média, de quem tem casa e emprego, e quantas pessoas entram na conta.</summary>
    public static (double MeanMinutes, int People) Measure(WorldState world)
    {
        double hours = 0;
        int people = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Employer is not { } employer || world.FindWorkplace(employer) is not { } work) continue;
            if (npc.Household is not { } home || world.FindHousehold(home) is not { } house) continue;
            hours += StreetRoutes.CostOf(world, house.Location, work.Location).Cost;
            people++;
        }

        return (people == 0 ? 0 : hours * 60 / people, people);
    }
}
