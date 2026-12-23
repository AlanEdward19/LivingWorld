using System.Text.RegularExpressions;

namespace LivingWorld.Simulation.Packs;

/// <summary>O formato dos ids de pacote, efeito e forma: seguro como nome de pasta e como parte de rota.</summary>
public static class PackIds
{
    public const string Rule = "id de 1 a 64 letras minúsculas, números e hífens, começando por letra ou número";

    private static readonly Regex Format = new("^[a-z0-9][a-z0-9-]{0,63}\\z", RegexOptions.Compiled);

    public static bool IsValid(string? id) => id is not null && Format.IsMatch(id);
}
