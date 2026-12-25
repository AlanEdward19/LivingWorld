namespace LivingWorld.Domain.Population;

/// <summary>#958: a necessidade crítica de que o jogador já foi avisado; <paramref name="Harms"/>: já soube também que ela tira saúde.</summary>
public sealed record NeedWarning(string Need, bool Harms);
