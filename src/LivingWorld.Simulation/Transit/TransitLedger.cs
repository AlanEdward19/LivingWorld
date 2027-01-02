using System.Text.Json.Serialization;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Simulation.Transit;

/// <summary>Uma parada: em que ponto do trajeto o ônibus encosta e a célula da calçada em que se espera.</summary>
public sealed record TransitStop(int At, int X, int Y)
{
    [JsonIgnore] public CellCoord Cell => new(X, Y);
}

/// <summary>O trajeto de uma linha numa cidade: os pontos, em meias células (como <c>CarTrip.Line</c>), de uma ponta do mapa à outra, e as paradas na ordem da ida. Sem pontos: as ruas de lá não deixam passar um ônibus.</summary>
public sealed record TransitRoute(string Line, Guid City, IReadOnlyList<CellCoord> Points, IReadOnlyList<TransitStop> Stops)
{
    /// <summary>O último dia em que se conferiu se o ônibus ainda passa por ele (uma casa nova, um muro).</summary>
    public long Day { get; init; }
}

/// <summary>Uma viagem em curso: entra no mapa em <see cref="OutMs"/>, sai dele, e na volta acaba em <see cref="HomeMs"/>. <see cref="Others"/>: a gente de outros bairros a bordo.</summary>
public sealed record TransitRun(string Line, Guid City, long Driver, long OutMs, long HomeMs, int Others);

/// <summary>Alguém com o ônibus. <see cref="Phase"/>: <c>go</c> (a pé até a parada, desde <see cref="SinceMs"/>, por <see cref="Foot"/>), <c>wait</c> (na parada), <c>ride</c> (a bordo), <c>town</c> (lá fora, à espera do de volta) e
/// <c>home</c> (a pé até a porta). <see cref="To"/>: a parada em que desce; <see cref="Town"/>, o lugar fora do mapa. <see cref="DueMs"/>: quando se olha de novo, e quem ficou para trás segue a pé.</summary>
public sealed record TransitSeat(long Who, string Line, Guid City, string Phase, int Stop, int To, long DueMs)
{
    public const string Go = "go", Wait = "wait", Ride = "ride", Out = "town", Home = "home";
    public const int Town = -1;

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long SinceMs { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<CellCoord>? Foot { get; init; }

    /// <summary>A partir de quando espera o de volta (o fim do turno ou do passeio).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long ReadyMs { get; init; }

    /// <summary>Quem joga: viaja entre as paradas do mapa, pelo próprio pé.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Own { get; init; }
}

/// <summary>O que o transporte tem de próprio no mundo: os trajetos, as viagens de agora e quem está nelas.</summary>
public sealed record TransitLedger
{
    public IReadOnlyList<TransitRoute> Routes { get; init; } = [];
    public IReadOnlyList<TransitRun> Runs { get; init; } = [];
    public IReadOnlyList<TransitSeat> Seats { get; init; } = [];

    /// <summary>Quantas viagens saíram e quantas não (sem motorista ou com a rua tomada), e quantas passagens os moradores pagaram.</summary>
    public long Made { get; init; }
    public long Missed { get; init; }
    public long Fares { get; init; }

    public TransitSeat? Of(long who)
    {
        for (int i = 0; i < Seats.Count; i++) if (Seats[i].Who == who) return Seats[i];
        return null;
    }

    public TransitRoute? RouteOf(string line, Guid city)
    {
        for (int i = 0; i < Routes.Count; i++) if (Routes[i].City == city && Routes[i].Line == line) return Routes[i];
        return null;
    }

    public TransitRun? RunOf(string line, Guid city)
    {
        for (int i = 0; i < Runs.Count; i++) if (Runs[i].City == city && Runs[i].Line == line) return Runs[i];
        return null;
    }

    internal TransitLedger Put(TransitSeat seat) => this with { Seats = [.. Seats.Where(s => s.Who != seat.Who).Append(seat).OrderBy(s => s.Who)] };
    internal TransitLedger Drop(long who) => this with { Seats = [.. Seats.Where(s => s.Who != who)] };
    internal TransitLedger Put(TransitRoute route) => this with { Routes = [.. Routes.Where(r => r.Line != route.Line || r.City != route.City).Append(route).OrderBy(r => r.Line, StringComparer.Ordinal).ThenBy(r => r.City)] };
    internal TransitLedger Put(TransitRun run) => this with { Runs = [.. Drop(run).Runs.Append(run).OrderBy(r => r.Line, StringComparer.Ordinal).ThenBy(r => r.City)] };
    internal TransitLedger Drop(TransitRun run) => this with { Runs = [.. Runs.Where(r => r.Line != run.Line || r.City != run.City)] };
}
