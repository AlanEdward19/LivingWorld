using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cultures;

/// <summary>Uma cultura do mundo. <see cref="Parent"/>, <see cref="OriginCity"/> e <see cref="FoundedAtTick"/> nulos: existe desde o começo.</summary>
public sealed record CultureView(int Id, int? Parent, string? OriginCity, long? FoundedAtTick, IReadOnlyDictionary<string, double> Reference);

/// <summary>O perfil de uma cidade: a cultura da maioria, os valores (pontos de cada eixo), a distância à referência da cultura dela e
/// a cada outra cidade (pontos, 0 a 100).</summary>
public sealed record CityCultureView(string CityId, string CityName, int Culture, IReadOnlyDictionary<string, double> Values,
    double DistanceToCulture, int YearsApart, IReadOnlyList<CityDistanceView> Neighbours);

public sealed record CityDistanceView(string CityId, double Distance);

public sealed record CulturesView(IReadOnlyList<CultureView> Cultures, IReadOnlyList<CityCultureView> Cities);

/// <summary>Leitura das culturas do mundo (#115): só olha.</summary>
public static class CultureQuery
{
    public const string Disabled = "CultureValues: o mundo não tem o bloco de cultura";

    public static Result<CulturesView> Of(WorldState world)
    {
        if (world.CultureModel is not { } model || world.Cultures is not { } ledger) return Result<CulturesView>.Fail(Disabled);
        IReadOnlyDictionary<string, double> Named(int[] values)
        {
            var named = new SortedDictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < values.Length; i++) named[model.Rules.Axes[i].Id] = Math.Round(model.ToAxisValue(i, values[i]), 2);
            return named;
        }
        var cities = world.ActiveCities().Where(c => c.Culture is { Values: not null, Dominant: not null }).OrderBy(c => c.Id.Value).ToList();
        return Result<CulturesView>.Ok(new CulturesView(
            [.. ledger.Cultures.Select(c => new CultureView(c.Id, c.Parent, c.City?.ToString(), c.FoundedAtTick, Named(c.Reference)))],
            [.. cities.Select(c => new CityCultureView(c.Id.ToString(), c.Name, c.Culture.Dominant!.Value, Named(c.Culture.Values!),
                Points(CultureModel.Distance(c.Culture.Values!, ledger.Find(c.Culture.Dominant.Value)!.Reference)), c.Culture.YearsApart,
                [.. cities.Where(o => o.Id != c.Id).Select(o => new CityDistanceView(o.Id.ToString(), Points(CultureMechanic.CityDistance(c, o))))]))]));
    }

    internal static double Points(double distance) => Math.Round(distance * 100, 2);
}
