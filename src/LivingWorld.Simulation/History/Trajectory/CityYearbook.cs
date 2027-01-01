using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Observation;

namespace LivingWorld.Simulation.History.Trajectory;

/// <summary>Como estava uma cidade na virada de um ano (#1195): <paramref name="Metrics"/> com os mesmos nomes do observatório (#112).</summary>
public sealed record CityYear(CityId City, int Year, long Tick, IReadOnlyDictionary<string, double> Metrics);

/// <summary>O caderno das cidades (#1195): uma linha por cidade e por ano, para mostrar os números antes e depois de cada marco. Quem escreve é a virada do
/// ano; ninguém do mundo o lê, então fica fora do hash. Passou de <see cref="MaxYearsPerCity"/>, a metade mais antiga fica com um ano sim, um não:
/// um mundo de séculos guarda o passado distante com menos detalhe, e nunca cresce sem fim.</summary>
public static class CityYearbook
{
    public const int MaxYearsPerCity = 120;

    public static void Write(WorldState world)
    {
        int year = (int)(world.CurrentDate.TotalHours / world.Calendar.HoursPerYear);
        var book = world.CityYears?.ToList() ?? [];
        foreach (var (city, metrics) in CivilizationObserver.StandingOf(world)) book.Add(new CityYear(city, year, world.CurrentDate.TotalHours, metrics));
        world.SetCityYears(Thin(book));
    }

    /// <summary>A série de uma cidade, na forma que <see cref="SocietyTrajectoryQuery"/> já lê.</summary>
    public static IReadOnlyList<WorldYearSample> SeriesOf(WorldState world, CityId city) =>
        [.. (world.CityYears ?? []).Where(y => y.City == city).OrderBy(y => y.Tick)
            .Select(y => new WorldYearSample(y.Year, y.Tick, new Dictionary<string, double>(), [new CitySample(city.ToString(), y.Metrics)]))];

    internal static List<CityYear> Thin(List<CityYear> book)
    {
        var drop = new HashSet<CityYear>(ReferenceEqualityComparer.Instance);
        foreach (var city in book.GroupBy(y => y.City))
        {
            var years = city.ToList(); // já em ordem de tempo
            if (years.Count <= MaxYearsPerCity) continue;
            for (int i = 1; i < years.Count / 2; i += 2) drop.Add(years[i]);
        }
        if (drop.Count > 0) book.RemoveAll(drop.Contains);
        return book;
    }
}
