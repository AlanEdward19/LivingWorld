namespace LivingWorld.Domain.Climate;

/// <summary>#1504: um pedaço do mapa com tempo próprio (<c>Climate.Weather.Places</c>): a cidade do porto que chove mais do que a do campo. Vale para as regiões do tempo cujo
/// meio cai no retângulo (células); o primeiro da lista vence. Tudo que lê o tempo da região lê isto: quem sai, a roupa, o varal, a batida na pista molhada, a lama.</summary>
public sealed record WeatherPlace
{
    public int X { get; init; }
    public int Y { get; init; }
    public int Width { get; init; }
    public int Depth { get; init; }

    /// <summary>Quantas vezes mais dias de chuva que a climatologia do mundo; os dias sem chuva ficam nublados na mesma medida.</summary>
    public double WetDays { get; init; } = 1;

    /// <summary>Quantas vezes mais chuva no mês, em mm. Acima de <see cref="WetDays"/>, chove também mais forte.</summary>
    public double Rain { get; init; } = 1;

    public bool Holds(int x, int y) => x >= X && y >= Y && x < X + Width && y < Y + Depth;

    /// <summary>O campo errado e o motivo, ou nulo.</summary>
    public string? Validate() =>
        Width < 1 || Depth < 1 ? "Width e Depth: devem ser >= 1"
        : !(WetDays is >= 0.1 and <= 5) ? "WetDays: fora de [0.1,5]"
        : !(Rain is >= 0.1 and <= 5) ? "Rain: fora de [0.1,5]" : null;
}
