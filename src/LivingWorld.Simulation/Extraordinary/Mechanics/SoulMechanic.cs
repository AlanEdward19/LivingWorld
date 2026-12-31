using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Afterlife;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Mechanics;

/// <summary>
/// O corpo que não envelhece, a volta da morte, o que passa a outra vida e o fantasma (#217, ADR-0079), sempre como composição de
/// tokens do descritor: nenhuma regra lê o nome do poder. Sem o poder (ou com Extraordinary desligado) a morte permanece terminal.
/// <c>soul.persist-as-ghost</c> marca o portador <see cref="Npc.IsGhost"/> quando ele morre; <c>soul.haunt</c> o prende ao lugar.
/// </summary>
public sealed class SoulMechanic : ExtraordinaryMechanic
{
    public const string PersistAsGhost = "soul.persist-as-ghost";
    public const string SeeSpirits = "soul.see-spirits";
    public const string Release = "soul.release";
    private const string HoldAgeHead = "soul.hold-age", RestoreHead = "soul.restore", RestoreWithinHead = "soul.restore-within",
        KeepMemoriesHead = "soul.keep-memories", KeepBondsHead = "soul.keep-bonds", HauntHead = "soul.haunt", DepartAfterHead = "soul.depart-after";

    public override string Prefix => "soul.";
    public override ExtraordinaryMechanicKind Kind => ExtraordinaryMechanicKind.Effect;

    public static readonly ExtraordinaryPrimitive<bool> PersistAsGhostToken = new(
        PersistAsGhost, "soul.persist-as-ghost", false, "carrier", PrimitiveSyntax.Flag(PersistAsGhost));

    /// <summary>O corpo do alvo deixa de envelhecer as horas declaradas, sem descer da idade mínima (o limite). A cadência e o custo são
    /// os do poder: quem não paga envelhece.</summary>
    public static readonly ExtraordinaryPrimitive<(int First, int Second)> HoldAge = new(
        HoldAgeHead, "soul.hold-age:<horas>:<idade mínima>", false, "target", Pair(HoldAgeHead, 100_000, 200, secondFrom: 0), allowTyped: false);

    /// <summary>O morto volta com essa saúde; <see cref="RestoreWithin"/>, no mesmo poder, diz até quantas horas depois.</summary>
    public static readonly ExtraordinaryPrimitive<int> Restore = Number(RestoreHead, "soul.restore:<saúde 1..100>", 100, "target");
    public static readonly ExtraordinaryPrimitive<int> RestoreWithin = Number(RestoreWithinHead, "soul.restore-within:<horas>", int.MaxValue, "target");

    /// <summary>Quanto das lembranças e dos vínculos do portador passa ao recém-nascido, junto do <c>npc.reincarnate</c>.</summary>
    public static readonly ExtraordinaryPrimitive<int> KeepMemories = Number(KeepMemoriesHead, "soul.keep-memories:<1..100>", 100, "carrier");
    public static readonly ExtraordinaryPrimitive<int> KeepBonds = Number(KeepBondsHead, "soul.keep-bonds:<1..100>", 100, "carrier");

    /// <summary>O fantasma do portador aparece onde morava, de tantas em tantas horas, com essa força; e parte sozinho depois do prazo.</summary>
    public static readonly ExtraordinaryPrimitive<(int First, int Second)> Haunt = new(
        HauntHead, "soul.haunt:<horas entre aparições>:<força 1..100>", false, "carrier", Pair(HauntHead, 100_000, 100, secondFrom: 1), allowTyped: false);
    public static readonly ExtraordinaryPrimitive<int> DepartAfter = Number(DepartAfterHead, "soul.depart-after:<horas>", int.MaxValue, "carrier");

    public static readonly ExtraordinaryPrimitive<bool> SeeSpiritsToken = new(
        SeeSpirits, SeeSpirits, false, "carrier", PrimitiveSyntax.Flag(SeeSpirits));
    public static readonly ExtraordinaryPrimitive<bool> ReleaseToken = new(
        Release, Release, false, "target", PrimitiveSyntax.Flag(Release));

    public override IReadOnlyList<ExtraordinaryPrimitive> Primitives { get; } =
        [PersistAsGhostToken, HoldAge, Restore, RestoreWithin, KeepMemories, KeepBonds, Haunt, DepartAfter, SeeSpiritsToken, ReleaseToken];

    private static ExtraordinaryPrimitive<int> Number(string head, string format, int max, string target)
    {
        var amount = PrimitiveSyntax.Amount(head, false);
        return new(head, format, false, target, token =>
        {
            var parsed = amount(token);
            if (!parsed.IsSuccess) return Result<int>.Fail(parsed.Error!);
            return parsed.Value.Amount <= max ? Result<int>.Ok(parsed.Value.Amount) : Unsupported<int>(token);
        }, allowTyped: false);
    }

    private static PrimitiveParser<(int First, int Second)> Pair(string head, int firstMax, int secondMax, int secondFrom) => token =>
    {
        var parts = token.Split(':');
        return parts.Length == 3 && parts[0] == head
            && int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int first)
            && int.TryParse(parts[2], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int second)
            && first >= 1 && first <= firstMax && second >= secondFrom && second <= secondMax
            ? Result<(int, int)>.Ok((first, second))
            : Unsupported<(int, int)>(token);
    };

    private static Result<T> Unsupported<T>(string token) => Result<T>.Fail($"Effects: alvo não suportado '{token}'");

    public override Result<PreparedMutation?> PrepareEffect(
        ExtraordinaryMechanicContext ctx, string declaration)
    {
        if (HoldAge.TryParse(declaration, out var hold)) return PrepareHoldAge(ctx, declaration, hold.First, hold.Second);
        if (Restore.TryParse(declaration, out int health)) return PrepareRestore(ctx, declaration, health);
        if (ReleaseToken.Accepts(declaration))
        {
            if (!ctx.Target.IsGhost) return Result<PreparedMutation?>.Fail("Effects: soul.release exige alvo com IsGhost=true");
            return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, _ =>
                Haunting.Depart(ctx.World, ctx.Tick, ctx.Target, Haunting.Released, ctx.Carrier.Id)));
        }
        // os demais são lidos quando o portador morre, nasce de novo ou percebe um fantasma: invocá-los não muda nada
        foreach (var primitive in Primitives)
            if (primitive.Accepts(declaration)) return Result<PreparedMutation?>.Ok(null);
        return Result<PreparedMutation?>.Fail($"Effects: alvo não suportado '{declaration}'");
    }

    private static Result<PreparedMutation?> PrepareHoldAge(ExtraordinaryMechanicContext ctx, string declaration, int hours, int minimumYears)
    {
        var body = ctx.Target;
        long room = ctx.Tick.CurrentTick - body.BirthDate.TotalHours - (long)minimumYears * ctx.World.Calendar.HoursPerYear;
        if (!body.IsAlive || room <= 0)
            return Result<PreparedMutation?>.Fail($"Effects: o corpo ainda não chegou à idade de '{declaration}'"); // e nada é cobrado
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, resolution =>
            body.HoldAge(Math.Min(room, ExtraordinaryMechanicSupport.ScaledAmount(hours, resolution)))));
    }

    private static Result<PreparedMutation?> PrepareRestore(ExtraordinaryMechanicContext ctx, string declaration, int health)
    {
        var world = ctx.World;
        var dead = ctx.Target;
        if (dead.DeathDate is not { } died || dead.Emigrated) return Result<PreparedMutation?>.Fail("Effects: soul.restore exige alvo morto");
        var power = world.Extraordinary.Descriptors.First(d => d.Id == ctx.Invocation.PowerId);
        if (ctx.Tick.CurrentTick - died.TotalHours > WithinOf(power.Effects))
            return Result<PreparedMutation?>.Fail("Effects: soul.restore-within: o prazo já passou");
        if (world.Afterlife?.FallenOf(dead.Id.Value) is null) // o livro só guarda quem ainda pode voltar (não quem já vive outra vida)
            return Result<PreparedMutation?>.Fail("Effects: soul.restore: ninguém mais traz essa pessoa de volta");
        return Result<PreparedMutation?>.Ok(new PreparedMutation(declaration, resolution =>
            Resurrection.Return(world, ctx.Tick, dead, ExtraordinaryMechanicSupport.ScaledAmount(health, resolution), ctx.Carrier)));
    }

    /// <summary>Os modificadores só dizem algo junto do efeito que modificam, e quem traz alguém de volta declara o prazo. Nulo = composição válida.</summary>
    internal static string? CompositionError(IReadOnlyList<string> effects)
    {
        bool Has(ExtraordinaryPrimitive primitive) => effects.Any(primitive.Accepts);
        bool reborn = effects.Any(e => e.StartsWith("npc.reincarnate:", StringComparison.Ordinal));
        if (Has(Restore) != Has(RestoreWithin)) return $"use {RestoreHead} e {RestoreWithinHead} juntos (o que volta e em que prazo)";
        if (Has(KeepMemories) && !reborn) return $"{KeepMemoriesHead} exige npc.reincarnate no mesmo poder";
        if (Has(KeepBonds) && !reborn) return $"{KeepBondsHead} exige npc.reincarnate no mesmo poder";
        if (Has(Haunt) && !Has(PersistAsGhostToken)) return $"{HauntHead} exige {PersistAsGhost} no mesmo poder";
        if (Has(DepartAfter) && !Has(Haunt)) return $"{DepartAfterHead} exige {HauntHead} no mesmo poder";
        return null;
    }

    /// <summary>O poder alcança quem morreu (o motor de invocação só então aceita um morto como alvo).</summary>
    internal static bool ReachesDead(IReadOnlyList<string> effects)
    {
        foreach (string token in effects)
            if (Restore.Accepts(token)) return true;
        return false;
    }

    /// <summary>Horas depois da morte em que o poder ainda traz alguém de volta; sem o token, sempre.</summary>
    internal static long WithinOf(IReadOnlyList<string> effects)
    {
        foreach (string token in effects)
            if (RestoreWithin.TryParse(token, out int hours)) return hours;
        return long.MaxValue;
    }

    /// <summary>O maior prazo de volta que um poder do mundo declara; nulo se nenhum traz ninguém.</summary>
    internal static long? RestoreWindow(WorldState world)
    {
        if (!world.Extraordinary.Enabled) return null;
        long? window = null;
        foreach (var power in world.Extraordinary.Descriptors)
            if (ReachesDead(power.Effects)) window = Math.Max(window ?? 0, WithinOf(power.Effects));
        return window;
    }

    /// <summary>Soma do valor do token nos poderes do portador (0 = não o tem).</summary>
    internal static int Declared(WorldState world, Npc npc, ExtraordinaryPrimitive<int> primitive)
    {
        long total = 0;
        foreach (string token in EffectsOf(world, npc))
            if (primitive.TryParse(token, out int value)) total += value;
        return (int)Math.Min(int.MaxValue, total);
    }

    internal static bool SeesSpirits(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { IsManifested: true } && EffectsOf(world, npc).Contains(SeeSpirits, StringComparer.Ordinal);

    private static IEnumerable<string> EffectsOf(WorldState world, Npc npc) =>
        world.CarrierOf(npc.Id) is { } carrier
            ? world.Extraordinary.Descriptors.Where(d => carrier.PowerIds.Contains(d.Id, StringComparer.Ordinal)).SelectMany(d => d.Effects)
            : [];

    /// <summary>Chamado por <c>NpcDeath</c> com a pessoa já morta e ainda ligada à casa.</summary>
    public static void OnCarrierDeath(WorldState world, TickContext ctx, Npc npc)
    {
        if (!world.Extraordinary.Enabled) return;
        Resurrection.NoteDeath(world, ctx, npc);
        if (!CarriesPersistAsGhost(world, npc)) return;
        npc.BecomeGhost();
        foreach (string token in EffectsOf(world, npc))
            if (Haunt.TryParse(token, out var haunt))
            {
                Haunting.Begin(world, ctx, npc, haunt.First, haunt.Second, Declared(world, npc, DepartAfter));
                return;
            }
    }

    public static GhostQuery? TryQuery(WorldState world, NpcId id)
    {
        var npc = world.FindNpc(id);
        if (npc is not { IsGhost: true }) return null;
        return new GhostQuery(npc.Id, npc.Name, npc.CurrentLocation, npc.Personality, npc.Skills);
    }

    private static bool CarriesPersistAsGhost(WorldState world, Npc npc)
    {
        var carrier = world.CarrierOf(npc.Id);
        if (carrier is null) return false;
        return world.Extraordinary.Descriptors.Any(descriptor =>
            carrier.PowerIds.Contains(descriptor.Id, StringComparer.Ordinal)
            && descriptor.Effects.Contains(PersistAsGhost, StringComparer.Ordinal));
    }

    public readonly record struct GhostQuery(
        NpcId Id, string Name, CellCoord LastPosition, Personality Personality, SkillSet Skills);
}
