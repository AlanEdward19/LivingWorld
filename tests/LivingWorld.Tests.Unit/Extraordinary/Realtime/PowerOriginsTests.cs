using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: de onde vem o poder, só por dado: objeto comum que o dá, ambiente de outra gravidade e estrela, exposição, e a fraqueza por
/// material, lugar ou emissão. Vale para qualquer pessoa do mundo, sem nome nenhum no motor.</summary>
public class PowerOriginsTests
{
    private static readonly string Gift = Power("dom", "\"attribute.strength:3\"", mode: "Passive");
    private static readonly string Other = Power("comum");
    private const string Ring = "{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }";

    private static string Artifact(string extra = "") =>
        "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [" + Ring + "], \"Powers\": [\"dom\"], \"LifeHours\": 5000, \"Value\": 500" + extra + " }] }";

    private static string Origins(string inner) => "\"Origins\": { " + inner + " }";

    private static void Hour(PowerArena a) => new PowerRealtimeSystem().Tick(a.World, a.Ctx);

    private static PowerArtifactState Aro(PowerArena a) => Assert.Single(a.World.PowerOrigins!.Artifacts);

    private static CraftedItem ItemOf(PowerArena a) => a.World.Invention!.Items.Single(i => i.Id == Aro(a).ItemId);

    private static Npc Bearer(PowerArena a) => a.World.FindNpc(new LivingWorld.Domain.Shared.NpcId(Aro(a).BearerId))!;

    /// <summary>Uma célula onde não há ninguém: um parente ali recolheria o espólio na hora.</summary>
    private static CellCoord Lonely(PowerArena a)
    {
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        return Enumerable.Range(1, 40).Select(i => new CellCoord(at.X + i, at.Y)).First(c => !a.World.AliveNpcIndex.At(c).Any());
    }

    private static bool Has(PowerArena a, Npc npc, string power) => a.World.CarrierOf(npc.Id)?.PowerIds.Contains(power) == true;

    [Fact]
    public void An_object_gives_its_power_to_whoever_of_the_owning_house_wears_it()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var bearer = Bearer(a);
        Assert.Equal(ItemOf(a).HouseholdId, bearer.Household!.Value.Value);
        Assert.True(Has(a, bearer, "dom"));
        Assert.Equal(3, AttributeMechanic.StrengthMultiplier(a.World, bearer), 6);
    }

    /// <summary>#164: quem furta o objeto anda até ele como até qualquer outro bem, e leva aquele objeto, não a peça comum da casa.</summary>
    [Fact]
    public void The_thief_walks_to_the_object_and_only_then_takes_it()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var victim = Bearer(a);
        var thief = a.World.Npcs.First(n => n.IsAlive && n.Household is not null && n.Household != victim.Household && n.AgeYears(a.World.CurrentDate) >= 18);
        var target = PowerArtifacts.Loot(a.World, thief)!.Value;
        Place(a.World, thief, new CellCoord(target.Where.X + 6, target.Where.Y));

        Assert.True(TheftTrip.Go(a.World, a.Ctx, thief, TheftMotive.Hunger, target, a.World.Rng.OneShot("go")));
        var errand = a.World.Crime!.ErrandOf(thief.Id.Value)!;
        Assert.Equal((target.ItemId, victim.Household!.Value.Value), (errand.TargetId, ItemOf(a).HouseholdId)); // a caminho: ainda é da vítima
        Assert.Equal((target.Kind, target.ItemId, target.Value), Theft.Planned(a.World, thief, errand) is { } there ? (there.Kind, there.ItemId, there.Value) : default);

        Place(a.World, victim, new CellCoord(target.Where.X, target.Where.Y + 9)); // saiu de lá com ele: quem chega não acha nada
        Assert.Null(Theft.Planned(a.World, thief, errand));
    }

    [Fact]
    public void A_stolen_object_takes_its_power_to_the_thief_and_the_victim_loses_it()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var victim = Bearer(a);
        var thief = a.World.Npcs.First(n => n.IsAlive && n.Household is not null && n.Household != victim.Household && n.AgeYears(a.World.CurrentDate) >= 18);
        var target = PowerArtifacts.Loot(a.World, thief)!.Value;
        Assert.Equal((TheftTargetKind.Artifact, 500L, victim.Id.Value), (target.Kind, target.Value, target.VictimId));
        Assert.Null(PowerArtifacts.Loot(a.World, victim)); // da própria casa não se furta

        Assert.Equal((1L, 500L), PowerArtifacts.Steal(a.World, a.Ctx, thief, target));
        Assert.False(Has(a, victim, "dom"));
        Hour(a);
        Assert.Equal(thief.Household, Bearer(a).Household);
        Assert.True(Has(a, Bearer(a), "dom"));
    }

    [Fact]
    public void Who_dies_away_from_home_leaves_it_on_the_ground_where_it_can_be_found()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var bearer = Bearer(a);
        long item = Aro(a).ItemId;
        Place(a.World, bearer, PlayerGround.PoseOf(a.World, a.Hero));
        Assert.True(Leavings.Drop(a.World, a.Ctx, bearer.Id.Value, null) || a.World.Invention!.Leavings!.Any(l => l.ItemId == item));
        Assert.Equal((-1L, false), (Aro(a).BearerId, Has(a, bearer, "dom")));
        var fallen = Assert.Single(a.World.Invention!.Leavings!, l => l.ItemId == item);
        Assert.Equal(PlayerGround.PoseOf(a.World, a.Hero), new CellCoord(fallen.X, fallen.Y));

        Hour(a);
        Assert.Equal(-1, Aro(a).BearerId); // no chão não é de ninguém
        Leavings.Collect(a.World, a.Ctx, a.Other, fallen.Id, "achado");
        Hour(a);
        Assert.Equal(a.Other.Household, Bearer(a).Household);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_object_in_the_hand_of_the_dead_goes_into_one_estate_only(bool loaded)
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var bearer = Bearer(a);
        long item = Aro(a).ItemId;
        var ledger = a.World.Invention!;
        ledger.Hold(bearer.Id.Value, item);
        if (loaded) ledger.Carry(bearer.Id.Value, 1, 3);
        Place(a.World, bearer, Lonely(a));
        NpcDeath.Apply(a.World, a.Ctx, bearer, WorldEventKind.Death, "teste");
        Assert.Single(ledger.Leavings!, l => l.ItemId == item);
        Assert.Equal((-1L, -1L, false), (Aro(a).BearerId, ledger.HolderOf(item), Has(a, bearer, "dom")));
        Hour(a);
        Assert.Single(ledger.Leavings!, l => l.ItemId == item);
        Assert.Equal(-1, Aro(a).BearerId);
    }

    [Fact]
    public void The_object_in_the_hand_of_someone_else_of_the_house_does_not_fall_with_the_dead()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var bearer = Bearer(a);
        long item = Aro(a).ItemId;
        long kin = a.World.FindHousehold(bearer.Household!.Value)!.Members.First(m => m != bearer.Id).Value;
        a.World.Invention!.Hold(kin, item);
        Place(a.World, bearer, Lonely(a));
        NpcDeath.Apply(a.World, a.Ctx, bearer, WorldEventKind.Death, "teste");
        Assert.DoesNotContain(a.World.Invention.Leavings ?? [], l => l.ItemId == item);
        Assert.Equal((-1L, kin), (Aro(a).BearerId, a.World.Invention.HolderOf(item)));
    }

    [Fact]
    public void Two_objects_that_give_the_same_power_keep_it_until_the_last_one_goes()
    {
        string one = Artifact(), two = one[..^3] + ", " + one[(one.IndexOf('[') + 1)..].Replace("\"aro\"", "\"par\"");
        var a = Of(3, $"{Gift}, {Other}", "comum", block: two);
        var (first, second) = (a.World.PowerOrigins!.Artifacts[0], a.World.PowerOrigins.Artifacts[1]);
        var bearer = a.World.FindNpc(new LivingWorld.Domain.Shared.NpcId(first.BearerId))!;
        Assert.Equal(first.BearerId, second.BearerId);
        var thieves = a.World.Npcs.Where(n => n.IsAlive && n.Household is not null && n.Household != bearer.Household && n.AgeYears(a.World.CurrentDate) >= 18).ToList();
        void Steal(PowerArtifactState state) =>
            PowerArtifacts.Steal(a.World, a.Ctx, thieves[0], new TheftTarget(TheftTargetKind.Artifact, bearer, a.World.FindHousehold(bearer.Household!.Value)!, null, 0, 1, 0, 500, bearer.CurrentLocation, ItemId: state.ItemId));
        Steal(first);
        Assert.True(Has(a, bearer, "dom")); // o outro ainda o dá
        Steal(second);
        Assert.False(Has(a, bearer, "dom"));
    }

    [Fact]
    public void The_object_moves_house_with_who_wears_it()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var bearer = Bearer(a);
        var home = a.World.Households.First(h => !h.IsEmpty && h.Id != bearer.Household);
        bearer.JoinHousehold(home.Id);
        Hour(a);
        Assert.Equal((bearer.Id.Value, home.Id.Value), (Aro(a).BearerId, ItemOf(a).HouseholdId));
        Assert.True(Has(a, bearer, "dom"));
    }

    [Fact]
    public void A_stolen_object_leaves_the_hand_of_the_victim()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var victim = Bearer(a);
        long item = Aro(a).ItemId;
        a.World.Invention!.Hold(victim.Id.Value, item);
        var thief = a.World.Npcs.First(n => n.IsAlive && n.Household is not null && n.Household != victim.Household && n.AgeYears(a.World.CurrentDate) >= 18);
        PowerArtifacts.Steal(a.World, a.Ctx, thief, PowerArtifacts.Loot(a.World, thief)!.Value);
        Assert.Equal((0L, -1L), (a.World.Invention.HeldBy(victim.Id.Value), a.World.Invention.HolderOf(item)));
        Place(a.World, victim, Lonely(a));
        NpcDeath.Apply(a.World, a.Ctx, victim, WorldEventKind.Death, "teste"); // a vítima morre longe: o que já não é dela não cai com ela
        Assert.DoesNotContain(a.World.Invention.Leavings ?? [], l => l.ItemId == item);
    }

    [Fact]
    public void An_object_left_in_the_wild_waits_there_for_who_passes()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact(", \"At\": { \"X\": 2, \"Y\": 3 }"));
        var left = Assert.Single(a.World.Invention!.Leavings!, l => l.ItemId == Aro(a).ItemId);
        Assert.Equal((2, 3, -1L), (left.X, left.Y, Aro(a).BearerId));
    }

    [Fact]
    public void When_the_owning_house_ends_the_object_waits_there_without_an_owner()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        var home = a.World.FindHousehold(Bearer(a).Household!.Value)!;
        foreach (var member in home.Members.ToList()) a.World.FindNpc(member)!.Die(a.World.CurrentDate);
        Hour(a);
        var left = Assert.Single(a.World.Invention!.Leavings!, l => l.ItemId == Aro(a).ItemId);
        Assert.Equal((home.Location.X, home.Location.Y, -1L), (left.X, left.Y, left.HouseholdId));
        Assert.Equal("achado", Leavings.ClaimKind(a.World, left, a.Other));
    }

    [Fact]
    public void Use_wears_it_out_and_the_power_ends_with_it()
    {
        string spark = Power("faisca", "\"energy.restore:1\"", extra: "\"Energy\": { \"Max\": 50, \"Start\": 0.5 }");
        var a = Of(3, $"{spark}, {Other}", "comum", block: Artifact(", \"WearHoursPerUse\": 1000").Replace("\"dom\"", "\"faisca\""));
        var bearer = Bearer(a);
        long until = ItemOf(a).ExpiresTick;
        Assert.True(PowerCommands.Use(a.World, a.Ctx, bearer, "faisca", null, null).Value!.Applied);
        Assert.Equal(until - 1000, ItemOf(a).ExpiresTick);
        for (int i = 0; i < 4; i++) Assert.True(PowerCommands.Use(a.World, a.Ctx, bearer, "faisca", null, null).IsSuccess);
        Hour(a);
        Assert.Empty(a.World.PowerOrigins!.Artifacts);
        Assert.False(Has(a, bearer, "faisca"));
    }

    [Fact]
    public void The_bond_takes_hours_or_the_right_blood_and_may_outlive_the_object()
    {
        var slow = Of(3, $"{Gift}, {Other}", "comum", block: Artifact(", \"Bond\": \"hours:100\""));
        Assert.False(Aro(slow).Bonded || Has(slow, Bearer(slow), "dom"));

        var blood = Of(3, $"{Gift}, {Other}", "comum", block: Artifact(", \"Bond\": \"genotype\""));
        Assert.Equal(-1, Aro(blood).BearerId); // ninguém ali tem o gene

        var kept = Of(3, $"{Gift}, {Other}", "comum", block: Artifact(", \"Keeps\": true"));
        var bearer = Bearer(kept);
        var thief = kept.World.Npcs.First(n => n.IsAlive && n.Household is not null && n.Household != bearer.Household);
        PowerArtifacts.Steal(kept.World, kept.Ctx, thief, PowerArtifacts.Loot(kept.World, thief)!.Value);
        Assert.True(Has(kept, bearer, "dom"));
    }

    [Theory]
    [InlineData(1, 1, 3)] // feito para 3 g, aqui há 1
    [InlineData(3, 1, 1)] // em casa é como todos
    [InlineData(9, 1, 1.0 / 3)]
    public void A_body_made_for_another_gravity_is_stronger_or_weaker_by_the_difference(double gravity, double star, double strength)
    {
        string native = Power("corpo", "\"body.native:3:0.5\"", mode: "Passive");
        var a = Of(3, native, "corpo", block: Origins(FormattableString.Invariant($"\"Environment\": {{ \"GravityG\": {gravity}, \"Star\": {star} }}")));
        Assert.Equal(strength, AttributeMechanic.StrengthMultiplier(a.World, a.Hero), 6);
        Assert.Equal(strength, AttributeMechanic.ReactionSpeedMultiplier(a.World, a.Hero), 6);
        Assert.Equal(star / 0.5, PowerBody.StarFactor(a.World, a.State), 6);
        Assert.Equal(1, AttributeMechanic.StrengthMultiplier(a.World, a.Other), 6);
    }

    private static string Emission(string source, string exposure = "", int radius = 6) =>
        $"\"Emitters\": [{{ \"Id\": \"fonte\", \"Type\": \"brasa\", \"Source\": \"{source}\", \"RadiusM\": {radius}, \"DosePerHour\": 10 }}]{exposure}";

    [Fact]
    public void Staying_near_what_emanates_changes_anyone_by_dose_and_by_genes_and_the_dose_fades()
    {
        const string rule = ", \"Exposures\": [{ \"Type\": \"brasa\", \"Threshold\": 25, \"Powers\": [\"dom\"], \"HealthPerDose\": 0.5, \"DecayPerDay\": 24 }]";
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Origins(Emission("place:1:1", rule)));
        Place(a.World, a.Other, new CellCoord(1, 2));
        Place(a.World, a.Hero, new CellCoord(1, 30));
        int before = a.Other.Health;
        Hour(a);
        double dose = 10 * a.Other.RateGene.Value; // a genética pesa a mesma dose de um jeito em cada um
        Assert.Equal((long)Math.Round(dose * 1000), a.World.PowerOrigins!.Doses.Single(d => d.NpcId == a.Other.Id.Value).Milli);
        Assert.Equal(before - (int)Math.Floor(dose * 0.5), a.Other.Health);
        Assert.False(Has(a, a.Other, "dom"));
        for (int i = 0; i < 6; i++) Hour(a);
        Assert.True(Has(a, a.Other, "dom"));
        Assert.False(Has(a, a.Hero, "dom")); // longe
        Assert.True(a.Other.Health >= 1);
    }

    [Theory]
    [InlineData("place:1:1")]
    [InlineData("artifact:aro")]
    public void What_the_carrier_is_vulnerable_to_silences_every_power_while_it_is_near(string source)
    {
        string full = Power("sol", "\"attribute.strength:4\", \"energy.restore:1\"",
            extra: "\"IntrinsicVulnerabilities\": [\"brasa\"], \"Energy\": { \"Max\": 50, \"Start\": 0.5 }, \"Forms\": [{ \"Id\": \"alta\", \"Scale\": 2, \"Loss\": [\"weakness\"] }]");
        string emission = Emission(source);
        string artifact = Artifact(", \"At\": { \"X\": 1, \"Y\": 1 }");
        var a = Of(3, $"{full}, {Gift}", "sol", block: artifact[..^1] + ", " + emission + " }");
        Hour(a);
        Assert.Equal(4, AttributeMechanic.StrengthMultiplier(a.World, a.Hero), 6);
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Hero, "alta").IsSuccess);

        Place(a.World, a.Hero, new CellCoord(1, 2));
        var refused = PowerCommands.Use(a.World, a.Ctx, a.Hero, "sol", null, null);
        Assert.Contains("brasa", refused.Error);
        Assert.Equal((null, 1.0), (a.State.Runtime!.FormId, AttributeMechanic.StrengthMultiplier(a.World, a.Hero)));

        Place(a.World, a.Hero, new CellCoord(1, 30));
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "sol", null, null).IsSuccess);
        Assert.Equal(4, AttributeMechanic.StrengthMultiplier(a.World, a.Hero), 6);
    }

    [Fact]
    public void The_origins_survive_the_snapshot_and_the_same_seed_gives_the_same_world()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum", block: Artifact());
        Assert.Equal(a.Hash(), Of(3, $"{Gift}, {Other}", "comum", block: Artifact()).Hash());
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(Aro(a).BearerId, back.PowerOrigins!.Artifacts[0].BearerId);
        Assert.NotNull(back.Extraordinary.Origins);
    }

    [Fact]
    public void A_world_without_the_block_keeps_nothing_of_it()
    {
        var a = Of(3, $"{Gift}, {Other}", "comum");
        Hour(a);
        Assert.Null(a.World.PowerOrigins);
        Assert.DoesNotContain("Origins", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
    }

    [Fact]
    public void With_powers_off_the_same_data_changes_nothing_in_the_world()
    {
        string all = Power("sol", extra: "\"Energy\": { \"Max\": 50 }, \"Forms\": [{ \"Id\": \"alta\", \"Scale\": 2 }]");
        string Lived(string json)
        {
            var data = LivingWorld.Simulation.Extraordinary.Culture.ExtraordinaryScenarioLoader.Load(json).Value!;
            var (world, clock) = LivingWorld.Simulation.Scenarios.ScenarioRunner.Create(9, 40, extraordinary: data);
            Assert.DoesNotContain(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSystems(extraordinary: data), s => s is PowerRealtimeSystem);
            clock.Run(world, 24 * 5);
            var node = System.Text.Json.Nodes.JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
            Assert.True(node.Remove("Extraordinary")); // só o dado do cenário difere
            return node.ToJsonString();
        }

        Assert.Equal(Lived("{}"), Lived($$"""{ "Extraordinary": { "Enabled": false, "Descriptors": [{{all}}, {{Gift}}], {{Artifact()}} } }"""));
    }

    [Theory]
    [InlineData("\"Environment\": { \"GravityG\": 0 }", "Origins.Environment.GravityG")]
    [InlineData("\"Emitters\": [{ \"Id\": \"a\", \"Type\": \"b\", \"Source\": \"lua\", \"RadiusM\": 3 }]", "Origins.Emitters[0].Source")]
    [InlineData("\"Emitters\": [{ \"Id\": \"a\", \"Type\": \"b\", \"Source\": \"artifact:x\", \"RadiusM\": 3 }]", "Origins.Emitters[0].Source")]
    [InlineData("\"Exposures\": [{ \"Type\": \"b\", \"Threshold\": 3 }]", "Origins.Exposures[0].Type")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Powers\": [\"x\"] }]", "Origins.Artifacts[0].Powers")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Powers\": [\"dom\"], \"Bond\": \"sorte\" }]", "Origins.Artifacts[0].Bond")]
    [InlineData("\"Artifacts\": [{ \"Id\": \"a\", \"Powers\": [\"dom\"], \"LifeHours\": 5, \"Parts\": [] }]", "Origins.Artifacts[0].Parts")]
    [InlineData("\"Lenda\": 1", "Origins.Lenda")]
    public void Malformed_origins_are_refused_at_load_citing_the_field(string inner, string field) =>
        Assert.Contains(field, LoadError(Gift, Origins(inner)));
}
