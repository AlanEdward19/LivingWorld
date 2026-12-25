using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#208 nos mundos entregues: o ritual está ligado pelo dado onde há crença e quem o saiba (o sandbox, com a Dona Lúcia, e as aldeias de antes da indústria), e não existe nos outros.</summary>
public class DeliveredRite208Tests(ITestOutputHelper output)
{
    private static (WorldState World, WorldClock Clock, PlayerAbsenceTests.AllEvents Sink) Load(JsonObject root, ulong seed, int startHour = 9)
    {
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var sink = new PlayerAbsenceTests.AllEvents();
        return (loaded.Value.World, new WorldClock(ScenarioRunner.DefaultSystems(), sink: sink), sink);
    }

    /// <summary>Possui <paramref name="names"/>, faz com eles o que ninguém reconhece e vive uma semana: quantos se livraram, e quantos rituais houve.</summary>
    private static (int Expelled, int Sought, int Held) Week(JsonObject root, ulong seed, string[] names)
    {
        var (world, clock, sink) = Load(root, seed);
        var ctx = new TickContext(world, world.Rng, world.Scheduler, sink);
        foreach (var body in names.Select(n => world.Npcs.Single(x => x.Name == n)))
        {
            Assert.True(PlayerCommands.Incarnate(world, ctx, body.Id, $"p{body.Id.Value}").IsSuccess);
            for (int i = 0; i < 3; i++) PossessionWitness.OnOrder(world, ctx, body, 100);
        }

        clock.Run(world, 24 * 7);
        int Count(WorldEventKind kind) => sink.Events.Count(e => e.Kind == kind);
        return (Count(WorldEventKind.PossessionExpelled), Count(WorldEventKind.RiteSought), Count(WorldEventKind.RiteHeld));
    }

    private static readonly string[][] Casts = [["Marina", "Helena", "Paulo"], ["Rafael", "Marcos", "Seu Joaquim"]];

    private static JsonObject WithoutRite(JsonObject root)
    {
        root["Players"]!["Possession"]!.AsObject().Remove("Rite");
        return root;
    }

    [Trait("Speed", "Slow")]
    [Fact]
    public void In_the_sandbox_Dona_Lucia_treats_and_more_people_expel_who_possesses_them_in_at_least_18_of_20_seeds()
    {
        int wins = 0, all = 0, alone = 0, held = 0;
        var gate = new object();
        Parallel.For(1, 21, new ParallelOptions { MaxDegreeOfParallelism = 2 }, seed =>
        {
            var with = Casts.Select(c => Week(SandboxFixtures.Parse(), (ulong)seed, c)).ToList();
            var without = Casts.Select(c => Week(WithoutRite(SandboxFixtures.Parse()), (ulong)seed, c)).ToList();
            lock (gate)
            {
                int a = with.Sum(w => w.Expelled), b = without.Sum(w => w.Expelled);
                (all, alone, held) = (all + a, alone + b, held + with.Sum(w => w.Held));
                if (a > b) wins++;
                output.WriteLine($"{seed}: {a} contra {b}, {with.Sum(w => w.Sought)} procuras, {with.Sum(w => w.Held)} rituais");
            }
        });
        output.WriteLine($"expulsões {all}/120 com o ritual, {alone}/120 sem; {held} rituais; mais em {wins}/20 sementes");
        Assert.True(wins >= 18, $"{wins}/20 ({all} contra {alone})");
    }

    [Fact]
    public void In_the_sandbox_nobody_looks_for_her_without_the_belief()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var root = SandboxFixtures.Parse();
            root["CultureValues"]!["Cultures"] = new JsonArray(new JsonObject { ["Culture"] = 1, ["Values"] = new JsonObject { ["crenca"] = 0 } });
            foreach (var cast in Casts) Assert.Equal((0, 0), (Week(root, seed, cast) is var w ? w.Sought : -1, w.Held));
        }
    }

    /// <summary>A vila do menu tem quem saiba tratar desde o começo; ninguém possuído, nada roda.</summary>
    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    public void The_villages_of_the_menu_have_healers_from_the_start(string preset)
    {
        int healers = 0, adults = 0;
        for (ulong seed = 1; seed <= 6; seed++)
        {
            var (world, clock, sink) = Load(JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(preset))!.AsObject(), seed);
            var rules = PossessionTreatment.RulesOf(world);
            Assert.NotNull(rules);
            clock.Run(world, 24);
            Assert.Null(world.Possession);
            foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.AgeYears(world.CurrentDate) >= 18))
            {
                adults++;
                if (npc.Skills.Get(new(rules.Skill)) >= rules.MinSkill) healers++;
            }
        }

        output.WriteLine($"{preset}: {healers} sabem tratar, de {adults} adultos em 6 sementes");
        Assert.InRange(healers / (double)adults, 0.005, 0.15);
    }

    /// <summary>A crença é de cada um: na primeira virada do ano, em que cada pessoa ganha os valores dela, a maior parte crê o bastante para procurar o ritual e alguns não.</summary>
    [Fact]
    public void In_the_village_most_people_believe_and_some_do_not()
    {
        int believers = 0, adults = 0;
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var (world, clock, _) = Load(JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject(), seed);
            var rules = PossessionTreatment.RulesOf(world)!;
            for (int day = 0; day < 400 && world.Npcs.All(n => n.CultureValues is null); day++) clock.Run(world, 24);
            foreach (var npc in world.Npcs.Where(n => n.IsAlive && n.CultureValues is not null && n.AgeYears(world.CurrentDate) >= 18))
            {
                adults++;
                if (PossessionWitness.Belief(world, npc) >= rules.SeekBelief) believers++;
            }
        }

        output.WriteLine($"{believers} de {adults} adultos creem");
        Assert.InRange(believers / (double)adults, 0.6, 0.98);
    }

    [Theory]
    [InlineData("medieval", true)]
    [InlineData("prehistoric", true)]
    [InlineData("sandbox-casal", true)]
    [InlineData("modern", false)]
    [InlineData("futuristic", false)]
    [InlineData("creatures", false)]
    [InlineData("vale-da-brasa", false)]
    [InlineData("bairro-das-horas", false)]
    public void The_rite_exists_only_where_the_culture_has_it(string period, bool has)
    {
        string json = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "periods", period + ".json"));
        Assert.Equal(has, JsonNode.Parse(json)!["Players"]?["Possession"]?["Rite"] is not null);
        if (!has) return; // os mundos de heróis pedem pacotes somados antes de abrir
        var loaded = ScenarioLoaderV2.LoadWorld(json);
        Assert.True(loaded.IsSuccess, loaded.Error);
        Assert.NotNull(PossessionTreatment.RulesOf(loaded.Value.World));
    }

    /// <summary>A hora de sair para o emprego (o fora do mapa, o posto no bairro, a candidatura) não tira ninguém do meio de um ritual já pago, e quem tem turno antes do fim não é chamado.</summary>
    [Fact]
    public void The_job_does_not_take_anyone_out_of_the_middle_of_a_rite()
    {
        var (world, clock, _) = Load(SandboxFixtures.Parse(), 275, startHour: 6);
        var people = new[] { "Rafael", "Seu Tomás", "Marina" }.Select(n => world.Npcs.Single(x => x.Name == n)).ToList();
        var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
        clock.Run(world, 1);
        long now = world.CurrentDate.TotalMilliseconds, until = now + 5 * WorldMillis.PerHour;
        foreach (var npc in people)
        {
            npc.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, now);
            npc.SetBodyTask(new BodyTask(PossessionTreatment.Action, now, until) { Partner = lucia.Id.Value, Doing = true });
        }

        var marina = people[2];
        world.CareersLedger().Searches.RemoveAll(s => s.Npc == marina.Id.Value);
        world.CareersLedger().AddSearch(new JobSearched { Npc = marina.Id.Value, AtMs = now, PendingCareer = "ensino", PendingEmployer = 2, LeaveMs = now, InterviewAtMs = now + WorldMillis.PerHour, BackMs = now + 2 * WorldMillis.PerHour });
        CareerWork.LeaveToApply(world, new TickContext(world, world.Rng, world.Scheduler), marina, now);
        for (int h = 0; h < 4; h++)
        {
            clock.Run(world, 1);
            Assert.All(people, n => Assert.True(n.BodyTask?.Action == PossessionTreatment.Action && !CareerWork.IsAway(world, n), $"{n.Name} às {world.CurrentDate}"));
        }
    }

    [Fact]
    public void Whoever_has_a_shift_before_the_end_of_the_rite_is_not_called_to_it()
    {
        var (world, clock, _) = Load(SandboxFixtures.Parse(), 275, startHour: 6);
        clock.Run(world, 1);
        var rules = PossessionTreatment.RulesOf(world)!;
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        world.Npcs.Single(n => n.Name == "Dona Lúcia").GainSkill(new(rules.Skill), -100, 100);
        rafael.GainSkill(new(rules.Skill), 90, 100);
        rafael.SetCurrentActionAtMs(LivingWorld.Domain.Behavior.ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        rafael.SetBodyTask(null);
        var (healer, known) = PossessionTreatment.FindHealer(world, rules, world.Npcs.Single(n => n.Name == "Helena"));
        Assert.True(known);
        Assert.Null(healer);
    }
}
