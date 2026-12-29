using LivingWorld.Domain.Population.Trades;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Naming;

namespace LivingWorld.Simulation.Population.Trades;

/// <summary>#96: o bloco opcional <c>EmergentTrades</c> do cenário, validado na borda. Ausente (ou <c>Enabled: false</c>) = nenhum ofício nasce.</summary>
public static class EmergentTradesBlock
{
    public const string Key = "EmergentTrades";

    public static Result<EmergentTradeRules?> Load(string scenario) => NamingBlocks.Load<EmergentTradeRules>(scenario, Key, r => r.Enabled, r => r.Validate());
}
