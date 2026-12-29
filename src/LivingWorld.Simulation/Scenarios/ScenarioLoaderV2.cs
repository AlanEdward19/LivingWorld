using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy;
using LivingWorld.Simulation.Extraordinary.Culture;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>Monta um mundo completo a partir de um <c>periodDefinition</c> via
/// <see cref="PeriodDefinitionValidator"/> — mapa, população, comportamento, economia, cidades e
/// vieses/regras de transformação vêm todos do mesmo período, nenhum cai em default hardcoded
/// quando o campo está presente no JSON. Único loader de cenário do projeto — todo cenário em
/// <c>scenarios/*.json</c> (incluindo <c>default.json</c>/<c>test-scifi.json</c>) declara os
/// blocos Economy/Cities/Dynamics e passa por aqui.</summary>
public static class ScenarioLoaderV2
{
    internal static readonly System.Text.Json.JsonSerializerOptions PlayersJson = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
    };

    private static System.Text.Json.Nodes.JsonNode? Named(System.Text.Json.Nodes.JsonNode? node, string key) => // o bloco Players não distingue maiúsculas
        (node as System.Text.Json.Nodes.JsonObject)?.FirstOrDefault(p => string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    /// <param name="progress">AD-175: avisado com cada etapa de <see cref="ScenarioLoadStages"/> ao começá-la; só informa
    /// (a tela de carregamento do cliente), não muda nada no mundo nem na ordem do que é montado.</param>
    /// <param name="names">#732: recebe os nomes que o cenário declara e diz quais o mundo guarda (os que o período dele não tem). Nulo: não guarda nenhum.</param>
    /// <param name="shared">As crônicas e as conversas que quem hospeda o mundo lê; sem elas, o relógio usa instâncias só dele.</param>
    public static Result<(WorldState World, WorldClock Clock)> LoadWorld(
        string json, int maxIterationsPerTick = 1000, Action<string>? progress = null,
        Func<PeriodCatalog, LivingWorld.Domain.Naming.WorldNames?>? names = null, HostedSystems? shared = null) =>
        Load(json, maxIterationsPerTick, progress, stopAfterWorkplaces: false, names, shared);

    /// <summary>#539 (AD-390): a planta do Novo mundo: o mapa, as cidades e os locais de trabalho autorados postos pelo MESMO
    /// <see cref="WorkplacePlacer"/> e na mesma ordem da criação (antes das casas), sem famílias, economia nem relógio. O ponto
    /// autorado é só o pedido: duas forjas pedidas no mesmo ponto saem em lotes diferentes, e a planta mostra onde ficam de verdade.
    /// Só leitura (o mundo devolvido é descartável: não vai ao <c>WorldHost</c>).</summary>
    public static Result<WorldState> LoadPlan(string json)
    {
        var loaded = Load(json, 1000, null, stopAfterWorkplaces: true);
        return loaded.IsSuccess ? Result<WorldState>.Ok(loaded.Value.World) : Result<WorldState>.Fail(loaded.Error!);
    }

    private static Result<(WorldState World, WorldClock Clock)> Load(
        string json, int maxIterationsPerTick, Action<string>? progress, bool stopAfterWorkplaces,
        Func<PeriodCatalog, LivingWorld.Domain.Naming.WorldNames?>? names = null, HostedSystems? shared = null)
    {
        progress?.Invoke(ScenarioLoadStages.Terrain);
        if (LivingWorld.Simulation.Packs.PeriodPacks.NotApplied(json) is { } packs) return Result<(WorldState, WorldClock)>.Fail(packs); // #812
        var definitionResult = PeriodDefinitionValidator.Validate(json);
        if (!definitionResult.IsSuccess)
            return Result<(WorldState, WorldClock)>.Fail(definitionResult.Error!);

        var definition = definitionResult.Value!;
        var population = definition.Population;

        // Viés declarado em Dynamics.ProfessionBiases vira peso real de sorteio
        // (PopulationCatalog.RollProfession). Peso 1.0 é o valor implícito de quem não está no
        // dicionário, então só pesos != 1.0 entram: viés só de rótulo (Name) deixa o catálogo
        // original passar sem cópia e o hash do mundo igual ao de um período sem Dynamics.
        var weights = definition.Dynamics.ProfessionBiases
            .Where(b => b.Weight != 1.0)
            .ToDictionary(b => b.ProfessionId, b => b.Weight);
        var catalog = weights.Count == 0
            ? population.Catalog
            : population.Catalog with { ProfessionWeights = weights };
        // #646 (AD-414): o traje de cada ofício, quando o período o declara, veste quem o criador monta sem escolher traje
        var outfits = definition.Dynamics.ProfessionBiases
            .Where(b => b.Outfit is not null)
            .ToDictionary(b => b.ProfessionId, b => b.Outfit!.Value);
        if (outfits.Count > 0) catalog = catalog with { ProfessionOutfits = outfits };

        // Post-ship fix (bug real, "mesma seed, mundo diferente"): usava InitialMapForPopulation
        // pra silenciosamente REGERAR o mapa inteiro num tamanho maior sempre que a população
        // autorada não garantia espaço de sobra pra cada household+workplace (mesmo num mapa
        // 10x10 default com população modesta). MapGenerator consome um WorldRng(seed) sequencial
        // célula a célula -- mudar width/height pra mesma seed produz um terreno totalmente
        // diferente em toda célula, não só nas bordas novas, então a cidade autorada pelo usuário
        // acabava sobre um terreno que ele nunca viu/escolheu. O mapa autorado (definition.Map)
        // agora é usado exatamente como veio do JSON; escassez de espaço é responsabilidade do
        // placement (BuildingPlacementResolver/OverflowPlacer), que já resolve isso sem regerar
        // nada (célula livre nos bounds, senão anel de overflow, senão recusa/decline).
        // AD-183: costume de nome declarado (bloco opcional Naming); ausente = o sorteio por cultura
        var familyRules = LivingWorld.Simulation.Population.Naming.NamingScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        if (!familyRules.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(familyRules.Error!);
        familyRules = LivingWorld.Simulation.Population.Family.SmallChildScenarioBlock.Apply(json, familyRules.Value!); // #201: a criança pequena e quem cuida dela
        if (!familyRules.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(familyRules.Error!);
        familyRules = LivingWorld.Simulation.Population.Family.MarriageScenarioBlock.Apply(json, familyRules.Value!); // #192: costume do casamento, só o que o cenário declara
        if (!familyRules.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(familyRules.Error!);
        familyRules = LivingWorld.Simulation.Population.Family.KinScenarioBlock.Apply(json, familyRules.Value!); // #173: criação e parentesco
        if (!familyRules.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(familyRules.Error!);
        familyRules = LivingWorld.Simulation.Population.Family.EngagementScenarioBlock.Apply(json, familyRules.Value!); // #1186: a paciência dos noivos
        if (!familyRules.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(familyRules.Error!);
        var presence = LivingWorld.Simulation.Population.Presence.PresenceScenarioBlock.Read(json);
        if (!presence.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(presence.Error!);
        familyRules = LivingWorld.Simulation.Population.Family.HouseholdCareScenarioBlock.Apply(json, familyRules.Value!); // #151
        if (!familyRules.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(familyRules.Error!);
        // #309: o planeta declarado (Climate.Weather.Planet) impõe o calendário (dia solar, lunações no ano); sem planeta, o de sempre
        // (que é o que o planeta padrão impõe: 24 h, 12 meses de 30 dias)
        var calendar = definition.Climate?.Weather?.Planet is { } planet
            ? LivingWorld.Domain.Astronomy.PlanetAstronomy.Calendar(planet) : ScenarioRunner.DefaultCalendar;
        var week = WeekCheck(calendar, definition.Behavior.ActionCatalog.Rhythm, definition.Objects?.Careers);
        if (week is not null) return Result<(WorldState, WorldClock)>.Fail(week);
        var dearth = LivingWorld.Simulation.Economy.Relief.DearthScenarioBlock.Read(json);
        if (!dearth.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(dearth.Error!);
        // #189: lenha, roupa de inverno e luz da casa; bloco opcional Hearth, ausente = o mundo de antes
        var hearth = definition.Hearth;
        var actions = definition.Behavior.ActionCatalog;
        var economyRules = definition.Economy.Rules;
        var economyCatalog = definition.Economy.Catalog;
        if (hearth is not null)
        {
            catalog = LivingWorld.Simulation.Hearth.HearthSetup.Extend(catalog, hearth);
            actions = LivingWorld.Simulation.Hearth.HearthSetup.Extend(actions, hearth);
            economyRules = LivingWorld.Simulation.Hearth.HearthSetup.Extend(economyRules, hearth);
            economyCatalog = LivingWorld.Simulation.Hearth.HearthSetup.Extend(economyCatalog, hearth);
        }
        // #311: com atmosfera no planeta, a climatologia da cidade é a do lugar dela no globo; sem, a escrita no cenário. A planta (LoadPlan)
        // não roda o tempo: não paga por ela
        var writtenWeather = System.Text.Json.Nodes.JsonNode.Parse(json)?["Climate"]?["Weather"] as System.Text.Json.Nodes.JsonObject;
        // #688 (ADR-0067): o universo do mundo; bloco opcional Cosmos, ausente = desligado. A estrela e o corpo dele dão a luz e o ar do clima (#311)
        var cosmos = LivingWorld.Simulation.Cosmos.CosmosScenarioBlock.Load(json);
        if (!cosmos.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(cosmos.Error!);
        var litClimate = LivingWorld.Simulation.Cosmos.CosmosClimate.Apply(definition.Climate, cosmos.Value, definition.Map.Seed, calendar,
            writtenWeather?["Planet"]?["Atmosphere"] as System.Text.Json.Nodes.JsonObject);
        if (!litClimate.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(litClimate.Error!);
        var climateRules = stopAfterWorkplaces ? litClimate.Value
            : LivingWorld.Simulation.Climate.WorldPlace.Settled(LivingWorld.Simulation.Climate.CityClimatology.Apply(litClimate.Value, definition.Map.Seed, calendar, writtenWeather),
                cosmos.Value is not null, definition.Map.Seed);
        if (!stopAfterWorkplaces) LivingWorld.Simulation.Climate.ScenarioPlanet.Release();
        var townHistory = LivingWorld.Simulation.History.Towns.TownHistoryScenarioBlock.Read(json);
        if (!townHistory.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(townHistory.Error!);
        var world = new WorldState(
            calendar, definition.Map.Seed, definition.Map,
            catalog, population.Rules,
            definition.Behavior.NeedsRules, actions,
            ScenarioRunner.DefaultLifeStageRules,
            economyRules: economyRules, economyCatalog: economyCatalog,
            // Mesmos padrões de ScenarioRunner.Create (#112 D): sem eles o mundo carregado por JSON caía em FamilyRules.Disabled
            // (sem risco de parto nem pisos de concepção), PerfRules.Default implícito e ecologia vazia.
            familyRules: familyRules.Value!, perfRules: ScenarioRunner.DefaultPerfRules,
            animalSpeciesRules: definition.Wildlife is { } wild ? wild.Life ?? ScenarioRunner.WildAnimalSpeciesRules : ScenarioRunner.DefaultAnimalSpeciesRules,
            plantSpeciesRules: ScenarioRunner.DefaultPlantSpeciesRules,
            biomeSeasonTemperatureRules: ScenarioRunner.DefaultBiomeSeasonTemperatureRules,
            diseaseRules: definition.Disease, climateRules: climateRules, theftRules: definition.Theft,
            // Include deaths from deprivation (0.414375) as well as ordinary deaths (0.49725).
            historyRules: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4, Towns = townHistory.Value }, // #827: bloco opcional TownHistory
            cityRules: definition.City.Rules, cityCatalog: definition.City.Catalog,
            restPlaceCatalog: definition.Behavior.RestPlaceCatalog,
            resourceCatalog: definition.ResourceCatalog,
            processRecipes: definition.ProcessRecipes,
            extraordinary: definition.Extraordinary,
            emergenceRules: definition.Emergence,
            ontogenyRules: definition.Ontogeny,
            appearanceRules: definition.Appearance,
            objectCatalog: definition.Objects,
            // #258: lavoura de ano agrícola ligada por padrão; o bloco opcional {"CropYear": {"Enabled": false}} a desliga (o mercado do bairro é abastecido
            // pelo trabalho da receita do local, o lote diário de antes, não por uma safra por ano)
            // #167: o bloco opcional Granary liga a decisão de guardar ou vender
            agricultureRules: System.Text.Json.Nodes.JsonNode.Parse(json)?["CropYear"]?["Enabled"]?.GetValue<bool>() == false
                ? LivingWorld.Domain.Economy.AgricultureRules.Disabled : LivingWorld.Domain.Economy.AgricultureRules.Default with { Granary = definition.Granary },
            // AD-135: água de rio e fonte ligada por padrão; o bloco opcional {"NaturalWater": {"Enabled": false}} desliga
            naturalWaterRules: System.Text.Json.Nodes.JsonNode.Parse(json)?["NaturalWater"]?["Enabled"]?.GetValue<bool>() == false
                ? LivingWorld.Domain.Economy.NaturalWaterRules.Disabled : LivingWorld.Domain.Economy.NaturalWaterRules.Default);
        world.UsePresentation(definition.Presentation); // #106: aparência, fora do hash; nula sem o bloco
        world.UseDearth(dearth.Value); // #191: bloco opcional Dearth
        world.UseWildlife(definition.Wildlife?.Rules); // #167: bloco opcional Wildlife, ausente = sem animais
        if (names is not null) world.DeclareNames(names(PeriodCatalog.From(definition)));
        var invention = InventionScenarioReader.Read(System.Text.Json.Nodes.JsonNode.Parse(json)?["Invention"],
            definition.Disease ?? LivingWorld.Domain.Health.DiseaseRules.Disabled); // AD-141, #176, #177, #179, #187
        if (!invention.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(invention.Error!);
        world.UseInvention(invention.Value);
        world.UseHearth(hearth); // #189
        // AD-150: violência, justiça e herança ligadas por padrão; o bloco opcional {"Crime": {"Enabled": false}} desliga
        // (cada sub-bloco, como Justice ou Court, muda só os campos que traz; o validador do período já recusou o campo errado pelo nome)
        world.UseCrime(definition.Crime);
        // #210: incêndio só com o bloco {"Fire": {…}} no cenário (ausente = o mundo não pega fogo e o hash não muda)
        var fire = WorldRulesScenarioLoader.LoadFire(json);
        if (!fire.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(fire.Error!);
        world.UseFire(fire.Value);
        // AD-160b: cérebro ligado por padrão, como o cenário de código (ScenarioRunner.Create); {"Brain": {"Enabled": false}} desliga
        world.UseBrain(System.Text.Json.Nodes.JsonNode.Parse(json)?["Brain"]?["Enabled"]?.GetValue<bool>() == false
            ? null : LivingWorld.Domain.Cognition.BrainRules.Default);
        // #690: linhas do tempo e universos; bloco opcional {"Multiverse": {...}}; ausente = desligado, mundo igual ao de antes
        var multiverse = LivingWorld.Simulation.Multiverse.MultiverseScenarioBlock.Read(json);
        if (!multiverse.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(multiverse.Error!);
        if (multiverse.Value?.Words?.Validate(id => world.PopulationCatalog.IsValidProfession(new(id)), id => world.Map.Catalog.IsValidResource(new(id))) is { } unknown)
            return Result<(WorldState, WorldClock)>.Fail(unknown); // #756: a correspondência fala do que existe neste cenário
        if (multiverse.Value?.UnknownPower(definition.Extraordinary.Descriptors.Select(d => d.Id)) is { } unnamed)
            return Result<(WorldState, WorldClock)>.Fail(unnamed); // #1166: a passagem é de um poder deste cenário
        world.UseMultiverse(multiverse.Value);
        world.UsePresence(presence.Value); // #68: bloco opcional Presence
        // #115: cultura como estado; sem o bloco opcional CultureValues o mundo é o de antes
        var cultures = LivingWorld.Simulation.Cultures.CultureScenarioBlock.Read(json);
        if (!cultures.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(cultures.Error!);
        world.UseCultures(cultures.Value!.Rules);
        // #116: organizações; sem o bloco opcional Organizations o mundo é o de antes
        var organizations = LivingWorld.Simulation.Organizations.OrganizationScenarioBlock.Read(json);
        if (!organizations.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(organizations.Error!);
        world.UseOrganizations(organizations.Value!.Rules);
        // AD-196: o que acontece com quem some e não volta é dado de cenário; bloco opcional
        // {"Players": {"Abandonment": "DeclareDead", "DeclareDeadAfterDays": 2555, "PresumedDeadMayReturn": false}}; ausente = padrão
        if (System.Text.Json.Nodes.JsonNode.Parse(json)?["Players"] is { } playersNode)
        {
            var players = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Population.PlayerRules>(playersNode, PlayersJson);
            // #208: a crença saiu daqui para a cultura; o número antigo não some calado
            if (Named(Named(playersNode, "Possession"), "Belief") is not null)
                return Result<(WorldState, WorldClock)>.Fail($"Players.Possession.Belief: não existe mais; declare a crença em CultureValues (alvo {LivingWorld.Domain.Cultures.CultureTargets.PossessionBelief})");
            if (players is { Possession: null })
                return Result<(WorldState, WorldClock)>.Fail("Players.Possession: não pode ser nulo; tire o campo para o padrão");
            if (players?.Possession.Knowledge?.Validate() is { IsSuccess: false } invalid) // #209
                return Result<(WorldState, WorldClock)>.Fail(invalid.Error!);
            if (players?.Possession.Mind?.Validate() is { IsSuccess: false } mute) // #207
                return Result<(WorldState, WorldClock)>.Fail(mute.Error!);
            if (players?.Possession.Rite?.Validate(id => world.PopulationCatalog.IsValidProfession(new LivingWorld.Domain.Population.ProfessionType(id)), id => world.Map.Catalog.IsValidResource(new LivingWorld.Domain.Geography.ResourceType(id)), ScenarioRunner.DefaultSkillsRules.Cap) is { } badRite)
                return Result<(WorldState, WorldClock)>.Fail($"Players.Possession.Rite.{badRite}");
            if (players?.Possession.PursuitMinutesValue is < 1 or > 60) // #954
                return Result<(WorldState, WorldClock)>.Fail("Players.Possession.PursuitMinutesValue: deve ficar entre 1 e 60");
            if (players?.Possession.SightingMinutesValue is < 1 or > 1440) // #1059
                return Result<(WorldState, WorldClock)>.Fail("Players.Possession.SightingMinutesValue: deve ficar entre 1 e 1440");
            if (players is { Time.EarlyNeedDeficit: { } early } && (early < 1 || early > players.Time.CriticalNeedDeficit)) // #1187
                return Result<(WorldState, WorldClock)>.Fail($"Players.Time.EarlyNeedDeficit: deve ficar entre 1 e {players.Time.CriticalNeedDeficit} (CriticalNeedDeficit)");
            if (players?.Time.EarlyColdNightC is { } chill && !(chill >= 0 && chill <= 30)) // #1187
                return Result<(WorldState, WorldClock)>.Fail("Players.Time.EarlyColdNightC: deve ficar entre 0 e 30 °C");
            if (players?.Offers?.Problem() is { } unfair) // #955
                return Result<(WorldState, WorldClock)>.Fail($"Players.Offers.{unfair}");
            if (players?.Impact?.Validate() is { } unfit) // #1191
                return Result<(WorldState, WorldClock)>.Fail(unfit);
            if (players?.Fast?.Validate(players.Impact is not null) is { } wrong) // #1163
                return Result<(WorldState, WorldClock)>.Fail(wrong);
            if (players?.Dead?.Validate() is { } unburied) // #1188
                return Result<(WorldState, WorldClock)>.Fail(unburied);
            world.UsePlayers(players);
        }

        world.UseCosmos(cosmos.Value);
        var poolLife = LivingWorld.Simulation.Cities.Pool.PoolLifeScenarioBlock.Read(json);
        if (!poolLife.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(poolLife.Error!);
        if (LivingWorld.Simulation.Cities.Pool.PoolLifeScenarioBlock.NeverRecorded(poolLife.Value, world.HistoryRules) is { } unseen)
            return Result<(WorldState, WorldClock)>.Fail(unseen);
        world.UsePoolLife(poolLife.Value); // #212: bloco opcional PoolLife
        world.UsePeriodRules(definition.Dynamics.TransformationRules); // #910: as mudanças do período moram no mundo salvo
        // alvo de fim de mundo e porto de viagem só se conferem com o universo montado
        if (world.Cosmos is { } universe && LivingWorld.Domain.Cosmos.WorldEnds.Error(universe) is { } cosmosError)
            return Result<(WorldState, WorldClock)>.Fail($"Cosmos.{cosmosError}");

        // #255: hora do dia em que o mundo começa (0 até horas do dia − 1); ausente = meia-noite, como sempre. Vale antes de semear gente (as necessidades nascem na hora certa).
        // #225 (AD-333): "Sunrise" = a primeira hora cheia com o sol de pé há meia hora no primeiro dia, pelo nascer que o motor calcula (estação e latitude):
        // o mundo novo abre de dia em qualquer lugar e estação (07:00 fixo é noite no inverno de 52° N).
        if (System.Text.Json.Nodes.JsonNode.Parse(json)?["StartHour"] is { } startNode)
        {
            int startHour;
            if (startNode is System.Text.Json.Nodes.JsonValue sun && sun.TryGetValue(out string? word) && word == SunriseStart)
                startHour = SunriseStartHour(world, definition.Behavior.ActionCatalog.Rhythm);
            else if (!(startNode is System.Text.Json.Nodes.JsonValue sv && sv.TryGetValue(out startHour) && startHour >= 0 && startHour < world.Calendar.HoursPerDay))
                return Result<(WorldState, WorldClock)>.Fail($"StartHour: inteiro de 0 a {world.Calendar.HoursPerDay - 1} ou \"{SunriseStart}\"");
            world.CurrentDate = LivingWorld.Domain.Shared.WorldDate.FromHours(world.Calendar, startHour);
        }
        world.OweOpeningPass(); // #290: a hora em que o cenário começa o mundo (a de StartHour ou a meia-noite) também tem a sua passada

        progress?.Invoke(ScenarioLoadStages.Settlements);
        var createdCityIds = new List<CityId>(definition.City.Cities.Count);
        foreach (var city in definition.City.Cities)
        {
            string name = string.IsNullOrEmpty(city.Name) ? CityNameGenerator.Generate(world, population.Culture) : city.Name;
            // cidade autorada com pool não-vazio reserva um NpcId estável por membro,
            // clicável/materializável individualmente (antes só existia contagem+somas).
            var poolNpcIds = world.ReserveNpcIdBlock(city.AggregatePool.Count);
            var createdCity = new City(
                world.NextCityId(), city.Location, city.FoundedAtTick, foundedFromCityId: null, city.AggregatePool,
                name: name, poolNpcIds: poolNpcIds, treasury: city.Treasury);
            world.AddCity(createdCity);
            createdCityIds.Add(createdCity.Id);
        }

        var createdBuildingIds = new List<BuildingId>(definition.City.Buildings.Count);
        foreach (var building in definition.City.Buildings)
        {
            var createdBuilding = new Building(
                world.NextBuildingIdAndAdvance(), createdCityIds[building.CityIndex], building.BuildingTypeId,
                completedAtTick: 0, position: building.Position, orientation: building.Orientation);
            world.AddBuilding(createdBuilding);
            createdBuildingIds.Add(createdBuilding.Id);
        }

        // Bugfix real (usuário, 2026-08-13): a população inicial nunca era vinculada a nenhuma
        // cidade (Npc.City/Household.City ficavam no CityId default) — sumia de toda projeção
        // (World filtra NPC externo por cidade conhecida, City filtra por Npc.City == cityId),
        // então todo mundo criado (em branco ou por template) parecia sempre vazio, com a mesma
        // única cidade fixa do formulário (population 0) e nenhum morador visível em lugar
        // nenhum. Reusa a cidade autorada na mesma célula da vila inicial, se existir; senão
        // funda uma nova ali — mesmo nome de fallback de SettlementFoundingSystem.
        //
        // Bugfix real (usuário, 2026-08-14): com 2+ assentamentos autorados, só a vila inicial
        // (population.Village) ganhava população — as demais nasciam sempre com 0 moradores.
        // Distribui population.InitialPopulation por TODAS as cidades autoradas (resto pra vila
        // inicial), não precisa ser exatamente igual entre elas, só nenhuma ficar zerada à toa.
        int homeCityIndex = -1;
        var seedTargets = new List<(CellCoord Location, CityId Id)>();
        if (population.InitialPopulation > 0)
        {
            homeCityIndex = definition.City.Cities
                .Select((c, index) => (c.Location, index))
                .Where(c => c.Location == population.Village)
                .Select(c => c.index)
                .DefaultIfEmpty(-1)
                .First();

            for (int i = 0; i < definition.City.Cities.Count; i++)
                seedTargets.Add((definition.City.Cities[i].Location, createdCityIds[i]));

            if (homeCityIndex < 0)
            {
                var homeCity = new City(
                    world.NextCityId(), population.Village, foundedAtTick: 0, foundedFromCityId: null,
                    new AggregatePopulationPool(0, 0, 0), name: CityNameGenerator.Generate(world, population.Culture));
                world.AddCity(homeCity);
                homeCityIndex = seedTargets.Count;
                seedTargets.Add((homeCity.Location, homeCity.Id));
            }
        }

        // As oficinas autoradas ocupam o terreno ANTES das casas semeadas: com a população já assentada o mapa pequeno
        // (presets 10x10 e 20x20) não tinha mais célula livre e o cenário falhava com "nenhuma célula livre".
        var raised = new Dictionary<InitialWorkplace, Building>(ReferenceEqualityComparer.Instance);
        foreach (var workplace in definition.Economy.Workplaces.Where(w => w.Plan is not null)) // #46: o desenho tem o lugar dele antes de os outros procurarem o seu
        {
            var building = WorkplacePlacer.RaiseDrawn(world, workplace);
            if (!building.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(building.Error!);
            raised[workplace] = building.Value!;
        }
        foreach (var workplace in definition.Economy.Workplaces)
        {
            var placed = WorkplacePlacer.Place(world, workplace, raised.GetValueOrDefault(workplace));
            if (!placed.IsSuccess)
                return Result<(WorldState, WorldClock)>.Fail(placed.Error!);
        }
        var yards = LivingWorld.Simulation.Hearth.HearthScenarioLoader.PlaceYards(world, population.InitialPopulation); // #189
        if (!yards.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(yards.Error!);
        if (stopAfterWorkplaces) return Result<(WorldState, WorldClock)>.Ok((world, null!)); // LoadPlan: só o mundo, sem relógio

        progress?.Invoke(ScenarioLoadStages.Families);
        if (population.InitialPopulation > 0)
        {
            // Cidade autorada com `InitialPopulation` explícito nasce com esse valor; o resto do
            // total continua dividido igualmente entre as demais (resto da divisão pra vila-sede,
            // como sempre) — dá controle de tamanho inicial por assentamento sem mexer na fórmula
            // de crescimento (CityBoundsResolver deriva o footprint da população atual, sempre).
            var explicitShares = new Dictionary<int, int>();
            for (int i = 0; i < definition.City.Cities.Count; i++)
            {
                var explicitPopulation = definition.City.Cities[i].InitialPopulation;
                if (explicitPopulation is int share) explicitShares[i] = share;
            }
            long explicitTotal = explicitShares.Values.Sum();
            var remainingTargets = Enumerable.Range(0, seedTargets.Count).Where(i => !explicitShares.ContainsKey(i)).ToList();
            long remainingPopulation = Math.Max(0, population.InitialPopulation - explicitTotal);
            int perCity = remainingTargets.Count > 0 ? (int)(remainingPopulation / remainingTargets.Count) : 0;
            int remainder = remainingTargets.Count > 0 ? (int)(remainingPopulation % remainingTargets.Count) : 0;
            int remainderTargetIndex = remainingTargets.Contains(homeCityIndex) ? homeCityIndex : remainingTargets.FirstOrDefault(-1);
            for (int i = 0; i < seedTargets.Count; i++)
            {
                int share = explicitShares.TryGetValue(i, out var explicitShare)
                    ? explicitShare
                    : perCity + (i == remainderTargetIndex ? remainder : 0);
                if (share <= 0) continue;
                try
                {
                    PopulationSeeder.SeedInitial(
                        world, share, population.Culture, seedTargets[i].Location, seedTargets[i].Id);
                }
                catch (InvalidOperationException ex)
                {
                    return Result<(WorldState, WorldClock)>.Fail($"Population: {ex.Message}");
                }
            }
        }

        // Famílias autoradas, depois da população sorteada: sem o bloco nada muda (hash preservado).
        var authoredResult = AuthoredHouseholdsLoader.Load(
            System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject(), population.Catalog,
            population.LifeTable.MaxLongevityYears, definition.Map.Settlements.Select(s => s.Name).ToList(),
            appearanceEnabled: definition.Appearance is not null, tradeMinAgeYears: population.Rules.TradeAge, // #532 (AD-375)
            powerIds: definition.Extraordinary.Descriptors.Select(d => d.Id).ToList());
        if (!authoredResult.IsSuccess)
            return Result<(WorldState, WorldClock)>.Fail(authoredResult.Error!);
        int authoredIndex = 0;
        var gifted = new List<(NpcId Id, IReadOnlyList<string> Powers)>(); // #825
        foreach (var family in authoredResult.Value!)
        {
            var home = family.Settlement is null
                ? world.ActiveCities().FirstOrDefault(c => c.Location == population.Village)
                : world.ActiveCities().FirstOrDefault(c => c.Location == definition.Map.Settlements.First(s => s.Name == family.Settlement).Cell);
            if (home is null)
                return Result<(WorldState, WorldClock)>.Fail(
                    $"AuthoredHouseholds: o assentamento '{family.Settlement ?? "inicial"}' não tem cidade no cenário");
            var drawnLot = DrawnPlanRules.HomeLot(world, home, family, $"AuthoredHouseholds[{authoredIndex++}]"); // #46
            if (!drawnLot.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(drawnLot.Error!);
            long firstId = world.NextNpcId;
            PopulationSeeder.SeedAuthored(world, family, population.Culture, home.Location, home, drawnLot.Value);
            for (int i = 0; i < family.Members.Count; i++) // os ids seguem a ordem da lista
                if (family.Members[i].Powers is { Count: > 0 } powers) gifted.Add((new NpcId(firstId + i), powers));
            // #258: quem o cenário põe já empregado (o comerciante do mercado) começa na folha do local; os outros procuram emprego
            foreach (var member in family.Members.Where(m => m.Workplace is not null))
            {
                var npc = world.Npcs.FirstOrDefault(n => n.Id.Value >= firstId && n.Name == member.Name);
                var workplace = world.Workplaces.Skip(member.Workplace!.Value).FirstOrDefault();
                if (npc is null || workplace is null)
                    return Result<(WorldState, WorldClock)>.Fail($"AuthoredHouseholds: Workplace {member.Workplace} não existe em Workplaces[]");
                if (definition.Economy.Workplaces[member.Workplace.Value].NoBuilding)
                    return Result<(WorldState, WorldClock)>.Fail($"AuthoredHouseholds: Workplace {member.Workplace} não tem prédio (NoBuilding): ninguém trabalha nele");
                if (workplace.Hire(npc.Id).IsSuccess) npc.Hire(workplace.Id);
            }
        }

        var careersSeeded = LivingWorld.Simulation.Careers.CareerSeeding.Seed(world, System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject()); // #263: quem já começa numa carreira
        if (!careersSeeded.IsSuccess) return Result<(WorldState, WorldClock)>.Fail(careersSeeded.Error!);

        progress?.Invoke(ScenarioLoadStages.Economy);
        if (world.EconomyRules.Enabled && (population.InitialPopulation > 0 || authoredResult.Value!.Count > 0))
            ScenarioRunner.SeedInitialEconomyBuffer(world);

        // dono declarado precisa existir; o resto das oficinas de ofício vai ao mestre da cidade (AD-144)
        foreach (var workplace in world.Workplaces)
            if (workplace.Owner is { } owner && world.FindNpc(owner) is null)
                return Result<(WorldState, WorldClock)>.Fail($"Workplaces[].Owner: NPC {owner.Value} não existe no cenário");
        foreach (var drawn in raised.Values) // #46: só com as casas e a gente no lugar se sabe até onde a cidade vai
            if (LivingWorld.Simulation.Cities.DrawnPlanRules.ReachError(
                    world, world.FindActiveCity(drawn.City)!, drawn.Shape!.Value.Plan!, drawn.Position!.Value, drawn.Orientation ?? 0, drawn.Id) is { } far)
                return Result<(WorldState, WorldClock)>.Fail($"Workplaces[].Plan: {far}");
        LivingWorld.Simulation.Economy.WorkplaceOwnership.AssignFoundingMasters(world, definition.Economy.CraftLocationTypeIds);

        LivingWorld.Simulation.Ecology.EcologyScenarioSeeder.SeedDeclared(world); // #167
        LivingWorld.Simulation.Hearth.HearthSetup.SeedStart(world); // #189
        ExtraordinaryPrevalenceSeeder.Seed(world);
        if (LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.Problem(world) is { } artifacts) return Result<(WorldState, WorldClock)>.Fail(artifacts);
        if (world.Extraordinary.Enabled) // depois da genética: quem o cenário dotou também herda o que os genes dele dão
            foreach (var (id, powers) in gifted)
            {
                LivingWorld.Simulation.Extraordinary.Inheritance.PowerGenome.Explain(world, world.FindNpc(id)!, powers); // #305: só quem o cenário dotou: o poder que veio de um objeto não está nos genes
                LivingWorld.Simulation.Extraordinary.Systems.ExtraordinaryStateSystem.Hold(world, world.FindNpc(id)!, powers, world.CurrentDate.TotalHours);
            }
        LivingWorld.Simulation.Extraordinary.Realtime.PowerArtifacts.Opening(world);
        LivingWorld.Simulation.Cities.Streets.StreetGroundSystem.SeedHistory(world); // AD-179: a vila nasce com o chão que o uso fez
        LivingWorld.Simulation.Cities.Streets.StreetPavement.Seed(world); // #258: e a rua e a calçada que o cenário declara

        // Portal é dado descritivo — resolve RefIndex autorado pro RefId real
        // (mesmo padrão de createdCityIds[building.CityIndex] acima) depois que cidades/prédios
        // já têm id, e autora via AddPortal, único ponto de mutação da coleção.
        foreach (var portal in definition.City.Portals)
            world.AddPortal(new SpatialPortal(
                portal.Id, portal.Label,
                ResolvePortalEndpoint(portal.From, createdCityIds, createdBuildingIds),
                ResolvePortalEndpoint(portal.To, createdCityIds, createdBuildingIds)));

        // PeriodEvolutionSystem primeiro na lista — regra de transformação muda o
        // catálogo antes de qualquer sistema do mesmo tick sortear profissão por ele
        // (NatalitySystem/MaterializationSystem/PopulationSeeder).
        IReadOnlyList<ISimulationSystem> systems =
            ScenarioRunner.DefaultSystems(conversationSessions: shared?.Conversations, chronicles: shared?.Chronicles, extraordinary: definition.Extraordinary);

        // #269: o tempo do dia roda na primeira hora do dia; um mundo que começa às 07:00 ficava sem tempo (e sem nascer nem pôr do sol do motor: o cliente caía no 5–19 de
        // sempre e a luz só mudava de um dia para o outro) até a meia-noite. Gera o tempo do dia de partida já na carga.
        if (world.WeatherOn && world.CurrentDate.Hour != 0)
            new LivingWorld.Simulation.Climate.WeatherSystem().Tick(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler));

        return Result<(WorldState, WorldClock)>.Ok((world, new WorldClock(systems, maxIterationsPerTick)));
    }

    /// <summary>#225: o valor de <c>StartHour</c> que começa o mundo de manhã pelo nascer do sol do motor.</summary>
    public const string SunriseStart = "Sunrise";

    /// <summary>#225 (AD-333): a hora (do calendário) em que o mundo começa com <c>"StartHour": "Sunrise"</c>: o nascer do sol do primeiro dia (a mesma conta do
    /// tempo do dia, <see cref="LivingWorld.Domain.Climate.WeatherRules.DaylightHours"/>, pela latitude e o dia do ano; sem tempo, o nascer de reserva do ritmo)
    /// mais meia hora, arredondado para a hora cheia seguinte. Noite polar (sem sol): o meio-dia, a hora mais clara.</summary>
    internal static int SunriseStartHour(WorldState world, LivingWorld.Domain.Behavior.LivingRhythmRules? rhythm)
    {
        var cal = world.Calendar;
        double perClock = cal.HoursPerDay / 24.0; // horas do calendário por hora de relógio
        double sunrise;
        if (world.WeatherOn)
        {
            double doy = world.CurrentDate.Month * cal.DaysPerMonth + world.CurrentDate.Day + 0.5; // o mesmo dia do ano do WeatherSystem
            double daylight = world.ClimateRules.Weather!.DaylightHours(doy, cal.DaysPerMonth * cal.MonthsPerYear);
            sunrise = daylight <= 0 ? 12 * perClock - 1 : (12 - daylight / 2) * perClock;
        }
        else sunrise = rhythm?.FallbackSunriseHour ?? 6;
        int hour = (int)Math.Ceiling(sunrise + 0.5 * perClock - 1e-9);
        return Math.Clamp(hour, 0, cal.HoursPerDay - 1);
    }

    /// <summary>AD-293: a semana é do calendário (<see cref="LivingWorld.Domain.Shared.WorldCalendar.DaysPerWeek"/>, um quarto do mês, que sai
    /// do planeta): os dias de folga do ritmo e os dias das carreiras precisam caber nela, e a semana que as carreiras declaram
    /// (<c>Careers.rules.weekDays</c>, com os nomes dos dias) tem de ser a do calendário. Nulo = coerente; senão a mensagem com o campo.</summary>
    internal static string? WeekCheck(LivingWorld.Domain.Shared.WorldCalendar calendar, LivingWorld.Domain.Behavior.LivingRhythmRules? rhythm,
        LivingWorld.Domain.Objects.CareerCatalog? careers)
    {
        int week = calendar.DaysPerWeek;
        if (rhythm is not null)
            foreach (var shift in rhythm.DayLabour is null ? rhythm.Shifts : [.. rhythm.Shifts, rhythm.DayLabour])
                if (shift.RestWeekdays.Any(d => d >= week))
                    return $"Rhythm.Shifts[{shift.LocationTypeId}].RestWeekdays: fora da semana do calendário ({week} dias)";
        if (rhythm?.Calendar?.OutOf(calendar) is { } outside) return outside; // #149
        if (careers is not null && careers.Rules.WeekDays != week)
            return $"Careers.rules.weekDays: {careers.Rules.WeekDays}, mas a semana do calendário tem {week} dias (um quarto do mês)";
        return null;
    }

    private static City NearestCity(IEnumerable<City> cities, CellCoord location) =>
        cities
            .OrderBy(city => Math.Max(
                Math.Abs(city.Location.X - location.X),
                Math.Abs(city.Location.Y - location.Y)))
            .ThenBy(city => city.Id.Value)
            .First();

    private static PortalEndpoint ResolvePortalEndpoint(
        AuthoredPortalEndpoint endpoint, IReadOnlyList<CityId> createdCityIds, IReadOnlyList<BuildingId> createdBuildingIds) =>
        endpoint.Space switch
        {
            PortalSpaceKind.World => new PortalEndpoint(PortalSpaceKind.World, "", endpoint.Cell),
            PortalSpaceKind.City => new PortalEndpoint(PortalSpaceKind.City, createdCityIds[endpoint.RefIndex].ToString(), endpoint.Cell),
            PortalSpaceKind.Building => new PortalEndpoint(PortalSpaceKind.Building, createdBuildingIds[endpoint.RefIndex].ToString(), endpoint.Cell),
            _ => throw new ArgumentOutOfRangeException(nameof(endpoint)),
        };
}

/// <summary>AD-175: etapas reais da montagem de um mundo por <see cref="ScenarioLoaderV2.LoadWorld"/>, na ordem em que
/// acontecem: terreno (validação e mapa), assentamentos (cidades, prédios e oficinas), famílias (população) e economia.</summary>
public static class ScenarioLoadStages
{
    public const string Terrain = "terrain";
    public const string Settlements = "settlements";
    public const string Families = "families";
    public const string Economy = "economy";
}
