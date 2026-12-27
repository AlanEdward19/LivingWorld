using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Players;

/// <summary>#958: quando o corpo conduzido fica onde está mesmo sem ordem e com o livre-arbítrio ligado: no meio de uma luta (até <see cref="PowerCombat.DefenseMs"/> sem golpe dado nem
/// recebido, o mesmo prazo em que devolver ainda é defesa) ou com uma forma que acaba (gasta energia ou tem prazo). Carregar a reserva também segura; a forma que fica ligada como uma roupa, não. O corpo ainda reage
/// sozinho a um golpe (esquiva, revide, recuo) e atende o que o está matando (<see cref="Deadly"/>); o que ele não faz é largar tudo e ir cuidar da vida.</summary>
public static class PlayerStance
{
    /// <summary>Um golpe dado ou recebido, com ou sem poder. Só o corpo conduzido guarda (quem ninguém conduz não muda, nem o hash dele).</summary>
    internal static void Fought(WorldState world, Npc npc, long atMs)
    {
        if (npc.ControllerId is null || !npc.IsAlive || !world.Players.CombatOn) return;
        long until = atMs + PowerCombat.DefenseMs(world);
        if (npc.Combat is { } c && c.FightUntilMs >= until) return;
        npc.SetCombat((npc.Combat ?? new CombatState()) with { FightUntilMs = until });
        LookBy(world, npc, until); // quem só golpeia não tem outro despertar perto: olha ao fim da luta
        Stay(world, npc);
    }

    /// <summary>O corpo olha para si no mais tardar em <paramref name="ms"/>: adianta o despertar marcado para depois.</summary>
    internal static void LookBy(WorldState world, Npc npc, long ms)
    {
        if (world.FineTime && !(world.PendingWakeMsOf(npc.Id.Value) <= ms)) world.ReplaceNpcWakeAtMs(npc.Id.Value, Math.Max(ms, world.CurrentDate.TotalMilliseconds + 1));
    }

    /// <summary>Quem ia para casa por conta própria, ou se cuidava sem ordem (<see cref="BodyCare"/>, #908), para no lugar se nada o está matando; a andada que o jogador mandou segue.</summary>
    internal static void Stay(WorldState world, Npc npc)
    {
        if (!Holds(world, npc) || Deadly(world, npc).Count > 0) return;
        if (npc.BodyTask is { Action: PlayerGo.Action, Auto: true }) PlayerGo.Stop(world, npc);
        BodyCare.Halt(world, npc);
    }

    /// <summary>Fica onde está até o jogador mandar? Só lê. Quem está morrendo continua parado para o resto da vida (turno, a compra da semana, lazer): só o cuidado de <see cref="Deadly"/> o move.</summary>
    public static bool Holds(WorldState world, Npc npc)
    {
        if (npc.ControllerId is null) return false;
        return Fighting(world, npc) || HeldByPower(world, npc);
    }

    internal static bool Fighting(WorldState world, Npc npc) => npc.Combat is { } c && world.CurrentDate.TotalMilliseconds < c.FightUntilMs;

    /// <summary>Uma forma que acaba o segura (o motor já marcou o fim dela, pelo prazo ou pela energia), ou ele está carregando a reserva: a carga adia o fim da forma, e largá-la é do jogador (cheia, acaba sozinha: <see cref="PowerCommands.StopFullCharge"/>).</summary>
    internal static bool HeldByPower(WorldState world, Npc npc) =>
        npc.ControllerId is not null && world.CarrierOf(npc.Id) is { IsManifested: true, Runtime: { ChargeFromMs: not null } or { FormId: not null, FormUntilMs: > 0 } };

    /// <summary>O que vence a luta e a forma, na ordem em que se atende: a sede e a fome na linha de perigo (<c>TimeRules.CriticalNeedDeficit</c>, a que já desce o tempo). A luta dura
    /// segundos, a forma pode durar horas: fora da luta conta também a necessidade do catálogo que já tira saúde e o sono crítico, por último (sem o catálogo, o sono na mesma linha de perigo).</summary>
    internal static IReadOnlyList<string> Deadly(WorldState world, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        int line = 100 - world.Players.Time.CriticalNeedDeficit;
        var list = new List<string>();
        foreach (string id in Vital)
            if (HomeLife.Value(world, npc, id, now) <= line) list.Add(id);
        if (Fighting(world, npc)) return list;
        if (npc.ExtraNeeds is not null && HomeLife.Catalog(world) is { } catalog)
            foreach (var def in catalog.Needs)
                if (HomeLife.Value(world, npc, def.Id, now) < HomeLife.HealthLine(world, def.Id)) list.Add(def.Id);
        double tired = line;
        if (CriticalNeeds.RulesOf(world) is { } rules && !rules.Below.TryGetValue("sleep", out tired)) return list;
        if (HomeLife.Value(world, npc, "sleep", now) < tired) list.Add("sleep");
        return list;
    }

    private static readonly string[] Vital = ["thirst", "hunger"];
}
