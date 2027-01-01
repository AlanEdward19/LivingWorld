using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#369: o carinho na cama. Quem vai deitar em casa propõe deitar junto a quem dorme com ele (<c>Social.interactions[cuddle].initiative.bedtime</c>), uma vez por noite, e espera o
/// outro sair do banho ou trocar de roupa; o outro aceita pelo consentimento do dado. Cada teste tem o controle: o dado sem o bloco <c>bedtime</c> (o comportamento de antes).</summary>
public class BedCuddle369Tests
{
    private static string Catalog(string name) => File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", $"{name}.json"));

    /// <summary>O catálogo social sem a proposta na hora de deitar (o controle daqui e a medida dos testes que olham outra coisa e a agenda da noite mudaria por sorteio): edita o
    /// <c>Social</c> que o teste já pôs, ou o do catálogo.</summary>
    internal static JsonObject WithoutBedtime(JsonObject root)
    {
        bool own = root["Social"] is null;
        var social = root["Social"] ?? JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
        foreach (var i in social["interactions"]!.AsArray().Where(i => i!["id"]!.ToString() == "cuddle")) i!["initiative"]!.AsObject().Remove("bedtime");
        if (own) root["Social"] = social;
        return root;
    }

    /// <summary>#1367: deitar juntos é só entre adultos. O mesmo casal, no mesmo instante, com a maioridade do dado acima da idade deles: o motor recusa.</summary>
    [Theory]
    [InlineData(18, true)]
    [InlineData(90, false)]
    public void Lying_down_together_is_only_for_adults(int adultYears, bool allowed)
    {
        var run = Couple(body: false, edit: root =>
        {
            var social = JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
            social["rules"]!["adultYears"] = adultYears;
            root["Social"] = social;
        });
        var option = SocialInteractions.OptionsFor(run.World, run.Marina, run.Rafael)!.Single(o => o.Id == "cuddle");
        Assert.True(option.Available == allowed, option.Reason);
        Assert.Equal(18, JsonNode.Parse(Catalog("social"))!["Social"]!["rules"]!["adultYears"]!.GetValue<int>());
    }

    /// <summary>#1367: sem a trava no dado (o save antigo, o pacote), o motor ainda recusa que um menor se deite com alguém, por mais próximos que sejam.</summary>
    [Fact]
    public void The_engine_refuses_a_minor_even_when_the_data_forgets_to()
    {
        var social = JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
        var requires = social["interactions"]!.AsArray().Single(i => i!["id"]!.ToString() == "cuddle")!["requires"]!.AsObject();
        requires.Remove("adultsOnly");
        requires.Remove("states");
        foreach (int age in new[] { 30, 17 })
        {
            var run = Couple(body: false, edit: root =>
            {
                root["Social"] = social.DeepClone();
                if (age == 30) return;
                var members = root["AuthoredHouseholds"]![0]!["Members"]!.AsArray();
                foreach (var member in members) member!.AsObject().Remove("Spouse");
                members.Single(m => m!["Name"]!.ToString().StartsWith("Rafael"))!["AgeYears"] = age;
            });
            Assert.Equal(age == 30, SocialInteractions.OptionsFor(run.World, run.Marina, run.Rafael)!.Single(o => o.Id == "cuddle").Available);
        }
    }

    private static long Night(long ms) => (ms - 12 * 3_600_000L) / 86_400_000L;

    /// <summary>As noites em que um dos dois deitou com o outro acordado em casa e, delas, as que tiveram o carinho na cama; o carinho da hora de deitar mais longo (min) e o pior sono às 6 h.</summary>
    private static (int Nights, int Cuddled, double LongestMin, double MorningMin) Nights(ulong seed, int days, Action<JsonObject>? edit = null, int startHour = 7, Action<Run>? setup = null)
    {
        var run = Couple(body: false, startHour, seed, edit);
        setup?.Invoke(run);
        var together = new HashSet<long>();
        var cuddled = new HashSet<long>();
        var awake = new Dictionary<long, bool>();
        var spans = new Dictionary<long, (long From, long To)>();
        var o = Live(run, days, w =>
        {
            long t = w.CurrentDate.TotalMilliseconds;
            foreach (var (a, b) in new[] { (run.Marina, run.Rafael), (run.Rafael, run.Marina) })
            {
                if (a.BodyTask is { Use: "cuddle-left" or "cuddle-right" } bt)
                {
                    cuddled.Add(Night(t));
                    if (bt.PlannedMs > 0) spans[bt.StartedAtMs] = (bt.StartedAtMs, t); // #393: o da hora de deitar (com duração própria; o de 45 min da #318 usa o tempo do uso)
                }

                bool asleep = a.CurrentAction == ActionType.Sleep;
                if (asleep && awake.GetValueOrDefault(a.Id.Value) && b.CurrentAction != ActionType.Sleep && CriticalNeeds.AtHomeNow(w, a) && CriticalNeeds.AtHomeNow(w, b)) together.Add(Night(t));
                awake[a.Id.Value] = !asleep;
            }
        });
        return (together.Count, cuddled.Intersect(together).Count(), spans.Values.Select(v => (v.To - v.From) / 60_000.0).DefaultIfEmpty(0).Max(), o.MorningSleep);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_couple_cuddles_in_bed_on_most_nights_they_go_to_bed_with_the_other_awake()
    {
        // #505 (AD-365): as duas pontas na agenda de antes da comida por tipo: com ela a 275 dá 7 de 14 noites (no limite) e, tirando um campo por vez, a falha muda de semente (a 123 sem `sate`): é a hora de deitar que muda, não o carinho
        // #468: as mesmas três sementes e os mesmos limites, na soma delas: uma quinzena só varia (dez sementes: 95 de 134 noites no bairro de hoje, 101 de 134 no antigo; sem a proposta, 33 e 36)
        int nights = 0, cuddled = 0, controlNights = 0, controlCuddled = 0, todayCuddled = 0;
        foreach (ulong seed in new[] { 275UL, 11UL, 123UL })
        {
            var rule = Nights(seed, 14, r => SandboxFixtures.WithoutFoodKinds505(r));
            var control = Nights(seed, 14, r => WithoutBedtime(SandboxFixtures.WithoutFoodKinds505(SandboxFixtures.WithoutMaking304(SandboxFixtures.WithoutMealsOut349(r))))); // #349: o controle no mundo de antes da comida de fora
            todayCuddled += Nights(seed, 14, r => WithoutBedtime(SandboxFixtures.WithoutFoodKinds505(r))).Cuddled; // e no de hoje, sempre menos que com a proposta
            Assert.True(rule.Nights >= 10, $"semente {seed}: o casal deita com o outro acordado em casa quase toda noite ({rule.Nights})");
            (nights, cuddled) = (nights + rule.Nights, cuddled + rule.Cuddled);
            (controlNights, controlCuddled) = (controlNights + control.Nights, controlCuddled + control.Cuddled);
        }

        Assert.True(cuddled * 2 > nights, $"o carinho na maioria dessas noites: {cuddled} de {nights}"); // #393: menos que antes nas noites sem folga até o turno
        Assert.True(controlCuddled * 2 < controlNights, $"o controle (sem a proposta na hora de deitar): {controlCuddled} de {controlNights}");
        Assert.True(todayCuddled < cuddled, $"hoje, sem a proposta: {todayCuddled} noites, com ela {cuddled}");
    }

    [Fact]
    public void A_recent_quarrel_takes_the_bedtime_cuddle_away()
    {
        int calm = 0, quarrel = 0;
        // AD-322: a noite em que a medida foi achada (o gesto da luz das 20 h gastando o despertar); com a pessoa seguindo depois da luz, a agenda da noite muda e uma semente a mais tem o carinho com briga (4 contra 11)
        for (ulong seed = 1; seed <= 12; seed++)
        {
            calm += Nights(seed, 1, r => LightSwitch322Tests.WithoutGoOn(r), startHour: 20).Cuddled;
            quarrel += Nights(seed, 1, r => LightSwitch322Tests.WithoutGoOn(r), startHour: 20, setup: run =>
            {
                long now = run.World.CurrentDate.TotalMilliseconds;
                foreach (var (a, b) in new[] { (run.Marina, run.Rafael), (run.Rafael, run.Marina) })
                    if (run.World.Relationships.TryGetValue(new RelationshipKey(a.Id, b.Id), out var rel)) rel.NoteSocial("argue", now, accepted: true, actor: a == run.Marina);
            }).Cuddled;
        }

        Assert.True(calm >= 8, $"a noite calma tem o carinho na maioria das sementes ({calm} de 12)");
        Assert.True(quarrel * 3 <= calm, $"a briga da noite tira o carinho: {quarrel} contra {calm}");
    }

    [Theory]
    [InlineData(5UL)]
    [InlineData(11UL)]
    [InlineData(99UL)]
    public void The_bedtime_cuddle_is_short_and_weighs_the_morning_shift_so_the_morning_sleep_barely_moves(ulong seed)
    {
        // #393: o carinho da hora de deitar dura ~15 min (não os 45 da #318) e quem tem pouca folga até o turno propõe menos e mais curto; antes, o pior sono às 6 h caía até 9 pontos
        // #468: semente a semente no bairro em que foi medido; no de hoje, a média de dez sementes, no teste abaixo (o pior de catorze sonos numa semente só varia mais que o limite)
        var (_, cuddled, longest, morning) = Nights(seed, 14, r => SmallMaps.OldNeighborhood(r));
        var (_, _, _, controlMorning) = Nights(seed, 14, r => { SmallMaps.OldNeighborhood(r); WithoutBedtime(r); });

        Assert.True(cuddled > 0, "o casal ainda se abraça na hora de deitar");
        Assert.True(longest <= 20, $"o carinho da hora de deitar é curto: {longest:F0} min");
        Assert.True(morning >= controlMorning - 3, $"o pior sono às 6 h cai no máximo 3 pontos: {morning:F0} (sem o carinho {controlMorning:F0})");
    }

    /// <summary>#468: a mesma medida e os mesmos limites no bairro de hoje, na média de dez sementes, as três de cima entre elas.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_todays_neighborhood_the_bedtime_cuddle_is_short_and_barely_moves_the_morning_sleep_of_ten_seeds()
    {
        ulong[] seeds = [5, 11, 99, 1, 2, 3, 4, 6, 7, 8];
        var with = new (int Nights, int Cuddled, double LongestMin, double MorningMin)[seeds.Length];
        var without = new double[seeds.Length];
        Parallel.For(0, seeds.Length * 2, i =>
        {
            if (i % 2 == 0) with[i / 2] = Nights(seeds[i / 2], 14);
            else without[i / 2] = Nights(seeds[i / 2], 14, r => WithoutBedtime(r)).MorningMin;
        });
        string table = string.Join("; ", seeds.Select((s, i) => $"{s}: {with[i].MorningMin:F0} (sem o carinho {without[i]:F0}), {with[i].Cuddled} noites, até {with[i].LongestMin:F0} min"));

        Assert.All(with, w => Assert.True(w.Cuddled > 0 && w.LongestMin <= 20, table));
        Assert.True(with.Average(w => w.MorningMin) >= without.Average() - 3, table);
    }

    /// <summary>#475 (achado com a #443): quem propôs o carinho e espera o outro sair do banho (<c>bedtime.waitMin</c>) olha de novo no fim da espera, mesmo com o sono já além da linha. Antes o
    /// despertar atrasado ia para uma hora depois: a Marina (semente 5, dia 3) esperou de pé das 21:15 às 22:45 e o pior sono às 6 h caiu de 94 a 88. Sem a espera marcada, nada muda.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Who_waits_for_the_partner_before_the_cuddle_wakes_at_the_end_of_the_wait(bool waiting)
    {
        var run = Couple(body: false, 21, 5);
        var world = run.World;
        long now = world.CurrentDate.TotalMilliseconds, dayMs = 24L * 3_600_000L, night = (now - dayMs / 2) / dayMs;
        var wait = world.ObjectCatalog!.Social!.Interactions.Single(i => i.Id == "cuddle").Initiative!.Bedtime!.WaitMin;
        run.Marina.SetCurrentActionAtMs(ActionType.Idle, now);
        run.Marina.SetBuiltinNeedAtMs("sleep", 28, now); // o sono já além da linha: o despertar está atrasado
        if (waiting) world.CareersLedger().MarkHabitDone(run.Marina.Id.Value, "bedtime-wait:cuddle", night, now);

        long next = LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ComputeNextWakeMs(run.Marina, world.NeedsRules, world.ActionCatalog, now, world);

        Assert.Equal(waiting ? now + (long)(wait * 60_000) : long.MaxValue, SocialInteractions.BedtimeWaitEndMs(world, run.Marina, now));
        if (waiting) Assert.True(next <= now + (long)(wait * 60_000), $"o despertar {(next - now) / 60_000} min depois, a espera {wait} min");
    }

    [Theory]
    [InlineData("{\"base\": 80, \"durationMin\": 15, \"shortMin\": 30}", "shortMin")]
    [InlineData("{\"base\": 80, \"waitMin\": 300}", "waitMin")]
    [InlineData("{\"base\": 80, \"terms\": [{\"of\": \"actor.nothing\", \"weight\": 1}]}", "terms")]
    public void A_malformed_bedtime_block_is_refused_by_the_loader(string bedtime, string expected)
    {
        var root = SandboxFixtures.Parse();
        var social = JsonNode.Parse(Catalog("social"))!["Social"]!.DeepClone();
        foreach (var i in social["interactions"]!.AsArray().Where(i => i!["id"]!.ToString() == "cuddle")) i!["initiative"]!["bedtime"] = JsonNode.Parse(bedtime);
        root["Social"] = social;
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(expected, loaded.Error);
    }
}
