using LivingWorld.Domain.Population.Presence;

namespace LivingWorld.Workers;

/// <summary>Medição da presença nas interações (#68), só para os relatórios: <c>LW_PRESENCE</c> vazio = o padrão do cenário; <c>on</c> = todas
/// as mecânicas com encontro; <c>off</c> = nenhuma.</summary>
public static class PresenceSwitch
{
    public static PresenceRules? Rules() => Environment.GetEnvironmentVariable("LW_PRESENCE") switch
    {
        "on" => PresenceRules.Default,
        "off" => new PresenceRules(),
        _ => null,
    };
}
