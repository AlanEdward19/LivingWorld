using System.Runtime.CompilerServices;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Domain.Shared;
using LivingWorld.Domain.Tectonics;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Climate;

/// <summary>#311: o planeta de um mundo já gerado: tectônica (com o nível do mar da #312) e climatologia.</summary>
public sealed record PlanetState(TectonicMap Map, PlanetClimate Climate, ulong Seed)
{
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
/// milissegundos, então cada planeta fica guardado enquanto alguém usa a regra dele: o mundo que roda segura o seu, e ao trocar de mundo a
/// memória volta. O carregador do cenário, a API, a retomada e vários mundos com o mesmo planeta dividem um só.</summary>
public static class PlanetClimates
{
    /// <summary>Os planetas de uma regra, um por semente (mundos feitos no código podem dividir a regra).</summary>
    private sealed class Kept { public volatile PlanetState[] States = []; }

    private const int MaxSeedsPerRules = 4;
    private static readonly object Gate = new();
    private static readonly ConditionalWeakTable<PlanetRules, Kept> ByRules = new();
    private static readonly List<(string Key, WeakReference<PlanetState> State)> Alive = []; // para a mesma regra lida de novo

    /// <summary>Nulo se o planeta não declara <c>Tectonics</c> e <c>Atmosphere</c>.</summary>
    public static PlanetState? Of(PlanetRules? planet, ulong seed)
    {
        if (planet is not { Tectonics: { } tectonics, Atmosphere: { } atmosphere }) return null;
        if (ByRules.TryGetValue(planet, out var kept))
            foreach (var same in kept.States) if (same.Seed == seed) return same; // o caminho do tick: todo dia
        // a chave é o texto da regra: a lista de placas não tem igualdade por valor
        string key = $"{seed}|{System.Text.Json.JsonSerializer.Serialize(planet)}";
        lock (Gate)
        {
            Alive.RemoveAll(a => !a.State.TryGetTarget(out _));
            PlanetState? state = null;
            foreach (var (known, weak) in Alive) if (known == key && weak.TryGetTarget(out state)) break;
            if (state is null)
            {
                var map = PlanetTectonics.Generate(tectonics, planet.RadiusKm, seed).WithSeaLevel(planet.Ocean?.SeaLevelM ?? 0);
                var climate = PlanetClimate.Generate(PlanetGeography.FromTectonics(map, planet), planet, atmosphere, planet.Ocean);
                state = new PlanetState(map, climate, seed);
                Alive.Add((key, new WeakReference<PlanetState>(state)));
            }
            var mine = ByRules.GetOrCreateValue(planet);
            if (!mine.States.Contains(state)) mine.States = [state, .. mine.States.Take(MaxSeedsPerRules - 1)];
            return state;
        }
    }

    /// <summary>O planeta do mundo que está rodando.</summary>
    public static PlanetState? Of(WorldState world) => Of(world.ClimateRules.Weather?.Planet, world.Map.Seed);
}
