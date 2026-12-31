using System.Runtime.CompilerServices;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Cities;

/// <summary>#1369: o lugar de cada empregado na mobília do trabalho (a mesa da redação, o balcão, o fogão da cozinha), em qualquer andar: a peça do catálogo com <c>post</c>. Cada um
/// tem o seu, sempre o mesmo, pela ordem dos empregados; quem sobra fica nos postos de sempre (<see cref="WorkStands"/>). Só lê o mundo; sem peça com <c>post</c>, nada muda.</summary>
public static class WorkPosts
{
    /// <summary>Um lugar: andar, célula da planta, peça (id no catálogo e índice na mobília) e o uso dela.</summary>
    public readonly record struct Spot(int Floor, CellCoord Cell, string Object, string Use, int Piece);

    private static readonly ConditionalWeakTable<IReadOnlyList<HomePiece>, Spot[]> Known = new();

    public static Spot[] Of(WorldState world, Building building)
    {
        if (world.ObjectCatalog is not { HasPosts: true } catalog) return [];
        var pieces = HomeFurniture.Of(building, catalog);
        if (Known.TryGetValue(pieces, out var spots)) return spots;
        var found = new List<Spot>();
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is not { } at || catalog.Find(pieces[i].Id) is not { Post: { } post } descriptor) continue;
            found.Add(new Spot(at.Floor, FurnitureBody.Of(descriptor, at.Cell, at.Facing).At(post.I, post.J), descriptor.Id, post.Use, i));
        }

        spots = [.. found.OrderBy(s => s.Floor).ThenBy(s => s.Piece)];
        Known.AddOrUpdate(pieces, spots);
        return spots;
    }

    /// <summary>O lugar deste empregado, ou nulo (sem mobília de trabalho, ou gente demais).</summary>
    public static Spot? For(WorldState world, Npc npc, Building building, Workplace workplace)
    {
        if (world.ObjectCatalog is not { HasPosts: true } || WorkStands.IsField(workplace)) return null;
        var spots = Of(world, building);
        if (spots.Length == 0) return null;
        int rank = 0;
        foreach (var other in workplace.Employees)
            if (other.Value < npc.Id.Value) rank++;
        return rank < spots.Length ? spots[rank] : null;
    }

    /// <summary>O lugar em que a pessoa trabalha agora neste prédio, para quem desenha.</summary>
    public static Spot? At(WorldState world, Building building, Npc npc) =>
        npc.CurrentAction == ActionType.Work && npc.Interior is { } inside && inside.Building == building.Id
        && npc.Employer is { } employer && world.FindWorkplace(employer) is { } workplace && workplace.Building == building.Id
        && For(world, npc, building, workplace) is { } spot && spot.Floor == inside.Floor.Value && spot.Cell == inside.LocalCell ? spot : null;

    internal static bool Seat(WorldState world, Npc npc, Building building, Workplace workplace) =>
        For(world, npc, building, workplace) is { } spot && InteriorEntry.TryEnter(world, npc, building.Id, new FloorLevel(spot.Floor), spot.Cell).IsSuccess;
}
