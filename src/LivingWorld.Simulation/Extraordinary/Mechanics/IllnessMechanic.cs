using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>#305: <c>illness.ease:&lt;n&gt;</c>: as mãos em quem está doente tiram <c>n</c>% do que falta da doença, pelo mesmo caminho do tratamento do posto de saúde (<see cref="Illness"/>).
/// Pede um alvo ao alcance do braço. Quem não está doente, ou já teve esta doença aliviada, não gasta o dom de ninguém: o uso falha antes do custo.</summary>
public sealed class IllnessEaseMechanic : ExtraordinaryMechanic
{
    public const string Key = "illness.ease:";

    public override string Prefix => Key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>Parser único de <c>illness.ease:&lt;n&gt;</c> (n inteiro de 1 a 100).</summary>
    public static readonly ExtraordinaryPrimitive<int> EaseToken = new(
        Key, Key + "<1-100>", false, "target", PrimitiveSyntax.From<int>(
            static (string token, out int percent) =>
            {
                percent = 0;
                return token.StartsWith(Key, StringComparison.Ordinal)
                    && int.TryParse(token.AsSpan(Key.Length), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out percent) && percent is >= 1 and <= 100;
            },
            static token => $"Effects: '{token}' não segue {Key}<1-100>"), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } = [EaseToken];

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var parsed = EaseToken.Parse(declaration);
        if (!parsed.IsSuccess) return Result<PreparedMutation?>.Fail(parsed.Error!);
        long now = ctx.Tick.CurrentMs;
        var (world, target) = (ctx.World, ctx.Target);
        if (!Illness.CanEase(world, target, now)) return Result<PreparedMutation?>.Fail($"npcId: {target.Name} não tem doença que o dom ainda alivie");
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, resolution =>
        {
            if (Illness.Ease(world, target, ExtraordinaryMechanicSupport.ScaledAmount(parsed.Value, resolution) / 100.0, now))
                FaithMechanic.Practiced(world, target, Domain.Objects.FaithRules.Relief, now); // a fé de quem foi aliviado
        }));
    }
}
