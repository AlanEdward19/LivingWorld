using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Population.Trades;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Skills;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Simulation.Population.Trades;

/// <summary>O trabalho sem lugar próprio (obra, água) visto pelos ofícios (#96): conta as horas de quem o faz e, depois que virou ofício,
/// ensina a habilidade dele e a faz render. Mundo sem o bloco <c>EmergentTrades</c>: nada, fator 1.</summary>
internal static class TradeWork
{
    /// <summary>Quanto a hora de <paramref name="npc"/> neste trabalho rende: 1 sem ofício nascido, mais com a habilidade dele.</summary>
    public static double Output(WorldState world, Npc npc, string activity)
    {
        if (world.EmergentTradeRules is not { } rules || TradeOf(world, activity) is not { } trade) return 1.0;
        double cap = world.SkillsFor(ScenarioRunner.DefaultSkillsRules).Cap;
        return 1.0 + rules.ActivityOutputPm / 1000.0 * Math.Min(1, npc.Skills.Get(new SkillType(trade.SkillId)) / cap);
    }

    /// <summary>A pessoa passou <paramref name="hours"/> horas neste trabalho.</summary>
    public static void Note(WorldState world, Npc npc, string activity, long hours)
    {
        if (world.EmergentTradeRules is null || hours <= 0) return;
        world.TradesToWrite().Practice(npc.Id.Value, EmergentTrade.ActivityKey(activity)).Hours += (int)Math.Min(hours, 10_000);
        if (TradeOf(world, activity) is not { } trade) return;
        var skills = world.SkillsFor(ScenarioRunner.DefaultSkillsRules);
        var skill = new SkillType(trade.SkillId);
        double days = (double)hours / Math.Max(1, world.StreetRules.CrewHoursPerDay); // a prática do motor se conta por dia de trabalho
        npc.GainSkill(skill, SkillPracticeSystem.PracticeGain(world, skills, npc, skill) * days, skills.Cap);
    }

    private static EmergentTrade? TradeOf(WorldState world, string activity)
    {
        if (world.TradeBook is not { Trades.Count: > 0 } book) return null;
        foreach (var trade in book.Trades)
            if (trade.Activity == activity) return trade.Forgotten ? null : trade;
        return null;
    }
}
