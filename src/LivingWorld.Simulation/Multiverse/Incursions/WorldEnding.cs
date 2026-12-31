using System.Globalization;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>O lado de um mundo quando ele acaba: quem escapa, quem não. Tudo sai de um sorteio por família, com a chave da incursão: refazer a conta dá o mesmo.</summary>
public static class WorldEnding
{
    /// <summary>O personagem de um jogador que esperava fora do mundo por ele volta a si, para sair com a família: a partida dele não acaba com o universo.</summary>
    public static void Recall(WorldState world, TickContext ctx)
    {
        foreach (var npc in world.Npcs.Where(n => n is { IsAway: true, DeathDate: null, PlayerCharacterOf: not null } && world.Multiverse?.IsAbsent(n.Id) != true).ToArray())
            PlayerCommands.Rejoin(world, ctx, npc);
    }

    /// <summary>As famílias que chegam ao outro mundo: as sorteadas (com alguém onde os mundos se tocam há duas chances: a passagem está ali) e a do corpo de um jogador (que nunca fica).</summary>
    public static IReadOnlyList<IReadOnlyList<Npc>> Escapees(WorldState world, TickContext ctx, WorldIncursion? rift, string incursionId, double escape)
    {
        int radius = rift?.Stages[^1].Radius ?? 0;
        return [.. Crossing.Families(world, ctx).Where(family =>
            escape >= 1
            || family.Any(n => n.ControllerId is not null || n.PlayerCharacterOf is not null)
            || ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"multiverse-escape-{incursionId}-{family[0].Household?.Value ?? -family[0].Id.Value}")).NextDouble()
                < (radius > 0 && family.Any(n => rift!.Covers(n.CurrentLocation, radius)) ? 1 - (1 - escape) * (1 - escape) : escape))];
    }

    /// <summary>Ninguém mais sai: os que ficaram morrem com o mundo, cada morte com a causa. Devolve quantos.</summary>
    public static int Finish(WorldState world, TickContext ctx, string incursionId, IncursionOutcomeRule outcome)
    {
        ctx.LogEvent(WorldEventKind.WorldEnded, $"{incursionId}|{outcome.Kind}", IncursionSystem.SystemName);
        int dead = 0;
        foreach (var npc in world.AliveNpcIndex.Alive.ToList())
        {
            if (!npc.IsAlive) continue;
            NpcDeath.Apply(world, ctx, npc, WorldEventKind.Death, "incursao");
            dead++;
        }
        world.SetBurials(null); world.SetGraves(null); world.SetLyingDead(null); // o chão em que cairiam acabou com o mundo (#1188)
        return dead;
    }

    /// <summary>A moeda que existe neste mundo: bolsos, oficinas, cidades e o capital guardado nas obras.</summary>
    public static long Coin(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount)
        + world.Cities.Sum(c => c.Treasury.Amount) + (world.Ground?.Builds.Sum(b => b.Escrow) ?? 0);

    /// <summary>Os bens guardados neste mundo, em unidades: despensas, oficinas, celeiros, o que se carrega da casa e o que está no chão.</summary>
    public static long Goods(WorldState world)
    {
        var known = world.Workplaces.SelectMany(w => w.Stock.Keys).Concat(world.Households.SelectMany(h => h.Stock.Keys)).Select(r => r.Id).Concat(world.CropBatches.Select(c => c.CropResourceId)).ToHashSet();
        return world.Workplaces.Sum(w => w.Stock.Values.Sum()) + world.Households.Sum(h => h.Stock.Values.Sum()) + world.CropBatches.Sum(c => c.Barn + c.SeedReserve)
            + (world.Invention is { } things ? known.Sum(id => things.CarriedTotal(id) + things.GroundTotal(id)) : 0);
    }
}
