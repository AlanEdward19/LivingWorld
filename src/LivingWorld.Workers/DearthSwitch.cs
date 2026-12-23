using LivingWorld.Domain.Economy;

namespace LivingWorld.Workers;

/// <summary>Medição do socorro na carestia (#191), só para os relatórios: <c>LW_DEARTH</c> vazio = o padrão do cenário; <c>on</c> = tudo ligado;
/// <c>off</c> = nada; <c>kitchen</c> e <c>theft</c> ligam só a cozinha do celeiro ou só o alvo que compensa.</summary>
public static class DearthSwitch
{
    public static DearthRules? Rules() => Environment.GetEnvironmentVariable("LW_DEARTH") switch
    {
        "on" => DearthRules.Default,
        "off" => new DearthRules(),
        "kitchen" => new DearthRules { Kitchen = new DearthKitchenRules() },
        "theft" => new DearthRules { Theft = new DearthTheftRules() },
        _ => null,
    };
}
