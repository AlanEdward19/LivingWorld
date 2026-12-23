using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#210: o ponto único por onde um perigo (o incêndio de hoje, o desastre de amanhã) solta quem está preso num lugar, antes de o tirar
/// dali. Toda prisão que recoloca o corpo na célula a cada hora (o cativeiro; a custódia da justiça, #165) entra aqui: sem isso o corpo volta
/// para dentro do prédio em chamas.</summary>
internal static class HeldBody
{
    internal static void Release(WorldState world, TickContext ctx, Npc npc) => Kidnapping.FreedByFire(world, ctx, npc);
}
