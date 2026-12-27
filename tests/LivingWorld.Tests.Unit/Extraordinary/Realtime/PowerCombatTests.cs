using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: projétil, feixe, explosão, agarrão, resistência e sentido de perigo no tempo do mundo, descritos só por dado.</summary>
public class PowerCombatTests
{
    private static readonly string Bolt = Power("dardo", "\"combat.projectile:fogo:24:40:20\"");
    private static readonly string Ray = Power("raio", "\"combat.beam:luz:40:20\"");
    private static readonly string Bang = Power("estouro", "\"combat.burst:fogo:6:40:20\"");

    private static string With(params string[] powers) => string.Join(", ", powers);

    private static void Grant(PowerArena a, Npc who, string power) =>
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(a.World, a.Ctx, who.Id, power).IsSuccess);

    private static PowerUseResult Fire(PowerArena a, string power, Npc? at = null, CellCoord? cell = null)
    {
        a.Fast(0); // o relógio fino de quem joga
        var used = a.Service.UsePower(a.World, "alan", power, at?.Id.Value, cell?.X, cell?.Y);
        Assert.True(used.IsSuccess, used.Error);
        Assert.True(used.Value!.Applied, used.Value.Reason);
        return used.Value;
    }

    [Fact]
    public void A_projectile_takes_its_flight_time_and_wounds_with_the_consequences_of_a_fight()
    {
        var a = Of(3, Bolt, "dardo", apart: 8); // 12 m a 24 m/s = 500 ms
        Fire(a, "dardo", a.Other);
        a.Fast(400);
        Assert.Equal(100, a.Other.Health);
        a.Fast(150);
        Assert.InRange(a.Other.Health, 70, 90);
        Assert.Equal(CombatOutcome.Hit, a.Other.Combat!.LastIncoming);
        Assert.Equal(a.Hero.Id.Value, a.Other.Combat.LastIncomingBy);
        Assert.Contains(a.Sink.Events, e => e.Kind == WorldEventKind.Assault && e.Payload.StartsWith($"{a.Hero.Id.Value}|{a.Other.Id.Value}|poder|", StringComparison.Ordinal));
        Assert.NotNull(a.World.Crime!.GrudgeOf(a.Other.Id.Value, a.Hero.Id.Value));
    }

    [Fact]
    public void Who_leaves_the_path_during_the_flight_is_not_hit()
    {
        var a = Of(3, Bolt, "dardo", apart: 8);
        Fire(a, "dardo", a.Other);
        a.Fast(200);
        var here = PlayerGround.PoseOf(a.World, a.Other);
        Place(a.World, a.Other, new CellCoord(here.X, here.Y + 2));
        a.Fast(400);
        Assert.Equal(100, a.Other.Health);
        Assert.Equal(CombatOutcome.Missed, a.Other.Combat!.LastIncoming);
    }

    [Fact]
    public void The_windup_comes_before_the_shot_and_the_cast_shows_until_the_impact()
    {
        var a = Of(3, Power("dardo", "\"combat.projectile:fogo:24:40:20\"", extra: "\"Cast\": { \"EffectId\": \"risco\", \"WindupMs\": 600, \"CooldownMs\": 1000 }"), "dardo", apart: 8);
        Fire(a, "dardo", a.Other);
        var cast = Assert.Single(a.State.Runtime!.Casts!);
        Assert.InRange(cast.DurationMs, 1050, 1150);
        a.Fast(1000);
        Assert.Equal(100, a.Other.Health);
        a.Fast(200);
        Assert.True(a.Other.Health < 100);
    }

    private static PowerCast Shown(PowerArena a) => Assert.Single(a.State.Runtime!.Casts!);

    private const string Drawn = "\"Cast\": { \"EffectId\": \"risco\", \"WindupMs\": 500 }";

    [Fact]
    public void The_cast_says_when_and_where_it_hits_and_the_wound_and_the_case_happen_then_and_there()
    {
        var a = Of(3, Power("dardo", "\"combat.projectile:fogo:24:40:20\"", extra: Drawn), "dardo", apart: 8);
        Fire(a, "dardo", a.Other);
        long start = a.World.CurrentDate.TotalMilliseconds;
        var strike = Shown(a).Strike!;
        Assert.Equal((start + 500, start + 1000), (strike.ReleaseMs, strike.HitMs)); // 12 m a 24 m/s
        var there = PlayerGround.PoseOf(a.World, a.Other);
        Assert.Equal((there.X * 1000L + 500, there.Y * 1000L + 500, 1200L), (strike.X, strike.Y, strike.H));
        // o que o cliente lê: os mesmos instantes e o mesmo ponto, em células e metros
        var shown = System.Text.Json.JsonSerializer.SerializeToNode(LivingWorld.Api.Visual.Catalogs.PowerVisual.Of(a.World, a.Hero.Id)!,
            System.Text.Json.JsonSerializerOptions.Web)!["casts"]![0]!;
        Assert.Equal((strike.ReleaseMs, strike.HitMs), ((long)shown["releaseMs"]!, (long)shown["hitMs"]!));
        Assert.Equal((there.X + 0.5, there.Y + 0.5, 1.2), ((double)shown["hitAt"]!["x"]!, (double)shown["hitAt"]!["y"]!, (double)shown["hitAt"]!["h"]!));

        Place(a.World, a.Other, new CellCoord(there.X + 4, there.Y)); // andou no preparo: a mira é a da saída
        a.Fast(500);
        strike = Shown(a).Strike!;
        Assert.Equal((start + 500, start + 1250, there.X * 1000L + 4500), (strike.ReleaseMs, strike.HitMs, strike.X));
        a.Fast(700);
        Assert.Equal(100, a.Other.Health);
        Assert.Empty(a.World.Crime!.Cases);
        a.Fast(50);
        Assert.Equal(strike.HitMs, a.World.CurrentDate.TotalMilliseconds);
        Assert.True(a.Other.Health < 100);
        Assert.Single(a.World.Crime.Cases);
    }

    [Fact]
    public void The_shown_hit_stops_at_the_wall_and_the_beam_arrives_as_it_leaves()
    {
        var a = Of(3, Power("raio", "\"combat.beam:luz:90:60\"", extra: "\"Cast\": { \"EffectId\": \"risco\", \"DurationMs\": 300 }"), "raio");
        var (building, before, after, _) = PowerMobilityTests.Crossing(a);
        Place(a.World, a.Hero, before);
        Place(a.World, a.Other, after);
        Fire(a, "raio", a.Other);
        var strike = Shown(a).Strike!;
        Assert.Equal((a.World.CurrentDate.TotalMilliseconds, a.World.CurrentDate.TotalMilliseconds), (strike.ReleaseMs, strike.HitMs));
        Assert.InRange(strike.X, before.X * 1000L + 1000, before.X * 1000L + 2000); // a parede começa duas células adiante
        Assert.True(building.DamagePm > 0);
    }

    [Fact]
    public void Who_leaves_the_path_moves_the_shown_hit_on_and_a_lost_windup_shows_nothing()
    {
        var a = Of(3, Power("dardo", "\"combat.projectile:fogo:24:40:20\"", extra: Drawn), "dardo", apart: 10, player: false);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        var between = a.World.Npcs.First(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18);
        Place(a.World, between, new CellCoord(start.X + 5, start.Y));
        a.Fast(0);
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, "dardo", a.Other.Id, null).Value!.Applied);
        Assert.InRange(Shown(a).Strike!.X, start.X * 1000L + 5000, start.X * 1000L + 6000);
        a.Fast(550);
        Place(a.World, between, new CellCoord(start.X + 5, start.Y + 4));
        a.Fast(300);
        Assert.InRange(Shown(a).Strike!.X, start.X * 1000L + 10_000, start.X * 1000L + 11_000);

        var asleep = Of(3, Power("dardo", "\"combat.projectile:fogo:24:40:20\"", extra: Drawn), "dardo", apart: 10, player: false);
        asleep.Fast(0);
        Assert.True(PowerCommands.Use(asleep.World, asleep.Ctx, asleep.Hero, "dardo", asleep.Other.Id, null).Value!.Applied);
        asleep.Hero.SetCurrentActionAtMs(ActionType.Sleep, asleep.World.CurrentDate.TotalMilliseconds);
        asleep.Fast(500);
        Assert.Null(asleep.State.Runtime!.Casts);
    }

    [Fact]
    public void A_beam_hits_everyone_in_line_at_once_and_nobody_beside_it()
    {
        var a = Of(3, Ray, "raio", apart: 6);
        var start = PlayerGround.PoseOf(a.World, a.Hero);
        var others = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18).Take(2).ToList();
        Place(a.World, others[0], new CellCoord(start.X + 3, start.Y));
        Place(a.World, others[1], new CellCoord(start.X + 3, start.Y + 2));
        others[0].SetHealth(100);
        others[1].SetHealth(100);
        Fire(a, "raio", a.Other);
        Assert.True(a.Other.Health < 100);
        Assert.True(others[0].Health < 100);
        Assert.Equal(100, others[1].Health);
    }

    [Fact]
    public void A_burst_wounds_less_at_the_edge_and_spares_who_is_outside_the_radius()
    {
        var a = Of(3, Bang, "estouro", apart: 6);
        var center = PlayerGround.PoseOf(a.World, a.Other);
        var others = a.World.Npcs.Where(n => n.IsAlive && n.Id != a.Hero.Id && n.Id != a.Other.Id && n.AgeYears(a.World.CurrentDate) >= 18).Take(2).ToList();
        Place(a.World, others[0], new CellCoord(center.X, center.Y + 3)); // 4,5 m
        Place(a.World, others[1], new CellCoord(center.X, center.Y + 5)); // 7,5 m
        a.ClearOutdoors(center, 9, others[0], others[1]); // sem a gente da lavoura ali: cada ferido a mais assusta a casa de quem dispara, e alguém dela reage
        others[0].SetHealth(100);
        others[1].SetHealth(100);
        Fire(a, "estouro", null, center);
        Assert.True(a.Other.Health < others[0].Health && others[0].Health < 100, $"{a.Other.Health} {others[0].Health}");
        Assert.Equal(100, others[1].Health);
        Assert.Equal(100, a.Hero.Health);
    }

    [Fact]
    public void A_wall_stops_the_shot_and_takes_the_damage_instead_of_who_is_behind_it()
    {
        var a = Of(3, Power("dardo", "\"combat.projectile:fogo:24:90:60\""), "dardo");
        var (building, before, after, _) = PowerMobilityTests.Crossing(a);
        Place(a.World, a.Hero, before);
        Place(a.World, a.Other, after);
        Fire(a, "dardo", a.Other);
        a.Fast(1500);
        Assert.Equal(100, a.Other.Health);
        Assert.InRange(building.DamagePm, 1, 1000);
        var hit = Assert.Single(a.Sink.Events, e => e.Kind == WorldEventKind.StructureDamaged);
        Assert.StartsWith($"{building.Id.Value}|{building.City.Value}|{building.DamagePm}|{a.Hero.Id.Value}|", hit.Payload);
    }

    [Fact]
    public void Resistance_and_weakness_change_the_wound_by_type_and_immunity_leaves_none()
    {
        int Wound(string? shield)
        {
            string powers = shield is null ? Ray : With(Ray, shield);
            var a = Of(3, powers, "raio", apart: 6);
            if (shield is not null) Grant(a, a.Other, "escudo");
            Fire(a, "raio", a.Other);
            return 100 - a.Other.Health;
        }

        int plain = Wound(null);
        Assert.InRange(Wound(Power("escudo", "\"combat.resist:luz:50\"", mode: "Passive")), plain / 2 - 1, plain / 2 + 1);
        Assert.Equal(plain, Wound(Power("escudo", "\"combat.resist:fogo:50\"", mode: "Passive")));
        Assert.Equal(0, Wound(Power("escudo", "\"combat.resist:all:100\"", mode: "Passive")));
        Assert.InRange(Wound(Power("escudo", "\"combat.resist:fogo:50\"", mode: "Passive", extra: "\"IntrinsicVulnerabilities\": [\"luz\"]")), 2 * plain - 1, 2 * plain + 1);
    }

    [Fact]
    public void Who_senses_danger_dodges_alone_awake_and_in_range_but_not_asleep()
    {
        int Hits(bool sense, bool asleep)
        {
            int hits = 0;
            for (ulong seed = 1; seed <= 6; seed++)
            {
                var a = Of(seed, With(Ray, Power("aviso", "\"combat.danger-sense:20\"", mode: "Passive")), "raio", apart: 6, rules: r => r with { DodgeChanceValue = 0.95 });
                if (sense) Grant(a, a.Other, "aviso");
                if (asleep) a.Other.SetCurrentActionAtMs(ActionType.Sleep, a.World.CurrentDate.TotalMilliseconds);
                Fire(a, "raio", a.Other);
                if (a.Other.Health < 100) hits++;
                else Assert.Equal(CombatOutcome.Dodged, a.Other.Combat!.LastIncoming);
            }
            return hits;
        }

        Assert.Equal(6, Hits(sense: false, asleep: false));
        Assert.InRange(Hits(sense: true, asleep: false), 0, 2);
        Assert.Equal(6, Hits(sense: true, asleep: true));
    }

    [Fact]
    public void A_grab_holds_the_body_in_place_until_its_time_and_a_stronger_one_breaks_free_sooner()
    {
        long Held(string? strong)
        {
            string powers = strong is null ? Power("laço", "\"combat.grab:20:4000\"") : With(Power("laço", "\"combat.grab:20:4000\""), strong);
            var a = Of(3, powers, "laço", apart: 6);
            if (strong is not null) Grant(a, a.Other, "forte");
            Fire(a, "laço", a.Other);
            var at = PlayerGround.PoseOf(a.World, a.Other);
            long until = a.Other.Combat!.HeldUntilMs - a.World.CurrentDate.TotalMilliseconds;
            Assert.True(PowerCombat.IsHeld(a.World, a.Other));
            a.Fast((int)(until / Fine) * Fine - Fine);
            Assert.Equal(at, PlayerGround.PoseOf(a.World, a.Other));
            a.Fast(2 * Fine);
            Assert.False(PowerCombat.IsHeld(a.World, a.Other));
            return until;
        }

        Assert.True(Held(Power("forte", "\"attribute.strength:3\"", mode: "Passive")) < Held(null));
    }

    [Fact]
    public void A_player_held_by_someone_cannot_walk_nor_leap()
    {
        var a = Of(3, With(Power("laço", "\"combat.grab:20:4000\""), Power("mola", "\"movement.leap:60:30\"")), "mola", apart: 3);
        Grant(a, a.Other, "laço");
        Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Other, "laço", a.Hero.Id, null).Value!.Applied);
        Assert.StartsWith(PlayerCommands.Conflict, a.Service.Walk(a.World, "alan", 1000, 0).Error);
        var here = PlayerGround.PoseOf(a.World, a.Hero);
        Assert.False(a.Service.UsePower(a.World, "alan", "mola", null, here.X + 3, here.Y).Value!.Applied);
    }

    [Theory]
    [InlineData("dardo")]
    [InlineData("raio")]
    [InlineData("estouro")]
    public void Player_and_npc_with_the_same_power_do_the_same_damage(string power)
    {
        int Wound(bool player)
        {
            var a = Of(5, With(Bolt, Ray, Bang), power, apart: 6, player: player);
            if (player) Fire(a, power, a.Other);
            else Assert.True(PowerCommands.Use(a.World, a.Ctx, a.Hero, power, a.Other.Id, null).Value!.Applied);
            a.Fast(500);
            return a.Other.Health;
        }

        int wounded = Wound(player: true);
        Assert.True(wounded < 100);
        Assert.Equal(wounded, Wound(player: false));
    }

    [Fact]
    public void A_wound_can_drop_the_form_that_needs_health()
    {
        string brute = Power("bruto", extra: "\"Forms\": [{ \"Id\": \"pedra\", \"Effects\": [\"combat.resist:fogo:10\"], \"Loss\": [\"health:85\"] }]");
        var a = Of(3, With(Ray, brute), "raio", apart: 6);
        Grant(a, a.Other, "bruto");
        Assert.True(PowerCommands.Form(a.World, a.Ctx, a.Other, "pedra").IsSuccess);
        Fire(a, "raio", a.Other);
        Assert.True(a.Other.Health < 85);
        Assert.Null(a.World.CarrierOf(a.Other.Id)!.Runtime!.FormId);
    }

    [Fact]
    public void The_strength_and_the_hide_of_a_form_count_in_a_common_punch()
    {
        int Punch(string? form, string? hide)
        {
            var a = Of(3, With(Power("bruto", extra: "\"Forms\": [{ \"Id\": \"forte\", \"Effects\": [\"attribute.strength:3\"] }]"),
                Power("couro", "\"combat.resist:impact:100\"", mode: "Passive")), "bruto", apart: 1);
            if (hide is not null) Grant(a, a.Other, hide);
            if (form is not null) Assert.True(a.Service.Form(a.World, "alan", form).IsSuccess);
            var hit = a.Service.Strike(a.World, "alan", a.Other.Id);
            Assert.True(hit.IsSuccess, hit.Error);
            return hit.Value!.Damage;
        }

        Assert.True(Punch("forte", null) >= 2 * Punch(null, null));
        Assert.Equal(0, Punch("forte", "couro"));
    }

    [Theory]
    [InlineData("combat.projectile:fogo:0:40:20")]
    [InlineData("combat.beam:40:20")]
    [InlineData("combat.burst:fogo:4:30")]
    [InlineData("combat.grab:20")]
    [InlineData("combat.resist:fogo:120")]
    [InlineData("combat.danger-sense:nada")]
    public void A_malformed_combat_token_is_refused_at_load_citing_the_power(string token) =>
        Assert.Contains("Descriptors[ruim].Effects", LoadError(Power("ruim", $"\"{token}\"")));

    [Fact]
    public void A_shot_needs_will_and_a_target_in_range()
    {
        Assert.Contains("Descriptors[ruim].Mode", LoadError(Power("ruim", "\"combat.beam:luz:40:20\"", mode: "Passive")));
        var a = Of(3, Power("curto", "\"combat.beam:luz:3:20\""), "curto", apart: 6);
        Assert.Contains("longe demais", a.Service.UsePower(a.World, "alan", "curto", a.Other.Id.Value, null, null).Value!.Reason);
        Assert.Contains("diga em quem", a.Service.UsePower(a.World, "alan", "curto", null, null, null).Value!.Reason);
        Assert.Equal(100, a.Other.Health);
    }

    [Fact]
    public void What_a_power_built_in_the_middle_stops_the_grab_and_the_touch()
    {
        var a = Of(3, Power("fio", "\"combat.grab:20:3000\""), "fio");
        Assert.True(PowerShots.InSight(a.World, a.Hero, a.Other));
        var at = PlayerGround.PoseOf(a.World, a.Hero);
        var middle = new CellCoord(at.X + 1, at.Y);
        a.World.AddExtraordinaryConstruct(new ExtraordinaryConstruct(1, a.Hero.Id, "muro", 1, middle, [middle], 100, 100, a.World.CurrentDate.TotalHours, long.MaxValue, "pedra"));
        Assert.False(PowerShots.InSight(a.World, a.Hero, a.Other));
        Assert.False(a.Service.UsePower(a.World, "alan", "fio", a.Other.Id.Value, null, null).Value!.Applied);
    }
}
