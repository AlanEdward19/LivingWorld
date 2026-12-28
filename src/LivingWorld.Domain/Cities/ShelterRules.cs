namespace LivingWorld.Domain.Cities;

/// <summary>#831: a família que perdeu a casa, por qualquer causa. Ninguém é acolhido por regra: quem recebe, quem empresta o prédio e quem levanta o abrigo por ela
/// precisa querer (parentesco, afeto e altruísmo somam <see cref="HostWill"/>); sem ninguém, sobra o abrigo que ela mesma levanta, ou a rua.
/// Tudo aqui é escolhido; a fonte do calor está em <c>docs/domain/shelter.md</c>.</summary>
public sealed record ShelterRules
{
    public static readonly ShelterRules Default = new();

    /// <summary>Desligado: quem perde a casa fica na rua até achar outra, como antes.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Vontade mínima: com os pesos abaixo, o parente de altruísmo médio acolhe, e quem não é parente só por afeto.</summary>
    public int HostWill { get; init; } = 60;

    public int KinWill { get; init; } = 40;
    public double AltruismWeight { get; init; } = 0.4;

    /// <summary>Horas de uma pessoa para levantar o abrigo (um telhado de uma água, de galhos, fica pronto em meio dia).</summary>
    public int BuildHours { get; init; } = 6;

    /// <summary>Quantos graus a noite no abrigo é mais quente que fora, além de cortar o vento e a chuva. Menos que os ~7 °C medidos em abrigo de neve: o de galhos deixa passar ar.</summary>
    public double WarmthC { get; init; } = 5;

    public string? FirstError() =>
        BuildHours is < 0 or > 240 ? "Streets.Shelter.BuildHours: fora de [0,240]"
        : HostWill is < 0 or > 1000 || KinWill is < 0 or > 1000 ? "Streets.Shelter.HostWill e KinWill: fora de [0,1000]"
        : !(AltruismWeight is >= 0 and <= 100) ? "Streets.Shelter.AltruismWeight: fora de [0,100]"
        : !(WarmthC is >= 0 and <= 40) ? "Streets.Shelter.WarmthC: fora de [0,40]" : null;
}
