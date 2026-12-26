using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>Poder que abre caminho entre universos (#690, ADR-0068): <c>multiverse.jump:&lt;dias&gt;</c> volta no tempo e
/// <c>multiverse.cross</c> vai a outro universo. <c>multiverse.tear:&lt;%&gt;</c> junta dois universos à força e <c>multiverse.mend:&lt;%&gt;</c> os
/// afasta (#691). O poder só pede: a travessia fica em <see cref="MultiverseState.Requests"/> e quem a
/// leva adiante é o hospedeiro, porque um mundo não enxerga os outros.</summary>
public sealed class MultiverseMechanic : ExtraordinaryMechanic
{
    public const string JumpPrefix = "multiverse.jump:";
    public const string CrossToken = "multiverse.cross";
    public const string TearPrefix = "multiverse.tear:";
    public const string MendPrefix = "multiverse.mend:";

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

    /// <summary>A força da incursão que abre, em centésimos.</summary>
    public static readonly ExtraordinaryPrimitive<int> Tear = new(TearPrefix, "multiverse.tear:<força em %>", false, "carrier", static token => Percent(token, TearPrefix));

    /// <summary>Quanto tira da força de uma incursão em curso, em centésimos.</summary>
    public static readonly ExtraordinaryPrimitive<int> Mend = new(MendPrefix, "multiverse.mend:<alívio em %>", false, "carrier", static token => Percent(token, MendPrefix));

    private static Result<int> Percent(string token, string prefix) =>
        token.StartsWith(prefix, StringComparison.Ordinal) && int.TryParse(token.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int percent) && percent is > 0 and <= 500
            ? Result<int>.Ok(percent) : Result<int>.Fail($"Effects: alvo não suportado '{token}'");

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Jump, Cross, Tear, Mend];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        if (Tear.TryParse(declaration, out int force) || Mend.Accepts(declaration)) return Boundary(ctx, declaration, force);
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

    /// <summary>Rasgar ou remendar a fronteira: um ato que o hospedeiro leva ao registro na virada do dia.</summary>
    private static Result<PreparedMutation?> Boundary(ExtraordinaryMechanicContext ctx, string declaration, int force)
    {
        var world = ctx.World;
        var npc = ctx.Carrier.Id;
        if (IncursionActs.RulesOf(world) is not { } rules) return Result<PreparedMutation?>.Fail("Multiverse.Incursions: este mundo não liga o bloco no cenário");
        if (force > 0)
        {
            if (IncursionActs.BeingCause(rules, ctx.Invocation.PowerId) is not { } cause) return Result<PreparedMutation?>.Fail("Multiverse.Incursions.Causes: nenhuma causa Being para este poder");
            return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ => IncursionActs.Record(world, IncursionDeedKind.Tear, force / 100.0, cause.Id, npc: npc)));
        }
        if (IncursionActs.Ongoing(world) is not { } incursion) return Result<PreparedMutation?>.Fail("Multiverse.Incursions: não há fenda a fechar aqui");
        Mend.TryParse(declaration, out int relief);
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ => IncursionActs.Record(world, IncursionDeedKind.Mend, relief / 100.0, incursion: incursion.Id, npc: npc)));
    }
}
