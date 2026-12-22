using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Population;
using LivingWorld.Infrastructure.EfCore;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Periods;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using Microsoft.EntityFrameworkCore;

namespace LivingWorld.Tests.Integration.Periods;

/// <summary>#646 (AD-414): o traje da pessoa que o criador monta sem escolher traje é o do ofício, pelo dado do período
/// (<c>Dynamics.ProfessionBiases[].Outfit</c>); a gravação mostrava "Clérigo" com o ofício "Artesã". A escolha do jogador vence; o
/// corpo sorteado pela mesma semente não muda com o dado; o preset gravado sem o traje ganha versão nova; traje fora do catálogo é recusado.</summary>
public class TradeOutfitTests
{
    private static (SqlitePeriodTemplateRepository Repository, WorldDbContext Context) EmptyRepository()
    {
        var connection = new Microsoft.Data.Sqlite.SqliteConnection("Data Source=:memory:");
        connection.Open();
        var context = new WorldDbContext(new DbContextOptionsBuilder<WorldDbContext>().UseSqlite(connection).Options);
        context.Database.Migrate();
        return (new SqlitePeriodTemplateRepository(context), context);
    }

    /// <summary>A Vila pequena do menu, como o seeder a grava.</summary>
    private static string SmallVillage()
    {
        var (repository, _) = EmptyRepository();
        DefaultPeriodSeeder.SeedIfEmpty(repository);
        return repository.FindLatestVersion("vila-pequena")!.PayloadJson;
    }

    private static string WithoutTradeDress(string payload)
    {
        var node = JsonNode.Parse(payload)!.AsObject();
        foreach (var bias in node["Dynamics"]!["ProfessionBiases"]!.AsArray().OfType<JsonObject>()) bias.Remove("Outfit");
        return node.ToJsonString();
    }

    private static (WorldState World, Guid City) Load(string payload)
    {
        var world = ScenarioLoaderV2.LoadWorld(payload).Value.World;
        return (world, world.ActiveCities().First().Id.Value);
    }

    private static Npc Made(WorldState world, CharacterSpec spec)
    {
        var made = CharacterBuilder.Resolve(world, "p", spec);
        Assert.True(made.IsSuccess, made.Error);
        return made.Value!.Npc;
    }

    [Fact]
    public void A_blank_outfit_is_the_dress_of_the_chosen_trade()
    {
        var (world, city) = Load(SmallVillage());
        var seen = new List<(int Trade, long Seed, int? Outfit)>();
        foreach (var (trade, dress) in new[] { (1, 0), (2, 1) }) // Lavrador(a): Camponês · Artesão/Artesã: Artesão
            for (long seed = 1; seed <= 6; seed++)
                seen.Add((trade, seed, Made(world, new CharacterSpec(city, Sex: Sex.Female, AgeYears: 27, Seed: seed, ProfessionId: trade)).Appearance!.Outfit));

        Assert.All(seen, s => Assert.Equal(s.Trade == 1 ? 0 : 1, s.Outfit));
    }

    [Fact]
    public void A_trade_drawn_by_the_world_dresses_its_own_outfit()
    {
        var (world, city) = Load(SmallVillage());
        var people = Enumerable.Range(1, 8).Select(seed => Made(world, new CharacterSpec(city, AgeYears: 30, Seed: seed))).ToList();

        Assert.All(people, n => Assert.Equal(world.PopulationCatalog.OutfitOf(n.Profession), n.Appearance!.Outfit));
    }

    [Fact]
    public void An_outfit_the_player_chose_wins_over_the_trade()
    {
        var (world, city) = Load(SmallVillage());

        var npc = Made(world, new CharacterSpec(city, AgeYears: 30, Seed: 3, ProfessionId: 2, Look: new CharacterLook(Outfit: 3)));

        Assert.Equal(3, npc.Appearance!.Outfit);
    }

    [Fact]
    public void The_trade_dress_does_not_change_the_body_the_same_seed_draws()
    {
        var payload = SmallVillage();
        var (dressed, city) = Load(payload);
        var (bare, bareCity) = Load(WithoutTradeDress(payload));

        var a = Made(dressed, new CharacterSpec(city, AgeYears: 30, Seed: 9, ProfessionId: 2));
        var b = Made(bare, new CharacterSpec(bareCity, AgeYears: 30, Seed: 9, ProfessionId: 2));

        Assert.Equal((a.Height, a.Weight, a.Appearance! with { Outfit = null }), (b.Height, b.Weight, b.Appearance! with { Outfit = null }));
    }

    [Fact]
    public void A_stored_preset_without_the_trade_dress_gets_it_as_a_new_version()
    {
        var (repository, _) = EmptyRepository();
        var old = WithoutTradeDress(SmallVillage());
        repository.Save(new LivingWorld.Infrastructure.Records.PeriodTemplateRecord
        {
            PeriodId = "vila-pequena",
            Version = 1,
            PayloadJson = old,
            CreatedAtUtc = DateTime.UnixEpoch,
            Source = "Vila pequena",
        });

        DefaultPeriodSeeder.SeedIfEmpty(repository);
        DefaultPeriodSeeder.SeedIfEmpty(repository); // idempotente

        var latest = repository.FindLatestVersion("vila-pequena")!;
        var catalog = ScenarioLoaderV2.LoadWorld(latest.PayloadJson).Value.World.PopulationCatalog;
        Assert.Equal((2, 0, 1), (latest.Version, catalog.OutfitOf(new ProfessionType(1)), catalog.OutfitOf(new ProfessionType(2))));
    }

    [Fact]
    public void An_outfit_outside_the_catalog_is_refused()
    {
        var node = JsonNode.Parse(SmallVillage())!.AsObject();
        node["Dynamics"]!["ProfessionBiases"]![0]!["Outfit"] = Appearance.OutfitCount;

        var loaded = PeriodDynamicsLoader.Load(node.ToJsonString());

        Assert.False(loaded.IsSuccess);
    }

    [Fact]
    public void The_outfit_is_named_in_the_sex_of_who_wears_it()
    {
        Assert.Equal(("Artesão", "Artesã", ""), (Appearance.OutfitName(1, Sex.Male), Appearance.OutfitName(1, Sex.Female), Appearance.OutfitName(null, Sex.Female)));
    }
}
