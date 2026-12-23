using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: o planeta de um mundo já gerado: tectônica (com o nível do mar da #312) e climatologia.</summary>
public sealed record PlanetState(TectonicMap Map, PlanetClimate Climate, ulong Seed)
{
    private PlanetSurface? _surface;

    /// <summary>A superfície na grade fina, montada no primeiro pedido.</summary>
    public PlanetSurface Surface => _surface ??= PlanetSurface.Of(Map, Climate);

    private sealed record Timed(WorldCalendar Calendar, PlanetWeather Weather);
    private Timed? _weather; // referência só: leitura de vários pedidos ao mesmo tempo é segura

    /// <summary>O tempo do planeta no calendário do mundo (guarda os caminhos das tempestades já sorteadas).</summary>
    public PlanetWeather WeatherFor(WorldCalendar calendar)
    {
        if (_weather is { } known && known.Calendar == calendar) return known.Weather;
        var weather = new PlanetWeather(Climate, Seed, calendar.HoursPerDay, calendar.DaysPerMonth * calendar.MonthsPerYear);
        _weather = new Timed(calendar, weather);
        return weather;
    }
}

/// <summary>#311: o planeta é função pura da regra e da semente, então fica fora do snapshot e se recalcula. Gerar custa centenas de
/// milissegundos; aqui os últimos resultados ficam guardados, para o carregador do cenário, a API, a retomada e vários mundos rodando juntos não
/// pagarem duas vezes.</summary>
public static class PlanetClimates
{
    private static readonly object Gate = new();
    private sealed record Entry(PlanetRules Rules, ulong Seed, string Key, PlanetState State);
    private const int MaxKept = 8; // ~12 MB cada
    private static volatile Entry[] _kept = []; // do mais novo ao mais velho; trocada inteira, nunca alterada

    /// <summary>Nulo se o planeta não declara <c>Tectonics</c> e <c>Atmosphere</c>.</summary>
    public static PlanetState? Of(PlanetRules? planet, ulong seed)
    {
        if (planet is not { Tectonics: { } tectonics, Atmosphere: { } atmosphere }) return null;
        foreach (var same in _kept)
            if (ReferenceEquals(same.Rules, planet) && same.Seed == seed) return same.State; // o caminho do tick: todo dia
        // a chave é o texto da regra: a lista de placas não tem igualdade por valor
        string key = $"{seed}|{System.Text.Json.JsonSerializer.Serialize(planet)}";
        lock (Gate)
        {
            if (Array.Find(_kept, k => k.Key == key) is { } known)
            {
                Keep(known with { Rules = planet });
                return known.State;
            }
            var map = PlanetTectonics.Generate(tectonics, planet.RadiusKm, seed).WithSeaLevel(planet.Ocean?.SeaLevelM ?? 0);
            var climate = PlanetClimate.Generate(PlanetGeography.FromTectonics(map, planet), planet, atmosphere, planet.Ocean);
            var state = new PlanetState(map, climate, seed);
            Keep(new Entry(planet, seed, key, state));
            return state;
        }
    }

    /// <summary>Guarda na frente. A mesma regra lida duas vezes ocupa dois lugares (um por referência) com o mesmo estado.</summary>
    private static void Keep(Entry entry) => _kept = [entry, .. _kept.Take(MaxKept - 1)];

    /// <summary>O planeta do mundo que está rodando.</summary>
    public static PlanetState? Of(WorldState world) => Of(world.ClimateRules.Weather?.Planet, world.Map.Seed);
}
