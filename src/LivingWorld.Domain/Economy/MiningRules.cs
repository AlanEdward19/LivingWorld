namespace LivingWorld.Domain.Economy;

/// <summary>#308 (ADR-0072): o ofício que cava (bloco opcional <c>Mine</c> da receita). Num mapa com subsolo a produção deixa de sair do
/// nada: o turno cava solo e rocha até o veio e tira o minério dele até acabar. As saídas da receita dizem que minério se procura e quantas
/// unidades um trabalhador tira por dia na frente de lavra. Sem subsolo no mapa, a receita vale como antes.</summary>
public sealed record MiningRules
{
    /// <summary>Metros cúbicos de rocha de dureza 1 que um trabalhador tira por dia.</summary>
    public double DigM3PerWorkerDay { get; init; } = 1.0;

    /// <summary>Até onde a mina alcança a partir da casa dela, em metros.</summary>
    public double ReachM { get; init; } = 120;

    /// <summary>Profundidade máxima a que se desce, em metros.</summary>
    public double MaxDepthM { get; init; } = 25;

    /// <summary>Até que profundidade o veio dá sinal na superfície (terra manchada, água de cor, planta que gosta de metal), em metros.</summary>
    public double ProspectDepthM { get; init; } = 8;

    /// <summary>Quanto a mais custa cavar abaixo do lençol freático, tirando a água (0,6 = 60%).</summary>
    public double FloodedExtraWork { get; init; } = 0.6;

    /// <summary>Unidades de pedra que saem de cada metro cúbico de rocha cavada (0 = o entulho não se aproveita). O recurso é o
    /// <c>Relief.Subsoil.StoneResourceId</c>.</summary>
    public double StoneUnitsPerM3 { get; init; }

    public static string? Validate(MiningRules r)
    {
        foreach (var (name, v, lo, hi) in new[]
                 {
                     ("DigM3PerWorkerDay", r.DigM3PerWorkerDay, 0.001, 100_000.0), ("ReachM", r.ReachM, 1, 5000), ("MaxDepthM", r.MaxDepthM, 0.5, 5000),
                     ("ProspectDepthM", r.ProspectDepthM, 0, 5000), ("FloodedExtraWork", r.FloodedExtraWork, 0, 100), ("StoneUnitsPerM3", r.StoneUnitsPerM3, 0, 100_000),
                 })
            if (!(v >= lo && v <= hi)) return $"{name}: fora de [{lo}, {hi}]";
        return null;
    }
}
