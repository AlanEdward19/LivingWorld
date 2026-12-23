using LivingWorld.Domain.Cultures;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#208: a crença em possessão sai dos valores de cada um, quem trata tem um ofício que se aprende, e o ritual custa, falha e
/// ajuda a pessoa a expulsar quem a possui.</summary>
public class PossessionTreatment208Tests(ITestOutputHelper output)
{
    private const int Healing = 3, Rites = 9;
    private static readonly PossessionRite Rite = new() { Profession = Healing, Skill = Rites };

    private sealed record Town(WorldState World, WorldClock Clock, PlayerAbsenceTests.AllEvents Sink, List<Npc> Bodies, Npc Healer)
    {
        public TickContext Ctx => new(World, World.Rng, World.Scheduler, Sink);
        public int Count(WorldEventKind kind) => Sink.Events.Count(e => e.Kind == kind);
        public IEnumerable<string[]> Of(WorldEventKind kind) => Sink.Events.Where(e => e.Kind == kind).Select(e => e.Payload.Split('|'));
    }

    /// <summary>A cultura do lugar com todo mundo no mesmo ponto do eixo que pesa na crença (0 = descrente, 100 = crente).</summary>
    private static CultureRules Faith(double value) => new()
    {
        Axes = [new CultureAxis("fe")],
        Cultures = [new CultureProfile(1, new Dictionary<string, double> { ["fe"] = value })],
        Effects = [new CultureEffect(CultureTargets.PossessionBelief, "fe", 1.0)],
        Experiences = [],
        TemperamentShift = 0,
        PersonalSpread = 0,
    };

    /// <summary>Vila com <paramref name="bodies"/> possuídos de vontade média, uma casa cada, e quem conclui se importa com eles.</summary>
    private static Town Build(ulong seed, PossessionRite? rite, double faith = 100, double skill = 90, int bodies = 1, int will = 30, CultureRules? culture = null, bool noCulture = false)
    {
        var (world, _) = ScenarioRunner.Create(seed, cultureRules: noCulture ? null : culture ?? Faith(faith));
        world.UsePlayers(PlayerRules.Default with { Possession = PossessionRules.Default with { Rite = rite } });
        var sink = new PlayerAbsenceTests.AllEvents();
        var clock = new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink);
        clock.Run(world, 104); // um dia de semana, de manhã
        var adults = world.Npcs.Where(n => n.IsAlive && n.Household is { } h && world.FindHousehold(h)!.Members.Count >= 3
            && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult).ToList();
        var chosen = adults.DistinctBy(n => n.Household).Take(bodies + 1).ToList();
        var healer = chosen[^1];
        chosen.Remove(healer);
        healer.SwitchProfession(new ProfessionType(Healing));
        healer.GainSkill(new SkillType(Rites), skill, 100);
        foreach (var body in chosen)
        {
            body.ImprintPersonality(body.Personality with { EmotionalStability = will, Conscientiousness = will, Impulsivity = 100 - will });
            body.SetHealth(100);
            foreach (var kin in world.FindHousehold(body.Household!.Value)!.Members.Where(m => m != body.Id).Select(m => world.FindNpc(m)!))
            {
                kin.ImprintPersonality(kin.Personality with { Loyalty = 100 });
                kin.CreditWallet(new Money(500));
            }
        }
        sink.Events.Clear();
        return new Town(world, clock, sink, chosen, healer);
    }

    /// <summary>Possui cada corpo e faz com ele algo que ninguém reconhece: a casa conclui na hora.</summary>
    private static void Possess(Town t)
    {
        foreach (var body in t.Bodies)
        {
            Assert.True(PlayerCommands.Incarnate(t.World, t.Ctx, body.Id, $"p{body.Id.Value}").IsSuccess);
            for (int i = 0; i < 3; i++) PossessionWitness.OnOrder(t.World, t.Ctx, body, 100);
        }
    }

    /// <summary>Anda de hora em hora até <paramref name="done"/> (quem chama ou quem trata pode estar dormindo ou longe agora).</summary>
    private static void Until(Town t, Func<bool> done)
    {
        for (int h = 0; h < 48 && !done(); h++) t.Clock.Run(t.World, 1);
        Assert.True(done(), "não aconteceu em 48 h");
    }

    private static bool Holding(Town t) => t.World.Possession?.Rites?.Any(r => r.Stage == RiteStage.Holding) == true;

    [Trait("Speed", "Slow")]
    [Fact]
    public void Treatment_raises_the_rate_of_expulsion_in_at_least_18_of_20_seeds()
    {
        int wins = 0, treatedAll = 0, aloneAll = 0;
        var gate = new object();
        Parallel.For(1, 21, new ParallelOptions { MaxDegreeOfParallelism = 2 }, seed =>
        {
            int Freed(PossessionRite? rite)
            {
                var t = Build((ulong)seed, rite, bodies: 5);
                Possess(t);
                t.Clock.Run(t.World, 24 * 7);
                return t.Count(WorldEventKind.PossessionExpelled);
            }
            int treated = Freed(Rite), alone = Freed(null);
            lock (gate)
            {
                treatedAll += treated;
                aloneAll += alone;
                if (treated > alone) wins++;
            }
        });
        output.WriteLine($"expulsões com tratamento {treatedAll}/100, sem {aloneAll}/100; mais em {wins}/20 seeds");
        Assert.True(wins >= 18, $"{wins}/20 (com {treatedAll}, sem {aloneAll})");
    }

    [Fact]
    public void Who_concludes_and_cares_fetches_the_healer_pays_and_both_spend_the_hours_of_the_rite()
    {
        var t = Build(2, Rite with { SuccessBase = 1, Fee = 300 }); // paga alta: o que ele come e compra nessas horas não a esconde
        long healerCoins = t.Healer.Wallet.Amount;
        double skill = t.Healer.Skills.Get(new SkillType(Rites));
        Possess(t);
        Until(t, () => Holding(t));
        Assert.Equal(t.Healer.Id.Value.ToString(), Assert.Single(t.Of(WorldEventKind.RiteSought))[2]);
        Assert.Equal(PossessionTreatment.Action, t.Healer.BodyTask?.Action);
        Assert.Equal($"Num ritual por {t.Bodies[0].GivenName}", PlayerTasks.ThoughtOf(t.World, t.Healer));

        double before = PossessionContest.Control(t.World, t.Bodies[0], t.World.CurrentDate.TotalHours);
        t.Clock.Run(t.World, Rite.Hours + 1);

        Assert.Equal(PossessionTreatment.Strengthened, t.Of(WorldEventKind.RiteHeld).First()[3]);
        Assert.Null(t.Healer.BodyTask);
        Assert.InRange(t.Healer.Wallet.Amount, healerCoins + 250, healerCoins + 350);
        Assert.True(t.Healer.Skills.Get(new SkillType(Rites)) > skill, "tratar é praticar o ofício");
        Assert.True(PossessionContest.Control(t.World, t.Bodies[0], t.World.CurrentDate.TotalHours) < 0.75 * before, "quem possui perdeu força");
    }

    [Fact]
    public void A_failed_rite_costs_the_person_health_and_will()
    {
        var t = Build(2, Rite with { SuccessBase = 0, SuccessPerSkill = 0 });
        Possess(t);
        var body = t.Bodies[0];
        Until(t, () => Holding(t));
        int health = body.Health;
        double resistance = PossessionContest.Resistance(t.World, body, t.World.CurrentDate.TotalHours);
        t.Clock.Run(t.World, Rite.Hours + 2);
        Assert.Equal(PossessionTreatment.Failed, t.Of(WorldEventKind.RiteHeld).First()[3]);
        Assert.True(body.Health <= health - Rite.FailHealth + 1, $"{health} → {body.Health}");
        Assert.True(PossessionContest.Resistance(t.World, body, t.World.CurrentDate.TotalHours) < resistance - Rite.FailResistance);
    }

    [Fact]
    public void Without_the_belief_nobody_looks_for_a_healer_and_without_culture_there_is_no_rite()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var doubters = Build(seed, Rite, faith: 0);
            Possess(doubters);
            doubters.Clock.Run(doubters.World, 48);
            Assert.Equal(0, doubters.Count(WorldEventKind.PossessionConcluded));
            Assert.Equal(0, doubters.Count(WorldEventKind.RiteSought));

            var believers = Build(seed, Rite);
            Possess(believers);
            believers.Clock.Run(believers.World, 24); // quem trata ou quem chama pode estar dormindo ou longe agora
            Assert.True(believers.Count(WorldEventKind.RiteSought) > 0);

            var cultureless = Build(seed, Rite, noCulture: true);
            Possess(cultureless);
            cultureless.Clock.Run(cultureless.World, 48);
            Assert.True(cultureless.Count(WorldEventKind.PossessionConcluded) > 0);
            Assert.Equal(0, cultureless.Count(WorldEventKind.RiteSought));
        }
    }

    [Fact]
    public void The_strength_of_the_belief_is_the_persons_own_and_decides_how_soon_they_conclude()
    {
        var t = Build(1, null, faith: 50);
        double mid = PossessionWitness.Belief(t.World, t.Healer);
        t.Healer.SetCultureValues([CultureModel.Scale]);
        Assert.True(PossessionWitness.Belief(t.World, t.Healer) > mid);
        t.Healer.SetCultureValues([0]);
        Assert.Equal(0, PossessionWitness.Belief(t.World, t.Healer));
        Assert.Equal(0.5, mid);
    }

    [Fact]
    public void A_town_without_anyone_who_knows_keeps_looking_until_someone_learns()
    {
        var t = Build(3, Rite, skill: Rite.MinSkill - 5);
        Possess(t);
        t.Clock.Run(t.World, 30);
        Assert.Equal("-1", Assert.Single(t.Of(WorldEventKind.RiteSought))[2]);
        Assert.Equal(0, t.Count(WorldEventKind.RiteHeld));
        t.Healer.GainSkill(new SkillType(Rites), 60, 100);
        t.Clock.Run(t.World, 48);
        Assert.Contains(t.Of(WorldEventKind.RiteSought), p => p[2] == t.Healer.Id.Value.ToString());
        Assert.True(t.Count(WorldEventKind.RiteHeld) > 0);
    }

    [Fact]
    public void The_rite_needs_the_material_and_the_fee_and_the_possessor_can_walk_away_from_it()
    {
        var material = new ResourceType(77); // só do ritual: ninguém produz nem compra
        var t = Build(2, Rite with { Material = material.Id, MaterialUnits = 3 });
        Possess(t);
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Equal(PossessionTreatment.NoMaterial, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);

        t = Build(2, Rite with { Material = material.Id, MaterialUnits = 3 });
        var pantry = t.World.FindHousehold(t.Bodies[0].Household!.Value)!;
        pantry.Deposit(material, 10);
        Possess(t);
        Until(t, () => Holding(t));
        Assert.Equal(7, pantry.Stock[material]);
        t.Bodies[0].ExitBuilding();
        t.Bodies[0].SetFine(null);
        t.Bodies[0].MoveTo(new CellCoord(0, 0), t.World.CurrentDate.TotalHours);
        t.Clock.Run(t.World, Rite.Hours + 1);
        Assert.Equal(PossessionTreatment.Escaped, t.Of(WorldEventKind.RiteHeld).First()[3]);

        t = Build(2, Rite with { Fee = 1_000_000 });
        Possess(t);
        Until(t, () => t.Count(WorldEventKind.RiteHeld) > 0);
        Assert.Equal(PossessionTreatment.NoPay, Assert.Single(t.Of(WorldEventKind.RiteHeld))[3]);
    }

    [Fact]
    public void The_trade_is_learned_at_home_like_the_others()
    {
        double Child(PossessionRite? rite)
        {
            var t = Build(4, rite);
            var home = t.World.Households.First(h => h.Members.Any(m => t.World.FindNpc(m) is { IsAlive: true } n && n.AgeYears(t.World.CurrentDate) is >= 7 and <= 10));
            var child = home.Members.Select(m => t.World.FindNpc(m)!).First(n => n.IsAlive && n.AgeYears(t.World.CurrentDate) is >= 7 and <= 10);
            t.Healer.JoinHousehold(home.Id);
            home.AddMember(t.Healer.Id);
            t.Clock.Run(t.World, 24 * 30);
            return child.Skills.Get(new SkillType(Rites));
        }
        Assert.True(Child(Rite) > 0);
        Assert.Equal(0, Child(null));
    }

    [Fact]
    public void The_same_seed_repeats_and_a_world_saved_in_the_middle_of_a_rite_goes_on_the_same()
    {
        string Run(bool reopen)
        {
            var t = Build(5, Rite, bodies: 2);
            Possess(t);
            Until(t, () => Holding(t));
            var world = reopen ? WorldSnapshot.Deserialize(WorldSnapshot.Serialize(t.World)) : t.World;
            new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 72);
            return WorldSnapshot.CanonicalHash(world);
        }
        Assert.Equal(Run(false), Run(false));
        Assert.Equal(Run(false), Run(true));
    }

    [Fact]
    public void A_declared_rite_without_anyone_possessed_changes_only_the_rules_and_never_schedules()
    {
        var t = Build(6, Rite);
        t.Clock.Run(t.World, 72);
        Assert.Null(t.World.Possession);
        Assert.Equal(0, t.Count(WorldEventKind.RiteSought));
    }

    [Theory]
    [InlineData("\"Belief\": 0.8", "Players.Possession.Belief")]
    [InlineData("\"Rite\": {\"Profession\": 99, \"Skill\": 9}", "Players.Possession.Rite.Profession")]
    [InlineData("\"Rite\": {\"Profession\": 1, \"Skill\": 9, \"SuccessBase\": 2}", "Players.Possession.Rite.SuccessBase")]
    [InlineData("\"Rite\": {\"Profession\": 1, \"Skill\": 9, \"EveryHours\": 1}", "Players.Possession.Rite.EveryHours")]
    public void A_bad_scenario_is_refused_naming_the_field(string possession, string field)
    {
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "default.json")))!;
        json["Players"] = System.Text.Json.Nodes.JsonNode.Parse($"{{\"Possession\": {{{possession}}}}}");
        var loaded = ScenarioLoaderV2.LoadWorld(json.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.StartsWith(field, loaded.Error);
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "LivingWorld.slnx")) && !File.Exists(Path.Combine(dir.FullName, "AGENTS.md"))) dir = dir.Parent;
        return dir!.FullName;
    }
}
