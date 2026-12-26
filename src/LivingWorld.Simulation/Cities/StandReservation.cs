using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities;

/// <summary>#772: no passo fino quem sai para o trabalho escolhe o posto na saída (<see cref="Npc.TravelStand"/>) e a viagem acaba nele: a
/// pessoa anda o trecho da porta do lugar ao canteiro, e o turno começa quando ela chega lá. Antes o posto só era escolhido na chegada à
/// porta, e o corpo saltava até 66 m. A lotação conta o posto guardado (<see cref="BuildingOccupancySystem.CrowdOnGround(WorldState, Dictionary{CellCoord, int})"/>),
/// então dois que vêm juntos não guardam o mesmo. No mapa de região (célula de ~250 m, sem planta) nada é guardado. De hora em hora nada é guardado: a escolha segue na chegada.</summary>
internal static class StandReservation
{
    /// <summary>A lotação do instante, contada uma vez por tick em que alguém sai para o trabalho. Descartável: vale só dentro do tick.</summary>
    private sealed class Scratch
    {
        public long AtMs = -1;
        public readonly Dictionary<CellCoord, int> Crowd = [];
        public readonly Dictionary<CellCoord[], int> Taken = [];
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<WorldState, Scratch> Cache = new();

    /// <summary>Guarda (ou mantém) o posto de quem vai ao trabalho em <paramref name="destination"/>; em qualquer outra ida, devolve o que tinha.</summary>
    internal static void Hold(WorldState world, Npc npc, CellCoord destination)
    {
        if (!world.FineTime || !StreetScale(world) || destination == npc.CurrentLocation || PlaceOf(world, npc, destination) is not var (building, workplace))
        {
            npc.SetTravelStand(null);
            return;
        }

        var stands = WorkStands.StandsOf(world, building, workplace);
        if (npc.TravelStand is { } held && Array.IndexOf(stands, held) >= 0) return;
        npc.SetTravelStand(null);
        var now = Cache.GetValue(world, static _ => new Scratch());
        if (now.AtMs != world.CurrentDate.TotalMilliseconds)
        {
            now.AtMs = world.CurrentDate.TotalMilliseconds;
            now.Taken.Clear();
            BuildingOccupancySystem.CrowdOnGround(world, now.Crowd);
        }

        int from = now.Taken.GetValueOrDefault(stands);
        var picked = WorkStands.Pick(stands, now.Crowd, WorkStands.LimitOf(world, workplace), ref from);
        now.Taken[stands] = from;
        if (picked is not { } stand) return; // sem vaga: vai até o lugar e espera fora, como antes
        now.Crowd[stand] = now.Crowd.GetValueOrDefault(stand) + 1;
        npc.SetTravelStand(stand);
    }

    /// <summary>Onde a ida a <paramref name="destination"/> acaba: no posto guardado, se ela é a ida ao trabalho; senão, no próprio destino.</summary>
    internal static CellCoord EndOf(WorldState world, Npc npc, CellCoord destination) =>
        npc.TravelStand is { } stand && PlaceOf(world, npc, destination) is not null ? stand : destination;

    /// <summary>O posto mais longe que a turma do lugar em <paramref name="destination"/> ocupa: a folga de quem sai de casa para o turno.
    /// Fora do passo fino, ou sem posto, o próprio destino.</summary>
    internal static CellCoord FarthestOf(WorldState world, Npc npc, CellCoord destination)
    {
        if (!world.FineTime || !StreetScale(world) || npc.Employer is not { } id || world.FindWorkplace(id) is not { Building: { } at } workplace
            || workplace.Location != destination || world.FindBuilding(at) is not { Position: not null } building) return destination;
        var stands = WorkStands.StandsOf(world, building, workplace);
        int used = Math.Min(stands.Length, (workplace.Employees.Count + WorkStands.LimitOf(world, workplace) - 1) / WorkStands.LimitOf(world, workplace));
        return used > 0 ? stands[used - 1] : destination;
    }

    /// <summary>O caminho a pé até o posto: contorna os prédios de pé (#653), no desenho, na pose e no tempo (<see cref="WalkMs"/>). Sem volta, a rota.</summary>
    internal static IReadOnlyList<CellCoord> WayTo(WorldState world, IReadOnlyList<CellCoord> path) =>
        Streets.StreetRoutes.AroundBuildings(world, path) is { Count: > 0 } around ? around : path;

    /// <summary>Quanto a pé (ms) de <paramref name="from"/> até o posto <paramref name="stand"/>: a ida de qualquer pessoa, mais a volta nos prédios que a rota cruza.</summary>
    internal static long WalkMs(WorldState world, Npc npc, CellCoord from, CellCoord stand)
    {
        long walk = Emergence.Mobility.TravelMs(world, npc, from, stand, Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, npc));
        return (long)Math.Ceiling(walk * Streets.StreetRoutes.AroundLonger(world, Behavior.Decision.TravelPose.PathOf(world, from, stand)));
    }

    /// <summary>A escala de rua (1,5 m por célula); o mapa de região custa ~170 vezes mais por célula, e o canteiro ficaria a quilômetros da porta.</summary>
    private static bool StreetScale(WorldState world) => world.Map.Cost.Base <= 2 * WorldScale.CellBaseHours;

    /// <summary>A chegada: a pessoa ocupa o posto que guardou, sem refazer a lotação. Se ele deixou de ser posto (uma obra o cobriu), a escolha é a de antes, no começo do turno.</summary>
    internal static void Take(WorldState world, Npc npc, CellCoord destination)
    {
        if (npc.TravelStand is not { } stand) return;
        if (PlaceOf(world, npc, destination) is var (building, workplace) && Array.IndexOf(WorkStands.StandsOf(world, building, workplace), stand) >= 0)
            InteriorEntry.TryStand(world, npc, building.Id, stand);
        npc.SetTravelStand(null);
    }

    private static (Building Building, Workplace Workplace)? PlaceOf(WorldState world, Npc npc, CellCoord destination) =>
        npc is { CurrentAction: ActionType.Travel, TravelPurpose: ActionType.Work, Employer: { } id }
        && world.FindWorkplace(id) is { Building: { } at } workplace && workplace.Location == destination
        && world.FindBuilding(at) is { Position: not null } building ? (building, workplace) : null;
}
