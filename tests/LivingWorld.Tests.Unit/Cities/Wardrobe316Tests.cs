using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#316: a roupa como estado. Cada pessoa tem um guarda-roupa (peças por tipo, sujeira preguiçosa, conservação); troca de roupa no guarda-roupa por motivo (acordou, vai ao turno, vai deitar,
/// saiu do banho, esfriou), a roupa suja vai ao cesto, a casa lava (a máquina, senão o tanque) e a peça seca no varal; a peça que gasta na lavagem leva a comprar outra na loja do bairro.</summary>
public class Wardrobe316Tests
{
    internal sealed record Wear(Dictionary<long, int> Dresses, Dictionary<long, HashSet<string>> Kinds, int Washes, int Washed, int Bought, int Adults, int Days, Run Run);

    /// <summary>Anda <paramref name="days"/> dias do casal do sandbox e conta, por adulto, as trocas no guarda-roupa (cada uso <c>dress</c> é uma tarefa do corpo com seu início) e os tipos vestidos; na casa,
    /// as lavagens (as tarefas de lavar), as peças lavadas (as que foram ao varal) e as peças compradas por necessidade (não o uniforme, que o empregador dá).</summary>
    internal static Wear Measure(ulong seed, int days = 14, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var dresses = new HashSet<(long, long)>();
        var kinds = new Dictionary<long, HashSet<string>>();
        var washes = new HashSet<(long, long)>();
        var dried = new HashSet<(long, int, long)>();
        var bought = new HashSet<(long, int)>();
        Live(run, days, w =>
        {
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wardrobe) continue;
                if (n.BodyTask is { Use: { } use, Doing: true } task)
                {
                    if (use == "dress") dresses.Add((n.Id.Value, task.StartedAtMs));
                    if (use is "laundry" or "handwash") washes.Add((n.Id.Value, task.StartedAtMs));
                }

                if (wardrobe.WornGarment is { } worn) (kinds.TryGetValue(n.Id.Value, out var set) ? set : kinds[n.Id.Value] = []).Add(worn.Kind);
                if (wardrobe.OverGarment is { } over) kinds[n.Id.Value].Add(over.Kind); // #361: o agasalho vestido por cima também é roupa vestida
                foreach (var g in wardrobe.Items)
                {
                    if (g.Place == GarmentPlace.Drying) dried.Add((n.Id.Value, g.Id, g.ReadyMs));
                    if (g.BoughtMs > 0 && g.Kind != "uniform") bought.Add((n.Id.Value, g.Id));
                }
            }
        });

        var adults = run.World.Npcs.Where(n => n.IsAlive && n.Wardrobe is not null && n.AgeYears(run.World.CurrentDate) >= 16).ToList();
        var perAdult = adults.ToDictionary(n => n.Id.Value, n => dresses.Count(d => d.Item1 == n.Id.Value));
        return new Wear(perAdult, kinds, washes.Count, dried.Count, bought.Count, adults.Count, days, run);
    }

    /// <summary>A base (sem a roupa como estado): o sandbox sem o catálogo <c>clothes</c> e sem o guarda-roupa e a máquina na mobília de partida.</summary>
    internal static void NoClothes(JsonObject root) => SandboxFixtures.WithoutClothes(root);

    private static JsonObject Catalog(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", name)))!.AsObject();

    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void In_fourteen_days_every_adult_changes_clothes_for_a_reason_the_houses_wash_and_someone_buys_by_need(ulong seed)
    {
        var w = Measure(seed);

        Assert.Equal(8, w.Adults); // #431: com o Paulo (o ofício de reparos), oito adultos
        foreach (var (id, n) in w.Dresses)
        {
            double perDay = n / (double)w.Days;
            Assert.True(perDay is >= 2.5 and <= 7, $"{w.Run.World.FindNpc(new NpcId(id))!.Name}: {perDay:0.0} trocas por dia"); // várias vezes por dia, e sem trocar um substituto por outro sem fim
            Assert.Contains("home", w.Kinds[id]); // acordou em casa
            Assert.Contains("sleep", w.Kinds[id]); // a hora de deitar
        }

        var world = w.Run.World;
        bool Employed(long id) => world.Careers?.JobOf(id) is not null || world.FindNpc(new NpcId(id))?.Employer is not null;
        Assert.Equal(7, w.Kinds.Count(p => Employed(p.Key) && (p.Value.Contains("work") || p.Value.Contains("uniform")))); // os sete empregados se vestem para o turno (o vigia de uniforme; #431: o Paulo)
        // #298: a aposentada não se veste para turno nenhum (nunca o uniforme). Com a ida ao mercado ela sai mais e pode, num dia de varal cheio (a roupa de casa e a de sair secando), pôr a de
        // trabalho como a substituta do dado (fallback home → out → work): por isso a conta acima é só dos empregados
        Assert.DoesNotContain(w.Kinds, p => !Employed(p.Key) && p.Value.Contains("uniform"));
        Assert.Contains(w.Kinds.Values, k => k.Contains("uniform"));
        Assert.Contains(w.Kinds.Values, k => k.Contains("cold")); // as manhãs frias do clima do motor
        Assert.True(w.Washes >= 20, $"só {w.Washes} lavagens em 14 dias");
        Assert.True(w.Washed >= 100, $"só {w.Washed} peças ao varal");
        Assert.True(w.Bought >= 1, "ninguém comprou roupa");
    }

    [Fact]
    public void Control_the_base_without_the_clothes_catalog_has_no_wardrobe_no_change_no_wash_no_purchase()
    {
        var w = Measure(275, 3, NoClothes);

        Assert.All(w.Run.World.Npcs, n => Assert.Null(n.Wardrobe));
        Assert.Equal(0, w.Adults);
        Assert.Equal(0, w.Washes);
        Assert.Equal(0, w.Bought);
    }

    [Fact]
    public void Control_without_the_laundry_pastime_nobody_washes_and_the_hamper_only_fills()
    {
        var w = Measure(275, 7, root =>
        {
            var plan = Catalog("home-life.json")["DayPlan"]!.DeepClone();
            var items = plan["pastimes"]!["items"]!.AsArray();
            foreach (var wash in items.Where(i => i!["kind"]?.ToString() == "laundry").ToList()) items.Remove(wash); // #359: também a lavagem pelo agasalho sujo (o mesmo passatempo de lavar, com outra cláusula)
            root["DayPlan"] = plan;
            var clothes = Catalog("clothes.json")["Clothes"]!.DeepClone().AsObject();
            clothes["laundry"]!.AsObject().Remove("outerOnDress"); // #359: e a lavagem do agasalho antes de deitar
            root["Clothes"] = clothes;
        });

        Assert.Equal(0, w.Washes);
        int hamper = w.Run.World.Npcs.Where(n => n.IsAlive && n.Wardrobe is not null).Sum(n => n.Wardrobe!.Items.Count(g => g.Place == GarmentPlace.Hamper));
        Assert.True(hamper >= 60, $"{hamper} peças no cesto"); // a roupa suja só se acumula: é o passatempo de lavar que a leva ao varal
    }

    /// <summary>A lavagem não atrasa a refeição a dois: ninguém põe roupa para lavar com o jantar (ou o almoço, o café) da casa para começar; quem lavava não deixa o cônjuge sentar sozinho à mesa.
    /// Conta as refeições de comer junto (de qualquer um do casal) que começaram enquanto um dos dois lavava roupa.</summary>
    [Theory]
    [InlineData(275UL)]
    [InlineData(11UL)]
    public void Nobody_starts_washing_clothes_with_the_household_meal_about_to_start(ulong seed)
    {
        var run = Couple(body: false, 7, seed);
        var plan = HomePlan.Of(run.World)!;
        var together = plan.Habits.Where(h => h.Together > 0).Select(h => h.Id).ToList();
        var couple = new[] { run.Marina, run.Rafael };
        var washing = new Dictionary<long, (long From, long To)>();
        var washes = new HashSet<(long, long)>();
        var meals = new HashSet<(long Npc, string Habit, long AtMs)>();
        Live(run, 8, w =>
        {
            foreach (var n in couple)
            {
                if (n.BodyTask is { Use: "laundry" or "handwash" } task && washes.Add((n.Id.Value, task.StartedAtMs)))
                    Assert.False(HomePlan.MealAtHand(w, n, task.StartedAtMs), $"{n.GivenName} foi lavar roupa com a refeição da casa para começar"); // a regra: o afazer fica para depois da refeição
                if (n.BodyTask is { Use: "laundry" or "handwash", Doing: true } doing) washing[n.Id.Value * 1_000_000_000_000L + doing.StartedAtMs] = (doing.StartedAtMs, doing.UntilMs);
                foreach (var h in together)
                    if (w.Careers?.HabitDoneOf(n.Id.Value, h) is { } done) meals.Add((n.Id.Value, h, done.AtMs));
            }
        });

        Assert.True(washes.Count >= 2, $"só {washes.Count} lavagens do casal em 8 dias");
        var clashes = meals.Where(m => washing.Values.Any(span => m.AtMs > span.From && m.AtMs < span.To)).ToList();
        Assert.True(clashes.Count == 0, $"refeição a dois começou durante a lavagem: {string.Join(" ", clashes.Select(c => $"{c.Habit}@{c.AtMs / 60_000 % 1440}"))}");
    }

    [Fact]
    public void Control_with_clothes_that_never_wear_out_nobody_buys()
    {
        var w = Measure(275, 14, root =>
        {
            var clothes = Catalog("clothes.json")["Clothes"]!.DeepClone();
            clothes["laundry"]!["wearPerWash"] = 0;
            clothes["startCondition"] = new JsonArray(100, 100);
            root["Clothes"] = clothes;
        });

        Assert.True(w.Washes >= 20);
        Assert.Equal(0, w.Bought); // a compra vem da peça que gasta na lavagem
    }

    /// <summary>Rafael de roupa suja (vestida mais que as horas do tipo) e surrada: a entrevista perde chance, a conversa com ele pesa no laço, o humor tem "Roupa suja" e a higiene cai mais rápido; limpa e nova, nada disso.</summary>
    [Fact]
    public void Dirty_and_shabby_clothes_weigh_on_the_interview_the_bond_the_mood_and_hygiene_and_clean_ones_do_not()
    {
        var run = Couple(body: false, 10, 275);
        var (world, rafael) = (run.World, run.Rafael);
        long now = world.CurrentDate.TotalMilliseconds;
        var rules = Wardrobe.Rules(world)!;

        void Wearing(double hours, double condition)
        {
            var state = rafael.Wardrobe!;
            var worn = state.WornGarment!;
            var items = state.Items.Select(g => g.Id == worn.Id ? g with { WornMs = (long)(hours * WorldMillis.PerHour), Condition = condition, Parts = null } : g).ToList(); // só a sujeira e o desgaste: o estilo (#1534) se mede no FashionTests
            rafael.SetWardrobe(state with { Items = items, WornSinceMs = now });
            Wardrobe.Sweat(world, rafael, now);
        }

        double baseRate = HomeLife.BaseRate(rafael, HomeLife.Catalog(world)!.Find("hygiene")!);
        Wearing(0, 100);
        Assert.Equal(1, Wardrobe.InterviewFactor(world, rafael, now));
        Assert.Equal(0, Wardrobe.BondPenalty(world, rafael, now));
        Assert.DoesNotContain(MoodMechanic.Moments(world, rafael, now), m => m.Id is "dirty-clothes" or "shabby-clothes");
        Assert.Contains(MoodMechanic.Moments(world, rafael, now), m => m.Id == "new-clothes");
        Assert.Equal(baseRate, rafael.ExtraNeeds!["hygiene"].DecayRatePerHour, 6);

        Wearing(3 * rules.Find(rafael.Wardrobe!.WornGarment!.Kind)!.CleanHours, 20);
        Assert.True(Wardrobe.InterviewFactor(world, rafael, now) < 0.65, "a roupa suja e surrada não pesou na entrevista");
        Assert.True(Wardrobe.BondPenalty(world, rafael, now) < -1.5);
        Assert.Contains(MoodMechanic.Moments(world, rafael, now), m => m.Id == "dirty-clothes");
        Assert.Contains(MoodMechanic.Moments(world, rafael, now), m => m.Id == "shabby-clothes");
        Assert.Equal(baseRate * rules.Effects.DirtyHygieneFactor, rafael.ExtraNeeds!["hygiene"].DecayRatePerHour, 6);
    }

    /// <summary>O interior entrega a roupa vestida de cada ocupante (aditivo: <c>outfit</c> só com o catálogo de roupa) e a troca vira delta para o cliente.</summary>
    [Fact]
    public void The_interior_shows_the_worn_outfit_and_the_change_is_a_delta()
    {
        var run = Couple(body: false, 7, 275);
        var home = HomeLife.HomeOf(run.World, run.Rafael)!;
        var seen = new HashSet<string>();
        int deltas = 0;
        IReadOnlyList<InteriorOccupant>? before = null;
        Live(run, 1, w =>
        {
            var now = InteriorProjector.BuildOccupants(w, home.Id)!;
            if (now.FirstOrDefault(o => o.Npc == run.Rafael.Id) is { Outfit: { } outfit } mine)
            {
                seen.Add(outfit.Kind);
                if (before?.FirstOrDefault(o => o.Npc == run.Rafael.Id) is { Outfit: { } was } && was.Kind != outfit.Kind && InteriorOccupancyDiffer.Diff(before, now).Moved.Any(o => o.Npc == run.Rafael.Id)) deltas++;
                Assert.Contains("\"outfit\":{\"kind\":", JsonSerializer.Serialize(mine, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
            }

            before = now;
        });

        Assert.True(seen.Count >= 2, $"tipos vistos: {string.Join(",", seen)}");
        Assert.True(deltas >= 1);

        var bare = Couple(body: false, 7, 275, NoClothes);
        var occupants = InteriorProjector.BuildOccupants(bare.World, HomeLife.HomeOf(bare.World, bare.Rafael)!.Id)!;
        Assert.All(occupants, o => Assert.Null(o.Outfit));
        Assert.DoesNotContain("outfit", JsonSerializer.Serialize(occupants, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
    }

    [Fact]
    public void The_wardrobe_is_deterministic_and_survives_the_snapshot()
    {
        static string Wardrobes(IEnumerable<LivingWorld.Domain.Population.Npc> npcs) => JsonSerializer.Serialize(npcs.Select(n => n.Wardrobe));
        var a = Measure(11, 3);
        var b = Measure(11, 3);
        Assert.Equal(Wardrobes(a.Run.World.Npcs), Wardrobes(b.Run.World.Npcs));

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a.Run.World));
        Assert.Equal(Wardrobes(a.Run.World.Npcs), Wardrobes(back.Npcs));
        Assert.Contains(back.Npcs, n => n.Wardrobe is { Items.Count: > 0 });
    }

    [Theory]
    [InlineData("""{"kinds": [], "dressUse": "dress"}""", "Clothes.kinds")]
    [InlineData("""{"kinds": [{"id": "home", "name": "Casa", "cleanHours": 10, "keep": 2}], "dressUse": "dress", "moments": {"home": "home", "sleep": "pijama", "work": "home", "shiftLeadMin": 60}}""", "Clothes.moments.sleep")]
    [InlineData("""{"kinds": [{"id": "home", "name": "Casa", "cleanHours": 10, "keep": 2}], "dressUse": "dress", "moments": {"home": "home", "sleep": "home", "work": "home", "shiftLeadMin": 60}, "laundry": {"loads": {}}}""", "Clothes.laundry.loads")]
    [InlineData("""{"kinds": [{"id": "home", "name": "Casa", "cleanHours": 10, "keep": 2}], "dressUse": "dress", "moments": {"home": "home", "sleep": "home", "work": "home", "shiftLeadMin": 60}, "laundry": {"loads": {"laundry": 5}}, "effects": {"hygieneNeed": "nope"}}""", "Clothes.effects.hygieneNeed")]
    [InlineData("""{"kinds": [{"id": "home", "name": "Casa", "cleanHours": 10, "keep": 2}], "dressUse": "dress", "moments": {"home": "home", "sleep": "home", "work": "home", "shiftLeadMin": 60}, "laundry": {"loads": {"laundry": 5}}, "effects": {}, "fallback": {"home": ["x"]}}""", "Clothes.fallback.home")]
    public void A_bad_clothes_block_is_refused_with_its_path(string json, string field)
    {
        var r = ClothesLoader.Parse(JsonNode.Parse(json), id => id is "hygiene");
        Assert.False(r.IsSuccess);
        Assert.Contains(field, r.Error);
    }
}
