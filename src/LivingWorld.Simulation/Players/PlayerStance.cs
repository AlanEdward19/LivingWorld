using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#958: quando o corpo conduzido fica onde está mesmo sem ordem e com o livre-arbítrio ligado: no meio de uma luta (até <see cref="PowerCombat.DefenseMs"/> sem golpe dado nem
/// recebido, o mesmo prazo em que devolver ainda é defesa) ou com uma forma ativa. O corpo ainda reage sozinho a um golpe (esquiva, revide, recuo); o que ele não faz é largar tudo e ir
/// cuidar da vida. O que o está matando vence.</summary>
public static class PlayerStance
{
    /// <summary>Um golpe dado ou recebido, com ou sem poder. Só o corpo conduzido guarda (quem ninguém conduz não muda, nem o hash dele).</summary>
    internal static void Fought(WorldState world, Npc npc, long atMs)
    {
        if (npc.ControllerId is null || !npc.IsAlive || !world.Players.CombatOn) return;
        long until = atMs + PowerCombat.DefenseMs;
        if (npc.Combat is { } c && c.FightUntilMs >= until) return;
        npc.SetCombat((npc.Combat ?? new CombatState()) with { FightUntilMs = until });
        Stay(world, npc);
    }

    /// <summary>Quem ia para casa por conta própria para no lugar; a andada que o jogador mandou segue.</summary>
    internal static void Stay(WorldState world, Npc npc)
    {
        if (npc.BodyTask is { Action: PlayerGo.Action, Auto: true } && Holds(world, npc)) PlayerGo.Stop(world, npc);
    }

    /// <summary>Fica onde está até o jogador mandar? Só lê.</summary>
    public static bool Holds(WorldState world, Npc npc)
    {
        if (npc.ControllerId is null) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        bool fighting = npc.Combat is { } c && now < c.FightUntilMs;
        if (!fighting && world.CarrierOf(npc.Id) is not { IsManifested: true, Runtime.FormId: not null }) return false;
        return !Dying(world, npc, now, fighting);
    }

    /// <summary>Desde quando a forma ativa o segura; nulo se ela não segura.</summary>
    internal static long? HeldByFormSinceMs(WorldState world, Npc npc) =>
        Holds(world, npc) && world.CarrierOf(npc.Id) is { IsManifested: true, Runtime: { FormId: not null } runtime } ? runtime.FormSinceMs : null;

    /// <summary>A sede ou a fome na linha de perigo (<c>TimeRules.CriticalNeedDeficit</c>, a que já desce o tempo). A luta dura segundos, a forma pode durar dias: fora da luta conta também
    /// qualquer necessidade do catálogo que já esteja tirando saúde.</summary>
    private static bool Dying(WorldState world, Npc npc, long nowMs, bool fighting)
    {
        long hour = world.CurrentDate.TotalHours;
        int line = world.Players.Time.CriticalNeedDeficit;
        return 100 - npc.ThirstAt(hour) >= line || 100 - npc.HungerAt(hour) >= line || !fighting && HomeLife.CostsHealth(world, npc, nowMs);
    }
}
