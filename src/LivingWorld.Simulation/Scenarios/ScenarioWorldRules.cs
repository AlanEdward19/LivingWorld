using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Cosmos;
using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Performance;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Presence;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.History.Trajectory;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Scenarios;

/// <summary>As regras do mundo que não têm bloco próprio no cenário, ou cujo bloco só liga e desliga (#162): o padrão de sempre, os interruptores
/// (<c>CropYear</c>, <c>NaturalWater</c>, <c>Invention</c>, <c>Brain</c>, <c>Players</c>, <c>Naming</c>, <c>HouseholdCare</c>, <c>Cosmos</c>, <c>Presence</c>, <c>Dearth</c>,
/// <c>CultureValues</c>, <c>Organizations</c>, <c>Granary</c>, <c>Fire</c>, <c>TownHistory</c>) e, por cima, o bloco <c>Rules</c>.</summary>
public sealed record ScenarioWorldRules(
    FamilyRules Family, LifeStageRules LifeStage, BodyRules Body, PerfRules Perf, HistoryRules History,
    IReadOnlyList<AnimalSpeciesRules> AnimalSpecies, IReadOnlyList<PlantSpeciesRules> PlantSpecies,
    IReadOnlyList<BiomeSeasonTemperatureRules> BiomeSeasonTemperature, CombatRules Combat,
    AgricultureRules Agriculture, NaturalWaterRules NaturalWater,
    InventionRules? Invention, BrainRules? Brain, PlayerRules? Player, CosmosRules? Cosmos, PresenceRules? Presence,
    DearthRules? Dearth, CultureRules? Culture, OrganizationRules? Organization, LivingWorld.Domain.Fire.FireRules? Fire, LivingWorld.Domain.Emergencies.EmergencyRules? Emergencies,
    LivingWorld.Domain.Transit.TransitRules? Transit, LivingWorld.Domain.Cities.NeighborhoodRules? Neighborhoods,
    LivingWorld.Domain.Railways.RailRules? Railways, LivingWorld.Domain.Press.PressRules? Press)
{
    private static readonly string[] Switches = ["CropYear", "NaturalWater", "Invention", "Brain"];

    public static Result<ScenarioWorldRules> Load(
        string json, ScenarioRules rules, DiseaseRules? diseases, PopulationCatalog people, GeographyCatalog ground,
        LivingWorld.Simulation.Wildlife.WildlifeScenario? wildlife = null, GranaryRules? granary = null)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        foreach (var block in Switches)
            if (root[block] is { } given && !(given is JsonObject o && (o["Enabled"] is null || o["Enabled"] is JsonValue v && v.TryGetValue(out bool _))))
                return Result<ScenarioWorldRules>.Fail($"{block}.Enabled: true ou false");
        // AD-183: costume de nome declarado (bloco opcional Naming); ausente = o sorteio por cultura
        var family = LivingWorld.Simulation.Population.Naming.NamingScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        if (!family.IsSuccess) return Result<ScenarioWorldRules>.Fail(family.Error!);
        // #201 criança pequena, #192 costume do casamento (só o que o cenário declara), #173 criação e parentesco, #1186 paciência dos noivos, #151 cuidado da casa
        foreach (var block in new Func<string, FamilyRules, Result<FamilyRules>>[] { SmallChildScenarioBlock.Apply, MarriageScenarioBlock.Apply, KinScenarioBlock.Apply, EngagementScenarioBlock.Apply, HouseholdCareScenarioBlock.Apply })
        {
            family = block(json, family.Value!);
            if (!family.IsSuccess) return Result<ScenarioWorldRules>.Fail(family.Error!);
        }

        // AD-196: o que acontece com quem some e não volta é dado de cenário; ausente = padrão
        PlayerRules? players = null;
        if (root["Players"] is { } playersNode)
        {
            try
            {
                players = playersNode.Deserialize<PlayerRules>(ScenarioLoaderV2.PlayersJson);
            }
            catch (JsonException e)
            {
                return Result<ScenarioWorldRules>.Fail($"Players: {e.Message}");
            }
        }

        if (WrongPlayers(WholeBody(players, root["Players"]), people, ground) is { } wrongPlayers) return Result<ScenarioWorldRules>.Fail(wrongPlayers);

        // #688 (ADR-0067): o universo do mundo; bloco opcional Cosmos, ausente = desligado
        var cosmos = LivingWorld.Simulation.Cosmos.CosmosScenarioBlock.Load(json);
        if (!cosmos.IsSuccess) return Result<ScenarioWorldRules>.Fail(cosmos.Error!);

        var presence = LivingWorld.Simulation.Population.Presence.PresenceScenarioBlock.Read(json); // #68
        if (!presence.IsSuccess) return Result<ScenarioWorldRules>.Fail(presence.Error!);

        // #183: a norma da família, a vida conjugal, a invenção (AD-141, #176, #177, #179) e a lavoura também são dado do período; por cima dos blocos de costume
        var customs = PeriodCustoms.Load(root, family.Value!, diseases);
        if (!customs.IsSuccess) return Result<ScenarioWorldRules>.Fail(customs.Error!);

        var dearth = LivingWorld.Simulation.Economy.Relief.DearthScenarioBlock.Read(json); // #191
        if (!dearth.IsSuccess) return Result<ScenarioWorldRules>.Fail(dearth.Error!);
        var cultures = LivingWorld.Simulation.Cultures.CultureScenarioBlock.Read(json); // #115
        if (!cultures.IsSuccess) return Result<ScenarioWorldRules>.Fail(cultures.Error!);
        var organizations = LivingWorld.Simulation.Organizations.OrganizationScenarioBlock.Read(json); // #116
        if (!organizations.IsSuccess) return Result<ScenarioWorldRules>.Fail(organizations.Error!);

        var towns = LivingWorld.Simulation.History.Towns.TownHistoryScenarioBlock.Read(json); // #827
        if (!towns.IsSuccess) return Result<ScenarioWorldRules>.Fail(towns.Error!);

        var emergencies = WorldRulesScenarioLoader.LoadEmergencies(json); // #1369
        if (!emergencies.IsSuccess) return Result<ScenarioWorldRules>.Fail(emergencies.Error!);

        var railways = WorldRulesScenarioLoader.LoadRailways(json); // #1505
        if (!railways.IsSuccess) return Result<ScenarioWorldRules>.Fail(railways.Error!);

        var press = WorldRulesScenarioLoader.LoadPress(json); // #1566
        if (!press.IsSuccess) return Result<ScenarioWorldRules>.Fail(press.Error!);

        var fire = WorldRulesScenarioLoader.LoadFire(json); // #210: ausente = o mundo não pega fogo
        if (!fire.IsSuccess) return Result<ScenarioWorldRules>.Fail(fire.Error!);

        var transit = WorldRulesScenarioLoader.LoadTransit(json); // #1367
        if (!transit.IsSuccess) return Result<ScenarioWorldRules>.Fail(transit.Error!);

        var neighborhoods = WorldRulesScenarioLoader.LoadNeighborhoods(json); // #1367
        if (!neighborhoods.IsSuccess) return Result<ScenarioWorldRules>.Fail(neighborhoods.Error!);

        var world = new ScenarioWorldRules(
            rules.Over(nameof(WorldState.FamilyRules), customs.Value!.Family),
            rules.Over(nameof(WorldState.LifeStageRules), ScenarioRunner.DefaultLifeStageRules),
            rules.Over(nameof(WorldState.BodyRules), BodyRules.Default),
            // Mesmos padrões de ScenarioRunner.Create (#112 D)
            rules.Over(nameof(WorldState.PerfRules), ScenarioRunner.DefaultPerfRules),
            // Include deaths from deprivation (0.414375) as well as ordinary deaths (0.49725).
            rules.Over(nameof(WorldState.HistoryRules), HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4, Towns = towns.Value }),
            rules.Over(nameof(WorldState.AnimalSpeciesRules), wildlife is null ? ScenarioRunner.DefaultAnimalSpeciesRules : wildlife.Life ?? ScenarioRunner.WildAnimalSpeciesRules),
            rules.Over(nameof(WorldState.PlantSpeciesRules), ScenarioRunner.DefaultPlantSpeciesRules),
            rules.Over(nameof(WorldState.BiomeSeasonTemperatureRules), ScenarioRunner.DefaultBiomeSeasonTemperatureRules),
            rules.Over(nameof(WorldState.CombatRules), CombatRules.Default),
            // #258: lavoura de ano agrícola ligada por padrão; {"CropYear": {"Enabled": false}} a desliga (o mercado do bairro é abastecido
            // pelo trabalho da receita do local, o lote diário de antes, não por uma safra por ano)
            rules.Over(nameof(WorldState.AgricultureRules), Off(root, "CropYear") ? AgricultureRules.Disabled : customs.Value.Agriculture with { Granary = granary }), // #167: o bloco opcional Granary liga a decisão de guardar ou vender
                                                                                                                                                                       // AD-135: água de rio e fonte ligada por padrão
            rules.Over(nameof(WorldState.NaturalWaterRules), Off(root, "NaturalWater") ? NaturalWaterRules.Disabled : NaturalWaterRules.Default),
            // AD-141 e AD-149: invenção ligada por padrão, a mesma do cenário de código
            rules.Over<InventionRules?>(nameof(WorldState.InventionRules), customs.Value.Invention, offBy: "Invention"),
            // AD-160b: cérebro ligado por padrão, como o cenário de código
            rules.Over<BrainRules?>(nameof(WorldState.BrainRules), Off(root, "Brain") ? null : BrainRules.Default, offBy: "Brain"),
            rules.Ready(nameof(WorldState.PlayerRules)) ? rules.Over(nameof(WorldState.PlayerRules), players) : WholeBody(rules.Over(nameof(WorldState.PlayerRules), players), root["Players"], root[ScenarioRules.BlockId] is JsonObject over ? over["Player"] : null), // depois de Rules.Player, que pode trocar ou desligar
            rules.Over(nameof(WorldState.CosmosRules), cosmos.Value, offBy: "Cosmos"),
            rules.Over(nameof(WorldState.PresenceRules), presence.Value),
            rules.Over(nameof(WorldState.DearthRules), dearth.Value),
            rules.Over(nameof(WorldState.CultureRules), cultures.Value!.Rules, offBy: Given(root, "CultureValues")),
            rules.Over(nameof(WorldState.OrganizationRules), organizations.Value!.Rules, offBy: Given(root, "Organizations")),
            rules.Over(nameof(WorldState.FireRules), fire.Value, offBy: Given(root, "Fire")) is { Enabled: true } burning ? burning : null,
            rules.Over(nameof(WorldState.EmergencyRules), emergencies.Value, offBy: Given(root, "Emergencies")),
            rules.Over(nameof(WorldState.TransitRules), transit.Value, offBy: Given(root, "Transit")),
            rules.Over(nameof(WorldState.Neighborhoods), neighborhoods.Value, offBy: Given(root, "Neighborhoods")),
            rules.Over(nameof(WorldState.RailRules), railways.Value, offBy: Given(root, "Railways")),
            rules.Over(nameof(WorldState.PressRules), press.Value, offBy: Given(root, "Press")));
        if (rules.Error is null && world.Culture is { } culture && CultureModel.Create(culture) is { IsSuccess: false } wrongCulture)
            return Result<ScenarioWorldRules>.Fail($"{ScenarioRules.BlockId}.Culture.{wrongCulture.Error}");
        if (rules.Error is null && world.History.Towns?.Events.FirstOrDefault(e => !SocietyMilestones.Names.Contains(e.Milestone)) is { } unknown) // #827
            return Result<ScenarioWorldRules>.Fail($"{ScenarioRules.BlockId}.History.Towns.Events: o marco '{unknown.Milestone}' não existe");
        return rules.Error is { } wrong ? Result<ScenarioWorldRules>.Fail(wrong)
            : WrongPlayers(world.Player, people, ground) is { } wrongPlayer ? Result<ScenarioWorldRules>.Fail($"{ScenarioRules.BlockId}.Player{wrongPlayer["Players".Length..]}")
            : Result<ScenarioWorldRules>.Ok(world);
    }

    /// <summary>#1383: a regra completa do corpo vale em todo mundo novo. Escrever <c>"Impact": null</c> (ou <c>"Fast": null</c>) a desliga; dos <paramref name="blocks"/>, do
    /// mais fraco ao mais forte, vale o último que traz o campo.</summary>
    private static PlayerRules WholeBody(PlayerRules? own, params JsonNode?[] blocks)
    {
        bool On(string field) => blocks.OfType<JsonObject>().SelectMany(b => b).LastOrDefault(p => p.Key.Equals(field, StringComparison.OrdinalIgnoreCase)) is not { Key: not null, Value: null };
        return PlayerRules.ForNewWorld(own, On(nameof(PlayerRules.Impact)), On(nameof(PlayerRules.Fast)));
    }

    /// <summary>O que o bloco <c>Players</c> (ou <c>Rules.Player</c>) não pode dizer, com o caminho a partir de <c>Players</c>.</summary>
    private static string? WrongPlayers(PlayerRules? players, PopulationCatalog people, GeographyCatalog ground)
    {
        if (players is null) return null;
        if (players.Possession is not { } possession) return "Players.Possession: não pode ser nulo; tire o campo para o padrão";
        if (possession.Belief is not null) // #208: a crença saiu daqui para a cultura; o número antigo não some calado
            return $"Players.Possession.Belief: não existe mais; declare a crença em CultureValues (alvo {CultureTargets.PossessionBelief})";
        if (possession.Knowledge?.Validate() is { IsSuccess: false } invalid) return invalid.Error; // #209
        if (possession.Mind?.Validate() is { IsSuccess: false } mute) return mute.Error; // #207
        if (possession.Rite?.Validate(id => people.IsValidProfession(new ProfessionType(id)), id => ground.IsValidResource(new ResourceType(id)), ScenarioRunner.DefaultSkillsRules.Cap) is { } rite)
            return $"Players.Possession.Rite.{rite}";
        if (possession.PursuitMinutesValue is < 1 or > 60) return "Players.Possession.PursuitMinutesValue: deve ficar entre 1 e 60"; // #954
        if (possession.SightingMinutesValue is < 1 or > 1440) return "Players.Possession.SightingMinutesValue: deve ficar entre 1 e 1440"; // #1059
        if (players.Time.EarlyNeedDeficit is { } early && (early < 1 || early > players.Time.CriticalNeedDeficit)) // #1187
            return $"Players.Time.EarlyNeedDeficit: deve ficar entre 1 e {players.Time.CriticalNeedDeficit} (CriticalNeedDeficit)";
        if (players.Time.EarlyColdNightC is { } chill && !(chill >= 0 && chill <= 30)) return "Players.Time.EarlyColdNightC: deve ficar entre 0 e 30 °C"; // #1187
        if (players.Time.LongPaces is { } paces && LongPace.Read(paces, ScenarioRunner.DefaultCalendar) is { IsSuccess: false } wrong) return $"Players.Time.{wrong.Error}"; // #1466
        if (players.Offers?.Problem() is { } unfair) return $"Players.Offers.{unfair}"; // #955
        return players.Impact?.Validate() // #1191
            ?? players.Fast?.Validate(players.Impact is not null) // #1163
            ?? players.Dead?.Validate(); // #1188
    }

    /// <summary>O nome do bloco, se o cenário o traz: com ele presente, a regra nula foi desligada de propósito.</summary>
    private static string? Given(JsonObject root, string block) => root[block] is null ? null : block;

    /// <summary>#185: os números do cérebro de <paramref name="block"/> por cima do padrão, como o bloco <c>Rules.Brain</c>.</summary>
    public static Result<BrainRules> ReadBrain(JsonObject block) =>
        RuleReader.Merge(typeof(BrainRules), BrainRules.Default, block, "Rules.Brain", out var merged) is { } wrong
            ? Result<BrainRules>.Fail(wrong) : Result<BrainRules>.Ok((BrainRules)merged!);

    private static bool Off(JsonObject root, string block) => root[block]?["Enabled"]?.GetValue<bool>() == false;
}
