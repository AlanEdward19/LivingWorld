using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Cities.Background;

/// <summary>#257: um morador de fundo a pé na rua: as células do caminho, quando saiu e quanto leva em cada uma.</summary>
public sealed record BackgroundWalk(NpcId Id, long OutMs, long CellMs, IReadOnlyList<CellCoord> Route)
{
    public long ArriveMs => OutMs + (Route.Count - 1) * CellMs;
    public CellCoord At(long nowMs) => Route[(int)Math.Clamp((nowMs - OutMs) / CellMs, 0, Route.Count - 1)];
}

/// <summary>#257 (ADR-0095): onde estão os moradores de fundo (<see cref="BackgroundPeople"/>). A vida de cada um é conta fechada de (seed, id, dia): casa, serviço, turno e as idas do dia. Nada disto é estado:
/// a tabela do dia se refaz igual em qualquer máquina e só existe quando alguém pergunta (a vista do jogador, o crime na rua), então a cidade que ninguém olha não custa nada.</summary>
public static class BackgroundCrowd
{
    private const long Minute = 60_000, Hour = 60 * Minute, Day = 24 * Hour;
    private const long LongestWalk = 25 * Minute; // quem mora mais longe que isto do destino sai da vista no caminho
    private const double WorkerShare = 0.72, NightShare = 0.12, LateShare = 0.2;

    /// <summary>Uma ida: quando sai (ms do dia), quem (posição na faixa) e de que prédio a que prédio.</summary>
    private readonly record struct Trip(int OutMs, int Who, short From, short To);

    private sealed class Town
    {
        public long Stamp;
        public CellCoord[] Homes = [], Places = [];
        public CellCoord[] All = []; // casas e, depois delas, os outros
        public readonly Dictionary<(short From, short To), CellCoord[]> Routes = [];
        public readonly Dictionary<long, Trip[]> Days = [];
    }

    private static readonly ConditionalWeakTable<BackgroundPeople, Town> Towns = new();

    private static Town TownOf(WorldState world, City city)
    {
        var people = city.Background!;
        if (Towns.TryGetValue(people, out var known) && known.Stamp == world.BuildingsStamp) return known;
        var homes = new List<CellCoord>();
        var places = new List<CellCoord>();
        foreach (var building in world.Buildings.Where(b => b.City == city.Id && b.Position is not null).OrderBy(b => b.Id.Value))
        {
            bool home = people.Homes.Count > 0 ? people.Homes.Contains(building.BuildingTypeId) : CityOccupancy.IsDwelling(world, building.BuildingTypeId);
            (home ? homes : places).Add(building.Position!.Value);
        }
        if (homes.Count == 0) homes = places;
        if (places.Count == 0) places = homes;
        var town = new Town { Stamp = world.BuildingsStamp, Homes = [.. homes], Places = [.. places], All = [.. homes, .. places] };
        Towns.AddOrUpdate(people, town);
        return town;
    }

    private static long Near(CellCoord a, CellCoord b) => Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));

    /// <summary>A casa de um deles (a posição do prédio).</summary>
    internal static CellCoord? HomeOf(WorldState world, City city, NpcId id)
    {
        lock (Towns)
        {
            var town = TownOf(world, city);
            if (town.Homes.Length == 0) return null;
            ulong self = world.Rng.StreamStateFor("background-self", id.Value);
            return town.Homes[Pick(ref self, town.Homes.Length)];
        }
    }

    private static int Pick(ref ulong state, int count) => (int)(WorldRng.NextDouble(ref state) * count);

    /// <summary>O passo de cada um: de 15% mais lento a 20% mais rápido que o comum.</summary>
    private static long CellMsOf(WorldState world, long id) =>
        Math.Max(1, (long)(world.Players.CellM * 1000 / Math.Max(0.3, world.Players.WalkMps) / (0.85 + 0.35 * world.Rng.DrawFor("background-pace", id))));

    private static Trip[] TripsOf(WorldState world, City city, Town town, long day)
    {
        if (town.Days.TryGetValue(day, out var known)) return known;
        var people = city.Background!;
        var trips = new List<Trip>(people.Count * 4);
        int homes = town.Homes.Length;
        for (int who = 0; who < people.Count && homes > 0; who++)
        {
            long id = people.FirstId + who;
            ulong self = world.Rng.StreamStateFor("background-self", id);
            short home = (short)Pick(ref self, homes);
            bool works = WorldRng.NextDouble(ref self) < WorkerShare;
            short work = Central(ref self, 3);
            double shift = WorldRng.NextDouble(ref self), early = WorldRng.NextDouble(ref self);
            ulong today = world.Rng.StreamStateFor("background-day", unchecked(id * 1_000_003L + day));
            if (works && WorldRng.NextDouble(ref today) < 0.86) // um dia de folga por semana, em média
            {
                double start = shift < NightShare ? 21 + 2 * early : shift < NightShare + LateShare ? 12.5 + 2 * early : 6.5 + 3.5 * early;
                long begin = (long)(start * Hour) + (long)(WorldRng.NextDouble(ref today) * 12 * Minute), end = begin + 8 * Hour + (long)(WorldRng.NextDouble(ref today) * 50 * Minute);
                Go(begin, home, work);
                if (WorldRng.NextDouble(ref today) < 0.75) Errand(begin + (long)((3.2 + 1.6 * WorldRng.NextDouble(ref today)) * Hour), 35, work, work, ref today);
                if (WorldRng.NextDouble(ref today) < 0.55) Errand(begin + (long)((1 + 2 * WorldRng.NextDouble(ref today)) * Hour), 15, work, work, ref today); // o serviço de rua
                if (WorldRng.NextDouble(ref today) < 0.6) Errand(end, 30, work, home, ref today); else Go(end, work, home);
                if (shift >= NightShare + LateShare && WorldRng.NextDouble(ref today) < 0.35) Errand(end + (long)((1.5 + 2 * WorldRng.NextDouble(ref today)) * Hour), 110, home, home, ref today);
            }
            else
            {
                Errand((long)((8 + 2.5 * WorldRng.NextDouble(ref today)) * Hour), 50, home, home, ref today);
                if (WorldRng.NextDouble(ref today) < 0.6) Errand((long)((9.5 + 2.5 * WorldRng.NextDouble(ref today)) * Hour), 30, home, home, ref today);
                if (WorldRng.NextDouble(ref today) < 0.85) Errand((long)((15 + 3.5 * WorldRng.NextDouble(ref today)) * Hour), 70, home, home, ref today);
                if (WorldRng.NextDouble(ref today) < 0.15) Errand((long)((20 + 3 * WorldRng.NextDouble(ref today)) * Hour), 150, home, home, ref today);
            }

            void Go(long at, short from, short to) { if (from != to) trips.Add(new Trip((int)at, who, from, to)); }

            void Errand(long at, int minutes, short from, short back, ref ulong draw) // vai a algum lugar, fica e volta (ou segue)
            {
                short to = Central(ref draw, 4);
                Go(at, from, to);
                Go(at + LongestWalk / 3 + (long)(minutes * Minute * (0.6 + 0.8 * WorldRng.NextDouble(ref draw))), to, back);
            }
        }

        var sorted = trips.OrderBy(t => t.OutMs).ThenBy(t => t.Who).ToArray();
        foreach (long old in town.Days.Keys.Where(d => Math.Abs(d - day) > 1).ToList()) town.Days.Remove(old);
        return town.Days[day] = sorted;

        short Central(ref ulong state, int tries) // o centro puxa: de alguns lugares ao acaso, o mais perto dele
        {
            int best = Pick(ref state, town.Places.Length);
            for (int i = 1; i < tries; i++)
                if (Pick(ref state, town.Places.Length) is var other && Near(town.Places[other], city.Location) < Near(town.Places[best], city.Location)) best = other;
            return (short)(homes + best);
        }
    }

    private static CellCoord[] RouteOf(WorldState world, Town town, short from, short to)
    {
        if (town.Routes.TryGetValue((from, to), out var known)) return known;
        var path = town.All[from] == town.All[to] ? [] : StreetRoutes.PathOf(world, town.All[from], town.All[to]);
        return town.Routes[(from, to)] = [.. path];
    }

    /// <summary>Quem está a pé na rua em <paramref name="nowMs"/>, pela ordem de saída. <paramref name="graceMs"/>: também quem chegou há tão pouco.</summary>
    public static IReadOnlyList<BackgroundWalk> Walking(WorldState world, City city, long nowMs, long graceMs = 0)
    {
        if (city.Background is not { Alive: > 0 } people || !world.StreetsOn) return [];
        var walks = new List<BackgroundWalk>();
        lock (Towns)
        {
            var town = TownOf(world, city);
            long today = nowMs / Day;
            for (long day = Math.Max(0, today - 1); day <= today; day++)
            {
                var trips = TripsOf(world, city, town, day);
                long start = day * Day, oldest = nowMs - LongestWalk - graceMs - start;
                int low = 0, high = trips.Length;
                while (low < high) { int mid = (low + high) / 2; if (trips[mid].OutMs < oldest) low = mid + 1; else high = mid; }
                for (; low < trips.Length && start + trips[low].OutMs <= nowMs; low++)
                {
                    var trip = trips[low];
                    var id = new NpcId(people.FirstId + trip.Who);
                    if (!people.Has(id)) continue;
                    long cellMs = CellMsOf(world, id.Value), gone = nowMs - start - trip.OutMs - graceMs;
                    var route = RouteOf(world, town, trip.From, trip.To);
                    if (route.Length > 1 && gone < (route.Length - 1) * cellMs) walks.Add(new BackgroundWalk(id, start + trip.OutMs, cellMs, route));
                }
            }
        }
        return walks;
    }

    /// <summary>A ida de um deles em curso agora; nula se está dentro de um prédio.</summary>
    public static BackgroundWalk? WalkOf(WorldState world, City city, NpcId id, long nowMs) => Walking(world, city, nowMs).LastOrDefault(w => w.Id == id);

    /// <summary>Quem passa a até <paramref name="reach"/> células de <paramref name="where"/> agora, do menor id ao maior.</summary>
    public static IReadOnlyList<NpcId> Passing(WorldState world, City city, CellCoord where, int reach)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        return [.. Walking(world, city, now).Where(w => Near(w.At(now), where) <= reach).Select(w => w.Id).Distinct().OrderBy(id => id.Value)];
    }
}
