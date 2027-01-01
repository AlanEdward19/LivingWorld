using LivingWorld.Domain.Geography;

namespace LivingWorld.Domain.Cities;

/// <summary>#1367: um pedaço de um bairro: o retângulo dele no mapa e quanto a cidade cuida dali. O bairro que não cabe num retângulo repete o nome noutro item.</summary>
public sealed record Neighborhood(string Name, int X, int Y, int Width, int Depth)
{
    /// <summary>De cada dez vezes que a ronda passaria por um lugar daqui, em quantas ela passa (1 = todas; 0 = nunca).</summary>
    public double Patrol { get; init; } = 1;

    /// <summary>Quanto custa comprar, comer e se divertir aqui, sobre o preço do dado (1 = o mesmo).</summary>
    public double Prices { get; init; } = 1;

    /// <summary>Quanto a rua precisa se gastar até a cidade vir consertar: 1 = no ponto do cenário; 0,5 = só na metade dele.</summary>
    public double Upkeep { get; init; } = 1;

    public bool Has(CellCoord at) => at.X >= X && at.X < X + Width && at.Y >= Y && at.Y < Y + Depth;
}

/// <summary>Os bairros do cenário (bloco opcional <c>Neighborhoods</c>; ausente = a cidade cuida de tudo por igual). Onde dois se cruzam, vale o primeiro da lista.</summary>
public sealed record NeighborhoodRules
{
    public IReadOnlyList<Neighborhood> Areas { get; init; } = [];

    public Neighborhood? At(CellCoord at)
    {
        for (int i = 0; i < Areas.Count; i++) if (Areas[i].Has(at)) return Areas[i];
        return null;
    }

    public double PatrolAt(CellCoord at) => At(at)?.Patrol ?? 1;

    public double UpkeepAt(CellCoord at) => At(at)?.Upkeep ?? 1;

    /// <summary>O preço do dado no bairro de <paramref name="at"/>: nunca menos de 1, e o que é de graça segue de graça.</summary>
    public long PriceAt(CellCoord at, long price) => price <= 0 || At(at) is not { } here ? price : Math.Max(1, (long)Math.Round(price * here.Prices));

    public string? Problem()
    {
        if (Areas.Count is 0 or > 64) return "Neighborhoods.Areas: de 1 a 64 itens";
        for (int i = 0; i < Areas.Count; i++)
        {
            var a = Areas[i];
            if (string.IsNullOrWhiteSpace(a.Name) || a.Name.Length > 40) return $"Neighborhoods.Areas[{i}].Name: de 1 a 40 letras";
            if (a.Width < 1 || a.Depth < 1 || a.X < 0 || a.Y < 0) return $"Neighborhoods.Areas[{i}]: X e Y a partir de 0, Width e Depth a partir de 1";
            if (a.Patrol is not (>= 0 and <= 1)) return $"Neighborhoods.Areas[{i}].Patrol: de 0 a 1";
            if (a.Prices is not (>= 0.25 and <= 4)) return $"Neighborhoods.Areas[{i}].Prices: de 0,25 a 4";
            if (a.Upkeep is not (>= 0 and <= 1)) return $"Neighborhoods.Areas[{i}].Upkeep: de 0 a 1";
            if (Areas.Any(b => b.Name == a.Name && (b.Patrol != a.Patrol || b.Prices != a.Prices || b.Upkeep != a.Upkeep)))
                return $"Neighborhoods.Areas[{i}]: os pedaços de '{a.Name}' precisam ter os mesmos Patrol, Prices e Upkeep";
        }

        return null;
    }
}
