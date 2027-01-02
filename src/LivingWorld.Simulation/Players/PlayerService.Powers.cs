using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>ADR-0073: o jogador usa os poderes do corpo pela mesma entrada do NPC (<see cref="PowerCommands"/>): aqui só ficam quem conduz,
/// a vontade da pessoa possuída e o registro para o replay.</summary>
public sealed partial class PlayerService
{
    internal const string ChargeOn = "on", ChargeOff = "off", HeldOn = "held", HeldCancel = "cancel", FocusOn = "focus", FocusOff = "unfocus";

    /// <summary>Lista os poderes, as formas e a energia do corpo do jogador; nulo se ele não conduz ninguém. Só lê.</summary>
    public PowersView? Powers(WorldState world, string playerId) =>
        PlayerCommands.ControlledBy(world, playerId) is { } npc ? PowersView.Of(world, Context(world), npc) : null;

    /// <summary>Usa um poder em si, numa pessoa ou numa célula. A recusa por outro motivo não muda o mundo e não entra no registro. A recusa da vontade (posse comum) entra no registro como a do golpe.</summary>
    /// <param name="seenDeathPercent">#1158: o risco de morrer que o jogador leu (%); se já é maior, recusa.</param>
    /// <param name="aloft">#1308: só vale para quem já voa por este poder, e sem altura fica na de agora: quem solta a tecla ao pousar não decola de novo.</param>
    /// <param name="held">#1452: segurando (<c>true</c>, repetido enquanto segura) ou soltou (<c>false</c>); só muda o poder que age segurando ou que carrega (<see cref="PowerHolds"/>).</param>
    /// <param name="cancel">#1452: desistiu do que segurava (perdeu o foco, abriu uma janela, trocou de poder): acaba sem sair.</param>
    /// <param name="pace">Quantas vezes o relógio do jogador o mundo anda agora: os avisos de quem segura vêm no tempo dele.</param>
    public Result<PowerUseResult> UsePower(WorldState world, string playerId, string powerId, long? target, int? x, int? y, double? heightM = null, double? seenDeathPercent = null, bool aloft = false, bool? held = null, bool cancel = false, double pace = 1, double? pitch = null)
    {
        if (!cancel && !aloft && PlayerCommands.ControlledBy(world, playerId) is { } falling && PowerMobility.Dropping(world, falling, powerId)) // #1361: dois toques de novo, caindo
        {
            if (PlayerCommands.PossessedByPower(world, falling) is { } taken) return Result<PowerUseResult>.Fail(taken.Error!);
            if (PowerCommands.BodyRefusal(world, falling, powerId) is { } unable) return Result<PowerUseResult>.Fail(unable);
            PowerMobility.Catch(world, Context(world), falling, powerId);
            Record(world, playerId, PlayerCommandKind.UsePower, falling.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.UsePower, PowerId: powerId, HeightM: heightM));
            return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, true, null, 0));
        }
        var body = BodyFor(world, playerId, ActionType.UsePower);
        if (!body.IsSuccess) return Result<PowerUseResult>.Fail(body.Error!);
        var npc = body.Value!;
        if (aloft && !cancel)
        {
            if (!PowerCommands.Flies(world, npc, powerId)) return Result<PowerUseResult>.Fail($"{PlayerCommands.Conflict} movement: {npc.Name} já não está voando");
            heightM ??= Math.Round(PowerMobility.HeightM(world, npc), 2); // a altura de agora é a do motor; o registro guarda o número
        }
        var ctx = Context(world);
        NpcId? aimed = target is { } id ? new NpcId(id) : null;
        CellCoord? cell = x is { } cx && y is { } cy ? new CellCoord(cx, cy) : null;
        var power = PowerEffects.Find(world, powerId);
        if (cancel)
        {
            if (PowerCommands.Flies(world, npc, powerId)) // #1361: desliga o voo
            {
                PowerMobility.LetFall(world, ctx, npc);
                Record(world, playerId, PlayerCommandKind.UsePower, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.UsePower, PowerId: powerId, Verb: HeldCancel));
                return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, true, null, 0));
            }
            if (power is not null && world.CarrierOf(npc.Id)?.Runtime?.Held?.PowerId == power.Id)
            {
                PowerHolds.Stop(world, npc, power);
                Record(world, playerId, PlayerCommandKind.UsePower, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.UsePower, PowerId: powerId, Verb: HeldCancel));
            }
            return Result<PowerUseResult>.Ok(new PowerUseResult(powerId, true, null, 0));
        }
        int? paced = held is not null && pace > 1 ? (int)Math.Min(3600, Math.Ceiling(pace)) : null;
        long keep = PowerHolds.KeepFor(paced ?? 1);
        string manner = held is null || power is null || !world.FineTime ? PowerHolds.Tap : PowerHolds.MannerOf(power);
        if (Holding(world, ctx, npc, power, manner, aimed, cell, held, keep, pitch) is { } more)
        {
            if (more.IsSuccess)
                Record(world, playerId, PlayerCommandKind.UsePower, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.UsePower,
                    PowerId: powerId, TargetId: target, Dx: x, Dy: y, Verb: HeldOn, Held: held, Pace: paced, Pitch: pitch));
            return more;
        }
        if (PowerCommands.Refusal(world, ctx, npc, powerId, aimed, cell, heightM) is { } refused)
            return Result<PowerUseResult>.Fail(PowerCatalogData.Embedded.Explain(refused, power?.Effects ?? [])!);
        if (seenDeathPercent is not null && PowerPriceView.RiskRefusal(PowerPriceView.OfUse(world, ctx, npc, PowerEffects.Find(world, powerId)!), seenDeathPercent) is { } risen)
            return Result<PowerUseResult>.Fail(risen);
        // a vontade pesa todos os que o uso machucaria, mire o jogador na pessoa ou no chão ao lado dela
        var victims = PowerCommands.Victims(world, npc, powerId, aimed, cell, pitch);
        string? unwilling = null;
        for (int i = 0; i < victims.Count && unwilling is null; i++) unwilling = PlayerCommands.HarmRefusal(world, npc, victims[i], ctx.CurrentTick);
        bool home = PossessorLore.SeesHome(world, npc); // #209: o salto ou o voo pode tirá-lo de casa
        long? firstCase = world.Crime?.NextCaseId;
        var result = unwilling is null ? PowerCommands.Use(world, ctx, npc, powerId, aimed, cell, heightM, pitch) : Result<PowerUseResult>.Fail(unwilling);
        if (result is { IsSuccess: true, Value.Applied: true })
            foreach (var hurt in victims) PossessionWitness.OnStrike(world, ctx, npc, hurt); // AD-197f: quem convive estranha, como no golpe
        if (result.IsSuccess || unwilling is not null)
        {
            if (result.IsSuccess)
            {
                if (manner == PowerHolds.Hold && held == true && result.Value!.Applied && npc.IsAlive) PowerHolds.Begin(world, npc, power!, keep, firstCase);
                LiftedPeople.Escaped(world, npc); // #1361
                EndSkipOnCommand(world, playerId);
                PossessorLore.RememberHome(world, npc, home);
            }
            Record(world, playerId, PlayerCommandKind.UsePower, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.UsePower,
                PowerId: powerId, TargetId: target, Dx: x, Dy: y, HeightM: heightM, Refused: unwilling is not null, Reason: unwilling, Held: held, Pace: paced, Pitch: pitch));
        }
        return result;
    }

    /// <summary>#1452: a parte do uso que não é um uso novo: carregar, continuar segurando ou soltar o que age enquanto se segura. Nulo = é um uso como os outros.</summary>
    private static Result<PowerUseResult>? Holding(
        WorldState world, TickContext ctx, Npc npc, PowerDescriptor? power, string manner, NpcId? target, CellCoord? cell, bool? held, long keep, double? pitch)
    {
        if (manner == PowerHolds.Tap) return null;
        var kept = Result<PowerUseResult>.Ok(new PowerUseResult(power!.Id, true, null, 0));
        bool live = PowerHolds.Live(world, npc.Id, power.Id, keep);
        if (held == false)
        {
            if (manner == PowerHolds.Charge) return null; // solta: é agora que ele sai
            PowerHolds.Stop(world, npc, power);
            return kept;
        }
        if (!live && manner == PowerHolds.Hold) return null;
        if ((live ? PowerCommands.BodyRefusal(world, npc, power.Id) : PowerCommands.UseRefusal(world, ctx, npc, power.Id)) is { } refused)
            return Result<PowerUseResult>.Fail(PowerCatalogData.Embedded.Explain(refused, power.Effects)!);
        if (manner == PowerHolds.Charge)
        {
            PowerHolds.Begin(world, npc, power, keep);
            return kept;
        }
        foreach (var victim in PowerCommands.Victims(world, npc, power.Id, target, cell, pitch)) // a vontade de quem é possuído vale a cada instante
            if (PlayerCommands.HarmRefusal(world, npc, victim, ctx.CurrentTick) is { } unwilling) return Result<PowerUseResult>.Fail(unwilling);
        return Result<PowerUseResult>.Ok(PowerHolds.Go(world, ctx, npc, power, target, cell, keep, pitch));
    }

    /// <summary>Começa ou para de carregar a energia.</summary>
    public Result<Unit> Charge(WorldState world, string playerId, bool on)
    {
        var body = BodyFor(world, playerId, ActionType.UsePower);
        if (!body.IsSuccess) return Result<Unit>.Fail(body.Error!);
        var result = PowerCommands.Charge(world, Context(world), body.Value!, on);
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Charge, body.Value!.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Charge, Verb: on ? ChargeOn : ChargeOff));
        return result;
    }

    /// <summary>#1369: liga ou desliga a câmera lenta (<c>time.focus</c>); no registro é um <see cref="PlayerCommandKind.Charge"/> com outro verbo.</summary>
    public Result<Unit> Focus(WorldState world, string playerId, bool on)
    {
        var body = BodyFor(world, playerId, ActionType.UsePower);
        if (!body.IsSuccess) return Result<Unit>.Fail(body.Error!);
        var result = PowerCommands.Focus(world, Context(world), body.Value!, on);
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Charge, body.Value!.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Charge, Verb: on ? FocusOn : FocusOff));
        return result;
    }

    /// <summary>Assume uma forma, ou volta ao corpo de sempre com <paramref name="formId"/> nulo.</summary>
    /// <param name="seenDeathPercent">#1158: o risco de morrer que o jogador leu (%); se já é maior, recusa.</param>
    public Result<Unit> Form(WorldState world, string playerId, string? formId, double? seenDeathPercent = null)
    {
        var body = BodyFor(world, playerId, ActionType.UsePower);
        if (!body.IsSuccess) return Result<Unit>.Fail(body.Error!);
        var ctx = Context(world);
        if (seenDeathPercent is not null && formId is not null && world.CarrierOf(body.Value!.Id) is { } carrier && PowerForms.Find(world, carrier, formId) is { } found
            && PowerPriceView.RiskRefusal(PowerPriceView.Of(world, ctx, body.Value, found.Power, found.Form.Costs), seenDeathPercent) is { } risen) return Result<Unit>.Fail(risen);
        var result = PowerCommands.Form(world, ctx, body.Value!, formId);
        if (result.IsSuccess)
        {
            EndSkipOnCommand(world, playerId);
            Record(world, playerId, PlayerCommandKind.Form, body.Value!.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Form, Interaction: formId));
        }
        return result.IsSuccess ? result : Result<Unit>.Fail(PowerCatalogData.Embedded.Explain(result.Error, [])!);
    }

    private static Result<Npc> BodyFor(WorldState world, string playerId, ActionType action)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Npc>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if (PlayerCommands.PossessedByPower(world, npc) is { } taken) return Result<Npc>.Fail(taken.Error!);
        return AwayRefusal(world, npc, action) is { } away ? Result<Npc>.Fail(away) : Result<Npc>.Ok(npc);
    }
}
