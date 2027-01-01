using System.Text.Json.Serialization;

namespace LivingWorld.Simulation.Crime;

/// <summary>A justiça de uma cidade como gente (#165): quem julga, o costume (o rigor que as sentenças foram firmando, 1 = o da regra) e
/// quem está de guarda, com a gente que a cidade tinha na última revista do posto.</summary>
public sealed class CityCourt
{
    public Guid City { get; set; }
    public long Judge { get; set; } = -1;
    public double Custom { get; set; } = 1.0;
    public List<long> Guards { get; set; } = [];
    public int Residents { get; set; }
}

public enum CustodyKind : byte
{
    /// <summary>Preso à espera da corte.</summary>
    Awaiting = 1,

    /// <summary>Cumprindo pena de cadeia.</summary>
    Sentence = 2,

    /// <summary>No asilo do lugar que o cenário declara.</summary>
    Asylum = 3,

    /// <summary>O banido que voltou e se esconde na casa dos seus.</summary>
    Hidden = 4,
}

/// <summary>Quem não sai de um lugar por causa da justiça: preso, em asilo ou escondido.</summary>
public sealed class Custody
{
    public long Npc { get; set; }
    public CustodyKind Kind { get; set; }
    public long CaseId { get; set; } = -1;
    public Guid City { get; set; }
    public long StartTick { get; set; }

    /// <summary>Fim da pena ou do asilo; nulo = até a corte (ou até ser reconhecido).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? UntilTick { get; set; }
    public int X { get; set; }
    public int Y { get; set; }

    /// <summary>Hoje ninguém teve com que alimentar o preso (a casa, os parentes nem a cidade): a corte o solta sob palavra.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Unfed { get; set; }

    /// <summary>#1022: a comida que as visitas deixaram e o tick da última; ausentes sem nenhuma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long FoodLeft { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? LastVisitTick { get; set; }

    /// <summary>#1022: a vítima e quem denunciou, guardados com a pena: o caso sai do livro no dia seguinte ao julgamento, e nenhum dos dois visita quem os
    /// feriu. Só com a regra das visitas.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Victim { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Accuser { get; set; }

    /// <summary>#1247: quantas vezes foi apanhado tentando fugir antes do julgamento: pesa na pena.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int Attempts { get; set; }
}

/// <summary>Fiança no caixa da cidade: de quem, por quem foi paga e quanto. Volta a quem pagou no julgamento.</summary>
public sealed class BailBond
{
    public long Npc { get; set; }
    public long CaseId { get; set; }
    public long Payer { get; set; }
    public Guid City { get; set; }
    public long Coin { get; set; }

    /// <summary>O caso acabou: a cidade deve devolver (assim que o caixa tiver).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Due { get; set; }
}

/// <summary>O que um condenado ainda deve: à vítima, ou à cidade (<see cref="Creditor"/> -1). Paga com o que ganha ou com dias de trabalho.</summary>
public sealed class PenalDebt
{
    public long Npc { get; set; }
    public long Creditor { get; set; } = -1;
    public Guid City { get; set; }
    public long Coin { get; set; }
    public long SinceTick { get; set; }
}

/// <summary>Um banido (ou fugido) que ainda vive fora: por qual crime, desde quando e quantas vezes já voltou escondido.</summary>
public sealed class Outlaw
{
    public long Npc { get; set; }
    public long CaseId { get; set; }
    public CrimeKind Kind { get; set; }
    public Guid City { get; set; }
    public long SinceTick { get; set; }
    public int Returns { get; set; }

    /// <summary>#1022: a vítima e quem denunciou, para a pena de quem volta (<see cref="Custody.Victim"/>). Só com a regra das visitas.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Victim { get; set; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? Accuser { get; set; }

    /// <summary>Guarda os dois, do caso ou, se ele já saiu do livro, da prisão em que estava.</summary>
    internal Outlaw Against(CrimeCase? crime, Custody? was, bool visits)
    {
        if (!visits) return this;
        Victim = crime is { Victim: >= 0 } ? crime.Victim : was?.Victim ?? Victim;
        Accuser = crime is { ReportedBy: >= 0 } ? crime.ReportedBy : was?.Accuser ?? Accuser;
        return this;
    }
}

/// <summary>Uma criança que ficou sem adulto em casa porque quem cuidava dela foi preso: com quem está até ele sair.</summary>
public sealed class Ward
{
    public long Child { get; set; }
    public long Held { get; set; }
    public long Home { get; set; }
}

/// <summary>O estado da corte (#165), canônico: cidades em ordem de id, as listas em ordem de chegada.</summary>
public sealed class CourtLedger
{
    public List<CityCourt> Cities { get; init; } = [];
    public List<Custody> Custody { get; init; } = [];
    public List<BailBond> Bonds { get; init; } = [];
    public List<PenalDebt> Debts { get; init; } = [];
    public List<Outlaw> Outlaws { get; init; } = [];

    /// <summary>As crianças acolhidas enquanto dura a prisão de quem cuida delas; nulo = nenhuma até hoje.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public List<Ward>? Wards { get; set; }

    /// <summary>Preso ou em asilo: não está em casa para cuidar de ninguém (o banido escondido está).</summary>
    public bool AwayFromHome(long npc) => Custody.Count > 0 && CustodyOf(npc) is { Kind: not CustodyKind.Hidden };

    public Custody? CustodyOf(long npc)
    {
        foreach (var c in Custody) if (c.Npc == npc) return c;
        return null;
    }

    public CityCourt? CityOf(Guid city)
    {
        foreach (var c in Cities) if (c.City == city) return c;
        return null;
    }

    public CityCourt EnsureCity(Guid city)
    {
        if (CityOf(city) is { } had) return had;
        var fresh = new CityCourt { City = city };
        Cities.Add(fresh);
        Cities.Sort((a, b) => a.City.CompareTo(b.City));
        return fresh;
    }

    public Outlaw? OutlawOf(long npc)
    {
        foreach (var o in Outlaws) if (o.Npc == npc) return o;
        return null;
    }
}
