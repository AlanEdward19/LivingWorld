using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#320: o que o cliente desenha do corpo caído e de quem acode: o estado (<c>fainted</c>, <c>aiding</c>), o rótulo, a pose (nome do dado) e o outro corpo.</summary>
public sealed record BodyView(string State, string Label, string Pose, long? With);

/// <summary>#320 (ADR-0056): o desmaio (síncope). A nota de risco sai dos sintomas (<see cref="BodySymptoms"/>, pesos do dado); quem passa da linha sorteia uma vez por hora pelo RNG do mundo e,
/// sorteado, cai num instante da hora (evento agendado, recheca o corpo). O corpo cai onde está (tarefa <c>faint</c>, não é dormir), fica de 1 a poucos minutos desacordado e acorda tonto (o
/// episódio <c>after</c> do dado). Quem está no mesmo prédio e andar, acordado e livre, larga o que fazia, vai até ele e fica ao lado (<c>aid</c>) até pouco depois de ele acordar. A mesma regra
/// para o corpo do jogador e para o NPC; desmaiar de novo no prazo pede médico (o sandbox ainda não tem médico: o aviso fica).</summary>
public static class Fainting
{
    public const string FaintAction = "faint";
    public const string AidAction = "aid";

    /// <summary>#322: vomitando longe do vaso (na rua, no posto, na visita): o corpo para onde está por <c>vomit.outMin</c> minutos.</summary>
    public const string RetchAction = "retch";

    public static bool Down(Npc npc) => npc.BodyTask is { Action: FaintAction };

    public static bool Holds(Npc npc) => npc.BodyTask is { Action: FaintAction or AidAction or RetchAction };

    /// <summary>A nota de risco (0–100): a soma dos sintomas pelo peso do dado.</summary>
    public static double Score(WorldState world, Npc npc, long ms) =>
        npc.ExtraNeeds is null || BodySymptoms.RulesOf(world) is not { Faint: { } faint } rules ? 0 : Score(world, rules, faint, npc, ms);

    private static double Score(WorldState world, SymptomRules rules, FaintRules faint, Npc npc, long ms)
    {
        double score = 0;
        foreach (var (symptom, weight) in faint.From) score += weight * BodySymptoms.Intensity(world, rules, npc, symptom, ms);
        return Math.Clamp(score, 0, 100);
    }

    private static bool CanFall(WorldState world, Npc npc) =>
        npc.IsAlive && !Holds(npc) && npc.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, npc) && !Visits.Holds(world, npc);

    /// <summary>De hora em hora: quem passou da linha sorteia (chance do dado pela nota) e, sorteado, cai num instante desta hora (o evento recheca). Abaixo da linha, nada é sorteado.</summary>
    internal static void Hourly(WorldState world, TickContext ctx, Npc npc, SymptomRules rules, long ms)
    {
        if (rules.Faint is not { } faint || !CanFall(world, npc)) return;
        double score = Score(world, rules, faint, npc, ms);
        if (score <= faint.Above) return;
        var rng = ctx.OneShot($"faint-{npc.Id.Value}-{ms / WorldMillis.PerHour}");
        if (rng.NextDouble() >= faint.PerHour * (score - faint.Above) / (100 - faint.Above)) return;
        long at = ms + 1 + (long)(rng.NextDouble() * (WorldMillis.PerHour - 1));
        ctx.ScheduleEventAtMs(at, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{at}|fa");
    }

    /// <summary>O evento do desmaio sorteado: o corpo ainda passa da linha (quem bebeu água nesse meio-tempo não cai) e pode cair? Cai.</summary>
    public static void At(WorldState world, TickContext ctx, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (BodySymptoms.RulesOf(world) is not { Faint: { } faint } rules || !CanFall(world, npc) || Score(world, rules, faint, npc, now) <= faint.Above) return;
        Faint(world, ctx, npc, rules, faint, now);
    }

    /// <summary>#1361: correu até acabar o que o corpo tinha: cai no instante <paramref name="at"/>, se até lá não comeu.</summary>
    internal static void Starve(TickContext ctx, Npc npc, long at) =>
        ctx.ScheduleEventAtMs(at, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{at}|fs");

    /// <summary>#1361: vai apagar neste instante (fora da conta de quem chamou, que pode estar no meio do passo dele).</summary>
    internal static void Faints(TickContext ctx, Npc npc, long at) => ctx.ScheduleEventAtMs(at, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{at}|fb");

    public static void Starved(WorldState world, TickContext ctx, Npc npc)
    {
        if (Players.HighSpeed.Spent(world, npc)) Overcome(world, ctx, npc);
    }

    /// <summary>#1361: o corpo não aguentou: apaga agora, com ou sem o catálogo de sintomas.</summary>
    internal static void Overcome(WorldState world, TickContext ctx, Npc npc)
    {
        if (!CanFall(world, npc)) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (BodySymptoms.RulesOf(world) is { Faint: { } faint } rules)
        {
            Faint(world, ctx, npc, rules, faint, now);
            return;
        }
        Players.HighSpeed.Collapse(world, ctx, npc);
        if (!npc.IsAlive) return;
        Drop(world, ctx, npc, now);
        long until = now + 5 * 60_000L; // sem o catálogo de sintomas: o tempo de um desmaio comum
        npc.SetBodyTask(new BodyTask(FaintAction, now, until));
        npc.Step(until, 0, now);
        ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{now}|fw");
    }

    private static void Faint(WorldState world, TickContext ctx, Npc npc, SymptomRules rules, FaintRules faint, long now)
    {
        Players.HighSpeed.Collapse(world, ctx, npc); // #1361: apagou correndo: o embalo o leva
        if (!npc.IsAlive) return;
        Drop(world, ctx, npc, now, resumesPurchase: true); // #1534: quem desmaia de fome a cada hora na banca recomeçava a compra do zero e nunca comia
        var rng = ctx.OneShot($"faint-down-{npc.Id.Value}-{now}");
        long until = now + (faint.DownMin + (long)(rng.NextDouble() * (faint.DownMaxMin - faint.DownMin + 1))) * 60_000L;
        until = Math.Min(until, now + faint.DownMaxMin * 60_000L);
        npc.SetBodyTask(new BodyTask(FaintAction, now, until));
        npc.Step(until, 0, now);
        var state = npc.Symptoms ?? SymptomState.Empty;
        var faints = state.Faints.Where(f => now - f < faint.RepeatHours * (long)WorldMillis.PerHour).Append(now).ToList();
        npc.SetSymptoms(state with { Faints = faints });
        ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, $"{npc.Id.Value}|{now}|fw");
        Tell(world, npc, now, "fainted", faint.Texts?.GetValueOrDefault("fainted"), null);

        long aidUntil = until + faint.AidMin * 60_000L;
        if (PlayerGround.InsideBuilding(world, npc) is not { } building) return; // na rua ninguém da casa vê
        SymptomCauses.Witness(world, ctx, npc, building, now); // #320: o susto de quem viu cair
        foreach (var other in world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).ToList())
        {
            if (other.Id == npc.Id || !CallingHelp.CanHelp(world, other) || PlayerGround.InsideBuilding(world, other) != building || !PlayerGround.SameLevel(other, npc)) continue; // #320: o vizinho em visita também acode
            if (!Groceries.FetchesFor(world, ctx, other, npc, now)) CallingHelp.Come(world, ctx, other, npc, now, aidUntil);
            Tell(world, npc, now, "aided", faint.Texts?.GetValueOrDefault("aided"), other);
        }
    }

    /// <summary>O corpo larga o que fazia onde está (o uso, a conversa, o "ir até", a ação do motor); a fila fica para depois.</summary>
    internal static void Drop(WorldState world, TickContext ctx, Npc npc, long now, bool resumesPurchase = false)
    {
        if (npc.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, npc);
        if (npc.BodyTask is { Action: PlayerGo.Action }) PlayerGo.Stop(world, npc);
        if (ObjectUsage.Active(npc)) ObjectUsage.Stop(world, ctx, npc);
        if (npc.BodyTask is not null) PlayerTasks.Interrupt(world, ctx, npc);
        if (npc.CurrentAction == ActionType.Work) CareerWork.ClosePlain(world, npc, now);
        if (npc.CurrentAction is { } action && action != ActionType.Idle && !(action == ActionType.Buy && resumesPurchase)) npc.SetCurrentActionAtMs(ActionType.Idle, now);
        if (npc.ControllerId is not null && npc.ControlledAction is not null and not ActionType.Idle) npc.SetControlledAction(ActionType.Idle);
        if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, AtMs = now, Cmps = null, Lean = 0 });
    }

    /// <summary>O evento do fim do desmaio: o corpo volta a si, tonto (o episódio <c>after</c>), e decide de novo. Desmaiar de novo no prazo do dado pede médico.</summary>
    public static void Wake(WorldState world, TickContext ctx, Npc npc, long started)
    {
        if (npc.BodyTask is not { Action: FaintAction } task || task.StartedAtMs != started) return;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(null);
        npc.Step(now, 0, now);
        if (BodySymptoms.RulesOf(world) is { Faint: { } faint })
        {
            if (faint.After is { } after) BodySymptoms.Start(world, npc, after, now);
            if (npc.Symptoms is { } state && state.Faints.Count >= faint.RepeatCount) Tell(world, npc, now, "fainted-again", faint.Texts?.GetValueOrDefault("again"), null);
        }

        CallingHelp.AfterFaint(world, ctx, npc, now); // #320: grave, quem acudiu liga para o posto

        PlayerCommands.WakeNow(world, npc);
    }

    /// <summary>O evento do fim do socorro: quem acudiu volta à vida dele (#322: e quem vomitou na rua volta a decidir — doente, para casa).</summary>
    public static void Release(WorldState world, TickContext ctx, Npc npc, long started)
    {
        if (npc.BodyTask is not { Action: AidAction or RetchAction } task || task.StartedAtMs != started) return;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetBodyTask(null);
        npc.Step(now, 0, now);
        PlayerCommands.WakeNow(world, npc);
    }

    /// <summary>A leitura do corpo caído ou de quem acode, para o cliente; nula fora disso.</summary>
    public static BodyView? ViewOf(WorldState world, Npc npc)
    {
        if (npc.Combat?.Thrown is not null && Impacts.Down(world, npc) && npc.Combat.Thrown is { How: >= Domain.Population.ThrownHow.Fall } thrown) // #1191
            return thrown.Out ? new BodyView("fainted", "Sem sentidos", "fallen", null) : new BodyView("down", LivingWorld.Domain.Objects.Gendered.Pick("Caído", "Caída", npc.Sex), "fallen", null);
        if (PossessionTreatment.ViewOf(world, npc) is { } rite) return rite; // #208
        if (npc.BodyTask is not { Action: FaintAction or AidAction or RetchAction } task) return npc.BodyTask is { } other && WashWork.ViewOf(world, other) is { } service ? service : PregnancyBody.ViewOf(world, npc, world.CurrentDate.TotalMilliseconds); // #323: a gestante com as mãos nas costas
        if (task.Action == RetchAction) return new BodyView("retching", BodySymptoms.RulesOf(world)?.Vomit?.Texts?.GetValueOrDefault("label") ?? "Vomitando", "retch", null);
        var faint = BodySymptoms.RulesOf(world)?.Faint;
        string state = task.Action == FaintAction ? "fainted" : "aiding";
        string label = faint?.Labels?.GetValueOrDefault(state) ?? (task.Action == FaintAction ? "Sem sentidos" : "Acudindo"); // #593: sem gênero (o rótulo vale para quem cai)
        if (task.Action == AidAction && world.FindNpc(new NpcId(task.Partner)) is { } partner) label = label.Replace("{who}", partner.GivenName);
        return new BodyView(state, label, faint?.Poses?.GetValueOrDefault(state) ?? state, task.Action == AidAction ? task.Partner : null);
    }

    /// <summary>O aviso no livro da casa (o jogador lê no diário): o texto do dado, com <c>{who}</c> (quem caiu) e <c>{by}</c> (quem acudiu); sem texto no dado, nada.</summary>
    private static void Tell(WorldState world, Npc npc, long now, string kind, string? text, Npc? by)
    {
        if (text is null || CareerWork.CatalogOf(world) is not { } catalog) return;
        world.CareersLedger().Notify(now, npc.Id.Value, npc.Household?.Value ?? 0, kind, text.Replace("{who}", npc.GivenName).Replace("{by}", by?.GivenName ?? ""), 0, null, catalog.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
