using System.Globalization;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#164: a reação da casa e da vila à gravidez que veio de violência, só como estado e consequência: a vergonha que a norma põe na mãe, o
/// marido que aceita ou não, o casamento com o autor onde a norma manda (padrão: não) e, nascida a criança, se a mãe a aceita ou se outra casa
/// a acolhe (pelo acolhimento de sempre). Ninguém é deixado sem casa: sem quem acolha, a criança fica.</summary>
internal static class UnwantedPregnancies
{
    /// <summary>Prefixos dos eventos: a barriga aparece (<c>P|mae|autor</c>) e a mãe decide (<c>C|mae|crianca</c>).</summary>
    public const string ShowsPrefix = "P", ChildPrefix = "C";

    /// <summary>A cada quantos dias se procura de novo quem acolha a criança que ainda mama.</summary>
    private const int RetryDays = 30;

    public static void Conceived(WorldState world, TickContext ctx, Npc mother, Npc offender)
    {
        if (world.CrimeRules?.AftermathOn is null) return;
        var list = world.Crime!.Unwanted ??= [];
        list.RemoveAll(u => u.Mother == mother.Id.Value && u.Child == 0);
        list.Add(new UnwantedConception { Mother = mother.Id.Value, Father = offender.Id.Value, Tick = ctx.CurrentTick });
        ctx.ScheduleEvent(ctx.CurrentTick + (long)world.FamilyRules.Unions.Intimacy.ShowsAfterDays * world.Calendar.HoursPerDay,
            CrimeSystem.SystemName, $"{ShowsPrefix}|{mother.Id.Value}|{offender.Id.Value}");
    }

    private static UnwantedConception? Of(WorldState world, long mother, long child) =>
        world.Crime?.Unwanted?.Find(u => u.Mother == mother && u.Child == child);

    /// <summary>Nasceu uma criança (consumidor do log): se veio de violência, a decisão da mãe fica marcada.</summary>
    public static void OnBirth(WorldState world, TickContext ctx, string payload)
    {
        if (world.Crime?.Unwanted is null || world.CrimeRules?.AftermathOn is not { } rules) return;
        var parts = payload.Split('|');
        if (parts.Length < 3 || !long.TryParse(parts[0], CultureInfo.InvariantCulture, out long child) || !long.TryParse(parts[1], CultureInfo.InvariantCulture, out long mother)
            || !long.TryParse(parts[2], CultureInfo.InvariantCulture, out long father)) return;
        var known = Of(world, mother, 0);
        if (known is null) // o gêmeo que nasce depois vem da mesma gravidez
        {
            if (world.Crime.Unwanted.Find(u => u.Mother == mother && u.Father == father && world.FindNpc(new NpcId(u.Child))?.BirthDate == world.FindNpc(new NpcId(child))?.BirthDate) is not { } twin) return;
            world.Crime.Unwanted.Add(known = new UnwantedConception { Mother = mother, Father = father, Tick = twin.Tick, Shunned = twin.Shunned });
        }
        if (known.Father != father) return;
        known.Child = child;
        ctx.ScheduleEvent(ctx.CurrentTick + (long)rules.DecideAfterDays * world.Calendar.HoursPerDay, CrimeSystem.SystemName, $"{ChildPrefix}|{mother}|{child}");
    }

    /// <summary>A gestação acabou sem criança viva (perda precoce ou natimorto): não há mais o que decidir, e um filho posterior do mesmo casal não é o daquela gravidez.</summary>
    public static void OnLoss(WorldState world, string payload)
    {
        if (long.TryParse(payload.Split('|')[0], CultureInfo.InvariantCulture, out long mother) && Of(world, mother, 0) is { } known) Forget(world, known);
    }

    /// <summary>A gravidez apareceu: vergonha na mãe e nos pais dela (no peso da norma), a reação do marido e o casamento que a norma manda.</summary>
    public static void Shows(WorldState world, TickContext ctx, Npc mother, Npc offender)
    {
        if (Of(world, mother.Id.Value, 0) is not { } known || !mother.IsAlive) return;
        if (mother.Reproduction?.Pregnancy is not { } pregnancy || pregnancy.FatherId != offender.Id.Value) { Forget(world, known); return; } // não vingou
        var rules = world.CrimeRules!.AftermathOn;
        if (rules is null) return;
        long now = ctx.CurrentTick;
        if (world.NeedsRules.Psyche.Enabled && rules.ShameNorm > 0)
        {
            PsycheMechanic.Experience(world, mother, LifeEventKind.UnwedPregnancy, offender.Id.Value, now, rules.ShameNorm);
            foreach (var parentId in new[] { mother.MotherId, mother.FatherId })
                if (parentId is { } pid && world.FindNpc(pid) is { IsAlive: true } parent && parent.Id != offender.Id)
                    PsycheMechanic.Experience(world, parent, LifeEventKind.ChildUnwedPregnancy, mother.Id.Value, now, rules.ShameNorm);
        }

        string reaction = "sozinha";
        if (mother.Spouse is { } s && world.FindNpc(s) is { IsAlive: true } husband)
        {
            if (HouseholdCare.IsPlayers(husband)) // o que o personagem do jogador sente é dele: o motor não sorteia
            {
                ctx.LogEvent(WorldEventKind.UnwantedPregnancy, $"{mother.Id.Value}|{offender.Id.Value}|marido", Theft.SourceName);
                return;
            }
            double affection = world.Relationships.TryGetValue(new RelationshipKey(husband.Id, mother.Id), out var tie) ? tie.Affection : 50;
            // aceita pelo afeto e pela amabilidade; a norma que culpa a mãe pesa contra
            double accepts = Math.Clamp(0.5 * affection / 100.0 + 0.5 * husband.Personality.Agreeableness / 100.0 + 0.4 * (0.5 - rules.ShameNorm), 0.05, 0.95);
            known.Shunned = ctx.OneShot($"unwanted-shows-{mother.Id.Value}-{known.Tick}").NextDouble() >= accepts;
            reaction = known.Shunned ? "marido-rejeita" : "marido-aceita";
            if (known.Shunned && husband.Union is { } union)
                husband.SetUnion(union with { Grievance = Math.Min(100, union.Grievance + 60 * rules.ShameNorm) }); // pesa na separação do AD-136
        }
        else if (rules.OffenderMustMarry && ImposedUnion.Possible(world, rules, offender, mother))
        {
            ImposedUnion.Marry(world, ctx, rules, offender, mother);
            reaction = "casamento";
        }
        ctx.LogEvent(WorldEventKind.UnwantedPregnancy, $"{mother.Id.Value}|{offender.Id.Value}|{reaction}", Theft.SourceName);
    }

    /// <summary>A mãe decide: aceita, ou entrega a quem acolher. Enquanto a criança mama, só a uma casa com quem a amamente.</summary>
    public static void Decide(WorldState world, TickContext ctx, Npc mother, Npc child, bool again)
    {
        if (Of(world, mother.Id.Value, child.Id.Value) is not { } known || world.CrimeRules?.AftermathOn is not { } rules) return;
        long now = ctx.CurrentTick;
        if (!child.IsAlive || !mother.IsAlive || child.Household != mother.Household) { Forget(world, known); return; }
        if (mother.ControllerId is not null) { Forget(world, known); return; } // #923: entregar um filho é de quem conduz; o motor não decide, e a criança fica
        if (!again)
        {
            double trauma = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.Strongest(world, mother, LifeEventKind.SexualAssault, now) / 100.0 : 0.5;
            double reject = rules.RejectChance * (0.5 + trauma) * (0.5 + rules.ShameNorm) * (1.5 - mother.Personality.Agreeableness / 100.0)
                * (known.Shunned ? 1.5 : 1.0) * (mother.Spouse is null && Violence.KinOf(world, mother).Count == 1 ? 1.3 : 1.0);
            if (ctx.OneShot($"unwanted-child-{mother.Id.Value}-{known.Tick}").NextDouble() >= Math.Min(0.9, reject))
            {
                Log(ctx, child, mother, "aceita");
                Forget(world, known);
                return;
            }
        }
        if (HandOver(world, ctx, mother, child, now)) return;
        if (Lactation.Enabled(world) && Lactation.IsNursling(world, child, now))
            ctx.ScheduleEvent(now + RetryDays * world.Calendar.HoursPerDay, CrimeSystem.SystemName, $"{ChildPrefix}|{mother.Id.Value}|{child.Id.Value}|1");
        else
        {
            Log(ctx, child, mother, "sem-quem-acolha");
            Forget(world, known);
        }
    }

    /// <summary>A mãe entrega a criança a quem a acolha; falso se ninguém pode. Enquanto ela mama, só a uma casa com quem a amamente.</summary>
    internal static bool HandOver(WorldState world, TickContext ctx, Npc mother, Npc child, long now)
    {
        bool nursling = Lactation.Enabled(world) && Lactation.IsNursling(world, child, now);
        var known = Of(world, mother.Id.Value, child.Id.Value); // nula: a criança não veio de violência
        var fathers = known is null ? null : world.FindNpc(new NpcId(known.Father))?.Household; // nunca a casa do agressor
        var hosts = new List<Npc>(); // de outra casa da cidade; enquanto a criança mama, só quem a possa amamentar
        foreach (var host in world.AliveNpcIndex.Alive)
            if (host.City == child.City && !world.IsHeld(host.Id) && host.Household is { } h && h != child.Household && h != fathers
                && world.FindHousehold(h) is { } open && !HouseholdCare.IsPlayersHome(world, open) // na casa de quem joga, receber alguém é decisão dele
                && !(open.Dwelling is { } roof && LivingWorld.Simulation.Fire.Fires.Uninhabitable(world, roof.Value)) // #1338: em chamas ninguém é recebido
                && world.LifeStageRules.LifeStageOf(host.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder
                && (!nursling || Lactation.CanNurse(world, host, now))) hosts.Add(host);
        hosts.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        if (hosts.Count == 0 || world.OntogenyRules.OrphanCareLegacy || !OrphanCareSystem.TryTakeIn(world, ctx, child, hosts)) return false;
        Log(ctx, child, mother, "entregue");
        if (known is not null) Forget(world, known);
        return true;
    }

    private static void Log(TickContext ctx, Npc child, Npc mother, string decision) =>
        ctx.LogEvent(WorldEventKind.UnwantedChild, $"{child.Id.Value}|{mother.Id.Value}|{decision}|{child.Household?.Value ?? -1}", Theft.SourceName);

    private static void Forget(WorldState world, UnwantedConception known)
    {
        var list = world.Crime!.Unwanted!;
        list.Remove(known);
        if (list.Count == 0) world.Crime.Unwanted = null;
    }
}

/// <summary>#164: a união imposta pela norma do cenário (o autor com a vítima, o rapto). Só entre adultos de ao menos 18 anos, livres e sem
/// parentesco; começa com mágoa, que é o que leva à separação. Desligada no padrão.</summary>
internal static class ImposedUnion
{
    public static bool Possible(WorldState world, AftermathRules rules, Npc a, Npc b)
    {
        int age = Math.Max(18, rules.ImposedUnionMinAgeYears);
        return a.IsAlive && b.IsAlive && a.ControllerId is null && b.ControllerId is null && a.Spouse is null && b.Spouse is null && a.Sex != b.Sex && a.City == b.City
            && a.AgeYears(world.CurrentDate) >= age && b.AgeYears(world.CurrentDate) >= age && !Kinship.IsTaboo(world, a, b);
    }

    public static void Marry(WorldState world, TickContext ctx, AftermathRules rules, Npc offender, Npc victim)
    {
        offender.EndCourtship();
        victim.EndCourtship();
        MarriageSystem.Marry(world, ctx, offender, victim);
        if (victim.Union is { } union) victim.SetUnion(union with { Grievance = Math.Max(union.Grievance, rules.ImposedUnionGrievance) });
    }
}
