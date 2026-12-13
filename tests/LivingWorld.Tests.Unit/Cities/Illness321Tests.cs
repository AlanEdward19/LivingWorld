using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#321 (ADR-0060): doenças do sandbox vividas no corpo. Pega-se do ambiente ou de quem contagia no contato do passo fino (a visita, a conversa, o turno, a compra), o corpo sente
/// pelo gancho dos sintomas (#320), o doente falta avisando (com atestado o dia é pago), toma o remédio de casa ou manda comprar na loja do bairro, vai ao médico se não melhora e não visita
/// ninguém. Antes desta issue nada disso existia: ninguém adoecia de nada além da comida estragada.</summary>
public class Illness321Tests
{
    private const int Step = 500;
    private const long HourMs = WorldMillis.PerHour;

    /// <summary>O bloco <c>Illness</c> do catálogo sem o ambiente (só a doença que o teste introduz) e com a edição do teste.</summary>
    private static Action<JsonObject> Illness(Action<JsonObject>? edit = null) => root =>
    {
        var block = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Illness"]!.DeepClone().AsObject();
        foreach (var p in block["profiles"]!.AsArray()) p!["ambient"] = new JsonArray(new JsonArray(0, 0));
        edit?.Invoke(block);
        root["Illness"] = block;
    };

    private static JsonObject Profile(JsonObject block, string id) => block["profiles"]!.AsArray().Single(p => (string)p!["id"]! == id)!.AsObject();

    private static Npc Who(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static long Tally(WorldState world, string key) => world.Illness?.Tally.GetValueOrDefault(key) ?? 0;

    // ---------------- o contágio pela visita ----------------

    /// <summary>O mundo da visita do #286 (semente 272, quem atende sempre recebe, Marina conduzida: Rafael atende), com a edição do bloco de doença.</summary>
    private static (WorldState World, WorldClock Clock, PlayerService Service) Neighbourhood(Action<JsonObject> illness)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = 272;
        var social = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "social.json")))!["Social"]!.AsObject();
        social["rules"]!["visits"]!["welcome"]!["base"] = 1000;
        root["Social"] = social.DeepClone();
        SmallRealisms289Tests.OldVisits(root); // #289: a visita das 07:00 é do costume de antes (hoje ninguém toca em quem levantou há menos de 2 h); o teste é sobre a doença
        illness(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        return (world, clock, new PlayerService(new AllEvents()));
    }

    /// <summary>Às 07:00, Marina conduzida; com <paramref name="visit"/>, Dona Lúcia é empurrada a visitar (a vontade de conversa lá embaixo) até entrar; sem, o mesmo tempo passa sem empurrão.</summary>
    private static bool LuciaVisits(WorldState world, WorldClock clock, PlayerService service, bool visit, int tries = 6000)
    {
        var lucia = Who(world, "Dona Lúcia");
        while (world.CurrentDate.TotalMilliseconds / HourMs % 24 != 7) clock.Tick(world, 1000);
        Assert.True(service.SetTickDelta(world, "alan", Step).IsSuccess);
        Assert.True(service.Incarnate(world, Who(world, "Marina").Id, "alan", PossessionMode.Full).IsSuccess);
        bool inside = false;
        for (int i = 0; i < tries && !inside; i++)
        {
            if (visit && Visits.Of(world, lucia.Id.Value) is null)
            {
                lucia.SetSocial(45, world.CurrentDate.TotalHours);
                var home = world.FindHousehold(lucia.Household!.Value)!;
                if (lucia.CurrentLocation != home.Location) lucia.MoveTo(home.Location, 0);
            }

            clock.Tick(world, Step);
            if (visit && Visits.Of(world, lucia.Id.Value) is null) Visits.TryDecide(world, Ctx(world), lucia);
            inside = Visits.Of(world, lucia.Id.Value) is { Stage: "inside" };
        }

        return inside;
    }

    /// <summary>Dona Lúcia pegou um resfriado e ainda não sente nada (o sintoma vem em 20 h; o resfriado contagia 24 h antes): na visita, quem a recebe pega pela chance do dado.</summary>
    private static (WorldState World, bool Inside) ContagiousVisit(bool visit, double chance)
    {
        var (world, clock, service) = Neighbourhood(Illness(b => Profile(b, "cold")["contact"] = new JsonObject { ["visit"] = chance }));
        var lucia = Who(world, "Dona Lúcia");
        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(world, lucia, "cold", Now(world) + 20 * HourMs));
        Assert.False(LivingWorld.Simulation.Objects.Illness.Unwell(world, lucia, Now(world))); // ainda sem sintoma: ela sai visitando
        return (world, LuciaVisits(world, clock, service, visit));
    }

    [Fact]
    public void A_contagious_neighbour_who_visits_the_couple_passes_the_cold_to_whoever_receives_her_and_without_the_visit_nobody_catches_it()
    {
        var (world, inside) = ContagiousVisit(visit: true, chance: 1);
        Assert.True(inside, "Dona Lúcia não chegou a entrar");
        var lucia = Who(world, "Dona Lúcia");
        var rafael = Who(world, "Rafael");
        var c = LivingWorld.Simulation.Objects.Illness.CaseOf(world, rafael);
        Assert.NotNull(c);
        Assert.Equal(("cold", "visit", (long?)lucia.Id.Value), (c!.Profile, c.Via, c.Source));
        Assert.True(c.OnsetMs >= c.InfectedMs + 24 * HourMs && c.OnsetMs <= c.InfectedMs + 72 * HourMs, "a incubação segue o dado (24–72 h)");
        Assert.Contains(rafael.Symptoms!.Episodes, e => e.Cause == "ill-cold" && e.StartMs == c.OnsetMs); // o corpo sente pelo gancho dos sintomas (#320), no fim da incubação

        var (calm, calmInside) = ContagiousVisit(visit: false, chance: 1);
        Assert.False(calmInside);
        Assert.Null(LivingWorld.Simulation.Objects.Illness.CaseOf(calm, Who(calm, "Rafael"))); // sem a visita, ninguém pega
        Assert.Null(LivingWorld.Simulation.Objects.Illness.CaseOf(calm, Who(calm, "Marina")));

        var (immune, immuneInside) = ContagiousVisit(visit: true, chance: 0);
        Assert.True(immuneInside);
        Assert.Null(LivingWorld.Simulation.Objects.Illness.CaseOf(immune, Who(immune, "Rafael"))); // a visita com a chance do dado em zero: ninguém pega
    }

    [Fact]
    public void A_neighbour_who_feels_the_illness_does_not_go_visiting_and_a_healthy_one_does()
    {
        var (sick, sickClock, sickService) = Neighbourhood(Illness());
        var lucia = Who(sick, "Dona Lúcia");
        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(sick, lucia, "cold", Now(sick) - 12 * HourMs));
        Assert.True(LivingWorld.Simulation.Objects.Illness.Unwell(sick, lucia, Now(sick)));
        Assert.False(LuciaVisits(sick, sickClock, sickService, visit: true, tries: 3000));
        Assert.Null(Visits.Of(sick, lucia.Id.Value));

        var (well, wellClock, wellService) = Neighbourhood(Illness());
        Assert.True(LuciaVisits(well, wellClock, wellService, visit: true, tries: 3000));
    }

    // ---------------- o trabalho ----------------

    private sealed record Day(int SickCalls, string? SickText, long SickPaid, int Paid);

    /// <summary>Rafael com gripe no pico (o sintoma começou há 5 h) na manhã do turno: um dia do laço do servidor, contando os avisos dele.</summary>
    private static Day FluMorning(bool note)
    {
        var run = Couple(body: false, 7, 275, Illness());
        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(run.World, run.Rafael, "flu", Now(run.World) - 5 * HourMs));
        if (note) LivingWorld.Simulation.Objects.Illness.CaseOf(run.World, run.Rafael)!.NoteUntilMs = Now(run.World) + 3 * 24 * HourMs;
        var seen = new HashSet<long>();
        int calls = 0, paid = 0;
        long sickMs = -1, sickPaid = 0;
        string? text = null;
        var o = Live(run, 1, w =>
        {
            foreach (var n in w.Careers?.Notices ?? [])
            {
                if (n.Npc != run.Rafael.Id.Value || !seen.Add(n.Id)) continue;
                if (n.Kind == "sick-call") { calls++; text ??= n.Text; sickMs = n.Ms; }
                if (n.Kind == "paid") { paid++; if (n.Ms == sickMs) sickPaid += n.Amount; }
            }
        });
        Assert.Equal(0, o.Absences); // avisou: não é falta sem aviso
        Assert.Equal(0, o.Fired);
        return new Day(calls, text, sickPaid, paid);
    }

    [Fact]
    public void The_sick_one_calls_in_and_misses_the_shift_unpaid_without_a_note_and_paid_with_the_doctors_note()
    {
        var without = FluMorning(note: false);
        Assert.Equal(1, without.SickCalls);
        Assert.Equal(0, without.Paid); // sem atestado o dado paga 0 (sickPay.without)
        Assert.DoesNotContain("atestado", without.SickText!);

        var with = FluMorning(note: true);
        Assert.Equal(1, with.SickCalls);
        Assert.Contains("atestado", with.SickText!);
        Assert.True(with.SickPaid > 0, "com atestado o dia é pago (sickPay.withNote 1.0)");
    }

    // ---------------- o remédio e o médico ----------------

    private sealed record Care(long MarketStock, long HomeStock, long Units, long Coins, long Doses, long Doctor, long DoctorCoins, long EndShift, long Note, int Bought);

    /// <summary>Rafael com gripe (o sintoma começou há <paramref name="sinceH"/> h), dois dias do laço do servidor: o remédio da loja (estoque e moedas) e o médico.</summary>
    private static Care Flu(int sinceH, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, 275, Illness(edit));
        var world = run.World;
        var market = world.Workplaces.Single(w => w.Prices.ContainsKey(new ResourceType(60)));
        var medicine = new ResourceType(60);
        long marketBefore = market.Stock.GetValueOrDefault(medicine);
        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(world, run.Rafael, "flu", Now(world) - sinceH * HourMs));
        long end = LivingWorld.Simulation.Objects.Illness.CaseOf(world, run.Rafael)!.EndMs;
        var seen = new HashSet<long>();
        int bought = 0;
        long shorter = 0, note = 0;
        Live(run, 2, w =>
        {
            foreach (var n in w.Careers?.Notices ?? [])
                if (seen.Add(n.Id) && n.Kind == "ill-bought") bought++;
            if (LivingWorld.Simulation.Objects.Illness.CaseOf(w, run.Rafael) is { DoctorMs: > 0 } c && note == 0) (shorter, note) = (end - c.EndMs, c.NoteUntilMs - c.DoctorMs);
        });
        var home = world.FindHousehold(run.Rafael.Household!.Value)!;
        return new Care(marketBefore - market.Stock.GetValueOrDefault(medicine), home.Stock.GetValueOrDefault(medicine), Tally(world, "medicine-units"), Tally(world, "medicine-coins"),
            Tally(world, "doses"), Tally(world, "doctor"), Tally(world, "doctor-coins"), shorter, note, bought);
    }

    [Fact]
    public void With_no_medicine_at_home_someone_buys_it_at_the_neighbourhood_shop_and_the_sick_one_takes_it_and_without_medicine_in_the_data_nothing_changes_hands()
    {
        var care = Flu(sinceH: 5);
        Assert.Equal(1, care.Bought);
        Assert.Equal(10, care.Units); // buyUnits do dado
        Assert.Equal(care.Units, care.MarketStock); // o estoque da loja mudou de mão
        Assert.Equal(20, care.Coins); // 10 doses a 2 moedas (o preço da loja)
        Assert.True(care.Doses >= 1, "o doente não tomou o remédio");
        Assert.Equal(care.Units - care.Doses, care.HomeStock); // cada dose gasta uma unidade da casa

        var none = Flu(sinceH: 5, b => b.Remove("remedy"));
        Assert.Equal((0L, 0L, 0L, 0L, 0), (none.MarketStock, none.Units, none.Coins, none.Doses, none.Bought));
    }

    [Fact]
    public void Whoever_does_not_improve_goes_to_the_doctor_pays_the_consult_and_leaves_with_treatment_and_a_note_and_without_a_doctor_in_the_data_nobody_goes()
    {
        var care = Flu(sinceH: 49, b => b.Remove("remedy")); // dois dias de gripe forte: passou do afterH (48 h) com a doença acima de 40
        Assert.Equal(1, care.Doctor);
        Assert.Equal(50, care.DoctorCoins); // fee do dado, ao caixa da cidade
        Assert.True(care.EndShift > 0, "o tratamento não encurtou a gripe (doctorShorten 0.2)");
        Assert.True(care.Note > 0, "saiu sem atestado");

        var none = Flu(sinceH: 49, b => { b.Remove("remedy"); b.Remove("doctor"); });
        Assert.Equal((0L, 0L, 0L), (none.Doctor, none.DoctorCoins, none.EndShift));
    }

    // ---------------- o mundo sem doença introduzida ----------------

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void Fourteen_ordinary_days_have_only_the_odd_cold_or_migraine_and_the_couple_lives_well(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var o = Live(run, 14);
        Assert.True(o.BothAlive && o.BothEmployed);
        Assert.Equal(0, o.Absences);
        Assert.Equal(0, o.Fired);
        var tally = run.World.Illness?.Tally ?? new SortedDictionary<string, long>();
        long Cases(Func<string, bool> via) => tally.Where(t => t.Key.IndexOf('|') is var bar and >= 0 && via(t.Key[(bar + 1)..])).Sum(t => t.Value);
        long spontaneous = Cases(v => v == "ambient"), caught = Cases(v => v != "ambient");
        int people = run.World.Npcs.Count(n => n.IsAlive && n.ExtraNeeds is not null);
        // #297: o limite da doença espontânea conta só o que veio do ambiente; o contágio (o vizinho que visitou quem estava resfriado, com sintoma leve abaixo de avoidVisitAbove) tem limite próprio:
        // cada caso do ambiente passa a no máximo dois em duas semanas e nunca à metade da vila. Uma epidemia (um resfriado que pega em todos) continua reprovando. Antes os dois somavam no mesmo limite.
        Assert.True(spontaneous <= people / 2, $"{spontaneous} casos do ambiente em 14 dias para {people} pessoas: doença espontânea demais");
        Assert.True(caught <= Math.Min(2 * spontaneous, people / 2), $"{caught} contágios de {spontaneous} casos do ambiente em 14 dias para {people} pessoas: contágio demais");
        Assert.DoesNotContain(tally.Keys, k => k.StartsWith("pneumonia", StringComparison.Ordinal) || k.StartsWith("flu", StringComparison.Ordinal));
    }

    [Fact]
    public void The_ambient_rates_of_the_data_give_an_adult_two_to_four_colds_a_year_and_a_handful_of_illnesses_in_all()
    {
        var run = Couple(body: false, 7, 275);
        var rules = LivingWorld.Simulation.Objects.Illness.RulesOf(run.World)!;
        double Year(string id, int age)
        {
            var p = rules.Find(id)!;
            return p.AmbientAt(age) * (p.Season is { } s ? s.Average() : 1);
        }

        Assert.InRange(Year("cold", 30), 2, 4);
        Assert.InRange(Year("cold", 70), 1, 3);
        Assert.InRange(rules.Profiles.Sum(p => Year(p.Id, 30)), 2, 6);
        Assert.InRange(Year("pneumonia", 30), 0, 0.01); // grave e rara
    }

    // ---------------- determinismo e snapshot ----------------

    private static WorldState Spread(ulong seed)
    {
        var run = Couple(body: false, 7, seed, Illness(b => Profile(b, "gastro")["contact"]!["home"] = 0.2));
        Assert.True(LivingWorld.Simulation.Objects.Illness.Introduce(run.World, run.Rafael, "gastro", Now(run.World)));
        Live(run, 2);
        return run.World;
    }

    [Fact]
    public void Same_seed_same_illness_and_the_ledger_survives_the_snapshot()
    {
        var a = Spread(275);
        var b = Spread(275);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
        Assert.NotNull(a.Illness);
        Assert.True(Tally(a, "gastro|introduced") == 1);

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(a.Illness!.Tally, back.Illness!.Tally);
    }

    [Fact]
    public void An_illness_whose_cause_is_not_an_episode_of_the_symptoms_fails_the_load()
    {
        var root = SandboxFixtures.Parse();
        Illness(b => Profile(b, "cold")["cause"] = "nope")(root);
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(result.IsSuccess);
        Assert.Contains("Illness.profiles[0].cause", result.Error);
    }
}
