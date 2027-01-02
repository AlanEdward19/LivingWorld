using System.Globalization;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Extraordinary.Study;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>#1371: o que se faz de longe com as coisas e com quem se defende: acender, mover, abrir, desarmar, proteger e consertar. Vale para qualquer poder usado por vontade,
/// com ou sem o bloco <c>Study</c>. Cada um diz por que não sai antes de cobrar (<see cref="SpellActs"/>).</summary>
public abstract class SpellMechanic(string key, string format, int numbers, string target) : ExtraordinaryMechanic
{
    public override string Prefix => key;
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    /// <summary>#1440: age em alguém que o uso mira; os outros agem em quem usa ou no lugar, uma vez por uso.</summary>
    internal bool OnPerson { get; } = target == "target";
    public override bool OncePerUse => !OnPerson;

    private readonly ExtraordinaryPrimitive<double[]> _token = new(key, format, false, target, PrimitiveSyntax.From<double[]>(
        (string token, out double[] n) => TokenNumbers.TryRead(token, key, numbers, 0, out n), _ => $"Effects: use '{format}'"), allowTyped: false);

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives => [_token];

    /// <summary>Os números do token, se ele é desta mecânica.</summary>
    internal bool TryRead(string token, out double[] numbers) => _token.TryParse(token, out numbers);

    /// <summary>Confere o alvo sem mudar nada e devolve o que fazer, ou o motivo de não sair.</summary>
    protected abstract Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n);

    public override Result<PreparedMutation?> PrepareEffect(ExtraordinaryMechanicContext ctx, string declaration)
    {
        var read = _token.Parse(declaration);
        if (!read.IsSuccess) return Result<PreparedMutation?>.Fail(read.Error!);
        var plan = Plan(ctx, read.Value!);
        return plan.IsSuccess ? Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ => plan.Value!())) : Result<PreparedMutation?>.Fail(plan.Error!);
    }

    /// <summary>Em outra pessoa, ao alcance e à vista.</summary>
    protected static Result<Action> OnOther(ExtraordinaryMechanicContext ctx, double meters, Action act) =>
        ctx.Target.Id == ctx.Carrier.Id ? No("npcId: diga em quem") : SpellActs.ReachRefusal(ctx.World, ctx.Carrier, ctx.Target, meters) is { } far ? No(far) : Do(act);

    protected static Result<Action> Do(Action act) => Result<Action>.Ok(act);
    protected static Result<Action> No(string why) => Result<Action>.Fail(why);
}

/// <summary><c>spell.light:&lt;minutos&gt;</c>: acende as luzes do cômodo (até a lâmpada queimada) e ilumina quem usa, na rua.</summary>
public sealed class SpellLightMechanic() : SpellMechanic(Key, "spell.light:<minutos>", 1, "carrier")
{
    public const string Key = "spell.light";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) => Do(() => SpellActs.Light(ctx.World, ctx.Carrier, (long)(n[0] * 60_000)));
}

/// <summary><c>spell.move:&lt;alcance m&gt;:&lt;impulso N·s&gt;</c>: empurra quem é o alvo; sem alvo, traz para a mão a coisa caída mais perto da mira.</summary>
public sealed class SpellMoveMechanic() : SpellMechanic(Key, "spell.move:<alcance m>:<impulso N·s>", 2, "target")
{
    public const string Key = "spell.move";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n)
    {
        if (ctx.Target.Id != ctx.Carrier.Id)
            return SpellActs.ReachRefusal(ctx.World, ctx.Carrier, ctx.Target, n[0]) is { } far ? No(far) : Do(() => SpellActs.Push(ctx.World, ctx.Tick, ctx.Carrier, ctx.Target, n[1]));
        return SpellActs.ThingNear(ctx.World, ctx.Carrier, ctx.Invocation.TargetCell, n[0]) is { } thing
            ? Do(() => SpellActs.Fetch(ctx.World, ctx.Tick, ctx.Carrier, thing)) : No("x, y: nada solto ao alcance");
    }
}

/// <summary><c>spell.open:&lt;alcance m&gt;</c>: destranca e abre a porta da rua mais perto da mira.</summary>
public sealed class SpellOpenMechanic() : SpellMechanic(Key, "spell.open:<alcance m>", 1, "world")
{
    public const string Key = "spell.open";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        SpellActs.ShutDoor(ctx.World, ctx.Carrier, ctx.Invocation.TargetCell, n[0]) is { } door ? Do(() => SpellActs.Open(ctx.World, ctx.Tick, ctx.Carrier, door)) : No("x, y: nenhuma porta fechada ao alcance");
}

/// <summary><c>spell.disarm:&lt;alcance m&gt;:&lt;segundos&gt;</c>: a peça que conduz os feitiços do alvo voa da mão dele; a guarda dele também cai.</summary>
public sealed class SpellDisarmMechanic() : SpellMechanic(Key, "spell.disarm:<alcance m>:<segundos>", 2, "target")
{
    public const string Key = "spell.disarm";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        ctx.Target.Id == ctx.Carrier.Id ? No("npcId: diga em quem")
        : SpellActs.ReachRefusal(ctx.World, ctx.Carrier, ctx.Target, n[0]) is { } far ? No(far)
        : !SpellActs.Armed(ctx.World, ctx.Target) ? No($"npcId: {ctx.Target.Name} não tem na mão nada que o feitiço tire")
        : Do(() => SpellActs.Disarm(ctx.World, ctx.Tick, ctx.Carrier, ctx.Target, (long)(n[1] * 1000)));
}

/// <summary><c>spell.ward:&lt;segundos&gt;:&lt;%&gt;</c>: por esse tempo, quem usa só recebe o resto do dano, seja qual for o tipo.</summary>
public sealed class SpellWardMechanic() : SpellMechanic(Key, "spell.ward:<segundos>:<%>", 2, "carrier")
{
    public const string Key = "spell.ward";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        n[1] > 100 ? No(string.Create(CultureInfo.InvariantCulture, $"Effects: '{Key}' protege até 100% (veio {n[1]})")) : Do(() => SpellActs.Ward(ctx.World, ctx.Carrier, (long)(n[0] * 1000), (int)n[1]));
}

/// <summary><c>spell.mend:&lt;alcance m&gt;:&lt;milésimos&gt;</c>: repõe essa parte do prédio machucado mais perto da mira.</summary>
public sealed class SpellMendMechanic() : SpellMechanic(Key, "spell.mend:<alcance m>:<milésimos>", 2, "world")
{
    public const string Key = "spell.mend";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        SpellActs.Broken(ctx.World, ctx.Carrier, ctx.Invocation.TargetCell, n[0]) is { } building ? Do(() => SpellActs.Mend(ctx.World, ctx.Tick, building, (int)n[1])) : No("x, y: nada quebrado ao alcance");
}

/// <summary><c>spell.compel:&lt;alcance m&gt;:&lt;segundos&gt;</c>: dobra a vontade do alvo por esse tempo; ele pode resistir.</summary>
public sealed class SpellCompelMechanic() : SpellMechanic(Key, "spell.compel:<alcance m>:<segundos>", 2, "target")
{
    public const string Key = "spell.compel";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) => OnOther(ctx, n[0], () => SpellDark.Compel(ctx.World, ctx.Tick, ctx.Carrier, ctx.Target, (long)(n[1] * 1000)));
}

/// <summary><c>spell.torment:&lt;alcance m&gt;:&lt;dano&gt;</c>: dor e medo em quem é o alvo.</summary>
public sealed class SpellTormentMechanic() : SpellMechanic(Key, "spell.torment:<alcance m>:<dano>", 2, "target")
{
    public const string Key = "spell.torment";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) => OnOther(ctx, n[0], () => SpellDark.Torment(ctx.World, ctx.Tick, ctx.Carrier, ctx.Target, (int)n[1]));
}

/// <summary><c>spell.guard:&lt;alcance m&gt;:&lt;segundos&gt;</c>: a luz guardiã: solta quem está preso, tira o medo e afasta o que ronda de quem está perto.</summary>
public sealed class SpellGuardMechanic() : SpellMechanic(Key, "spell.guard:<alcance m>:<segundos>", 2, "carrier")
{
    public const string Key = "spell.guard";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) => Do(() => SpellDark.Guard(ctx.World, ctx.Tick, ctx.Carrier, n[0], (long)(n[1] * 1000)));
}

/// <summary><c>spell.veil:&lt;segundos&gt;</c>: por esse tempo, ninguém vê quem usa.</summary>
public sealed class SpellVeilMechanic() : SpellMechanic(Key, "spell.veil:<segundos>", 1, "carrier")
{
    public const string Key = "spell.veil";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) => Do(() => SpellDark.Veil(ctx.World, ctx.Carrier, (long)(n[0] * 1000)));
}

/// <summary>#1504: <c>stealth.shadow:&lt;segundos&gt;</c>: some na sombra: no escuro, ninguém vê quem usa, até atacar, sair para a luz ou passar o tempo.</summary>
public sealed class ShadowMechanic() : SpellMechanic(Key, "stealth.shadow:<segundos>", 1, "carrier")
{
    public const string Key = "stealth.shadow";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        SpellDark.InShadow(ctx.World, ctx.Carrier) ? Do(() => SpellDark.Hide(ctx.World, ctx.Carrier, (long)(n[0] * 1000))) : No("x, y: aqui há luz demais para sumir; procure a sombra");
}

/// <summary>#1504: <c>stealth.smoke:&lt;raio m&gt;:&lt;segundos&gt;</c>: a fumaça cobre todos nesse raio: quem está dentro não é visto.</summary>
public sealed class SmokeMechanic() : SpellMechanic(Key, "stealth.smoke:<raio m>:<segundos>", 2, "carrier")
{
    public const string Key = "stealth.smoke";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) => Do(() => SpellDark.Smoke(ctx.World, ctx.Carrier, n[0], (long)(n[1] * 1000)));
}

/// <summary><c>spell.waykey:&lt;passos&gt;</c>: faz de um objeto qualquer uma chave andante para casa: leva quem usa e, até esse número de passos, os de casa e os amigos.</summary>
public sealed class SpellWaykeyMechanic() : SpellMechanic(Key, "spell.waykey:<passos>", 1, "carrier")
{
    public const string Key = "spell.waykey";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        StudyWaykeysLife.HomeRefusal(ctx.World, ctx.Carrier) is { } why ? No(why)
        : Do(() => StudyWaykeysLife.Carry(ctx.World, ctx.Tick, ctx.Carrier, ctx.World.FindHousehold(ctx.Carrier.Household!.Value)!.Location, (int)n[0]));
}

/// <summary><c>spell.echo:&lt;alívio %&gt;</c>: traz por um instante a voz de quem a pessoa mais perdeu; o luto dela alivia essa parte.</summary>
public sealed class SpellEchoMechanic() : SpellMechanic(Key, "spell.echo:<alívio %>", 1, "carrier")
{
    public const string Key = "spell.echo";
    protected override Result<Action> Plan(ExtraordinaryMechanicContext ctx, double[] n) =>
        n[0] > 100 ? No(string.Create(CultureInfo.InvariantCulture, $"Effects: '{Key}' alivia até 100% (veio {n[0]})"))
        : StudyLegends.Missed(ctx.Carrier) is not { } dead ? No($"npcId: {ctx.Carrier.Name} não perdeu ninguém que responda")
        : Do(() => StudyLegends.Hear(ctx.World, ctx.Tick, ctx.Carrier, dead, n[0]));
}
