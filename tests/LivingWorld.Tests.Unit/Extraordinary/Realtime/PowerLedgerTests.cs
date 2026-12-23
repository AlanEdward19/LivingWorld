using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Extraordinary.Realtime.PowerArena;

namespace LivingWorld.Tests.Unit.Extraordinary.Realtime;

/// <summary>ADR-0073: a energia é uma conta que fecha: rende pelo que a pessoa fez em cada trecho, trocar de forma não cria nenhuma, a recusa não muda o
/// mundo e quem está parado não é regravado.</summary>
public class PowerLedgerTests
{
    private static string Reserve(string regen, double start = 0, double charge = 0) =>
        FormattableString.Invariant($"\"Energy\": {{ \"Max\": 100, \"Start\": {start}, \"Regen\": [{regen}], \"ChargePerSecond\": {charge} }}");

    private const string Forms = """
        , "Forms": [ { "Id": "grande", "EnergyFactor": 4, "Costs": ["energy.spend:5"] }, { "Id": "pequena", "EnergyFactor": 0.5, "Costs": ["energy.spend:5"] },
          { "Id": "cara", "EnergyFactor": 1, "Costs": ["energy.spend:90"] } ]
        """;

    private static void Act(PowerArena a, ActionType action) => a.Hero.SetCurrentActionAtMs(action, a.World.CurrentDate.TotalMilliseconds);

    [Fact]
    public void Each_stretch_yields_by_what_the_person_did_in_it()
    {
        var a = Of(3, Power("brasa", extra: Reserve("\"rest:3600\"")), "brasa");
        PowerEnergy.Refresh(a.World, a.Ctx, a.Hero); // a reserva que começa vazia tem hora de partida
        a.Fast(4000);
        Assert.Equal(0, a.Energy, 1);
        Act(a, ActionType.Sleep);
        a.Fast(10_000);
        Assert.Equal(10, a.Energy, 1);
        Act(a, ActionType.Idle);
        Assert.Equal(10, a.Energy, 1); // acordar não apaga o que o sono rendeu
        a.Fast(5000);
        Assert.Equal(10, a.Energy, 1);
        Act(a, ActionType.Sleep);
        Assert.Equal(10, a.Energy, 1); // nem dormir rende pelo que se passou acordado
    }

    [Fact]
    public void The_sun_yields_from_dawn_to_dusk_however_often_it_is_checked()
    {
        double Day(bool often)
        {
            var a = Of(3, Power("brasa", extra: Reserve("\"sun:4\"")), "brasa", player: false);
            for (int hour = 0; hour <= 24; hour++) // a primeira abre a conta
            {
                a.World.CurrentDate = LivingWorld.Domain.Shared.WorldDate.FromHours(a.World.Calendar, a.World.CurrentDate.TotalHours + 1);
                if (often) PowerEnergy.Refresh(a.World, a.Ctx, a.Hero);
                new PowerRealtimeSystem().Tick(a.World, a.Ctx);
            }
            return a.Energy;
        }

        Assert.Equal(48, Day(often: true), 0); // doze horas de sol
        Assert.Equal(48, Day(often: false), 0);
    }

    [Theory]
    [InlineData(ActionType.Sleep)]
    [InlineData(ActionType.Travel)]
    public void Sleeping_or_leaving_ends_the_charge_with_what_it_gave(ActionType action)
    {
        var a = Of(3, Power("brasa", extra: Reserve("", start: 0.1, charge: 10)), "brasa", player: false);
        Assert.True(PowerCommands.Charge(a.World, a.Ctx, a.Hero, on: true).IsSuccess);
        a.Fast(2000);
        Act(a, action);
        Assert.Null(a.State.Runtime!.ChargeFromMs);
        Assert.Equal(30, a.Energy, 1);
        a.Fast(500);
        Assert.Equal(30, a.Energy, 1);
    }

    [Fact]
    public void Switching_forms_never_creates_energy_and_what_does_not_fit_is_lost()
    {
        var a = Of(3, Power("brasa", extra: Reserve("", start: 0.8) + Forms), "brasa");
        Assert.True(a.Service.Form(a.World, "alan", "grande").IsSuccess);
        Assert.Equal((75.0, 400L), (a.Energy, PowerEnergy.MaxMilli(a.World, a.State) / 1000));
        Assert.True(a.Service.Form(a.World, "alan", null).IsSuccess);
        Assert.Equal(75, a.Energy, 3);
        Assert.True(a.Service.Form(a.World, "alan", "pequena").IsSuccess); // cabem 50 dos 70
        Assert.Equal(50, a.Energy, 3);
        Assert.True(a.Service.Form(a.World, "alan", "grande").IsSuccess);
        Assert.Equal(45, a.Energy, 3);
    }

    [Fact]
    public void A_form_that_cannot_be_paid_leaves_the_current_one_and_the_world_as_they_were()
    {
        var a = Of(3, Power("brasa", extra: Reserve("", start: 0.8) + Forms), "brasa");
        Assert.True(a.Service.Form(a.World, "alan", "pequena").IsSuccess);
        string hash = a.Hash();
        Assert.Contains("energy.spend", a.Service.Form(a.World, "alan", "cara").Error);
        Assert.Equal((hash, "pequena"), (a.Hash(), a.State.Runtime!.FormId));
    }

    [Fact]
    public void A_refusal_changes_nothing_and_the_replay_without_it_reaches_the_same_world()
    {
        string ray = Power("raio", "\"combat.beam:luz:40:20\"", costs: "\"energy.spend:60\"", extra: Reserve("\"base:36\"", start: 0.8, charge: 5) + Forms
            + ", \"IntrinsicVulnerabilities\": [\"brasa\"]");
        string emitters = "\"Origins\": { \"Emitters\": [{ \"Id\": \"fonte\", \"Type\": \"brasa\", \"Source\": \"place:1:1\", \"RadiusM\": 6, \"DosePerHour\": 10 }] }";
        var a = Of(9, ray, "raio", apart: 4, block: emitters);
        a.Service.Logout(a.World, "alan");
        string start = WorldSnapshot.Serialize(a.World);
        var service = new PlayerService(a.Sink);
        Assert.True(service.Incarnate(a.World, a.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(a.World, "admin", Fine).IsSuccess);
        void Run(int ms) { for (int i = 0; i < ms / Fine; i++) a.Clock.Tick(a.World, Fine); }
        void Refused(Func<bool> command)
        {
            string hash = a.Hash();
            int records = service.Log.Records.Count;
            Assert.False(command());
            Assert.Equal((hash, records), (a.Hash(), service.Log.Records.Count));
        }

        var there = PlayerGround.PoseOf(a.World, a.Other);
        Refused(() => service.UsePower(a.World, "alan", "raio", null, -5, -5).IsSuccess); // fora do mapa
        Refused(() => service.UsePower(a.World, "alan", "raio", 999_999, null, null).IsSuccess);
        Refused(() => service.UsePower(a.World, "alan", "nenhum", null, null, null).IsSuccess);
        Refused(() => service.Form(a.World, "alan", null).IsSuccess);
        Refused(() => service.Form(a.World, "alan", "cara").IsSuccess);
        Assert.True(service.Charge(a.World, "alan", true).IsSuccess);
        Run(1000);
        Refused(() => service.Charge(a.World, "alan", true).IsSuccess);
        Refused(() => service.Walk(a.World, "alan", 99_999, 0).IsSuccess); // rumo inválido: a carga segue
        Assert.NotNull(a.State.Runtime!.ChargeFromMs);
        Assert.True(service.Form(a.World, "alan", "grande").IsSuccess);
        Assert.True(service.UsePower(a.World, "alan", "raio", null, there.X, there.Y).IsSuccess);
        Refused(() => service.UsePower(a.World, "alan", "raio", null, there.X, there.Y).IsSuccess); // sem energia
        Run(1000);

        var replayed = PlayerReplay.Run(start, service.Log.Records, new WorldClock(ScenarioRunner.DefaultSystems(extraordinary: a.World.Extraordinary)),
            new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents(), a.World.CurrentDate.TotalMilliseconds);
        Assert.Equal(a.Hash(), WorldSnapshot.CanonicalHash(replayed));
    }

    [Fact]
    public void Who_is_still_is_not_rewritten_by_the_hour()
    {
        var a = Of(3, Power("brasa", extra: Reserve("\"rest:5\"", start: 0.5) + Forms), "brasa", player: false);
        void Hour() => new PowerRealtimeSystem().Tick(a.World, a.Ctx);
        Hour();
        var settled = a.State;
        Hour();
        Assert.Same(settled, a.State);
    }

    [Fact]
    public void Objects_are_placed_even_when_someone_was_exposed_first()
    {
        string ring = "{ \"Shape\": \"Cylinder\", \"LengthMm\": 8, \"WidthMm\": 25, \"HeightMm\": 25, \"WallMm\": 3, \"Material\": 1 }";
        string block = "\"Origins\": { \"Artifacts\": [{ \"Id\": \"aro\", \"Parts\": [" + ring + "], \"Powers\": [\"brasa\"], \"LifeHours\": 5000, \"Value\": 500 }] }";
        var a = Of(3, Power("brasa"), "brasa", block: block);
        a.World.SetPowerOrigins(new PowerOriginState([], [new PowerDose(a.Other.Id.Value, "brasa", 10, a.World.CurrentDate.TotalHours)]));
        new PowerRealtimeSystem().Tick(a.World, a.Ctx);
        Assert.Single(a.World.PowerOrigins!.Artifacts);
        Assert.Single(a.World.PowerOrigins.Doses);
        a.World.SetPowerOrigins(a.World.PowerOrigins with { Artifacts = [] }); // o que acabou não volta
        new PowerRealtimeSystem().Tick(a.World, a.Ctx);
        Assert.Empty(a.World.PowerOrigins!.Artifacts);
    }

    [Fact]
    public void A_leap_lasts_longer_where_gravity_is_weaker()
    {
        long Air(string block)
        {
            var a = Of(3, Power("mola", "\"movement.leap:60:8\""), "mola", block: block);
            var here = PlayerGround.PoseOf(a.World, a.Hero);
            Assert.True(a.Service.UsePower(a.World, "alan", "mola", null, here.X + 3, here.Y).Value!.Applied);
            return a.State.Runtime!.Air!.EndMs - a.State.Runtime.Air.StartMs;
        }

        long home = Air("");
        Assert.InRange(Air("\"Origins\": { \"Environment\": { \"GravityG\": 0.25, \"Star\": 1 } }"), 2 * home - 2, 2 * home + 2);
    }

    [Fact]
    public void Running_by_power_waives_the_tiredness_but_not_the_health()
    {
        var a = Of(3, Power("corredor", "\"movement.sprint:12:1\"", mode: "Passive", extra: Reserve("", start: 1)), "corredor");
        a.Hero.SetSleep(0, a.World.CurrentDate.TotalHours);
        Assert.True(PlayerWalk.CanExert(a.World, a.Hero));
        a.Hero.SetHealth(a.World.Players.ExertionMinHealth - 1);
        Assert.False(PlayerWalk.CanExert(a.World, a.Hero));
    }
}
