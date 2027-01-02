using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#106: todo bloco registrado chega ao motor. Cada amostra põe ou troca um dado só; o mundo carregado com ela precisa ser outro, e a amostra inválida
/// precisa ser recusada. Bloco novo sem amostra falha aqui.</summary>
public class PackBlockCoverageTests
{
    private sealed record Sample(string Value, string Replaces = "", bool Sandbox = false, string? Invalid = null);

    private static readonly Dictionary<string, Sample> Samples = new()
    {
        ["EmergentTrades"] = new("""{"MinPractitioners":3}""", Invalid: """{"MinPractitioners":0}"""),
        ["EmergentNames"] = new("""{"NoWordLossPm":250}""", Invalid: """{"NoWordLossPm":-1}"""),
        ["Lineages"] = new("""{"CrossFertilityPm":0}""", Invalid: """{"MinMembers":1}"""),
        ["Novelty"] = new("""{"Measure":"Parts","MinParts":3}""", Invalid: """{"Measure":"Olho"}"""),
        ["TerrainIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["BiomeIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["ResourceIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["CostWeights"] = new("""{"AltitudeWeight":0.09}""", "\"CostWeights.AltitudeWeight\""),
        ["Emergencies"] = new("""{"Flights":[{"Id":"linha","Name":"Linha","From":[0,10],"To":[60,10],"HeightM":100,"Mps":60,"Hours":[9]}]}""", Invalid: """{"HelpCells":-1}"""),
        ["Neighborhoods"] = new("""{"Areas":[{"Name":"Vila","X":0,"Y":0,"Width":4,"Depth":4,"Patrol":0.5}]}""", Invalid: """{"Areas":[{"Name":""}]}"""),
        ["Transit"] = new("""{"Lines":[{"Id":"linha","Name":"Linha","Toward":"Centro","EmployerType":316,"Vehicle":"bus"}]}""", Invalid: """{"Lines":[{"Id":"linha"}]}"""),
        ["Press"] = new("""{"Outlets":[{"Id":"folha","Name":"Folha","Voice":true}]}""", Invalid: """{"Keep":0}"""),
        ["Fire"] = new("""{"Causes":[{"Id":"fogueira","Kind":"hearth","Rate":0.01,"HeatPm":90}]}"""),
        ["Wildlife"] = new("""{"Enabled":true,"Species":[{"Species":"rabbit","BirthGrams":40,"AdultGrams":1600,"InitialCount":6,"Habitat":{"HomeRangeCells":4},"Look":{"LengthM":0.4}},{"Species":"bicho","InitialCount":2}],"Life":[{"Species":"bicho","HungerDecayPerTick":0.1,"ReproduceEnergyThreshold":60,"ReproduceRadius":4,"ReproduceProbability":0.05,"PredationProbability":0},{"Species":"rabbit","HungerDecayPerTick":0.1,"ReproduceEnergyThreshold":60,"ReproduceRadius":4,"ReproduceProbability":0.05,"PredationProbability":0}],"Looks":[{"Species":["wolf"],"Look":{"Coat":"222222"}}],"Plants":[{"Id":"cacto","Form":"bush","HeightM":1.5}]}""",
            Invalid: """{"Enabled":true,"Plants":[{"Id":"cacto","Form":"nuvem"}]}"""),
        ["Cosmos"] = new("""{"UniverseId":"teste","Systems":[{"Id":"vizinha","Name":"Vizinha","PositionLy":[4,0,0]}]}"""),
        ["Arcana"] = new("""{"Enabled":true}""", Invalid: """{"Names":"meu"}"""),
        ["Presence"] = new("""{"Water":{"MaxWalkHours":5}}"""),
        ["Dearth"] = new("""{"Kitchen":{"MealsPerMouth":3},"Theft":{}}"""),
        ["CultureValues"] = new("""{"Axes":[{"Id":"apego"}],"Cultures":[{"Culture":1,"Values":{"apego":70}}],"Effects":[{"Target":"belief.possession","Axis":"apego","Weight":0.1}],"Experiences":[]}"""),
        ["PoolLife"] = new("""{"Families":{"ChildMaxAge":19},"Memories":{"MinAgeYears":9}}"""),
        ["TownHistory"] = new("""{"Events":[{"Milestone":"founded","Weight":0.8}]}""", "\"TownHistory.Events/founded\""),
        ["Multiverse"] = new("""{"AbandonDays":7,"Travel":{"DriftDays":3},"Artifacts":[{"ResourceId":1,"Consumed":true}],"Passages":[{"Id":"p","Resources":[1],"Prepare":{"Ms":2000,"Breaks":{"Energy":{}}},"Open":{"Breaks":{"Energy":{}}}}],"Incursions":{"Causes":[{"Id":"sino","Name":"O sino partido","Kind":"Order","Force":0.4}],"Relief":{"StudyMax":0.5}}}"""),
        ["ProfessionIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["CultureIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["LocationTypeIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["LifeTableBrackets"] = new("""[{"MinAgeYears":0,"MaxAgeYears":89,"BaseAnnualMortality":0.02}]""", "\"LifeTableBrackets\""),
        ["MaxLongevityYears"] = new("89", "\"MaxLongevityYears\""),
        ["FertilityMinAge"] = new("17", "\"FertilityMinAge\""),
        ["FertilityMaxAge"] = new("44", "\"FertilityMaxAge\""),
        ["AnnualConceptionChance"] = new("0.3", "\"AnnualConceptionChance\""),
        ["GestationDays"] = new("280", "\"GestationDays\""),
        ["ConditionalInitialMortality"] = new("false", "\"ConditionalInitialMortality\""),
        ["Reproduction"] = new(System.Text.Json.JsonSerializer.Serialize(LivingWorld.Domain.Population.Body.ReproductionRules.Default with { TwinRate = 0.5 })),
        ["TradeMinAgeYears"] = new("11"),
        ["HungerDecayPerHour"] = new("2.5", "\"HungerDecayPerHour\""),
        ["ThirstDecayPerHour"] = new("2.5", "\"ThirstDecayPerHour\""),
        ["SleepDecayPerHour"] = new("2.5", "\"SleepDecayPerHour\""),
        ["SocialDecayPerHour"] = new("2.5", "\"SocialDecayPerHour\""),
        ["UrgencyThreshold"] = new("71", "\"UrgencyThreshold\""),
        ["HysteresisEnabled"] = new("false", "\"HysteresisEnabled\""),
        ["ContinuityBonus"] = new("6", "\"ContinuityBonus\""),
        ["HomelessSleepEfficiency"] = new("0.6", "\"HomelessSleepEfficiency\""),
        ["StarvationSurvivalHours"] = new("900"),
        ["SeekCompanyMaxCells"] = new("36"),
        ["MealTimeDeficit"] = new("36"),
        ["SleepRecoverPerHour"] = new("9"),
        ["SleepHungerFactor"] = new("0.4"),
        ["SleepThirstFactor"] = new("0.4"),
        ["SleepNightHours"] = new("[[0,0],[100,9]]", "\"SleepNightHours\"", Sandbox: true),
        ["RestPlaces"] = new("""{"Bed":0.9}"""),
        ["MaxDurationHours"] = new("""{"Eat":1}""", "\"MaxDurationHours.Eat\""),
        ["Rhythm"] = new("""{"Shifts":[{"LocationTypeId":91,"ProfessionId":91,"FromSunrise":false,"StartHour":9,"Hours":6,"FlexHours":1,"RestWeekdays":[],"Season":{"DaylightShare":0.5,"MinHours":5,"MaxHours":9}}],"Calendar":{"Days":[{"Id":"romaria","Name":"Romaria","DaysOfMonth":[3],"Month":5,"Square":100}]}}"""),
        ["NeedCatalog"] = new("""{"Needs":[{"Id":"devocao","DecayPerHour":0.5,"Low":40,"SatisfiedBy":[{"Place":"Square","PerHour":10}],"Places":{"Square":50}}]}"""), // #147
        ["SelfCare"] = new("""{"MealMinutes":45}"""), // #1390
        ["Aspirations"] = new("""{"Types":[{"Id":"peregrino","Name":"Conhecer o mundo","Goal":"Move","Traits":{"Openness":0.5}}]}"""), // #148
        ["DefaultAction"] = new("\"Socialize\"", "\"DefaultAction\""),
        ["RoutineSlots"] = new("""[{"Stage":"Adult","HourStart":9,"HourEnd":11,"Action":"Socialize"}]""", "\"RoutineSlots\""),
        ["EconomyEnabled"] = new("false", "\"EconomyEnabled\""),
        ["FoodResourceId"] = new("3", "\"FoodResourceId\""),
        ["WaterResourceId"] = new("3", "\"WaterResourceId\""),
        ["PriceSensitivity"] = new("0.3", "\"PriceSensitivity\""),
        ["SpoilagePerDayByResource"] = new("""{"2":0.02}"""),
        ["WageByProfession"] = new("""{"91":80}"""),
        ["PriceFloor"] = new("""{"91":2}"""),
        ["PriceCeiling"] = new("""{"91":20}"""),
        ["DemandBaselinePerNpc"] = new("""{"91":0.1}"""),
        ["WageTaxRate"] = new("0.1", "\"WageTaxRate\""),
        ["SurplusDrawShare"] = new("0.5", "\"SurplusDrawShare\""),
        ["PresenceNeedsWork"] = new("true"),
        ["InitialPantryPerMember"] = new("7"),
        ["InitialWalletPerNpc"] = new("77"),
        ["Venture"] = new("""{"LocationTypeIds":[1]}"""),
        ["Credit"] = new("""{"Enabled":true,"HiringPayrollMonths":2}"""),
        ["Circulation"] = new("""{"CityPurse":{"ShareOutPerMonth":0.2}}""", "\"Circulation.CityPurse.ShareOutPerMonth\""),
        ["Recipes"] = new("""{"91":{"Inputs":{},"Outputs":{"91":3},"RequiresCellResource":null,"MaxWorkersPerCycle":2}}"""),
        ["MarketLocationTypeIds"] = new("[91]", Invalid: "[\"x\"]"),
        ["CraftLocationTypeIds"] = new("[4]", Invalid: "[\"x\"]"),
        ["LocationTypeByProfession"] = new("""{"91":4}"""),
        ["CitiesEnabled"] = new("false", "\"CitiesEnabled\""),
        ["OrganizationTicks"] = new("2", "\"OrganizationTicks\""),
        ["AbsorptionRingCells"] = new("4"),
        ["MigrationOpeningWaitDays"] = new("20"),
        ["CityLayout"] = new("""{"MaxStreetCells":41}""", "\"CityLayout.MaxStreetCells\""),
        ["BuildingRecipes"] = new("""{"91":{"Inputs":{"3":5},"TicksToBuild":10,"HousingCapacityProvided":2}}"""),
        ["Dynamics"] = new("""{"ProfessionBiases":[{"ProfessionId":1,"Weight":3.0}]}""", "\"Dynamics.ProfessionBiases/1\""),
        ["Resources"] = new("""[{"Id":91,"Preparation":"Prepared","Edible":true}]"""),
        ["ProcessRecipes"] = new("""[{"Kind":"CollectWater","OutputResourceId":91,"OutputQuantity":2,"DurationTicks":3}]"""),
        ["Extraordinary"] = new("""{"Enabled":true,"Descriptors":[{"Id":"brisa","Source":"dom","Effects":["npc.thirst:-20"],"Mode":"Active","Reliability":"Guaranteed"}]}"""),
        ["PowerMaker"] = new("""{"Matters":[{"Id":"vidro","Name":"Vidro","Of":"de vidro","Type":"corte","Colors":["cfe8ff","8fb7d9","ffffff"],"Noise":0.1,"Light":1.5,"Intensity":1.6,"Sound":{"baseHz":900}}],"Cards":[{"Id":"estilhacar","Name":"Estilhaçar","Description":"Lança cacos que cortam.","Icon":"projectile","Effects":["combat.projectile:{materia}:31:{alcance}:9"],"Mode":"Active","Matter":"vidro","Call":"Caco","Price":4,"Cast":{"DurationMs":500},"Camera":{"shake":0.1},"Shapes":[{"Id":"caco","Name":"Caco","Kind":"projectile","Width":0.2,"Scale":1.2}],"Controls":[{"Id":"alcance","Name":"Alcance","Min":2,"Max":20,"Step":1,"Start":8,"Unit":"m","Measure":"distancia"}]}],"Sources":["um espelho partido"]}""", Invalid: """{"Cards":[{"Id":"atirar"}]}"""), // #1440
        ["Paving"] = new("""{"Enabled":true,"MinSkill":77}"""),
        ["Ontogeny"] = new("""{"Enabled":false}"""),
        ["Appearance"] = new("""{"Heritability":0.5}"""),
        ["Naming"] = new("""{"Cultures":[{"Culture":1,"Lineage":"Matrilineal"}]}"""),
        ["Known"] = new("""[{"Category":"paving","Axes":[6,6,4]}]"""),
        ["DayLabour"] = new("""{}"""),
        ["InitialCoin"] = new("""{"HomeSpread":0.4}"""),
        ["Reactive"] = new("""{}"""),
        ["Tenure"] = new("""{}"""),
        ["HouseholdCare"] = new("""{"ConfinementDays":77}"""),
        ["Marriage"] = new("""{"Common":{"UsualAgeWomen":19}}""", "\"Marriage.Common.UsualAgeWomen\""),
        ["Kin"] = new("""{"ServeFromAge":10}"""),
        ["SmallChild"] = new("""{"UntilAgeYears":4}"""),
        ["Engagement"] = new("""{"LoyaltyWeight":0.4}"""),
        ["Disease"] = new("""{"Enabled":true,"Diseases":[{"Id":91,"ContagionPerContactDay":0.2,"Lethality":0.1,"DurationDays":5,"ImmunityDays":10}]}"""),
        ["Climate"] = new("""{"Enabled":true,"Weather":{"Planet":{"DayHours":30}}}"""),
        ["Theft"] = new("""{"Enabled":false}"""),
        ["Rules"] = new("""{"Family":{"DecayPerDay":0.2}}"""),
        ["Invention"] = new("""{"Enabled":false,"Cargo":{},"Haul":{},"Air":{}}""", "\"Invention.Cargo\",\"Invention.Haul\",\"Invention.Air\""),
        ["Crime"] = new("""{"Court":{"JailDaysMin":2}}"""),
        ["Brain"] = new("""{"Enabled":false}"""),
        ["NaturalWater"] = new("""{"Enabled":false}"""),
        ["CropYear"] = new("""{"Enabled":false}"""),
        ["Family"] = new("""{"MaternalDeathRisk":0.03}"""),
        ["Unions"] = new("""{"WidowMourningMonths":5}"""),
        ["Players"] = new("""{"DeclareDeadAfterDays":99}"""),
        ["Presentation"] = new("""{"effects":[{"id":"brilho","kind":"aura","colors":["ffcc00"]}]}"""),
        ["Objects"] = new("""[{"id":"banco-pequeno","category":"seat","shape":[{"shape":"box","size":[0.4,0.4,0.4],"color":"8a6a43"}]}]""", Sandbox: true),
        ["Furnishings"] = new("""{"default":["chair"]}""", Sandbox: true),
        ["FurnishingsLeftOut"] = new("""{"-1":{"bathtub":"não coube"}}""", "\"FurnishingsLeftOut.-1.bathtub\"", Sandbox: true),
        ["FamilyBeds"] = new("""{"3":{"object":"bed","max":2}}""", Sandbox: true),
        ["FurnishingSwaps"] = new("""{"bigpainting":["painting"]}""", Sandbox: true, Invalid: """{"bigpainting":["nada-disto"]}"""),
        ["HomesBySize"] = new("""[{"id":"sala-larga","has":["sala"],"fromCells":900,"furniture":["plant"]}]""", Sandbox: true),
        ["Organizations"] = new("""{"Types":[{"Id":"confraria","Name":"Confraria","FoundingMembers":3,"FoundingTrust":70,"MinMembers":2,"AdmissionTrust":30,"JoinPerMonth":0.1,"Succession":"trusted"}]}""", Invalid: """{"Types":[{"Id":"x","FoundingMembers":1,"MinMembers":3}]}"""),
        ["Railways"] = new("""{"Lines":[{"Id":"linha","Name":"Linha","Path":[[0,10],[60,10]],"Stops":[{"Name":"A","At":[2,11]},{"Name":"B","At":[58,11]}]}]}""", Invalid: """{"StayHours":-1}"""),
        ["Rooms"] = new("""{"kinds":[{"id":"adega","weight":0.2}]}""", Sandbox: true),
        ["Needs"] = new("""[{"id":"calma","name":"Calma","start":80,"decayPerHour":1,"urgentBelow":20}]""", Sandbox: true),
        ["NeedStartJitter"] = new("""{"hunger":3}""", "\"NeedStartJitter.hunger\"", Sandbox: true),
        ["NeedStartCurve"] = new("""{"hunger":[[0,50],[12,90]]}""", "\"NeedStartCurve.hunger\"", Sandbox: true),
        ["NeedCritical"] = new("""{"retryMin":9}""", "\"NeedCritical.retryMin\"", Sandbox: true),
        ["AutoLight"] = new("""{"holdMin":60}""", "\"AutoLight.holdMin\"", Sandbox: true),
        ["DayPlan"] = new("""{"jitterMin":20}""", "\"DayPlan.jitterMin\"", Sandbox: true),
        ["Symptoms"] = new("""{"defs":[{"id":"tontura","name":"Tontura"}]}""", Sandbox: true),
        ["Clothes"] = new("""{"kinds":[{"id":"gala","name":"Roupa de gala","cleanHours":10,"keep":1,"color":"303050"}]}""", Sandbox: true),
        ["Social"] = new("""{"categories":[{"id":"canto","name":"Canto"}]}""", Sandbox: true),
        ["Moods"] = new("""{"rules":{"wishSlots":2}}""", "\"Moods.rules.wishSlots\"", Sandbox: true),
        ["Careers"] = new("""{"rules":{"graceHours":2}}""", "\"Careers.rules.graceHours\"", Sandbox: true),
        ["Home"] = new("""{"paints":[{"id":"ambar","name":"Âmbar","color":"d9a441","kind":"wall"}]}""", Sandbox: true),
        ["Spoilage"] = new("""{"eatFirst":2}""", "\"Spoilage.eatFirst\"", Sandbox: true),
        ["Shopping"] = new("""{"groceries":{"perMemberPerDay":4}}""", "\"Shopping.groceries.perMemberPerDay\"", Sandbox: true),
        ["Faith"] = new("""{"base":77}""", "\"Faith.base\"", Sandbox: true), // #305
        ["Phone"] = new("""{"messages":[{"id":"parabens","label":"Dar parabéns","text":"Parabéns, {target}!","accept":{"base":90},"effects":{"actor":{},"target":{"affection":1}},"refused":{"actor":{},"target":{}},"yes":["Valeu!"],"no":["Hum."],"cooldownMin":60}]}""", Sandbox: true), // #1366
        ["Making"] = new("""{"wish":{"chance":9}}""", "\"Making.wish.chance\"", Sandbox: true),
        ["Illness"] = new("""{"carerFactor":3}""", "\"Illness.carerFactor\"", Sandbox: true),
        ["Pregnancy"] = new("""{"weekOffset":3}""", "\"Pregnancy.weekOffset\"", Sandbox: true),
        ["Wear"] = new("""{"items":[{"object":"shower","name":"a resistência do chuveiro","uses":["shower"],"lifeHours":40,"wornAt":1,"startAge":1,"breakPerHour":0.05,"broken":{"slow":0.5,"moment":"cold-shower"},"repair":{"hours":18,"cost":8,"to":0}}]}""", "\"Wear.items/shower\"", Sandbox: true),
        ["Repair"] = new("""{"slackMin":20}""", "\"Repair.slackMin\"", Sandbox: true),
    };

    static PackBlockCoverageTests()
    {
        foreach (var id in new[] { "FoodShortageThreshold", "HousingShortageThreshold", "SecurityShortageThreshold", "EmigrationRatePerDeficitUnit", "MigrationEmploymentWeight",
            "MigrationFoodWeight", "MigrationSecurityWeight", "MigrationFamilyTiesWeight", "FoundingConcentrationThreshold", "FoundingResourceThreshold", "FoundingRouteThreshold",
            "FoundingDefensibilityThreshold", "FoundingLeadershipThreshold" })
            Samples[id] = new("0.2", $"\"{id}\"");
    }

    /// <summary>O que só dá nome ou desenho e nenhum sistema lê: chega ao cenário validado, não ao estado do motor.</summary>
    private static readonly string[] NotInWorldHash = ["Descriptors", "Presentation", "PowerMaker"];

    public static TheoryData<string> Blocks() => [.. PackBlockRegistry.Default.Blocks.Select(b => b.Id).Where(id => id != "Descriptors")];

    [Theory]
    [MemberData(nameof(Blocks))]
    public void Every_block_reaches_the_world_and_refuses_a_broken_value(string id)
    {
        Assert.True(Samples.TryGetValue(id, out var sample), $"o bloco '{id}' não tem amostra em {nameof(Samples)}");
        var scenario = ScenarioFor(id);
        var pack = PackFixtures.Pack("amostra", $$"""{"{{id}}":{{sample!.Value}}}""", sample.Replaces);

        var world = PackFixtures.World(scenario, pack).World;
        if (!NotInWorldHash.Contains(id))
            Assert.NotEqual(WorldSnapshot.CanonicalHash(PackFixtures.World(scenario).World), WorldSnapshot.CanonicalHash(world));

        var broken = PackFixtures.Pack("quebrado", $$"""{"{{id}}":{{sample.Invalid ?? "[[{}]]"}}}""", sample.Invalid is null && PackBlockRegistry.Default.Find(id)!.Shape.Replaceable ? $"\"{id}\"" : "");
        var error = PackFixtures.Refusal(scenario, broken);
        Assert.StartsWith("pacote 'quebrado': ", error);
        Assert.Contains(id, error);
    }

    /// <summary>Um campo escrito errado nunca é ignorado calado: em cada objeto de cada amostra, um campo que o motor não lê é recusado com o nome dele.</summary>
    [Theory]
    [MemberData(nameof(Blocks))]
    public void A_field_the_engine_does_not_read_is_refused_anywhere_in_the_block(string id)
    {
        var sample = Samples[id];
        var scenario = ScenarioFor(id);
        int objects = Objects(JsonNode.Parse(sample.Value)!).Count();
        for (int i = 0; i < objects; i++)
        {
            var value = JsonNode.Parse(sample.Value)!;
            Objects(value).ElementAt(i)["campoErrado"] = 1;
            var pack = PackFixtures.Pack("errado", $$"""{"{{id}}":{{value.ToJsonString()}}}""", sample.Replaces);
            var error = PackFixtures.Refusal(scenario, pack);
            Assert.StartsWith($"pacote 'errado': blocks.{id}", error);
            if (!TablesById.Contains(id)) Assert.Contains("campoErrado", error);
        }
    }

    /// <summary>#175: a tecnologia por eixos saiu; quem ainda escreve o bloco dela é mandado para o que ficou no lugar.</summary>
    [Fact]
    public void The_old_technology_block_is_refused_and_points_to_paving() =>
        Assert.Contains("use Paving", Assert.ThrowsAny<Exception>(() => PackFixtures.Pack("antigo", """{"Emergence":{"Enabled":true}}""")).Message);

    /// <summary>O bloco opcional da invenção chega ao mundo por pacote, sem ter de escrever <c>Enabled</c>, e o campo errado dentro dele é recusado com o caminho.</summary>
    [Fact]
    public void A_pack_brings_the_optional_chemistry_of_invention()
    {
        var world = PackFixtures.World(PackFixtures.Village, PackFixtures.Pack("amostra", """{"Invention":{"Chemistry":{}}}""")).World;
        Assert.NotNull(world.InventionRules!.Chemistry);
        var error = PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("errado", """{"Invention":{"Chemistry":{"campoErrado":1}}}"""));
        Assert.StartsWith("pacote 'errado': ", error);
        Assert.Contains("Invention.Chemistry", error);
        Assert.Contains("campoErrado", error);
    }

    [Fact]
    public void A_pack_brings_the_optional_signals_of_invention()
    {
        var world = PackFixtures.World(PackFixtures.Village, PackFixtures.Pack("amostra", """{"Invention":{"Signals":{}}}""")).World;
        Assert.NotNull(world.InventionRules!.Signals);
        var error = PackFixtures.Refusal(PackFixtures.Village, PackFixtures.Pack("errado", """{"Invention":{"Signals":{"campoErrado":1}}}"""));
        Assert.StartsWith("pacote 'errado': ", error);
        Assert.Contains("Invention.Signals", error);
        Assert.Contains("campoErrado", error);
    }

    /// <summary>Tabelas de id para número: o erro do cenário já recusa a chave que não é id, citando a tabela.</summary>
    private static readonly string[] TablesById = ["SpoilagePerDayByResource", "WageByProfession", "PriceFloor", "PriceCeiling", "DemandBaselinePerNpc",
        "LocationTypeByProfession", "Recipes", "BuildingRecipes"];

    private static string ScenarioFor(string id) => Samples[id].Sandbox ? PackFixtures.Sandbox
        : id == "RoutineSlots" ? PackFixtures.Edit(PackFixtures.Village, r => { r.Remove("Rhythm"); r["RoutineSlots"] = new JsonArray(); }) // a grade de horas só vale sem Rhythm
        : id == "Arcana" ? WithSpells.Value // o mundo mágico precisa de feitiços e escolas
        : PackFixtures.Village;

    private static readonly Lazy<string> WithSpells = new(() => WorldPackMerger.Apply(PackFixtures.Village,
        [WorldPack.Parse(PackFixtures.Edit(PackFixtures.Read("packs", "varinha-e-vassoura", "pack.json"), r => r["blocks"]!.AsObject().Remove("Arcana"))).Value!]).Value!.Json);

    /// <summary>A vila, o sandbox e, #183, todo período que se declara inteiro (<c>Epoch</c>): cada campo que uma época escreve tem de ter leitor.</summary>
    public static TheoryData<string> ShippedScenarios() => ["default.json", "periods/sandbox-casal.json",
        .. Directory.GetFiles(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods"), "*.json").Order(StringComparer.Ordinal)
            .Where(f => Epochs.Declared(JsonNode.Parse(File.ReadAllText(f)))).Select(f => "periods/" + Path.GetFileName(f))];

    /// <summary>O contrário do teste acima: nada do que os cenários do jogo escrevem é tomado por campo desconhecido quando vem num pacote.</summary>
    [Theory]
    [MemberData(nameof(ShippedScenarios))]
    [Trait("Speed", "Slow")]
    public void Every_field_the_shipped_scenarios_write_is_accepted_from_a_pack(string file)
    {
        var root = JsonNode.Parse(PackFixtures.Read(file.Split('/')))!.AsObject();
        root.Remove(Epochs.Key); // o bloco de um pacote entra um a um; a época inteira é conferida na carga
        Assert.True(LivingWorld.Simulation.Objects.HomeLifeLoader.Extend(root).IsSuccess);
        root.Remove("Presentation"); // o nome, o texto e o guarda-roupa do menu são do cenário; efeitos e formas têm os testes deles
        var refused = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.ForEach(root.Select(p => p.Key).Where(k => PackBlockRegistry.Default.Find(k) is not null), new ParallelOptions { MaxDegreeOfParallelism = 4 }, id =>
        {
            bool replaceable = PackBlockRegistry.Default.Find(id)!.Shape.Replaceable;
            var bare = PackFixtures.Edit(root.ToJsonString(), r => { if (!replaceable) { r.Remove(id); r.Remove("FurnishingsLeftOut"); } }); // sem os móveis, o que ficou de fora deles não vale
            var merged = WorldPackMerger.Apply(bare, [PackFixtures.Pack("igual", $$"""{"{{id}}":{{root[id]!.ToJsonString()}}}""", replaceable ? $"\"{id}\"" : "")],
                null, trustScenario: false, CancellationToken.None); // cada campo provado, mesmo o que o cenário já escreve
            if (!merged.IsSuccess) refused.Add(merged.Error!);
        });
        Assert.Empty(refused);
    }

    /// <summary>O teto da conferência não atrapalha dado bom: o cenário inteiro do jogo, num pacote só, passa. Com 800 mil letras de comentário a mais, cada tentativa
    /// fica cara e a conta para no teto, em vez de seguir.</summary>
    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 800_000)] // com 900 mil o pacote já passava, por poucas letras, do limite de tamanho, e a recusa era a outra
    [Trait("Speed", "Slow")]
    public void A_whole_shipped_scenario_fits_in_one_pack_and_the_check_has_a_ceiling(bool sandbox, int comment)
    {
        var root = JsonNode.Parse(sandbox ? PackFixtures.Sandbox : PackFixtures.Village)!.AsObject();
        Assert.True(LivingWorld.Simulation.Objects.HomeLifeLoader.Extend(root).IsSuccess);
        var blocks = new JsonObject(root.Where(p => p.Key != "Presentation" && PackBlockRegistry.Default.Find(p.Key) is { Shape.Replaceable: true }).Select(p => KeyValuePair.Create(p.Key, p.Value?.DeepClone())));

        if (comment > 0) blocks["Social"]!["_nota"] = new string('n', comment);
        var pack = PackFixtures.Pack("tudo", blocks.ToJsonString(), string.Join(",", blocks.Select(b => $"\"{b.Key}\"")));

        if (comment > 0) Assert.Contains("são grandes demais para conferir", PackFixtures.Refusal(root.ToJsonString(), pack));
        else Assert.True(JsonNode.DeepEquals(root, PackFixtures.Merged(root.ToJsonString(), pack)));
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? node) => node switch
    {
        JsonObject o => o.SelectMany(p => Objects(p.Value)).Prepend(o),
        JsonArray list => list.SelectMany(Objects),
        _ => [],
    };

    [Fact]
    public void Every_scenario_key_is_either_open_to_packs_or_closed_with_a_reason()
    {
        var root = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var keys = Directory.GetFiles(root, "*.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}packs{Path.DirectorySeparatorChar}"))
            .SelectMany(f => JsonNode.Parse(File.ReadAllText(f))!.AsObject().Select(p => p.Key)).Where(k => k[0] != '_').Distinct().ToList();

        Assert.DoesNotContain(keys, k => PackBlockRegistry.Default.Find(k) is null != ScenarioPackBlocks.NotForPacks.ContainsKey(k));
    }
}
