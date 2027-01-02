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

    /// <summary>#1426: forçar o gelo: cada segundo de esforço de um adulto comum tira mais estes segundos da prisão; a força de quem está preso multiplica. Cansa estas vezes o que cansa correr.</summary>
    public double StrugglePerSecond { get; init; } = 1;
    public double StruggleEffort { get; init; } = 40;

    /// <summary>#1426: o que se diz de quem levou um disparo de cada tipo, e a cor dele na tela. O tipo sem dado fica com «Foi atingido».</summary>
    public IReadOnlyDictionary<string, ElementLook> Looks { get; init; } = new Dictionary<string, ElementLook>
    {
        ["frio"] = new("Levou gelo", "9fe3ff"),
        ["gelo"] = new("Levou gelo", "9fe3ff"),
        ["fogo"] = new("Levou fogo", "ff8a3c"),
        ["calor"] = new("Levou calor", "ff6a3c"),
        ["choque"] = new("Levou um choque", "8fb4ff"),
        ["faisca"] = new("Levou um choque", "8fb4ff"),
        ["luz"] = new("Levou luz", "fff1b0"),
        ["sombra"] = new("Levou sombra", "9a7bd0"),
        ["agua"] = new("Levou água", "5fb0e8"),
        ["vento"] = new("Levou vento", "d5e6ea"),
        ["acido"] = new("Levou ácido", "b6e04a"),
        ["som"] = new("Levou um estrondo", "d7b6ff"),
    };

    /// <summary>Quanto (milésimos do calor) cada ponto de dano de frio tira de um fogo, e quanto da lavoura atingida morre.</summary>
    public int QuenchPmPerDamage { get; init; } = 30;
    public int BlightPmPerDamage { get; init; } = 40;

    /// <summary>Quantas horas a marca queimada fica no chão.</summary>
    public double ScorchHours { get; init; } = 72;

    /// <summary>Num adulto já ferido até esta saúde, a chance de o feixe arrancar um membro a cada <see cref="CutPerHarm"/> pontos que ele fere (segurado, conta aos poucos).</summary>
    public double CutBelowHealth { get; init; } = 78;
    public int CutPerHarm { get; init; } = 25;
    public double CutChance { get; init; } = 0.45;
}

/// <summary>#1426: a cara de um tipo de dano para quem o leva.</summary>
/// <param name="Said">O que o anel diz, em duas ou três palavras.</param>
/// <param name="Color">A cor em seis dígitos.</param>
public sealed record ElementLook(string Said, string Color);
