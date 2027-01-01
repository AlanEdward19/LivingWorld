namespace LivingWorld.Domain.Population;

/// <summary>#1369: o que cada tipo de dano faz com o mundo além de ferir. Os tipos são os ids livres dos disparos; quem cria um poder escolhe o tipo e o mundo responde. O que pega fogo
/// está em <c>Fire.Igniting</c>.</summary>
public sealed record ElementRules
{
    /// <summary>Os que gelam: apagam fogo, matam a lavoura, deixam gelo no chão e prendem quem pegam.</summary>
    public IReadOnlyList<string> Cold { get; init; } = ["frio", "gelo"];

    /// <summary>Os que queimam o chão onde o feixe para e derretem o gelo.</summary>
    public IReadOnlyList<string> Hot { get; init; } = ["calor", "fogo"];

    /// <summary>Os que, num feixe, podem arrancar um braço ou uma perna.</summary>
    public IReadOnlyList<string> Cuts { get; init; } = ["calor"];

    /// <summary>Por quanto tempo (s) cada ponto de dano prende quem foi pego pelo frio, e por quanto o gelo fica no chão num dia de 20 °C.</summary>
    public double HoldSecondsPerDamage { get; init; } = 0.35;
    public double IceSecondsPerDamage { get; init; } = 25;

    /// <summary>Quanto (milésimos do calor) cada ponto de dano de frio tira de um fogo, e quanto da lavoura atingida morre.</summary>
    public int QuenchPmPerDamage { get; init; } = 30;
    public int BlightPmPerDamage { get; init; } = 40;

    /// <summary>Quantas horas a marca queimada fica no chão.</summary>
    public double ScorchHours { get; init; } = 72;

    /// <summary>O dano que um só feixe precisa causar num adulto para arrancar um membro, e a chance de isso acontecer.</summary>
    public int CutFromHarm { get; init; } = 30;
    public double CutChance { get; init; } = 0.45;
}
