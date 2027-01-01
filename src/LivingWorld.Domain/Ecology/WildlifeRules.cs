using System.Text.Json.Serialization;

namespace LivingWorld.Domain.Ecology;

/// <summary>O corpo de uma espécie (#167): quanto pesa ao nascer e adulta, quando cresce, cruza e morre de velha, a que horas está de pé
/// e quanto dela se come. Fontes e o que é escolhido em <c>docs/domain/wildlife.md</c>.</summary>
public sealed record SpeciesBody
{
    public string Species { get; init; } = "";

    /// <summary>Como a notícia chama um deles, com artigo ("uma lebre-do-mato"); ausente, vale <see cref="Species"/>.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Title { get; init; }
    public int BirthGrams { get; init; } = 1;
    public int AdultGrams { get; init; } = 1;

    /// <summary>Espalhamento do peso adulto entre indivíduos (0,15 = ±15%).</summary>
    public double SizeSpread { get; init; } = 0.15;

    /// <summary>Dias até 95% do peso adulto (curva de von Bertalanffy) e até poder cruzar.</summary>
    public int GrowthDays { get; init; } = 200;
    public int BreedAgeDays { get; init; } = 120;
    public int LifespanDays { get; init; } = 3000;

    /// <summary>Horas do dia em que está de pé; a janela pode virar a noite (20 a 8). Fora dela dorme.</summary>
    public int WakeHour { get; init; } = 5;
    public int SleepHour { get; init; } = 21;

    /// <summary>A quantas células percebe o predador ou o caçador.</summary>
    public int AlertCells { get; init; } = 4;

    /// <summary>Tocas e moitas: quantos animais desta espécie o lugar esconde bem. Com poucos, quase todos estão a salvo do predador; com muitos,
    /// sobram os que ficam à mostra. 0 = sem esconderijo.</summary>
    public int Shelter { get; init; }

    /// <summary>Células que um predador com fome anda por dia no rastro da presa mais próxima. 0 = vagueia ao acaso, uma célula por dia.</summary>
    public int RoamCells { get; init; }

    /// <summary>Parte do peso que vira comida de gente (sem osso, pele e tripa).</summary>
    public double DressedShare { get; init; } = 0.5;

    /// <summary>Bandos que chegam de fora do mapa por ano, e quantos vêm em cada um. 0 = a população do mapa está sozinha.</summary>
    public double ArrivalsPerYear { get; init; }
    public int ArrivalGroup { get; init; } = 2;

    /// <summary>Quantos o mundo novo do cenário JSON recebe. 0 = nenhum.</summary>
    public int InitialCount { get; init; }

    /// <summary>A gente caça esta espécie para comer.</summary>
    public bool Game { get; init; }

    /// <summary>Risco de o caçador sair ferido quando um animal desta espécie está por perto, por dia de caça.</summary>
    public double DangerPerHunt { get; init; }

    /// <summary>#1427: onde vive e que cara tem; nulos = bicho de terra pelo porte, com a aparência do catálogo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SpeciesHabitat? Habitat { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AnimalLook? Look { get; init; }
}

/// <summary>De quem é a caça (AD-150: a norma da época pune).</summary>
public enum HuntRight : byte
{
    /// <summary>Quem quiser caça.</summary>
    Free = 0,

    /// <summary>A caça é do senhor: caçar sem licença é crime, e o couteiro às vezes pega.</summary>
    Lord = 1,
}

/// <summary>Caçar para comer (#167): quem tem a despensa curta e um dia livre sai atrás de carne.</summary>
public sealed record HuntingRules
{
    public bool Enabled { get; init; } = true;
    public HuntRight Right { get; init; } = HuntRight.Lord;

    /// <summary>Comida para menos dias que isto: quem não tem emprego sai à caça; abaixo de <see cref="HungryBelowDays"/>, larga o trabalho do dia.</summary>
    public double IdleBelowDays { get; init; } = 10;
    public double HungryBelowDays { get; init; } = 1;
    public int MinAgeYears { get; init; } = 14;

    /// <summary>Células em volta de casa que se alcança num dia de caça.</summary>
    public int RangeCells { get; init; } = 60;
    public int HoursPerHunt { get; init; } = 8;

    /// <summary>Chance por hora de pegar um animal quando há <see cref="ReferenceAnimals"/> ao alcance; cai na proporção com menos, e com o
    /// animal acordado que percebe e foge (<see cref="FlightShare"/>).</summary>
    public double CatchPerHour { get; init; } = 0.06;
    public int ReferenceAnimals { get; init; } = 40;
    public double FlightShare { get; init; } = 0.5;

    /// <summary>Fome a mais (pontos) do dia de caça, chance de acidente por dia e a saúde que ele tira.</summary>
    public double HungerPerHunt { get; init; } = 8;
    public double AccidentPerHunt { get; init; } = 0.002;
    public int AccidentHarm { get; init; } = 15;
    /// <summary>#1338: a parte dos acidentes de que o caçador não volta (a queda feia, o machado, o javali).</summary>
    public double AccidentFatalShare { get; init; } = 0.05;

    /// <summary>Com a caça do senhor: chance por dia de caça de o couteiro pegar, e quanto o medo da corte tira da vontade de ir.</summary>
    public double WardenPerHunt { get; init; } = 0.03;
    public double FearOfCourt { get; init; } = 0.5;

    // ---------- a carne

    /// <summary>A carne é um recurso próprio; <see cref="MeatUnitGrams"/> de carne alimentam como uma unidade de comida.</summary>
    public int MeatResourceId { get; init; } = 9;
    public int MeatUnitGrams { get; init; } = 300;

    /// <summary>Dias que a carne dura a 10 °C; cada <see cref="MeatLifeHalvesPerC"/> °C a mais corta pela metade, a menos dobra (até <see cref="MeatMaxDays"/>).</summary>
    public double MeatLifeDaysAt10C { get; init; } = 4;
    public double MeatLifeHalvesPerC { get; init; } = 8;
    public double MeatMaxDays { get; init; } = 20;
}

/// <summary>Vida selvagem do cenário (#167): corpo das espécies e caça. Bloco <c>Wildlife</c> opcional do JSON; ausente ou desligado, a fauna é a
/// de antes (sem idade, porte nem caça), byte a byte.</summary>
public sealed record WildlifeRules
{
    public bool Enabled { get; init; } = true;
    public IReadOnlyList<SpeciesBody> Species { get; init; } = [];
    public HuntingRules Hunting { get; init; } = new();

    /// <summary>Moitas de pasto crescidas com que o mundo do cenário JSON começa (sem elas o herbívoro morre de fome).</summary>
    public int InitialPasture { get; init; } = 400;

    /// <summary>Quanto mais fácil é pegar um filhote recém-nascido que um adulto (1 = igual).</summary>
    public double YoungCatchFactor { get; init; } = 2.5;

    /// <summary>#1338: anos inteiros que o bicho morto ainda fica no mundo, até a virada de ano seguinte. Com caça e predador vivos no século, os
    /// cinco anos das pessoas juntavam mais de mil mortos para cada vinte vivos.</summary>
    public int DeadKeptYears { get; init; }

    /// <summary>#1427: a aparência de espécies pelo nome, sem repetir o corpo delas; nulo = a do catálogo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SpeciesLook>? Looks { get; init; }

    /// <summary>#1427: a flora de chão do cenário (aparência); nulo = a do catálogo.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<PlantLook>? Plants { get; init; }

    /// <summary>#1427: sem <see cref="Plants"/>, este mundo mostra a flora de chão do catálogo? Nulo = o que o catálogo diz para todos (<c>PlantsEverywhere</c>).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? CatalogPlants { get; init; }

    public static WildlifeRules Disabled { get; } = new() { Enabled = false };

    public static WildlifeRules Default { get; } = new()
    {
        Species =
        [
            new() { Species = "rabbit", BirthGrams = 40, AdultGrams = 1_600, GrowthDays = 250, BreedAgeDays = 120, LifespanDays = 9 * 360, WakeHour = 17, SleepHour = 9,
                AlertCells = 4, Shelter = 80, DressedShare = 0.5, ArrivalsPerYear = 1, ArrivalGroup = 4, InitialCount = 36, Game = true },
            new() { Species = "wolf", BirthGrams = 450, AdultGrams = 38_000, GrowthDays = 420, BreedAgeDays = 660, LifespanDays = 13 * 360, WakeHour = 18, SleepHour = 8,
                AlertCells = 8, RoamCells = 12, DressedShare = 0.4, ArrivalsPerYear = 1, ArrivalGroup = 2, InitialCount = 4, DangerPerHunt = 0.001 },
        ],
    };

    /// <summary>O primeiro problema, com o nome do campo; nulo = pode usar.</summary>
    public string? Problem()
    {
        if (!Enabled) return null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Species.Count; i++)
        {
            var s = Species[i];
            string at = $"Species[{i}]";
            if (string.IsNullOrWhiteSpace(s.Species) || !seen.Add(s.Species)) return $"{at}.Species: obrigatório e sem repetir";
            if (s.BirthGrams < 1) return $"{at}.BirthGrams: deve ser >= 1";
            if (s.AdultGrams < s.BirthGrams) return $"{at}.AdultGrams: deve ser >= BirthGrams";
            if (!Share(s.SizeSpread)) return $"{at}.SizeSpread: deve ficar em 0..1";
            if (s.GrowthDays < 1) return $"{at}.GrowthDays: deve ser >= 1";
            if (s.BreedAgeDays < 0) return $"{at}.BreedAgeDays: deve ser >= 0";
            if (s.LifespanDays <= s.BreedAgeDays) return $"{at}.LifespanDays: deve passar de BreedAgeDays";
            if (s.WakeHour is < 0 or > 23) return $"{at}.WakeHour: deve ficar em 0..23";
            if (s.SleepHour is < 0 or > 23 || s.SleepHour == s.WakeHour) return $"{at}.SleepHour: deve ficar em 0..23 e diferir de WakeHour";
            if (s.AlertCells is < 0 or > 50) return $"{at}.AlertCells: deve ficar em 0..50";
            if (s.Shelter is < 0 or > 400) return $"{at}.Shelter: deve ficar em 0..400";
            if (s.RoamCells is < 0 or > 200) return $"{at}.RoamCells: deve ficar em 0..200";
            if (!Share(s.DressedShare)) return $"{at}.DressedShare: deve ficar em 0..1";
            if (!Positive(s.ArrivalsPerYear) || s.ArrivalsPerYear > 100) return $"{at}.ArrivalsPerYear: deve ficar em 0..100";
            if (s.ArrivalGroup is < 1 or > 50) return $"{at}.ArrivalGroup: deve ficar em 1..50";
            if (s.InitialCount is < 0 or > 400) return $"{at}.InitialCount: deve ficar em 0..400";
            if (!Share(s.DangerPerHunt)) return $"{at}.DangerPerHunt: deve ficar em 0..1";
            if (s.Habitat?.Problem() is { } place) return $"{at}.Habitat.{place}";
            if (s.Look?.Problem() is { } look) return $"{at}.Look.{look}";
        }
        for (int i = 0; i < (Looks?.Count ?? 0); i++)
            if ((Looks![i] is { } given ? given.Problem() : "Species: obrigatório") is { } wrong) return $"Looks[{i}].{wrong}";
        if (Plants is { } plants && PlantLook.Problem(plants) is { } plant) return "Plants" + plant;
        if (InitialPasture is < 0 or > 2_000) return "InitialPasture: deve ficar em 0..2000";
        if (!double.IsFinite(YoungCatchFactor) || YoungCatchFactor < 1) return "YoungCatchFactor: deve ser >= 1";
        if (DeadKeptYears is < 0 or > 100) return "DeadKeptYears: deve ficar em 0..100";
        var h = Hunting;
        if (!h.Enabled) return null;
        if (!Enum.IsDefined(h.Right)) return "Hunting.Right: Free ou Lord";
        foreach (var (name, value) in new (string, double)[] {
            ("IdleBelowDays", h.IdleBelowDays), ("HungryBelowDays", h.HungryBelowDays), ("HungerPerHunt", h.HungerPerHunt) })
            if (!Positive(value)) return $"Hunting.{name}: deve ser >= 0";
        foreach (var (name, value) in new (string, double)[] {
            ("CatchPerHour", h.CatchPerHour), ("FlightShare", h.FlightShare), ("AccidentPerHunt", h.AccidentPerHunt), ("AccidentFatalShare", h.AccidentFatalShare), ("WardenPerHunt", h.WardenPerHunt),
            ("FearOfCourt", h.FearOfCourt) })
            if (!Share(value)) return $"Hunting.{name}: deve ficar em 0..1";
        foreach (var (name, value) in new (string, double)[] {
            ("MeatLifeDaysAt10C", h.MeatLifeDaysAt10C), ("MeatLifeHalvesPerC", h.MeatLifeHalvesPerC), ("MeatMaxDays", h.MeatMaxDays), ("MeatUnitGrams", h.MeatUnitGrams),
            ("ReferenceAnimals", h.ReferenceAnimals), ("RangeCells", h.RangeCells) })
            if (!double.IsFinite(value) || value <= 0) return $"Hunting.{name}: deve ser > 0";
        if (h.HoursPerHunt is < 1 or > 16) return "Hunting.HoursPerHunt: deve ficar em 1..16";
        if (h.MinAgeYears is < 6 or > 60) return "Hunting.MinAgeYears: deve ficar em 6..60";
        if (h.AccidentHarm is < 0 or > 90) return "Hunting.AccidentHarm: deve ficar em 0..90";
        if (h.MeatResourceId < 1) return "Hunting.MeatResourceId: deve ser >= 1";
        return null;
    }

    private static bool Share(double v) => double.IsFinite(v) && v is >= 0 and <= 1;
    private static bool Positive(double v) => double.IsFinite(v) && v >= 0;
}
