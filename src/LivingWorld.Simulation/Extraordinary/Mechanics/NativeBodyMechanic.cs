using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>A gravidade (g) e a luz da estrela (1 = a de costume) para que o corpo foi feito.</summary>
public readonly record struct PowerNative(double GravityG, double Star);

/// <summary><c>body.native:&lt;g&gt;:&lt;estrela&gt;</c>: contínuo e herdável como qualquer poder; a diferença para o ambiente daqui dá ou tira força, rapidez e
/// energia do sol (ADR-0073).</summary>
public sealed class NativeBodyMechanic : ExtraordinaryMechanic
{
    public const string Key = "body.native";
    private const string Format = "body.native:<g>:<estrela>";
    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<PowerNative> Native = new(Key, Format, false, "carrier", PrimitiveSyntax.From<PowerNative>(
        (string token, out PowerNative native) =>
        {
            bool ok = TokenNumbers.TryRead(token, Key, 2, 0, out var n);
            native = ok ? new PowerNative(n[0], n[1]) : default;
            return ok;
        },
        token => $"Effects: '{token}' não segue {Format}"), allowTyped: false);

    /// <summary>#697: o corpo é o de onde a pessoa veio (<c>Cosmos.Strangers</c>); quem é daqui não muda.</summary>
    public const string OriginToken = "body.native:origin";
    public static readonly ExtraordinaryPrimitive<bool> Origin = new(Key, OriginToken, false, "carrier", PrimitiveSyntax.Flag(OriginToken), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [Native, Origin];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration) =>
        declaration == OriginToken ? Result<PreparedMutation?>.Ok(null) : Native.Parse(declaration) is { IsSuccess: false, Error: { } error } ? Result<PreparedMutation?>.Fail(error) : Result<PreparedMutation?>.Ok(null);
}
