using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Population;

/// <summary>#1462 (decisão do dono de 2026-12-31): até onde quem possui alcança a mente da pessoa. Cada nível inclui os de baixo.</summary>
public enum MindLevel
{
    /// <summary>Só o que se vê e se ouve de fora.</summary>
    Surface = 0,

    /// <summary>Lembranças soltas: a família e a casa.</summary>
    Memories = 1,

    /// <summary>Memória quase toda: quem ela conhece e o que ela faz.</summary>
    Most = 2,

    /// <summary>Mente aberta: tudo, inclusive o que ela não diria a ninguém.</summary>
    Open = 3,
}

/// <summary>Os limites de um modo de posse, em pontos de acesso (0 a 100): o piso com que se entra e o teto a que o êxito leva.</summary>
public sealed record MindModeLimits(double Floor, double Cap);

/// <summary>#1462: as contas do acesso à mente como dado (<c>Players.Possession.Knowledge.Access</c>). O acesso é a parte do controle na disputa de
/// vontade (controle / (controle + resistência)), entre o piso e o teto do modo: sobe com o tempo e quando ela cede, cai quando ela resiste ou
/// alguém a apoia. Os números são escolhas do modelo.</summary>
public sealed record MindAccessRules
{
    /// <summary>Os modos que o motor distingue: a posse comum, a por poder, a de quem já cedeu, a troca de mentes e a plena (administrador).</summary>
    public const string Common = "common", Power = "power", Yielded = "yielded", Swap = "swap", Full = "full";

    /// <summary>Acesso a partir do qual cada nível abre.</summary>
    public double MemoriesAt { get; init; } = 40;
    public double MostAt { get; init; } = 60;
    public double OpenAt { get; init; } = 90;

    /// <summary>Desvio de perguntar com jeito o nome de quem a pessoa conhece (menos que errá-lo).</summary>
    public double AskDeviation { get; init; } = 8;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, MindModeLimits>? Modes { get; init; }

    /// <summary>Quem cedeu abre tudo; sem ceder, a posse comum e a por poder param antes dos segredos; na troca de mentes a dona da memória não está
    /// ali para lembrar: ficam os hábitos do corpo.</summary>
    private static readonly SortedDictionary<string, MindModeLimits> ModelModes = new(StringComparer.Ordinal)
    {
        [Common] = new(0, 89),
        [Power] = new(10, 89),
        [Yielded] = new(90, 100),
        [Swap] = new(0, 55),
        [Full] = new(100, 100),
    };

    public MindModeLimits LimitsOf(string mode) => Modes?.GetValueOrDefault(mode) ?? ModelModes[mode];

    public MindLevel LevelAt(double access) =>
        access >= OpenAt ? MindLevel.Open : access >= MostAt ? MindLevel.Most : access >= MemoriesAt ? MindLevel.Memories : MindLevel.Surface;

    /// <summary>O acesso que abre o nível seguinte; nulo na mente aberta.</summary>
    public double? NextAt(MindLevel level) => level switch
    {
        MindLevel.Surface => MemoriesAt,
        MindLevel.Memories => MostAt,
        MindLevel.Most => OpenAt,
        _ => null,
    };

    /// <summary>O que está errado, com o campo; nulo se vale.</summary>
    public string? Problem()
    {
        if (!(MemoriesAt > 0 && MemoriesAt < MostAt && MostAt < OpenAt && OpenAt <= 100)) return "MemoriesAt, MostAt e OpenAt: crescentes, entre 0 e 100";
        if (!(AskDeviation is >= 0 and <= 1000)) return "AskDeviation: de 0 a 1000";
        foreach (var (mode, limits) in Modes ?? new Dictionary<string, MindModeLimits>())
        {
            if (!ModelModes.ContainsKey(mode)) return $"Modes.{mode}: use {string.Join("|", ModelModes.Keys)}";
            if (limits is null || !(limits.Floor >= 0 && limits.Floor <= limits.Cap && limits.Cap <= 100)) return $"Modes.{mode}: 0 <= Floor <= Cap <= 100";
        }
        return null;
    }
}
