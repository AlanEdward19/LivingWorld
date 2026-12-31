using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Periods;

public class DefaultPeriodSeederTests
{
    /// <summary>AD-179 (reescrito): antes o teste exigia economia desligada e nenhuma oficina, porque o preset sem cadeia produtiva
    /// matava de fome. Agora o preset é um mundo completo (a economia da vila de código: fazenda com poço, forja, mercado), e o
    /// teste de cenário <c>MenuWorldsLiveTests</c> confere que ninguém morre de fome nem de sede no primeiro ano.</summary>
    [Fact]
    public void SeedIfEmpty_gives_every_builtin_preset_a_living_economy_with_work_market_and_technology()
    {
        using var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options;
        using var context = new WorldDbContext(options);
        context.Database.Migrate();
        var repository = new SqlitePeriodTemplateRepository(context);
        DefaultPeriodSeeder.SeedIfEmpty(repository);

        foreach (var template in repository.ListLatestPerPeriod().Where(t => DefaultPeriodSeeder.PresetIds.Contains(t.PeriodId)))
        {
            Assert.Equal(1, template.Version);
            var payload = JsonNode.Parse(template.PayloadJson)!.AsObject();
            Assert.True(payload["EconomyEnabled"]!.GetValue<bool>());
            var types = payload["Workplaces"]!.AsArray().Select(w => w!["LocationTypeId"]!.GetValue<int>()).ToHashSet();
            Assert.Contains(1, types); // fazenda: trigo e poço
            Assert.Contains(2, types); // forja: ferramenta
            Assert.True(payload["Paving"]!["Enabled"]!.GetValue<bool>());
            var world = ScenarioLoaderV2.LoadWorld(template.PayloadJson).Value.World;
            Assert.True(world.EconomyRules.PresenceNeedsWork);
            Assert.NotNull(world.EconomyRules.Venture);
            Assert.NotNull(world.EconomyRules.Credit);
            Assert.True(world.Map.Width * world.Map.Height >= 30 * world.AliveNpcIndex.Alive.Count, "lote para cada casa e oficina");
        }
    }

    [Fact]
    public void SeedIfEmpty_replaces_a_preset_seeded_as_a_fixture_without_economy_by_a_new_version()
    {
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        old["EconomyEnabled"] = false;
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        Assert.True(JsonNode.Parse(latest.PayloadJson)!["EconomyEnabled"]!.GetValue<bool>());
    }

    /// <summary>#189: o preset gravado antes da casa aquecida ganha o bloco e o ofício numa versão nova, uma vez só.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeedIfEmpty_gives_the_heated_house_to_a_preset_stored_without_it_and_keeps_what_was_edited(bool edited)
    {
        var (repository, _) = EmptyRepository();
        var today = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        var old = today.DeepClone().AsObject();
        Chill(old);
        if (edited) old["Dynamics"]!["ProfessionBiases"]![0]!["Name"] = "Hortelão";
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        Assert.True(ScenarioLoaderV2.LoadWorld(latest.PayloadJson).Value.World.HearthOn);
        if (edited) today["Dynamics"]!["ProfessionBiases"]![0]!["Name"] = "Hortelão";
        Assert.True(JsonNode.DeepEquals(today, JsonNode.Parse(latest.PayloadJson)));
    }

    /// <summary>#189: o payload como era antes da casa aquecida.</summary>
    private static void Chill(JsonObject payload)
    {
        payload.Remove("Hearth");
        Drop(payload["ProfessionIds"]!, id => (int)id! == 4);
        Drop(payload["Dynamics"]!["ProfessionBiases"]!, p => (int)p!["ProfessionId"]! == 4);
        Drop(payload["Descriptors"]!["Resource"]!, d => (int)d!["Id"]! is 6 or 7 or 8);
        Drop(payload["Descriptors"]!["LocationType"]!, d => (int)d!["Id"]! == 3);

        static void Drop(JsonNode list, Func<JsonNode?, bool> which)
        {
            foreach (var item in ((JsonArray)list).Where(which).ToList()) ((JsonArray)list).Remove(item);
        }
    }

    /// <summary>#189 e #208: cada ofício dos mundos do menu tem um número só dele; o lenhador e o curandeiro já foram o mesmo.</summary>
    [Fact]
    public void Every_trade_of_a_builtin_preset_has_its_own_number()
    {
        foreach (var json in SeededPayloads())
        {
            var payload = JsonNode.Parse(json)!;
            var ids = payload["Dynamics"]!["ProfessionBiases"]!.AsArray().Select(p => (int)p!["ProfessionId"]!).ToList();
            Assert.Equal(ids.Count, ids.Distinct().Count());
            Assert.NotEqual((int)payload["Players"]!["Possession"]!["Rite"]!["Profession"]!, (int)payload["Hearth"]!["Yard"]!["ProfessionId"]!);
        }
    }

    [Fact]
    public void SeedIfEmpty_names_every_profession_and_skill_of_every_builtin_preset()
    {
        foreach (var json in SeededPayloads())
        {
            var definition = PeriodDefinitionValidator.Validate(json).Value!;
            var catalog = PeriodCatalog.From(definition);
            Assert.NotEmpty(catalog.ProfessionIds);
            foreach (int id in catalog.ProfessionIds)
                Assert.True(catalog.ProfessionNames.ContainsKey(id), $"profissão {id} sem nome");
            foreach (int id in catalog.SkillIds)
                Assert.True(catalog.SkillNames.ContainsKey(id), $"habilidade {id} sem nome");
        }
    }

    [Fact]
    public void SeedIfEmpty_gives_every_builtin_preset_inherited_looks()
    {
        foreach (var json in SeededPayloads())
        {
            var world = ScenarioLoaderV2.LoadWorld(json).Value.World;
            Assert.NotNull(world.AppearanceRules);
            Assert.All(world.Npcs, n => Assert.NotNull(n.Appearance));
        }
    }

    [Fact]
    public void SeedIfEmpty_gives_every_builtin_preset_the_object_catalog_with_the_migrated_furniture()
    {
        foreach (var json in SeededPayloads())
        {
            var catalog = ScenarioLoaderV2.LoadWorld(json).Value.World.ObjectCatalog;
            Assert.NotNull(catalog);
            Assert.Equal(11, catalog.Objects.Count(o => o.ResourceId is null)); // #516: mais a cama de casal e a enxerga
            Assert.Equal(["bed", "bed", "table", "chest"], catalog.FurnishingFor(10));
            Assert.Equal(["table", "bench", "crate"], catalog.FurnishingFor(999));
        }
    }

    [Fact]
    public void An_invalid_Objects_block_makes_the_whole_period_invalid()
    {
        foreach (var json in SeededPayloads())
        {
            var broken = JsonNode.Parse(json)!.AsObject();
            broken["objectsFormat"] = 2;

            var result = PeriodDefinitionValidator.Validate(broken.ToJsonString());

            Assert.False(result.IsSuccess);
            Assert.Contains("objectsFormat", result.Error);
        }
    }

    [Fact]
    public void Profession_names_do_not_change_the_world_hash()
    {
        // #646 (AD-414): o bloco Dynamics também traz o traje de cada ofício (regra que o criador aplica: entra no hash); os nomes não
        foreach (var json in SeededPayloads())
        {
            var bare = JsonNode.Parse(json)!.AsObject();
            foreach (var bias in bare["Dynamics"]!.AsObject().Select(list => list.Value).OfType<JsonArray>().SelectMany(list => list).OfType<JsonObject>())
            {
                bias.Remove("Name");
                bias.Remove("NameFemale");
            }
            var named = LoadHash(json);
            Assert.Equal(LoadHash(bare.ToJsonString()), named);
        }
    }

    [Fact]
    public void Presentation_block_does_not_change_the_world_hash()
    {
        foreach (var json in SeededPayloads())
        {
            var bare = JsonNode.Parse(json)!.AsObject();
            Assert.True(bare.Remove("Presentation"), "preset sem bloco Presentation");
            Assert.Equal(LoadHash(bare.ToJsonString()), LoadHash(json));
        }
    }

    [Fact]
    public void SeedIfEmpty_adds_the_presentation_as_a_new_version_of_a_preset_seeded_before_it()
    {
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        old.Remove("Presentation");
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente: não cria uma terceira versão

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.NotNull(upgraded["Presentation"]?["Era"]);
        upgraded.Remove("Presentation");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#147: o preset gravado só com as quatro necessidades soltas ganha o catálogo numa versão nova, com as quedas que ele tinha; o resto fica intacto.</summary>
    [Fact]
    public void SeedIfEmpty_gives_a_preset_stored_with_the_four_needs_the_catalog_as_a_new_version()
    {
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        old.Remove("NeedCatalog");
        (old["HungerDecayPerHour"], old["ThirstDecayPerHour"], old["SleepDecayPerHour"], old["SocialDecayPerHour"]) = (2.5, 3.0, 1.5, 1.0);
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        var needs = upgraded["NeedCatalog"]!["Needs"]!.AsArray();
        Assert.Contains(needs, n => n!["Id"]!.ToString() == "leisure");
        Assert.Equal(2.5, (double)needs.Single(n => n!["Id"]!.ToString() == "hunger")!["DecayPerHour"]!);
        foreach (var key in new[] { "NeedCatalog", "HungerDecayPerHour", "ThirstDecayPerHour", "SleepDecayPerHour", "SocialDecayPerHour" })
        {
            upgraded.Remove(key);
            old.Remove(key);
        }
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#251 (AD-368): o preset gravado antes (duas famílias por casa, cômodos sem cozinha) ganha uma versão nova com a casa de uma
    /// família (<c>CityLayout</c>) e o catálogo de cômodos e mobília de agora; o resto do payload fica intacto.</summary>
    [Fact]
    public void SeedIfEmpty_gives_a_preset_stored_with_shared_houses_the_family_house_as_a_new_version()
    {
        var (repository, _) = EmptyRepository();
        var current = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        var old = current.DeepClone().AsObject();
        old.Remove("CityLayout");
        old["Rooms"]!["plans"]!["-1"] = new JsonArray("sala", "quarto"); // o plano de antes, sem cozinha
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.True(JsonNode.DeepEquals(current["CityLayout"], upgraded["CityLayout"]), "a casa de uma família");
        Assert.True(JsonNode.DeepEquals(current["Rooms"], upgraded["Rooms"]), "o catálogo de cômodos de agora");
        foreach (var key in new[] { "CityLayout", "Rooms", "Objects", "Furnishings", "FamilyBeds", "objectsFormat" })
        {
            upgraded.Remove(key);
            old.Remove(key);
        }

        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#516: o preset gravado com uma cama só para a família ganha, numa versão nova, a cama de cada um e a mobília do andar de cima; o resto fica intacto.</summary>
    [Fact]
    public void SeedIfEmpty_gives_a_preset_stored_with_one_bed_the_family_beds_as_a_new_version()
    {
        var (repository, _) = EmptyRepository();
        var current = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        var old = current.DeepClone().AsObject();
        old.Remove("FamilyBeds");
        old.Remove("Cosmos"); // #688: gravado antes das duas coisas: ganha as duas na mesma versão
        foreach (var bed in old["Objects"]!.AsArray().Where(o => (string?)o!["id"] is "couple-bed" or "straw-bed").ToList()) old["Objects"]!.AsArray().Remove(bed);
        old["Furnishings"]!["-1"] = new JsonArray("bed", "table", "bench", "chest", "barrel", "shelf"); // a mobília de antes
        old["Furnishings"]!.AsObject().Remove("-1@up");
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var now = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.Equal([], current.Select(p => p.Key).Union(now.Select(p => p.Key)).Where(key => !JsonNode.DeepEquals(current[key], now[key]))); // o preset gravado fica igual ao de agora
    }

    /// <summary>#182: o preset gravado com a cama de cada um e sem o descanso do chão ganha o do dado, numa versão nova; com o bloco editado, fica como está.</summary>
    [Theory]
    [InlineData(8, 2)]
    [InlineData(5, 1)]
    public void SeedIfEmpty_gives_the_floor_rest_only_to_a_stored_preset_nobody_edited(int max, int version)
    {
        var (repository, _) = EmptyRepository();
        var current = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!;
        var old = current.DeepClone();
        old["FamilyBeds"]!["-1"]!.AsObject().Remove("floorRest");
        old["FamilyBeds"]!["-1"]!["max"] = max;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(version, latest.Version);
        if (version == 2) Assert.True(JsonNode.DeepEquals(current, JsonNode.Parse(latest.PayloadJson)));
    }

    /// <summary>#195: o preset gravado sem o incômodo da ferraria ganha o do dado, numa versão nova; com o traçado editado, fica como está.</summary>
    [Theory]
    [InlineData(null, 2)]
    [InlineData(9, 1)]
    public void SeedIfEmpty_gives_the_forge_nuisance_only_to_a_stored_layout_nobody_edited(int? square, int version)
    {
        var (repository, _) = EmptyRepository();
        var current = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!;
        var old = current.DeepClone();
        old["CityLayout"]!.AsObject().Remove("Streets");
        if (square is { } cells) old["CityLayout"]!["SquareRadiusCells"] = cells;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(version, latest.Version);
        if (version == 2) Assert.True(JsonNode.DeepEquals(current, JsonNode.Parse(latest.PayloadJson)));
    }

    /// <summary>#516: a mobília que alguém editou não é trocada pela do código para ganhar as camas.</summary>
    [Fact]
    public void SeedIfEmpty_does_not_replace_the_furniture_someone_edited_to_give_the_family_beds()
    {
        var (repository, _) = EmptyRepository();
        var edited = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        edited.Remove("FamilyBeds");
        edited["Furnishings"]!["-1"] = new JsonArray("bed", "table");
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = edited.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);

        Assert.Equal(1, repository.FindLatestVersion(FirstPresetId())!.Version);
    }

    /// <summary>#688, #202 e #192: todo mundo do menu tem o universo padrão, a presença e o costume do casamento da época dele; o preset gravado antes dele ganha uma versão nova, com o resto intacto.</summary>
    [Theory]
    [InlineData("Cosmos")]
    [InlineData("Presence")]
    [InlineData("Marriage")]
    [InlineData("Dearth")]
    [InlineData("PoolLife")]
    [InlineData("Extraordinary")] // #697
    public void SeedIfEmpty_gives_every_preset_the_new_block_and_upgrades_a_stored_one_without_it(string block)
    {
        Assert.All(SeededPayloads(), json => Assert.NotNull(JsonNode.Parse(json)![block]));
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        old.Remove(block);
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.True(upgraded.Remove(block));
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#311: o mesmo para o planeta com clima, no preset que já tinha o universo; o editado e o que escolheu outro céu ficam.</summary>
    [Theory]
    [InlineData(null, 2)]
    [InlineData("InitialPopulation", 1)]
    [InlineData("Cosmos", 1)]
    [InlineData("Climate", 2)]
    public void SeedIfEmpty_gives_the_living_planet_only_to_an_untouched_preset(string? edited, int version)
    {
        Assert.All(SeededPayloads(), json => Assert.NotNull(JsonNode.Parse(json)!["Climate"]!["Weather"]!["Planet"]!["Atmosphere"]));
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        old["Climate"]!["Weather"]!.AsObject().Remove("Planet");
        if (edited == "Cosmos") old["Cosmos"] = new JsonObject { ["Enabled"] = false };
        else if (edited == "Climate") { old.Remove("Climate"); old["InitialPopulation"] = 77; } // editado e de antes do clima: ganha o tempo, não o planeta
        else if (edited is not null) old[edited] = 77;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(version, latest.Version);
        Assert.Equal(edited is null, JsonNode.Parse(latest.PayloadJson)!["Climate"]!["Weather"]!.AsObject().ContainsKey("Planet"));
    }

    /// <summary>#688: o preset antigo e nunca editado (região de 5 células, sem ritmo, clima nem hora de começo de hoje) também ganha o universo, e a
    /// região dele fica como estava.</summary>
    [Fact]
    public void SeedIfEmpty_gives_the_universe_to_an_old_preset_nobody_edited()
    {
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        foreach (var key in new[] { "Cosmos", "Fire", "Players", "StartHour", "Climate", "Rhythm" }) old.Remove(key);
        old["RoutineSlots"] = new JsonArray();
        old["RegionSize"] = 5;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!;
        Assert.NotNull(upgraded["Cosmos"]);
        Assert.NotNull(upgraded["Climate"]!["Weather"]!["Planet"]);
        Assert.NotNull(upgraded["Players"]);
        Assert.Equal(5, (int)upgraded["RegionSize"]!);
    }

    /// <summary>#209, #210 e #688: o preset gravado antes dos três blocos ganha os três numa partida só, numa versão nova.</summary>
    [Fact]
    public void SeedIfEmpty_gives_a_stored_preset_without_the_player_block_the_fire_and_the_universe_all_at_once()
    {
        var (repository, _) = EmptyRepository();
        var today = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        var old = today.DeepClone().AsObject();
        Assert.True(old.Remove("Players") && old.Remove("Fire") && old.Remove("Cosmos"), "o preset de hoje traz os três blocos");
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);

        var first = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(2, first.Version);
        Assert.True(JsonNode.DeepEquals(today, JsonNode.Parse(first.PayloadJson)), "os três blocos entram na primeira partida");
        DefaultPeriodSeeder.SeedIfEmpty(repository);
        Assert.Equal(2, repository.FindLatestVersion(FirstPresetId())!.Version);
    }

    /// <summary>#317: o preset gravado com o planeta de antes das tempestades (ou só do vendaval) ganha as regras numa versão nova, só se ninguém o editou.</summary>
    [Theory]
    [InlineData(false, "nada")]
    [InlineData(false, "vento")]
    [InlineData(false, "vendaval")]
    [InlineData(true, "nada")]
    [InlineData(true, "vento")]
    [InlineData(true, "vendaval")]
    public void SeedIfEmpty_gives_the_storm_rules_to_a_stored_planet_only_if_nobody_edited_it(bool edited, string had)
    {
        var (repository, _) = EmptyRepository();
        var today = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        var old = today.DeepClone().AsObject();
        var air = old["Climate"]!["Weather"]!["Planet"]!["Atmosphere"]!.AsObject();
        Assert.NotEmpty(air["Storms"]!["Gale"]!.AsObject()); // o preset de hoje liga a regra
        if (had == "nada") air.Remove("Storms");
        else if (had == "vento") air["Storms"]!.AsObject().Remove("Gale");
        else air["Storms"]!["Gale"] = new JsonObject(); // #317, antes do vento do ciclone e do aviso (#966)
        if (edited) old["Climate"]!["Weather"]!["LatitudeDeg"] = 25;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(edited ? 1 : 2, latest.Version);
        Assert.True(JsonNode.DeepEquals(edited ? old : today, JsonNode.Parse(latest.PayloadJson)));
    }

    /// <summary>#202 e seguintes: o preset gravado antes do universo, do planeta e dos blocos que vieram depois ganha todos numa partida só.</summary>
    [Fact]
    public void SeedIfEmpty_gives_a_stored_preset_every_missing_block_at_once()
    {
        var (repository, _) = EmptyRepository();
        var today = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        var old = today.DeepClone().AsObject();
        Assert.True(old.Remove("Cosmos") && old.Remove("Presence") && old.Remove("Dearth") && old.Remove("PoolLife") && old.Remove("Extraordinary") && old["Climate"]!["Weather"]!.AsObject().Remove("Planet"), "o preset de hoje traz todos");
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(2, latest.Version);
        Assert.True(JsonNode.DeepEquals(today, JsonNode.Parse(latest.PayloadJson)));
    }

    /// <summary>#688: o preset que nasceu com o primeiro universo (vazio, tudo da semente) ganha o de hoje, com asteroides e anéis em casa; o que
    /// alguém mudou no universo fica.</summary>
    [Theory]
    [InlineData("{}", true)]
    [InlineData("sem Events", true)] // o de antes da #697
    [InlineData("sem Glow", true)] // o de antes da #1181
    [InlineData("sem Craft", true)] // o de antes da #1179: quem fugia sempre chegava
    [InlineData("""{"Seed":9}""", false)]
    public void SeedIfEmpty_changes_the_first_universe_only_if_nobody_edited_it(string stored, bool changes)
    {
        var (repository, _) = EmptyRepository();
        var today = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        var old = today.DeepClone().AsObject();
        if (stored == "sem Events") Assert.True(old["Cosmos"]!.AsObject().Remove("Events"));
        else if (stored == "sem Glow") Assert.True(old["Cosmos"]!["Events"]!["Exodus"]!["Craft"]!.AsObject().Remove("Glow"));
        else if (stored == "sem Craft") Assert.True(old["Cosmos"]!["Events"]!["Exodus"]!.AsObject().Remove("Craft"));
        else old["Cosmos"] = JsonNode.Parse(stored);
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(FirstPresetId())!;
        Assert.Equal(changes ? 2 : 1, latest.Version);
        Assert.True(JsonNode.DeepEquals(changes ? today : old, JsonNode.Parse(latest.PayloadJson)));
    }

    /// <summary>#688: o preset que alguém editou, mesmo guardado com o nome do preset, não é regravado para ganhar o universo.</summary>
    [Theory]
    [InlineData("Cosmos")]
    [InlineData("Presence")]
    [InlineData("Dearth")]
    [InlineData("PoolLife")]
    public void SeedIfEmpty_does_not_give_the_new_block_to_a_preset_someone_edited(string block)
    {
        var (repository, _) = EmptyRepository();
        var edited = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(FirstPresetId()))!.AsObject();
        edited.Remove(block);
        edited["InitialPopulation"] = 77;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = edited.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);

        Assert.Equal(1, repository.FindLatestVersion(FirstPresetId())!.Version);
    }

    [Fact]
    public void SeedIfEmpty_names_every_workplace_type_of_every_builtin_preset_and_upgrades_a_stored_one_without_names()
    {
        // #225: o assistente e as fichas diziam "tipo 1/2"; o nome é dado do período (o motor decide só pelo id)
        foreach (var json in SeededPayloads())
        {
            var world = ScenarioLoaderV2.LoadWorld(json).Value.World;
            var catalog = PeriodCatalog.From(PeriodDefinitionValidator.Validate(json).Value!);
            var names = catalog.Descriptors.LocationType.ToDictionary(d => d.Id, d => d.Name);
            foreach (var workplace in world.Workplaces)
                Assert.True(names.ContainsKey(workplace.LocationType.Id), $"local de trabalho tipo {workplace.LocationType.Id} sem nome");
            Assert.Equal("Lavoura", names[1]);
            Assert.Equal("Ferraria", names[2]);
        }

        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        Assert.True(old["Descriptors"]!.AsObject().Remove("LocationType"));
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.Equal(3, upgraded["Descriptors"]!["LocationType"]!.AsArray().Count); // lavoura, ferraria e lenheiro (#189)
        upgraded["Descriptors"]!.AsObject().Remove("LocationType");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#666: o preset gravado com os locais de trabalho do código em pontos exatos ganha os "perto de" numa versão nova; o que alguém editou fica.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SeedIfEmpty_moves_the_stored_workplaces_off_the_street_unless_someone_edited_them(bool edited)
    {
        var (fresh, _) = EmptyRepository();
        DefaultPeriodSeeder.SeedIfEmpty(fresh);
        var old = JsonNode.Parse(fresh.FindLatestVersion(FirstPresetId())!.PayloadJson)!.AsObject(); // os pontos são os do próprio período
        var (repository, _) = EmptyRepository();
        foreach (var place in old["Workplaces"]!.AsArray()) Assert.True(place!.AsObject().Remove("Near"));
        if (edited) old["Workplaces"]![0]!["Treasury"] = 123;
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(edited ? 1 : 2, latest.Version);
        var now = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        foreach (var place in now["Workplaces"]!.AsArray()) Assert.Equal(!edited, place!.AsObject().Remove("Near"));
        Assert.True(JsonNode.DeepEquals(old, now), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#534: o preset gravado antes da forma feminina do ofício ganha "Lavradora"/"Artesã" numa versão nova; o resto do payload fica intacto
    /// e a segunda partida não cria outra versão.</summary>
    [Fact]
    public void SeedIfEmpty_gives_a_preset_stored_without_the_feminine_trade_names_a_new_version_with_them()
    {
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        foreach (var bias in old["Dynamics"]!["ProfessionBiases"]!.AsArray().OfType<JsonObject>()) bias.Remove("NameFemale");
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var catalog = PeriodCatalog.From(PeriodDefinitionValidator.Validate(latest.PayloadJson).Value!);
        Assert.Equal("Lavradora", catalog.ProfessionNamesFemale![1]);
        Assert.Equal("Artesã", catalog.ProfessionNamesFemale[2]);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        foreach (var bias in upgraded["Dynamics"]!["ProfessionBiases"]!.AsArray().OfType<JsonObject>()) bias.Remove("NameFemale");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    [Fact]
    public void Workplace_type_names_do_not_change_the_world_hash()
    {
        foreach (var json in SeededPayloads())
        {
            var bare = JsonNode.Parse(json)!.AsObject();
            Assert.True(bare["Descriptors"]!.AsObject().Remove("LocationType"));
            Assert.Equal(LoadHash(bare.ToJsonString()), LoadHash(json));
        }
    }

    [Fact]
    public void SeedIfEmpty_swaps_the_global_hour_table_of_a_stored_preset_for_the_personal_rhythm_as_a_new_version()
    {
        // #282 (ADR-0065): o mundo grande gravado com a tabela global (RoutineSlots) passa ao ritmo de cada pessoa; o resto fica intacto
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        Assert.True(old.Remove("Rhythm"), "o preset de hoje traz o ritmo");
        old["RoutineSlots"] = new JsonArray(
            new JsonObject { ["ProfessionId"] = 1, ["Stage"] = "Adult", ["HourStart"] = 6, ["HourEnd"] = 14, ["Action"] = "Work" },
            new JsonObject { ["ProfessionId"] = null, ["Stage"] = "Adult", ["HourStart"] = 0, ["HourEnd"] = 5, ["Action"] = "Sleep" });
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente: não cria uma terceira versão

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.False(upgraded.ContainsKey("RoutineSlots"));
        Assert.True(upgraded["Rhythm"]?["Shifts"] is JsonArray { Count: > 0 });
        upgraded.Remove("Rhythm");
        old.Remove("RoutineSlots");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    [Fact]
    public void SeedIfEmpty_gives_a_stored_preset_without_the_player_block_what_the_possessor_does_not_know_as_a_new_version()
    {
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        Assert.True(old.Remove("Players"), "o preset de hoje traz o bloco");
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.NotNull(upgraded["Players"]?["Possession"]?["Knowledge"]);
        upgraded.Remove("Players");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    /// <summary>#208: o preset de antes do curandeiro, com ou sem o bloco do jogador, vira o de hoje numa versão nova; o que alguém editou nos ofícios fica como está.</summary>
    [Theory]
    [InlineData(null, 2)]
    [InlineData("sem o bloco do jogador", 2)]
    [InlineData("sem a casa aquecida", 2)]
    [InlineData("ofício renomeado", 1)]
    public void SeedIfEmpty_gives_the_healer_the_belief_and_the_rite_to_a_stored_preset_only_if_nobody_edited_its_trades(string? how, int version)
    {
        var (repository, _) = EmptyRepository();
        var today = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        var old = today.DeepClone().AsObject();
        old.Remove("CultureValues");
        old["ProfessionIds"] = new JsonArray(1, 2, 4);
        old["Players"]!["Possession"]!.AsObject().Remove("Rite");
        old["Dynamics"]!["ProfessionBiases"]!.AsArray().RemoveAt(2);
        old["Dynamics"]!["SkillBiases"]!.AsArray().RemoveAt(2);
        if (how == "sem o bloco do jogador") old.Remove("Players");
        if (how == "sem a casa aquecida") Chill(old); // #189: os dois faltam no que foi gravado antes dela
        if (how == "ofício renomeado") old["Dynamics"]!["ProfessionBiases"]![0]!["Name"] = "Hortelão";
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(version, latest.Version);
        Assert.True(JsonNode.DeepEquals(version == 2 ? today : old, JsonNode.Parse(latest.PayloadJson)));
    }

    [Fact]
    public void SeedIfEmpty_gives_a_stored_rhythm_without_the_street_near_home_the_outdoors_rules_as_a_new_version()
    {
        // #594 (AD-403): o mundo gravado antes da rua perto de casa ganha Rhythm.Outdoors do dado; o resto do payload fica intacto
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        Assert.True(old["Rhythm"]!.AsObject().Remove("Outdoors"), "o preset de hoje traz a rua perto de casa");
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente: não cria uma terceira versão

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.True(upgraded["Rhythm"]?["Outdoors"] is JsonArray { Count: 3 });
        upgraded["Rhythm"]!.AsObject().Remove("Outdoors");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    [Fact]
    public void SeedIfEmpty_gives_a_stored_rhythm_blind_to_the_light_the_light_rules_as_a_new_version()
    {
        // #606: o mundo gravado antes de a cama seguir a luz ganha Rhythm.Light do dado; o resto do payload fica intacto
        var (repository, _) = EmptyRepository();
        var old = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        Assert.True(old["Rhythm"]!.AsObject().Remove("Light"), "o preset de hoje traz a luz");
        string periodId = FirstPresetId();
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = periodId,
            Version = 1,
            PayloadJson = old.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = FirstPresetSource(),
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente: não cria uma terceira versão

        var latest = repository.FindLatestVersion(periodId)!;
        Assert.Equal(2, latest.Version);
        var upgraded = JsonNode.Parse(latest.PayloadJson)!.AsObject();
        Assert.True(upgraded["Rhythm"]?["Light"]?["Stages"] is JsonArray { Count: 3 });
        upgraded["Rhythm"]!.AsObject().Remove("Light");
        Assert.True(JsonNode.DeepEquals(old, upgraded), "o resto do payload gravado tem de ficar intacto");
    }

    [Fact]
    public void SeedIfEmpty_never_touches_a_period_registered_by_an_operator_with_a_preset_id()
    {
        var (repository, _) = EmptyRepository();
        var payload = JsonNode.Parse(SeededPayloads()[0])!.AsObject();
        payload.Remove("Presentation");
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = FirstPresetId(),
            Version = 1,
            PayloadJson = payload.ToJsonString(),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = "operador",
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);

        Assert.Equal(1, repository.FindLatestVersion(FirstPresetId())!.Version);
    }

    private static string FirstPresetId() => "vila-pequena";
    private static string FirstPresetSource() => "Vila pequena";

    private static (SqlitePeriodTemplateRepository Repository, WorldDbContext Context) EmptyRepository()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        return (new SqlitePeriodTemplateRepository(context), context);
    }

    private static string LoadHash(string json)
    {
        var world = ScenarioLoaderV2.LoadWorld(json).Value.World;
        return WorldSnapshot.CanonicalHash(world);
    }

    private static List<string> SeededPayloads()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options;
        var context = new WorldDbContext(options);
        context.Database.Migrate();
        var repository = new SqlitePeriodTemplateRepository(context);
        DefaultPeriodSeeder.SeedIfEmpty(repository);
        return repository.ListLatestPerPeriod().Where(t => DefaultPeriodSeeder.PresetIds.Contains(t.PeriodId)).Select(t => t.PayloadJson).ToList();
    }

    /// <summary>#252: o período de dados (sandbox do casal) é semeado do arquivo embutido, uma vez, e o cartão diz que é de início rápido.</summary>
    [Fact]
    public void SeedIfEmpty_seeds_the_data_periods_from_the_embedded_file_once()
    {
        var (repository, _) = EmptyRepository();

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var template = repository.FindLatestVersion("sandbox-casal")!;
        Assert.Equal(1, template.Version);
        Assert.Equal(DefaultPeriodSeeder.DataPayloadFor("sandbox-casal"), template.PayloadJson);
        var card = PeriodCards.From(template.PeriodId, template.Source, template.PayloadJson);
        Assert.Equal("Sandbox: casal", card.Name);
        Assert.True(card.QuickStart);
        Assert.Equal(8, card.InitialPopulation); // o casal, o comerciante do mercado (#258), o marceneiro da loja de móveis (#264), os três vizinhos (#272) e Paulo, o ofício de reparos (#431, AD-352)
        Assert.Equal(1, card.SettlementCount);
        Assert.All(DefaultPeriodSeeder.PresetIds, id => Assert.False(PeriodCards.From(id, "", DefaultPeriodSeeder.PayloadFor(id)).QuickStart));
        Assert.True(PeriodDefinitionValidator.Validate(template.PayloadJson).IsSuccess);
    }

    /// <summary>#812: um período novo é só um arquivo em <c>scenarios/periods</c> com nome para mostrar; os cenários de exemplo, sem nome, seguem fora do menu.</summary>
    [Fact]
    public void The_menu_periods_are_the_files_that_have_a_name_to_show()
    {
        var files = Directory.GetFiles(Path.Combine(RepoRoot(), "scenarios", "periods"), "*.json")
            .Select(f => (Id: Path.GetFileNameWithoutExtension(f), Json: File.ReadAllText(f))).ToList();

        Assert.Equal(DefaultPeriodSeeder.InMenu(files), DefaultPeriodSeeder.DataPeriodIds); // o que está na pasta é o que foi embutido
        Assert.Contains("sandbox-casal", DefaultPeriodSeeder.DataPeriodIds);
        Assert.DoesNotContain("medieval", DefaultPeriodSeeder.DataPeriodIds);
        Assert.Equal(["antes", "novo"], DefaultPeriodSeeder.InMenu(
            [("novo", """{"Presentation":{"Name":"Novo"}}"""), ("exemplo", """{"Presentation":{"Wardrobe":"modern"}}"""), ("antes", """{"Presentation":{"Name":"Antes"}}""")]));
    }

    /// <summary>#812: cada um deles abre com os pacotes que pede, e nenhum toma o id de um período do código.</summary>
    [Fact]
    public void Every_data_period_opens_with_the_packs_it_asks_for()
    {
        var packs = new LivingWorld.Api.Packs.PackLibrary(null);
        Assert.Empty(DefaultPeriodSeeder.DataPeriodIds.Intersect(DefaultPeriodSeeder.PresetIds));
        foreach (var id in DefaultPeriodSeeder.DataPeriodIds)
        {
            var opened = packs.Open(DefaultPeriodSeeder.DataPayloadFor(id)!);
            Assert.True(opened.IsSuccess, $"{id}: {opened.Error}");
            var world = ScenarioLoaderV2.LoadWorld(opened.Value!);
            Assert.True(world.IsSuccess, $"{id}: {world.Error}");
        }
    }

    [Fact]
    public void A_data_period_changed_in_the_file_gets_a_new_version_and_an_operator_registration_is_never_touched()
    {
        var (repository, _) = EmptyRepository();
        string payload = DefaultPeriodSeeder.DataPayloadFor("sandbox-casal")!;
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = "sandbox-casal",
            Version = 1,
            PayloadJson = payload.Replace("\"Seed\": 252", "\"Seed\": 1"),
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = "Sandbox: casal",
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);

        Assert.Equal(2, repository.FindLatestVersion("sandbox-casal")!.Version); // o arquivo mudou: versão nova

        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = "sandbox-casal",
            Version = 3,
            PayloadJson = "{}",
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = "operador",
        });
        DefaultPeriodSeeder.SeedIfEmpty(repository);
        Assert.Equal(3, repository.FindLatestVersion("sandbox-casal")!.Version);
    }

    private sealed class Logged : Microsoft.Extensions.Logging.ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel level) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel level, Microsoft.Extensions.Logging.EventId id, TState state, Exception? error, Func<TState, Exception?, string> text) =>
            Lines.Add(text(state, error));
    }

    /// <summary>#812: um arquivo de período ruim fica de fora com o motivo no log; os outros entram.</summary>
    [Fact]
    public void A_bad_period_file_is_left_out_with_the_reason_and_the_others_get_in()
    {
        var (repository, _) = EmptyRepository();
        string good = DefaultPeriodSeeder.DataPayloadFor("sandbox-casal")!;
        var narrow = System.Text.Json.Nodes.JsonNode.Parse(good)!.AsObject();
        narrow.Remove("Width");
        var badPacks = System.Text.Json.Nodes.JsonNode.Parse(good)!.AsObject();
        badPacks["Packs"] = "vigia-do-farol";
        var missingPack = System.Text.Json.Nodes.JsonNode.Parse(good)!.AsObject();
        missingPack["Packs"] = new System.Text.Json.Nodes.JsonArray("sumido");
        (string Id, string Json)[] files = [("cortado", good[..200]), ("lista", "[]"), ("repetido", """{"Presentation":{"Wardrobe":"modern"},"Presentation":{"Name":"Repetido"}}"""), ("sem-largura", narrow.ToJsonString()), ("pacotes-tortos", badPacks.ToJsonString()),
            ("exemplo", "{}"), ("falta-pacote", missingPack.ToJsonString()), ("vale", good)];
        var log = new Logged();

        Assert.Equal(["falta-pacote", "pacotes-tortos", "sem-largura", "vale"], DefaultPeriodSeeder.InMenu(files)); // e ler os nomes não lança: é o que roda ao subir o servidor
        DefaultPeriodSeeder.SeedDataPeriods(repository, files, new LivingWorld.Api.Packs.PackLibrary(null), log);

        Assert.Equal(["falta-pacote", "vale"], repository.ListLatestPerPeriod().Select(t => t.PeriodId)); // o que só pede um pacote que falta aparece: a prévia diz qual
        Assert.Equal(5, log.Lines.Count);
        foreach (var (id, reason) in new[] { ("cortado", ""), ("lista", ""), ("repetido", "Presentation"), ("sem-largura", "Width: campo obrigatório"), ("pacotes-tortos", "Packs: lista de ids") })
            Assert.Contains(log.Lines, line => line.StartsWith($"Período {id} fora do menu", StringComparison.Ordinal) && line.Contains(reason));
    }

    /// <summary>#812: trocar o nome que a tela mostra não solta quem já jogou das versões novas do arquivo.</summary>
    [Fact]
    public void A_renamed_data_period_still_gets_its_new_versions()
    {
        var (repository, _) = EmptyRepository();
        string first = DefaultPeriodSeeder.DataPayloadFor("sandbox-casal")!;
        string renamed = first.Replace("\"Sandbox: casal\"", "\"Casal do subúrbio\"");
        Assert.NotEqual(first, renamed);
        void Seed(string id, string json) => DefaultPeriodSeeder.SeedDataPeriods(repository, [(id, json)]);

        Seed("novo", first);
        Seed("novo", renamed);
        Seed("novo", renamed); // idempotente
        Assert.Equal((2, renamed), (repository.FindLatestVersion("novo")!.Version, repository.FindLatestVersion("novo")!.PayloadJson));

        void Stored(string id, string source) => repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = id,
            Version = 1,
            PayloadJson = first,
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = source,
        });
        Stored("sandbox-casal", "Sandbox: casal"); // gravado antes da #812
        Seed("sandbox-casal", renamed);
        Assert.Equal(2, repository.FindLatestVersion("sandbox-casal")!.Version);

        Stored("de-alguem", "Sandbox: casal"); // cadastro do operador, com o mesmo nome do arquivo
        Seed("de-alguem", renamed);
        Assert.Equal(1, repository.FindLatestVersion("de-alguem")!.Version);
    }

    private static string RepoRoot()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(at.FullName, "LivingWorld.sln"))) at = at.Parent!;
        return at.FullName;
    }
}
