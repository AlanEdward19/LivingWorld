using System.Runtime.CompilerServices;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#908: o corpo mora num quarto de pensão: em que prédio, o aluguel de hoje e a frase que o cliente mostra.</summary>
public sealed record BodyLodgingView(long BuildingId, long RentPerMonth, string Text);

/// <summary>#908: onde o corpo do jogador mora de aluguel, para ele saber que a pensão o acolheu e quanto ela cobra. Só leitura, só quando o cliente pergunta.</summary>
public static class PlayerHome
{
    private sealed class RentCache
    {
        public (long Hour, BuildingId Building) At = (long.MinValue, default);
        public long Rent;
    }

    // só desta leitura: o motor nunca a consulta, então perguntar não muda preço nenhum
    private static readonly ConditionalWeakTable<WorldState, RentCache> Rents = new();

    /// <summary>O quarto de pensão onde <paramref name="npc"/> mora; nulo com casa própria ou sem teto.</summary>
    public static BodyLodgingView? LodgingOf(WorldState world, Npc npc)
    {
        if (!world.CityCatalog.HasLodging || npc.Household is not { } home || world.FindHousehold(home)?.Dwelling is not { } dwelling
            || world.FindBuilding(dwelling) is not { } building
            || !world.CityCatalog.BuildingRecipes.TryGetValue(building.BuildingTypeId, out var recipe) || recipe.Lodging is null) return null;
        if (!world.Workplaces.Any(w => w.Building == dwelling)) return null; // sem locador ninguém cobra (LodgingSystem)

        var cache = Rents.GetOrCreateValue(world);
        var at = (world.CurrentDate.TotalHours, dwelling);
        if (cache.At != at)
            (cache.At, cache.Rent) = (at, world.FindCity(building.City) is { } city
                ? BuildingValuation.RentOf(new ValuationContext(world, city), building, recipe) : recipe.Lodging.RentPerMonth);
        return new BodyLodgingView(dwelling.Value, cache.Rent,
            $"Você mora num quarto de pensão: {cache.Rent} {(cache.Rent == 1 ? "moeda" : "moedas")} por mês.");
    }
}
