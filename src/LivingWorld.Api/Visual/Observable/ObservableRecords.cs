using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;

namespace LivingWorld.Api.Visual.Observable;

// Projeção do observável (ADR-0047 etapa 2, AD-170). Só leitura do estado do motor; nada aqui é guardado no mundo.
// Valores contínuos vêm arredondados (altura em cm, emoção em décimos, fração em centésimos) para o delta só mandar o que
// mudou de um jeito que se vê.

/// <summary>Sinais visíveis de um NPC no escopo que mudam devagar: nome, sexo, idade e estágio, ofício, corpo, gravidez já aparente,
/// doença, emoções e o que leva consigo. #234: <c>Combat</c> é a reação de briga em curso (retaliate, flee, callHelp, recoil), omitida sem briga. #1460: depois dela, o abalo (cower, argue, wary; de quem viu, watch e aid), e <c>CombatWith</c> é a quem a pessoa abalada olha. #316: <c>Outfit</c> é a roupa vestida (a do ocupante do interior, com a sujeira e a conservação em degraus de 10), omitida sem o catálogo de roupa. #322/#320: <c>Body</c> é o corpo como o motor o tem agora (vomitando na rua, caído, acudindo: <c>{state, label, pose, with}</c>, o mesmo do ocupante do interior), omitido fora disso. A ação com alvo, o início e a intenção ficam no próprio <c>NpcVisual</c> (mudam junto com a
/// posição).</summary>
public sealed record NpcObservable(
    string Name,
    string Sex,
    int AgeYears,
    string LifeStage,
    int ProfessionId,
    string? ProfessionName,
    int HeightCm,
    double GrowthFraction,
    PregnancyVisual? Pregnancy,
    IllnessVisual? Illness,
    EmotionsVisual Emotions,
    string? DominantEmotion,
    bool Mourning,
    IReadOnlyList<CarriedVisual> Carried,
    HeldObjectVisual? Held,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Combat = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LivingWorld.Simulation.Objects.OutfitView? Outfit = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LivingWorld.Simulation.Objects.BodyView? Body = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    LivingWorld.Api.Visual.Catalogs.ThrownVisual? Thrown = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    bool? Blur = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Run = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    NoticeVisual? Notice = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    long? HeldBy = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PersonaVisual? Persona = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    string? Missing = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    long? CombatWith = null);

/// <summary>#1369: está mascarado: o nome por que o chamam e, na máscara de pano, de que lado diz estar (<c>vigilant</c>, <c>outlaw</c>); nulo quando a máscara é uma forma de poder.</summary>
public sealed record PersonaVisual(string Name, string? Side)
{
    public static PersonaVisual? Of(LivingWorld.Simulation.Core.WorldState world, LivingWorld.Domain.Population.Npc npc) =>
        LivingWorld.Simulation.Players.DoubleLife.Masked(world, npc) && LivingWorld.Simulation.Players.DoubleLife.NameOf(world, npc) is { } name
            ? new PersonaVisual(name, world.DoubleLifeOf(npc.Id.Value) is { Masked: true } life ? life.Side : null) : null;
}

/// <summary>#1361: a reação a quem passou correndo: <c>look</c>, <c>startle</c>, <c>fear</c> ou <c>awe</c>, o ponto (células) para onde a pessoa olha, quando foi (ms de mundo), se o vento
/// levou o chapéu e o que estava solto, e se ela comenta com quem está ao lado.</summary>
public sealed record NoticeVisual(string Kind, double X, double Y, long AtMs, bool Gust, bool Talks);

/// <summary>Gravidez só depois de aparecer (<c>Intimacy.ShowsAfterDays</c>, o mesmo marco em que a vila reage); fração da gestação
/// em vigésimos.</summary>
public sealed record PregnancyVisual(double Fraction, int Babies);

/// <summary>Infecção ativa: doença (id do cenário), sintomática e de cama, como o motor já decide.</summary>
public sealed record IllnessVisual(int DiseaseId, bool Symptomatic, bool Bedridden);

/// <summary>As seis emoções do <c>PsycheState</c> já decaídas para o tick, em décimos (0..1).</summary>
public sealed record EmotionsVisual(double Grief, double Fear, double Anger, double Joy, double Shame, double Loneliness);

/// <summary>Carga pessoal (AD-147): recurso e unidades. #1273: <c>InHands</c> é verdadeiro no que vai nas mãos (a madeira da obra, o insumo do
/// frete), como na ficha (<c>NpcPackView</c>); ausente no que vai no recipiente.</summary>
public sealed record CarriedVisual(int ResourceId, int Quantity, string? ResourceName = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? InHands = null);

/// <summary>Peça que a pessoa levou de casa (AD-157): a peça e o design (forma e material em <c>/designs/{id}</c>). #47 (ADR-0081): <c>Pose</c> é como o
/// corpo a leva, o nome do ponto de uso (<c>hold</c> na mão, <c>wear</c> nas costas, <c>pull</c> puxada, <c>ride</c> dentro); ausente se não funciona.</summary>
public sealed record HeldObjectVisual(long ItemId, int DesignId,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Pose = null);

/// <summary>Densidade de uma cidade no escopo Mundo: quantos materializados estão dentro dos limites, quantos ainda são pool, as
/// ações mais comuns e a temperatura do lugar. O mapa-múndi vê a cidade viva sem receber cada morador. #242: <c>Inside</c> conta quem está dentro dos
/// limites da cidade (não quem está na rua); <c>Outdoors</c> (aditivo) é quem, desses, está fora de qualquer prédio (o motor lê a planta do térreo).</summary>
public sealed record CityDensityVisual(int Inside, long Pooled, IReadOnlyList<ActionCount> Actions, double TemperatureC,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? Outdoors = null);

public sealed record ActionCount(ActionType? Action, int Count);

/// <summary>Função legível e ocupação de um prédio (só o que muda; planta e andares ficam em <c>BuildingVisual</c>). AD-189:
/// <see cref="Lit"/> = no escuro, há luz ligada no prédio (onde o catálogo modela a luz) ou gente acordada dentro; casa com todos dormindo
/// ou vazia fica escura; na casa sem candeia nem fogo, também (#189). <see cref="Heated"/> = o fogo da casa ardeu hoje (a fumaça da chaminé);
/// <see cref="FirewoodUnits"/> e <see cref="LampUnits"/> = lenha e luz no estoque dela. Nulos no prédio sem casa e no mundo sem a regra.</summary>
public sealed record BuildingStateVisual(
    long BuildingId,
    int BuildingTypeId,
    string? TypeName,
    string Function,
    long? WorkplaceId,
    int? LocationTypeId,
    string? LocationTypeName,
    long? OwnerId,
    IReadOnlyList<long> HouseholdIds,
    IReadOnlyList<long> ResidentIds,
    IReadOnlyList<long> WorkerIds,
    IReadOnlyList<StockLine> Stock,
    long PantryUnits,
    bool Closed,
    bool Lit = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Heated = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? FirewoodUnits = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] long? LampUnits = null)
{
    /// <summary>#210: milésimos do prédio que o fogo levou e ninguém consertou ainda; ausente = inteiro.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? BurntPm { get; init; }

    /// <summary>#1367: o bairro em que o prédio fica; ausente na cidade sem bairros.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Neighborhood { get; init; }

    /// <summary>#186: o que o prédio faz para quem é de fora, lido do que rende nele; ausente quando ele só tem a função de sempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BuildingUseVisual? Use { get; init; }

    /// <summary>#218: as partes feitas com técnica inventada; ausente na casa de sempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<BuildingPartVisual>? Fabric { get; init; }

    /// <summary>#1365: o telhado e as janelas que o morador mudou; ausente na casa de sempre.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public BuildingLookVisual? Look { get; init; }
}

/// <summary>#210: um foco aceso como o motor o tem: o que queima (<c>building</c>, <c>crop</c>, <c>woods</c>; #1369: <c>ice</c> e <c>scorch</c> são marcas de um poder no chão), o retângulo no mapa, a força das chamas
/// e quanto já se foi (milésimos, em degraus de <see cref="FireProjector.Step"/>), a causa do dado e quanta gente já está apagando.</summary>
public sealed record FireVisual(long Id, string Kind, CellCoord Location, int Width, int Height, int HeatPm, int BurntPm, string Cause, int Crew)
{
    public long? BuildingId { get; init; }

    /// <summary>#869: onde o foco começou dentro do prédio (andar e célula local da planta); ausente fora de prédio.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public LivingWorld.Simulation.Fire.FireSeat? Seat { get; init; }
}

/// <summary>#218: uma parte do prédio. <c>Look</c> é o que o cliente desenha (<c>wall</c>, <c>roof</c>, <c>window</c>, <c>hearth</c>,
/// <c>drain</c>); <c>Level</c>, quão boa é a técnica; <c>Tech</c>, a tecnologia de que veio.</summary>
public sealed record BuildingPartVisual(string Part, string Look, int Level, string Tech, long DoneTick);

/// <summary>#186: o uso emergente do prédio. <c>Label</c> compõe-se do que rende, do maior para o menor (mesa, pouso, venda, ofício); não há
/// lista de estabelecimentos. <c>Name</c> é o que o povo dá à casa aberta, na língua de quem atende. O cliente desenha pelo que há
/// (<c>Seats</c>, <c>Beds</c>, <c>Trades</c>), nunca pelo nome.</summary>
public sealed record BuildingUseVisual(string Label, string? Name, int Trades)
{
    public long? KeeperId { get; init; }
    public int Seats { get; init; }
    public int Beds { get; init; }
    /// <summary>Domicílios que moram de aluguel aqui.</summary>
    public IReadOnlyList<long> GuestHouseholdIds { get; init; } = [];
    public long MealPrice { get; init; }
    public long BedRent { get; init; }
    /// <summary>Moeda que cada verbo rendeu no último ano (refeições, comida levada, camas).</summary>
    public long MealIncome { get; init; }
    public long GoodsIncome { get; init; }
    public long BedIncome { get; init; }
    public long SinceTick { get; init; }
    /// <summary>A falta que levou a abrir (<c>companhia:N</c>, <c>cama:N</c>) e o evento da abertura.</summary>
    public string? Why { get; init; }
    public long? CauseEventId { get; init; }
}

/// <summary>Uma linha de estoque resumido: até 10 unidades exato, acima disso dois algarismos significativos.</summary>
public sealed record StockLine(int ResourceId, long Quantity, string? ResourceName = null);

/// <summary>Lavoura (<c>CropBatch</c>): estágio visual e fração, célula e área (hectares semeados e aráveis), cultura, fazenda e dono
/// (a oficina na célula da lavoura) e colheita esperada (o grão em pé quando madura; senão semente efetiva × rendimento × clima do
/// ano, a mesma conta do amadurecer).</summary>
public sealed record CropVisual(
    long Id, CellCoord Plot, int ResourceId, string Status, string Stage, double Fraction, bool Thirsty,
    double SownHectares, double ArableHectares, long Standing, string? ResourceName, long? FarmId, long? OwnerId, long ExpectedHarvest);

/// <summary>Animal no escopo Cidade: espécie, célula, energia em dezenas, se carrega doença e de quem é predador. #167: com a vida selvagem
/// ligada, também o porte (décimos do adulto da espécie), se é filhote e o que faz agora (Rest, Sleep, Graze, Hunt, Flee, Fly, Swim, Hide); nulos sem ela. #1427: <see cref="Position"/> é onde ele está nesta hora.</summary>
public sealed record AnimalVisual(
    long Id, string Species, CellCoord Position, int Energy, bool CarriesDisease, string? PredatorOf, double? Size = null, bool? Young = null, string? Activity = null);

/// <summary>Fauna agregada no escopo Mundo: espécie por região, quantos e o centro do bando.</summary>
public sealed record FaunaGroupVisual(string Species, int RegionId, int Count, CellCoord Center);

/// <summary>Espólio no chão (AD-168): onde, de quem era, de que casa, unidades, o recipiente e quem foi buscar ou leva.</summary>
public sealed record LeavingVisual(
    long Id, CellCoord Location, long DeadId, long? HouseholdId, long? HeirHouseholdId, long Tick, long Units,
    long? ItemId, int? DesignId, long? FetcherId, long? CarrierId)
{
    /// <summary>#904: a hora em que caiu do céu; ausente = não veio de lá. Este é mandado também fora do recorte da cidade: a cova se vê de longe.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public long? FellMs { get; init; }
}

/// <summary>Objeto inventado (peça feita de um design): casa dona, quem o leva agora, onde está, se está à venda; forma e material
/// da peça raiz aqui e o resto em <c>/designs/{id}</c>.</summary>
public sealed record ObjectVisual(
    long Id, int DesignId, long HouseholdId, long? HolderId, CellCoord? Location, bool ForSale, long? MarketId,
    string? RootShape, int? RootMaterial, double QualityFraction);

/// <summary>Estação e clima do escopo: mês, índice e chave da estação (quarto do ano), temperatura do lugar (meio grau), região,
/// fator de safra do ano (milésimos, 1000 = médio) e seca.</summary>
public sealed record ScopeClimateVisual(
    int Month, int SeasonIndex, string SeasonKey, double TemperatureC, int RegionId, int CropYearFactorMilli, bool Drought,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    WeatherVisual? Weather = null)
{
    /// <summary>AD-189: o mesmo clima a menos da hora (a temperatura de agora sai da curva do dia que vem junto).</summary>
    public bool SameDayAs(ScopeClimateVisual? other) =>
        other is not null && (Equals(this, other) || (Weather is { } w && w.SameDayAs(other.Weather)
            && Equals(this with { Weather = other.Weather }, other)));

    /// <summary>AD-189: o clima guardado lido na hora do tick: a temperatura e a sensação de agora da curva do dia (o que o cliente faz
    /// quando o delta não traz clima).</summary>
    public ScopeClimateVisual AtTick(long tick) =>
        Weather is { HourlyC: { Count: > 0 } hourly, HourlyFeelsLikeC: { } feels } w && hourly.Count == feels.Count
            && hourly[(int)(tick % hourly.Count)] is var now && feels[(int)(tick % hourly.Count)] is var feel
            && (now != w.TemperatureNowC || feel != w.FeelsLikeC)
            ? this with { Weather = w with { TemperatureNowC = now, FeelsLikeC = feel } }
            : this;
}

/// <summary>AD-180: o tempo do dia no lugar (ausente com o tempo desligado). <c>precipitation</c>: none, rain, snow;
/// <c>intensity</c>: none, light (&lt;2 mm), moderate (&lt;8 mm), heavy; <c>ground</c> (chão de terra): dry, wet, mud, heavy-mud, snow,
/// frozen; temperaturas em °C (meio grau), luz em horas (décimo), nascer e pôr do sol em hora solar.</summary>
public sealed record WeatherVisual(
    string Precipitation, string Intensity, double PrecipitationMm, bool Storm, bool Hail, bool Frost, bool Drought,
    bool HeatWave, bool ColdWave, double WindMs, double TemperatureNowC, double FeelsLikeC, double MinC, double MaxC,
    double DaylightHours, double SunriseHour, double SunsetHour, string Ground, int SnowCm, int GroundWetPm, int OutdoorLostDays,
    int? WindFromDeg = null, FoliageVisual? Foliage = null,
    IReadOnlyList<double>? HourlyC = null, IReadOnlyList<double>? HourlyFeelsLikeC = null, int CloudPm = 0) // #1250: quanto do céu está coberto (0 a 1000)
{
    /// <summary>AD-189: o mesmo tempo, sem a hora (a temperatura e a sensação de agora saem de <see cref="HourlyC"/>): o delta só
    /// reenvia o clima quando isto muda.</summary>
    public bool SameDayAs(WeatherVisual? other) =>
        other is not null && Equals(this with { TemperatureNowC = other.TemperatureNowC, FeelsLikeC = other.FeelsLikeC }, other);
}

/// <summary>AD-189: folhagem das decíduas e do pasto na região: quanto da copa está com folha (0..1), a fase (<c>bare</c>, <c>budding</c>,
/// <c>full</c>, <c>falling</c>) e quanto da copa já mudou de cor no outono (0..1).</summary>
public sealed record FoliageVisual(double Fraction, string Phase, double Turning);

/// <summary>Envolvidos de um evento, lidos do payload do motor. Crime traz autor, vítima, caso e desfecho, sem descrição; violência
/// sexual, doméstica e contra criança vêm com <see cref="RecordOnly"/> (só registro, sem cena). <see cref="Motive"/> (AD-183): o
/// nome que pesou na decisão do motor — <c>xara</c> (socorro do xará, legado ao xará), <c>linhagem</c> (socorro de quem tem o
/// mesmo nome de família), <c>mesmo-nome</c> (namoro recusado), <c>fama-da-linhagem</c> (suspeita), <c>fundador</c> (fundação).</summary>
public sealed record EventInvolved(
    long? SubjectId = null,
    long? OtherId = null,
    long? AuthorId = null,
    long? VictimId = null,
    IReadOnlyList<long>? RelatedIds = null,
    long? HouseholdId = null,
    long? BuildingId = null,
    long? WorkplaceId = null,
    long? CaseId = null,
    long? LeavingId = null,
    int? DesignId = null,
    string? CityId = null,
    long? Amount = null,
    string? Outcome = null,
    bool RecordOnly = false,
    string? Motive = null,
    long? WorkId = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    long? WellId = null);

/// <summary>Planta e andares de um prédio (pura do id, tipo e orientação): guardada por chave para não regerar todo tick.</summary>
/// <summary>#226: <c>GroundWalls</c> são as paredes de fora do térreo (uma por aresta da borda, sem a abertura) e <c>GroundDoors</c> a abertura da porta: a parede
/// não ocupa célula, o cliente desenha onde o motor diz.</summary>
public sealed record BuildingPlan(int Floors, IReadOnlyList<FootprintCell> GroundFootprint,
    IReadOnlyList<LivingWorld.Domain.Cities.Buildings.WallSegment>? GroundWalls = null,
    IReadOnlyList<LivingWorld.Domain.Cities.Buildings.WallSegment>? GroundDoors = null);

/// <summary>Camada <c>Climate</c> (AD-170): estação do mundo e clima por região (temperatura na célula representativa, fator de safra
/// do ano e seca).</summary>
public sealed record ClimateLayerPayload(int Month, int SeasonIndex, string SeasonKey, IReadOnlyList<RegionClimateVisual> Regions);

public sealed record RegionClimateVisual(int RegionId, CellCoord Center, double TemperatureC, int CropYearFactorMilli, bool Drought,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    WeatherVisual? Weather = null);
