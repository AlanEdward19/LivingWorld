using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#301: a bexiga do sandbox caía numa taxa fixa (5,5/h) e cada adulto ia ao vaso ~2 vezes por dia; a sede só era saciada na refeição. Agora a bexiga enche pela água do corpo (<c>water</c> no dado da
/// necessidade: a taxa segue a hidratação e cai dormindo) e a pessoa bebe água na pia ao longo do dia (a linha de procura da sede, <c>NeedCritical.seek.thirst</c>).</summary>
public class BladderWater301Tests
{
    private static JsonObject Catalog() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!.AsObject();

    private sealed record Trips(double Mean, double MinPerson, double MaxPerson, int MidCommute, double MinBladderAwake);

    /// <summary>Anda 14 dias sem ninguém conduzindo e conta as idas ao vaso de cada um: cada subida da bexiga (em casa, o vaso; no trabalho, a pausa do banheiro), juntando as amostras seguidas da mesma subida.
    /// Uma subida logo depois de a pessoa estar a caminho do trabalho, sem ter chegado nele, é uma ida no meio do trajeto.</summary>
    private static Trips Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        const int days = 14;
        var run = Couple(body: false, 7, seed, edit);
        var last = new Dictionary<long, double>();
        var rising = new Dictionary<long, double>();
        var commuting = new Dictionary<long, bool>();
        var workCell = new Dictionary<long, long?>();
        var trips = new Dictionary<long, int>();
        int midCommute = 0;
        double minAwake = 100;
        Live(run, days, w =>
        {
            long ms = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.ExtraNeeds is null) continue;
                long id = n.Id.Value;
                double b = HomeLife.Value(w, n, "bladder", ms) ?? 100;
                if (n.CurrentAction != ActionType.Sleep) minAwake = Math.Min(minAwake, b);
                if (last.TryGetValue(id, out var before) && b > before + 0.5)
                {
                    rising[id] = rising.GetValueOrDefault(id) + (b - before);
                    if (commuting.GetValueOrDefault(id) && n.CurrentAction != ActionType.Work && !CareerWork.IsAway(w, n)) midCommute++;
                }
                else if (rising.Remove(id, out var up) && up >= 10) trips[id] = trips.GetValueOrDefault(id) + 1;
                last[id] = b;
                long? inside = LivingWorld.Simulation.Players.PlayerGround.InsideBuilding(w, n);
                if (n.CurrentAction == ActionType.Work) workCell[id] = inside;
                // #322: quem já está dentro do posto (o turno comum de 8 h que acaba 5 min antes da virada da rotina vira "a caminho do trabalho" sem sair do prédio, e a hora
                // cheia paga a pausa do turno) não está no meio do trajeto: a subida ali é a pausa do banheiro do trabalho, não uma volta para casa.
                commuting[id] = n.CurrentAction == ActionType.Travel && n.TravelPurpose == ActionType.Work && (inside is null || inside != workCell.GetValueOrDefault(id));
            }
        });
        var adults = run.World.Npcs.Where(n => n.IsAlive && n.ExtraNeeds is not null).Select(n => trips.GetValueOrDefault(n.Id.Value) / (double)days).ToList();
        return new Trips(adults.Average(), adults.Min(), adults.Max(), midCommute, minAwake);
    }

    [Trait("Speed", "Slow")]
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    public void Each_adult_goes_to_the_toilet_four_to_seven_times_a_day_and_never_turns_back_from_the_way_to_work(ulong seed)
    {
        var t = Measure(seed, r => SandboxFixtures.WithoutTradesman(r)); // #431: o elenco medido (com o Paulo, na 11 a Helena passa 2 h na rua no dia 13 e volta com a bexiga a 12: agenda do passeio, #441)

        Assert.InRange(t.Mean, 4, 7); // antes: ~2 em casa (1,4 a 2,1 por pessoa), com a bexiga numa taxa fixa
        Assert.InRange(t.MinPerson, 3.5, 8);
        Assert.InRange(t.MaxPerson, 3.5, 8);
        Assert.Equal(0, t.MidCommute);
        Assert.True(t.MinBladderAwake >= 12, $"alguém ficou com a bexiga a {t.MinBladderAwake:F1} acordado"); // ninguém leva a bexiga da noite para o turno (quem sai da cama para o trabalho passa antes no banheiro)
    }

    [Fact]
    public void Control_with_the_bladder_on_a_fixed_rate_and_no_water_during_the_day_it_is_about_two_trips()
    {
        var t = Measure(275, root =>
        {
            var catalog = Catalog();
            var bladder = catalog["Needs"]!.AsArray().First(n => n!["id"]!.ToString() == "bladder")!.AsObject();
            bladder.Remove("water");
            bladder["decayPerHour"] = 5.5;
            SandboxFixtures.WithNeeds(root, catalog["Needs"]!.AsArray());
        });

        Assert.True(t.Mean < 3.6, $"com a taxa fixa de antes, {t.Mean:F1} idas por dia"); // é a água no dado que leva a pessoa ao vaso no ritmo real
    }

    [Fact]
    public void The_bladder_fills_with_the_water_of_the_body_slower_when_dry_and_slower_asleep()
    {
        var run = Couple(body: false, 7, 275);
        var (world, marina) = (run.World, run.Marina);
        long ms = world.CurrentDate.TotalMilliseconds;
        var def = HomeLife.Catalog(world)!.Find("bladder")!;
        var water = def.Water!;
        Assert.Equal("thirst", water.From);

        marina.SetBuiltinNeedAtMs("thirst", 100, ms);
        HomeLife.Kidney(world, marina, ms);
        double hydrated = marina.ExtraNeeds!["bladder"].DecayRatePerHour;
        marina.SetBuiltinNeedAtMs("thirst", 20, ms);
        HomeLife.Kidney(world, marina, ms);
        double dry = marina.ExtraNeeds["bladder"].DecayRatePerHour;

        Assert.Equal(def.DecayPerHour, hydrated, 6); // hidratada: a taxa do dado
        Assert.Equal(hydrated * (water.DryShare + (1 - water.DryShare) * 0.2), dry, 6); // seca: os rins poupam

        HomeLife.Add(world, marina, "thirst", 80, ms); // bebeu: a água que entra apressa a bexiga na hora
        Assert.Equal(hydrated, marina.ExtraNeeds["bladder"].DecayRatePerHour, 6);

        marina.SetCurrentActionAtMs(ActionType.Sleep, ms);
        HomeLife.Kidney(world, marina, ms);
        Assert.Equal(hydrated * water.SleepFactor, marina.ExtraNeeds["bladder"].DecayRatePerHour, 6); // dormindo, o hormônio da noite segura a urina
    }

    [Theory]
    [InlineData("""{"from": "bladder", "dryShare": 0.3}""", "water.from")]
    [InlineData("""{"from": "thirst", "dryShare": 1.5}""", "water.dryShare")]
    [InlineData("""{"from": "thirst", "dryShare": 0.3, "sleepFactor": -1}""", "water.sleepFactor")]
    [InlineData("""[1]""", "water")]
    public void A_bad_water_block_is_refused_with_its_path(string water, string field)
    {
        var node = JsonNode.Parse("[{\"id\": \"bladder\", \"name\": \"Bexiga\", \"start\": 70, \"decayPerHour\": 10, \"urgentBelow\": 25, \"water\": " + water + "}]");
        var r = HomeLifeLoader.ParseNeeds(node);
        Assert.False(r.IsSuccess);
        Assert.Contains("Needs[0]." + field, r.Error);
    }
}
