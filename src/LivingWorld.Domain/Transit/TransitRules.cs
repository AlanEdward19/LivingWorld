using System.Text.Json.Serialization;
using LivingWorld.Domain.Objects;

namespace LivingWorld.Domain.Transit;

/// <summary>#1367/#1541: uma linha de ônibus do cenário. Ela corta a cidade de uma ponta à outra pela rua, vai a um lugar fora do mapa (<see cref="Toward"/>) e volta pelo mesmo caminho. O trajeto e as paradas saem das ruas
/// da cidade em que fica a garagem (o lugar do tipo <see cref="EmployerType"/>); sem motorista no turno, não há ônibus.</summary>
public sealed record TransitLine(string Id, string Name, string Toward, int EmployerType, string Vehicle)
{
    public long Price { get; init; } = 4;

    /// <summary>A cor da lataria (6 dígitos hexadecimais); nula: a do modelo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Color { get; init; }

    /// <summary>A primeira saída (<c>FromHour:FromMin</c>), de quantos em quantos minutos e até que hora.</summary>
    public int FromHour { get; init; } = 6;
    public int FromMin { get; init; }
    public int EveryMin { get; init; } = 60;
    public int ToHour { get; init; } = 21;

    /// <summary>Quantos minutos do fim do mapa até <see cref="Toward"/>, e quantos ele fica fora antes de entrar de novo.</summary>
    public int RideMin { get; init; } = 12;
    public int AwayMin { get; init; } = 30;

    /// <summary>De quantas em quantas células há uma parada, e quantos segundos o ônibus espera em cada uma.</summary>
    public int StopEveryCells { get; init; } = 24;

    /// <summary>Até quantas células do meio da cidade a linha vai, num mapa maior que ela (várias cidades). 0: até a borda do mapa.</summary>
    public int ReachCells { get; init; }
    public int DwellSec { get; init; } = 15;

    /// <summary>A parte dos lugares que a gente dos outros bairros já ocupa, na hora comum e na do movimento.</summary>
    public double Crowd { get; init; } = 0.3;

    /// <summary>#1541: a chance de o ônibus quebrar num dia de serviço (0 a 1); 0: nunca.</summary>
    public double Breakdown { get; init; }
    public double Rush { get; init; } = 0.8;
    public IReadOnlyList<int> RushHours { get; init; } = [7, 8, 17, 18];

    /// <summary>Do que essa gente paga, a parte que sobra para a garagem daqui (o resto fica com a empresa e o combustível). Vem do dinheiro de fora que a cidade guarda.</summary>
    public double FareShare { get; init; } = 0.4;
}

/// <summary>O transporte público do cenário (bloco opcional <c>Transit</c>; ausente = nada muda no mundo nem no hash). Exige um mundo com vaga de carro na rua, de onde sai o trajeto.</summary>
public sealed record TransitRules
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<TransitLine> Lines { get; init; } = [];

    /// <summary>Até quantas células alguém anda de casa até a parada.</summary>
    public int WalkCells { get; init; } = 90;

    /// <summary>Quantos minutos se espera um ônibus que não veio, e quantos antes da hora se chega à parada.</summary>
    public int PatienceMin { get; init; } = 8;
    public int EarlyMin { get; init; } = 2;

    /// <summary>Quantos minutos na parada alguém aceita de antemão: se o próximo ônibus demora mais, sai noutra hora ou de outro jeito.</summary>
    public int WaitMin { get; init; } = 25;

    /// <summary>Quanto custa deixar o carro o dia inteiro no centro (0: nada, e quem tem carro não pensa em ônibus), e que parte do que ela ganha por hora vale uma hora perdida no caminho.</summary>
    public long ParkPrice { get; init; }
    public double TimeWorth { get; init; } = 0.5;

    /// <summary>A partir de que idade se anda de ônibus sem um adulto.</summary>
    public int MinAge { get; init; } = 12;

    /// <summary>Os modelos que as linhas citam, já com a forma: quem carrega o cenário os tira do catálogo de veículos.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public IReadOnlyList<HomeVehicle>? Vehicles { get; init; }

    public string? Problem()
    {
        if (Lines.Count is 0 or > 8) return "Transit.Lines: de 1 a 8 linhas";
        if (WalkCells is < 5 or > 400) return "Transit.WalkCells: de 5 a 400";
        if (PatienceMin is < 1 or > 60) return "Transit.PatienceMin: de 1 a 60";
        if (EarlyMin is < 0 or > 30) return "Transit.EarlyMin: de 0 a 30";
        if (WaitMin is < 1 or > 240) return "Transit.WaitMin: de 1 a 240";
        if (ParkPrice is < 0 or > 10_000) return "Transit.ParkPrice: de 0 a 10000";
        if (!(TimeWorth is >= 0 and <= 5)) return "Transit.TimeWorth: de 0 a 5";
        if (MinAge is < 0 or > 120) return "Transit.MinAge: de 0 a 120";
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Lines.Count; i++)
            if (Problem(Lines[i], ids) is { } wrong) return $"Transit.Lines[{i}].{wrong}";
        return null;
    }

    private static string? Problem(TransitLine l, HashSet<string> ids)
    {
        if (string.IsNullOrWhiteSpace(l.Id) || l.Id.Length > 40 || l.Id.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('-' or '_')) || !ids.Add(l.Id)) return "Id: letras, números, '-' e '_', sem repetir";
        if (string.IsNullOrWhiteSpace(l.Name) || l.Name.Length > 60) return "Name: o nome da linha, até 60 letras";
        if (string.IsNullOrWhiteSpace(l.Toward) || l.Toward.Length > 60) return "Toward: aonde ela vai, até 60 letras";
        if (l.EmployerType < 1) return "EmployerType: o tipo de lugar da garagem";
        if (string.IsNullOrWhiteSpace(l.Vehicle)) return "Vehicle: o modelo do veículo";
        if (l.Color is { } color && (color.Length != 6 || !color.All(char.IsAsciiHexDigit))) return "Color: 6 dígitos hexadecimais";
        if (l.Price is < 0 or > 10_000) return "Price: de 0 a 10000";
        if (l.FromHour is < 0 or > 23 || l.ToHour <= l.FromHour || l.ToHour > 24) return "FromHour/ToHour: de 0 a 24, a primeira antes da última";
        if (l.FromMin is < 0 or > 59) return "FromMin: de 0 a 59";
        if (l.EveryMin is < 10 or > 720) return "EveryMin: de 10 a 720";
        if (l.RideMin is < 1 or > 240) return "RideMin: de 1 a 240";
        if (l.AwayMin < 2 * l.RideMin || l.AwayMin > 600) return "AwayMin: ao menos duas vezes RideMin, até 600";
        if (l.StopEveryCells is < 6 or > 400) return "StopEveryCells: de 6 a 400";
        if (l.ReachCells is not 0 and (< 40 or > 2000)) return "ReachCells: 0 (até a borda do mapa) ou de 40 a 2000";
        if (l.DwellSec is < 3 or > 300) return "DwellSec: de 3 a 300";
        if (Wrong(l.Breakdown) || Wrong(l.Crowd) || Wrong(l.Rush) || Wrong(l.FareShare)) return "Breakdown/Crowd/Rush/FareShare: de 0 a 1";
        return l.RushHours.Any(h => h is < 0 or > 23) ? "RushHours: horas de 0 a 23" : null;
    }

    private static bool Wrong(double share) => !(share >= 0 && share <= 1);
}
