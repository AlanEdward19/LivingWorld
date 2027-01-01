using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.History.Distortion;

/// <summary>O que veio do céu foi vivido por todos e não cita ninguém (#991). Quem o viveu é quem já tinha nascido: morto o último deles, o fato vira relato
/// em cada cidade, e nenhuma lista de gente fica guardada. São poucos fatos num mundo, e só a morte de quem os viveu olha os vivos.</summary>
internal static class SkyWitnesses
{
    private static readonly WorldEventKind[] Kinds = [WorldEventKind.AsteroidImpact, WorldEventKind.GridFailure, WorldEventKind.WorldEnded];

    public static void OnDied(NpcId witness, WorldState world, TickContext ctx)
    {
        foreach (var kind in Kinds)
            foreach (var id in world.HistoryIndex.ByKind(kind))
            {
                if (world.FindFact(id) is not { } fact || world.HistoryIndex.HasReport(id)) continue;
                if (world.FindNpc(witness) is { } dead && dead.BirthDate.TotalHours > fact.Tick) continue; // nasceu depois: não era testemunha
                if (AnyoneLived(world, fact.Tick)) continue;
                foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
                    if (world.HistoryRules.Towns is null || !FactToReportConversionScheduler.IsTold(world, city.Id, id)) FactToReportConversionScheduler.Schedule(world, ctx, id, city.Id);
            }
    }

    private static bool AnyoneLived(WorldState world, long tick)
    {
        foreach (var npc in world.AliveNpcIndex.Alive) // em ordem de chegada: os mais velhos vêm antes, e quase sempre o primeiro basta
            if (npc.IsAlive && npc.BirthDate.TotalHours <= tick) return true;
        return false;
    }
}
