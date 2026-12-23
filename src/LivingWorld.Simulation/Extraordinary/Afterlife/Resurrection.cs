using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Afterlife;

/// <summary>A volta de um morto (#217, ADR-0076) pelo token <c>soul.restore</c>. O corpo volta no estado que o poder declara; a vida
/// não volta sozinha: a vaga foi dada, quem casou de novo segue casado, e o que os herdeiros levaram só volta das mãos de quem se
/// importa. Quem o amava o recebe, quem não o amava o teme, e só quem sabe (vê ou ouve, <see cref="ReturnNews"/>) reage.</summary>
internal static class Resurrection
{
    // --- enquanto está morto ---

    /// <summary>Registra o morto que algum poder do mundo ainda pode trazer. Sem poder assim, nada é escrito.</summary>
    internal static void NoteDeath(WorldState world, TickContext ctx, Npc dead)
    {
        if (SoulMechanic.RestoreWindow(world) is not { } window) return;
        _ = Entry(world, dead);
        if (window < long.MaxValue - ctx.CurrentTick)
            ctx.ScheduleEvent(ctx.CurrentTick + window + 1, AfterlifeSystem.SystemName, AfterlifeSystem.Payload(AfterlifeSystem.Forget, dead.Id.Value));
        Rethink(world);
    }

    /// <summary>O que cada um levou na partilha, para saber o que há a devolver. Chamado por <see cref="EstateSystem"/>.</summary>
    internal static void NoteEstate(WorldState world, Npc dead, IReadOnlyList<Npc> heirs, IReadOnlyList<long> shares, IReadOnlyList<Workplace> shops,
        long namesake, long legacy)
    {
        if (SoulMechanic.RestoreWindow(world) is null) return;
        var entry = Entry(world, dead);
        for (int i = 0; i < shares.Count; i++)
            if (shares[i] > 0) entry.Shares.Add(new EstateShare(heirs[i].Id.Value, shares[i]));
        if (legacy > 0) entry.Shares.Add(new EstateShare(namesake, legacy)); // o xará também devolve (ou não)
        foreach (var shop in shops)
            if (shop.Owner is { } owner) entry.Shops.Add(new EstateShop(shop.Id.Value, owner.Value));
    }

    private static FallenEntry Entry(WorldState world, Npc dead)
    {
        var book = world.AfterlifeBook();
        if (book.FallenOf(dead.Id.Value) is { } known) return known;
        var entry = new FallenEntry { Npc = dead.Id.Value, Tick = dead.DeathDate!.Value.TotalHours };
        book.Fallen.Add(entry);
        return entry;
    }

    /// <summary>Passou o prazo: ninguém mais pode trazê-lo.</summary>
    internal static void Forget(WorldState world, long npc)
    {
        if (world.Afterlife?.FallenOf(npc) is not { } entry) return;
        world.AfterlifeBook().Fallen.Remove(entry);
        world.TrimAfterlife();
        Rethink(world);
    }

    /// <summary>Quem porta poder decide de novo com os mortos de agora (a lista de oportunidades fica guardada entre decisões).</summary>
    internal static void Rethink(WorldState world)
    {
        foreach (var (_, npc) in world.LivingCarriers())
            DecisionContextCache.MarkDirty(world, npc.Id, DecisionContextCategory.Capabilities);
    }

    /// <summary>O morto que <paramref name="npc"/> mais quer de volta entre os que o poder ainda alcança, e quanto o quer (0–100; 0 se
    /// tentou há pouco). Só quem ele amava (<see cref="AfterlifeRules.KeepBond"/>) e da cidade dele.</summary>
    internal static (Npc Dead, double Pull)? Longed(WorldState world, Npc npc, IReadOnlyList<string> effects)
    {
        if (world.Afterlife is not { Fallen.Count: > 0 } book) return null;
        long now = world.CurrentDate.TotalHours, within = SoulMechanic.WithinOf(effects);
        (Npc Dead, double Pull)? best = null;
        foreach (var entry in book.Fallen)
        {
            if (now - entry.Tick > within || world.FindNpc(new NpcId(entry.Npc)) is not { DeathDate: not null } dead || dead.City != npc.City) continue;
            double bond = Ties.Bond(world, npc, dead);
            if (bond < world.AfterlifeRulesNow.KeepBond || best is { } b && b.Pull >= bond) continue;
            best = (dead, bond);
        }
        return best is { } found && book.FallenOf(found.Dead.Id.Value)!.RetryTick > now ? (found.Dead, 0) : best;
    }

    /// <summary>Tentou e o morto não voltou (ou o fantasma não partiu): a pessoa segue a vida e só torna a querer daqui a um dia.</summary>
    internal static void AfterAttempt(WorldState world, TickContext ctx, NpcId target)
    {
        var fallen = world.Afterlife?.FallenOf(target.Value);
        var haunting = world.Afterlife?.HauntingOf(target.Value);
        if (fallen is null && haunting is null) return;
        world.AfterlifeBook();
        long retry = ctx.CurrentTick + world.Calendar.HoursPerDay;
        if (fallen is not null) fallen.RetryTick = retry;
        if (haunting is not null) haunting.RetryTick = retry;
        ctx.ScheduleEvent(retry, AfterlifeSystem.SystemName, AfterlifeSystem.Payload(AfterlifeSystem.Retry, target.Value));
        Rethink(world);
    }

    // --- a volta ---

    internal static void Return(WorldState world, TickContext ctx, Npc npc, int health, Npc by)
    {
        int hpd = world.Calendar.HoursPerDay;
        long now = ctx.CurrentTick;
        int days = (int)((now - npc.DeathDate!.Value.TotalHours) / hpd);
        var entry = world.Afterlife?.FallenOf(npc.Id.Value);
        if (world.Afterlife?.HauntingOf(npc.Id.Value) is { } haunting) world.AfterlifeBook().Hauntings.Remove(haunting);
        if (entry is not null) world.AfterlifeBook().Fallen.Remove(entry);
        world.TrimAfterlife();
        if (world.CarrierOf(npc.Id) is { PendingReincarnation: not null } carrier) // a mente voltou ao corpo: não nasce noutro
            world.UpsertExtraordinaryCarrier(carrier with { PendingReincarnation = null });

        npc.Revive(world.CurrentDate, Math.Clamp(health, 1, 100));
        if (npc.CurrentAction != ActionType.Idle) npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        world.AliveNpcIndex.OnBorn(npc);
        Disappearance.ReleaseJob(world, ctx, npc);
        ComeHome(world, ctx, npc);
        long month = world.Calendar.HoursPerMonth;
        MortalitySystem.RollWindow(world, ctx, npc, now, month - ((now % month) + month) % month);
        NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, now + 1);

        int bonds = ReturnNews.Begin(world, ctx, npc, days, by, dead: true);
        ctx.LogEvent(WorldEventKind.DeadReturned, $"{npc.Id.Value}|{by.Id.Value}|{days}|{bonds}", sourceSystem: AfterlifeSystem.SystemName);
        if (entry is not null) TakeBack(world, ctx, npc, entry);
        Rethink(world);
    }

    /// <summary>A casa: a do cônjuge que ainda é dele; senão a sua, se ainda existe; senão a do parente mais próximo da cidade; senão
    /// fica sem teto. Quem casou de novo segue com quem está: desfaz-se só o lado dele.</summary>
    private static void ComeHome(WorldState world, TickContext ctx, Npc npc)
    {
        Household? home = null;
        if (npc.Spouse is { } spouseId && world.FindNpc(spouseId) is { IsAlive: true } spouse)
        {
            if (spouse.Spouse == npc.Id) home = HomeOf(world, spouse);
            else npc.EndMarriage();
        }
        if (home is null && npc.Household is { } old) home = world.FindHousehold(old);
        home ??= Disappearance.CloseBonds(world, npc, world.Players)
            .Where(b => b.Strength >= world.AfterlifeRulesNow.KeepBond).OrderByDescending(b => b.Strength).ThenBy(b => b.Id.Value)
            .Select(b => world.FindNpc(b.Id)!).Where(kin => kin.City == npc.City && IsAdult(world, kin))
            .Select(kin => HomeOf(world, kin)).FirstOrDefault(h => h is not null);
        if (home is null)
        {
            HouseholdRedistribution.CreateUnitaryHousehold(world, npc);
            return;
        }
        if (!home.Members.Contains(npc.Id)) home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
    }

    private static Household? HomeOf(WorldState world, Npc npc) => npc.Household is { } id ? world.FindHousehold(id) : null;

    private static bool IsAdult(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder;

    /// <summary>Quem se importa devolve o que ainda tem da parte que levou (e a oficina, se ainda é sua); de quem fica com tudo, quem
    /// voltou guarda a traição e a mágoa, que podem virar briga (AD-150).</summary>
    private static void TakeBack(WorldState world, TickContext ctx, Npc npc, FallenEntry entry)
    {
        var rules = world.AfterlifeRulesNow;
        var heirs = entry.Shares.Select(s => s.Heir).Concat(entry.Shops.Select(s => s.Heir)).Distinct().Order().ToList();
        foreach (long id in heirs)
        {
            if (world.FindNpc(new NpcId(id)) is not { IsAlive: true } heir) continue;
            long inherited = entry.Shares.Where(s => s.Heir == id).Sum(s => s.Amount), returned = 0;
            bool gives = Ties.Bond(world, heir, npc) >= rules.KeepBond;
            if (gives)
            {
                long owed = Math.Min(heir.Wallet.Amount, (long)(inherited * rules.EstateReturned));
                if (owed > 0 && heir.TryDebitWallet(new Money(owed)).IsSuccess)
                {
                    npc.CreditWallet(new Money(owed));
                    returned = owed;
                }
                foreach (var shop in entry.Shops)
                    if (shop.Heir == id && world.FindWorkplace(new WorkplaceId(shop.Workplace)) is { } place && place.Owner == heir.Id)
                        place.AssignOwner(npc.Id);
            }
            else if (IsAdult(world, heir))
            {
                LivingWorld.Simulation.Crime.Violence.AddGrudge(world, npc.Id.Value, id, "heranca", rules.EstateGrudge, ctx.CurrentTick);
                PsycheMechanic.Experience(world, npc, LifeEventKind.Betrayed, id, ctx.CurrentTick);
            }
            ctx.LogEvent(WorldEventKind.EstateReclaimed, $"{npc.Id.Value}|{id}|{returned}|{inherited}", sourceSystem: AfterlifeSystem.SystemName);
        }
    }

    /// <summary>Alguém soube (<see cref="ReturnNews"/>): quem o amava reencontra; quem não, teme e deixa de confiar.</summary>
    internal static void Learned(WorldState world, TickContext ctx, Npc npc, Npc other, double bond, string how, int days, long from)
    {
        var rules = world.AfterlifeRulesNow;
        long now = ctx.CurrentTick;
        bool saw = how == ReturnNews.Saw, loves = bond >= rules.KeepBond;
        double weight = saw ? 1.0 : world.Players.HeardScale;
        PsycheMechanic.Experience(world, other, LifeEventKind.DeadReturned, npc.Id.Value, now,
            weight * (loves ? bond / 100.0 : Ties.Fearfulness(other)), loves ? rules.Welcomed : rules.Dreaded);
        world.AddNpcMemory(other.Id, MemoryCategory.Episodic, MemoryText(other, npc, saw, days),
            (int)Math.Round((loves ? bond : rules.Dreaded.Salience) * weight), now, [npc.Id], other.CurrentLocation,
            LlmRules.Default.CanonicalMemoryImportanceThreshold);
        if (saw || !loves)
        {
            var tie = world.GetOrCreateRelationship(new RelationshipKey(other.Id, npc.Id), now);
            if (loves) tie.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
            else tie.Shift(RelationshipAxis.Trust, -rules.TrustLost * weight);
            if (saw) tie.MarkContact(now);
        }
        ctx.LogEvent(WorldEventKind.LearnedAlive,
            string.Create(CultureInfo.InvariantCulture, $"{other.Id.Value}|{npc.Id.Value}|{how}|{from}|{days}"), sourceSystem: PlayerSearchSystem.SystemName);
    }

    internal static string MemoryText(Npc other, Npc npc, bool saw, int days)
    {
        string dead = Gendered.Pick("morto", "morta", npc.Sex), span = days == 1 ? "1 dia" : $"{days} dias";
        return saw
            ? $"{other.Name} viu {npc.Name} de volta, {dead} havia {span}"
            : $"{other.Name} ouviu que {npc.Name}, {dead} havia {span}, está {Gendered.Pick("vivo", "viva", npc.Sex)} outra vez";
    }
}
