namespace LivingWorld.Domain.Multiverse;

/// <summary>#1453: dar de cara consigo mesmo (bloco <c>Multiverse.Meeting</c>). Nulo = ninguém repara; é o que diz todo mundo salvo antes dele. Os números são escolha do modelo.</summary>
public sealed record MeetingRules
{
    public static MeetingRules Default { get; } = new();

    /// <summary>Até quantos metros se reconhece um rosto igual ao seu.</summary>
    public double FaceM { get; init; } = 12;

    /// <summary>Com quantos anos de diferença já não se veem como a mesma pessoa; até lá, cada ano encurta a distância.</summary>
    public double LikeYears { get; init; } = 40;

    /// <summary>O tamanho do susto, de 0 (nenhum) a 2.</summary>
    public double Shock { get; init; } = 1;

    /// <summary>O quanto o encontro gasta da história, em dias de presença dobrada: ver-se vale isto uma vez, e falar, tocar e ferir valem cada vez mais.</summary>
    public double Paradox { get; init; } = 1;

    public string? Validate()
    {
        if (!(FaceM is >= 0 and <= 200)) return "Multiverse.Meeting.FaceM: de 0 a 200";
        if (!(LikeYears is > 0 and <= 200)) return "Multiverse.Meeting.LikeYears: acima de 0 até 200";
        if (!(Shock is >= 0 and <= 2)) return "Multiverse.Meeting.Shock: de 0 a 2";
        if (!(Paradox is >= 0 and <= 100)) return "Multiverse.Meeting.Paradox: de 0 a 100";
        return null;
    }
}
