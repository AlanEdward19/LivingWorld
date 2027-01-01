namespace LivingWorld.Domain.Invention;

/// <summary>Uma substância da natureza do cenário (#177, ADR-0045): só o que ela faz ao corpo, por eixo, e quanto envenena, por dose
/// (‰). Nada diz para que serve: remédio e contraceptivo são nomes que o observador dá ao que o avaliador mediu.
/// <see cref="PotencyPm"/>: um valor por eixo de <see cref="ChemistryRules.Axes"/>; negativo = piora.</summary>
public sealed record SubstanceSpec(
    int Id, string Name, int GatherMinutes, int ToxicityPm, IReadOnlyList<int> PotencyPm, bool NeedsWaterNearby = false);

/// <summary>O que um preparado precisa mover no corpo para resolver um problema: peso (‰) de cada eixo. <see cref="Id"/> 0 = não
/// engravidar (<see cref="ChemistryRules.Fertility"/>); &gt; 0 = a doença do cenário com esse id. <see cref="MaxEfficacyPm"/>: o teto
/// do que a época alcança. No contraceptivo a taxa de falha é o resto; no remédio é o nível de cuidado que ele dá
/// (<c>DiseaseRules.CareLevel</c> só desta pessoa), sobre as reduções que o perfil da doença declara.</summary>
public sealed record ChemistryTarget(int Id, IReadOnlyList<int> WeightsPm, int MaxEfficacyPm);

/// <summary>Química da natureza do cenário e o jeito de inventar preparados (#177). Bloco opcional <c>Invention.Chemistry</c>: ausente
/// = mundo sem química, com snapshot e hash iguais aos de antes. Os números do padrão são escolhidos na ordem de grandeza e precisam
/// de conferência; os nomes são genéricos de propósito (efeito abstrato do motor, nenhuma planta real).</summary>
public sealed record ChemistryRules
{
    /// <summary>Alvo da contracepção (o id 0 nunca é doença).</summary>
    public const int Fertility = 0;

    public IReadOnlyList<string> Axes { get; init; } = ["fertilidade", "febre", "fluxo", "peito", "dor"];

    public IReadOnlyList<SubstanceSpec> Substances { get; init; } =
    [
        new(1, "folha amarga", 40, 40, [0, 180, 40, 0, 60]),
        new(2, "casca de ribeira", 60, 60, [0, 220, 0, 0, 240], NeedsWaterNearby: true),
        new(3, "raiz escura", 90, 180, [260, 0, 0, 0, 40]),
        new(4, "semente miúda", 60, 90, [170, 0, -60, 0, 0]),
        new(5, "flor branca", 30, 15, [0, 30, 60, 120, 40]),
        new(6, "goma clara", 60, 50, [0, 0, 0, 200, 0]),
        new(7, "argila fina", 40, 5, [0, 0, 200, 0, 0], NeedsWaterNearby: true),
        new(8, "fungo de tronco", 50, 320, [60, 120, 0, 160, 300]),
        new(9, "erva comum", 15, 5, [0, 10, 10, 10, 10]),
        new(10, "baga vermelha", 30, 260, [220, -80, -60, 0, 0]),
    ];

    /// <summary>Os problemas que a química pode mover. Doença sem alvo aqui não tem remédio possível na época. Os ids das doenças são
    /// os do cenário (padrão: <c>DiseasePresets.PreIndustrial</c>).</summary>
    public IReadOnlyList<ChemistryTarget> Targets { get; init; } =
    [
        new(Fertility, [1000, 0, 0, 0, 0], 800),
        new(1, [0, 100, 900, 0, 0], 500),
        new(2, [0, 300, 0, 700, 0], 350),
        new(3, [0, 900, 0, 0, 100], 350),
        new(4, [0, 200, 0, 800, 0], 200),
        new(5, [0, 600, 0, 0, 400], 250),
        new(6, [0, 700, 0, 300, 0], 300),
    ];

    /// <summary>Quantas substâncias entram numa mistura e quantas doses de cada; cada substância além da primeira tira esta parte do
    /// efeito (‰).</summary>
    public int MaxIngredients { get; init; } = 3;
    public int MaxDoses { get; init; } = 3;
    public int MixLossPm { get; init; } = 80;

    /// <summary>Efeito mínimo (‰) para quem provou dizer que funciona.</summary>
    public int MinEfficacyPm { get; init; } = 150;

    /// <summary>Toxicidade (‰) sem mal nenhum; acima dela o corpo perde saúde e corre risco de morte. Acima de
    /// <see cref="TolerablePm"/> quem provou não repete.</summary>
    public int SafeToxicityPm { get; init; } = 300;
    public int TolerablePm { get; init; } = 600;

    /// <summary>Mal de um tratamento (ou de um mês de uso) com <c>x</c> ‰ de toxicidade acima do seguro: saúde perdida = x × este valor
    /// (milésimos de ponto) e risco de morte = x² ÷ 1000 × <see cref="PoisonDeathPpm"/> (partes por milhão): dobrar o excesso
    /// quadruplica o risco.</summary>
    public int HealthLossMilliPerPm { get; init; } = 20;
    public int PoisonDeathPpm { get; init; } = 20;

    /// <summary>#937: na gestação, cada ‰ de toxicidade acima do seguro soma este risco (partes por milhão) de perdê-la e tira esta saúde
    /// (milésimos de ponto) de quem vai nascer. A perda vista pesa contra o preparado como tantos pontos de saúde.</summary>
    public int GestationLossPpmPerPm { get; init; } = 400;
    public int NewbornHealthMilliPerPm { get; init; } = 60;
    public int GestationLossWeighsHealth { get; init; } = 20;

    // --- preparar custa (#936) ---

    /// <summary>Minutos de mão para fazer um preparado com a substância já colhida, e quantos dias de horas livres quem prepara dá aos outros
    /// antes de recomeçar a conta.</summary>
    public int PrepareMinutes { get; init; } = 20;
    public int PreparerDays { get; init; } = 7;

    /// <summary>Quantas doses se colhem de uma vez (o que sobra fica guardado) e por quantos dias o guardado ainda serve.</summary>
    public int GatherDoses { get; init; } = 3;
    public int StockKeepDays { get; init; } = 60;

    // --- o problema que motiva ---

    /// <summary>Filhos vivos em casa a partir dos quais outro parto pesa.</summary>
    public int DesiredChildren { get; init; } = 4;

    /// <summary>Frustração (minutos) por filho além do desejado, a cada parto; a pobreza da casa e a saúde ruim da mãe somam esta
    /// parte (‰) cada uma.</summary>
    public int BirthFrustrationMinutes { get; init; } = 150;
    public int HardshipPm { get; init; } = 500;
    public int PoorHealthBelow { get; init; } = 60;

    /// <summary>Frustração (minutos) por ponto da lembrança de quem perdeu alguém para a doença (AD-138), e por ponto de saúde que
    /// uma doença de cama tira de quem a sofre e de quem cuida.</summary>
    public int GriefMinutesPerSalience { get; init; } = 6;

    /// <summary>Sem vida interior no mundo, a força da perda para quem morava com o morto.</summary>
    public int HomeLossSalience { get; init; } = 50;
    public int IllnessMinutesPerPenalty { get; init; } = 2;

    /// <summary>Parte da frustração (‰) que fica de um mês para o outro e o limiar a partir do qual se busca solução.</summary>
    public int FrustrationKeepPm { get; init; } = 950;
    public int FrustrationThresholdMinutes { get; init; } = 240;

    // --- acreditar (ninguém lê o efeito: só se vê quem sarou, quem morreu e quem engravidou) ---

    /// <summary>Quantos casos vistos confirmam ou derrubam a suspeita, e quanto a pessoa precisa acreditar (‰) para seguir com o preparado.</summary>
    public int ConfirmTrials { get; init; } = 3;
    public int BelievePm { get; init; } = 500;

    /// <summary>Meses de uso seguidos sem gravidez que valem um caso a favor.</summary>
    public int UseMonthsPerTrial { get; init; } = 4;

    /// <summary>Chance (‰) de quem sarou dar o crédito ao preparado: a maioria das doenças passa sozinha. Sarar mais cedo que o costume soma o dobro
    /// da parte do tempo que encurtou.</summary>
    public int RecoveryCreditPm { get; init; } = 500;

    /// <summary>Quanto cada ponto de saúde perdido com o preparado pesa contra ele (‰) na escolha.</summary>
    public int HarmWeightPm { get; init; } = 50;

    // --- quem inventa, ensina e usa ---

    /// <summary>Chance por mês (‰) de quem está no limiar, com abertura, tempo livre e habilidade médios, provar uma mistura.</summary>
    public int BaseAttemptChancePm { get; init; } = 1;
    public int VariantsPerAttempt { get; init; } = 6;

    /// <summary>Erro de julgamento (‰) de quem não tem habilidade nenhuma sobre o que cada substância faz.</summary>
    public int JudgmentNoisePm { get; init; } = 900;

    /// <summary>Efeito (‰ por dose) que quem não tem habilidade nenhuma pode ver onde não há (ou deixar de ver onde há): é por ele que a
    /// maioria das misturas provadas não serve.</summary>
    public int IllusionPm { get; init; } = 350;

    /// <summary>O que quem imagina uma mistura desconta do efeito esperado: por ‰ de veneno que supõe (‰) e por minuto de trabalho (‰).</summary>
    public int DoubtPerToxicityPm { get; init; } = 500;
    public int DoubtPerMinutePm { get; init; } = 50;

    /// <summary>Quanto a norma do lugar aceita não querer filhos (‰; 0 = proibido, 1000 = ninguém repara), e a de cada cultura que
    /// destoa. Pesa em inventar, ensinar e usar.</summary>
    public int AcceptancePm { get; init; } = 400;
    public IReadOnlyDictionary<int, int> AcceptanceByCulturePm { get; init; } = new Dictionary<int, int>();

    /// <summary>Chance por mês (‰) de quem quer, sabe (ou compra) e é aceita começar; cada pessoa próxima que já usa soma
    /// <see cref="TieGainPm"/>; e a de quem usa largar sem motivo.</summary>
    public int AdoptChancePm { get; init; } = 250;
    public int TieGainPm { get; init; } = 500;
    public int DropChancePm { get; init; } = 10;

    /// <summary>Idade a partir da qual alguém busca, prova, aprende, ensina, fornece ou usa o que evita gravidez: só adultos (nunca menos de
    /// <see cref="LegalAdultYears"/>).</summary>
    public int AdultAgeYears { get; init; } = LegalAdultYears;
    public const int LegalAdultYears = 18;

    /// <summary>Idade em que se deixa de usar (a fertilidade acabou).</summary>
    public int StopAgeYears { get; init; } = 50;

    public int AcceptanceOf(int culture) => AcceptanceByCulturePm.TryGetValue(culture, out int a) ? a : AcceptancePm;

    public SubstanceSpec? Substance(int id)
    {
        foreach (var s in Substances) if (s.Id == id) return s;
        return null;
    }

    public ChemistryTarget? Target(int id)
    {
        foreach (var t in Targets) if (t.Id == id) return t;
        return null;
    }

    /// <summary>Nulo = coerente; senão a mensagem com o campo errado.</summary>
    public string? Validate()
    {
        if (Axes is not { Count: > 0 }) return "Axes: ao menos um eixo";
        if (Substances is not { Count: > 0 }) return "Substances: ao menos uma substância";
        for (int i = 0; i < Substances.Count; i++)
        {
            var s = Substances[i];
            if (s.Id is <= 0 or > short.MaxValue) return $"Substances[{i}].Id: fora de 1..{short.MaxValue}";
            if (s.GatherMinutes < 0) return $"Substances[{i}].GatherMinutes: deve ser >= 0";
            if (s.ToxicityPm < 0) return $"Substances[{i}].ToxicityPm: deve ser >= 0";
            if (s.PotencyPm?.Count != Axes.Count) return $"Substances[{i}].PotencyPm: precisa de {Axes.Count} valores (um por eixo)";
        }
        if (Substances.Select(s => s.Id).Distinct().Count() != Substances.Count) return "Substances: ids repetidos";
        if (Targets is null) return "Targets: ausente";
        for (int i = 0; i < Targets.Count; i++)
        {
            var t = Targets[i];
            if (t.Id < 0) return $"Targets[{i}].Id: deve ser >= 0";
            if (t.WeightsPm?.Count != Axes.Count) return $"Targets[{i}].WeightsPm: precisa de {Axes.Count} valores (um por eixo)";
            if (t.MaxEfficacyPm is < 0 or > 1000) return $"Targets[{i}].MaxEfficacyPm: fora de 0..1000";
        }
        if (Targets.Select(t => t.Id).Distinct().Count() != Targets.Count) return "Targets: ids repetidos";
        if (MaxIngredients is < 1 or > 8) return "MaxIngredients: fora de 1..8";
        if (MaxDoses is < 1 or > 20) return "MaxDoses: fora de 1..20";
        if (HealthLossMilliPerPm < 0) return "HealthLossMilliPerPm: deve ser >= 0";
        if (PoisonDeathPpm < 0) return "PoisonDeathPpm: deve ser >= 0";
        if (GestationLossPpmPerPm < 0) return "GestationLossPpmPerPm: deve ser >= 0";
        if (NewbornHealthMilliPerPm < 0) return "NewbornHealthMilliPerPm: deve ser >= 0";
        if (GestationLossWeighsHealth < 0) return "GestationLossWeighsHealth: deve ser >= 0";
        if (PrepareMinutes < 0) return "PrepareMinutes: deve ser >= 0";
        if (PreparerDays < 1) return "PreparerDays: deve ser >= 1";
        if (GatherDoses < 1) return "GatherDoses: deve ser >= 1";
        if (StockKeepDays < 0) return "StockKeepDays: deve ser >= 0";
        if (HomeLossSalience < 0) return "HomeLossSalience: deve ser >= 0";
        if (DoubtPerToxicityPm < 0) return "DoubtPerToxicityPm: deve ser >= 0";
        if (DoubtPerMinutePm < 0) return "DoubtPerMinutePm: deve ser >= 0";
        if (DesiredChildren < 0) return "DesiredChildren: deve ser >= 0";
        if (BirthFrustrationMinutes < 0) return "BirthFrustrationMinutes: deve ser >= 0";
        if (GriefMinutesPerSalience < 0) return "GriefMinutesPerSalience: deve ser >= 0";
        if (IllnessMinutesPerPenalty < 0) return "IllnessMinutesPerPenalty: deve ser >= 0";
        if (HardshipPm < 0) return "HardshipPm: deve ser >= 0";
        if (TieGainPm < 0) return "TieGainPm: deve ser >= 0";
        if (TolerablePm < SafeToxicityPm) return "TolerablePm: menor que SafeToxicityPm";
        if (AdultAgeYears < LegalAdultYears) return $"AdultAgeYears: deve ser >= {LegalAdultYears}";
        if (ConfirmTrials <= 0) return "ConfirmTrials: deve ser > 0";
        if (UseMonthsPerTrial <= 0) return "UseMonthsPerTrial: deve ser > 0";
        if (HarmWeightPm < 0) return "HarmWeightPm: deve ser >= 0";
        if (VariantsPerAttempt <= 0) return "VariantsPerAttempt: deve ser > 0";
        if (FrustrationThresholdMinutes <= 0) return "FrustrationThresholdMinutes: deve ser > 0";
        foreach (var (name, value) in new[] { (nameof(MixLossPm), MixLossPm), (nameof(MinEfficacyPm), MinEfficacyPm), (nameof(AcceptancePm), AcceptancePm),
                     (nameof(FrustrationKeepPm), FrustrationKeepPm), (nameof(BaseAttemptChancePm), BaseAttemptChancePm), (nameof(AdoptChancePm), AdoptChancePm),
                     (nameof(DropChancePm), DropChancePm), (nameof(JudgmentNoisePm), JudgmentNoisePm), (nameof(IllusionPm), IllusionPm),
                     (nameof(BelievePm), BelievePm), (nameof(RecoveryCreditPm), RecoveryCreditPm) })
            if (value is < 0 or > 1000) return $"{name}: fora de 0..1000";
        foreach (var (culture, value) in AcceptanceByCulturePm)
            if (value is < 0 or > 1000) return $"AcceptanceByCulturePm[{culture}]: fora de 0..1000";
        return null;
    }
}

public sealed partial record InventionRules
{
    /// <summary>#177: a química da natureza. Nulo = mundo sem química: não entra no snapshot e o hash é o de antes.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ChemistryRules? Chemistry { get; init; }
}
