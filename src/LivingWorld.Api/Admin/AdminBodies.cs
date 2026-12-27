using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Admin;

/// <summary>Um corpo onde o motor o tem: células com a fração, a ação do instante e se está dentro de um prédio.</summary>
public sealed record AdminBody(long Id, double X, double Y, string Action, bool Inside);

/// <summary>#615: resposta de <c>GET /admin/bodies</c>: a posição de cada vivo no instante do mundo, pela mesma conta do alcance do golpe
/// (<see cref="PlayerCombat"/>). O passo <c>bodies</c> do cliente mede com ela a distância entre a tela e o motor.</summary>
public sealed record AdminBodies(long AtMs, IReadOnlyList<AdminBody> Bodies)
{
    public static AdminBodies Of(WorldState world)
    {
        var bodies = new List<AdminBody>(world.AliveNpcIndex.Alive.Count);
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            var (x, y) = PlayerCombat.Where(world, npc);
            bodies.Add(new AdminBody(npc.Id.Value, x, y, npc.CurrentAction?.ToString() ?? "", PlayerGround.InsideBuilding(world, npc) is not null));
        }
        return new AdminBodies(world.CurrentDate.TotalMilliseconds, bodies);
    }
}
