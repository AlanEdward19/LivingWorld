using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.IO.Compression;
using System.Runtime.CompilerServices;
using System.Text.Json;
using LivingWorld.Domain.Astronomy;
using LivingWorld.Domain.Atmosphere;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Hosting;
using Microsoft.AspNetCore.Http.Json;
using Microsoft.Extensions.Options;
using Microsoft.Net.Http.Headers;

namespace LivingWorld.Api.Planet;

/// <summary>Superfície do planeta (#311): grade equirretangular de <see cref="W"/> × <see cref="H"/>, linha 0 no norte, coluna 0 em
/// −180°, linha por linha. Cada camada em base64, inteiros little-endian: <see cref="Height"/> int16 (m sobre o mar; negativo =
/// fundo), <see cref="Biome"/> uint8 (índice em <see cref="Biomes"/>), <see cref="Water"/> uint8 (0 terra, 1 mar, 2 mar gelado),
/// <see cref="Temperature"/> int16 (média do ano, décimos de °C), <see cref="Rain"/> uint16 (mm por ano).</summary>
public sealed record PlanetSurfaceResponse(string BodyId, int W, int H, string Version, double RadiusKm, string Height, string Biome,
    string Water, string Temperature, string Rain, IReadOnlyList<string> Biomes);

/// <summary>O tempo do planeta (#311) na hora pedida: grade grossa de <see cref="W"/> × <see cref="H"/> (mesma ordem da superfície) com
/// vento (<see cref="WindEast"/>, <see cref="WindNorth"/>: int16 little-endian, centímetros por segundo) e nuvem
/// (<see cref="Cloud"/>: uint8, 0 céu limpo a 255 coberto) em base64, as tempestades vivas e a maré na costa da cidade (nula longe
/// do mar e em planeta sem oceano).</summary>
public sealed record PlanetWeatherResponse(string BodyId, long AtMs, int W, int H, string WindEast, string WindNorth, string Cloud,
    IReadOnlyList<PlanetStormResponse> Storms, PlanetTideResponse? Tide);

/// <summary>Maré na costa da cidade (#312), em metros: amplitude da sizígia, a do dia (segue a lua) e o nível da hora sobre o médio.</summary>
public sealed record PlanetTideResponse(double SpringRangeM, double RangeM, double LevelM);

/// <summary>Uma tempestade: <see cref="Kind"/> é <c>cyclone</c>, <c>tropicalDepression</c>, <c>tropicalStorm</c> ou <c>hurricane</c>;
/// <see cref="Intensity"/> vai de 0 a 1 (vento máximo ÷ 70 m/s, a categoria 5); rumo em graus a partir do norte, sentido horário.</summary>
public sealed record PlanetStormResponse(long Id, string Kind, double Lat, double Lon, double RadiusKm, double Intensity, double HeadingDeg, double WindMs);

/// <summary>Rotas do planeta vivo (#311, #312; contrato do épico #687).</summary>
public static class PlanetEndpoints
{
    /// <summary>O planeta da cidade: aceito em toda rota no lugar do id que o universo dá a ele (<c>home_world</c>).</summary>
    public const string Home = "home";

    public static void MapPlanetEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/planet/{bodyId}/surface", (string bodyId, HttpContext http, IOptions<JsonOptions> json) =>
            StateOf(host, bodyId, out var problem) is { } state ? Send(http, Ready.GetValue(state, _ => new()).GetOrAdd(bodyId, id => Pack(id, state, json.Value))) : problem!);

        app.MapGet("/planet/{bodyId}/weather", (string bodyId, long? atMs) =>
        {
            if (StateOf(host, bodyId, out var problem) is not { } state) return problem!;
            long at = atMs ?? host.Current.CurrentDate.TotalHours * HourMs;
            if (Math.Abs(at) > MaxAtMs) return Results.BadRequest(new { error = $"atMs: fora de ±{MaxAtMs}" });
            return Results.Ok(WeatherOf(bodyId, at, state.WeatherFor(host.Current.Calendar), TideOf(host, at)));
        });
    }

    /// <summary>A superfície pronta para mandar: não muda enquanto o planeta for o mesmo, então se monta uma vez por nome do corpo.</summary>
    private sealed record PackedSurface(byte[] Json, byte[] Gzip, string ETag);

    private static readonly ConditionalWeakTable<PlanetState, ConcurrentDictionary<string, PackedSurface>> Ready = new();

    private static PackedSurface Pack(string bodyId, PlanetState state, JsonOptions json)
    {
        var body = SurfaceOf(bodyId, state);
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(body, json.SerializerOptions);
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.SmallestSize, leaveOpen: true)) gzip.Write(plain);
        return new PackedSurface(plain, packed.ToArray(), $"W/\"{body.Version}-{bodyId}\""); // fraca: vale para o corpo comprimido e o aberto
    }

    private static IResult Send(HttpContext http, PackedSurface surface)
    {
        http.Response.Headers.ETag = surface.ETag;
        http.Response.Headers.CacheControl = "no-cache"; // guarda, mas confere: outro mundo tem outro planeta na mesma rota
        http.Response.Headers.Vary = "Accept-Encoding";
        if (http.Request.GetTypedHeaders().IfNoneMatch is { Count: > 0 } known
            && known.Any(k => k.Equals(EntityTagHeaderValue.Any) || k.ToString() == surface.ETag)) return Results.StatusCode(StatusCodes.Status304NotModified);
        bool gzip = http.Request.GetTypedHeaders().AcceptEncoding.Any(e => e.Value.Equals("gzip", StringComparison.OrdinalIgnoreCase) && e.Quality is null or > 0);
        if (gzip) http.Response.Headers.ContentEncoding = "gzip";
        return Results.Bytes(gzip ? surface.Gzip : surface.Json, "application/json; charset=utf-8");
    }

    private const long HourMs = 3_600_000;

    /// <summary>Um milhão de anos: além disso a conta em ponto flutuante perde a hora.</summary>
    private const long MaxAtMs = 1_000_000L * 365 * 24 * HourMs;

    /// <summary>Vento (m/s) que vale intensidade 1.</summary>
    private const double FullIntensityMs = 70;

    private static PlanetWeatherResponse WeatherOf(string bodyId, long atMs, PlanetWeather weather, PlanetTideResponse? tide)
    {
        double hour = (double)atMs / HourMs;
        var rules = weather.Climate.Atmosphere.Storms;
        var (east, north, cloud) = weather.GridAt(hour);
        var storms = weather.StormsAt(hour).Select(s => new PlanetStormResponse(s.Storm.Id, KindName(s.Storm.KindAt(s.Fix.WindMs, rules!)),
            Math.Round(s.Fix.LatDeg, 3), Math.Round(s.Fix.LonDeg, 3), Math.Round(s.Fix.RadiusKm, 1), Math.Round(Math.Min(1, s.Fix.WindMs / FullIntensityMs), 3),
            Math.Round(s.Fix.HeadingDeg, 1), Math.Round(s.Fix.WindMs, 1))).ToArray();
        return new PlanetWeatherResponse(bodyId, atMs, PlanetWeather.GridWidth, PlanetWeather.GridHeight, Shorts(east, 100), Shorts(north, 100),
            Convert.ToBase64String(Array.ConvertAll(cloud, c => (byte)Math.Round(c * 255))), storms, tide);
    }

    private static PlanetTideResponse? TideOf(WorldHost host, long atMs)
    {
        if (host.Current.ClimateRules.Weather is not { Site.SpringTideRangeM: > 0 and var spring, Planet: { } planet }) return null;
        double days = (double)atMs / HourMs / host.Current.Calendar.HoursPerDay;
        return new PlanetTideResponse(Math.Round(spring, 2), Math.Round(spring * PlanetAstronomy.TideRange(planet, days), 2),
            Math.Round(spring / 2 * PlanetAstronomy.TideLevel(planet, days), 2));
    }

    private static string KindName(StormKind kind) => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString());

    private static PlanetState? StateOf(WorldHost host, string bodyId, out IResult? problem)
    {
        problem = null;
        if (bodyId != Home && bodyId != host.Current.Cosmos?.WorldBodyId)
        {
            problem = Results.NotFound(new { error = $"corpo desconhecido: {bodyId}" });
            return null;
        }
        var state = PlanetClimates.Of(host.Current);
        if (state is null) problem = Results.NotFound(new { error = "o mundo não declara Climate.Weather.Planet.Atmosphere" });
        return state;
    }

    private static PlanetSurfaceResponse SurfaceOf(string bodyId, PlanetState state)
    {
        var s = PlanetSurface.Of(state.Map, state.Climate);
        return new PlanetSurfaceResponse(bodyId, s.Width, s.Height, s.Version.ToString("x16"), state.Map.RadiusKm,
            Shorts(s.ElevationM, 1), Bytes(s.Biomes, b => (byte)b), Bytes(s.Water, w => (byte)w), Shorts(s.TemperatureC, 10), UShorts(s.RainMm),
            Enum.GetNames<Biome>());
    }

    internal static string Bytes<T>(T[] values, Func<T, byte> of) => Convert.ToBase64String(Array.ConvertAll(values, v => of(v)));

    internal static string Shorts(double[] values, double scale)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), (short)Math.Clamp(Math.Round(values[i] * scale), short.MinValue, short.MaxValue));
        return Convert.ToBase64String(bytes);
    }

    private static string UShorts(double[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(i * 2), (ushort)Math.Clamp(Math.Round(values[i]), 0, ushort.MaxValue));
        return Convert.ToBase64String(bytes);
    }
}
