using LivingWorld.Domain.Tectonics;

namespace LivingWorld.Domain.Geography.Relief;

/// <summary>#308: o que o relevo local herda do planeta (#310): altitude, aspereza (0 planície, 1 serra), família e idade da rocha.</summary>
public sealed record GeologySite(double ElevationM, double Ruggedness, RockType Rock, bool Volcanic)
{
    /// <summary>Sem tectônica no cenário: a altitude e a rocha que o bloco <c>Relief</c> declara, com a aspereza cheia.</summary>
    public static GeologySite Of(ReliefRules rules) =>
        new(rules.BaseElevationM, 1.0, rules.Subsoil?.Rock ?? RockType.Sedimentary, false);

    /// <summary>O lugar do planeta: a planície do interior dá um terço do relevo pedido; a cordilheira, todo ele.</summary>
    public static GeologySite Of(TectonicSite site) =>
        new(site.ElevationM, 0.35 + 0.65 * site.Relief.ReliefSteps / PlanetTectonics.MaxLocalReliefSteps, site.Rock, site.Volcanic);
}

/// <summary>#308: tudo de que o relevo e o subsolo dependem. É o que o snapshot guarda: os campos por célula são função pura disto e
/// renascem iguais ao carregar (centenas de KB a menos por save). <see cref="Generator"/> é a versão da conta que os faz: mudar a conta pede
/// outro número e a conta antiga guardada ao lado, senão o mundo salvo mudaria de chão calado. Ausente no save = a primeira.</summary>
public sealed record ReliefSpec(ReliefRules Rules, GeologySite Site, ulong Seed, int Width, int Height, IReadOnlyList<CellCoord> Anchors, int Generator = 1)
{
    /// <summary>A versão que os mundos novos usam. <c>ReliefGoldenTests</c> trava o resultado de cada versão.</summary>
    public const int CurrentGenerator = 1;
}
