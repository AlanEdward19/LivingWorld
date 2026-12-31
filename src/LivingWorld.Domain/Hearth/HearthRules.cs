namespace LivingWorld.Domain.Hearth;

/// <summary>O lenheiro (#189): o local de trabalho que corta a lenha por encomenda da cidade, o ofício que trabalha nele, a folha e o
/// que um dia de trabalho rende (unidades de lenha).</summary>
public sealed record WoodYardRules
{
    public int LocationTypeId { get; init; } = 3;
    public int ProfessionId { get; init; } = 3;
    public long WagePerMonth { get; init; } = 90;
    public int MaxVacancies { get; init; } = 12;

    /// <summary>250 kg cortados, rachados e carregados num dia (escolhido).</summary>
    public long UnitsPerWorkerDay { get; init; } = 5;

    /// <summary>O caixa de partida para cada <see cref="MaxVacancies"/> vagas: a reserva que paga a folha até a lenha se vender (~12 meses da turma cheia), e
    /// nada além, porque o que passa da reserva é dividido entre os lenheiros.</summary>
    public long Treasury { get; init; } = 13_000;

    /// <summary>Peso do ofício no sorteio da gente inicial (os outros valem 1): quem corta lenha quase todo vem do campo no frio.</summary>
    public double InitialWeight { get; init; } = 0.03;
}

/// <summary>Um subproduto do local de trabalho feito por encomenda das casas da cidade (#189): a fibra e o sebo da fazenda.</summary>
public sealed record HearthByproduct
{
    public int LocationTypeId { get; init; } = 1;
    public double UnitsPerWorkerDay { get; init; } = 0.25;
    public long Price { get; init; } = 3;
}

/// <summary>A casa aquecida (#189): lenha, roupa de inverno e luz da casa como recursos que alguém faz, a casa compra ou cata e o frio e a
/// noite gastam. Dado por mundo: sem o bloco (ou desligado) o mundo é byte a byte o de antes. Uma unidade de lenha são ~50 kg (o feixe de
/// carroça); temperaturas em °C. Os números sem fonte estão marcados como escolhidos em <c>docs/domain/heated-home.md</c>.</summary>
public sealed record HearthRules
{
    public bool Enabled { get; init; } = true;

    // ---- lenha
    public int FuelResourceId { get; init; } = 6;
    public WoodYardRules Yard { get; init; } = new();
    public long FuelPrice { get; init; } = 2;
    public long FuelPriceFloor { get; init; } = 1;
    public long FuelPriceCeiling { get; init; } = 5;

    /// <summary>A temperatura que o fogo segura dentro de casa e o que a casa fechada guarda sem fogo (paredes, gente, bicho): abaixo de
    /// <c>ComfortC − PassiveC</c> lá fora, acende-se o fogo.</summary>
    public double ComfortC { get; init; } = 14;
    public double PassiveC { get; init; } = 4;

    /// <summary>Lenha por grau e dia da casa de referência, em milésimos de unidade.</summary>
    public int FuelMilliPerDegreeDay { get; init; } = 70;
    public double ReferenceCells { get; init; } = 32;
    public double SizeWeight { get; init; } = 0.4;
    public int ReferenceResidents { get; init; } = 5;
    public double ResidentWeight { get; init; } = 0.3;

    /// <summary>Dias de lenha que a casa procura ter, com o chefe de prudência média, e a fração disso que a faz comprar de novo.</summary>
    public int StoreDays { get; init; } = 30;
    public double RestockShare { get; init; } = 0.5;

    /// <summary>Com lenha para menos dias do que isto, a casa faz render: queima só parte do que o frio pede.</summary>
    public int RationBelowDays { get; init; } = 4;
    public double RationFloor { get; init; } = 0.5;

    // ---- comida ou lenha: o peso de um dia a mais de cada uma
    public double FoodWeight { get; init; } = 1;
    public double WarmthWeight { get; init; } = 0.1;
    public double WarmthReferenceC { get; init; } = 6;
    public double FrailWeight { get; init; } = 3;
    public double FoodHalfDays { get; init; } = 8;
    public double WarmthHalfDays { get; init; } = 5;

    // ---- a mata e quem cata a própria lenha
    public double WoodlandHaPerFounder { get; init; } = 0.4;
    public double WoodlandUnitsPerHaYear { get; init; } = 100;
    public double WoodlandStandingYears { get; init; } = 7;
    public int GatherBelowDays { get; init; } = 3;
    public long GatherUnitsPerDay { get; init; } = 1;
    public int GatherHunger { get; init; } = 5;

    // ---- o corpo no frio
    public double ColdHazardPerC { get; init; } = 0.05;
    public double ColdHazardPerCOthers { get; init; } = 0.017;
    public double ContagionPerC { get; init; } = 0.04;
    public double HungerPerC { get; init; } = 0.008;

    // ---- roupa de inverno
    public int FibreResourceId { get; init; } = 7;
    public HearthByproduct Fibre { get; init; } = new() { UnitsPerWorkerDay = 0.25, Price = 5 };
    public long FibrePerGarment { get; init; } = 2;
    public double GarmentWarmthC { get; init; } = 6;
    public double GarmentIndoorShare { get; init; } = 0.5;
    public double GarmentWinters { get; init; } = 4;
    public int GarmentWornOutPm { get; init; } = 250;
    public int GarmentMinAgeYears { get; init; } = 1;
    public double GarmentWorkHours { get; init; } = 75;
    public double SewHoursPerEvening { get; init; } = 3;

    /// <summary>Trabalho ao ar livre: abaixo desta sensação (já com a roupa) a pessoa falta, com esta chance por grau.</summary>
    public IReadOnlyList<int> OutdoorLocationTypeIds { get; init; } = [1, 3];
    public double OutdoorBelowC { get; init; } = 3;
    public double OutdoorLostPerC { get; init; } = 0.08;

    // ---- luz da casa
    public int LampResourceId { get; init; } = 8;
    public HearthByproduct Lamp { get; init; } = new() { UnitsPerWorkerDay = 0.1, Price = 3 };
    public double LampGramsPerHour { get; init; } = 7;
    public double LampUntilHour { get; init; } = 21;
    public int LampStoreDays { get; init; } = 30;

    /// <summary>A casa só compra luz e fibra com comida (despensa e moeda) para estes dias.</summary>
    public int ComfortsAfterFoodDays { get; init; } = 20;

    /// <summary>Horas depois do pôr do sol em que se deita sem candeia: à luz do fogo e no escuro; e o quanto a mais a noite pode durar na cama.</summary>
    public double FirelightBedAfterSunsetHours { get; init; } = 3;
    public double DarkBedAfterSunsetHours { get; init; } = 1.5;
    public double FirelightExtraSleepHours { get; init; } = 1;
    public double DarkExtraSleepHours { get; init; } = 2.5;

    public static HearthRules Default { get; } = new();
    public static HearthRules Disabled { get; } = new() { Enabled = false };

    /// <summary>A primeira incoerência do dado, com o campo; nula se está tudo certo.</summary>
    public string? Problem()
    {
        if (Yard is null) return "Yard: objeto obrigatório";
        if (Fibre is null) return "Fibre: objeto obrigatório";
        if (Lamp is null) return "Lamp: objeto obrigatório";
        if (OutdoorLocationTypeIds is null) return "OutdoorLocationTypeIds: lista obrigatória";
        if (FuelResourceId == FibreResourceId || FuelResourceId == LampResourceId || FibreResourceId == LampResourceId)
            return "FuelResourceId, FibreResourceId, LampResourceId: precisam ser diferentes";
        foreach (var (name, id) in new[] { ("FuelResourceId", FuelResourceId), ("FibreResourceId", FibreResourceId), ("LampResourceId", LampResourceId),
            ("Yard.LocationTypeId", Yard.LocationTypeId), ("Yard.ProfessionId", Yard.ProfessionId), ("Fibre.LocationTypeId", Fibre.LocationTypeId),
            ("Lamp.LocationTypeId", Lamp.LocationTypeId) })
            if (id <= 0) return $"{name}: deve ser positivo";
        foreach (var (name, value) in new (string, double)[] { ("FuelPriceFloor", FuelPriceFloor), ("Yard.WagePerMonth", Yard.WagePerMonth), ("Yard.MaxVacancies", Yard.MaxVacancies),
            ("Yard.UnitsPerWorkerDay", Yard.UnitsPerWorkerDay), ("Fibre.Price", Fibre.Price), ("Lamp.Price", Lamp.Price), ("ReferenceCells", ReferenceCells),
            ("ReferenceResidents", ReferenceResidents), ("StoreDays", StoreDays), ("WarmthReferenceC", WarmthReferenceC), ("FoodHalfDays", FoodHalfDays),
            ("WarmthHalfDays", WarmthHalfDays), ("FibrePerGarment", FibrePerGarment), ("GarmentWinters", GarmentWinters), ("GarmentWorkHours", GarmentWorkHours),
            ("LampStoreDays", LampStoreDays) })
            if (!(value > 0) || double.IsInfinity(value)) return $"{name}: deve ser positivo";
        foreach (var (name, value) in new (string, double)[] { ("PassiveC", PassiveC), ("FuelMilliPerDegreeDay", FuelMilliPerDegreeDay), ("RationBelowDays", RationBelowDays),
            ("FoodWeight", FoodWeight), ("WarmthWeight", WarmthWeight), ("FrailWeight", FrailWeight), ("WoodlandHaPerFounder", WoodlandHaPerFounder),
            ("WoodlandUnitsPerHaYear", WoodlandUnitsPerHaYear), ("WoodlandStandingYears", WoodlandStandingYears), ("GatherBelowDays", GatherBelowDays),
            ("GatherUnitsPerDay", GatherUnitsPerDay), ("GatherHunger", GatherHunger), ("ColdHazardPerC", ColdHazardPerC), ("ColdHazardPerCOthers", ColdHazardPerCOthers),
            ("ContagionPerC", ContagionPerC), ("HungerPerC", HungerPerC), ("GarmentWarmthC", GarmentWarmthC), ("GarmentMinAgeYears", GarmentMinAgeYears),
            ("SewHoursPerEvening", SewHoursPerEvening), ("OutdoorLostPerC", OutdoorLostPerC), ("LampGramsPerHour", LampGramsPerHour),
            ("ComfortsAfterFoodDays", ComfortsAfterFoodDays), ("FirelightBedAfterSunsetHours", FirelightBedAfterSunsetHours),
            ("DarkBedAfterSunsetHours", DarkBedAfterSunsetHours), ("FirelightExtraSleepHours", FirelightExtraSleepHours), ("DarkExtraSleepHours", DarkExtraSleepHours),
            ("Yard.Treasury", Yard.Treasury), ("Yard.InitialWeight", Yard.InitialWeight), ("Fibre.UnitsPerWorkerDay", Fibre.UnitsPerWorkerDay),
            ("Lamp.UnitsPerWorkerDay", Lamp.UnitsPerWorkerDay) })
            if (!(value >= 0) || double.IsInfinity(value)) return $"{name}: deve ser >= 0";
        foreach (var (name, value) in new[] { ("SizeWeight", SizeWeight), ("ResidentWeight", ResidentWeight), ("RestockShare", RestockShare), ("RationFloor", RationFloor),
            ("GarmentIndoorShare", GarmentIndoorShare), ("GarmentWornOutPm", GarmentWornOutPm / 1000.0) })
            if (value is not (>= 0 and <= 1)) return $"{name}: fora da faixa";
        if (FuelPriceCeiling < FuelPriceFloor) return "FuelPriceCeiling: menor que FuelPriceFloor";
        if (FuelPrice < FuelPriceFloor || FuelPrice > FuelPriceCeiling) return "FuelPrice: fora de [FuelPriceFloor, FuelPriceCeiling]";
        if (!(ComfortC is >= -20 and <= 40)) return "ComfortC: fora de [-20, 40]";
        if (!(OutdoorBelowC is >= -40 and <= 40)) return "OutdoorBelowC: fora de [-40, 40]";
        if (!(LampUntilHour is >= 0 and <= 24)) return "LampUntilHour: fora de [0, 24]";
        return null;
    }
}
