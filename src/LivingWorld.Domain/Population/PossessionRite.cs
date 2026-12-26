namespace LivingWorld.Domain.Population;

/// <summary>Tratar quem se crê possuído (#208): o ofício de quem sabe, quem o procura e o que o ritual custa, faz e arrisca. Dado do
/// cenário (<c>Players.Possession.Rite</c>); nulo = ninguém trata. Só existe onde há cultura (<c>CultureValues</c>): quem procura e
/// quem trata agem pela própria crença, que sai dos valores deles (alvo <c>belief.possession</c>). Os números são escolhas do modelo,
/// sem fonte.</summary>
public sealed record PossessionRite
{
    /// <summary>O ofício de quem trata (um de <c>ProfessionIds</c>) e a habilidade que ele pratica: aprendido em casa, com um mestre e
    /// praticando, como os outros ofícios.</summary>
    public int Profession { get; init; }
    public int Skill { get; init; }

    /// <summary>Habilidade a partir da qual a cidade tem alguém por entendido (0 ao teto das habilidades).</summary>
    public double MinSkill { get; init; } = 15;

    /// <summary>Crença (0 a 1) a partir da qual alguém procura o ritual, e a partir da qual alguém o faz.</summary>
    public double SeekBelief { get; init; } = 0.4;

    /// <summary>Quanto dura (horas): quem trata e quem o chamou ficam nisso.</summary>
    public int Hours { get; init; } = 4;

    /// <summary>Horas entre um ritual (ou uma procura sem resultado) e o próximo sobre a mesma pessoa.</summary>
    public int EveryHours { get; init; } = 24;

    /// <summary>Paga de quem chama a quem trata, em moedas; dentro da mesma casa ninguém paga.</summary>
    public long Fee { get; init; } = 10;

    /// <summary>O que o ritual gasta (um de <c>ResourceIds</c>), da despensa de quem chama ou, se faltar, da de quem trata; nulo = nada.</summary>
    public int? Material { get; init; }
    public long MaterialUnits { get; init; } = 1;

    /// <summary>Chance de dar certo: esta base mais <see cref="SuccessPerSkill"/> na habilidade plena, em linha.</summary>
    public double SuccessBase { get; init; } = 0.25;
    public double SuccessPerSkill { get; init; } = 0.6;

    /// <summary>Dando certo, na medida da habilidade: a resistência que a pessoa ganha (0 a 100) e a parte da força do controle que
    /// quem possui perde (0 a 1) por <see cref="ControlCutHours"/>.</summary>
    public double Resistance { get; init; } = 30;
    public double ControlCut { get; init; } = 0.4;
    public int ControlCutHours { get; init; } = 48;

    /// <summary>Dando errado: a saúde e a resistência que o jejum, o fumo e o susto tiram da pessoa. Não mata: para no limite do perigo.</summary>
    public int FailHealth { get; init; } = 12;
    public double FailResistance { get; init; } = 10;

    /// <summary>O erro cita o campo; nulo = válido. <paramref name="profession"/> e <paramref name="resource"/> dizem se o cenário tem o id.</summary>
    public string? Validate(Func<int, bool> profession, Func<int, bool> resource, double skillCap)
    {
        if (!profession(Profession)) return $"Profession: {Profession} não está em ProfessionIds";
        if (Skill < 0) return "Skill: deve ser >= 0";
        if (Material is { } material && !resource(material)) return $"Material: {material} não está em ResourceIds";
        if (!(MinSkill >= 0 && MinSkill <= skillCap)) return $"MinSkill: fora de [0,{skillCap}]";
        if (Hours < 1) return "Hours: deve ser >= 1";
        if (EveryHours < Hours) return "EveryHours: deve ser >= Hours";
        if (Fee < 0) return "Fee: deve ser >= 0";
        if (MaterialUnits < 1) return "MaterialUnits: deve ser >= 1";
        if (ControlCutHours < 0) return "ControlCutHours: deve ser >= 0";
        if (FailHealth is < 0 or > 100) return "FailHealth: fora de [0,100]";
        foreach (var (name, value) in new[] { (nameof(SeekBelief), SeekBelief), (nameof(SuccessBase), SuccessBase), (nameof(SuccessPerSkill), SuccessPerSkill), (nameof(ControlCut), ControlCut) })
            if (!(value is >= 0 and <= 1)) return $"{name}: fora de [0,1]";
        foreach (var (name, value) in new[] { (nameof(Resistance), Resistance), (nameof(FailResistance), FailResistance) })
            if (!(value is >= 0 and <= 100)) return $"{name}: fora de [0,100]";
        return null;
    }
}
