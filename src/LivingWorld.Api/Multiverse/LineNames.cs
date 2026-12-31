using System.Globalization;
using System.Text.RegularExpressions;

namespace LivingWorld.Api.Multiverse;

/// <summary>#1463: o nome que uma linha ganha ao nascer: o do mundo de onde todas saíram e a ordem em que ela se abriu («Isgard, 2ª mudança»).
/// Nunca o da mãe com mais um pedaço: quem volta dentro de uma volta leria uma corrente de números.</summary>
public static partial class LineNames
{
    private const int LongestWorld = 20;

    public static string Of(string world, long number) =>
        string.Create(CultureInfo.InvariantCulture, $"{(world.Length <= LongestWorld ? world : world[..LongestWorld].TrimEnd())}, {number}ª mudança");

    /// <summary>Um save de antes guarda «Isgard · linha 1 · linha 2», às vezes cortado no meio: vira o nome de hoje. Qualquer outro fica como está.</summary>
    public static string Modern(string name) =>
        Old().Match(name) is { Success: true } old ? Of(Chain().Replace(old.Groups[1].Value, ""), long.Parse(old.Groups[2].Value, CultureInfo.InvariantCulture)) : name;

    [GeneratedRegex(@"^(.+) · linha (\d{1,9})$", RegexOptions.CultureInvariant)]
    private static partial Regex Old();

    [GeneratedRegex(@" ·(?: linha.*| l(?:i(?:nh?)?)?)?$", RegexOptions.CultureInvariant)]
    private static partial Regex Chain();
}
