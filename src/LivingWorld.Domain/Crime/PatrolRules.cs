namespace LivingWorld.Domain.Crime;

/// <summary>#1020: a guarda com turno e ronda no mapa, e a corte com hora (<see cref="CourtRules.Patrol"/>). No turno o guarda anda pelas casas e bancas da
/// cidade, e só vê, aparta e atrapalha o furto quem está à vista dele; no dia da corte, quem julga, o acusado e quem denunciou vão ao lugar dela. Nulo = a
/// ronda como chance por densidade e o julgamento de madrugada, com o mesmo hash. Os números são escolha de modelo.</summary>
public sealed record PatrolRules
{
    /// <summary>O turno: a hora em que o primeiro guarda começa e quantas horas dura. O segundo faz o turno antes do dele, o terceiro o mesmo do primeiro...</summary>
    public int ShiftFrom { get; init; } = 14;
    public int ShiftHours { get; init; } = 8;

    /// <summary>De quantas células para mais é cada ida da ronda, e quantos minutos o guarda para em cada lugar.</summary>
    public int StrideCells { get; init; } = 24;
    public int PauseMinutes { get; init; } = 10;

    /// <summary>Até quantas células o guarda vê o que acontece (24 = 36 m), e a parte do sucesso do furto que ele tira ali.</summary>
    public int SightCells { get; init; } = 24;
    public double NearEffect { get; init; } = 0.7;

    /// <summary>A hora da corte, no dia dela. Sem quem julga ali, os casos ficam para a corte seguinte, uma vez.</summary>
    public int CourtHour { get; init; } = 10;

    /// <summary>O primeiro campo fora da faixa, com o nome dele, ou nulo.</summary>
    public string? Invalid()
    {
        if (ShiftFrom < 0) return $"{nameof(ShiftFrom)}: não pode ser negativo";
        if (ShiftHours < 1) return $"{nameof(ShiftHours)}: deve ser >= 1";
        if (StrideCells < 1) return $"{nameof(StrideCells)}: deve ser >= 1";
        if (PauseMinutes < 1) return $"{nameof(PauseMinutes)}: deve ser >= 1";
        if (SightCells < 0) return $"{nameof(SightCells)}: não pode ser negativo";
        if (NearEffect is not (>= 0 and <= 1)) return $"{nameof(NearEffect)}: fora de [0,1]";
        return CourtHour >= 4 ? null : $"{nameof(CourtHour)}: deve ser >= 4";
    }
}
