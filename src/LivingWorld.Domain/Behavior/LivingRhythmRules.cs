using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Domain.Behavior;

/// <summary>#282 (ADR-0065): o dia de cada pessoa por fase da vida: horas de sono, quanto o cronotipo dela conta e um deslocamento
/// próprio (a criança e o idoso deitam e levantam mais cedo).</summary>
public sealed record RhythmStage(LifeStage Stage, double SleepHours, double ChronoScale, double ShiftHours);

/// <summary>#282: o turno de um tipo de lugar (o mundo abre e fecha, não a pessoa): começo (hora do dia, ou horas depois do nascer
/// do sol do motor), duração, quanto o cronotipo de quem trabalha ali pode adiantar ou atrasar a chegada (<c>FlexHours</c>) e os dias
/// da semana em que o lugar não trabalha. <c>ProfessionId</c> diz o ofício que segue este turno sem empregador.</summary>
public sealed record RhythmShift(
    int LocationTypeId, int? ProfessionId, bool FromSunrise, double StartHour, int Hours, double FlexHours, IReadOnlyList<int> RestWeekdays);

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
    public int WeekDays { get; init; } = 7;
    public double DarkOutingFactor { get; init; } = 1;
    public double HomewardBeforeBedHours { get; init; }
    public IReadOnlyList<RhythmShift> Shifts { get; init; } = [];
    public RhythmShift? DayLabour { get; init; }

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
        if (WeekDays < 1) return Result<LivingRhythmRules>.Fail("Rhythm.WeekDays: ao menos 1");
        if (DarkOutingFactor is < 0 or > 1) return Result<LivingRhythmRules>.Fail("Rhythm.DarkOutingFactor: entre 0 e 1");
        foreach (var shift in DayLabour is null ? Shifts : [.. Shifts, DayLabour])
        {
            if (shift.Hours is < 1 or > 16) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].Hours: 1..16");
            if (shift.FlexHours is < 0 or > 6) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].FlexHours: 0..6");
            if (shift.StartHour is < -12 or >= 24) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].StartHour: inválido");
            if (shift.RestWeekdays.Any(d => d < 0 || d >= WeekDays)) return Result<LivingRhythmRules>.Fail($"Rhythm.Shifts[{shift.LocationTypeId}].RestWeekdays: fora da semana");
        }
        return Result<LivingRhythmRules>.Ok(this);
    }
}
