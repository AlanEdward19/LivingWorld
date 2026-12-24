using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Invention;

/// <summary>Um animal de tração ou de carga (#179): dado do cenário, com a força e o passo da espécie. O nome é só texto; o motor lê os
/// números.</summary>
/// <param name="Id">Número da espécie no cenário.</param>
/// <param name="Name">Como aparece em relato; nenhuma regra o lê.</param>
/// <param name="MassKg">Peso do adulto.</param>
/// <param name="PullPm">Força que sustenta puxando por horas, em ‰ do peso (FAO: bovinos 100 a 120, equídeos 120 a 140).</param>
/// <param name="PullSpeedMmS">O passo com que sustenta essa força.</param>
/// <param name="WalkSpeedMmS">O passo folgado.</param>
/// <param name="PackKg">Quanto leva no lombo; 0 = não se carrega.</param>
/// <param name="FeedPm">Matéria seca que come por dia, em ‰ do peso.</param>
/// <param name="StartPer100Homes">Quantos a vila já tem no começo, por cem casas.</param>
/// <param name="PriceDays">Preço de um adulto treinado, em jornadas de trabalho.</param>
/// <param name="HarnessMinutes">Tempo de encangar ou arrear, por ida.</param>
/// <param name="TrainMonths">Meses de lida de quem sabe até o animal obedecer.</param>
/// <param name="BirthPm">Chance por mês (‰) de uma fêmea adulta e nutrida emprenhar, com macho na cidade.</param>
/// <param name="DeathPm">Chance por mês (‰) de um animal nutrido morrer antes da velhice.</param>
public sealed record DraftSpecies(
    int Id, string Name, int MassKg, int PullPm, int PullSpeedMmS, int WalkSpeedMmS, int PackKg, int FeedPm,
    int AdultDays, int GestationDays, int LifeDays, int StartPer100Homes, int PriceDays, int HarnessMinutes, int TrainMonths, int BirthPm, int DeathPm)
{
    /// <summary>A força sustentada (N) do adulto.</summary>
    public int PullN(int gravityMmS2) => (int)((long)MassKg * PullPm * gravityMmS2 / 1_000_000);

    public string? Validate(int i)
    {
        string at = $"Haul.Animals[{i}]";
        if (Id < 1) return $"{at}.Id: deve ser > 0";
        if (string.IsNullOrWhiteSpace(Name)) return $"{at}.Name: obrigatório";
        if (MassKg is < 1 or > 10_000) return $"{at}.MassKg: de 1 a 10000";
        if (PullPm is < 0 or > 1000) return $"{at}.PullPm: de 0 a 1000";
        if (PullSpeedMmS is < 1 or > 10_000) return $"{at}.PullSpeedMmS: de 1 a 10000";
        if (WalkSpeedMmS < PullSpeedMmS || WalkSpeedMmS > 20_000) return $"{at}.WalkSpeedMmS: de PullSpeedMmS a 20000";
        if (PackKg < 0 || PackKg > MassKg) return $"{at}.PackKg: de 0 a MassKg";
        if (PullPm == 0 && PackKg == 0) return $"{at}: não puxa (PullPm) nem carrega (PackKg)";
        if (FeedPm is < 1 or > 200) return $"{at}.FeedPm: de 1 a 200";
        if (AdultDays < 1) return $"{at}.AdultDays: deve ser > 0";
        if (GestationDays < 1) return $"{at}.GestationDays: deve ser > 0";
        if (LifeDays <= AdultDays) return $"{at}.LifeDays: deve ser > AdultDays";
        if (StartPer100Homes is < 0 or > 1000) return $"{at}.StartPer100Homes: de 0 a 1000";
        if (PriceDays < 1) return $"{at}.PriceDays: deve ser > 0";
        if (HarnessMinutes is < 0 or > 600) return $"{at}.HarnessMinutes: de 0 a 600";
        if (TrainMonths is < 1 or > 120) return $"{at}.TrainMonths: de 1 a 120";
        if (BirthPm is < 0 or > 1000) return $"{at}.BirthPm: de 0 a 1000";
        if (DeathPm is < 0 or > 1000) return $"{at}.DeathPm: de 0 a 1000";
        return null;
    }
}

/// <summary>Levar carga como trabalho de verdade (#179): dado do cenário, ligado pelo bloco <c>Invention.Haul</c> (pede o bloco
/// <c>Cargo</c>); ausente = o mundo de antes, com o mesmo hash. Com ele: o piso, a lama, a neve e a subida mudam o que se puxa e a que
/// passo; quem vai buscar carga escolhe entre as costas, o animal de carga e a carroça pelo tempo total; há rebanho de tração; o insumo entre
/// oficinas só chega se alguém o traz; e o veículo se gasta pelo uso. Fontes em <c>docs/domain/invention-haul.md</c>.</summary>
public sealed record HaulRules
{
    /// <summary>Resistência de rolar por piso, em ‰ da terra batida (Baker, <i>Roads and Pavements</i>: o mesmo cavalo puxa 1 na lama, 2 na
    /// terra fofa, 3 na terra boa e 6 no macadame). Trilha e cascalho são o meio entre os vizinhos.</summary>
    public int OpenRollPm { get; init; } = 1500;
    public int TrailRollPm { get; init; } = 1200;
    public int DirtRollPm { get; init; } = 1000;
    public int GravelRollPm { get; init; } = 700;
    public int StoneRollPm { get; init; } = 500;

    /// <summary>Quanto a chuva multiplica (‰) a resistência de rolar no piso sem calçamento: chão molhado, lama e lamaçal; e a neve, em
    /// qualquer piso. O patim faz o contrário: na neve desliza melhor.</summary>
    public int WetRollPm { get; init; } = 1500;
    public int MudRollPm { get; init; } = 3000;
    public int HeavyMudRollPm { get; init; } = 4000;
    public int SnowRollPm { get; init; } = 2000;
    public int SnowSlidePm { get; init; } = 400;

    /// <summary>O passo (mm/s) com que uma pessoa sustenta <see cref="InventionRules.HumanPullN"/>: 175 N × 0,6 m/s = 105 W, o que alguém
    /// mantém por horas. Com metade da força, o dobro do passo, até o de quem anda.</summary>
    public int HumanPullSpeedMmS { get; init; } = 600;

    /// <summary>Minutos por ida de tirar o veículo, carregar e amarrar a carga (encangar o animal soma o tempo da espécie).</summary>
    public int CartMinutes { get; init; } = 10;

    /// <summary>Num trecho curto (até <see cref="ShortSharePm"/> da rota) puxa-se mais que o sustentado (‰).</summary>
    public int ShortEffortPm { get; init; } = 2000;
    public int ShortSharePm { get; init; } = 100;

    /// <summary>Equilibrar o carrinho de uma roda: a força (N) com que as mãos o seguram de pé e o quanto ele balança (‰, a tangente).
    /// 0 N = tomba, como sem a regra.</summary>
    public int HandLiftN { get; init; } = 250;
    public int LeanPm { get; init; } = 100;

    /// <summary>Fundo do rio: quanto afunda por metro da margem (‰) e até que fundura (mm) a carroça e o animal passam. O mapa não guarda
    /// profundidade: ela sai da distância até a margem.</summary>
    public int BedSlopePm { get; init; } = 300;
    public int CartFordMm { get; init; } = 600;
    public int AnimalFordMm { get; init; } = 1200;

    /// <summary>Quantas toneladas-quilômetro gastam a vida inteira de um veículo perfeito em terra batida, e quanto do trabalho de fazer um
    /// novo (‰) custa devolver a vida toda ao velho.</summary>
    public int WearTonKm { get; init; } = 1500;
    public int RepairWorkPm { get; init; } = 300;

    /// <summary>Só se abre o conserto depois de o uso levar esta parte (‰) da vida do veículo.</summary>
    public int RepairFromPm { get; init; } = 200;

    /// <summary>Que parte (‰) do trabalho de ceifar e de juntar material é levar a carga: a parte que o veículo ou o animal encurta.</summary>
    public int CartingPm { get; init; } = 250;

    /// <summary>O insumo entre oficinas (e o material da cidade) só chega se um empregado o buscar; falso = muda de estoque sozinho, como
    /// antes. Depois de <see cref="FreightPatienceDays"/> dias sem pegar a carga, a encomenda é largada.</summary>
    public bool Freight { get; init; } = true;
    public int FreightPatienceDays { get; init; } = 5;

    /// <summary>Entre quantos portadores a cidade reparte a encomenda de um material: meia tonelada de pedra não é trabalho de um só.</summary>
    public int FreightCarriers { get; init; } = 3;

    /// <summary>O pasto comum de cada cidade: hectares, matéria seca em pé (kg/ha) quando cheio e crescimento logístico por mês (‰).</summary>
    public int CommonsHectares { get; init; } = 40;
    public int GrassKgPerHa { get; init; } = 2500;
    public int GrassGrowthPm { get; init; } = 400;

    /// <summary>O que brota por mês mesmo no pasto rapado: parte (‰) do pasto cheio, da raiz e da semente que ficaram.</summary>
    public int BareGrassPm { get; init; } = 10;

    /// <summary>Quanto come o que ainda cresce (‰ do adulto) e que parte (‰) da gestação, no fim dela, a fêmea não trabalha.</summary>
    public int YoungFeedPm { get; init; } = 500;
    public int RestBeforeBirthPm { get; init; } = 167;

    /// <summary>Quanto (‰ do preço) vale o animal sem doma nenhuma: o domado vale o preço inteiro.</summary>
    public int UntrainedPricePm { get; init; } = 500;

    /// <summary>Quantos animais adultos da mesma espécie uma casa mantém; o que passa disso, vende.</summary>
    public int KeepPerHome { get; init; } = 2;

    /// <summary>A partir de quanto obedece (‰) o animal serve ao trabalho, com que corpo (‰) aguenta trabalhar e com que corpo cruza.</summary>
    public int ObeysPm { get; init; } = 500;
    public int FitPm { get; init; } = 300;
    public int FertilePm { get; init; } = 600;

    /// <summary>Que parte (‰) da ração o mantém como está: com mais engorda, com menos emagrece, <see cref="ConditionStepPm"/> do corpo por
    /// mês entre comer tudo e nada.</summary>
    public int UpkeepFeedPm { get; init; } = 700;
    public int ConditionStepPm { get; init; } = 400;

    /// <summary>Quantas vezes mais morre o animal magro, a chance por mês (‰) do que passou da idade e até que parte (‰) da vida a fêmea cruza.</summary>
    public int ThinDeathTimes { get; init; } = 10;
    public int OldDeathPm { get; init; } = 150;
    public int BreedUntilPm { get; init; } = 800;

    /// <summary>A lida (‰): o que sabe quem começa o mundo com um animal; quanto rende a doma de quem não sabe nada; a partir de que parte da
    /// idade adulta se doma; quanto se aprende por mês lidando e quanto ensina a quem mora junto, e até que parte do que sabe.</summary>
    public int FirstOwnerSkillPm { get; init; } = 600;
    public int NoviceHandlingPm { get; init; } = 300;
    public int TrainFromPm { get; init; } = 667;
    public int PracticePm { get; init; } = 30;
    public int TeachStepPm { get; init; } = 40;
    public int TaughtUpToPm { get; init; } = 700;

    /// <summary>Idade (anos) a partir da qual quem mora junto aprende a lida.</summary>
    public int LearnerMinAgeYears { get; init; } = 7;

    /// <summary>As espécies de tração e de carga do mundo; vazio = só gente puxa.</summary>
    public IReadOnlyList<DraftSpecies> Animals { get; init; } =
    [
        new(1, "boi", MassKg: 450, PullPm: 110, PullSpeedMmS: 650, WalkSpeedMmS: 1100, PackKg: 0, FeedPm: 22, AdultDays: 1095, GestationDays: 283,
            LifeDays: 5475, StartPer100Homes: 20, PriceDays: 90, HarnessMinutes: 10, TrainMonths: 4, BirthPm: 80, DeathPm: 4),
        new(2, "burro", MassKg: 160, PullPm: 130, PullSpeedMmS: 800, WalkSpeedMmS: 1250, PackKg: 50, FeedPm: 25, AdultDays: 1095, GestationDays: 365,
            LifeDays: 9125, StartPer100Homes: 20, PriceDays: 40, HarnessMinutes: 5, TrainMonths: 3, BirthPm: 60, DeathPm: 3),
    ];

    public DraftSpecies? SpeciesOf(int id)
    {
        foreach (var s in Animals) if (s.Id == id) return s;
        return null;
    }

    /// <summary>Erro do dado (com o nome do campo) ou nulo.</summary>
    public string? Validate()
    {
        (string Name, int Value)[] rolls =
        [
            (nameof(OpenRollPm), OpenRollPm), (nameof(TrailRollPm), TrailRollPm), (nameof(DirtRollPm), DirtRollPm), (nameof(GravelRollPm), GravelRollPm),
            (nameof(StoneRollPm), StoneRollPm), (nameof(WetRollPm), WetRollPm), (nameof(MudRollPm), MudRollPm), (nameof(HeavyMudRollPm), HeavyMudRollPm),
            (nameof(SnowRollPm), SnowRollPm), (nameof(SnowSlidePm), SnowSlidePm),
        ];
        foreach (var (name, value) in rolls) if (value is < 1 or > 20_000) return $"Haul.{name}: de 1 a 20000";
        if (CartMinutes is < 0 or > 600) return "Haul.CartMinutes: de 0 a 600";
        if (HumanPullSpeedMmS is < 1 or > 5000) return "Haul.HumanPullSpeedMmS: de 1 a 5000";
        if (ShortEffortPm is < 1000 or > 10_000) return "Haul.ShortEffortPm: de 1000 a 10000";
        if (ShortSharePm is < 0 or > 1000) return "Haul.ShortSharePm: de 0 a 1000";
        if (HandLiftN is < 0 or > 2000) return "Haul.HandLiftN: de 0 a 2000";
        if (LeanPm is < 1 or > 1000) return "Haul.LeanPm: de 1 a 1000";
        if (BedSlopePm is < 0 or > 10_000) return "Haul.BedSlopePm: de 0 a 10000";
        if (CartFordMm < 0) return "Haul.CartFordMm: deve ser >= 0";
        if (AnimalFordMm < 0) return "Haul.AnimalFordMm: deve ser >= 0";
        if (WearTonKm < 1) return "Haul.WearTonKm: deve ser > 0";
        if (RepairWorkPm is < 0 or > 1000) return "Haul.RepairWorkPm: de 0 a 1000";
        (string Name, int Value)[] shares =
        [
            (nameof(RepairFromPm), RepairFromPm), (nameof(ObeysPm), ObeysPm), (nameof(FitPm), FitPm), (nameof(FertilePm), FertilePm),
            (nameof(UpkeepFeedPm), UpkeepFeedPm), (nameof(ConditionStepPm), ConditionStepPm), (nameof(OldDeathPm), OldDeathPm),
            (nameof(BreedUntilPm), BreedUntilPm), (nameof(FirstOwnerSkillPm), FirstOwnerSkillPm), (nameof(NoviceHandlingPm), NoviceHandlingPm),
            (nameof(TrainFromPm), TrainFromPm), (nameof(PracticePm), PracticePm), (nameof(TeachStepPm), TeachStepPm), (nameof(TaughtUpToPm), TaughtUpToPm),
            (nameof(BareGrassPm), BareGrassPm), (nameof(YoungFeedPm), YoungFeedPm), (nameof(RestBeforeBirthPm), RestBeforeBirthPm),
            (nameof(UntrainedPricePm), UntrainedPricePm),
        ];
        foreach (var (name, value) in shares) if (value is < 0 or > 1000) return $"Haul.{name}: de 0 a 1000";
        if (LearnerMinAgeYears is < 0 or > 150) return "Haul.LearnerMinAgeYears: de 0 a 150";
        if (ThinDeathTimes is < 1 or > 1000) return "Haul.ThinDeathTimes: de 1 a 1000";
        if (CartingPm is < 0 or > 1000) return "Haul.CartingPm: de 0 a 1000";
        if (FreightPatienceDays < 1) return "Haul.FreightPatienceDays: deve ser > 0";
        if (FreightCarriers is < 1 or > 100) return "Haul.FreightCarriers: de 1 a 100";
        if (CommonsHectares is < 0 or > 1_000_000) return "Haul.CommonsHectares: de 0 a 1000000";
        if (GrassKgPerHa is < 0 or > 100_000) return "Haul.GrassKgPerHa: de 0 a 100000";
        if (GrassGrowthPm is < 0 or > 1000) return "Haul.GrassGrowthPm: de 0 a 1000";
        if (KeepPerHome < 1) return "Haul.KeepPerHome: deve ser > 0";
        for (int i = 0; i < Animals.Count; i++)
        {
            if (Animals[i].Validate(i) is { } error) return error;
            for (int j = 0; j < i; j++) if (Animals[j].Id == Animals[i].Id) return $"Haul.Animals[{i}].Id: {Animals[i].Id} repetido";
        }
        return null;
    }
}

/// <summary>Um animal do rebanho (#179): de que casa é, quando nasceu, quanto obedece (‰), a condição do corpo (‰), quando pare (0 = não
/// está prenhe) e quem o leva agora (−1 = está no curral da casa).</summary>
public readonly record struct DraftAnimal(
    long Id, int Species, long HouseholdId, CityId City, long BornTick, bool Female, short TrainedPm, short ConditionPm, long DueTick = 0, long HolderId = -1);
