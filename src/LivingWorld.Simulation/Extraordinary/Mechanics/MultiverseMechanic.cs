using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>Poder que abre caminho entre universos (#690, ADR-0068): <c>multiverse.jump:&lt;dias&gt;</c> volta no tempo e
/// <c>multiverse.cross</c> vai a outro universo. O poder só pede: a travessia fica em <see cref="MultiverseState.Requests"/> e quem a
/// leva adiante é o hospedeiro, porque um mundo não enxerga os outros.</summary>
public sealed class MultiverseMechanic : ExtraordinaryMechanic
{
    public const string JumpPrefix = "multiverse.jump:";
    public const string CrossToken = "multiverse.cross";

    public override string Prefix => "multiverse.";
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>Dias para trás (1 ou mais).</summary>
    public static readonly ExtraordinaryPrimitive<int> Jump = new(
        JumpPrefix, "multiverse.jump:<dias>", false, "carrier",
        static token => int.TryParse(token.AsSpan(JumpPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int days) && days > 0
            ? Result<int>.Ok(days) : Result<int>.Fail($"Effects: alvo não suportado '{token}'"));

    public static readonly ExtraordinaryPrimitive<bool> Cross = new(
        CrossToken, "multiverse.cross", false, "carrier",
        static token => token == CrossToken ? Result<bool>.Ok(true) : Result<bool>.Fail($"Effects: alvo não suportado '{token}'"));

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Jump, Cross];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var days = Jump.Parse(declaration);
        if (!days.IsSuccess && !Cross.Accepts(declaration)) return Result<PreparedMutation?>.Fail($"Effects: alvo não suportado '{declaration}'");
        var world = ctx.World;
        if (world.Multiverse is not { } state) return Result<PreparedMutation?>.Fail("Multiverse: este mundo não liga o bloco no cenário");
        var carrier = ctx.Carrier.Id;
        if (state.Requests.Any(r => r.Npc == carrier) || state.OngoingOf(carrier) is not null) return Result<PreparedMutation?>.Fail("Multiverse: já há uma travessia aberta");
        long now = world.CurrentDate.TotalMilliseconds;
        long? to = days.IsSuccess ? Math.Max(0, now - days.Value * (long)world.Calendar.HoursPerDay * WorldMillis.PerHour) : null;
        if (Passages.For(world, ctx.Carrier, ctx.Invocation.PowerId, null) is { } passage) // #1166: leva tempo, e pode ser interrompida
            return Passages.Refusal(world, ctx.Tick, ctx.Carrier, passage, ctx.Invocation.PowerId, world.Extraordinary.Descriptors.FirstOrDefault(d => d.Id == ctx.Invocation.PowerId)?.Costs ?? []) is { } refused ? Result<PreparedMutation?>.Fail(refused)
                : Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ => Passages.Begin(world, ctx.Tick, ctx.Carrier, passage, ctx.Invocation.PowerId, to)));
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ =>
            world.TouchMultiverse().Request(new CrossingRequest(carrier, now, ctx.Invocation.PowerId, to))));
    }
}
