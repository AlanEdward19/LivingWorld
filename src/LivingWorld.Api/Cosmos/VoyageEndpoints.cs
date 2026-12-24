using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;
using LivingWorld.Api.Admin;
using LivingWorld.Api.World;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Authoring;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Hosting;

namespace LivingWorld.Api.Cosmos;

/// <summary>#1179: as viagens a caminho daqui, para quem administra: onde estão, como vão e o que se manda fazer nelas (formato em
/// <c>docs/domain/cosmos-voyages.md</c>). Ninguém que vive ou joga no mundo sabe disto: só com o token de admin.</summary>
public static class VoyageEndpoints
{
    /// <param name="Hull">O que o acontecido tirou (ver <see cref="PassageMoment"/>).</param>
    public sealed record MomentView(long AtMs, string Kind, string? What, string? Name, double Hull, double Fuel, double SupportYears, double Health, double DelayDays, double OffKm);

    /// <param name="FromLy">De onde partiu e para onde vai; com a aceleração (g) e a velocidade máxima (c), o trajeto previsto.</param>
    /// <param name="EtaMs">Quando chega se nada mais acontecer; nulo = assim não chega.</param>
    /// <param name="Fuel">Em vezes o que a viagem inteira pedia.</param>
    /// <param name="Chance">A chance (0 a 1) de chegar, por quem não sabe o que vem.</param>
    public sealed record VoyageView(
        string Id, string FromId, string ToId, string FromName, string Species, string EndId, string? EndType, long EndAtMs, long DepartMs, long PlannedArriveMs, long? EtaMs,
        double[] FromLy, double[] ToLy, double AccelerationG, double MaxVelocityC, string Status, double[] PosLy, double DistanceLy, double LeftLy, double VelocityC,
        double Quality, double Fuel, double Hull, double SupportYears, double Health, double AgeYears, double Chance, IReadOnlyList<MomentView> Moments);

    public sealed record HazardView(string Id, string? Name);
    public sealed record VoyagesView(long TimeMs, IReadOnlyList<HazardView> Hazards, IReadOnlyList<VoyageView> Voyages);

    /// <param name="Kind">refuel, repair, fault, divert, ensure ou prevent.</param>
    public sealed record OrderRequest(string Kind, double? Amount = null, string? Hazard = null, int? X = null, int? Y = null);
    public sealed record OrderResult(double ChanceBefore, VoyageView Voyage);

    /// <summary>#1181: o que alguém deste mundo sabe de uma nave a caminho: a olho nu, um brilho num lugar do céu; com observatório, também
    /// <paramref name="LeftLy"/>, <paramref name="VelocityC"/> e <paramref name="EtaMs"/>. Nunca de onde vem nem quem vem dentro.</summary>
    /// <param name="PosLy">A direção de onde a luz chega: a olho nu, um ponto a um ano-luz naquele rumo.</param>
    public sealed record LightView(string Id, double[] PosLy, double[] ToLy, double Magnitude, long? SinceMs, double? LeftLy, double? VelocityC, long? EtaMs);

    /// <param name="Underway">Só com o token de admin: quantas naves vêm a caminho (o painel sabe se tem o que abrir sem pedir a conta delas).</param>
    public sealed record LightsView(long TimeMs, IReadOnlyList<LightView> Lights, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Underway = null);

    /// <summary>O que se leu do mundo parado; a conta da chance é cara e roda depois, sem segurar o relógio.</summary>
    private sealed record Moment(CosmosWorld Cosmos, IReadOnlyList<VoyageOrder> Orders, long NowMs)
    {
        public static Moment Of(WorldState world) => new(world.Cosmos!, [.. world.Sky?.Orders ?? []], world.CurrentDate.TotalMilliseconds);

        /// <summary>Cem futuros por viagem: a conta vale enquanto a viagem não mudar (ordem, acontecimento, ou mais um centésimo do caminho).</summary>
        public double Chance(Castaway who)
        {
            var known = Chances.GetOrCreateValue(Cosmos);
            var key = new ChanceKey([.. Orders.Where(o => o.Voyage == who.Id)], who.Passage!.Moments.Count(m => m.AtMs <= NowMs), (int)(100 * who.Passage.At(NowMs).LeftLy / who.Voyage.DistanceLy));
            if (known.TryGetValue(who.Id, out var had) && had.Key.Same(key)) return had.Chance;
            double chance = Passage.Chance(Cosmos, who, Orders, NowMs);
            known[who.Id] = (key, chance);
            return chance;
        }
    }

    private sealed record ChanceKey(IReadOnlyList<VoyageOrder> Orders, int Happened, int LeftPercent)
    {
        public bool Same(ChanceKey other) => Happened == other.Happened && LeftPercent == other.LeftPercent && Orders.SequenceEqual(other.Orders);
    }

    /// <summary>Uma conta por viagem, e some com o universo dela.</summary>
    private static readonly ConditionalWeakTable<CosmosWorld, ConcurrentDictionary<string, (ChanceKey Key, double Chance)>> Chances = [];

    public static void MapVoyageEndpoints(this WebApplication app, WorldHost host)
    {
        app.MapGet("/cosmos/voyages", (HttpContext http, IConfiguration config, SavedWorldLibrary library) =>
        {
            bool admin = AdminEndpoints.Authorize(http, config) is not null;
            lock (library.Gate)
            {
                if (host.Current is not { Cosmos: not null } world) return Results.NotFound(new { error = "este mundo não tem o bloco Cosmos" });
                return Results.Ok(new LightsView(world.CurrentDate.TotalMilliseconds, [.. CraftSights.Of(world).Select(Light)], admin ? VoyageOrders.Underway(world).Count : null));
            }
        });

        app.MapGet("/admin/cosmos/voyages", (HttpContext http, IConfiguration config, SavedWorldLibrary library) =>
        {
            if (AdminEndpoints.Authorize(http, config) is null) return Results.StatusCode(StatusCodes.Status403Forbidden);
            Moment at;
            IReadOnlyList<Castaway> all;
            lock (library.Gate)
            {
                if (host.Current is not { Cosmos: not null } world) return Results.NotFound(new { error = "este mundo não tem o bloco Cosmos" });
                (at, all) = (Moment.Of(world), VoyageOrders.Underway(world));
            }
            return Results.Ok(new VoyagesView(at.NowMs, [.. Hazards(at).Select(h => new HazardView(h.Id, h.Name))], [.. all.Select(c => View(at, c))]));
        });

        app.MapPost("/admin/cosmos/voyages/{id}/orders", (string id, OrderRequest request, HttpContext http, IConfiguration config, SavedWorldLibrary library, WorldAuthoringService commands, AdminAuditStore audit) =>
        {
            if (AdminEndpoints.Authorize(http, config) is not { } access) return Results.StatusCode(StatusCodes.Status403Forbidden);
            if (request.Kind is not { Length: > 0 } text || !char.IsLetter(text[0]) || !Enum.TryParse<VoyageOrderKind>(text, ignoreCase: true, out var kind))
                return Results.BadRequest(new { error = $"kind: um de {string.Join(", ", Enum.GetNames<VoyageOrderKind>().Select(Camel))}" });
            Moment before, after;
            Castaway? was;
            Result<Castaway> given;
            lock (library.Gate)
            {
                if (host.Current is not { Cosmos: not null } world) return Results.NotFound(new { error = "este mundo não tem o bloco Cosmos" });
                (before, was) = (Moment.Of(world), VoyageOrders.Underway(world).FirstOrDefault(c => c.Id == id));
                if (was is null) return Results.NotFound(new { error = "voyage: não está em curso" });
                given = commands.OrderVoyage(world, new VoyageOrder(id, 0, 0, kind) { Amount = request.Amount, Hazard = request.Hazard, X = request.X, Y = request.Y });
                audit.Append(BranchId.Root, world.CurrentDate.TotalHours, access.Actor, $"voyage.{Camel(kind.ToString())}", id, given.IsSuccess ? "ok" : $"rejected: {given.Error}");
                after = Moment.Of(world);
            }
            return given.IsSuccess ? Results.Ok(new OrderResult(before.Chance(was), View(after, given.Value!))) : Results.BadRequest(new { error = given.Error });
        });
    }

    private static LightView Light(CraftSight s)
    {
        var way = s.Glow.PosLy - s.ToLy;
        var at = s.Measured ? s.Glow.PosLy : s.ToLy + way * (1 / Math.Max(way.Length, 1e-15));
        return new LightView(s.Id, Pos(at), Pos(s.ToLy), Math.Round(s.Glow.Magnitude, 2), s.SinceMs, s.Measured ? s.Glow.LeftLy : null, s.Measured ? s.Glow.VelocityC : null, s.Measured ? s.ArriveMs : null);
    }

    private static IReadOnlyList<CraftHazard> Hazards(Moment at) => at.Cosmos.Rules.Events.Flight.Craft?.Hazards ?? [];

    private static VoyageView View(Moment at, Castaway who)
    {
        var (trip, state) = (who.Voyage, who.Passage!.At(at.NowMs));
        var plan = Passage.Of(at.Cosmos, who, at.Orders, new Outlook(at.NowMs, null)); // o que se espera de agora em diante, sem saber dos perigos
        return new VoyageView(
            who.Id, trip.FromId, trip.ToId, Named(at.Cosmos, trip.FromId), who.People.Species, who.End.Id, who.End.Data.Type, who.End.StartMs, trip.DepartMs, trip.ArriveMs,
            plan.End == PassageEnd.Arrived ? plan.EndMs : null, Pos(trip.FromLy), Pos(trip.ToLy), trip.AccelerationG, trip.MaxVelocityC, Camel(state.Status.ToString()), Pos(state.PosLy),
            trip.DistanceLy, state.LeftLy, state.VelocityC, who.Quality, state.Fuel, state.Hull, state.SupportYears, state.Health,
            who.DepartAgeYears + at.Cosmos.Rules.Events.Flight.AgingAboard * state.AboardYears, at.Chance(who),
            [.. who.Passage.Moments.Where(m => m.AtMs <= at.NowMs).Select(m => new MomentView(m.AtMs, Camel(m.Kind.ToString()),
                m.Kind == PassageMomentKind.Ordered ? Camel(m.What!) : m.What, Hazards(at).FirstOrDefault(h => m.Kind == PassageMomentKind.Hazard && h.Id == m.What)?.Name,
                m.Hull, m.Fuel, m.SupportYears, m.Health, m.DelayDays, m.OffKm))]);
    }

    private static string Named(CosmosWorld cosmos, string bodyId) => cosmos.FindBody(bodyId) is { } at ? CelestialNames.Body(cosmos, at.System, at.Body) : bodyId;
    private static double[] Pos(Vec3 p) => [p.X, p.Y, p.Z];
    private static string Camel(string s) => char.ToLowerInvariant(s[0]) + s[1..];
}
