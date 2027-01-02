using System.Text.Json.Nodes;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Packs.Arcana;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#1371: ligar a magia no criador (escolher o pacote) dá, em qualquer período, um mundo mágico inteiro: parecido entre os mundos, nunca igual, sem faltar lugar nenhum.</summary>
public partial class ArcanaTests
{
    /// <summary>Loja de varinha, escola, banco, conselho, vassouras, segunda escola, prisão, livraria, roupas, taverna, estação e a casa das feras.</summary>
    private static readonly int[] Always = [10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 135];

    public static TheoryData<string> Periods()
    {
        var data = new TheoryData<string>();
        foreach (var file in Directory.GetFiles(Path.Combine(Cities.SandboxFixtures.RepoRoot(), "scenarios", "periods"), "*.json").Order(StringComparer.Ordinal)) data.Add(Path.GetFileNameWithoutExtension(file));
        return data;
    }

    [Theory]
    [MemberData(nameof(Periods))]
    public void Every_period_with_the_pack_gets_the_whole_magic_world_furnished(string period)
    {
        var world = World(period, null);
        var study = world.Extraordinary.Study!;
        foreach (int type in Always)
        {
            var place = Assert.Single(world.Workplaces, w => w.LocationType.Id == type);
            var building = world.FindBuilding(place.Building!.Value)!;
            Assert.True(building.Shape is not null, $"{period}: {type} sem planta");
            Assert.True(LivingWorld.Simulation.Cities.CityOccupancy.ResolveGrownBounds(world, world.FindCity(building.City)!, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(world, building.City)).Bounds.Contains(building.Position!.Value), $"{period}: {type} fora do limite da cidade, ninguém o veria");
            var pieces = HomeFurniture.Of(building, world.ObjectCatalog!).Where(p => p.Id.StartsWith("arcana-", StringComparison.Ordinal)).ToList();
            Assert.True(pieces.Count >= 3 && pieces.Count(p => p.Spot is null) * 10 <= pieces.Count, $"{period}: {type} ({building.Shape!.Value.Width}×{building.Shape.Value.Depth}×{building.Shape.Value.Floors} em {building.Position}) tem {pieces.Count} móveis, sem lugar {string.Join(' ', pieces.Where(p => p.Spot is null).Select(p => p.Id))}");
            Assert.Contains(pieces, p => p.Spot is not null && world.ObjectCatalog!.Find(p.Id)!.Uses!.Any(u => u.Effects.Count > 0 || u.Toggle is not null || u.DurationMin > 1));
            if (type != 20) Assert.Contains(study.Hidden, h => h.Has(place.Location)); // só a estação está à vista de todos
            else Assert.DoesNotContain(study.Hidden, h => h.Has(LivingWorld.Simulation.Players.PlayerGround.DoorOf(building)!.Value.Doorstep)); // e a soleira dela é de todos
        }

        var line = study.Society!.Line!;
        Assert.Contains(study.Hidden, h => h.Has(line.From));
        Assert.Contains(study.Hidden, h => h.Has(line.To));
        Assert.True(world.Map.TryGetCell(line.From, out var platform) && !platform.HasWater);
        Assert.Equal(2, study.Society.Schools.Count);
        Assert.All(study.Society.Schools, s => Assert.InRange(s.Houses.Count, 2, 5));
        Assert.Equal(study.Society.Schools.Count, study.Society.Schools.Select(s => s.Name).Distinct().Count());
        Assert.NotNull(world.Presentation!.Rails);
        Assert.True(Always.All(t => world.Presentation.Places!.Any(p => p.Type == t)));
    }

    /// <summary>#1440: um poder que anda com o próprio desenho entra no mundo mágico sem apagar o castelo, as lojas e o trem: nem no cenário, nem dado a alguém depois.</summary>
    [Fact]
    public void A_power_with_its_own_look_leaves_every_place_standing()
    {
        const string power = """{"Id":"estrela","Source":"x","Mode":"Active","Reliability":"Guaranteed","Effects":["combat.projectile:frio:20:30:5"],"Cast":{"EffectId":"estrela"},"Look":{"effects":[{"id":"estrela","kind":"projectile","colors":["9fe3ff"]}]}}""";
        var root = JsonNode.Parse(Packed("ladeira-das-andorinhas", null))!;
        root["Extraordinary"]!["Descriptors"]!.AsArray().Add(JsonNode.Parse(power));
        var plain = World("ladeira-das-andorinhas", null);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.NotEmpty(plain.Presentation!.Places!);
        int effects = plain.Presentation.Effects.Count;
        Same(loaded.Value.World.Presentation!);

        var brought = LivingWorld.Simulation.Extraordinary.Catalog.PowerParcel.Bring(plain, LivingWorld.Simulation.Extraordinary.Catalog.PowerParcel.Of(JsonNode.Parse(power)!.AsObject()));
        Assert.True(brought.IsSuccess, brought.Error);
        Same(plain.Presentation!);

        void Same(LivingWorld.Simulation.Packs.Presentation.WorldPresentation shown)
        {
            Assert.Equal(effects + 1, shown.Effects.Count);
            var before = World("ladeira-das-andorinhas", null).Presentation!;
            Assert.Equal(before.Places!.Select(p => (p.Type, p.Kind)), shown.Places!.Select(p => (p.Type, p.Kind)));
            Assert.Equal(before.Rails!.Count, shown.Rails!.Count);
        }
    }

    [Fact]
    public void The_same_seed_is_the_same_world_and_another_seed_is_another()
    {
        string first = Expanded(5), again = Expanded(5);
        Assert.Equal(first, again);
        var names = Enumerable.Range(1, 8).Select(seed => Names(Expanded(seed))).ToList();
        Assert.Equal(names.Count, names.Distinct().Count());
    }

    [Fact]
    public void Every_magic_world_has_its_own_relics_grand_master_and_dark_lord()
    {
        var names = Enumerable.Range(1, 6).Select(seed =>
        {
            var society = JsonNode.Parse(Expanded(seed))!["Extraordinary"]!["Study"]!["Society"]!;
            return string.Join('|', society["Relics"]!["Items"]!.AsArray().Select(r => (string)r!["Name"]!).Append((string)society["Figures"]!["Head"]!["Title"]!).Append((string)society["Figures"]!["Lord"]!["Assumed"]!));
        }).ToList();
        Assert.True(names.Distinct().Count() >= 5, string.Join('\n', names));
        var study = World("campina-do-poente", 3).Extraordinary.Study!.Society!;
        Assert.Equal((3, true, true), (study.Relics!.Items.Count, study.Robes!.Styles.Count > 5, study.Figures is { Head: not null, Lord: not null }));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void The_hills_of_any_seed_have_room_for_every_place_away_from_the_town(int seed)
    {
        var made = ArcanaGenesis.Expand(Packed("vale-da-serra", seed));
        Assert.True(made.IsSuccess, made.Error);
        var root = JsonNode.Parse(made.Value!)!;
        var town = root["Cities"]![0]!;
        var spots = root["Workplaces"]!.AsArray().Where(w => Always.Contains((int)w!["LocationTypeId"]!)).ToList();
        Assert.Equal(Always.Length, spots.Count);
        Assert.All(spots, w => Assert.True(Math.Max(Math.Abs((int)w!["X"]! - (int)town["X"]!), Math.Abs((int)w["Y"]! - (int)town["Y"]!)) >= 9, $"semente {seed}: {w}"));
    }

    [Fact]
    public void Without_the_block_the_scenario_is_untouched_and_a_wrong_field_is_refused()
    {
        string plain = PackFixtures.Read("periods", "medieval.json");
        Assert.Same(plain, ArcanaGenesis.Expand(plain).Value);
        Assert.Contains("Arcana.Castelo", ArcanaGenesis.Expand("""{"Arcana": {"Enabled": true, "Castelo": 1}}""").Error);
        Assert.Contains("Extraordinary.Study", ArcanaGenesis.Expand("""{"Arcana": {"Enabled": true}}""").Error);
    }

    /// <summary>#1440: «Arcana» também é nome de cidade, de gente e de poder: sem o bloco, o mundo nasce comum.</summary>
    [Fact]
    public void A_city_called_like_the_block_does_not_turn_the_magic_on()
    {
        var root = JsonNode.Parse(PackFixtures.Read("periods", "campina-do-poente.json"))!.AsObject();
        root.Remove(PeriodPacks.Key);
        root["Cities"]![0]!["Name"] = ArcanaPackBlock.Key;
        string named = root.ToJsonString();
        var made = ArcanaGenesis.Expand(named);
        Assert.True(made.IsSuccess, made.Error);
        Assert.Equal(named, made.Value);
        var loaded = ScenarioLoaderV2.LoadWorld(named);
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.Null(loaded.Value.World.Extraordinary.Study);
    }

    /// <summary>#1440: quem editou, errou e desligou a magia não fica com um mundo que não nasce; ligar de novo mostra o que falta acertar.</summary>
    [Theory]
    [InlineData("""{"Coin": [{"Name": "sol", "Worth": 2}]}""", "a menor peça vale 1")]
    [InlineData("""{"Enabled": false, "Houses": {"school": [{"Name": "A", "Trait": "Loyalty"}, {"Name": "B", "Trait": "Loyalty"}]}}""", "lealdade")]
    public void A_wrong_edit_does_not_stop_a_world_with_the_magic_off(string edits, string warning)
    {
        var root = JsonNode.Parse(PackFixtures.Read("periods", "campina-do-poente.json"))!.AsObject();
        root.Remove(PeriodPacks.Key);
        root["Arcana"] = JsonNode.Parse(edits);
        var off = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(off.IsSuccess, off.Error);

        root["Arcana"]!["Enabled"] = true;
        Assert.Contains(warning, ArcanaGenesis.Expand(root.ToJsonString()).Error);
    }

    [Fact]
    public void A_place_number_the_player_already_uses_is_refused_with_its_name()
    {
        var root = JsonNode.Parse(Packed("campina-do-poente", 5))!;
        root["Descriptors"]!["LocationType"]!.AsArray().Add(JsonNode.Parse("""{"Id": 16, "Name": "Hospital"}"""));
        Assert.Contains("16 («Hospital»)", ArcanaGenesis.Expand(root.ToJsonString()).Error);
    }

    /// <summary>#1369: o número de uma loja sorteada já pode ser de um mercado do cenário. A loja ganha outro, com planta e feitio, e o mercado continua o que era, em qualquer semente.</summary>
    [Theory]
    [InlineData("campina-do-poente")]
    [InlineData("noite-do-berco")]
    public void A_drawn_shop_never_takes_the_number_of_a_place_of_the_scenario(string period)
    {
        var own = Labels(JsonNode.Parse(Packed(period, 1))!);
        int moved = 0;
        foreach (int seed in Enumerable.Range(1, 12)) // na Campina, a loja do 24 sai nas sementes 4, 6, 10 e 11
        {
            var made = ArcanaGenesis.Expand(Packed(period, seed));
            Assert.True(made.IsSuccess, $"semente {seed}: {made.Error}");
            var root = JsonNode.Parse(made.Value!)!;
            var all = Labels(root);
            Assert.All(own, label => Assert.Equal(label.Value, all[label.Key]));
            var added = all.Keys.Except(own.Keys).ToList();
            Assert.Equal(Always.Length + 2, added.Count); // os obrigatórios e duas lojas sorteadas
            Assert.All(added, type => Assert.Single(root["Workplaces"]!.AsArray(), w => (int)w!["LocationTypeId"]! == type));
            Assert.All(added, type => Assert.Contains(root["Presentation"]!["places"]!.AsArray(), l => (int)l!["type"]! == type));
            Assert.All(added, type => Assert.NotNull(root["Rooms"]!["plans"]![type.ToString(System.Globalization.CultureInfo.InvariantCulture)]));
            moved += added.Count(type => type > 24 && type != 135); // a casa das feras é 135 em todo mundo
        }

        Assert.Equal(period == "campina-do-poente", moved > 0); // ali o 24 é o Armazém da Parada; na noite do berço nenhum número se repete

        static Dictionary<int, string> Labels(JsonNode root) => root["Descriptors"]!["LocationType"]!.AsArray().ToDictionary(d => (int)d!["Id"]!, d => (string)d!["Name"]!);
    }

    private static string Names(string json)
    {
        var root = JsonNode.Parse(json)!;
        return string.Join('|', root["Extraordinary"]!["Study"]!["Society"]!["Schools"]!.AsArray().Select(s => (string)s!["Name"]!).Concat(root["Descriptors"]!["LocationType"]!.AsArray().Select(d => (string)d!["Name"]!)));
    }

    private static string Expanded(int seed)
    {
        var made = ArcanaGenesis.Expand(Packed("campina-do-poente", seed));
        Assert.True(made.IsSuccess, $"semente {seed}: {made.Error}");
        return made.Value!;
    }

    private static string Packed(string period, int? seed)
    {
        var root = JsonNode.Parse(PackFixtures.Read("periods", $"{period}.json"))!.AsObject();
        // como no menu: o pacote que o período já pede fica marcado, e o de magia soma com ele
        var ids = (root[PeriodPacks.Key]?.AsArray() ?? []).Select(p => (string)p!).Append("varinha-e-vassoura").Distinct().ToList();
        root.Remove(PeriodPacks.Key);
        if (seed is { } s) root["Seed"] = s;
        var packed = WorldPackMerger.Apply(root.ToJsonString(), [.. ids.Select(id => WorldPack.Parse(PackFixtures.Read("packs", id, "pack.json")).Value!)]);
        Assert.True(packed.IsSuccess, packed.Error);
        return packed.Value!.Json;
    }

    private static WorldState World(string period, int? seed)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Packed(period, seed));
        Assert.True(loaded.IsSuccess, $"{period}: {loaded.Error}");
        return loaded.Value.World;
    }
}
