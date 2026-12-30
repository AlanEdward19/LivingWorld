using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>A vila do menu sem o bloco de poderes, com quem dá e um diário do que aconteceu.</summary>
internal sealed class GiftVillage
{
    public static readonly Lazy<IReadOnlyList<PowerSource>> Packs = new(() =>
        [.. Directory.GetDirectories(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "packs")).Order(StringComparer.Ordinal).Select(folder =>
        {
            var pack = WorldPack.Parse(PackFixtures.Read("packs", Path.GetFileName(folder), "pack.json")).Value!;
            return new PowerSource(pack.Id, pack.Name, pack.Blocks);
        })]);

    public WorldState World { get; }
    public WorldClock Clock { get; }
    public AllEvents Sink { get; } = new();
    public PlayerService Service { get; }
    public Npc Hero { get; }

    public GiftVillage(int hours = 34, JsonObject? period = null)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(PackFixtures.Edit(period?.ToJsonString() ?? DefaultPeriodSeeder.PayloadFor("vila-pequena"), root => root.Remove("Extraordinary")));
        Assert.True(loaded.IsSuccess, loaded.Error);
        World = loaded.Value.World;
        Clock = new WorldClock(loaded.Value.Clock.Systems, loaded.Value.Clock.MaxIterationsPerTick, Sink);
        Clock.Run(World, hours);
        Service = new PlayerService(Sink);
        Hero = World.Npcs.First(n => n.IsAlive && n.AgeYears(World.CurrentDate) is >= 20 and < 50);
    }

    /// <summary>A mesma vila, reaberta de um mundo salvo.</summary>
    public GiftVillage(WorldState saved)
    {
        World = saved;
        Clock = new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: saved.Extraordinary), sink: Sink);
        Service = new PlayerService(Sink);
        Hero = World.Npcs.First(n => n.IsAlive && n.AgeYears(World.CurrentDate) is >= 20 and < 50);
    }

    public TickContext Context => new(World, World.Rng, World.Scheduler, Sink);

    public Result<ExtraordinaryCarrierState> Give(string power, string origin = "acidente", Npc? to = null) =>
        Service.GivePower(World, "local", (to ?? Hero).Id, power, origin, ParcelOf(power, World));

    public static IReadOnlyList<PowerCatalogEntry> Catalog(WorldState world, params JsonObject[] own) => PowerCatalog.Build(world, Packs.Value, own);

    public static JsonObject? ParcelOf(string power, WorldState world) => Catalog(world).Single(e => e.Id == power).Parcel;
}
