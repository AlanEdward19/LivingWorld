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

/// <summary>A volta de um morto (#217, ADR-0079) pelo token <c>soul.restore</c>. O corpo volta no estado que o poder declara; a vida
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
        // dado por morto num sumiço (#63), o corpo segue vivo: a partilha corre, mas não há morto a trazer
        if (dead.DeathDate is null || SoulMechanic.RestoreWindow(world) is null) return;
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
        if (world.Afterlife?.HauntingOf(npc.Id.Value) is { } haunting) Haunting.End(world, haunting);
        if (entry is not null) world.AfterlifeBook().Fallen.Remove(entry);
        world.TrimAfterlife();
        if (world.CarrierOf(npc.Id) is { PendingReincarnation: not null } carrier) // a mente voltou ao corpo: não nasce noutro
            world.UpsertExtraordinaryCarrier(carrier with { PendingReincarnation = null });

        npc.Revive(world.CurrentDate, Math.Clamp(health, 1, 100));
        if (npc.CurrentAction != ActionType.Idle) npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        world.AliveNpcIndex.OnBorn(npc);
        LyingBodies.Forget(world, npc.Id.Value); // #1188
        Burials.Forget(world, npc.Id.Value); // #1461
        PlayerCommands.BackFromTheDead(world, npc, now);
        ForgetOldFate(world, ctx, npc.Id);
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

    /// <summary>O que a vida de antes deixou marcado não vale para esta: a morte já sorteada para o mês, o parto da gravidez
    /// que não voltou e a notícia da morte que ainda não tinha chegado a alguém (#144).</summary>
    private static void ForgetOldFate(WorldState world, TickContext ctx, NpcId id)
    {
        DeathNews.Forget(world, id);
        foreach (var evt in world.PendingEvents)
            if (MortalitySystem.IsDeathOf(evt, id) || NatalitySystem.IsPregnancyOf(evt, id) || DeathNews.IsNewsOf(evt, id)) ctx.CancelEvent(evt.Id);
    }

    /// <summary>A casa: a do cônjuge que ainda é dele; senão a sua, se ainda existe; senão a do parente mais próximo da cidade; senão
    /// fica sem teto. Quem casou de novo segue com quem está: desfaz-se só o lado dele. A criança só volta para onde há um adulto: a
    /// própria casa, a do pai ou da mãe, ou a de quem a acolher. Passa a contar na cidade da casa, e os filhos que outros acolheram voltam.</summary>
    private static void ComeHome(WorldState world, TickContext ctx, Npc npc)
    {
        bool child = !IsAdult(world, npc) && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;
        Household? home = null;
        if (npc.Spouse is { } spouseId && world.FindNpc(spouseId) is { IsAlive: true } spouse)
        {
            if (spouse.Spouse == npc.Id) home = HomeOf(world, spouse);
            else npc.EndMarriage();
        }
        if (home is null && npc.Household is { } old) home = world.FindHousehold(old);
        if (child && home is not null && !HouseholdRedistribution.HasLivingAdultOrElder(world, home, world.LifeStageRules, world.CurrentDate)) home = null;
        if (child) home ??= new[] { npc.MotherId, npc.FatherId }.OfType<NpcId>().Select(world.FindNpc)
            .Where(parent => parent is { IsAlive: true }).Select(parent => HomeOf(world, parent!)).FirstOrDefault(h => h is not null);
        home ??= Disappearance.CloseBonds(world, npc, world.Players)
            .Where(b => b.Strength >= world.AfterlifeRulesNow.KeepBond).OrderByDescending(b => b.Strength).ThenBy(b => b.Id.Value)
            .Select(b => world.FindNpc(b.Id)!).Where(kin => kin.City == npc.City && IsAdult(world, kin))
            .Select(kin => HomeOf(world, kin)).FirstOrDefault(h => h is not null);
        if (home is not null)
        {
            if (!home.Members.Contains(npc.Id)) home.AddMember(npc.Id);
            npc.JoinHousehold(home.Id);
        }
        else if (!child || !OrphanCareSystem.TryTakeIn(world, ctx, npc, detach: false))
            HouseholdRedistribution.CreateUnitaryHousehold(world, npc);

        CountWhereHomeIs(world, npc);
        if (IsAdult(world, npc)) Reclaim(world, ctx, npc);
    }

    /// <summary>A família pode ter mudado de cidade enquanto ele esteve morto: ele conta onde a casa conta, a do cônjuge primeiro.</summary>
    private static void CountWhereHomeIs(WorldState world, Npc npc)
    {
        var host = HomeOf(world, npc)?.Members.Where(id => id != npc.Id).Select(world.FindNpc).Where(m => m is { IsAlive: true })
            .OrderByDescending(m => m!.Id == npc.Spouse).ThenBy(m => m!.Id.Value).FirstOrDefault();
        if (host is not null && host.City != npc.City) npc.JoinCity(host.City);
    }

    /// <summary>Os filhos crianças que outros acolheram voltam para o pai ou a mãe que tem teto; quem vive com o outro dos dois fica lá.</summary>
    private static void Reclaim(WorldState world, TickContext ctx, Npc npc)
    {
        if (HomeOf(world, npc) is not { IsHomeless: false } home) return;
        foreach (var kid in world.Npcs.Where(k => k.IsAlive && (k.MotherId == npc.Id || k.FatherId == npc.Id) && k.Household != home.Id
                     && world.LifeStageRules.LifeStageOf(k.AgeYears(world.CurrentDate)) == LifeStage.Child).OrderBy(k => k.Id.Value).ToList())
        {
            var otherId = kid.MotherId == npc.Id ? kid.FatherId : kid.MotherId;
            if (otherId is { } id && world.FindNpc(id) is { IsAlive: true } other && other.Household is not null && other.Household == kid.Household) continue;
            OrphanCareSystem.Move(world, ctx, kid, npc, npc.Sex == Sex.Male ? "pai" : "mae", detach: kid.Household is not null);
            if (kid.City != npc.City) kid.JoinCity(npc.City);
        }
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
