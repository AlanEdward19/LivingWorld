using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Unit.Players;

namespace LivingWorld.Tests.Unit.Extraordinary.Catalog;

/// <summary>#1361: quem ganha a corrida pelo catálogo (criado com ela ou pela ficha) corre como o velocista do pacote: o fôlego é só da corrida e volta sozinho.</summary>
public class GiftedRunner1361Tests
{
    private const string Speed = "passo-do-poente", Flight = "voo-do-poente", Beam = "raio-de-quartzo", Body = "corpo-de-corredor", Breath = "folego-de-corredor", Reserve = "folego-de-poder";

    private static PowersView View(GiftVillage v, Npc who) => PowersView.Of(v.World, v.Context, who);

    /// <summary>Segura o comando, com o corpo de volta ao mesmo ponto a cada passo. Devolve a maior velocidade vista.</summary>
    private static double Hold(GiftVillage v, Npc who, int ms, int pace)
    {
        var start = PlayerGround.PoseOf(v.World, who);
        double top = 0;
        for (int i = 0; i < ms / 50; i++)
        {
            HighSpeedLimitsTests.Back(v.World, who, start);
            var done = v.Service.Walk(v.World, "p", 1000, 0, true, pace: pace);
            Assert.True(done.IsSuccess, done.Error);
            v.Clock.Tick(v.World, 50);
            top = Math.Max(top, HighSpeed.MpsOf(v.World, who));
        }
        HighSpeedLimitsTests.Back(v.World, who, start);
        return top;
    }

    /// <summary>Uma pista: o meio de um trecho de rua sem parede para os lados, longe de todos.</summary>
    private static void OnTheTrack(GiftVillage v, Npc who)
    {
        var world = v.World;
        bool Open(CellCoord c) => world.Map.TryGetCell(c, out _) && PowerMobility.ObstacleM(world, c) <= 0 && PlayerGround.Walkable(world, c);
        var here = PlayerGround.PoseOf(world, who);
        var spot = (from y in Enumerable.Range(1, 60) from x in Enumerable.Range(4, 60) select new CellCoord(x, y))
            .Where(c => Enumerable.Range(-2, 24).All(d => Open(new CellCoord(c.X + d, c.Y)))
                && !world.Npcs.Any(n => n.IsAlive && n.Id != who.Id && PlayerGround.PoseOf(world, n) is var p && Math.Abs(p.Y - c.Y) < 4 && p.X - c.X is > -4 and < 24)).OrderBy(c => Math.Abs(c.X - here.X) + Math.Abs(c.Y - here.Y)).First();
        PlayerControlTests.Place(world, who, spot);
        long now = world.CurrentDate.TotalMilliseconds;
        foreach (string need in new[] { "hunger", "sleep", "thirst" }) who.SetBuiltinNeedAtMs(need, 100, now);
    }

    private static (GiftVillage V, Npc Who) Gifted(bool created, params string[] powers)
    {
        var v = new GiftVillage();
        Npc who = v.Hero;
        if (created)
        {
            var made = v.Service.Character(v.World, "p", new CharacterSpec(v.World.ActiveCities().First().Id.Value, Seed: 3, Powers: [.. powers.Select(p => new CharacterPower(p, "nascenca", GiftVillage.ParcelOf(p, v.World)))]));
            Assert.True(made.IsSuccess, made.Error);
            who = PlayerCommands.ControlledBy(v.World, "p")!;
        }
        else
        {
            foreach (string power in powers) Assert.True(v.Give(power).IsSuccess, power);
            Assert.True(v.Service.Incarnate(v.World, who.Id, "p", PossessionMode.Full).IsSuccess);
        }
        v.Clock.Tick(v.World, 50);
        OnTheTrack(v, who);
        return (v, who);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Run_beam_and_flight_from_the_catalog_run_like_anyone_or_by_the_power_and_the_breath_is_only_of_the_run(bool created)
    {
        foreach (string[] powers in new string[][] { [Speed], [Speed, Beam, Flight] })
        {
            var (v, who) = Gifted(created, powers);
            var ids = v.World.CarrierOf(who.Id)!.PowerIds;
            Assert.Contains(Body, ids);
            Assert.DoesNotContain(Breath, ids); // a corrida já traz o próprio fôlego
            var fresh = View(v, who);
            Assert.Equal((1.0, powers.Length == 1 ? 0 : 100), (fresh.Breath, fresh.EnergyMax)); // só a corrida: nada de energia; com o raio, a reserva comum dele
            if (powers.Length == 1) Assert.False(fresh.Charges); // nada a carregar, nenhuma tecla
            Assert.All(fresh.Powers.Where(p => p.Effects.Any(e => e.StartsWith("movement.sprint", StringComparison.Ordinal))), p => Assert.Equal("Passive", p.Mode)); // a roda não mostra o que age sozinho

            Assert.InRange(Hold(v, who, 1500, 0), 1, v.World.Players.RunMaxMps + 0.01);
            Assert.Equal(1, PowerBreath.Share(v.World, who));
            double energy = PowerEnergy.NowMilli(v.World, v.World.CarrierOf(who.Id)!);
            Assert.True(Hold(v, who, 800, 100) > 20);
            double left = PowerBreath.Share(v.World, who)!.Value;
            Assert.InRange(left, 0, 0.95);
            Assert.Equal(energy, PowerEnergy.NowMilli(v.World, v.World.CarrierOf(who.Id)!)); // correr não gasta a energia dos outros

            PowerEnergy.Add(v.World, v.Context, who, -30); // e gastar a dos outros não tira o fôlego
            Assert.Equal(left, PowerBreath.Share(v.World, who)!.Value, 9);
            Assert.True(v.Service.Walk(v.World, "p", 0, 0).IsSuccess);
            for (int i = 0; i < 100; i++) v.Clock.Tick(v.World, 50);
            Assert.True(PowerBreath.Share(v.World, who) > left);
        }
    }

    /// <summary>Tirar a corrida e dá-la de novo não enche o fôlego: o que faltava continua a faltar, também num mundo gravado no meio.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Taking_the_run_and_giving_it_back_does_not_fill_the_breath(bool withBeam, bool reopen)
    {
        var (v, who) = Gifted(false, withBeam ? [Speed, Beam] : [Speed]);
        Hold(v, who, 1500, 100);
        Assert.True(v.Service.Walk(v.World, "p", 0, 0).IsSuccess);
        double left = PowerBreath.Share(v.World, who)!.Value;
        Assert.InRange(left, 0, 0.95);
        foreach (string power in withBeam ? new[] { Speed, Beam } : [Speed]) Assert.True(v.Service.TakePower(v.World, "local", who.Id, power).IsSuccess);
        Assert.Null(v.World.CarrierOf(who.Id));
        if (reopen)
        {
            var again = new GiftVillage(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World)));
            Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(again.World));
            (v, who) = (again, again.World.FindNpc(who.Id)!);
        }
        Assert.True(v.Give(Speed, to: who).IsSuccess);
        Assert.Equal(left, PowerBreath.Share(v.World, who)!.Value, 2);
        Assert.Null(v.World.PowerOrigins?.Practice);
        for (int i = 0; i < 100; i++) v.Clock.Tick(v.World, 50);
        Assert.True(PowerBreath.Share(v.World, who) > left + 0.02); // e volta a encher daqui
    }

    /// <summary>Quem nunca se cansou não deixa nada guardado.</summary>
    [Fact]
    public void Taking_a_run_never_used_leaves_nothing_behind()
    {
        var v = new GiftVillage();
        Assert.True(v.Give(Speed).IsSuccess);
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, Speed).IsSuccess);
        Assert.Null(v.World.PowerOrigins?.Practice);
    }

    private static JsonObject Made(string effect, string extra = "") =>
        PowerParcel.Of(JsonNode.Parse($$"""{"Id":"meu-passo","Source":"x","Effects":["{{effect}}"],"Mode":"Passive","Reliability":"Guaranteed"{{extra}}}""")!.AsObject());

    /// <summary>A corrida que o jogador inventou sem dizer o que ela gasta recebe o fôlego de todo corredor; a que é pouco mais que a de gente, ou que já diz o seu, não.</summary>
    [Theory]
    [InlineData("movement.sprint:50", "", true, 0)]
    [InlineData("movement.sprint:9", "", false, 0)]
    [InlineData("movement.sprint:50", ",\"Breath\":{\"Max\":40}", false, 0)]
    [InlineData("movement.sprint:50:30", "", false, 100)]
    public void A_run_made_by_the_player_gets_the_breath_it_does_not_bring(string effect, string extra, bool brought, double energy)
    {
        var v = new GiftVillage();
        Assert.True(v.Service.GivePower(v.World, "local", v.Hero.Id, "meu-passo", "acidente", Made(effect, extra)).IsSuccess);
        var view = View(v, v.Hero);
        Assert.Equal((brought, energy), (v.World.CarrierOf(v.Hero.Id)!.PowerIds.Contains(Breath), view.EnergyMax));
        Assert.Equal(brought || extra != "", view.Breath is not null);
        Assert.True(v.Service.TakePower(v.World, "local", v.Hero.Id, "meu-passo").IsSuccess);
        Assert.Null(v.World.CarrierOf(v.Hero.Id));
    }

    /// <summary>O mundo em que a corrida foi dada antes do fôlego: ela gastava energia de uma reserva de 600, e o que o mundo define vence.</summary>
    [Fact]
    public void A_world_saved_before_the_breath_opens_and_its_runner_still_runs()
    {
        var v = new GiftVillage();
        var old = Made("movement.sprint:28\",\"movement.sprint:260:50");
        old["Extraordinary"]!["Descriptors"]!.AsArray().Add(JsonNode.Parse("""
            {"Id":"folego-de-corredor","Name":"Fôlego de corredor","Source":"o corpo que aprendeu a correr demais","Effects":["attribute.reaction-speed:1.05"],
             "Mode":"Passive","Reliability":"Guaranteed","Energy":{"Max":600,"Regen":["base:72000"],"MasteryScale":1}}
            """));
        Assert.True(v.Service.GivePower(v.World, "local", v.Hero.Id, "meu-passo", "acidente", old).IsSuccess);
        Assert.Equal([Body, Breath, "meu-passo"], v.World.CarrierOf(v.Hero.Id)!.PowerIds);

        var again = new GiftVillage(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(v.World)));
        var who = again.World.FindNpc(v.Hero.Id)!;
        Assert.Equal(WorldSnapshot.CanonicalHash(v.World), WorldSnapshot.CanonicalHash(again.World));
        Assert.True(again.Service.Incarnate(again.World, who.Id, "p", PossessionMode.Full).IsSuccess);
        again.Clock.Tick(again.World, 50);
        OnTheTrack(again, who);
        Assert.InRange(Hold(again, who, 1500, 0), 1, again.World.Players.RunMaxMps + 0.01);
        Assert.Equal(600, View(again, who).EnergyMax);
        Assert.True(Hold(again, who, 500, 100) > 20);
        Assert.True(View(again, who).Energy < 600);

        Assert.True(again.Give(Beam, to: who).IsSuccess); // ganhar outro refaz o que vem junto, e ela continua a mesma
        Assert.Equal([Body, Breath, "meu-passo", Beam], again.World.CarrierOf(who.Id)!.PowerIds);
        Assert.Equal(600, View(again, who).EnergyMax);
    }

    [Fact]
    public void The_window_speaks_of_breath_and_of_no_key()
    {
        var run = GiftVillage.Catalog(new GiftVillage(0).World).Single(e => e.Id == Speed);
        Assert.Contains(run.Costs, c => c.Contains("fôlego", StringComparison.Ordinal) && c.Contains("volta sozinho", StringComparison.Ordinal));
        Assert.DoesNotContain(run.Does.Concat(run.Costs), t => t.Contains("energia", StringComparison.Ordinal));
        Assert.Equal("Corpo de corredor", run.Brings);
        var made = PowerCatalog.Build(new GiftVillage(0).World, [], [Made("movement.sprint:50")["Extraordinary"]!["Descriptors"]![0]!.DeepClone().AsObject()]).Single();
        Assert.Equal("Corpo de corredor, Fôlego de corredor", made.Brings);
    }
}
