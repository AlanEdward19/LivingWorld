namespace LivingWorld.Domain.Invention;

/// <summary>O ar para quem inventa (#178): dado do cenário, ligado pelo bloco <c>Invention.Air</c>; ausente = o mundo de antes, com o mesmo
/// hash. Só leis e matéria: a sonda (<see cref="PhysicsEvaluator.Fly"/>) diz o que o vento ergue, o que o ar quente ergue e o que a força de
/// uma pessoa sustenta. O que não voa, não voa por conta, não por proibição. Fontes em <c>docs/domain/invention-air.md</c>.</summary>
public sealed record AirRules
{
    // --- o ar e o fogo ---

    /// <summary>Densidade do ar a 15 °C ao nível do mar, g/m³ (atmosfera padrão), e a temperatura dele em kelvin.</summary>
    public int DensityGM3 { get; init; } = 1225;
    public int AmbientK { get; init; } = 288;

    /// <summary>Quanto uma fogueira embaixo da boca deixa o ar de dentro mais quente que o de fora (K).</summary>
    public int FireHeatK { get; init; } = 80;

    /// <summary>Calor que o pano perde (W por m² e por kelvin), a energia da lenha seca (kJ/kg) e a parte dela (‰) que fica dentro.</summary>
    public int LossWm2K { get; init; } = 7;
    public int FuelKJPerKg { get; init; } = 15_000;
    public int FuelEfficiencyPm { get; init; } = 500;

    /// <summary>Impermeabilidade (‰) a partir da qual uma lâmina segura o ar quente o bastante.</summary>
    public int GasTightPm { get; init; } = 300;

    /// <summary>Lenha que sobe junto, em minutos de fogo, no mínimo.</summary>
    public int MinFireMinutes { get; init; } = 10;

    /// <summary>O vento (mm/s) com que se solta uma peça presa por linha: a média do ano na altura de um telhado; no dia da travessia vale o
    /// vento do dia. Acima de <see cref="SafeWindMmS"/> ninguém sobe.</summary>
    public int WindMmS { get; init; } = 5000;
    public int SafeWindMmS { get; init; } = 8000;

    /// <summary>A rajada, em vezes (‰) o vento médio: a força vai com o quadrado, e é ela que a armação tem de aguentar.</summary>
    public int GustPm { get; init; } = 1500;

    /// <summary>Quanto (‰ da meia largura) o peso pode puxar de lado antes de a lâmina presa deitar.</summary>
    public int TiltPm { get; init; } = 100;

    /// <summary>Coeficiente de sustentação (‰) de uma lâmina plana inclinada no vento, e quantas vezes a sustentação passa do arrasto (‰)
    /// numa asa plana e grosseira.</summary>
    public int LiftPm { get; init; } = 800;
    public int LiftToDragPm { get; init; } = 4000;

    /// <summary>Uma parte é lâmina quando a espessura cabe tantas vezes na largura e no comprimento.</summary>
    public int PanelThinness { get; init; } = 8;

    // --- o que se faz com o que voa ---

    /// <summary>Peso da linha (g por metro) que a peça leva para o outro lado da água e que guia quem atravessa.</summary>
    public int LineGramsPerM { get; init; } = 2;

    /// <summary>Minutos de soltar e prender a linha, por travessia, e o que resta (‰) do desvio do vau com ela.</summary>
    public int LineMinutes { get; init; } = 15;
    public int LinePm { get; init; } = 500;

    /// <summary>Minutos de armar, aquecer e subir, para quem vai a bordo.</summary>
    public int LaunchMinutes { get; init; } = 30;

    // --- quem tenta e o que arrisca ---

    /// <summary>Chance (‰) de quem perde tempo na água e resolve inventar pensar em ir por cima; cresce com a abertura e com cada coisa que já
    /// falhou na água.</summary>
    public int IdeaPm { get; init; } = 200;

    /// <summary>Quantos dias, nas horas livres dela, a pessoa aceita que a própria peça leve: ninguém começa o que acha que não termina em um ano.</summary>
    public int MaxBuildDays { get; init; } = 360;

    /// <summary>Chance (‰) de um acidente em cada subida de gente com uma peça perfeita; a peça malfeita arrisca mais.</summary>
    public int MishapPm { get; init; } = 5;

    /// <summary>De que altura (mm) se cai na prova e, no máximo, na travessia.</summary>
    public int TrialHeightMm { get; init; } = 5000;
    public int FlightHeightMm { get; init; } = 30_000;

    /// <summary>Altura (mm) de queda livre que mata metade das pessoas, e o coeficiente de arrasto (‰) da lâmina aberta, que freia.</summary>
    public int HalfLethalFallMm { get; init; } = 14_800;
    public int FallDragPm { get; init; } = 1280;

    /// <summary>As lâminas leves que o mundo sabe fazer e que só o ar aproveita, com id fora dos da invenção: por padrão o linho (250 g/m²) e o
    /// papel de trapo (100 g/m²). A espessura é a menor que o motor mede (1 mm); a densidade é a que dá o peso por área.</summary>
    public IReadOnlyList<MaterialSpec> Materials { get; init; } =
    [
        new(6, 250, 10, 350, PartShape.Box, 12_000, 1, 1, 0, 24_000, 60, Formable: true, ColorRgb: 0xE6DCC3, FinishPm: 200, GrainPm: 300),
        new(7, 100, 5, 500, PartShape.Box, 4000, 1, 1, 0, 1500, 12, Formable: true, ColorRgb: 0xF2EBD9, FinishPm: 300, GrainPm: 100),
    ];

    public bool IsSheet(int material)
    {
        foreach (var m in Materials) if (m.Id == material) return true;
        return false;
    }

    /// <summary>Erro do dado (com o nome do campo) ou nulo.</summary>
    public string? Validate(InventionRules rules)
    {
        (string Name, int Value, int Min, int Max)[] fields =
        [
            (nameof(DensityGM3), DensityGM3, 1, 100_000), (nameof(AmbientK), AmbientK, 1, 2000), (nameof(FireHeatK), FireHeatK, 0, 2000),
            (nameof(LossWm2K), LossWm2K, 0, 1000), (nameof(FuelKJPerKg), FuelKJPerKg, 1, 200_000), (nameof(FuelEfficiencyPm), FuelEfficiencyPm, 1, 1000),
            (nameof(GasTightPm), GasTightPm, 0, 1000), (nameof(MinFireMinutes), MinFireMinutes, 0, 1440), (nameof(WindMmS), WindMmS, 1, 50_000),
            (nameof(SafeWindMmS), SafeWindMmS, 0, 50_000), (nameof(LiftPm), LiftPm, 0, 5000), (nameof(LiftToDragPm), LiftToDragPm, 1, 100_000),
            (nameof(PanelThinness), PanelThinness, 1, 1000), (nameof(GustPm), GustPm, 1000, 5000), (nameof(TiltPm), TiltPm, 0, 1000), (nameof(LineGramsPerM), LineGramsPerM, 1, 10_000), (nameof(LineMinutes), LineMinutes, 0, 1440),
            (nameof(LinePm), LinePm, 0, 1000), (nameof(LaunchMinutes), LaunchMinutes, 0, 1440), (nameof(IdeaPm), IdeaPm, 0, 1000), (nameof(MaxBuildDays), MaxBuildDays, 1, 36_000),
            (nameof(MishapPm), MishapPm, 0, 1000), (nameof(TrialHeightMm), TrialHeightMm, 0, 1_000_000), (nameof(FlightHeightMm), FlightHeightMm, 0, 10_000_000),
            (nameof(HalfLethalFallMm), HalfLethalFallMm, 1, 1_000_000), (nameof(FallDragPm), FallDragPm, 1, 5000),
        ];
        foreach (var (name, value, min, max) in fields) if (value < min || value > max) return $"Air.{name}: de {min} a {max}";
        for (int i = 0; i < Materials.Count; i++)
        {
            if (Materials[i].Validate() is { } error) return $"Air.Materials[{i}]: {error}";
            foreach (var m in rules.Materials) if (m.Id == Materials[i].Id) return $"Air.Materials[{i}].Id: {m.Id} já é um material da invenção";
            for (int j = 0; j < i; j++) if (Materials[j].Id == Materials[i].Id) return $"Air.Materials[{i}].Id: {Materials[i].Id} repetido";
        }
        return null;
    }
}
