using System.Text.Json.Serialization;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Simulation.Objects;

/// <summary>#304: uma peça que nasceu no mundo: quem a inventou, quando, por qual falta, de quais peças veio e quem sabe fazê-la. <c>Trips</c>/<c>OtherTrips</c>: as idas feitas nela, e as de quem não a inventou.</summary>
public sealed class MadeKind
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public long Inventor { get; set; }
    public long AtMs { get; set; }
    public string Motive { get; set; } = "";
    public string? A { get; set; }
    public string? B { get; set; }
    public List<long> Makers { get; set; } = [];

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public RideShape? Ride { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long Trips { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long OtherTrips { get; set; }
}

/// <summary>Um protótipo na bancada: a encomenda (<c>Seq</c>), de quem, por qual motivo e o que se imaginou (duas peças a juntar ou as medidas de um veículo).</summary>
public sealed record MakingWork(long Seq, long Npc, string Motive, string? A = null, string? B = null, RideShape? Ride = null);

/// <summary>A última tentativa de uma pessoa (dia) e quantas falharam.</summary>
public sealed record MakingTry(long Npc, long Day, int Failures);

/// <summary>Uma casa quis a peça, podia pagar e não tinha onde pôr: o último dia em que isso aconteceu.</summary>
public sealed record CrampedHome(long Household, string Object, long Day);

/// <summary>Os minutos que uma casa andou até as lojas, com o que é velho pesando menos a cada dia.</summary>
public sealed record WalkedHome(long Household, long Day, double Minutes);

/// <summary>O veículo que saiu com alguém e volta às <c>BackMs</c>.</summary>
public sealed record RideOut(long Building, int Piece, long BackMs);

/// <summary>#304: o estado canônico da invenção no sandbox.</summary>
public sealed class MakingLedger
{
    public List<MadeKind> Kinds { get; set; } = [];
    public List<MakingWork> Works { get; set; } = [];
    public List<MakingTry> Tries { get; set; } = [];
    public List<WalkedHome> Walked { get; set; } = [];
    public List<RideOut> Out { get; set; } = [];
    public List<CrampedHome> Cramped { get; set; } = [];

    internal MadeKind? Kind(string id)
    {
        foreach (var k in Kinds) if (k.Id == id) return k;
        return null;
    }
}
