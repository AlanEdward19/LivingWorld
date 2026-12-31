namespace LivingWorld.Domain.Crime;

/// <summary>#1022: a visita a quem está preso (<see cref="CourtRules.JailVisits"/>): parente ou amigo decide ir pela vontade dele, anda até a cela, conversa e
/// leva comida da própria casa. Com o bloco, quem está preso deixa de conviver com a casa à distância. Nulo = o mundo de antes, com o mesmo hash.
/// Os números são escolha de modelo (<c>docs/domain/watch-rounds-and-prison-visits.md</c>).</summary>
public sealed record VisitRules
{
    /// <summary>A chance por dia de ir quem tem afeto cheio, mora ao lado e não vê o preso há <see cref="MissDays"/> dias.</summary>
    public double WillPerDay { get; init; } = 0.5;
    public int MissDays { get; init; } = 7;

    /// <summary>O dever de quem é parente ou mora junto (0..100): a vontade dele nunca parte de menos do que isso, por menos que goste.</summary>
    public double KinDuty { get; init; } = 30;

    /// <summary>O afeto do preso (0..100) a partir do qual quem não é parente conta como amigo.</summary>
    public double FriendAffection { get; init; } = 60;

    /// <summary>Quantos podem ir no mesmo dia, entre que horas a cela abre e até quantas horas a pé alguém iria.</summary>
    public int MaxPerDay { get; init; } = 2;
    public int FromHour { get; init; } = 8;
    public int UntilHour { get; init; } = 21;
    public int MaxWalkHours { get; init; } = 4;

    /// <summary>Porções que quem visita leva, só do que passa de <see cref="ReserveDays"/> dias de comida da casa dele.</summary>
    public int FoodUnits { get; init; } = 2;
    public int ReserveDays { get; init; } = 2;

    /// <summary>A solidão (0..1) que um dia sem ninguém soma ao preso, e a que uma visita tira dos dois.</summary>
    public double LonelinessPerDay { get; init; } = 0.08;
    public double Relief { get; init; } = 0.25;

    /// <summary>O primeiro campo fora da faixa, com o nome dele, ou nulo.</summary>
    public string? Invalid()
    {
        foreach (var (name, value) in new[] { (nameof(WillPerDay), WillPerDay), (nameof(LonelinessPerDay), LonelinessPerDay), (nameof(Relief), Relief) })
            if (value is not (>= 0 and <= 1)) return $"{name}: fora de [0,1]";
        foreach (var (name, value) in new[] { (nameof(KinDuty), KinDuty), (nameof(FriendAffection), FriendAffection) })
            if (value is not (>= 0 and <= 100)) return $"{name}: fora de [0,100]";
        foreach (var (name, value) in new[] { (nameof(MissDays), MissDays), (nameof(MaxWalkHours), MaxWalkHours) })
            if (value < 1) return $"{name}: deve ser >= 1";
        foreach (var (name, value) in new[] { (nameof(MaxPerDay), MaxPerDay), (nameof(FoodUnits), FoodUnits), (nameof(ReserveDays), ReserveDays), (nameof(FromHour), FromHour) })
            if (value < 0) return $"{name}: não pode ser negativo";
        return UntilHour > FromHour ? null : $"{nameof(UntilHour)}: deve ser depois de {nameof(FromHour)}";
    }
}
