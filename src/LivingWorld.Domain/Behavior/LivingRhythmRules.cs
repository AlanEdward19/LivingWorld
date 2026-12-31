using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Behavior;

/// <summary>#282 (ADR-0065): o dia de cada pessoa por fase da vida: horas de sono, quanto o cronotipo dela conta e um deslocamento
/// próprio (a criança e o idoso deitam e levantam mais cedo).</summary>
public sealed record RhythmStage(LifeStage Stage, double SleepHours, double ChronoScale, double ShiftHours);

/// <summary>#282: o turno de um tipo de lugar (o mundo abre e fecha, não a pessoa): começo (hora do dia, ou horas depois do nascer
/// do sol do motor), duração, quanto o cronotipo de quem trabalha ali pode adiantar ou atrasar a chegada (<c>FlexHours</c>) e os dias
/// da semana em que o lugar não trabalha (AD-293: a semana é do calendário, <see cref="WorldCalendar.DaysPerWeek"/>). <c>ProfessionId</c> diz o ofício que segue este turno sem empregador.</summary>
public sealed record RhythmShift(
    int LocationTypeId, int? ProfessionId, bool FromSunrise, double StartHour, int Hours, double FlexHours, IReadOnlyList<int> RestWeekdays)
{
    /// <summary>#149: o turno que acompanha a luz do dia (<see cref="RhythmSeason"/>); nulo, dura sempre <c>Hours</c> (fora do JSON).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RhythmSeason? Season { get; init; }

    /// <summary>As horas do turno num dia de <paramref name="daylightHours"/> horas de luz.</summary>
    public double HoursIn(double daylightHours) => Season is { } s ? Math.Clamp(daylightHours * s.DaylightShare, s.MinHours, s.MaxHours) : Hours;
}

/// <summary>#594 (AD-403): a rua perto de casa para quem está na fase <c>Stage</c> e já anda sozinho (<c>MinAgeYears</c> e o marco de viajar).
/// De dia (a luz do motor) e longe da cama (<c>HomeBeforeBedHours</c>), quem está à toa em casa sai depois de <c>HomeMinMinutes</c>..<c>HomeMaxMinutes</c>
/// e anda entre pontos da rua a até <c>RadiusCells</c> da porta, parando <c>PauseMinSeconds</c>..<c>PauseMaxSeconds</c> em cada um (a criança
/// corre e brinca; o idoso dá a volta e para na soleira); a cada parada volta para casa com a chance <c>HomeShare</c>. Com a chance
/// <c>LeisureShare</c> a saída de casa é a do tempo livre de sempre (largo, mercado, conhecido). Parar com alguém ao alcance é conversar (a
/// necessidade social). Só no passo fino: de hora em hora a hora é um resumo e a pessoa segue o tempo livre de antes.</summary>
public sealed record RhythmOutdoors(
    LifeStage Stage, double MinAgeYears, int RadiusCells, double PauseMinSeconds, double PauseMaxSeconds,
    double HomeMinMinutes, double HomeMaxMinutes, double HomeShare, double HomeBeforeBedHours, double LeisureShare = 0);

/// <summary>#606: a noite clara de uma fase da vida: até quantas horas depois do pôr do sol fica de pé (mais o cronotipo; negativo = antes) e o
/// mínimo de sono que a claridade não come. <c>EveningHomeFactor</c>: no fim da tarde clara (<see cref="RhythmLight.EveningFromHour"/>), quanto do tempo em casa
/// entre duas saídas à rua (<see cref="RhythmOutdoors"/>) sobra (1 = o de sempre).</summary>
public sealed record RhythmLightStage(LifeStage Stage, double BedAfterSunsetHours, double MinSleepHours, double EveningHomeFactor = 1);

/// <summary>#606: a luz nas duas pontas do dia. No verão a cama espera o pôr do sol (<see cref="RhythmLightStage"/>), sem descer do mínimo de sono da fase da
/// vida; na noite longa quem já dormiu o bastante levanta mais perto do nascer do sol: o atraso <see cref="LivingRhythmRules.WakeAfterSunriseHours"/> some aos
/// poucos até a noite sobrar <c>LongNightHours</c> além das horas de sono da pessoa.</summary>
public sealed record RhythmLight(IReadOnlyList<RhythmLightStage> Stages, double LongNightHours, double EveningFromHour = 18)
{
    /// <summary>A fase da vida pedida; nula = essa fase não segue a luz.</summary>
    public RhythmLightStage? StageOf(LifeStage stage)
    {
        for (int i = 0; i < Stages.Count; i++) if (Stages[i].Stage == stage) return Stages[i];
        return null;
    }

    public string? Problem(LivingRhythmRules rhythm)
    {
        if (LongNightHours is <= 0 or > 24) return "Rhythm.Light.LongNightHours: acima de 0, até 24";
        if (EveningFromHour is < 12 or > 24) return "Rhythm.Light.EveningFromHour: entre 12 e 24";
        foreach (var s in Stages)
        {
            if (s.EveningHomeFactor is <= 0 or > 1) return $"Rhythm.Light.Stages[{s.Stage}].EveningHomeFactor: acima de 0, até 1";
            if (s.BedAfterSunsetHours is < -6 or > 6) return $"Rhythm.Light.Stages[{s.Stage}].BedAfterSunsetHours: entre -6 e 6";
            if (s.MinSleepHours < 4 || s.MinSleepHours > (rhythm.StageOf(s.Stage)?.SleepHours ?? 8))
                return $"Rhythm.Light.Stages[{s.Stage}].MinSleepHours: de 4 às horas de sono da fase (Rhythm.Stages)";
        }
        return Stages.Select(s => s.Stage).Distinct().Count() == Stages.Count ? null : "Rhythm.Light.Stages: uma entrada por fase da vida";
    }
}

/// <summary>#282 (ADR-0065): o ritmo pessoal do mundo grande, em dado. Substitui a tabela global de <see cref="ActionCatalog.RoutineSlots"/>:
/// cada pessoa acorda pelo nascer do sol do motor mais o próprio cronotipo (traços da personalidade, um sorteio fixo da pessoa e o do
/// cônjuge, que puxa), deita para dormir as horas da fase da vida antes do próximo acordar (mais cedo no escuro longo e se o sono está baixo), trabalha no
/// turno do lugar dela (ajustado pelo cronotipo dentro da folga do lugar), folga nos dias de folga do lugar (acorda mais tarde, sai
/// mais cedo atrás de companhia) e procura companhia nas horas antes de deitar, mais longas para o extrovertido. A saída de casa no
/// tempo livre pesa a luz do motor (<c>DarkOutingFactor</c>, mole), não uma janela de relógio.</summary>
public sealed record LivingRhythmRules
{
    /// <summary>Nomes de traço aceitos no cronotipo (os da <c>Personality</c>, em minúsculas).</summary>
    public static readonly IReadOnlyList<string> TraitNames =
        ["extroversion", "agreeableness", "conscientiousness", "emotionalstability", "openness", "ambition", "loyalty", "altruism", "impulsivity", "riskaversion"];

    public IReadOnlyDictionary<string, double> ChronoTraits { get; init; } = new Dictionary<string, double>();
    public double ChronoSpreadHours { get; init; }
    public double ChronoDrawHours { get; init; }
    public double WakeAfterSunriseHours { get; init; }
    public double FallbackSunriseHour { get; init; } = 6;
    public double FallbackSunsetHour { get; init; } = 18;
    public IReadOnlyList<RhythmStage> Stages { get; init; } = [];
    public double SpouseShare { get; init; }
    public double PrepHours { get; init; } = 1;
    /// <summary>Sem luz barata a noite chama cedo: a cama vem até tantas horas depois do pôr do sol do motor (mais o cronotipo), dormindo
    /// no máximo <see cref="MaxExtraSleepHours"/> além das horas da fase da vida. 0 desliga.</summary>
    public double BedAfterSunsetHours { get; init; }
    public double MaxExtraSleepHours { get; init; }
    public double TiredBelow { get; init; }
    public double TiredPullHours { get; init; }
    public double SocialBeforeBedHours { get; init; } = 1;
    public double SocialHours { get; init; }
    public double SocialExtroversionHours { get; init; }
    public double RestDaySocialAfterWakeHours { get; init; }
    public double RestDayLaterHours { get; init; }
    public double DarkOutingFactor { get; init; } = 1;
    public double HomewardBeforeBedHours { get; init; }
    public IReadOnlyList<RhythmShift> Shifts { get; init; } = [];
    public RhythmShift? DayLabour { get; init; }
    /// <summary>#594 (AD-403): a rua perto de casa por fase da vida (<see cref="RhythmOutdoors"/>); nula, ninguém sai à rua sem destino (fora do JSON).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RhythmOutdoors>? Outdoors { get; init; }
    /// <summary>#606: a cama e o acordar acompanham a luz (<see cref="RhythmLight"/>); nula, a cama sai só das horas de sono (fora do JSON).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public RhythmLight? Light { get; init; }

    /// <summary>#149: quem está à toa segue à toa até a virada da rotina, se ela vem até tantas horas depois do fim da ação; 0, decide de novo na hora (fora do JSON).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int IdleJoinHours { get; init; }

    /// <summary>#149: os dias de folga, festa e feira e os costumes que reúnem gente (<see cref="SocialCalendar"/>); nulo, não há (fora do JSON).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SocialCalendar? Calendar { get; init; }

    /// <summary>A fase da vida pedida, ou a do adulto; nula se o dado não tem nenhuma das duas.</summary>
    public RhythmStage? StageOf(LifeStage stage)
    {
        RhythmStage? adult = null;
        for (int i = 0; i < Stages.Count; i++) // índice, não foreach: a interface encaixotaria o enumerador a cada plano (custo por NPC-tick)
        {
            var s = Stages[i];
            if (s.Stage == stage) return s;
            if (s.Stage == LifeStage.Adult) adult = s;
        }
        return adult;
    }

    /// <summary>Valida o dado na borda, nomeando o campo (o carregador recusa o cenário com a mensagem).</summary>
    public Result<LivingRhythmRules> Validate()
    {
        foreach (var (trait, _) in ChronoTraits)
            if (!TraitNames.Contains(trait)) return Result<LivingRhythmRules>.Fail($"Rhythm.ChronoTraits: traço desconhecido \"{trait}\"");
        if (ChronoSpreadHours is < 0 or > 6 || ChronoDrawHours is < 0 or > 6) return Result<LivingRhythmRules>.Fail("Rhythm.ChronoSpreadHours/ChronoDrawHours: entre 0 e 6");
        if (FallbackSunriseHour is < 0 or >= 24 || FallbackSunsetHour <= FallbackSunriseHour || FallbackSunsetHour > 24)
            return Result<LivingRhythmRules>.Fail("Rhythm.FallbackSunriseHour/FallbackSunsetHour: nascer antes do pôr, dentro do dia");
        if (Stages.All(s => s.Stage != LifeStage.Adult)) return Result<LivingRhythmRules>.Fail("Rhythm.Stages: falta a fase Adult");
        foreach (var s in Stages)
            if (s.SleepHours is < 4 or > 14 || s.ChronoScale is < 0 or > 2) return Result<LivingRhythmRules>.Fail($"Rhythm.Stages[{s.Stage}]: SleepHours 4..14, ChronoScale 0..2");
        if (SpouseShare is < 0 or > 1) return Result<LivingRhythmRules>.Fail("Rhythm.SpouseShare: entre 0 e 1");
        if (BedAfterSunsetHours is < 0 or > 12 || MaxExtraSleepHours is < 0 or > 6) return Result<LivingRhythmRules>.Fail("Rhythm.BedAfterSunsetHours 0..12, MaxExtraSleepHours 0..6");
        if (TiredBelow is < 0 or > 100 || TiredPullHours < 0) return Result<LivingRhythmRules>.Fail("Rhythm.TiredBelow/TiredPullHours: inválido");
        if (SocialHours < 0 || SocialBeforeBedHours < 0 || PrepHours < 0 || RestDaySocialAfterWakeHours < 0 || RestDayLaterHours < 0 || HomewardBeforeBedHours < 0)
            return Result<LivingRhythmRules>.Fail("Rhythm: horas negativas");
        if (DarkOutingFactor is < 0 or > 1) return Result<LivingRhythmRules>.Fail("Rhythm.DarkOutingFactor: entre 0 e 1");
        foreach (var shift in DayLabour is null ? Shifts : [.. Shifts, DayLabour])
        {
            if (shift.Hours is < 1 or > 16) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].Hours: 1..16");
            if (shift.Season is { } season && (!(season.DaylightShare is > 0 and <= 1) || season.MinHours < 1 || season.MaxHours < season.MinHours || season.MaxHours > 16))
                return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].Season: DaylightShare acima de 0 até 1, MinHours e MaxHours 1..16 (mín ≤ máx)");
            if (shift.FlexHours is < 0 or > 6) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].FlexHours: 0..6");
            if (shift.StartHour is < -12 or >= 24) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].StartHour: inválido");
            if (shift.RestWeekdays.Any(d => d < 0)) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].RestWeekdays: fora da semana"); // AD-293: o teto é a semana do calendário (ScenarioLoaderV2.WeekCheck)
        }
        foreach (var o in Outdoors ?? [])
            if (o.MinAgeYears is < 0 or > 120 || o.RadiusCells is < 1 or > 40 || o.PauseMinSeconds < 0 || o.PauseMaxSeconds < o.PauseMinSeconds || o.PauseMaxSeconds > 3600
                || o.HomeMinMinutes < 0 || o.HomeMaxMinutes < o.HomeMinMinutes || o.HomeMaxMinutes > 600 || o.HomeShare is < 0 or > 1 || o.LeisureShare is < 0 or > 1
                || o.HomeBeforeBedHours is < 0 or > 12)
                return Result<LivingRhythmRules>.Fail($"Rhythm.Outdoors[{o.Stage}]: MinAgeYears 0..120, RadiusCells 1..40, pausa 0..3600 s (mín ≤ máx), casa 0..600 min (mín ≤ máx), HomeShare e LeisureShare 0..1, HomeBeforeBedHours 0..12");
        if (Outdoors is { } all && all.Select(o => o.Stage).Distinct().Count() != all.Count) return Result<LivingRhythmRules>.Fail("Rhythm.Outdoors: uma entrada por fase da vida");
        if (Light is { Stages: null }) return Result<LivingRhythmRules>.Fail("Rhythm.Light.Stages: campo obrigatório ausente");
        if (Light?.Problem(this) is { } light) return Result<LivingRhythmRules>.Fail(light);
        if (IdleJoinHours is < 0 or > 6) return Result<LivingRhythmRules>.Fail("Rhythm.IdleJoinHours: 0..6");
        if (Calendar?.Problem() is { } problem) return Result<LivingRhythmRules>.Fail(problem);
        return Result<LivingRhythmRules>.Ok(Calendar is { Days.Count: 0, Customs.Count: 0 } ? this with { Calendar = null } : this); // #149: o calendário vazio é não ter calendário
    }
}
