using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: as chaves de portal. O objeto velho fica à vista de todos, e só acorda em certas horas: quem encosta nele vai, com quem está junto.</summary>
internal static class StudyPortkeysLife
{
    private const int TogetherCells = 2, Friend = 30, WorthCells = 14, WalkCells = 12;

    internal static bool Awake(WorldState world, StudyPortkeys keys) => keys.Hours.Contains((int)(world.CurrentDate.TotalHours % world.Calendar.HoursPerDay));

    /// <summary>Daqui a quantas horas acordam.</summary>
    internal static int Wait(WorldState world, StudyPortkeys keys)
    {
        int hpd = world.Calendar.HoursPerDay, hour = (int)(world.CurrentDate.TotalHours % hpd);
        return keys.Hours.Min(h => (h - hour + hpd) % hpd);
    }

    /// <summary>As pontas ao alcance da mão: a chave, para onde leva e o nome de lá.</summary>
    internal static IEnumerable<(StudyPortkey Key, CellCoord To, string Name)> Near(WorldState world, StudyPortkeys keys, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        foreach (var key in keys.Keys)
            if (StudySecrets.Near(at, key.From, keys.ReachCells)) yield return (key, key.To, key.ToName);
            else if (StudySecrets.Near(at, key.To, keys.ReachCells)) yield return (key, key.From, key.FromName);
    }

    /// <summary>Encosta e vai. O motivo, se não dá.</summary>
    internal static string? Touch(WorldState world, TickContext ctx, StudyPortkeys keys, Npc npc, string id)
    {
        var found = Near(world, keys, npc).Where(k => k.Key.Id == id).ToList();
        if (found.Count == 0) return $"não há {keys.Name} ao alcance da mão";
        if (!Awake(world, keys)) return $"é só {found[0].Key.Thing}, por enquanto; acorda em {Wait(world, keys)} h";
        if (world.IsHeld(npc.Id)) return "você não pode sair daqui";
        Carry(world, ctx, npc, found[0].To);
        return null;
    }

    /// <summary>Leva a pessoa e quem está encostado com ela: os de casa e os amigos, acordados, a dois passos. Quem outro jogador conduz não é levado sem querer.</summary>
    internal static int Carry(WorldState world, TickContext ctx, Npc npc, CellCoord to, int cells = TogetherCells)
    {
        var at = PlayerGround.PoseOf(world, npc);
        var rules = StudyPeople.Rules(world);
        var along = world.Npcs.Where(n => n.IsAlive && !n.IsAway && n.Id != npc.Id && n.ControllerId is null && n.CurrentAction is not ActionType.Sleep && !world.IsHeld(n.Id)
            && StudySecrets.Near(PlayerGround.PoseOf(world, n), at, cells) && Together(n)).OrderBy(n => n.Id.Value).ToList();
        foreach (var other in along.Prepend(npc)) TeleportMechanic.Move(world, ctx, other, to);
        return along.Count;

        bool Together(Npc n) => n.Household is { } h && h == npc.Household
            || rules is not null && StudyPeople.Knows(world, rules, n) && world.Relationships.TryGetValue(new RelationshipKey(n.Id, npc.Id), out var bond) && bond.Trust >= Friend;
    }

    /// <summary>A aula vai começar, ele está longe dela e perto de uma ponta acordada: vai por ela.</summary>
    internal static bool ToClass(WorldState world, TickContext ctx, StudySociety society, Npc npc, CellCoord school)
    {
        if (society.Portkeys is not { } keys || npc.ControllerId is not null || npc.CurrentAction is ActionType.Sleep or ActionType.Travel || world.IsHeld(npc.Id) || !Awake(world, keys)) return false;
        var at = PlayerGround.PoseOf(world, npc);
        if (StudySecrets.Near(at, school, WorthCells)) return false;
        foreach (var key in keys.Keys)
            foreach (var (from, to) in new[] { (key.From, key.To), (key.To, key.From) })
                if (StudySecrets.Near(at, from, WalkCells) && StudySecrets.Near(to, school, WorthCells)) { Carry(world, ctx, npc, to); return true; }
        return false;
    }

    /// <summary>Por que o feitiço que faz uma chave de portal para casa não sai; nulo se sai.</summary>
    internal static string? HomeRefusal(WorldState world, Npc npc) =>
        npc.Household is not { } h || world.FindHousehold(h) is not { IsHomeless: false } home ? "world: você não tem casa para onde voltar"
        : world.IsHeld(npc.Id) ? "world: daqui nenhuma chave de portal sai" : StudySecrets.Near(PlayerGround.PoseOf(world, npc), home.Location, 2) ? "world: você já está em casa" : null;
}
