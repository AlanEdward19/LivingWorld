using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Opportunity;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Snapshot;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>#1155: a fraqueza com regra própria: variantes, distância, dose, barreira, soma, golpe, e quem viu. Tudo do dado do teste.</summary>
public class PowerWeaknessTests
{
    private const string Weak = "\"IntrinsicVulnerabilities\": [\"brasa\", \"brasa-curta\", \"brasa-viva\", \"brasa-funda\", \"brasa-torta\"]";
    private static readonly string Strong = Power("dom", "\"attribute.strength:5\"", mode: "Passive", extra: Weak);
    private static readonly string Ray = Power("raio", "\"combat.beam:luz:40:20\"");

    private static string Emitter(string type, int x, int y, double radius = 6) =>
        FormattableString.Invariant($"{{ \"Id\": \"fonte-{type}\", \"Type\": \"{type}\", \"Source\": \"place:{x}:{y}\", \"RadiusM\": {radius} }}");

    private static string Rule(string type, string fields) => $"{{ \"Type\": \"{type}\"{(fields.Length > 0 ? ", " + fields : "")} }}";

    private static string Origins(string emitters, string rules, string more = "") =>
        $"\"Origins\": {{ \"Emitters\": [{emitters}], \"Weaknesses\": [{rules}]{more} }}";

    /// <summary>Uma fonte de brasa em (1,1) com a regra dada, e a pessoa longe dela.</summary>
    private static PowerArena One(string rule, double radius = 6, string? powers = null, string more = "", bool history = false) =>
        Of(3, powers ?? $"{Strong}, {Ray}", "dom", block: Origins(Emitter("brasa", 1, 1, radius), Rule("brasa", rule), more), history: history ? HistoryRules.Default : null);

    private static double Strength(PowerArena a) => AttributeMechanic.StrengthMultiplier(a.World, a.Hero);

    private static readonly CellCoord Near = new(1, 2), Away = new(1, 60);

    private static void At(PowerArena a, CellCoord cell)
    {
        Place(a.World, a.Hero, cell);
        a.Fast(100);
    }

    /// <summary>O tempo anda sem a vila andar: só o que o motor de poderes conta.</summary>
    private static void Pass(PowerArena a, double seconds)
    {
        a.World.CurrentDate = a.World.CurrentDate.AddMilliseconds((long)(seconds * 1000));
        PowerWeakness.Settle(a.World, a.Ctx, a.Hero);
    }

    // --- aceite: quatro variantes ---

    [Fact]
    public void Four_kinds_of_the_same_mineral_do_four_different_things_to_the_same_person()
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins(
            string.Join(", ", Emitter("brasa", 1, 1), Emitter("brasa-curta", 1, 30), Emitter("brasa-viva", 30, 1), Emitter("brasa-funda", 30, 30), Emitter("brasa-torta", 60, 1)),
            string.Join(", ", Rule("brasa", "\"CutPercent\": 100, \"FullDoseSeconds\": 3600"), Rule("brasa-curta", "\"AfterSeconds\": 7200"),
                Rule("brasa-viva", "\"CutPercent\": 0, \"Trait\": \"agreeableness:-30\", \"Emotion\": \"anger:70\""),
                Rule("brasa-funda", "\"CutPercent\": 0, \"HealthPerHour\": 5"), Rule("brasa-torta", "\"ActsOn\": [\"stranger\"]"))));
        a.Hero.RewritePersonality(a.Hero.Personality with { EmotionalStability = 50 }); // o tamanho da raiva depende da estabilidade: a do meio, para medir só a brasa
        int kind = a.Hero.Personality.Agreeableness;
        Assert.Equal(5, Strength(a), 6);

        At(a, new(1, 1)); // enfraquece aos poucos
        Assert.Equal(5, Strength(a), 6);
        Pass(a, 1800);
        Assert.Equal(3, Strength(a), 6);
        Pass(a, 1800);
        Assert.Equal(1, Strength(a), 6);
        At(a, Away);
        Assert.Equal(5, Strength(a), 6);

        At(a, new(1, 30)); // tira de uma vez, e o efeito segue depois
        Assert.Equal(1, Strength(a), 6);
        At(a, Away);
        Pass(a, 7000);
        Assert.Equal(1, Strength(a), 6);
        Pass(a, 300);
        Assert.Equal(5, Strength(a), 6);

        At(a, new(30, 1)); // muda o humor, sem tocar no poder
        Assert.Equal((5.0, Math.Max(0, kind - 30)), (Strength(a), a.Hero.Personality.Agreeableness));
        Assert.InRange(PowerForms.Feels(a.World, a.Hero, "anger", a.Ctx.CurrentTick), 60, 100);
        At(a, Away);
        Assert.Equal(kind, a.Hero.Personality.Agreeableness);

        a.Hero.SetHealth(50); // mata devagar
        At(a, new(30, 30));
        Pass(a, 2 * 3600);
        Assert.Equal((5.0, 40), (Strength(a), a.Hero.Health));

        At(a, new(60, 1)); // só age em quem veio de fora
        Pass(a, 3600);
        Assert.Equal((5.0, 40, kind), (Strength(a), a.Hero.Health, a.Hero.Personality.Agreeableness));
        Assert.Null(a.State.Runtime!.Weakened);
    }

    [Theory]
    [InlineData("stranger", false)]
    [InlineData("source:teste", true)]
    [InlineData("source:outra", false)]
    public void It_acts_only_on_those_the_rule_speaks_of(string who, bool acts)
    {
        var a = One($"\"ActsOn\": [\"{who}\"]");
        At(a, Near);
        Assert.Equal(acts ? 1 : 5, Strength(a), 6);
    }

    [Fact]
    public void It_acts_on_the_culture_the_rule_names()
    {
        int own = One("").Hero.Culture.Id;
        var a = One($"\"ActsOn\": [\"culture:{own}\"]");
        At(a, Near);
        Assert.Equal(1, Strength(a), 6);
        a = One($"\"ActsOn\": [\"culture:{own + 1}\"]");
        At(a, Near);
        Assert.Equal(5, Strength(a), 6);
    }

    // --- aceite: distância e barreira ---

    [Fact]
    public void One_meter_away_it_cuts_more_than_ten_and_out_of_reach_nothing()
    {
        var a = One("\"FullWithinM\": 2", radius: 20);
        At(a, new(2, 1)); // 1,5 m
        double close = Strength(a);
        At(a, new(8, 1)); // 10,5 m
        double far = Strength(a);
        At(a, new(16, 1)); // 22,5 m
        Assert.Equal(1, close, 6);
        Assert.InRange(far, 2.5, 3.5);
        Assert.Equal(5, Strength(a), 6);
    }

    [Theory]
    [InlineData(5, 1, true, true)]   // caixa de parede grossa, do material certo, com tampa
    [InlineData(5, 1, false, false)] // sem tampa
    [InlineData(2, 1, true, false)]  // parede fina
    [InlineData(5, 2, true, false)]  // outro material
    public void A_closed_box_of_the_right_material_stops_it(short wall, short material, bool lid, bool stops)
    {
        const string ring = "{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }";
        string block = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [" + ring + "], \"Powers\": [\"raio\"], \"LifeHours\": 5000, \"At\": { \"X\": 1, \"Y\": 1 } }], "
            + "\"Emitters\": [{ \"Id\": \"fonte\", \"Type\": \"brasa\", \"Source\": \"artifact:aro\", \"RadiusM\": 6 }], \"Weaknesses\": [" + Rule("brasa", "\"BlockedBy\": [\"box:1:4\"]") + "] }";
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: block);
        At(a, Near);
        Assert.Equal(1, Strength(a), 6);

        var ledger = a.World.Invention!;
        List<DesignPart> parts = [new(PartShape.Box, 200, 200, 200, wall, material, 0, JointKind.Fixed, -1, 0, 0, 0)];
        if (lid) parts.Add(new(PartShape.Box, 200, 200, 5, 0, material, 0, JointKind.Hinge, 0, 0, 0, 200));
        var box = Design.Create(parts, 0, 0, 0, 0, DesignOrigin.Invented);
        ledger.AddDesign(box);
        var aro = Assert.Single(ledger.Items, i => i.Id == a.World.PowerOrigins!.Artifacts[0].ItemId);
        ledger.Items.Add(aro with { Id = 900_001, DesignId = box.Id });
        var fallen = ledger.Leavings!.Single(l => l.ItemId == aro.Id);
        ledger.Leavings!.Add(fallen with { Id = 900_001, ItemId = 900_001 });
        PowerWeakness.Settle(a.World, a.Ctx, a.Hero);
        Assert.Equal(stops ? 5 : 1, Strength(a), 6);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_wall_of_the_right_material_stops_it(bool right)
    {
        var plain = One("");
        var building = plain.World.Buildings.First(b => b.Position is not null && PlayerGround.DoorOf(b) is not null);
        var (door, step) = (PlayerGround.DoorOf(building)!.Value.Door, PlayerGround.DoorOf(building)!.Value.Doorstep);
        bool stone = BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId) == BuildingMaterial.StoneWall;
        string blocks = $"\"BlockedBy\": [\"wall:{(stone == right ? "stone" : "wood")}\"]";
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins(Emitter("brasa", door.X, door.Y), Rule("brasa", blocks)));
        At(a, step); // na rua, à porta
        Assert.Equal(right ? 5 : 1, Strength(a), 6);
        At(a, door); // do lado de dentro com ela
        Assert.Equal(1, Strength(a), 6);
        a.World.RemoveBuilding(a.World.Buildings.First(b => b.Id == building.Id));
        At(a, step); // sem o prédio não há parede: o que se mediu nesta célula não vale mais
        Assert.Equal(1, Strength(a), 6);
    }

    // --- aceite: a de hoje segue igual ---

    [Fact]
    public void A_kind_without_a_rule_silences_everything_at_once_and_nothing_new_is_written()
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: $"\"Origins\": {{ \"Emitters\": [{Emitter("brasa", 1, 1)}] }}");
        At(a, Near);
        Assert.Equal((1.0, "brasa"), (Strength(a), a.State.Runtime!.WeakenedBy));
        Assert.DoesNotContain("Weakened\"", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
        Assert.DoesNotContain("Weakness", WorldSnapshot.Serialize(a.World), StringComparison.Ordinal);
        At(a, Away);
        Assert.Equal((5.0, null), (Strength(a), a.State.Runtime?.WeakenedBy));
    }

    // --- quanto e o que corta ---

    [Fact]
    public void It_cuts_only_the_named_powers_and_the_refusal_names_the_kind()
    {
        var a = One("\"Powers\": [\"raio\"]", powers: $"{Strong}, {Power("raio", "\"combat.beam:luz:40:20\"", extra: Weak)}");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "raio").IsSuccess);
        Place(a.World, a.Other, new(3, 2));
        At(a, Near);
        Assert.Equal(5, Strength(a), 6);
        Assert.Contains("brasa", PowerCommands.Use(a.World, a.Ctx, a.Hero, "raio", a.Other.Id, null).Error);
    }

    /// <summary>#1426: perto do que o enfraquece, ninguém conta com o poder para decidir brigar.</summary>
    [Fact]
    public void Beside_what_weakens_it_the_power_gives_no_courage()
    {
        var a = One("\"Powers\": [\"raio\"]", powers: $"{Power("dom")}, {Power("raio", "\"combat.beam:luz:40:20\"", extra: Weak)}");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "raio").IsSuccess);
        Place(a.World, a.Other, new(1, 61));
        At(a, Away);
        Assert.True(PowerConduct.Backing(a.World, a.Ctx, a.Hero, a.Other) > 1.5);
        Place(a.World, a.Other, new(3, 2));
        At(a, Near);
        Assert.Equal(1, PowerConduct.Backing(a.World, a.Ctx, a.Hero, a.Other));
    }

    [Fact]
    public void A_kind_without_a_rule_beside_a_silencing_one_never_gives_the_power_back()
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins($"{Emitter("brasa", 1, 1)}, {Emitter("brasa-curta", 1, 1)}", Rule("brasa", "")));
        At(a, Near);
        Assert.Equal(("brasa-curta", "brasa"), (a.State.Runtime!.WeakenedBy, a.State.Runtime.Weakened!.Single().Type));
        var dom = PowerEffects.Find(a.World, "dom")!;
        Assert.True(PowerWeakness.Silences(a.World, a.State, "dom"));
        Assert.Empty(PowerEffects.Effects(a.World, a.State, dom, dom.Effects));
        Assert.Equal(1, Strength(a), 6);
        Assert.Empty(PowerOpportunityProvider.ApplicableTo(a.World, a.Hero, a.Ctx.CurrentTick));
    }

    [Theory]
    [InlineData(true, "brasa")]
    [InlineData(false, null)]
    public void The_player_reads_how_weak_it_is_and_what_does_it_only_after_finding_out(bool history, string? type)
    {
        var a = One("\"CutPercent\": 50, \"FullDoseSeconds\": 100", history: history);
        Assert.DoesNotContain("weakened", Read(a), StringComparison.OrdinalIgnoreCase);
        At(a, Near); // perto, mas ainda sem efeito nenhum
        Assert.Null(PowersView.Of(a.World, a.Ctx, a.Hero).Weakened);
        Pass(a, 50);
        var felt = Assert.Single(PowersView.Of(a.World, a.Ctx, a.Hero).Weakened!);
        Assert.Equal((type, 50.0), (felt.Type, felt.Strength));
        Assert.Equal(type is not null, Read(a).Contains("\"Type\":\"brasa\"", StringComparison.Ordinal));
        At(a, Away);
        Assert.Null(PowersView.Of(a.World, a.Ctx, a.Hero).Weakened);
    }

    [Fact]
    public void What_weakens_it_is_read_by_the_name_of_the_catalog_and_not_by_its_id()
    {
        Assert.Equal("pedra de Kriptar", new PowerWeakenedView("caco-do-poente", 60).Name);
        Assert.Null(new PowerWeakenedView("brasa", 60).Name);
        Assert.DoesNotContain("Name", System.Text.Json.JsonSerializer.Serialize(new PowerWeakenedView(null, 60)));
    }

    private static string Read(PowerArena a) => System.Text.Json.JsonSerializer.Serialize(PowersView.Of(a.World, a.Ctx, a.Hero));

    [Theory]
    [InlineData("", 3.0)]                                 // vale o maior: 50%
    [InlineData(", \"WeaknessSum\": \"add\"", 2.0)]       // 50% + 25%
    [InlineData(", \"WeaknessSum\": \"multiply\"", 2.5)]  // 50% e 25% do que sobrou
    public void Two_at_once_add_up_as_the_scenario_says(string sum, double strength)
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins($"{Emitter("brasa", 1, 1)}, {Emitter("brasa-curta", 1, 1)}",
            $"{Rule("brasa", "\"CutPercent\": 50")}, {Rule("brasa-curta", "\"CutPercent\": 25")}", sum));
        At(a, Near);
        Assert.Equal(strength, Strength(a), 6);
    }

    [Theory]
    [InlineData("combat.beam:luz:40:20", "combat.beam:luz:40:10")]
    [InlineData("combat.resist:fogo:80", "combat.resist:fogo:40")]
    [InlineData("combat.weak:fogo:80", "combat.weak:fogo:40")]
    [InlineData("movement.flight:5", "movement.flight:3")]
    [InlineData("npc.health:-30", "npc.health:-15")]
    [InlineData("transfer.health:10:from-target", "transfer.health:5:from-target")]
    [InlineData("movement.leap:12:4", "movement.leap:6:4")]
    [InlineData("combat.grab:4:3000", "combat.grab:4:1500")]
    [InlineData("perception.see-through:30", "perception.see-through:15")]
    [InlineData("movement.ascend:30:10", "movement.ascend:30:10")] // sem tamanho: inteiro até o corte ser total
    public void Half_the_cut_leaves_half_of_the_effect(string whole, string half)
    {
        var a = One("");
        Assert.Equal([half], PowerDamping.Of(a.World, a.State, [whole], 0.5));
    }

    [Fact]
    public void Half_the_cut_halves_the_wound_and_the_recovery()
    {
        string ray = Power("raio", "\"npc.health:-20\"", extra: Weak + ", \"Energy\": { \"Max\": 100, \"Start\": 0, \"Regen\": [\"base:40\"] }");
        double Rate(PowerArena a) => PowerEnergy.RatePerHour(a.World, a.Hero, a.State, a.World.Extraordinary.Descriptors.First(d => d.Id == "raio").Energy!);
        var a = One("\"CutPercent\": 50", powers: $"{Strong}, {ray}");
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Hero.Id, "raio").IsSuccess);
        double free = Rate(a);
        At(a, Near);
        Assert.Equal(free / 2, Rate(a), 6);
        Place(a.World, a.Other, new(1, 3));
        int before = a.Other.Health;
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "raio", a.Other.Id, null).IsSuccess);
        Assert.Equal(10, before - a.Other.Health);
    }

    [Fact]
    public void What_was_already_felt_outlasts_walking_away()
    {
        var a = One("\"FullWithinM\": 2, \"AfterSeconds\": 60", radius: 20);
        At(a, new(2, 1));
        At(a, new(8, 1)); // mais longe: sozinho, daria pouco mais da metade
        Assert.Equal(1, Strength(a), 6);
        Pass(a, 60);
        Assert.InRange(Strength(a), 2.5, 3.5);
        At(a, new(2, 1));
        At(a, Away);
        Assert.Equal(1, Strength(a), 6);
        Pass(a, 60);
        Assert.Equal(5, Strength(a), 6);
    }

    [Fact]
    public void What_began_in_the_hourly_step_goes_on_at_the_right_instant_in_the_fine_one()
    {
        var a = One("\"FullDoseSeconds\": 10");
        Assert.False(a.World.FineTime);
        Place(a.World, a.Hero, Near);
        PowerEmissions.Refresh(a.World, a.Ctx, a.Hero);
        Assert.Equal(0, a.State.Runtime!.WeakDueMs); // na hora, a hora cheia acerta
        Assert.Equal(5, Strength(a), 6);
        a.Fast(5100); // parado: só o instante marcado na entrada do passo fino faz a dose contar
        Assert.Equal(3, Strength(a), 6);
    }

    [Theory]
    [InlineData(60, "asas", true)]
    [InlineData(100, "asas", false)]
    [InlineData(100, "outro", true)] // o que voa não é o cortado
    public void Only_the_whole_cut_of_what_flies_brings_down(int cut, string of, bool flies)
    {
        string wings = Power("asas", "\"movement.flight:4\", \"movement.ascend:30:10\"", extra: Weak) + ", " + Power("outro");
        const string ring = "{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }";
        string stone = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [" + ring + "], \"Powers\": [\"outro\"], \"LifeHours\": 5000, \"At\": { \"X\": 1, \"Y\": 1 } }], "
            + "\"Emitters\": [{ \"Id\": \"fonte\", \"Type\": \"brasa\", \"Source\": \"artifact:aro\", \"RadiusM\": 3 }], \"Weaknesses\": ["
            + Rule("brasa", $"\"CutPercent\": {cut}, \"Powers\": [\"{of}\"]") + "] }";
        var (a, roof, _) = PowerStopFlightTests.OverAHouse(false, wings, stone);
        var origins = a.World.PowerOrigins!;
        a.World.Invention!.Leavings!.RemoveAll(l => l.ItemId == origins.Artifacts[0].ItemId);
        a.World.SetPowerOrigins(origins with { Artifacts = [origins.Artifacts[0] with { BearerId = a.Other.Id.Value }] });
        Place(a.World, a.Other, roof);
        PowerEmissions.RefreshAll(a.World, a.Ctx, a.World.Extraordinary.Origins!);
        Assert.NotNull(a.State.Runtime!.Weakened);
        Assert.Equal(flies, a.Hero.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Travel);
    }

    /// <summary>#1209: a fraqueza sem regra vale aqui como a que tem regra, e como já valia para o jogador.</summary>
    [Theory]
    [InlineData("\"Powers\": [\"cura\"]")]
    [InlineData(null)]
    public void A_silenced_power_is_not_offered_nor_used_in_the_daily_life_of_an_npc(string? rule)
    {
        string heal = Power("cura", "\"npc.sleep:5\"", extra: Weak);
        var a = Of(3, $"{Strong}, {heal}", "cura", player: false, block: rule is null ? $"\"Origins\": {{ \"Emitters\": [{Emitter("brasa", 1, 1)}] }}" : Origins(Emitter("brasa", 1, 1), Rule("brasa", rule)));
        bool Offered() => LivingWorld.Simulation.Extraordinary.Opportunity.PowerOpportunityProvider.ApplicableTo(a.World, a.Hero, a.Ctx.CurrentTick).Any(o => o.PowerId == "cura");
        bool Works() => LivingWorld.Simulation.Extraordinary.Engine.ExtraordinaryInvocationEngine.InvokeAuthored(a.World, a.Ctx, a.Hero.Id, "cura", a.Hero.Id).IsSuccess;
        Assert.Equal((true, true), (Offered(), Works()));
        Place(a.World, a.Hero, Near);
        Assert.Equal((false, false), (Offered(), Works()));
        Place(a.World, a.Hero, Away);
        Assert.Equal((true, true), (Offered(), Works()));
    }

    // --- o corpo ---

    [Fact]
    public void Who_stays_where_it_kills_slowly_dies_of_it()
    {
        var a = One("\"CutPercent\": 0, \"HealthPerHour\": 20");
        a.Hero.SetHealth(50);
        At(a, Near);
        Pass(a, 2 * 3600);
        Assert.Equal((true, 10), (a.Hero.IsAlive, a.Hero.Health));
        Pass(a, 3600);
        Assert.False(a.Hero.IsAlive);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Death && e.Payload.Contains("fraqueza", StringComparison.Ordinal));
    }

    [Fact]
    public void The_trait_comes_back_whole_even_when_the_power_is_lost_meanwhile()
    {
        var a = One("\"CutPercent\": 0, \"Trait\": \"agreeableness:-100\"");
        int kind = a.Hero.Personality.Agreeableness;
        At(a, Near);
        Assert.Equal(0, a.Hero.Personality.Agreeableness);
        Assert.True(ExtraordinaryStateSystem.RevokeAuthored(a.World, a.Ctx, a.Hero.Id, "dom").IsSuccess);
        Assert.Equal(kind, a.Hero.Personality.Agreeableness);
    }

    [Fact]
    public void Two_pulls_on_the_same_trait_past_its_limit_still_give_back_what_it_was()
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins($"{Emitter("brasa", 1, 1)}, {Emitter("brasa-curta", 1, 1, 9)}",
            $"{Rule("brasa", "\"CutPercent\": 0, \"Trait\": \"loyalty:30\"")}, {Rule("brasa-curta", "\"CutPercent\": 0, \"Trait\": \"loyalty:-100\"")}"));
        a.Hero.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 95, 50, 50, 50).Value!);
        At(a, Near);
        Assert.Equal(0, a.Hero.Personality.Loyalty);
        At(a, new(1, 6)); // só a segunda alcança aqui
        Assert.Equal(0, a.Hero.Personality.Loyalty);
        At(a, Away);
        Assert.Equal(95, a.Hero.Personality.Loyalty);
    }

    [Fact]
    public void The_full_dose_puts_the_person_in_the_form_and_only_the_end_of_it_lets_go()
    {
        string shaped = Power("dom", "\"attribute.strength:5\"", mode: "Passive", extra: Weak + ", \"Forms\": [{ \"Id\": \"torta\", \"Scale\": 2, \"DurationMs\": 1000 }]");
        var a = One("\"CutPercent\": 0, \"Form\": \"torta\", \"FullDoseSeconds\": 60", powers: shaped);
        At(a, Near);
        Assert.Null(a.State.Runtime!.FormId);
        Pass(a, 60);
        Assert.Equal("torta", a.State.Runtime!.FormId);
        a.Fast(2000); // o prazo dela não vale
        Assert.Equal("torta", a.State.Runtime!.FormId);
        Assert.False(PowerCommands.Form(a.World, a.Ctx, a.Hero, null).IsSuccess);
        At(a, Away);
        Assert.Null(a.State.Runtime!.FormId);
    }

    // --- o golpe ---

    [Theory]
    [InlineData("\"Damage\": [\"luz\"]", true)]
    [InlineData("\"Sources\": [\"teste\"]", true)]
    [InlineData("\"Damage\": [\"fogo\"]", false)]
    public void A_blow_of_what_weakens_counts_as_contact_for_as_long_as_the_rule_says(string by, bool acts)
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins("", Rule("brasa", by + ", \"AfterSeconds\": 60")));
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, "raio").IsSuccess);
        a.Fast(0);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Other, "raio", a.Hero.Id, null).IsSuccess);
        a.Fast(1000);
        Assert.InRange(100 - a.Hero.Health, acts ? 35 : 15, acts ? 45 : 25);
        Assert.Equal(acts ? 1 : 5, Strength(a), 6);
        Pass(a, 60);
        Assert.Equal(5, Strength(a), 6);
    }

    // --- aceite: quem viu ---

    private static HeardFact? Report(Npc who, Npc about) =>
        who.Psyche?.Heard?.Where(h => h.What == WorldEventKind.PowerWeakened && h.Who == about.Id.Value).Select(h => (HeardFact?)h).FirstOrDefault();

    [Theory]
    [InlineData(true, "claridade")]
    [InlineData(false, "pancada")]
    public void An_npc_that_saw_the_weakness_uses_it_in_a_fight_and_one_that_did_not_does_not(bool saw, string used)
    {
        // o que fere mais, e o que fere um pouco menos com a fraqueza dele
        string powers = $"{Strong}, {Power("pancada", "\"combat.beam:som:40:20\"")}, {Power("claridade", "\"combat.beam:luz:40:15\"")}";
        var a = One("\"CutPercent\": 50, \"Damage\": [\"luz\"], \"AfterSeconds\": 1", powers: powers, history: true);
        foreach (string id in new[] { "pancada", "claridade" })
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, a.Other.Id, id).IsSuccess);
        foreach (var other in a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id)) Place(a.World, other, new(90, 90));
        a.Other.RewritePersonality(Personality.Create(90, 10, 50, 60, 60, 90, 80, 90, 80, 0).Value!);
        a.Other.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, a.World.CurrentDate.TotalMilliseconds);
        Place(a.World, a.Other, saw ? new(2, 3) : new(60, 60));
        At(a, Near);
        Assert.Equal("brasa", Report(a.Hero, a.Hero)?.About);
        Assert.Equal(saw ? "brasa" : null, Report(a.Other, a.Hero)?.About);
        Assert.Equal(1, a.Sink.Events.Count(e => e.Kind == WorldEventKind.PowerWeakened && e.Payload == $"{a.Hero.Id.Value}|brasa"));

        At(a, new(60, 58));
        Place(a.World, a.Other, new(60, 60));
        a.Sink.Events.Clear();
        PlayerCombat.ScheduleRetaliation(a.World, a.Other, a.Hero, a.World.CurrentDate.TotalMilliseconds);
        a.Fast(1500);
        var use = a.Sink.Events.First(e => e.Kind == WorldEventKind.ExtraordinaryUseAttempted && e.Payload.StartsWith($"{a.Other.Id.Value}|", StringComparison.Ordinal));
        Assert.Contains($"|{used}|", use.Payload);
    }

    [Fact]
    public void Who_already_knows_makes_no_news_of_it_again()
    {
        var a = One("", history: true);
        At(a, Near);
        At(a, Away);
        At(a, Near);
        Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.PowerWeakened);
    }

    private static void OnlyThis(Npc npc) =>
        npc.SetPsyche(npc.Psyche! with { Heard = [.. npc.Psyche!.Heard!.Where(h => h.What == WorldEventKind.PowerWeakened)] });

    [Fact]
    public void The_weakness_is_told_in_conversation_but_never_by_the_one_who_has_it()
    {
        var a = One("", history: true);
        At(a, Near);
        var told = Report(a.Hero, a.Hero)!.Value;
        var third = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && Report(n, a.Hero) is null);
        OnlyThis(a.Hero);
        for (int i = 0; i < 200; i++) Gossip.Converse(a.World, a.Hero, third, a.Ctx.CurrentTick + i, a.Ctx);
        Assert.Null(Report(third, a.Hero));

        Gossip.Learn(a.World, a.Other, told, a.World.NeedsRules.Psyche.GossipOrDefault);
        OnlyThis(a.Other);
        for (int i = 0; i < 200 && third.Psyche?.Heard?.Any(h => h.What == WorldEventKind.PowerWeakened) != true; i++)
            Gossip.Converse(a.World, a.Other, third, a.Ctx.CurrentTick + i, a.Ctx);
        Assert.Equal("brasa", Assert.Single(third.Psyche!.Heard!, h => h.What == WorldEventKind.PowerWeakened).About);
        Assert.Contains(LivingWorld.Simulation.Llm.HeardFactText.Of(a.World, third), line => line.Contains("o que enfraquece alguém, brasa", StringComparison.Ordinal));
    }

    [Fact]
    public void A_report_can_arrive_with_another_cause_and_the_wrong_belief_is_acted_on()
    {
        var a = Of(3, $"{Strong}, {Ray}", "dom", block: Origins($"{Emitter("brasa", 1, 1)}, {Emitter("brasa-curta", 90, 90)}",
            $"{Rule("brasa", "")}, {Rule("brasa-curta", "\"Damage\": [\"luz\"], \"AfterSeconds\": 5")}"), history: HistoryRules.Default);
        At(a, Near);
        var told = Report(a.Hero, a.Hero)!.Value;
        var reached = Enumerable.Range(0, 400).Select(i => Gossip.Retold(a.World, a.Hero, a.Other, told with { Fact = 10_000 + i }, a.Ctx.CurrentTick)).ToList();
        Assert.Contains(reached, r => r.About == "brasa");
        var wrong = reached.First(r => r.About == "brasa-curta" && r.Who == a.Hero.Id.Value);
        var ray = a.World.Extraordinary.Descriptors.First(d => d.Id == "raio");
        Assert.False(PowerWeakness.Exploits(a.World, a.Other, a.Hero, ray, "luz"));
        Gossip.Learn(a.World, a.Other, wrong, a.World.NeedsRules.Psyche.GossipOrDefault);
        Assert.True(PowerWeakness.Exploits(a.World, a.Other, a.Hero, ray, "luz"));
    }

    // --- guardado, ausente, igual ---

    [Fact]
    public void It_survives_the_snapshot_and_the_same_seed_gives_the_same_world()
    {
        PowerArena Run()
        {
            var a = One("\"CutPercent\": 80, \"FullDoseSeconds\": 600, \"AfterSeconds\": 60, \"HealthPerHour\": 7, \"Trait\": \"loyalty:-20\", \"Emotion\": \"fear:40\"", history: true);
            At(a, Near);
            Pass(a, 300);
            return a;
        }
        var a = Run();
        Assert.Equal(a.Hash(), Run().Hash());
        Assert.NotNull(a.State.Runtime!.Weakened);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.World))));
        var back = PositionalSnapshot.DecodeFull(PositionalSnapshot.EncodeFull(a.World, out _));
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(a.State.Runtime.Weakened, back.CarrierOf(a.Hero.Id)!.Runtime!.Weakened);
        Assert.Equal("brasa", Report(back.FindNpc(a.Hero.Id)!, a.Hero)?.About);
    }

    [Fact]
    public void Time_away_does_not_run_the_effect_down()
    {
        var a = One("\"AfterSeconds\": 60, \"HealthPerHour\": 60");
        At(a, Near);
        At(a, Away);
        int health = a.Hero.Health;
        PowerAbsence.Leave(a.World, a.Hero);
        a.World.CurrentDate = a.World.CurrentDate.AddMilliseconds(3_600_000);
        PowerAbsence.Return(a.World, a.Ctx, a.Hero, 3_600_000);
        Assert.Equal(1, Strength(a), 6);
        Assert.Equal(health, a.Hero.Health);
        Pass(a, 60);
        Assert.Equal(5, Strength(a), 6);
    }

    [Fact]
    public void The_effect_goes_to_another_universe_with_the_body_and_ends_there()
    {
        string block = Origins(Emitter("brasa", 1, 1), Rule("brasa", "\"AfterSeconds\": 3600, \"Trait\": \"agreeableness:-100\""));
        var a = Of(3, $"{Strong}, {Ray}", "dom", player: false, block: block);
        var b = Of(4, $"{Strong}, {Ray}", "raio", player: false, block: block);
        a.World.UseMultiverse(new());
        b.World.UseMultiverse(new());
        int kind = a.Hero.Personality.Agreeableness;
        Place(a.World, a.Hero, Near);
        PowerWeakness.Settle(a.World, a.Ctx, a.Hero);
        var abroad = LivingWorld.Simulation.Multiverse.Crossing.Arrive(b.World, b.Ctx, LivingWorld.Simulation.Multiverse.Crossing.Leave(a.World, a.Ctx, a.Hero, b.World.Seed));
        Assert.Equal((1.0, 0), (AttributeMechanic.StrengthMultiplier(b.World, abroad), abroad.Personality.Agreeableness));
        b.World.CurrentDate = b.World.CurrentDate.AddMilliseconds(3_600_000);
        PowerWeakness.Settle(b.World, b.Ctx, abroad);
        Assert.Equal((5.0, kind), (AttributeMechanic.StrengthMultiplier(b.World, abroad), abroad.Personality.Agreeableness));
    }

    [Fact]
    public void Two_packs_add_their_kinds_by_name()
    {
        static LivingWorld.Simulation.Packs.WorldPack Pack(string id, string type) => Packs.PackFixtures.Pack(id,
            "{ \"Extraordinary\": { \"Enabled\": true, \"Descriptors\": [" + Power(id) + "], " + Origins("", Rule(type, "\"Damage\": [\"luz\"], \"AfterSeconds\": 5")) + " } }");
        var merged = Packs.PackFixtures.Merged(Packs.PackFixtures.Village, Pack("um", "brasa"), Pack("dois", "brasa-curta"));
        Assert.Equal(["brasa", "brasa-curta"], merged["Extraordinary"]!["Origins"]!["Weaknesses"]!.AsArray().Select(w => (string)w!["Type"]!));
        Assert.Contains("brasa", Packs.PackFixtures.Refusal(Packs.PackFixtures.Village, Pack("um", "brasa"), Pack("dois", "brasa")), StringComparison.Ordinal);
    }

    // --- o dado errado ---

    [Theory]
    [InlineData("\"Type\": \"nada\"", "Weaknesses[0].Type")]
    [InlineData("\"Type\": \"brasa\", \"CutPercent\": 101", "Weaknesses[0].CutPercent")]
    [InlineData("\"Type\": \"brasa\", \"Powers\": [\"falta\"]", "Weaknesses[0].Powers")]
    [InlineData("\"Type\": \"brasa\", \"FullWithinM\": 6", "Weaknesses[0].FullWithinM")]
    [InlineData("\"Type\": \"brasa\", \"Trait\": \"beleza:3\"", "Weaknesses[0].Trait")]
    [InlineData("\"Type\": \"brasa\", \"Emotion\": \"fear:0\"", "Weaknesses[0].Emotion")]
    [InlineData("\"Type\": \"brasa\", \"Form\": \"falta\"", "Weaknesses[0].Form")]
    [InlineData("\"Type\": \"brasa\", \"ActsOn\": [\"todos\"]", "Weaknesses[0].ActsOn")]
    [InlineData("\"Type\": \"brasa\", \"Damage\": [\"luz\"]", "Weaknesses[0].AfterSeconds")]
    [InlineData("\"Type\": \"brasa\", \"BlockedBy\": [\"wall:gelo\"]", "Weaknesses[0].BlockedBy")]
    [InlineData("\"Type\": \"brasa\", \"Corte\": 3", "Weaknesses[0]")]
    [InlineData("\"Type\": \"brasa\" }, { \"Type\": \"brasa\"", "Weaknesses[].Type")]
    public void A_wrong_rule_is_refused_at_the_door_naming_the_field(string rule, string field) =>
        Assert.Contains($"Extraordinary.Origins.{field}", LoadError(Strong, Origins(Emitter("brasa", 1, 1), $"{{ {rule} }}")), StringComparison.Ordinal);

    [Fact]
    public void An_unknown_way_to_add_up_is_refused() =>
        Assert.Contains("Extraordinary.Origins.WeaknessSum", LoadError(Strong, Origins(Emitter("brasa", 1, 1), Rule("brasa", ""), ", \"WeaknessSum\": \"tudo\"")), StringComparison.Ordinal);
}
