using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>#1370: <c>combat.weak:&lt;tipo|all&gt;:&lt;%&gt;</c>: contínuo; o contrário de <c>combat.resist</c>: aquele dano fere tantos por cento a mais (o soco, a
/// queda e o atropelo são <c>impact</c>). É o preço de um corpo: numa forma, vem e vai com ela.</summary>
public sealed class CombatWeakMechanic : ExtraordinaryMechanic
{
    public const string Key = "combat.weak";
    private const double Most = 900;
    private const string Format = "combat.weak:<tipo|all>:<%>";
    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<PowerResist> Weak = new(Key, Format, false, "carrier", PrimitiveSyntax.From<PowerResist>(
        (string token, out PowerResist weak) =>
        {
            bool ok = TypedNumbers.TryRead(token, Key, 1, out string type, out var n);
            weak = ok ? new PowerResist(type, n[0]) : default;
            return ok && weak.Percent <= Most;
        },
        token => $"Effects: '{token}' não segue {Format}"), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Weak];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        Weak.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}
