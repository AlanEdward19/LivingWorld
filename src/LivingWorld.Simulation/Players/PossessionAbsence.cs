using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#1085: a falta que se nota. Quem está, acordado, onde a pessoa devia estar àquela hora (o posto no turno, a casa no resto do dia) repara que ela não veio.</summary>
internal static class PossessionAbsence
{
    /// <summary>Quanto quem divide o posto conhece o costume de quem falta, mesmo sem laço de amizade.</summary>
    private const double Workmate = 0.5;

    /// <summary>Quanto o colega que está no serviço repara no que o outro faz ali (0 = não divide o posto, ou não está nele).</summary>
    internal static double AtTheSamePost(Npc other, Npc body) =>
        other.Employer is { } post && body.Employer == post && other.CurrentAction == ActionType.Work ? Workmate : 0;

    /// <summary>Quanto <paramref name="other"/> dá pela falta de <paramref name="body"/>, que devia estar em <paramref name="usual"/> (0 = não nota).</summary>
    internal static double Misses(WorldState world, Npc other, Npc body, ActionType usual, bool together)
    {
        if (other.CurrentAction == ActionType.Sleep || other.IsAway) return 0;
        if (usual == ActionType.Work)
            return body.Employer is { } post && other.Employer == post && other.CurrentAction == ActionType.Work && world.FindWorkplace(post) is { } place && !At(world, body, place.Location, place.Building?.Value)
                ? Workmate : 0;
        if (!together || usual is ActionType.Socialize or ActionType.Travel || body.Household is not { } id || world.FindHousehold(id) is not { IsHomeless: false } home) return 0;
        long? house = PlayerGround.BuildingIdAt(world, home.Location);
        return At(world, other, home.Location, house) && !At(world, body, home.Location, house) ? 1 : 0;
    }

    /// <summary>Dorme em casa: ao acordar dá pela cama vazia ou por quem não pregou o olho.</summary>
    internal static bool SleepsAtHome(WorldState world, Npc other) => other.CurrentAction == ActionType.Sleep && !other.IsAway
        && other.Household is { } id && world.FindHousehold(id) is { IsHomeless: false } home && At(world, other, home.Location, PlayerGround.BuildingIdAt(world, home.Location));

    private static bool At(WorldState world, Npc npc, LivingWorld.Domain.Geography.CellCoord cell, long? building) =>
        npc.CurrentLocation == cell || building is not null && PlayerGround.InsideBuilding(world, npc) == building;
}
