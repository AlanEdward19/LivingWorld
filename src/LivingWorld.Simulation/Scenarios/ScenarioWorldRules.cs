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

namespace LivingWorld.Simulation.Scenarios;

/// <summary>As regras do mundo que não têm bloco próprio no cenário, ou cujo bloco só liga e desliga (#162): o padrão de sempre, os interruptores
/// (<c>CropYear</c>, <c>NaturalWater</c>, <c>Invention</c>, <c>Brain</c>, <c>Players</c>, <c>Naming</c>, <c>HouseholdCare</c>, <c>Cosmos</c>, <c>Presence</c>, <c>Dearth</c>,
/// <c>CultureValues</c>, <c>Organizations</c>, <c>TownHistory</c>) e, por cima, o bloco <c>Rules</c>.</summary>
public sealed record ScenarioWorldRules(
    FamilyRules Family, LifeStageRules LifeStage, BodyRules Body, PerfRules Perf, HistoryRules History,
    IReadOnlyList<AnimalSpeciesRules> AnimalSpecies, IReadOnlyList<PlantSpeciesRules> PlantSpecies,
    IReadOnlyList<BiomeSeasonTemperatureRules> BiomeSeasonTemperature, CombatRules Combat,
    AgricultureRules Agriculture, NaturalWaterRules NaturalWater,
    InventionRules? Invention, BrainRules? Brain, PlayerRules? Player, CosmosRules? Cosmos, PresenceRules? Presence,
    DearthRules? Dearth, CultureRules? Culture, OrganizationRules? Organization)
{
    private static readonly string[] Switches = ["CropYear", "NaturalWater", "Invention", "Brain"];

    public static Result<ScenarioWorldRules> Load(string json, ScenarioRules rules, DiseaseRules? diseases = null)
    {
        var root = JsonNode.Parse(json)!.AsObject();
        foreach (var block in Switches)
            if (root[block] is { } given && !(given is JsonObject o && (o["Enabled"] is null || o["Enabled"] is JsonValue v && v.TryGetValue(out bool _))))
                return Result<ScenarioWorldRules>.Fail($"{block}.Enabled: true ou false");
        // AD-183: costume de nome declarado (bloco opcional Naming); ausente = o sorteio por cultura
        var family = LivingWorld.Simulation.Population.Naming.NamingScenarioBlock.Apply(json, ScenarioRunner.DefaultFamilyRules);
        if (!family.IsSuccess) return Result<ScenarioWorldRules>.Fail(family.Error!);
        family = LivingWorld.Simulation.Population.Family.HouseholdCareScenarioBlock.Apply(json, family.Value!); // #151
        if (!family.IsSuccess) return Result<ScenarioWorldRules>.Fail(family.Error!);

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

            if (players is { Possession: null })
                return Result<ScenarioWorldRules>.Fail("Players.Possession: não pode ser nulo; tire o campo para o padrão");
            if (players?.Possession.Knowledge?.Validate() is { IsSuccess: false } invalid) // #209
                return Result<ScenarioWorldRules>.Fail(invalid.Error!);
            if (players?.Possession.Mind?.Validate() is { IsSuccess: false } mute) // #207
                return Result<ScenarioWorldRules>.Fail(mute.Error!);
            if (WrongPossession(players) is { } minutes) return Result<ScenarioWorldRules>.Fail($"Players.{minutes}");
        }

        // #688 (ADR-0067): o universo do mundo; bloco opcional Cosmos, ausente = desligado
        var cosmos = LivingWorld.Simulation.Cosmos.CosmosScenarioBlock.Load(json);
        if (!cosmos.IsSuccess) return Result<ScenarioWorldRules>.Fail(cosmos.Error!);

        var presence = LivingWorld.Simulation.Population.Presence.PresenceScenarioBlock.Read(json); // #68
        if (!presence.IsSuccess) return Result<ScenarioWorldRules>.Fail(presence.Error!);

        var invention = InventionScenarioReader.Read(root["Invention"], diseases ?? DiseaseRules.Disabled); // AD-141, #176, #177, #179
        if (!invention.IsSuccess) return Result<ScenarioWorldRules>.Fail(invention.Error!);

        var dearth = LivingWorld.Simulation.Economy.Relief.DearthScenarioBlock.Read(json); // #191
        if (!dearth.IsSuccess) return Result<ScenarioWorldRules>.Fail(dearth.Error!);
        var cultures = LivingWorld.Simulation.Cultures.CultureScenarioBlock.Read(json); // #115
        if (!cultures.IsSuccess) return Result<ScenarioWorldRules>.Fail(cultures.Error!);
        var organizations = LivingWorld.Simulation.Organizations.OrganizationScenarioBlock.Read(json); // #116
        if (!organizations.IsSuccess) return Result<ScenarioWorldRules>.Fail(organizations.Error!);

        var towns = LivingWorld.Simulation.History.Towns.TownHistoryScenarioBlock.Read(json); // #827
        if (!towns.IsSuccess) return Result<ScenarioWorldRules>.Fail(towns.Error!);

        var world = new ScenarioWorldRules(
            rules.Over(nameof(WorldState.FamilyRules), family.Value!),
            rules.Over(nameof(WorldState.LifeStageRules), ScenarioRunner.DefaultLifeStageRules),
            rules.Over(nameof(WorldState.BodyRules), BodyRules.Default),
            // Mesmos padrões de ScenarioRunner.Create (#112 D)
            rules.Over(nameof(WorldState.PerfRules), ScenarioRunner.DefaultPerfRules),
            // Include deaths from deprivation (0.414375) as well as ordinary deaths (0.49725).
            rules.Over(nameof(WorldState.HistoryRules), HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4, Towns = towns.Value }),
            rules.Over(nameof(WorldState.AnimalSpeciesRules), ScenarioRunner.DefaultAnimalSpeciesRules),
            rules.Over(nameof(WorldState.PlantSpeciesRules), ScenarioRunner.DefaultPlantSpeciesRules),
            rules.Over(nameof(WorldState.BiomeSeasonTemperatureRules), ScenarioRunner.DefaultBiomeSeasonTemperatureRules),
            rules.Over(nameof(WorldState.CombatRules), CombatRules.Default),
            // #258: lavoura de ano agrícola ligada por padrão; {"CropYear": {"Enabled": false}} a desliga (o mercado do bairro é abastecido
            // pelo trabalho da receita do local, o lote diário de antes, não por uma safra por ano)
            rules.Over(nameof(WorldState.AgricultureRules), Off(root, "CropYear") ? AgricultureRules.Disabled : AgricultureRules.Default),
            // AD-135: água de rio e fonte ligada por padrão
            rules.Over(nameof(WorldState.NaturalWaterRules), Off(root, "NaturalWater") ? NaturalWaterRules.Disabled : NaturalWaterRules.Default),
            // AD-141 e AD-149: invenção ligada por padrão, a mesma do cenário de código
            rules.Over<InventionRules?>(nameof(WorldState.InventionRules), invention.Value, offBy: "Invention"),
            // AD-160b: cérebro ligado por padrão, como o cenário de código
            rules.Over<BrainRules?>(nameof(WorldState.BrainRules), Off(root, "Brain") ? null : BrainRules.Default, offBy: "Brain"),
            rules.Over(nameof(WorldState.PlayerRules), players),
            rules.Over(nameof(WorldState.CosmosRules), cosmos.Value, offBy: "Cosmos"),
            rules.Over(nameof(WorldState.PresenceRules), presence.Value),
            rules.Over(nameof(WorldState.DearthRules), dearth.Value),
            rules.Over(nameof(WorldState.CultureRules), cultures.Value!.Rules, offBy: Given(root, "CultureValues")),
            rules.Over(nameof(WorldState.OrganizationRules), organizations.Value!.Rules, offBy: Given(root, "Organizations")));
        if (rules.Error is null && world.Culture is { } culture && CultureModel.Create(culture) is { IsSuccess: false } wrongCulture)
            return Result<ScenarioWorldRules>.Fail($"{ScenarioRules.BlockId}.Culture.{wrongCulture.Error}");
        if (rules.Error is null && world.History.Towns?.Events.FirstOrDefault(e => !SocietyMilestones.Names.Contains(e.Milestone)) is { } unknown) // #827
            return Result<ScenarioWorldRules>.Fail($"{ScenarioRules.BlockId}.History.Towns.Events: o marco '{unknown.Milestone}' não existe");
        return rules.Error is { } wrong ? Result<ScenarioWorldRules>.Fail(wrong)
            : WrongPossession(world.Player) is { } wrongMinutes ? Result<ScenarioWorldRules>.Fail($"{ScenarioRules.BlockId}.Player.{wrongMinutes}")
            : Result<ScenarioWorldRules>.Ok(world);
    }

    private static string? WrongPossession(PlayerRules? players) => players?.Possession switch
    {
        { PursuitMinutesValue: < 1 or > 60 } => "Possession.PursuitMinutesValue: deve ficar entre 1 e 60", // #954
        { SightingMinutesValue: < 1 or > 1440 } => "Possession.SightingMinutesValue: deve ficar entre 1 e 1440", // #1059
        _ => null,
    };

    /// <summary>O nome do bloco, se o cenário o traz: com ele presente, a regra nula foi desligada de propósito.</summary>
    private static string? Given(JsonObject root, string block) => root[block] is null ? null : block;

    private static bool Off(JsonObject root, string block) => root[block]?["Enabled"]?.GetValue<bool>() == false;
}
