using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;

namespace LivingWorld.Api.Visual.Scope;

/// <summary>#1505: de uma cidade à beira do rio se vê a da outra margem. O escopo da cidade leva os prédios e as ruas da vizinha asfaltada que encosta nela
/// (<see cref="Cells"/> células entre uma e outra) e cujo centro está a menos de <see cref="Centers"/>: a que só se liga por uma rodovia longa não entra; quem mora lá só aparece perto do corpo do jogador, como sempre. Cidade sem vizinha colada: só ela, como antes.</summary>
internal static class SeenCities
{
    public const int Cells = 90, Centers = 420;

    /// <summary>A cidade em foco primeiro, depois as vizinhas em ordem de id; vazia se a cidade não existe mais.</summary>
    public static IReadOnlyList<City> From(ScopeProjectionFrame frame, CityId focused)
    {
        var world = frame.World;
        if (world.FindActiveCity(focused) is not { } city) return [];
        if (!StreetPavement.IsAsphalt(world, city) || frame.BoundsOf(focused) is not { } home) return [city];
        var near = world.ActiveCities().Where(other => other.Id != focused && Math.Abs(other.Location.X - city.Location.X) <= Centers && Math.Abs(other.Location.Y - city.Location.Y) <= Centers
            && StreetPavement.IsAsphalt(world, other) && frame.BoundsOf(other.Id) is { } there
            && Gap(home.Origin.X, home.Width, there.Origin.X, there.Width) <= Cells && Gap(home.Origin.Y, home.Height, there.Origin.Y, there.Height) <= Cells);
        return [city, .. near.OrderBy(other => other.Id.Value)];
    }

    private static int Gap(int a, int aSize, int b, int bSize) => Math.Max(0, Math.Max(a - (b + bSize), b - (a + aSize)));
}
