using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>O fantasma preso a um lugar (#217, ADR-0079), pelo token <c>soul.haunt</c>: aparece onde morava (ou onde morreu, sem casa)
/// de tempos em tempos. Vê-o quem tem <c>soul.see-spirits</c> ou o amava; os outros só ouvem. Tira o sono, deixa saudade em quem o
/// amava e medo em quem não, e o medo junta na casa até a família ir embora; ninguém se muda para casa de que se tem pavor. Parte no
/// prazo do poder ou quando alguém o faz partir (<c>soul.release</c>). Um evento por aparição: sem fantasma, nada roda.</summary>
internal static class Haunting
{
    internal const string Expired = "prazo", Released = "libertado", Saw = "viu", Heard = "ouviu";
    private const int MaxTold = 6;

    internal static void Begin(WorldState world, TickContext ctx, Npc ghost, int everyHours, int strength, int departAfterHours)
    {
        var home = ghost.Household is { } id ? world.FindHousehold(id) : null;
        var at = home?.Location ?? ghost.CurrentLocation;
        world.AfterlifeBook().Hauntings.Add(new HauntingEntry
        {
            Ghost = ghost.Id.Value,
            Building = home?.Dwelling?.Value,
            X = at.X,
            Y = at.Y,
            EveryHours = everyHours,
            Strength = strength,
            DepartsAtTick = departAfterHours > 0 ? ctx.CurrentTick + departAfterHours : null,
        });
        Schedule(ctx, world.Afterlife!.HauntingOf(ghost.Id.Value)!);
    }

    private static void Schedule(TickContext ctx, HauntingEntry haunting) =>
        haunting.NextEvent = ctx.ScheduleEvent(Math.Min(ctx.CurrentTick + haunting.EveryHours, haunting.DepartsAtTick ?? long.MaxValue),
            AfterlifeSystem.SystemName, AfterlifeSystem.Payload(AfterlifeSystem.Haunt, haunting.Ghost)).Id;

    internal static void Appear(WorldState world, TickContext ctx, long id)
    {
        if (world.Afterlife?.HauntingOf(id) is not { } haunting) return;
        if (world.FindNpc(new NpcId(id)) is not { IsGhost: true } ghost)
        {
            End(world, haunting);
            return;
        }
        if (haunting.DepartsAtTick <= ctx.CurrentTick)
        {
            Depart(world, ctx, ghost, Expired, null);
            return;
        }

        world.AfterlifeBook();
        haunting.AppearedAtTick = ctx.CurrentTick;
        var there = new List<Npc>();
        foreach (var npc in world.AliveNpcIndex.Alive)
            if (IsThere(world, haunting, npc)) there.Add(npc);
        foreach (var npc in there) Notice(world, ctx, haunting, ghost, npc);
        foreach (var dread in haunting.Dread.Where(d => d.Value >= world.AfterlifeRulesNow.LeaveAtDread).ToList())
            Leave(world, ctx, haunting, dread);
        Resurrection.Rethink(world);
        Schedule(ctx, haunting);
    }

    /// <summary>Na casa (dentro do prédio, ou na célula dela em quem não tem interior); sem casa, à vista de onde ele morreu.</summary>
    internal static bool IsThere(WorldState world, HauntingEntry haunting, Npc npc)
    {
        if (npc.Interior is { } interior) return interior.Building.Value == haunting.Building;
        var at = npc.CurrentLocation;
        if (haunting.Building is not null && npc.ControllerId is not null) // o corpo conduzido anda no térreo pela célula, sem interior
            return PlayerGround.InsideBuilding(world, npc) == haunting.Building;
        if (haunting.Building is not null)
            return at.X == haunting.X && at.Y == haunting.Y && npc.Household is { } home
                && world.FindHousehold(home)?.Dwelling?.Value == haunting.Building;
        return Math.Max(Math.Abs(at.X - haunting.X), Math.Abs(at.Y - haunting.Y)) <= world.Players.SightCells;
    }

    /// <summary>Quem está ali e acordado o vê se o amava ou se vê os mortos; os outros só ouvem.</summary>
    internal static bool Sees(WorldState world, Npc npc, Npc ghost) => npc.CurrentAction != ActionType.Sleep
        && (Ties.Bond(world, npc, ghost) >= world.AfterlifeRulesNow.KeepBond || SoulMechanic.SeesSpirits(world, npc));

    private static void Notice(WorldState world, TickContext ctx, HauntingEntry haunting, Npc ghost, Npc npc)
    {
        var rules = world.AfterlifeRulesNow;
        long now = ctx.CurrentTick;
        double bond = Ties.Bond(world, npc, ghost);
        bool loves = bond >= rules.KeepBond, asleep = npc.CurrentAction == ActionType.Sleep, sees = Sees(world, npc, ghost);
        double weight = haunting.Strength / 100.0 * (sees ? 1 : rules.HeardScale);
        if (asleep) npc.SetSleep(Math.Max(0, npc.SleepAt(now) - (int)Math.Round(rules.SleepLost * haunting.Strength / 100.0)), now);
        double feeling = weight * (loves ? bond / 100 : Ties.Fearfulness(npc));
        PsycheMechanic.Experience(world, npc, LifeEventKind.SawGhost, ghost.Id.Value, now, feeling, loves ? rules.GhostMissed : rules.GhostFeared);

        if (npc.Household is { } home && world.FindHousehold(home)?.Dwelling?.Value == haunting.Building && haunting.Building is not null)
            AddDread(haunting, home.Value, loves ? -rules.DreadPerSighting * weight : rules.DreadPerSighting * feeling);

        int i = haunting.Witnesses.BinarySearch(npc.Id.Value);
        if (i >= 0) return;
        haunting.Witnesses.Insert(~i, npc.Id.Value);
        string how = sees ? Saw : Heard;
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic,
            sees ? $"{npc.Name} viu o fantasma de {ghost.Name}" : $"{npc.Name} ouviu passos e uma voz onde {ghost.Name} morava",
            (int)Math.Round(Math.Clamp((loves ? rules.GhostMissed : rules.GhostFeared).Salience * feeling, 1, 100)), now, [ghost.Id],
            npc.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);
        ctx.LogEvent(WorldEventKind.GhostNoticed, $"{npc.Id.Value}|{ghost.Id.Value}|{how}", sourceSystem: AfterlifeSystem.SystemName);
    }

    /// <summary>Alguém conversou com o fantasma: fica sabendo quem ele viu no lugar que assombra, e a casa dessa pessoa o teme menos.</summary>
    internal static void Talk(WorldState world, TickContext ctx, Npc npc, Npc ghost)
    {
        if (world.Afterlife?.HauntingOf(ghost.Id.Value) is not { } haunting) return;
        world.AfterlifeBook();
        var seen = haunting.Witnesses.Where(id => id != npc.Id.Value).Select(id => world.FindNpc(new NpcId(id))).OfType<Npc>().ToList();
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic,
            seen.Count == 0 ? $"O fantasma de {ghost.Name} contou a {npc.Name} que ninguém passou por ali"
                : $"O fantasma de {ghost.Name} contou a {npc.Name} quem viu ali: {string.Join(", ", seen.Take(MaxTold).Select(n => n.Name))}",
            world.AfterlifeRulesNow.GhostMissed.Salience, ctx.CurrentTick, [ghost.Id, .. seen.Take(MaxTold).Select(n => n.Id)],
            npc.CurrentLocation, LlmRules.Default.CanonicalMemoryImportanceThreshold);
        if (npc.Household is { } home) AddDread(haunting, home.Value, -world.AfterlifeRulesNow.DreadPerSighting);
    }

    /// <summary>O pavor da casa; a presença de quem o ama o acalma.</summary>
    private static void AddDread(HauntingEntry haunting, long household, double amount)
    {
        int i = haunting.Dread.FindIndex(d => d.Household >= household);
        if (i < 0 || haunting.Dread[i].Household != household)
        {
            if (amount <= 0) return;
            if (i < 0) i = haunting.Dread.Count;
            haunting.Dread.Insert(i, new HouseholdDread { Household = household });
        }
        haunting.Dread[i].Value = Math.Max(0, haunting.Dread[i].Value + amount);
    }

    /// <summary>A família não aguenta mais: deixa a casa e fica sem teto até achar outra, como no despejo.</summary>
    private static void Leave(WorldState world, TickContext ctx, HauntingEntry haunting, HouseholdDread dread)
    {
        if (world.FindHousehold(new HouseholdId(dread.Household)) is not { IsEmpty: false } household
            || household.Dwelling?.Value != haunting.Building)
            return; // já se mudou ou acabou: o pavor fica, e ela não volta para cá
        household.Evict(ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.HouseAbandoned, $"{dread.Household}|{haunting.Building}|{haunting.Ghost}", sourceSystem: AfterlifeSystem.SystemName);
    }

    /// <summary>A casa de que alguém já tem pavor: ninguém se muda para ela enquanto o fantasma estiver lá.</summary>
    internal static bool Shunned(WorldState world, BuildingId building)
    {
        if (world.Afterlife is not { Hauntings.Count: > 0 } book) return false;
        foreach (var haunting in book.Hauntings)
            if (haunting.Building == building.Value)
                foreach (var dread in haunting.Dread)
                    if (dread.Value > 0) return true;
        return false;
    }

    internal static void Depart(WorldState world, TickContext ctx, Npc ghost, string how, NpcId? by)
    {
        ghost.DepartAsGhost();
        if (world.Afterlife?.HauntingOf(ghost.Id.Value) is { } haunting) End(world, haunting);
        ctx.LogEvent(WorldEventKind.GhostDeparted, $"{ghost.Id.Value}|{how}|{by?.Value ?? -1}", sourceSystem: AfterlifeSystem.SystemName);
        Resurrection.Rethink(world);
    }

    internal static void End(WorldState world, HauntingEntry haunting)
    {
        world.AfterlifeBook().Hauntings.Remove(haunting);
        world.TrimAfterlife();
    }

    /// <summary>O fantasma que <paramref name="npc"/> alcança na cidade dele e quanto o quer longe (0–100): o que assombra a casa dele
    /// pelo pavor dela; os outros não pesam. Nulo sem nenhum.</summary>
    internal static (Npc Ghost, double Pull)? Near(WorldState world, Npc npc)
    {
        if (world.Afterlife is not { Hauntings.Count: > 0 } book) return null;
        (Npc Ghost, double Pull)? best = null;
        foreach (var haunting in book.Hauntings)
        {
            if (world.FindNpc(new NpcId(haunting.Ghost)) is not { IsGhost: true } ghost || ghost.City != npc.City) continue;
            double pull = haunting.RetryTick > world.CurrentDate.TotalHours ? 0
                : Math.Min(100, haunting.Dread.Find(d => d.Household == npc.Household?.Value)?.Value ?? 0);
            if (best is null || pull > best.Value.Pull) best = (ghost, pull);
        }
        return best;
    }
}
