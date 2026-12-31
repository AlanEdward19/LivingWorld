using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>#853: o que estava no bolso dimensional de quem deixou de ter como abri-lo (perdeu o poder ou morreu). Volta para a despensa da casa da pessoa; sem casa, vai para o
/// estoque da cidade onde ela vive; sem nenhuma das duas, perde-se, e o registro diz. O destino é sempre um fato, com a perda do poder ou a morte por causa.</summary>
internal static class PocketReturn
{
    private const string Home = "casa", City = "cidade", Lost = "perdido";

    /// <summary>Algum poder destes (nos efeitos, num estágio ou numa forma) ainda abre o bolso?</summary>
    internal static bool Opens(WorldState world, IReadOnlyList<string> powerIds)
    {
        foreach (string id in powerIds)
            if (PowerEffects.Find(world, id) is { } power
                && (power.Effects.Any(Token) || power.Stages?.Any(s => s.EffectTokens.Any(Token)) == true || power.Forms?.Any(f => f.Effects.Any(Token)) == true)) return true;
        return false;

        static bool Token(string effect) => effect.StartsWith(DimensionMechanic.PocketStoreToken, StringComparison.Ordinal);
    }

    /// <summary>Esvazia o bolso e devolve, por recurso, o que dizer do destino; nulo se não havia nada guardado. Quem chama registra (<see cref="Log"/>) quando tiver a causa.</summary>
    internal static List<(string Where, string Place, int Resource, long Units)>? Empty(WorldState world, Npc npc)
    {
        if (world.CarrierOf(npc.Id) is not { DimensionalPocket: { Count: > 0 } pocket } carrier) return null;
        world.UpsertExtraordinaryCarrier(carrier with { DimensionalPocket = null });
        var home = npc.Household is { } id ? world.FindHousehold(id) : null;
        var city = home is null ? world.FindCity(npc.City) : null;
        var told = new List<(string, string, int, long)>();
        foreach (var kept in pocket.OrderBy(k => k.ResourceId))
        {
            var resource = new ResourceType(kept.ResourceId);
            if (home is not null) home.Deposit(resource, kept.Quantity);
            else if (city is not null) city.DepositStock(resource, kept.Quantity);
            else world.RecordResourceConsumed(resource, kept.Quantity);
            var (where, place) = home is not null ? (Home, $"{home.Id.Value}") : city is not null ? (City, $"{city.Id.Value}") : (Lost, "");
            told.Add((where, place, kept.ResourceId, kept.Quantity));
        }
        return told;
    }

    internal static void Log(TickContext ctx, Npc npc, List<(string Where, string Place, int Resource, long Units)>? told, long cause)
    {
        foreach (var (where, place, resource, units) in told ?? [])
            ctx.LogEvent(WorldEventKind.ExtraordinaryEffectApplied, $"{npc.Id.Value}|{DimensionMechanic.PocketStoreToken}|{where}|{place}|{resource}|{units}", ExtraordinaryStateSystem.SystemName, cause);
    }
}
