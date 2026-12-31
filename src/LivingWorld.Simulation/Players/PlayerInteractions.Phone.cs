using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Phones;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

// Parte de PlayerInteractions: o celular (#1366). Não depende de lugar: a validação é toda de PhoneWork.
public static partial class PlayerInteractions
{
    private static Result<InteractionResult> PhoneInteract(WorldState world, TickContext ctx, Npc npc, long id, string verb)
    {
        var done = PhoneWork.Do(world, ctx, npc, verb);
        return done.IsSuccess ? Result<InteractionResult>.Ok(new InteractionResult(PhoneWork.Kind, id, verb, 0, 0, done.Value.Outcome, done.Value.Text)) : Fail(done.Error!);
    }
}
