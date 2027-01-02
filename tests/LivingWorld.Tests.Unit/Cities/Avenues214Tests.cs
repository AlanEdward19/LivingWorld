using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Geography;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#214: a avenida é dado do cenário (<c>"Kind": "Avenue"</c>): 12 m de pista e 3 m de calçada de cada lado; a rua, 6 m e 1,5 m.</summary>
public sealed class Avenues214Tests
{
    private static readonly string Scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");

    private static WorldState Town(string period)
    {
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(Scenarios, "periods", period + ".json"))).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(Scenarios, "packs", id, "pack.json"))).Value!).ToList();
        if (packs.Count > 0) json = WorldPackMerger.Apply(json, packs).Value!.Json;
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static string Map(string streets) =>
        $$"""
        { "Seed": 1, "Width": 12, "Height": 12, "RegionSize": 3, "TerrainIds": [1], "BiomeIds": [1], "ResourceIds": [],
          "CostWeights": { "Base": 1.0, "AltitudeWeight": 0.5, "TerrainWeight": { "1": 1.0 } },
          "Settlements": [{ "Name": "a", "X": 2, "Y": 2, "Streets": [{{streets}}] }],
          "Cells": { "Legend": { ".": {"Terrain": 1, "Biome": 1} }, "Rows": [{{string.Join(",", Enumerable.Repeat("\"12.\"", 12))}}] } }
        """;

    [Fact]
    public void The_kind_gives_the_width_the_scenario_leaves_out()
    {
        var map = MapScenarioLoader.Load(Map("""{ "X": 2, "Y": 1, "Depth": 10, "Kind": "Avenue" }, { "X": 0, "Y": 0, "Width": 12 }"""));

        Assert.True(map.IsSuccess, map.Error);
        var place = Assert.Single(map.Value!.Settlements);
        Assert.Equal(80, place.Avenues!.Count);
        Assert.Equal((2, 9), (place.Avenues.Min(c => c.X), place.Avenues.Max(c => c.X)));
        Assert.Equal(92, place.Streets.Count);
    }

    [Fact]
    public void An_unknown_kind_is_refused() =>
        Assert.Contains("Kind", MapScenarioLoader.Load(Map("""{ "X": 2, "Y": 1, "Kind": "Boulevard" }""")).Error);

    [Theory]
    [InlineData("noite-do-berco")]
    [InlineData("campina-do-poente")]
    public void The_avenues_of_the_big_city_have_the_real_width_and_no_building_on_them(string period)
    {
        var world = Town(period);
        var places = world.Map.Settlements.Where(s => s.Avenues is not null).ToList();
        var lanes = places.SelectMany(s => s.Avenues!).ToHashSet();
        var streets = places.SelectMany(s => s.Streets.Except(s.Walks ?? [])).ToHashSet(); // o calçadão da quadra passa por baixo do prédio dela
        Assert.NotEmpty(lanes);
        int walk = 0, sides = 0;
        foreach (var building in world.Buildings)
            if (building.Position is { } origin)
                foreach (var part in BuildingFootprintGenerator.Generate(building))
                    Assert.False(streets.Contains(new(origin.X + part.Cell.X, origin.Y + part.Cell.Y)), $"o prédio {building.Id.Value} (tipo {building.BuildingTypeId}), em {origin.X},{origin.Y}, está na rua");
        foreach (var cell in lanes)
        {
            Assert.True(Math.Min(Run(cell, 1, 0), Run(cell, 0, 1)) >= RoadKind.Avenue.Lanes, $"{cell.X},{cell.Y}: pista estreita");
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
            {
                CellCoord first = new(cell.X + dx, cell.Y + dy), second = new(cell.X + 2 * dx, cell.Y + 2 * dy);
                if (streets.Contains(first) || world.Map.TryGetCell(first, out var beside) && beside.HasWater) continue; // na ponte, o parapeito
                sides++;
                if (Paved(first) && Paved(second)) walk++;
            }
        }
        Assert.True(walk >= sides * 0.97, $"calçada de 3 m em {walk} de {sides} beiras");

        int Run(CellCoord cell, int dx, int dy)
        {
            int n = 1;
            for (var c = new CellCoord(cell.X + dx, cell.Y + dy); streets.Contains(c); c = new(c.X + dx, c.Y + dy)) n++;
            for (var c = new CellCoord(cell.X - dx, cell.Y - dy); streets.Contains(c); c = new(c.X - dx, c.Y - dy)) n++;
            return n;
        }

        bool Paved(CellCoord cell) => world.Ground!.IndexOf(cell) is >= 0 and var i && world.Ground.SurfaceAt(i) != GroundSurface.None;
    }

    /// <summary>A avenida que chega à cidade: a pista pintada está toda sobre a rua, e quem olha para ela tem a porta a 2 células da rua, no máximo (mais longe, a loja perde a vitrine). Vale para todo mundo que tem uma.</summary>
    [Fact]
    public void The_shops_by_the_road_into_town_stay_at_its_edge()
    {
        int roads = 0, shops = 0;
        foreach (var file in Directory.GetFiles(Path.Combine(Scenarios, "periods"), "*.json").Order())
        {
            var boulevards = (JsonNode.Parse(File.ReadAllText(file))!["Presentation"]?["highways"] as JsonArray ?? []).Where(h => h!["style"]?.ToString() == "boulevard").ToList();
            if (boulevards.Count == 0) continue;
            string period = Path.GetFileNameWithoutExtension(file);
            var world = Town(period);
            var streets = world.Map.Settlements.SelectMany(s => s.Streets.Except(s.Walks ?? [])).ToHashSet();
            foreach (var road in boulevards)
            {
                roads++;
                var band = RoadPath.CellsOf(road!["path"]!, road["width"]!.GetValue<int>(), world.Map.Width, world.Map.Height)!.ToHashSet();
                int from = road["from"]?.GetValue<int>() ?? 0; // o começo estreito, que a rua do povoado acompanha
                if (from == 0) Assert.True(band.IsSubsetOf(streets), $"{period}, {road["name"]}: faixa fora da rua em {band.Except(streets).FirstOrDefault()}");
                foreach (var building in world.Buildings)
                {
                    if (PlayerGround.DoorOf(building) is not { } at) continue;
                    var (door, dx, dy) = (at.Door, at.Doorstep.X - at.Door.X, at.Doorstep.Y - at.Door.Y);
                    int First(HashSet<CellCoord> cells) => Enumerable.Range(1, 15).FirstOrDefault(n => cells.Contains(new(door.X + dx * n, door.Y + dy * n)), 99);
                    if (First(band) == 99) continue;
                    shops++;
                    Assert.True(First(streets) <= 3, $"{period}, {road["name"]}: o prédio {building.Id.Value} (tipo {building.BuildingTypeId}), em {building.Position}, tem a porta a {First(streets) - 1} células da rua");
                }
            }
        }
        Assert.True(roads >= 4 && shops >= 30, $"{roads} avenidas, {shops} prédios");
    }
}
