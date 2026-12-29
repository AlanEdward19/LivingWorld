namespace LivingWorld.Domain.Population;

/// <summary>#186: a noite que alguém pagou fora de casa: em que prédio e até que instante ela vai.</summary>
public sealed record PaidNight(long Building, long UntilMs);
