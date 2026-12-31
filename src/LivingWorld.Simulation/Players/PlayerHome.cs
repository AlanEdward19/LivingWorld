using System.Runtime.CompilerServices;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

/// <summary>#908: o corpo mora num quarto de pensão: em que prédio, o aluguel de hoje e a frase que o cliente mostra.</summary>
public sealed record BodyLodgingView(long BuildingId, long RentPerMonth, string Text);

/// <summary>#171: a família do corpo tem de sair da casa: até quando, quanto deve (0 = a casa foi tomada por dívida) e a frase que o cliente mostra.</summary>
public sealed record HomeNoticeView(long BuildingId, long UntilMs, long RemainingMs, double Progress, long Owed, string Text);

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

    /// <summary>O aviso de despejo da casa onde <paramref name="npc"/> mora, com o prazo; nulo sem aviso.</summary>
    public static HomeNoticeView? NoticeOf(WorldState world, Npc npc)
    {
        if (!world.TenureOn || npc.Household is not { } id || world.FindHousehold(id) is not { Dwelling: { } dwelling } home
            || world.Titles?.HomeOf(dwelling.Value) is not { LeaveBy: > 0 } title || title.Occupant != id.Value) return null;
        long until = title.LeaveBy * WorldMillis.PerHour, left = Math.Max(0, until - world.CurrentDate.TotalMilliseconds);
        long notice = (long)world.EconomyRules.Tenure!.NoticeDays * world.Calendar.HoursPerDay * WorldMillis.PerHour;
        long day = world.Calendar.HoursPerDay * WorldMillis.PerHour, days = (left + day - 1) / day;
        string term = days <= 1 ? "falta 1 dia" : $"faltam {days} dias";
        long owed = LivingWorld.Simulation.Economy.Tenure.HouseMarket.Owed(title, home);
        string text = owed > 0
            ? $"Aviso de despejo: {term} para sair. A família deve {owed} {(owed == 1 ? "moeda" : "moedas")} de aluguel; com isso na bolsa, a casa paga e fica"
            : $"Aviso de despejo: {term} para sair. A casa foi tomada por dívida";
        return new HomeNoticeView(dwelling.Value, until, left, Math.Clamp(1 - left / (double)notice, 0, 1), owed, text);
    }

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
