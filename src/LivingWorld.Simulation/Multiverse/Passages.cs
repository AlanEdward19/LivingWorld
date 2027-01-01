using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1166 (ADR-0084): a travessia que leva tempo. Quem abre a passagem se concentra, abre, passa e chega; cada etapa dura, cobra e se percebe
/// conforme o dado (<see cref="PassageRules"/>), e pode ser interrompida com a consequência que o dado declara. Tudo por evento agendado, no instante
/// dele e não no do passo: de hora em hora ou de décimo em décimo, a mesma ordem. Vale igual para quem o jogador conduz e para os outros.</summary>
public static class Passages
{
    /// <summary>De quanto em quanto tempo se olha se algo a interrompeu; no passo de uma hora, uma vez por passo.</summary>
    private const int CheckMs = 250;

    /// <summary>A passagem de uma travessia em curso. Se o cenário deixou de a declarar, as etapas que faltam não duram nem se interrompem.</summary>
    public static PassageRules RulesOf(WorldState world, OngoingCrossing crossing) =>
        crossing.Rules ?? RulesOf(world, crossing.Passage) ?? new PassageRules { Id = crossing.Passage };

    internal static PassageRules? RulesOf(WorldState world, string id) =>
        id == PassageRules.Plain.Id ? PassageRules.Plain : world.Multiverse!.Rules.Passages?.FirstOrDefault(p => p.Id == id);

    /// <summary>A passagem de <paramref name="npc"/> por este meio: a que o cenário declara ou, se alguém o conduz, a comum (#1167). Nulo = na hora.</summary>
    internal static PassageRules? For(WorldState world, Npc npc, string? power, int? resource) =>
        world.Multiverse is not { } state ? null : state.Rules.PassageOf(power, resource) ?? (npc.ControllerId is null ? null : PassageRules.Plain);

    /// <summary>Por que <paramref name="npc"/> não pode começar agora, com o preparo somado ao que o próprio poder ainda vai cobrar
    /// (<paramref name="price"/>); nulo = pode.</summary>
    internal static string? Refusal(WorldState world, TickContext ctx, Npc npc, PassageRules passage, string source, IReadOnlyList<string> price) =>
        world.Multiverse!.OngoingOf(npc.Id) is not null || world.Multiverse.Requests.Any(r => r.Npc == npc.Id) ? "Multiverse: já há uma travessia aberta"
        : Portals.Waiting(world, npc.Id) is not null ? "Multiverse: já há um portal seu aberto: atravesse-o ou espere que se feche"
        : Impacts.Down(world, npc) ? "Multiverse: quem foi derrubado não abre passagem: espere levantar"
        : PowerCombat.IsHeld(world, npc) ? "Multiverse: quem está seguro por alguém não abre passagem"
        : Portals.RuleFor(npc, passage) is not null && world.StepHeld && world.TickDeltaMs > world.Players.Time.WalkMaxStepMs
            ? "Multiverse: quem administra o mundo fixou o tempo depressa demais para atravessar um portal a pé"
        : Portals.RuleFor(npc, passage) is not null && !Portals.Fits(world, npc) ? "Multiverse: não há espaço à sua volta para o portal: vá para um lugar aberto"
        : ExtraordinaryInvocationEngine.CostRefusal(world, ctx, npc, source, [.. price, .. passage.Prepare.Costs]);

    /// <summary>Começa a etapa de preparo de quem <see cref="Refusal"/> deixou. O poder com dois efeitos que atravessam abre uma passagem só, a do primeiro.</summary>
    internal static void Begin(WorldState world, TickContext ctx, Npc npc, PassageRules passage, string source, long? toMs, int? artifact = null,
        ulong? toSeed = null, string? lineName = null)
    {
        if (world.Multiverse!.OngoingOf(npc.Id) is not null) return;
        long now = world.CurrentDate.TotalMilliseconds;
        StandStill(world, ctx, npc);
        AtOwnPace(world, npc);
        world.OwnPaceRequested |= npc.ControllerId is not null;
        var state = world.TouchMultiverse();
        var crossing = new OngoingCrossing(npc.Id, state.TakeCrossingNumber(), passage.Id, source, PassageStep.Prepare, now, now, PlayerGround.PoseOf(world, npc),
            npc.Health, toMs, toSeed, lineName, artifact);
        Enter(world, ctx, npc, crossing, PassageStep.Prepare, now);
        Start(world, ctx, npc.Id, now);
    }

    /// <summary>A 300× as etapas de quem joga passariam num piscar: o hospedeiro volta o tempo a 1×, como na campainha (#272).</summary>
    private static void AtOwnPace(WorldState world, Npc npc)
    {
        if (npc.ControllerId is not null) world.SlowRequested = true;
    }

    /// <summary>O uso de <paramref name="power"/> que abriu a passagem acabou de cobrar do corpo (#1158): essa ferida é preço, não agressão. Se matou, ela não começou.</summary>
    internal static void Paid(WorldState world, NpcId id, string power)
    {
        if (world.Multiverse!.OngoingOf(id) is not { PausedMs: null, Step: PassageStep.Prepare } crossing || crossing.Source != power) return;
        if (world.FindNpc(id) is not { IsAlive: true } npc) End(world, crossing);
        else if (npc.Health != crossing.Health) world.TouchMultiverse().Put(crossing with { Health = npc.Health });
    }

    /// <summary>Quem a abriu desiste (o jogador larga a tecla). Devolve por que já não dá, ou nulo.</summary>
    public static string? GiveUp(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Multiverse?.OngoingOf(npc.Id) is not { PausedMs: null } crossing) return "Não há travessia em curso.";
        return Break(world, ctx, npc, crossing, BreakCause.GiveUp) ? null : "Agora já não dá para voltar atrás.";
    }

    /// <summary>#691: o lugar para onde ela se abria deixou de existir: não é culpa de quem a abria, e o que ela cobrou volta inteiro, diga o dado o que disser das interrupções.</summary>
    public static bool Unmake(WorldState world, TickContext ctx, OngoingCrossing crossing)
    {
        if (crossing.Step == PassageStep.Arrive || world.FindNpc(crossing.Npc) is not { IsAlive: true } npc) return false;
        End(world, crossing);
        if (npc.ControllerId is not null) world.TouchMultiverse().Tell(npc.Id, new PassageEnd(world.CurrentDate.TotalMilliseconds, crossing.Step, null, 0, true, crossing.Paid));
        CrossingRoll.CallOff(world, ctx, npc, new CrossingPrice(crossing.Costs ?? [], crossing.Spent is { } spent ? new Domain.Geography.ResourceType(spent) : null), CrossingRefusal.Gone);
        return true;
    }

    /// <summary>Está atravessando, ou correndo por causa de quem atravessa: a rotina espera.</summary>
    internal static bool Holds(WorldState world, NpcId npc)
    {
        foreach (var crossing in world.Multiverse!.Ongoing!)
        {
            if (crossing.PausedMs is not null) continue;
            if (crossing.Npc == npc) return true;
            foreach (var witness in crossing.Witnesses ?? [])
                if (witness.Npc == npc) return witness.Moves > 0 || witness.Reaction == PassageReaction.Follow;
        }
        return false;
    }

    internal static void Handle(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.Multiverse is null || evt.Payload is not { } payload) return;
        if (payload == PassageGround.FadeEvent)
        {
            world.TouchMultiverse().Faded(world.CurrentDate.TotalMilliseconds);
            return;
        }
        string[] parts = payload.Split('|');
        if (parts[0] == LostInTime.OverheardEvent)
        {
            LostInTime.Lived(world, new NpcId(long.Parse(parts[1], CultureInfo.InvariantCulture)));
            return;
        }
        if (Portals.Handle(world, ctx, parts)) return;
        if (parts[0] == Signatures.DayEvent)
        {
            Signatures.Day(world, ctx, new NpcId(long.Parse(parts[1], CultureInfo.InvariantCulture)), long.Parse(parts[2], CultureInfo.InvariantCulture));
            return;
        }
        if (parts[0] == Alterations.NoticeEvent)
        {
            Alterations.Notice(world, ctx, long.Parse(parts[1], CultureInfo.InvariantCulture));
            return;
        }
        if (parts[0] == Guardians.ReviewEvent)
        {
            Guardians.Review(world, ctx, long.Parse(parts[1], CultureInfo.InvariantCulture));
            return;
        }
        var id = new NpcId(long.Parse(parts[0], CultureInfo.InvariantCulture));
        long number = long.Parse(parts[1], CultureInfo.InvariantCulture), at = evt.TargetMs;
        if (Current(world, id, number) is not { } crossing) return;
        if (world.FindNpc(id) is not { } npc) // já não faz parte do mundo
        {
            world.TouchMultiverse().Ended(id);
            return;
        }
        if (Interrupted(world, ctx, npc, crossing)) return;
        if (crossing.RunMs <= at) PassageWitnesses.Run(world, ctx, npc, Current(world, id, number)!, at);
        Advance(world, ctx, id, number, at);
        if (Current(world, id, number) is { } still) Schedule(world, ctx, still, at);
    }

    /// <summary>A travessia de <paramref name="npc"/> com este número, se ainda corre.</summary>
    private static OngoingCrossing? Current(WorldState world, NpcId npc, long number) =>
        world.Multiverse!.OngoingOf(npc) is { PausedMs: null } crossing && crossing.Number == number ? crossing : null;

    /// <summary>Passa pelas etapas que acabaram até <paramref name="atMs"/>; o que a interrompeu no caminho vale antes do fim da etapa.</summary>
    private static void Advance(WorldState world, TickContext ctx, NpcId id, long number, long atMs)
    {
        while (Current(world, id, number) is { } crossing && crossing.EndsMs <= atMs)
        {
            if (world.FindNpc(id) is not { } npc || Interrupted(world, ctx, npc, crossing)) return;
            crossing = Current(world, id, number)!;
            switch (crossing.Step)
            {
                case PassageStep.Prepare:
                    Enter(world, ctx, npc, crossing, PassageStep.Open, crossing.EndsMs);
                    break;
                case PassageStep.Open:
                    var rule = Portals.RuleFor(npc, RulesOf(world, crossing));
                    if (rule is not null && !Portals.Fits(world, npc)) // cercaram-no enquanto a abria: nada se abre, e nada se cobra
                    {
                        NoRoom(world, ctx, npc, crossing);
                        break;
                    }
                    if (Cede(world, ctx, npc, crossing) is not { } open) break;
                    if (rule is { } portal)
                    {
                        End(world, open);
                        Portals.Open(world, ctx, npc, open, portal);
                        break;
                    }
                    Enter(world, ctx, npc, open, PassageStep.Pass, open.EndsMs);
                    break;
                case PassageStep.Pass:
                    Ask(world, npc, crossing, crooked: false, PassageWitnesses.Beside(world, npc, crossing));
                    break;
                default:
                    End(world, crossing);
                    break;
            }
        }
    }

    private static void Enter(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, PassageStep step, long atMs)
    {
        var rules = RulesOf(world, crossing);
        var stage = rules.Stage(step);
        crossing = crossing with { Step = step, SinceMs = atMs, EndsMs = atMs + stage.Ms, Health = npc.Health };
        world.TouchMultiverse().Put(crossing);
        if (stage.Costs.Count > 0)
        {
            var paid = ExtraordinaryInvocationEngine.PayCosts(world, ctx, npc, crossing.Source, stage.Costs, use: false); // a travessia é um uso só: quem cansa e fere é a abertura
            if (!paid.IsSuccess)
            {
                Break(world, ctx, npc, crossing, BreakCause.Energy);
                return;
            }
            if (!npc.IsAlive) // o preço da etapa o matou: a travessia acaba aqui, sem etapa nova para ninguém ver
            {
                End(world, crossing);
                return;
            }
            crossing = crossing with { Costs = [.. crossing.Costs ?? [], .. paid.Value!], Health = npc.Health };
            world.TouchMultiverse().Put(crossing);
        }
        ctx.LogEvent(WorldEventKind.PassageStage, string.Create(CultureInfo.InvariantCulture,
            $"{npc.Id.Value}|{crossing.Passage}|{step}|{crossing.Cell.X}|{crossing.Cell.Y}"), sourceSystem: Crossing.SourceSystem);
        PassageWitnesses.Notice(world, ctx, npc, crossing, stage, atMs);
    }

    /// <summary>#1453: <paramref name="npc"/> cruzou <paramref name="portal"/>: a história já cedeu a quem o abriu, e o que falta é passar.</summary>
    internal static void EnterPortal(WorldState world, TickContext ctx, Npc npc, WorldPortal portal)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        StandStill(world, ctx, npc);
        Enter(world, ctx, npc, new OngoingCrossing(npc.Id, world.TouchMultiverse().TakeCrossingNumber(), portal.Passage, portal.Source, PassageStep.Pass, now, now,
            PlayerGround.PoseOf(world, npc), npc.Health, portal.ToMs, portal.ToSeed, portal.LineName, Spent: portal.Spent, Costs: portal.Costs, Rolled: portal.Rolled, Rules: portal.Rules,
            Portal: portal.Number), PassageStep.Pass, now);
        Start(world, ctx, npc.Id, now);
    }

    /// <summary>Um evento só por travessia, no próximo instante dela: o passo de quem corre, o fim da etapa ou a próxima olhada. Assim, no passo de uma
    /// hora, quem chegaria antes do fim da etapa chega antes dele.</summary>
    private static void Schedule(WorldState world, TickContext ctx, OngoingCrossing crossing, long atMs)
    {
        long next = Math.Min(crossing.EndsMs, Math.Max(atMs, world.CurrentDate.TotalMilliseconds) + CheckMs);
        if (crossing.RunMs is { } run) next = Math.Min(next, run);
        ctx.ScheduleEventAtMs(next, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{crossing.Npc.Value}|{crossing.Number}"));
    }

    /// <summary>Começou agora: marca o primeiro instante, se o começo já não a interrompeu.</summary>
    private static void Start(WorldState world, TickContext ctx, NpcId npc, long atMs)
    {
        if (world.Multiverse!.OngoingOf(npc) is { PausedMs: null } crossing) Schedule(world, ctx, crossing, atMs);
    }

    private static void NoRoom(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing)
    {
        End(world, crossing);
        world.TouchMultiverse().Tell(npc.Id, new PassageEnd(world.CurrentDate.TotalMilliseconds, crossing.Step, BreakCause.NoRoom, 0, true, crossing.Paid));
        CrossingRoll.Refund(world, ctx, npc, new CrossingPrice(crossing.Costs ?? [], null));
    }

    /// <summary>O fim da abertura: a história cede ou não. Nulo = não cedeu, e a travessia acabou ali (o ferimento é o de sempre).</summary>
    private static OngoingCrossing? Cede(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing)
    {
        var attempt = CrossingRoll.Attempt(world, ctx, npc, crossing.ToMs);
        if (crossing.Artifact is { } resource && world.Multiverse!.Rules.Artifacts.FirstOrDefault(a => a.ResourceId == resource) is { } artifact)
            crossing = crossing with { Spent = CrossingMeans.Spend(world, npc, artifact, attempt.Result)?.Id };
        if (attempt.Opened) return crossing with { Rolled = attempt };
        End(world, crossing);
        if (npc.ControllerId is not null) world.TouchMultiverse().Tell(npc.Id, new PassageEnd(world.CurrentDate.TotalMilliseconds, crossing.Step, null, attempt.Injury, false, crossing.Paid));
        return null;
    }

    /// <summary>Do outro lado: quem o leva é o hospedeiro, logo depois deste passo.</summary>
    private static void Ask(WorldState world, Npc npc, OngoingCrossing crossing, bool crooked, IReadOnlyList<NpcId> with)
    {
        End(world, crossing);
        var rolled = crossing.Rolled!.Value;
        world.TouchMultiverse().Request(new CrossingRequest(npc.Id, crossing.EndsMs, crossing.Source, crossing.ToMs, crossing.Costs,
            crooked ? rolled with { Result = ResolutionResult.PartialSuccess } : rolled, crossing.ToSeed, crossing.LineName, crossing.Spent, crossing.Passage, crooked,
            with.Count == 0 ? null : with, Portal: crossing.Portal));
    }

    private static void End(WorldState world, OngoingCrossing crossing)
    {
        world.TouchMultiverse().Ended(crossing.Npc);
        if (world.FindNpc(crossing.Npc) is { IsAlive: true } npc) PlayerCommands.WakeNow(world, npc);
        foreach (var witness in crossing.Witnesses ?? [])
            if (witness.Reaction != PassageReaction.Remember && (world.FineTime || witness.Reaction != PassageReaction.Flee) && world.FindNpc(witness.Npc) is { } other) PlayerCommands.WakeNow(world, other);
    }

    /// <summary>Alguma coisa a interrompeu agora? Verdadeiro também se ela acabou com a pessoa.</summary>
    private static bool Interrupted(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing)
    {
        if (!npc.IsAlive)
        {
            world.TouchMultiverse().Ended(npc.Id);
            return true;
        }
        var rules = RulesOf(world, crossing);
        if (crossing.Health - npc.Health >= rules.HurtFrom && Break(world, ctx, npc, crossing, BreakCause.Injury)) return true;
        if (HeldByOther(world, npc) && Break(world, ctx, npc, crossing, BreakCause.Held)) return true;
        if (crossing.Step == PassageStep.Arrive) return false;
        if (Drained(world, npc, crossing) && Break(world, ctx, npc, crossing, BreakCause.Energy)) return true;
        return Leaves(world, ctx, npc, crossing, rules) && Break(world, ctx, npc, crossing, BreakCause.GiveUp);
    }

    /// <summary>Alguém acabou de segurar ou de derrubar (#1191) quem atravessa: não espera a próxima olhada. Verdadeiro se isso a interrompeu.</summary>
    internal static bool OnHeld(WorldState world, TickContext ctx, Npc npc) =>
        world.Multiverse?.Ongoing is not null && world.Multiverse.OngoingOf(npc.Id) is { PausedMs: null } crossing && HeldByOther(world, npc)
            && Break(world, ctx, npc, crossing, BreakCause.Held);

    /// <summary>Seguro por alguém, ou arrancado do lugar por um impacto (#1191): não é ele que desiste.</summary>
    private static bool HeldByOther(WorldState world, Npc npc) => PowerCombat.IsHeld(world, npc) && npc.Combat!.HeldBy != npc.Id.Value || Impacts.Down(world, npc);

    /// <summary>Sem forças (dormiu, desmaiou) ou, enquanto a passagem ainda se faz, sem o poder ou o objeto que a abre.</summary>
    private static bool Drained(WorldState world, Npc npc, OngoingCrossing crossing) =>
        npc.CurrentAction == ActionType.Sleep || Objects.Fainting.Down(npc)
        || crossing.Step is PassageStep.Prepare or PassageStep.Open && !CrossingMeans.Still(world, npc, crossing);

    /// <summary>Saiu do lugar (no passo fino, em que o corpo anda de verdade) ou, sem ninguém a conduzi-lo, teve medo demais.</summary>
    private static bool Leaves(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, PassageRules rules) =>
        (world.FineTime || npc.ControllerId is not null) && PlayerGround.PoseOf(world, npc) != crossing.Cell
        || npc.ControllerId is null && rules.GiveUpFear < 1 && world.NeedsRules.Psyche.Enabled
            && PsycheMechanic.AffectOf(world, npc, ctx.CurrentTick).Fear >= rules.GiveUpFear;

    /// <summary>Aplica o que o dado declara para esta causa nesta etapa; falso = nada declarado, e ela segue.</summary>
    internal static bool Break(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, BreakCause cause)
    {
        if (RulesOf(world, crossing).Stage(crossing.Step).Breaks.Of(cause) is not { } result) return false;
        int injury = Math.Min(result.Injury, Math.Max(0, npc.Health - 1));
        if (injury > 0) npc.SetHealth(npc.Health - injury);
        if (result.DazeMs > 0) Daze(world, npc, world.CurrentDate.TotalMilliseconds + result.DazeMs);
        ctx.LogEvent(WorldEventKind.PassageBroken, string.Create(CultureInfo.InvariantCulture,
            $"{npc.Id.Value}|{cause}|{crossing.Step}|{injury}|{(result.Swept ? 1 : 0)}|{(cause == BreakCause.Held ? HolderOf(npc) : 0)}"), sourceSystem: Crossing.SourceSystem);
        if (result.Swept)
        {
            Ask(world, npc, crossing, crooked: true, []);
            return true;
        }
        End(world, crossing);
        if (npc.ControllerId is not null) world.TouchMultiverse().Tell(npc.Id, new PassageEnd(world.CurrentDate.TotalMilliseconds, crossing.Step, cause, injury, result.Refund, crossing.Paid));
        if (result.Refund) CrossingRoll.Refund(world, ctx, npc, new CrossingPrice(crossing.Costs ?? [], crossing.Spent is { } spent ? new Domain.Geography.ResourceType(spent) : null));
        return true;
    }

    private static long HolderOf(Npc npc) => npc.Combat is not { } combat ? 0 : combat.HeldBy != npc.Id.Value ? combat.HeldBy : combat.Thrown?.By ?? 0;

    /// <summary>Tonto: não sai do lugar até <paramref name="untilMs"/> (quem o prende é ele mesmo).</summary>
    private static void Daze(WorldState world, Npc npc, long untilMs)
    {
        if (npc.Combat is { } held && held.HeldUntilMs >= untilMs && HeldByOther(world, npc)) return;
        npc.SetCombat((npc.Combat ?? new CombatState()) with { HeldUntilMs = untilMs, HeldBy = npc.Id.Value });
    }

    /// <summary>Para o que fazia e fica de pé onde está.</summary>
    private static void StandStill(WorldState world, TickContext ctx, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.CurrentAction == ActionType.Travel)
        {
            var (here, left) = (PlayerGround.PoseOf(world, npc), npc.CurrentLocation);
            npc.SetCurrentActionAtMs(ActionType.Idle, now);
            npc.MoveTo(here, ctx.CurrentTick);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201
        }
        if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, Run = false, AtMs = now });
    }

    /// <summary>A última etapa, já no universo de destino: a tontura de quem chegou, com quem está em volta percebendo.</summary>
    internal static void Land(WorldState world, TickContext ctx, Npc body, CapsulePassage passage)
    {
        var rules = passage.Rules;
        Portals.Land(world, ctx, body, passage);
        AtOwnPace(world, body);
        long now = world.CurrentDate.TotalMilliseconds;
        if (rules.Arrive.Ms > 0) Daze(world, body, now + rules.Arrive.Ms);
        Enter(world, ctx, body, new OngoingCrossing(body.Id, world.TouchMultiverse().TakeCrossingNumber(), rules.Id, "", PassageStep.Arrive, now, now,
            PlayerGround.PoseOf(world, body), body.Health, Rules: rules), PassageStep.Arrive, now);
        Start(world, ctx, body.Id, now);
    }

    /// <summary>O personagem saiu do mundo com quem o joga: a etapa espera a volta dele no ponto em que estava.</summary>
    internal static void Pause(WorldState world, NpcId npc)
    {
        if (world.Multiverse?.OngoingOf(npc) is { PausedMs: null } crossing)
            world.TouchMultiverse().Put(crossing with { PausedMs = Math.Max(0, crossing.EndsMs - world.CurrentDate.TotalMilliseconds) });
    }

    internal static void Resume(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Multiverse?.OngoingOf(npc.Id) is not { PausedMs: { } left } crossing) return;
        long now = world.CurrentDate.TotalMilliseconds;
        // número novo: o que estava agendado antes de sair não o alcança
        crossing = crossing with { PausedMs = null, RunMs = crossing.Witnesses?.Any(w => w.Moves > 0) == true ? now : null, Number = world.TouchMultiverse().TakeCrossingNumber(), EndsMs = now + left, SinceMs = now + left - RulesOf(world, crossing).Stage(crossing.Step).Ms, Health = npc.Health };
        world.TouchMultiverse().Put(crossing);
        Schedule(world, ctx, crossing, now);
    }

    /// <summary>Dado por morto fora do mundo, ou levado para outro universo no meio dela: ninguém volta para acabá-la.</summary>
    internal static void Drop(WorldState world, NpcId npc)
    {
        LostInTime.Forget(world, npc);
        if (world.Multiverse?.OngoingOf(npc) is { } crossing) End(world, crossing);
    }
}
