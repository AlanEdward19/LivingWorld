using System.Globalization;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Hosting;

/// <summary>O cursor das listas do console: o último item visto e a seed do mundo em que ele foi visto. Os números se repetem entre mundos,
/// então sem a seed a continuação de um mundo cairia calada no meio da lista de outro.</summary>
internal static class AdminCursor
{
    public static string Of(WorldState world, string item) => $"{Prefix(world)}{item}";

    /// <summary>O item apontado, ou nulo quando o cursor não é deste mundo.</summary>
    public static string? ItemOf(WorldState world, string cursor) =>
        cursor.StartsWith(Prefix(world), StringComparison.Ordinal) ? cursor[Prefix(world).Length..] : null;

    private static string Prefix(WorldState world) => world.Seed.ToString("x", CultureInfo.InvariantCulture) + "~";
}
