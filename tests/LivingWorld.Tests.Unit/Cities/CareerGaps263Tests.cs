using System.Text.Json.Nodes;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#263 (lacunas da auditoria): o humor pesa no desempenho do turno (e a promoção e a demissão leem a nota), a casa que mora de aluguel paga ao locador e recebe o aviso de despejo
/// quando atrasa, e quem vai a pé sai a caminhada e a folga antes do turno, não uma hora cheia antes. Tudo do dado (<c>careers.json</c>, <c>Tenancies</c> do sandbox).</summary>
public class CareerGaps263Tests
{
    private static (WorldState World, WorldClock Clock) Load(Action<JsonObject>? edit = null, bool neighbors = false, ulong seed = 263)
    {
        var root = SandboxFixtures.Parse();
        if (!neighbors) SandboxFixtures.WithoutNeighbors(root);
        root["Seed"] = seed;
        edit?.Invoke(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        return result.Value;
    }

    private static JsonObject CareersOf() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!.DeepClone().AsObject();

    private static void Hours(WorldState world, WorldClock clock, int hours) { for (int h = 0; h < hours; h++) clock.Tick(world); }

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    /// <summary>Marina briga três vezes com Rafael: ele fica com raiva (a mesma conta do humor que a aceitação social lê).</summary>
    private static void Anger(WorldState world, Npc rafael, Npc marina)
    {
        var argue = world.ObjectCatalog!.Social!.Find("argue")!;
        for (int i = 0; i < 3; i++) MoodMechanic.OnSocial(world, argue, marina, rafael, accepted: true, Now(world));
    }

    private static void Rested(WorldState world, Npc npc)
    {
        foreach (var need in new[] { "hygiene", "fun", "bladder", "social", "thirst" }) HomeLife.Add(world, npc, need, 100, Now(world));
        npc.SetHunger(100, world.CurrentDate.TotalHours);
        npc.SetSleep(100, world.CurrentDate.TotalHours);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void An_angry_worker_performs_worse_by_the_mood_weight_of_the_data(bool moodWeight)
    {
        var (world, _) = Load(moodWeight ? null : root =>
        {
            var careers = CareersOf();
            foreach (var c in careers["careers"]!.AsArray()) c!["performance"]!.AsObject().Remove("mood");
            root["Careers"] = careers;
        });
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        var marina = world.Npcs.Single(n => n.Name == "Marina");
        var def = world.ObjectCatalog!.Careers!.Find("escritorio")!;
        Rested(world, rafael);
        double calm = CareerWork.Performance(world, rafael, def, Now(world));

        Anger(world, rafael, marina);
        double angry = CareerWork.Performance(world, rafael, def, Now(world));

        if (moodWeight) Assert.True(angry < calm - 3, $"calmo {calm:F1}, com raiva {angry:F1}");
        else Assert.Equal(calm, angry, 6); // controle: sem o peso do humor no dado, a raiva não muda a nota
    }

    [Theory]
    [InlineData(3.0, true)]
    [InlineData(0.0, false)]
    public void An_angry_streak_costs_the_job_through_the_mood_weight_and_without_it_the_rested_worker_keeps_it(double mood, bool fired)
    {
        var (world, clock) = Load(root => root["Careers"] = JsonNode.Parse($$"""
        {"careers":[{"id":"escritorio","name":"Escritório","employerType":2,"commuteMin":40,"performance":{"needs":{"sleep":1},"mood":{{mood.ToString(System.Globalization.CultureInfo.InvariantCulture)}}},
            "levels":[{"id":"a","title":"Auxiliar","wagePerHour":9,"startHour":9,"hours":8,"days":[0,1,2,3,4,5,6],"demoteBelow":60,"demoteAfter":1}]}]}
        """));
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        Rested(world, rafael);
        Anger(world, rafael, world.Npcs.Single(n => n.Name == "Marina"));

        Hours(world, clock, 12);

        Assert.Equal(fired, world.Careers!.JobOf(rafael.Id.Value) is null); // a demissão lê a nota do turno, que agora tem o humor
        Assert.Equal(fired, world.Careers.Notices.Any(n => n.Kind == "fired"));
    }

    [Fact]
    public void The_tenant_household_pays_the_monthly_rent_to_the_landlord_and_the_owner_household_gets_no_rent()
    {
        var (world, clock) = Load(neighbors: true);
        var helena = world.Npcs.Single(n => n.Name == "Helena");
        var joaquim = world.Npcs.Single(n => n.Name == "Seu Joaquim");
        var rafael = world.Npcs.Single(n => n.Name == "Rafael");
        var ledger = world.Careers!;
        Assert.Equal(joaquim.Id.Value, ledger.TenancyOf(helena.Household!.Value.Value)!.Landlord);
        Assert.NotNull(ledger.BillOf(helena.Household!.Value.Value, "aluguel"));
        Assert.Null(ledger.BillOf(rafael.Household!.Value.Value, "aluguel")); // a casa do casal é dele: sem aluguel
        long coins = world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.ActiveCities().Sum(c => c.Treasury.Amount);

        var rent = ledger.BillOf(helena.Household!.Value.Value, "aluguel")!;
        long got = -1;
        for (int h = 0; h < 24 * 6; h++)
        {
            long paid = rent.Paid, before = joaquim.Wallet.Amount;
            clock.Tick(world);
            if (paid == 0 && rent.Paid > 0) got = joaquim.Wallet.Amount - before; // a hora em que a casa pagou
        }

        Assert.Equal(280, rent.Paid); // o valor do dado, uma vez no mês
        Assert.True(got >= 280, $"na hora do pagamento o locador recebeu {got}"); // na carteira dele, não no tesouro da cidade
        Assert.Equal(coins, world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.ActiveCities().Sum(c => c.Treasury.Amount)); // a moeda só muda de mão
        Assert.DoesNotContain(ledger.Notices, n => n.Kind == "evict-warning");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Rent_left_unpaid_brings_the_eviction_warning_the_data_dates(bool evictWarn)
    {
        var (world, clock) = Load(root =>
        {
            var careers = CareersOf();
            var rent = careers["bills"]!.AsArray().First(b => b!["id"]!.ToString() == "aluguel")!.AsObject();
            rent["fixed"] = 1_000_000; // ninguém da casa tem isso
            if (!evictWarn) rent.Remove("evictWarnDays");
            root["Careers"] = careers;
        }, neighbors: true);
        var helena = world.Npcs.Single(n => n.Name == "Helena");
        var household = world.FindHousehold(helena.Household!.Value)!;

        bool warned = false;
        for (int h = 0; h < 24 * 15; h++) // emitido no dia 1, vence 5 dias depois, o aviso 7 dias depois do vencimento
        {
            clock.Tick(world);
            warned |= world.Careers!.Notices.Any(n => n.Kind == "evict-warning" && n.Text.Contains("Seu Joaquim")); // a fila de avisos guarda os últimos (noticeKeep)
        }

        Assert.Equal(evictWarn, warned);
        Assert.Equal(evictWarn ? 1 : 0, household.RentArrearsMonths);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(40)]
    public void On_foot_the_worker_leaves_the_walk_and_the_margin_before_the_shift_not_a_whole_hour(int margin)
    {
        var run = Couple(body: false, 7, 275, root =>
        {
            var careers = CareersOf();
            careers["rules"]!["commuteMarginMin"] = margin;
            root["Careers"] = careers;
        });
        long departed = 0, arrived = 0;
        Live(run, 1, w =>
        {
            if (departed == 0 && w.Careers!.JobOf(run.Marina.Id.Value) is { DepartMs: > 0 } job) (departed, arrived) = (job.DepartMs, job.ArriveMs);
        });
        var marinaJob = run.World.Careers!.JobOf(run.Marina.Id.Value)!;
        long start = (departed / (24L * 3_600_000)) * 24L * 3_600_000 + 8 * 3_600_000L; // o monitor escolar começa às 8 (dado)
        long walk = marinaJob.CommuteMs;

        Assert.True(departed >= start - walk - margin * 60_000L, $"saiu {(start - departed) / 60_000} min antes, a ida é de {walk / 60_000} min");
        Assert.True(departed <= start - walk - margin * 60_000L + 5 * 60_000L, $"saiu {(start - departed) / 60_000} min antes, a ida é de {walk / 60_000} min"); // no passo do mundo, não na hora cheia
        Assert.Equal(start, arrived); // chega na hora: a caminhada cabe na folga
    }
}
