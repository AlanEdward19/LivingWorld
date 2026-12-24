using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Visits;

/// <summary>#204 (custo): o que cada cidade tem para quem pensa em visitá-la (as casas de bairro denso, o lugar mais denso, o limite), guardado
/// entre uma pessoa e outra. Função pura do estado: a chave é tudo de que a conta depende (prédios, ruas, poços, moradores), e não a hora, para quem só
/// lê (o painel do cérebro) nunca mudar o que o motor vê. Derivado, fora do estado gravado.</summary>
internal static class CitySights
{
    private sealed class Book
    {
        public (object? Streets, long Routes, long Wells, long Buildings, long Layout) Place;
        public readonly Dictionary<CityId, (double Houses, CellCoord? Sight)> Dense = [];
        public (long Buildings, long Layout, long Living, long Moves) People = (-1, -1, -1, -1);
        public readonly List<(CityId City, long Pool, bool Merged)> Cities = [];
        public readonly Dictionary<CityId, CityBounds> Bounds = [];
    }

    private static readonly ConditionalWeakTable<WorldState, Book> Books = new();

    /// <summary>Quantas casas de bairro denso a cidade tem, cada uma pela parte do caminho entre a casa típica e a do bairro denso (0–1), e o lugar
    /// mais denso dela (empate pelo prédio mais antigo).</summary>
    internal static (double Houses, CellCoord? Sight) DensePart(WorldState world, City city)
    {
        var book = Books.GetOrCreateValue(world);
        var (streets, routes, wells) = Quarter.PlaceKey(world);
        var key = (streets, routes, wells, world.BuildingsStamp, Building.LayoutVersion);
        if (!ReferenceEquals(book.Place.Streets, key.streets) || book.Place != key)
        {
            book.Place = key;
            book.Dense.Clear();
        }
        if (book.Dense.TryGetValue(city.Id, out var known)) return known;
        return book.Dense[city.Id] = CountDense(world, city);
    }

    private static (double Houses, CellCoord? Sight) CountDense(WorldState world, City city)
    {
        var rules = world.StreetRules;
        double span = Math.Max(0.01, rules.DenseSqualor - rules.HygieneReference), houses = 0, most = 0;
        Building? densest = null;
        foreach (var b in world.BuildingsIn(city.Id))
        {
            if (b.Position is null || b.UnderWork is not null || !CityOccupancy.IsDwelling(world, b.BuildingTypeId)) continue;
            double part = Math.Min(1, (Quarter.PlaceSqualor(world, b) - rules.HygieneReference) / span);
            if (part <= 0) continue;
            houses += part;
            if (part > most) (most, densest) = (part, b);
        }
        return (houses, densest is { Position: { } at } ? DwellingCapacity.InteriorCellOf(densest, at) : null);
    }

    /// <summary>O limite crescido da cidade com os moradores de agora.</summary>
    internal static CityBounds BoundsOf(WorldState world, City city)
    {
        var book = Books.GetOrCreateValue(world);
        var key = (world.BuildingsStamp, Building.LayoutVersion, world.AliveNpcIndex.Version, world.AliveNpcIndex.CityMoves);
        if (book.People != key || !SameCities(world, book))
        {
            book.People = key;
            book.Bounds.Clear();
            book.Cities.Clear();
            foreach (var c in world.Cities) book.Cities.Add((c.Id, c.AggregatePool.Count, c.MergedIntoCityId is not null));
        }
        if (book.Bounds.TryGetValue(city.Id, out var known)) return known;
        return book.Bounds[city.Id] = CityOccupancy.ResolveGrownBounds(world, city, CityPopulationQuery.Population(world, city.Id)).Bounds;
    }

    /// <summary>As mesmas cidades com a mesma gente fora do índice de vivos (o agregado): o limite de uma depende também das vizinhas.</summary>
    private static bool SameCities(WorldState world, Book book)
    {
        var cities = world.Cities;
        if (book.Cities.Count != cities.Count) return false;
        for (int i = 0; i < cities.Count; i++)
            if (book.Cities[i] != (cities[i].Id, cities[i].AggregatePool.Count, cities[i].MergedIntoCityId is not null)) return false;
        return true;
    }
}
