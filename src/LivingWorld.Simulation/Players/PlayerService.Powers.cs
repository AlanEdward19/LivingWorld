using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;

namespace LivingWorld.Simulation.Players;

/// <summary>ADR-0073: o jogador usa os poderes do corpo pela mesma entrada do NPC (<see cref="PowerCommands"/>): aqui só ficam quem conduz,
/// a vontade da pessoa possuída e o registro para o replay.</summary>
public sealed partial class PlayerService
{
    internal const string ChargeOn = "on", ChargeOff = "off", FocusOn = "focus", FocusOff = "unfocus";

    /// <summary>Lista os poderes, as formas e a energia do corpo do jogador; nulo se ele não conduz ninguém. Só lê.</summary>
    public PowersView? Powers(WorldState world, string playerId) =>
        PlayerCommands.ControlledBy(world, playerId) is { } npc ? PowersView.Of(world, Context(world), npc) : null;

    /// <summary>Usa um poder em si, numa pessoa ou numa célula. A recusa por outro motivo não muda o mundo e não entra no registro. A recusa da vontade (posse comum) entra no registro como a do golpe.</summary>
    /// <param name="seenDeathPercent">#1158: o risco de morrer que o jogador leu (%); se já é maior, recusa.</param>
    /// <param name="aloft">#1308: só vale para quem já voa por este poder, e sem altura fica na de agora: quem solta a tecla ao pousar não decola de novo.</param>
    public Result<PowerUseResult> UsePower(WorldState world, string playerId, string powerId, long? target, int? x, int? y, double? heightM = null, double? seenDeathPercent = null, bool aloft = false)
    {
        var body = BodyFor(world, playerId, ActionType.UsePower);
        if (!body.IsSuccess) return Result<PowerUseResult>.Fail(body.Error!);
        var npc = body.Value!;
        if (aloft)
        {
            if (!PowerCommands.Flies(world, npc, powerId)) return Result<PowerUseResult>.Fail($"{PlayerCommands.Conflict} movement: {npc.Name} já não está voando");
            heightM ??= Math.Round(PowerMobility.HeightM(world, npc), 2); // a altura de agora é a do motor; o registro guarda o número
        }
        var ctx = Context(world);
        NpcId? aimed = target is { } id ? new NpcId(id) : null;
        CellCoord? cell = x is { } cx && y is { } cy ? new CellCoord(cx, cy) : null;
        if (PowerCommands.Refusal(world, ctx, npc, powerId, aimed, cell, heightM) is { } refused) return Result<PowerUseResult>.Fail(refused);
        if (seenDeathPercent is not null && PowerPriceView.RiskRefusal(PowerPriceView.OfUse(world, ctx, npc, PowerEffects.Find(world, powerId)!), seenDeathPercent) is { } risen)
            return Result<PowerUseResult>.Fail(risen);
        // a vontade pesa todos os que o uso machucaria, mire o jogador na pessoa ou no chão ao lado dela
        var victims = PowerCommands.Victims(world, npc, powerId, aimed, cell);
        string? unwilling = null;
        for (int i = 0; i < victims.Count && unwilling is null; i++) unwilling = PlayerCommands.HarmRefusal(world, npc, victims[i], ctx.CurrentTick);
        bool home = PossessorLore.SeesHome(world, npc); // #209: o salto ou o voo pode tirá-lo de casa
        var result = unwilling is null ? PowerCommands.Use(world, ctx, npc, powerId, aimed, cell, heightM) : Result<PowerUseResult>.Fail(unwilling);
        if (result is { IsSuccess: true, Value.Applied: true })
            foreach (var hurt in victims) PossessionWitness.OnStrike(world, ctx, npc, hurt); // AD-197f: quem convive estranha, como no golpe
        if (result.IsSuccess || unwilling is not null)
        {
            if (result.IsSuccess)
            {
                LiftedPeople.Escaped(world, npc); // #1361
                EndSkipOnCommand(world, playerId);
                PossessorLore.RememberHome(world, npc, home);
            }
            Record(world, playerId, PlayerCommandKind.UsePower, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.UsePower,
                PowerId: powerId, TargetId: target, Dx: x, Dy: y, HeightM: heightM, Refused: unwilling is not null, Reason: unwilling));
        }
        return result;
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
        return result;
    }

    private static Result<Npc> BodyFor(WorldState world, string playerId, ActionType action)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Npc>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if (PlayerCommands.PossessedByPower(world, npc) is { } taken) return Result<Npc>.Fail(taken.Error!);
        return AwayRefusal(world, npc, action) is { } away ? Result<Npc>.Fail(away) : Result<Npc>.Ok(npc);
    }
}
