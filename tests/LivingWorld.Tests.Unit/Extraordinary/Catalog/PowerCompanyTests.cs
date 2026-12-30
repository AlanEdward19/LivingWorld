using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Extraordinary.Realtime;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>#1368: o que vem junto com um poder dado é refeito por qualquer caminho: quem já tinha poder de nascença ou de objeto, quem o perde sem ninguém o tirar e
/// quem atravessa para outro universo.</summary>
public class PowerCompanyTests
{
    private const string Speed = "passo-do-poente", Sun = "corpo-de-outro-sol", Beam = "raio-de-quartzo", Glow = "lume-do-farol";
    private static readonly string Plain = PowerArena.Power("comum"), Source = PowerArena.Power("fonte", extra: "\"Energy\": { \"Max\": 100, \"Regen\": [\"base:300\"] }", mode: "Passive");

    private static string FromPack(string id) => GiftVillage.Packs.Value.SelectMany(p => (p.Blocks["Extraordinary"]?["Descriptors"] as JsonArray ?? []))
        .First(d => (string?)d!["Id"] == id)!.ToJsonString();

    /// <summary>A vila em que um objeto dá <paramref name="powers"/> a quem o porta, e essa pessoa.</summary>
    private static (PowerArena A, Npc Bearer) WithObject(string descriptors, params string[] powers)
    {
        var a = PowerArena.Of(3, $"{descriptors}, {Plain}", "comum", block: "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }], "
            + $"\"Powers\": {JsonSerializer.Serialize(powers)}, \"LifeHours\": 5000, \"Value\": 500 }}] }}");
        var bearer = a.World.FindNpc(new NpcId(Assert.Single(a.World.PowerOrigins!.Artifacts).BearerId))!;
        Assert.All(powers, p => Assert.Contains(p, a.World.CarrierOf(bearer.Id)!.PowerIds));
        return (a, bearer);
    }

    private static void Give(PowerArena a, Npc to, string power) =>
        Assert.True(a.Service.GivePower(a.World, "local", to.Id, power, "acidente", GiftVillage.ParcelOf(power, a.World)).IsSuccess, power);

    private static string BodyOf(WorldState world, Npc npc) =>
        $"{string.Join(',', world.CarrierOf(npc.Id)!.PowerIds)}|{PowerEnergy.MaxMilli(world, world.CarrierOf(npc.Id)!)}|{AttributeMechanic.ReactionSpeedMultiplier(world, npc)}";

    private static double Energy(WorldState world, NpcId id) => PowerEnergy.NowMilli(world, world.CarrierOf(id)!) / 1000.0;

    // --- quem já tinha poder ---

    [Theory]
    [InlineData(Glow, true, true)]
    [InlineData(Glow, true, false)]
    [InlineData(Glow, false, true)]
    [InlineData(Glow, false, false)]
    [InlineData(Beam, true, true)]
    [InlineData(Beam, false, true)]
    [InlineData(Beam, false, false)]
    public void What_the_person_already_had_asks_for_nothing_and_taking_the_gift_leaves_no_trace(string gift, bool tough, bool byObject)
    {
        string descriptors = tough ? $"{FromPack(Speed)}, {FromPack(Sun)}, {FromPack("clarao-do-poente")}" : FromPack(Speed);
        string[] had = tough ? [Speed, Sun] : [Speed];
        PowerArena a;
        Npc runner;
        if (byObject) (a, runner) = WithObject(descriptors, had);
        else
        {
            a = PowerArena.Of(3, descriptors, Speed);
            runner = a.Hero;
            if (tough) Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, runner.Id, Sun).IsSuccess);
        }
        string before = BodyOf(a.World, runner);
        double reflex = AttributeMechanic.ReactionSpeedMultiplier(a.World, runner);
        Give(a, runner, gift);
        Assert.DoesNotContain("corpo-de-corredor", a.World.CarrierOf(runner.Id)!.PowerIds);
        if (tough || gift == Glow) Assert.Equal(reflex, AttributeMechanic.ReactionSpeedMultiplier(a.World, runner));
        Assert.True(a.Service.TakePower(a.World, "local", runner.Id, gift).IsSuccess);
        Assert.Equal(before, BodyOf(a.World, runner));
    }

    [Fact]
    public void Resisting_everything_is_resisting_the_wall()
    {
        var a = PowerArena.Of(3, PowerArena.Power("casca", "\"attribute.reaction-speed:6\", \"combat.resist:all:55\"", "Passive"), "casca");
        Give(a, a.Hero, Speed);
        Assert.DoesNotContain("corpo-de-corredor", a.State.PowerIds);
        Assert.NotNull(PowerBreath.Share(a.World, a.Hero)); // #1361: a corrida traz o próprio fôlego, sem reserva de energia
    }

    // --- perder sem ninguém tirar ---

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Losing_the_source_of_the_energy_by_any_way_brings_a_reserve_with_what_was_left(bool byObject)
    {
        var (a, who) = byObject ? WithObject(Source, "fonte") : (PowerArena.Of(3, Source, "fonte"), null!);
        who ??= a.Hero;
        Give(a, who, Beam);
        Assert.DoesNotContain("folego-de-poder", a.World.CarrierOf(who.Id)!.PowerIds); // a fonte paga
        PowerEnergy.Add(a.World, a.Ctx, who, -60);
        if (byObject)
        {
            var thief = a.World.Npcs.First(n => n.IsAlive && n.Household is { } home && home != who.Household && n.City == who.City && PowerArtifacts.Loot(a.World, n) is not null);
            Assert.Equal(1, PowerArtifacts.Steal(a.World, a.Ctx, thief, PowerArtifacts.Loot(a.World, thief)!.Value).Qty);
        }
        else Assert.True(ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, who.Id, "fonte").IsSuccess);
        Assert.DoesNotContain("fonte", a.World.CarrierOf(who.Id)!.PowerIds);
        Assert.Equal((100_000L, 40.0), (PowerEnergy.MaxMilli(a.World, a.World.CarrierOf(who.Id)!), Math.Round(Energy(a.World, who.Id), 3)));
        Assert.Null(PowerCommands.UseRefusal(a.World, a.Ctx, who, Beam));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Taking_and_giving_again_does_not_refill_the_reserve(bool other)
    {
        var v = new GiftVillage();
        if (other) Assert.True(v.Give(Glow).IsSuccess); // fica com um que não gasta energia
        Assert.True(v.Give(Beam).IsSuccess);
        PowerEnergy.Add(v.World, v.Context, v.Hero, -95);
        Assert.Equal(5, Energy(v.World, v.Hero.Id), 3);
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, Beam).IsSuccess);
        Assert.Equal(other, v.World.CarrierOf(v.Hero.Id) is not null);
        var again = new GiftVillage(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World)));
        Assert.True(again.Service.GivePower(again.World, "local", v.Hero.Id, Beam, "acidente", GiftVillage.ParcelOf(Beam, again.World)).IsSuccess);
        Assert.Equal(5, Energy(again.World, v.Hero.Id), 3);
        again.Clock.Run(again.World, 1);
        Assert.Equal(100, Energy(again.World, v.Hero.Id), 3); // e descansa como sempre
    }

    // --- atravessar ---

    private static WorldState Open(string saved)
    {
        var world = WorldSnapshot.Deserialize(saved);
        world.UseMultiverse(new MultiverseRules());
        return world;
    }

    private static TravelerCapsule Written(TravelerCapsule capsule) =>
        JsonSerializer.Deserialize<TravelerCapsule>(JsonSerializer.Serialize(capsule, WorldSnapshot.SnapshotJsonOptions), WorldSnapshot.SnapshotJsonOptions)!;

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_given_power_crosses_whole_to_the_past_and_to_a_world_that_never_heard_of_it(bool past)
    {
        var v = new GiftVillage();
        v.World.UseMultiverse(new MultiverseRules());
        string before = WorldSnapshot.Serialize(v.World);
        Assert.True(v.Give(Speed).IsSuccess);
        Assert.True(v.Give(Beam).IsSuccess);
        PowerEnergy.Add(v.World, v.Context, v.Hero, -300);
        string body = BodyOf(v.World, v.Hero);
        double energy = Energy(v.World, v.Hero.Id);
        string there = past ? before : WorldSnapshot.Serialize(PowerArena.Of(4, Plain, "comum", player: false).World);
        var first = Open(there);
        var capsule = Crossing.Leave(v.World, v.Context, v.Hero, first.Seed);

        string? hash = null;
        foreach (var world in new[] { first, Open(there) }) // o mesmo registro, o mesmo mundo
        {
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            var lost = new List<LeftBehind>();
            var arrived = Crossing.Arrive(world, ctx, hash is null ? capsule : Written(capsule), lost);
            Assert.DoesNotContain(lost, l => l.Kind == "power");
            Assert.Equal(body, BodyOf(world, arrived));
            Assert.Equal(energy, Energy(world, arrived.Id), 3);
            Assert.True(world.FindNpc(arrived.Id)!.IsAlive);
            hash ??= WorldSnapshot.CanonicalHash(world);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(world));

            arrived.SetHealth(100);
            double left = 28 / Math.Max(1, AttributeMechanic.ReactionSpeedMultiplier(world, arrived));
            Impacts.Push(world, ctx, arrived, 1, 0, Impacts.MassKg(world, arrived) * left, HighSpeed.Crash, null, defended: false, shockMps: left);
            Assert.True(arrived.IsAlive);
        }
    }

    [Fact]
    public void What_was_taken_abroad_does_not_wait_at_home_and_the_rest_comes_back()
    {
        var v = new GiftVillage();
        Assert.True(v.Give(Speed).IsSuccess);
        Assert.True(v.Give(Beam).IsSuccess);
        var b = PowerArena.Of(4, Plain, "comum", player: false);
        v.World.UseMultiverse(new MultiverseRules());
        b.World.UseMultiverse(new MultiverseRules());
        var abroad = Crossing.Arrive(b.World, b.Ctx, Crossing.Leave(v.World, v.Context, v.Hero, b.World.Seed));
        Assert.True(b.Service.TakePower(b.World, "local", abroad.Id, Speed).IsSuccess);
        var back = Crossing.Arrive(v.World, v.Context, Crossing.Leave(b.World, b.Ctx, abroad, v.World.Seed));
        Assert.Equal(v.Hero.Id, back.Id);
        Assert.Equal(["folego-de-poder", Beam], v.World.CarrierOf(back.Id)!.PowerIds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_loses_a_power_on_the_way_is_told_which(bool lawful)
    {
        var a = PowerArena.Of(3, PowerArena.Power("mao-de-vento"), "mao-de-vento", player: false);
        var world = lawful ? PowerArena.Of(4, Plain, "comum", player: false).World : new GiftVillage(0).World;
        a.World.UseMultiverse(new MultiverseRules());
        world.UseMultiverse(new MultiverseRules());
        var lost = new List<LeftBehind>();
        Crossing.Arrive(world, new TickContext(world, world.Rng, world.Scheduler), Crossing.Leave(a.World, a.Ctx, a.Hero, world.Seed), lost);
        Assert.Equal("Mao de vento", Assert.Single(lost, l => l.Kind == "power").Name);
        Assert.Contains("o poder (Mao de vento)", LeftBehind.Tell(lost), StringComparison.Ordinal);
    }

    // --- o pacote torto ---

    [Theory]
    [InlineData("""{"Descriptors":{"Id":"x"}}""")]
    [InlineData("""{"Descriptors":"nada"}""")]
    [InlineData("7")]
    public void A_pack_whose_powers_are_not_a_list_is_reported(string block)
    {
        var skipped = new List<string>();
        PowerCatalog.Build(new GiftVillage(0).World, [new PowerSource("meu", "Meu pacote", new JsonObject { ["Extraordinary"] = JsonNode.Parse(block) })], [], skipped);
        Assert.StartsWith("Meu pacote: ", Assert.Single(skipped), StringComparison.Ordinal);
    }
}
