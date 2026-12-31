namespace LivingWorld.Domain.Crime;

/// <summary>O que o costume do lugar faz com quem interrompeu uma gestação ou não deixou viver um recém-nascido.</summary>
public enum RefusedBirthNorm
{
    /// <summary>Ninguém de fora se mete.</summary>
    Tolerated = 0,

    /// <summary>Não vai à corte, mas quem sabe comenta, e mancha a fama.</summary>
    Shameful = 1,

    /// <summary>É crime: quem sabe pode denunciar, e a corte julga.</summary>
    Crime = 2,
}

/// <summary>#1436 (decisão do dono, 31/12): o filho que não se pode ou não se quer ter. A gestante adulta pode interromper a gestação, e, muito mais
/// raro, um recém-nascido que ninguém acolhe pode não ser deixado viver. Só estado e consequência: nada aqui diz como. Sem causa (fome, miséria,
/// filhos demais, violência, abandono, tristeza do parto) não acontece. Nulo = mundo de antes, com o mesmo hash.
/// Fontes e o que é escolha de modelo: <c>docs/domain/refused-births.md</c>.</summary>
public sealed record RefusedBirthRules
{
    public const int AdultYears = 18;

    public bool Enabled { get; init; } = true;

    /// <summary>Idade mínima de quem decide: nunca menos de 18 anos, seja qual for o cenário.</summary>
    public int MinAgeYears { get; init; } = AdultYears;

    /// <summary>Quanto cada causa pesa. Somam-se, e a soma é a pressão (teto 2).</summary>
    public double Hunger { get; init; } = 0.6;
    public double Poverty { get; init; } = 0.4;
    public double ManyChildren { get; init; } = 0.25;
    public double Violence { get; init; } = 0.8;
    public double Alone { get; init; } = 0.4;
    public double Rejected { get; init; } = 0.4;
    public double BirthSadness { get; init; } = 0.4;

    /// <summary>Até quantos filhos pequenos a casa cria sem que pese; cada um a mais soma <see cref="ManyChildren"/>.</summary>
    public int ChildrenKept { get; init; } = 3;

    /// <summary>O costume do lugar sobre cada um, e quanto a vergonha e a lei cortam a chance.</summary>
    public RefusedBirthNorm EndingNorm { get; init; } = RefusedBirthNorm.Shameful;
    public RefusedBirthNorm InfanticideNorm { get; init; } = RefusedBirthNorm.Crime;
    public double ShamefulFactor { get; init; } = 0.6;
    public double CrimeFactor { get; init; } = 0.35;

    /// <summary>Interromper: dias da concepção até ela saber e decidir, chance com pressão 1, e o que o corpo dela arrisca: não dar certo, ficar
    /// ferida (pontos de saúde) e morrer.</summary>
    public int KnowsAfterDays { get; init; } = 60;
    public double EndingChance { get; init; } = 0.5;
    public double FailChance { get; init; } = 0.4;
    public double HarmChance { get; init; } = 0.25;
    public int Harm { get; init; } = 15;
    public double DeathRisk { get; init; } = 0.0052;

    /// <summary>Infanticídio: dias depois do parto e chance com pressão 1. Havendo quem acolha a criança, ela é entregue.</summary>
    public int InfanticideAfterDays { get; init; } = 1;
    public double InfanticideChance { get; init; } = 0.03;

    /// <summary>O segredo: chance de cada adulto da casa perceber, e de cada conhecido de fora perceber que a criança sumiu.</summary>
    public double HouseNoticeChance { get; init; } = 0.4;
    public double NeighbourNoticeChance { get; init; } = 0.03;

    /// <summary>O que fica: marca na lembrança, tristeza e vergonha dela, e a mágoa do marido que descobre.</summary>
    public int Salience { get; init; } = 85;
    public double Grief { get; init; } = 0.6;
    public double Shame { get; init; } = 0.6;
    public double SpouseGrievance { get; init; } = 45;

    /// <summary>A pena onde é crime: a multa de quem interrompeu; no infanticídio, a parte das
    /// condenações que vai à forca e a que é banida; o resto segue a escala de pena da época (a cadeia, onde o castigo não fere o corpo).</summary>
    public long EndingFine { get; init; } = 40;
    public double ExecutionShare { get; init; } = 0.3;
    public double BanishShare { get; init; } = 0.7;

    public double FactorOf(RefusedBirthNorm norm) => norm switch
    {
        RefusedBirthNorm.Shameful => ShamefulFactor,
        RefusedBirthNorm.Crime => CrimeFactor,
        _ => 1.0,
    };

    public string? Invalid()
    {
        if (MinAgeYears < AdultYears) return "MinAgeYears: deve ser >= 18";
        foreach (var (value, field) in new[]
                 {
                     (Hunger, nameof(Hunger)), (Poverty, nameof(Poverty)), (ManyChildren, nameof(ManyChildren)), (Violence, nameof(Violence)),
                     (Alone, nameof(Alone)), (Rejected, nameof(Rejected)), (BirthSadness, nameof(BirthSadness)),
                 })
            if (!(value is >= 0 and <= 2)) return $"{field}: deve estar entre 0 e 2";
        if (ChildrenKept < 0) return "ChildrenKept: deve ser >= 0";
        if (!Enum.IsDefined(EndingNorm)) return "EndingNorm: costume desconhecido";
        if (!Enum.IsDefined(InfanticideNorm)) return "InfanticideNorm: costume desconhecido";
        if (KnowsAfterDays < 1) return "KnowsAfterDays: deve ser >= 1";
        if (InfanticideAfterDays < 1) return "InfanticideAfterDays: deve ser >= 1";
        if (Harm is < 0 or > 100) return "Harm: deve estar entre 0 e 100";
        if (Salience is < 0 or > 100) return "Salience: deve estar entre 0 e 100";
        if (!(SpouseGrievance is >= 0 and <= 100)) return "SpouseGrievance: deve estar entre 0 e 100";
        if (EndingFine < 0) return "EndingFine: deve ser >= 0";
        foreach (var (value, field) in new[]
                 {
                     (ShamefulFactor, nameof(ShamefulFactor)), (CrimeFactor, nameof(CrimeFactor)), (EndingChance, nameof(EndingChance)),
                     (FailChance, nameof(FailChance)), (HarmChance, nameof(HarmChance)), (DeathRisk, nameof(DeathRisk)),
                     (InfanticideChance, nameof(InfanticideChance)), (HouseNoticeChance, nameof(HouseNoticeChance)),
                     (NeighbourNoticeChance, nameof(NeighbourNoticeChance)), (Grief, nameof(Grief)), (Shame, nameof(Shame)), (ExecutionShare, nameof(ExecutionShare)), (BanishShare, nameof(BanishShare)),
                 })
            if (ConductChecks.Chance(value, field) is { } wrong) return wrong;
        if (ExecutionShare + BanishShare > 1 + 1e-9) return "BanishShare: somada a ExecutionShare não pode passar de 1";
        return null;
    }
}
