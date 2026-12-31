using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#305: a fé como a tela a mostra: a faixa (<c>Label</c>), o nível e os dons da pessoa que servem a uma interação (<see cref="SocialGift"/>); nulo sem dom.</summary>
public sealed record FaithView(string Label, int Level,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<GiftView>? Gifts = null);

/// <summary>Um dom: o poder, o nome dele e quanto falta para poder usá-lo de novo (0 = pronto).</summary>
public sealed record GiftView(string PowerId, string Name, long ReadyInMs);

/// <summary>#305: a fé de cada pessoa (0 a 100), toda do dado (<see cref="FaithRules"/>): nasce do caráter e da idade, com um sorteio fixo da pessoa, e o que ela vive a desloca por um tempo. Quem a lê: o plano do dia (rezar, a roda de
/// domingo), a vida social (pedir a bênção, oferecer, rezar junto) e a admiração de quem vê um dom. Sem o bloco <c>Faith</c>, nula. Jogador e NPC pela mesma conta.</summary>
public static class FaithMechanic
{
    private const double MsPerDay = 24.0 * WorldMillis.PerHour;

    private sealed record Drawn(double Value);

    /// <summary>O sorteio fixo de cada pessoa, feito uma vez: sai só da semente do mundo e do id dela (fora do estado e do hash), e a fé é lida a cada despertar.</summary>
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Npc, Drawn> Upbringing = new();

    public static FaithRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Faith;

    /// <summary>A fé da pessoa agora; nula sem o bloco <c>Faith</c>.</summary>
    public static double? LevelOf(WorldState world, Npc npc, long nowMs) => RulesOf(world) is { } rules ? Level(world, rules, npc, nowMs) : null;

    private static double Level(WorldState world, FaithRules rules, Npc npc, long nowMs)
    {
        double level = rules.Base + rules.PerYear * Math.Max(0, npc.AgeYears(world.CurrentDate) - rules.FromAge);
        foreach (var (trait, weight) in rules.Weights) level += weight * (SocialInteractions.Trait(npc.Personality, trait) - 50) / 50.0;
        if (rules.Jitter > 0) level += rules.Jitter * (Upbringing.TryGetValue(npc, out var drawn) ? drawn : Draw(world, npc)).Value; // a criação de cada um: o mesmo sorteio a vida toda
        return Math.Clamp(level + Lived(rules, world.Faith?.Of(npc.Id.Value), nowMs), 0, 100);
    }

    private static Drawn Draw(WorldState world, Npc npc) => // à parte: a captura do lambda alocaria também na leitura
        Upbringing.GetValue(npc, n => new Drawn(2 * world.Rng.OneShot($"faith-{n.Id.Value}").NextDouble() - 1));

    /// <summary>O que sobra do deslocamento: volta <c>DriftPerDay</c> pontos por dia ao que o caráter pede.</summary>
    private static double Lived(FaithRules rules, FaithShift? shift, long nowMs)
    {
        if (shift is null) return 0;
        double left = Math.Max(0, Math.Abs(shift.Points) - rules.DriftPerDay * Math.Max(0, nowMs - shift.AtMs) / MsPerDay);
        return shift.Points < 0 ? -left : left;
    }

    /// <summary>Como a tela chama a fé da pessoa: a faixa mais alta que ela alcança.</summary>
    public static string? LabelOf(WorldState world, Npc npc, long nowMs)
    {
        if (RulesOf(world) is not { } rules) return null;
        double level = Level(world, rules, npc, nowMs);
        FaithLevel? best = null;
        foreach (var band in rules.Levels)
            if (level >= band.From && (best is null || band.From >= best.From)) best = band;
        return best?.LabelFor(npc.Sex);
    }

    /// <summary>A fé e os dons da pessoa para a tela; nulo sem o bloco <c>Faith</c>.</summary>
    public static FaithView? ViewOf(WorldState world, Npc npc, long nowMs) =>
        LevelOf(world, npc, nowMs) is { } level && LabelOf(world, npc, nowMs) is { } label
            ? new FaithView(label, (int)Math.Round(level, MidpointRounding.AwayFromZero), SocialGifts.Of(world, npc) is { Count: > 0 } gifts ? gifts : null)
            : null;

    /// <summary>A pessoa viveu <paramref name="id"/> (rezou, foi à roda, foi aliviada, viu um dom): os pontos do dado, se é uma prática de fé.</summary>
    internal static void Practiced(WorldState world, Npc npc, string id, long nowMs, double share = 1)
    {
        if (RulesOf(world) is not { } rules || share <= 0 || !rules.Practices.TryGetValue(id, out double points)) return;
        var ledger = world.FaithLedger();
        var shift = ledger.Ensure(npc.Id.Value);
        double lived = Lived(rules, shift, nowMs), room = rules.ShiftMax is { } full && lived * points > 0 ? Math.Max(0, 1 - Math.Abs(lived) / full) : 1; // rende menos a quem já se deslocou nesse sentido
        double most = Math.Max(rules.ShiftMax ?? 100, Math.Abs(lived)); // quem já passou do teto volta com o tempo, não de uma vez ao rezar
        shift.Points = Math.Clamp(lived + points * Math.Min(1, share) * room, -most, most);
        shift.AtMs = nowMs;
        ledger.Tally[id] = ledger.Tally.GetValueOrDefault(id) + 1;
        world.FaithChanged();
    }

    /// <summary>Quem sai deste universo leva o que ainda resta do deslocamento dele, e sai do livro daqui. Nulo sem o bloco ou sem nada vivido.</summary>
    internal static double? Pack(WorldState world, NpcId id)
    {
        double left = RulesOf(world) is { } rules ? Lived(rules, world.Faith?.Of(id.Value), world.CurrentDate.TotalMilliseconds) : 0;
        world.ForgetFaithOf(id);
        return left == 0 ? null : left;
    }

    /// <summary>Quem chega segue com a fé com que saiu: para ele não passou tempo nenhum. Onde não há o bloco <c>Faith</c>, ela se perde.</summary>
    internal static void Unpack(WorldState world, NpcId id, double? points)
    {
        world.ForgetFaithOf(id);
        if (points is not { } left || RulesOf(world) is null) return;
        var shift = world.FaithLedger().Ensure(id.Value);
        (shift.Points, shift.AtMs) = (left, world.CurrentDate.TotalMilliseconds);
        world.FaithChanged();
    }

    /// <summary>Quanto a admiração por um dom pesa em quem o vê: 1 sem o bloco; com ele, de 0,5 (não crê em nada) a 1,5 (devoto).</summary>
    internal static double AweOf(WorldState world, Npc observer, long nowMs) => LevelOf(world, observer, nowMs) is { } level ? 0.5 + level / 100 : 1;
}
