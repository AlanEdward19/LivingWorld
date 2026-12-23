using LivingWorld.Domain.Cities;

namespace LivingWorld.Workers;

/// <summary>Medição do agregado com famílias (#212), só para os relatórios: <c>LW_POOL=on</c> liga famílias e lembranças; vazio ou <c>off</c>, nada.</summary>
public static class PoolLifeSwitch
{
    public static PoolLifeRules? Rules() => Environment.GetEnvironmentVariable("LW_POOL") == "on" ? PoolLifeRules.Default : null;
}
