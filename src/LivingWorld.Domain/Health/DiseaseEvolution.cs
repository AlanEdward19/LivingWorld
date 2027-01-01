using System.Text.Json.Serialization;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Health;

/// <summary>De onde uma linhagem de doença veio.</summary>
public enum DiseaseOrigin { Mutation, Animal, Authored }

/// <summary>Sinal que o corpo mostra; sai dos parâmetros do perfil (<see cref="DiseaseForge.SignsOf"/>), nunca escrito à mão.</summary>
public enum DiseaseSign { Fever, Cough, Flux, Rash, Wasting }

/// <summary>Faixa de um parâmetro de doença nova; o sorteio é uniforme no logaritmo (ordens de grandeza têm a mesma chance).</summary>
public sealed record DiseaseRange(double Min, double Max);

/// <summary>De que é feita uma doença que salta do bicho para a gente: faixas de cada parâmetro (dado de cenário).</summary>
public sealed record SpilloverRanges
{
    public DiseaseRange HouseholdContagion { get; init; } = new(0.005, 0.12);
    public DiseaseRange Lethality { get; init; } = new(0.002, 0.25);
    public DiseaseRange IncubationDays { get; init; } = new(1, 12);
    public DiseaseRange DurationDays { get; init; } = new(4, 30);
    public DiseaseRange ImmunityDays { get; init; } = new(60, 7200);
    public DiseaseRange HealthPenalty { get; init; } = new(20, 65);

    /// <summary>Contágio na turma e no encontro da vila, como fração do contágio na casa.</summary>
    public double CrewShare { get; init; } = 0.2;
    public double CommunityShare { get; init; } = 0.15;
}

/// <summary>Doença como coisa viva (#166): a lista de doenças do mundo cresce e muda. Tudo é dado de cenário; o motor não conhece
/// doença nenhuma. Ausente (<see cref="DiseaseRules.Evolution"/> nulo) = a lista é a do cenário para sempre, como antes.</summary>
public sealed record DiseaseEvolutionRules
{
    /// <summary>Chance de um caso novo já ser de uma linhagem que mudou (contágio ou ambiente).</summary>
    public double MutationPerCase { get; init; } = 0.001;

    /// <summary>Tamanho da mudança: desvio-padrão do logaritmo de cada parâmetro (0,25 ≈ ±28%).</summary>
    public double MutationSpread { get; init; } = 0.25;

    /// <summary>Quanto de cada mudança volta para a doença-mãe da família (0 = nada, 1 = tudo): o modo de vida dela limita até onde a filha
    /// vai. Sem isto o contágio sobe sem teto a cada mudança, porque a que passa mais sempre ganha.</summary>
    public double FamilyPull { get; init; } = 0.5;

    /// <summary>Parte da mudança de contágio, letalidade e prostração que anda junta (a virulência): o que se multiplica mais no
    /// corpo passa mais e mata mais. É o que torna a letalidade um preço, e não um acaso.</summary>
    public double VirulenceTradeoff { get; init; } = 0.6;

    /// <summary>Chance de a mudança trocar a via de contágio.</summary>
    public double RouteShiftChance { get; init; } = 0.05;

    /// <summary>Quanto a linhagem se afasta da mãe para a imunidade (0 = igual, 1 = ninguém a reconhece): sorteio uniforme até aqui
    /// por mudança. A imunidade a uma parente protege em 1 − distância.</summary>
    public double AntigenicStep { get; init; } = 0.3;

    /// <summary>Saltos de bicho para gente por animal perto de gente por ano.</summary>
    public double SpilloverPerAnimalYear { get; init; } = 0.002;

    /// <summary>Perto = alguém a até tantas células do animal.</summary>
    public int SpilloverRadiusCells { get; init; } = 6;

    public SpilloverRanges Spillover { get; init; } = new();

    /// <summary>O que a linhagem deixa no meio (água, comida, ar das casas) por dia de doente contagioso e por habitante; o caso do
    /// ambiente é da linhagem na proporção do que ela deixou contra o da doença-mãe (1).</summary>
    public double ReservoirPerInfectiousDay { get; init; } = 1.0;
    public double ReservoirHalfLifeDays { get; init; } = 180;
    public double ReservoirMax { get; init; } = 3;

    /// <summary>Meia-vida da linhagem que circula fora da vila (a que chega de fora) ou no bicho de onde veio.</summary>
    public double AbroadHalfLifeDays { get; init; } = 1440;

    /// <summary>Sem doente e com menos que isto no meio, a linhagem se extinguiu.</summary>
    public double ExtinctBelow { get; init; } = 0.02;

    /// <summary>Casos para o povo reconhecer que há uma doença nova (ganha nome e entra na história).</summary>
    public int RecognizedAtCases { get; init; } = 3;

    /// <summary>Circulando há tantos dias, a doença nova é da terra (endêmica).</summary>
    public int EndemicAfterDays { get; init; } = 1080;

    /// <summary>Sem caso por tantos dias e depois um caso novo: uma onda.</summary>
    public int WaveGapDays { get; init; } = 60;

    /// <summary>Teto de linhagens vivas ao mesmo tempo (custo limitado).</summary>
    public int MaxLivingStrains { get; init; } = 16;

    /// <summary>Medo: os encontros caem com a parte dos doentes que a cidade viu morrer × este fator, até <see cref="MaxFear"/>.</summary>
    public double FearPerFatality { get; init; } = 3;
    public double MaxFear { get; init; } = 0.7;

    /// <summary>Com medo de pelo menos isto, a casa com doente de cama pode se fechar (ninguém sai para trabalhar nem conversar).</summary>
    public double QuarantineFear { get; init; } = 0.3;

    /// <summary>Quanto quem perdeu alguém seu para a doença se aproxima de <see cref="MaxFear"/> (com a lembrança plena).</summary>
    public double WitnessFear { get; init; } = 0.5;

    /// <summary>Prazo da casa fechada, em dias, mesmo com o doente ainda de cama: a quarentena de época, quarenta dias.</summary>
    public int QuarantineMaxDays { get; init; } = 40;

    /// <summary>A fome da casa (desnutrição de quem está pior, 0–1) × este fator se opõe ao medo: igualou, a porta se abre.</summary>
    public double QuarantineHungerWeight { get; init; } = 2;

    /// <summary>Fuga: com o medo no ponto da quarentena, quem pode partir vai embora mesmo tendo lugar, com a chance de partir
    /// multiplicada por 1 + este fator × medo.</summary>
    public double FlightPerFear { get; init; } = 4;

    /// <summary>#764: com medo de pelo menos isto na cidade, a família parte para outra, e o medo de cada cidade pesa na nota dela (÷ 1 +
    /// <see cref="FlightPerFear"/> × medo). Nulo = a mudança não olha a doença (o de antes, e o do mundo gravado sem o campo).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? HouseholdFlightFear { get; init; }

    /// <summary>As palavras com que se nomeia uma doença pelos sinais dela (sem LLM e sem #61): dado, trocável por cultura.</summary>
    public IReadOnlyDictionary<DiseaseSign, string> SignWords { get; init; } = new Dictionary<DiseaseSign, string>
    {
        [DiseaseSign.Fever] = "febre",
        [DiseaseSign.Cough] = "tosse",
        [DiseaseSign.Flux] = "fluxo",
        [DiseaseSign.Rash] = "pústula",
        [DiseaseSign.Wasting] = "consumição",
    };

    /// <summary>O que se junta à palavra do sinal quando a doença mata muito (serve a masculino e feminino).</summary>
    public string FierceWord { get; init; } = "mortal";

    /// <summary>Como o povo chama cada bicho da fauna; espécie fora daqui entra no nome como o cenário a escreve.</summary>
    public IReadOnlyDictionary<string, string> SpeciesWords { get; init; } = new Dictionary<string, string>
    {
        ["rabbit"] = "coelho",
        ["wolf"] = "lobo",
        ["deer"] = "cervo",
        ["fox"] = "raposa",
        ["sheep"] = "ovelha",
        ["cow"] = "vaca",
        ["pig"] = "porco",
        ["chicken"] = "galinha",
        ["horse"] = "cavalo",
        ["rat"] = "rato",
    };

    public static DiseaseEvolutionRules Default { get; } = new();

    /// <summary>Nulo = válida; senão o campo e o motivo.</summary>
    public string? Validate()
    {
        foreach (var (name, value) in new[]
        {
            (nameof(MutationPerCase), MutationPerCase), (nameof(FamilyPull), FamilyPull), (nameof(VirulenceTradeoff), VirulenceTradeoff), (nameof(RouteShiftChance), RouteShiftChance),
            (nameof(AntigenicStep), AntigenicStep), (nameof(ExtinctBelow), ExtinctBelow), (nameof(MaxFear), MaxFear), (nameof(QuarantineFear), QuarantineFear),
            (nameof(WitnessFear), WitnessFear),
            (nameof(SpilloverRanges.CrewShare), Spillover.CrewShare), (nameof(SpilloverRanges.CommunityShare), Spillover.CommunityShare),
        })
            if (!(value is >= 0 and <= 1)) return $"{name}: fora de [0,1]";
        if (HouseholdFlightFear is { } flight && !(flight is > 0 and <= 1)) return $"{nameof(HouseholdFlightFear)}: fora de ]0,1]";
        foreach (var (name, value) in new[]
        {
            (nameof(MutationSpread), MutationSpread), (nameof(SpilloverPerAnimalYear), SpilloverPerAnimalYear),
            (nameof(ReservoirPerInfectiousDay), ReservoirPerInfectiousDay), (nameof(ReservoirMax), ReservoirMax), (nameof(FearPerFatality), FearPerFatality),
            (nameof(FlightPerFear), FlightPerFear), (nameof(QuarantineHungerWeight), QuarantineHungerWeight),
        })
            if (!(value >= 0) || double.IsInfinity(value)) return $"{name}: precisa ser um número >= 0";
        if (MutationSpread > 2) return $"{nameof(MutationSpread)}: no máximo 2";
        if (!(ReservoirHalfLifeDays > 0)) return $"{nameof(ReservoirHalfLifeDays)}: deve ser > 0";
        if (!(AbroadHalfLifeDays > 0)) return $"{nameof(AbroadHalfLifeDays)}: deve ser > 0";
        if (!(ExtinctBelow > 0)) return $"{nameof(ExtinctBelow)}: deve ser > 0";
        if (SpilloverRadiusCells < 0) return $"{nameof(SpilloverRadiusCells)}: não pode ser negativo";
        if (RecognizedAtCases < 1) return $"{nameof(RecognizedAtCases)}: deve ser >= 1";
        if (QuarantineMaxDays < 1) return $"{nameof(QuarantineMaxDays)}: deve ser >= 1";
        if (EndemicAfterDays < 1) return $"{nameof(EndemicAfterDays)}: deve ser >= 1";
        if (WaveGapDays < 1) return $"{nameof(WaveGapDays)}: deve ser >= 1";
        if (MaxLivingStrains is < 1 or > 64) return $"{nameof(MaxLivingStrains)}: fora de [1,64]";
        foreach (var (name, range, max) in new[]
        {
            (nameof(SpilloverRanges.HouseholdContagion), Spillover.HouseholdContagion, 1.0), (nameof(SpilloverRanges.Lethality), Spillover.Lethality, 1.0),
            (nameof(SpilloverRanges.IncubationDays), Spillover.IncubationDays, 3600.0), (nameof(SpilloverRanges.DurationDays), Spillover.DurationDays, 3600.0),
            (nameof(SpilloverRanges.ImmunityDays), Spillover.ImmunityDays, 36_000.0), (nameof(SpilloverRanges.HealthPenalty), Spillover.HealthPenalty, 100.0),
        })
            if (range is null || !(range.Min > 0) || !(range.Max >= range.Min) || !(range.Max <= max))
                return $"Spillover.{name}: precisa de 0 < Min <= Max <= {max.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
        foreach (var sign in Enum.GetValues<DiseaseSign>())
            if (SignWords is null || !SignWords.TryGetValue(sign, out var word) || string.IsNullOrWhiteSpace(word)) return $"{nameof(SignWords)}: falta a palavra de {sign}";
        if (string.IsNullOrWhiteSpace(FierceWord)) return $"{nameof(FierceWord)}: não pode ser vazia";
        if (SpeciesWords is null || SpeciesWords.Any(s => string.IsNullOrWhiteSpace(s.Value))) return $"{nameof(SpeciesWords)}: falta a palavra de um bicho";
        return null;
    }
}

/// <summary>Uma doença que o mundo criou (ou que alguém soltou nele) e que ainda circula. O perfil é o mesmo tipo das doenças do
/// cenário: contagia, adoece e mata pelas mesmas regras.</summary>
public sealed record DiseaseStrain(int Id, DiseaseProfile Profile, DiseaseOrigin Origin, int? ParentId, int RootId, long BornTick, CityId BornCity)
{
    /// <summary>Posição na escala de reconhecimento da família: a diferença entre duas parentes é a fração da imunidade que se perde.</summary>
    public double Antigen { get; init; }

    /// <summary>Espécie de onde saltou (só <see cref="DiseaseOrigin.Animal"/>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Species { get; init; }

    /// <summary>Casos e mortes no mundo inteiro, contados pelo motor desde o contágio. É história: o povo decide por <see cref="Seen"/>.</summary>
    public int Cases { get; init; }
    public int Deaths { get; init; }

    /// <summary>O que cada cidade viu dela, em ordem de id da cidade. Nulo enquanto ninguém mostrou sintoma.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<DiseaseSightings>? Seen { get; init; }

    public long LastCaseTick { get; init; }

    /// <summary>Quanto há dela no meio, contra 1 da doença-mãe do cenário.</summary>
    public double Reservoir { get; init; }
    public int Waves { get; init; }
    public bool Recognized { get; init; }
    public bool Endemic { get; init; }
}

/// <summary>O que uma cidade viu de uma doença: quem caiu doente à vista, quem morreu ali e os últimos mortos (até <see cref="KeptDead"/>),
/// por quem os seus ainda choram.</summary>
public sealed record DiseaseSightings(CityId City, int Sick, int Deaths, IReadOnlyList<long> Dead)
{
    public const int KeptDead = 16;
}

/// <summary>Uma linhagem que acabou: o bastante para a imunidade de quem a teve valer contra as parentes. Fica no livro enquanto alguém
/// vivo ainda é imune a ela e a família ainda corre; depois entra em <see cref="ForgottenDiseases"/>.</summary>
public sealed record ExtinctDisease(
    int Id, string Name, DiseaseOrigin Origin, int? ParentId, int RootId, double Antigen, long BornTick, long ExtinctTick, int Cases, int Deaths,
    int Waves, bool Recognized, bool WasEndemic);

/// <summary>Livro das doenças que nasceram no mundo, em ordem de id (a ordem em que surgiram). Nulo enquanto nenhuma nasceu.</summary>
public sealed record DiseaseLedger(int NextId, int Interventions, IReadOnlyList<DiseaseStrain> Living, IReadOnlyList<ExtinctDisease> Extinct)
{
    /// <summary>A soma das extintas que ninguém mais lembra no corpo. Nulo enquanto nenhuma foi esquecida.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ForgottenDiseases? Forgotten { get; init; }
}

/// <summary>As extintas que saíram do livro, só em total: o tamanho não cresce com a idade do mundo. A história de cada uma continua nos fatos.</summary>
public sealed record ForgottenDiseases(int Count, int FromAnimals, int Recognized, int Endemic, int Waves, int Cases, int Deaths)
{
    public ForgottenDiseases With(ExtinctDisease gone) => new(Count + 1, FromAnimals + (gone.Origin == DiseaseOrigin.Animal ? 1 : 0),
        Recognized + (gone.Recognized ? 1 : 0), Endemic + (gone.WasEndemic ? 1 : 0), Waves + gone.Waves, Cases + gone.Cases, Deaths + gone.Deaths);
}
