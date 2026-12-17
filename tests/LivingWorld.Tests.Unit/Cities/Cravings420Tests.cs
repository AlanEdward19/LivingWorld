using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#420 (AD-361): a comida do sandbox tem tipos (a carne, o frango, o peixe, a fruta, o sorvete...) e a gestante tem o desejo do dia e as aversões, pela semana e pelo dado
/// (<c>Pregnancy.cravings</c>). Sem o desejado em casa, o parceiro vai ao mercado por ele e, se vai ao fogão, o faz; ela recusa o que enjoa e come outra coisa.</summary>
public class Cravings420Tests(ITestOutputHelper output)
{
    private const long DayMs = 24L * WorldMillis.PerHour;

    private static JsonObject Catalog() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!.AsObject();

    /// <summary>Sem o desejo (o bloco <c>cravings</c> fora do dado).</summary>
    internal static void WithoutCravings(JsonObject root)
    {
        var block = Catalog()["Pregnancy"]!.DeepClone().AsObject();
        block.Remove("cravings");
        root["Pregnancy"] = block;
    }

    /// <summary>Sem o desejo, sem as aversões e sem os tipos de comida: o mundo de antes da #420 (o controle da medida).</summary>
    internal static void Before420(JsonObject root)
    {
        WithoutCravings(root);
        var spoil = Catalog()["Spoilage"]!.DeepClone().AsObject();
        foreach (var item in spoil["items"]!.AsArray()) item!.AsObject().Remove("kinds");
        root["Spoilage"] = spoil;
    }

    /// <summary>Sem as aversões (o desejo fica).</summary>
    private static void WithoutAversions(JsonObject root)
    {
        var block = Catalog()["Pregnancy"]!.DeepClone().AsObject();
        block["cravings"]!.AsObject().Remove("aversions");
        root["Pregnancy"] = block;
    }

    private static void For(Run run, int hours, Action<WorldState> each)
    {
        long stop = run.World.CurrentDate.TotalMilliseconds + hours * WorldMillis.PerHour;
        while (run.World.CurrentDate.TotalMilliseconds < stop)
        {
            run.Host.Cycle(run.Service);
            each(run.World);
        }
    }

    /// <summary>Os dias (de <paramref name="days"/>) em que Rafael comprou (uma ida com o tipo desejado) ou fez (o aviso do fogão) a comida desejada por Marina, os dias com desejo e os atendidos.</summary>
    internal static (int PartnerDays, int CravingDays, int MetDays) Craving(ulong seed, double week, Action<JsonObject>? edit, int days = 14)
    {
        var run = Couple(body: false, 18, seed, edit);
        Pregnancy323Tests.Pregnant(run, week);
        var partner = new HashSet<long>();
        var craving = new HashSet<long>();
        var met = new HashSet<long>();
        var told = new List<CareerNotice>();
        long hid = run.Marina.Household!.Value.Value;
        For(run, days * 24, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds, day = now / DayMs;
            if (Cravings.Today(w, run.Marina, now) is not null) craving.Add(day);
            if (run.Marina.Reproduction?.Pregnancy is { CravedDay: > 0 } p) met.Add(p.CravedDay - 1);
            if (w.Food?.Of(hid)?.Trip is { Kind: not null } trip && trip.Npc == run.Rafael.Id.Value) partner.Add(day);
            Symptoms320Tests.Collect(w, told);
        });
        foreach (var n in told.Where(n => n.Npc == run.Rafael.Id.Value && n.Kind is "pregnancy-cookedCraving" or "pregnancy-cravingGo")) partner.Add(n.Ms / DayMs);
        return (partner.Count, craving.Count, met.Count);
    }

    /// <summary>Aceite: com o desejo no dado (semana 9, o pico), Rafael compra ou faz a comida que Marina deseja em vários dos 14 dias e ela mata o desejo; sem o dado, nem um dia.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void With_cravings_the_partner_buys_or_cooks_the_wanted_food_on_several_days_and_not_without_the_data()
    {
        var with = Craving(275, 9, null);
        var without = Craving(275, 9, WithoutCravings);
        output.WriteLine($"com: {with}; sem: {without}");
        Assert.True(with.PartnerDays >= 3, $"Rafael comprou ou fez o desejado em {with.PartnerDays} dos 14 dias ({with.CravingDays} dias com desejo, {with.MetDays} atendidos)");
        Assert.True(with.MetDays >= with.CravingDays / 2, $"desejos atendidos {with.MetDays} de {with.CravingDays}");
        Assert.Equal((0, 0, 0), without);
    }

    /// <summary>Marina grávida na semana <paramref name="week"/>, a casa com a conta da comida aberta; devolve o tipo que a enjoa (ou nulo).</summary>
    private static (Run Run, HouseFood House, string? Shunned) Setup(double week, Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 18, 275, edit);
        Pregnancy323Tests.Pregnant(run, week);
        run.Host.Cycle(run.Service);
        var household = run.World.FindHousehold(run.Marina.Household!.Value)!;
        var house = FoodSpoilage.Open(run.World, household, run.World.CurrentDate.TotalMilliseconds)!;
        var shun = Cravings.Averse(run.World, run.Marina, run.World.CurrentDate.TotalMilliseconds);
        return (run, house, shun?[0]);
    }

    /// <summary>Aceite: na semana 9 o que enjoa Marina (sorteado pela semente) é recusado: com toda a comida fresca e a refeição pronta da casa desse tipo, o lanche dela sai do mantimento (o
    /// tipo fica inteiro), o prato da mesa não leva a refeição dele (vai o mantimento); Rafael come o mesmo sem problema. Sem as aversões no dado, ela come do tipo.</summary>
    [Fact]
    public void She_refuses_the_food_she_cannot_stand_and_eats_something_else()
    {
        static (long KindEaten, int PlateHers, int PlateHis, string? Why) Run(Action<JsonObject>? edit, string kind)
        {
            var (run, house, _) = Setup(9, edit);
            var world = run.World;
            long now = world.CurrentDate.TotalMilliseconds;
            var hh = world.FindHousehold(run.Marina.Household!.Value)!;
            hh.Deposit(new ResourceType(3), 2); // a panela feita (a refeição pronta)
            FoodSpoilage.Produced(world, run.Rafael, 3, 2, now);
            foreach (var lot in house.Lots) lot.Kind = kind; // toda a comida fresca e pronta da casa é do tipo que enjoa
            var catalog = world.ObjectCatalog!;
            var uses = catalog.Objects.Where(o => o.Uses is not null).SelectMany(o => o.Uses!).ToList();
            var snack = uses.First(u => u.Id == "snack");
            var dine = uses.First(u => u.UntilFull is not null && u.Consumes?.Any(c => c.Resource == 1) == true && u.Produces is null);
            long before = house.Lots.Where(l => l.Kind == kind).Sum(l => l.Units);
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            for (int i = 0; i < 2; i++) FoodSpoilage.Take(world, ctx, run.Marina, snack, now); // dois lanches: o prato misto leva o fresco no segundo
            long eaten = before - house.Lots.Where(l => l.Kind == kind).Sum(l => l.Units);
            int hers = FoodSpoilage.Served(world, run.Marina, dine, now).Consumes![0].Resource;
            int his = FoodSpoilage.Served(world, run.Rafael, dine, now).Consumes![0].Resource;
            return (eaten, hers, his, string.Join(";", house.Lots.Select(l => $"{l.Resource}:{l.Kind}:{l.Units}")));
        }

        var (_, _, shunned) = Setup(9, null);
        Assert.NotNull(shunned);
        var averse = Run(null, shunned!);
        var control = Run(WithoutAversions, shunned!);
        Assert.Equal(0, averse.KindEaten);
        Assert.Equal(1, averse.PlateHers); // o prato do cru da despensa: o mantimento, não a refeição que enjoa
        Assert.True(averse.PlateHis == 3, $"{averse}"); // a refeição pronta
        Assert.True(control.KindEaten >= 1, $"sem as aversões ela comeu {control.KindEaten} do tipo");
        Assert.True(control.PlateHers == 3, $"{control} / {averse}");
    }

    /// <summary>Os tipos de comida entram pela compra: a cesta da casa dividida pela proporção do dado (o sorvete, fora da cesta, não vem); sem os tipos, os lotes não têm tipo.</summary>
    [Fact]
    public void The_pantry_holds_the_basket_kinds_by_the_data_share()
    {
        var (run, house, _) = Setup(9, null);
        var kinds = house.Lots.Where(l => l.Resource == 1).GroupBy(l => l.Kind).ToDictionary(g => g.Key ?? "", g => g.Sum(l => l.Units));
        Assert.DoesNotContain("", kinds.Keys);
        Assert.DoesNotContain("sorvete", kinds.Keys);
        Assert.True(kinds.Count >= 4, string.Join(", ", kinds.Select(kv => $"{kv.Key} {kv.Value}")));
        var (_, before, _) = Setup(9, Before420);
        Assert.All(before.Lots, l => Assert.Null(l.Kind));
        Assert.Equal(before.Lots.Where(l => l.Resource == 1).Sum(l => l.Units), house.Lots.Where(l => l.Resource == 1).Sum(l => l.Units));
        _ = run;
    }

    /// <summary>A mesma regra para o jogador: com Rafael conduzido, o desejo de Marina sem nada dele em casa vira a ida "Comprar sorvete para Marina (desejo)" do "Sair";
    /// a ordem sai pela mesma ida do NPC (só pelo desejo, com o tipo). Controle: sem o dado, a ida não aparece.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_player_partner_sees_her_craving_as_an_errand_and_goes_by_the_same_trip(bool data)
    {
        var run = Couple(body: false, 18, 275, data ? null : WithoutCravings);
        var (world, rafael) = (run.World, run.Rafael);
        Assert.True(run.Service.Incarnate(world, rafael.Id, "alan", PossessionMode.Full).IsSuccess);
        Pregnancy323Tests.Pregnant(run, 9);
        var home = world.FindHousehold(rafael.Household!.Value)!;
        bool AtHome() => world.Food?.Of(home.Id.Value) is not null && CriticalNeeds.AtHomeNow(world, rafael) && PlayerGround.InsideBuilding(world, rafael) == home.Dwelling!.Value.Value;
        OfferUse? Use() => PlayerInteractions.Offers(world, rafael).SingleOrDefault(o => o.Kind == PlayerInteractions.ErrandsKind)?.Uses?.SingleOrDefault(u => u.Id == PlayerInteractions.CravingVerb);
        if (!data)
        {
            // #503: o controle olha a ida em todo momento em casa das mesmas 600 voltas (antes só no último, que com a trajetória da #503 cai no Rafael saindo para o turno)
            int atHome = 0;
            for (int i = 0; i < 600; i++)
            {
                run.Host.Cycle(run.Service);
                if (!AtHome()) continue;
                atHome++;
                Assert.Null(Use()); // sem o dado não há desejo nem a ida
            }

            Assert.True(atHome > 0);
            return;
        }

        for (int i = 0; i < 600 && !(AtHome() && Use() is not null); i++) run.Host.Cycle(run.Service);

        var use = Use();
        Assert.NotNull(use);
        var want = Cravings.Wanted(world, run.Marina, world.CurrentDate.TotalMilliseconds)!;
        Assert.Equal($"Comprar {want.Name} para Marina (desejo)", use!.Name);
        var went = PlayerInteractions.Interact(world, new TickContext(world, world.Rng, world.Scheduler), rafael, PlayerInteractions.ErrandsKind, home.Id.Value, PlayerInteractions.CravingVerb);
        Assert.True(went.IsSuccess, went.Error);
        var trip = world.Food!.Of(home.Id.Value)!.Trip;
        Assert.NotNull(trip);
        Assert.Equal((rafael.Id.Value, want.Id, true), (trip!.Npc, trip.Kind, trip.KindOnly));
    }

    /// <summary>O desejo é da semente: o mesmo mundo, a mesma semana, os mesmos dias de desejo e o mesmo tipo; outra semente, outros.</summary>
    [Fact]
    public void Cravings_are_drawn_from_the_world_seed()
    {
        static string Days(ulong seed)
        {
            var run = Couple(body: false, 18, seed);
            Pregnancy323Tests.Pregnant(run, 9);
            long now = run.World.CurrentDate.TotalMilliseconds;
            return string.Join(",", Enumerable.Range(0, 30).Select(d => Cravings.Today(run.World, run.Marina, now + d * DayMs)?.Id ?? "-"));
        }

        Assert.Equal(Days(275), Days(275));
        Assert.NotEqual(Days(275), Days(11));
        Assert.Contains(Days(275).Split(','), d => d != "-");
    }

    internal sealed record Sixty(double MeanHunger, double MinHunger, double HungryHours, long FoodCoins, long Trips, long CravingTrips, int CravingDays, long Met, long Wasted, long Eaten, long Sick = 0);

    /// <summary>O sandbox por <paramref name="days"/> dias: a fome dos adultos com o corpo do catálogo (média e mínima a cada hora, horas abaixo de 18), o gasto com comida e as idas ao mercado
    /// das casas, os dias de desejo de Marina (<paramref name="week"/>: grávida no começo; nulo: como o mundo vier) e os atendidos.</summary>
    internal static Sixty Measure(ulong seed, int days, double? week, Action<JsonObject>? edit)
    {
        var run = Couple(body: false, 7, seed, edit);
        if (week is { } w) Pregnancy323Tests.Pregnant(run, w);
        var world = run.World;
        double sum = 0, min = 100, hungry = 0;
        long count = 0, lastHour = -1;
        var cravingDays = new HashSet<long>();
        Live(run, days, x =>
        {
            long now = x.CurrentDate.TotalMilliseconds, hour = now / WorldMillis.PerHour;
            if (hour == lastHour) return;
            lastHour = hour;
            foreach (var npc in x.Npcs)
            {
                if (!npc.IsAlive || npc.ExtraNeeds is null) continue;
                if (Cravings.Today(x, npc, now) is not null) cravingDays.Add(npc.Id.Value * 100_000 + now / DayMs);
                if (HomeLife.Value(x, npc, "hunger", now) is not { } h) continue;
                sum += h;
                count++;
                min = Math.Min(min, h);
                if (h < 18) hungry++;
            }
        });
        var houses = world.Food?.Houses ?? [];
        return new Sixty(count == 0 ? 0 : sum / count, min, hungry, houses.Sum(h => h.BoughtCoins), houses.Sum(h => h.BigRuns + h.TopUps + h.Deliveries + h.CravingRuns),
            houses.Sum(h => h.CravingRuns), cravingDays.Count, houses.Sum(h => h.CravingsMet), houses.Sum(h => h.Wasted), houses.Sum(h => h.Eaten), houses.Sum(h => h.Sick));
    }

    private static string Show(Sixty s) => string.Create(CultureInfo.InvariantCulture,
        $"fome média {s.MeanHunger:F1} mín {s.MinHunger:F0} horas<18 {s.HungryHours} | comida {s.FoodCoins} moedas, comido {s.Eaten}, jogado fora {s.Wasted}, intoxicações {s.Sick} | idas {s.Trips} (desejo {s.CravingTrips}) | dias de desejo {s.CravingDays}, atendidos {s.Met}");

    /// <summary>A medida da issue (sem asserção): 60 dias × 8 sementes. Só roda com <c>LW_420_MEASURE=1</c> (saída em <c>LW_420_OUT</c>; <c>LW_420_CONTROL=1</c>: o mundo de antes, sem tipos
    /// nem desejo; <c>LW_420_WEEK</c>: Marina grávida nessa semana no começo).</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_sixty_days_eight_seeds()
    {
        if (Environment.GetEnvironmentVariable("LW_420_MEASURE") != "1") return;
        double? week = Environment.GetEnvironmentVariable("LW_420_WEEK") is { Length: > 0 } wk ? double.Parse(wk, CultureInfo.InvariantCulture) : null;
        Action<JsonObject>? edit = Environment.GetEnvironmentVariable("LW_420_CONTROL") == "1" ? Before420 : null;
        var lines = new List<string>();
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_420_SEEDS") ?? "7,11,99,275,5,42,123,280").Split(',').Select(ulong.Parse))
        {
            lines.Add($"semente {seed}: {Show(Measure(seed, int.Parse(Environment.GetEnvironmentVariable("LW_420_DAYS") ?? "60", CultureInfo.InvariantCulture), week, edit))}");
            if (Environment.GetEnvironmentVariable("LW_420_OUT") is { Length: > 0 } partial) File.WriteAllText(partial, string.Join('\n', lines) + '\n');
        }

        output.WriteLine(string.Join('\n', lines));
    }
}
