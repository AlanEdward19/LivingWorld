using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#428 (AD-359): o tempo ligado gasta, em dado (<c>Wear.items[].run</c>). A lâmpada queima pelas horas acesa: o cômodo fica escuro (a luz automática e o interruptor não a acendem),
/// quem quer ler ou se esticar no sofá vai para outra coisa, e a casa troca a lâmpada com o próprio dinheiro (um morador compra no mercado e troca, sem técnico). A geladeira e o freezer gastam pelas
/// horas gelando (a quebra sobe com a idade, no lugar do sorteio diário fixo da #298); a TV e a máquina de lavar pelo uso. Controle sem luz acesa: nada queima. Estado na conta da casa (snapshot e hash).</summary>
public class LampBurnout428Tests(ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private static readonly string[] Lamps = ["lamp", "bedside"];
    private static readonly string[] Cold = ["fridge", "freezer"];

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static Household HouseholdOf(WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)!;

    private static Building HomeOf(WorldState world, Npc npc) => world.FindBuilding(HouseholdOf(world, npc).Dwelling!.Value)!;

    private static int PieceOf(WorldState world, Building home, string id) => HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => p.Spot is not null && p.Id == id);

    private static WearItem ItemOf(WorldState world, string id) => FurnitureWear.RulesOf(world)!.Item(id)!;

    private static HouseFood HouseOf(WorldState world, Npc npc) => FoodSpoilage.Open(world, HouseholdOf(world, npc), world.CurrentDate.TotalMilliseconds)!;

    private static double WearNow(WorldState world, Npc npc, string id)
    {
        var home = HomeOf(world, npc);
        return FurnitureWear.WearOf(world, home, PieceOf(world, home, id), ItemOf(world, id), world.Food?.Of(npc.Household!.Value.Value), world.ObjectCatalog!);
    }

    private static void Hourly(WorldState world, Npc npc, long nowMs) => FurnitureWear.Hourly(world, HouseholdOf(world, npc), HouseOf(world, npc), nowMs);

    private static BrokenStorage? BrokenOf(WorldState world, Npc npc, string id) => world.Food?.Of(npc.Household!.Value.Value)?.Broken?.FirstOrDefault(b => b.Object == id);

    /// <summary>A lâmpada <paramref name="id"/> da casa de <paramref name="npc"/>, acesa e no fim da vida, gasta de hora em hora até queimar (o caminho do motor, não um registro escrito à mão).</summary>
    private static long BurnOut(WorldState world, Npc npc, string id)
    {
        var home = HomeOf(world, npc);
        int piece = PieceOf(world, home, id);
        FurnitureWear424Tests.Age(world, npc, id, 2.0);
        world.SetLight(home.Id.Value, piece, true);
        long now = world.CurrentDate.TotalMilliseconds;
        for (int h = 0; h < 5000 && BrokenOf(world, npc, id) is null; h++) Hourly(world, npc, now + h * Hour);
        Assert.NotNull(BrokenOf(world, npc, id));
        return now;
    }

    private static Run Awake(int hour = 10, ulong seed = 428, Func<JsonObject, JsonObject>? edit = null)
    {
        var run = Couple(body: false, startHour: hour, seed: seed, edit is null ? null : root => edit(root));
        run.World.Careers!.RemoveJob(run.Marina.Id.Value);
        foreach (var n in new[] { run.Marina, run.Rafael }) n.SetCurrentActionAtMs(ActionType.Idle, run.World.CurrentDate.TotalMilliseconds);
        return run;
    }

    [Fact]
    public void A_lit_lamp_wears_by_the_hours_it_is_on_and_an_unlit_one_keeps_its_age()
    {
        var run = Awake();
        var world = run.World;
        var home = HomeOf(world, run.Rafael);
        double lamp = WearNow(world, run.Rafael, "lamp"), bedside = WearNow(world, run.Rafael, "bedside");
        world.SetLight(home.Id.Value, PieceOf(world, home, "lamp"), true);
        long now = world.CurrentDate.TotalMilliseconds;
        for (int h = 0; h < 3; h++) Hourly(world, run.Rafael, now + h * Hour);
        Assert.Equal(lamp + 3 / ItemOf(world, "lamp").LifeHours, WearNow(world, run.Rafael, "lamp"), 9); // três horas acesa, três horas de vida
        Assert.Equal(bedside, WearNow(world, run.Rafael, "bedside"), 12); // apagada: o controle, nada gasta
    }

    [Fact]
    public void A_burnt_lamp_goes_dark_and_neither_the_auto_light_nor_the_switch_turns_it_on()
    {
        var run = Awake(hour: 21);
        var world = run.World;
        var home = HomeOf(world, run.Rafael);
        int piece = PieceOf(world, home, "lamp");
        BurnOut(world, run.Rafael, "lamp");
        Assert.False(world.LightIsOn(home.Id.Value, piece)); // queimou acesa: apagou
        Assert.Contains(world.Careers!.Notices, n => n.Kind == "wear-broke" && n.Text.Contains("queimou"));
        var refused = ObjectUsage.Begin(world, Ctx(world), run.Rafael, home.Id.Value, piece, "on");
        Assert.False(refused.IsSuccess);
        Assert.Contains("troque a lâmpada", refused.Error);
        for (int i = 0; i < 30; i++) run.Clock.Tick(world, 60_000); // a luz automática olha de 5 em 5 minutos, com gente acordada em casa no escuro
        Assert.False(world.LightIsOn(home.Id.Value, piece));
        int sofa = PieceOf(world, home, "sofa");
        Assert.True(RoomLighting.DarkByBurntLight(world, home, sofa, world.ObjectCatalog!, 0)); // a sala está escura pela lâmpada queimada
        Assert.False(RoomLighting.DarkByBurntLight(world, home, PieceOf(world, home, "bed"), world.ObjectCatalog!, 0)); // o quarto tem a luminária boa
    }

    [Fact]
    public void In_the_dark_living_room_the_sofa_loses_to_what_does_not_need_light()
    {
        // a mesma noite (20 h, escuro), a mesma pessoa à toa e entediada, em 30 sementes: com a luz da sala boa e com ela queimada. Sem a sessão da TV (quem começou o programa não zapeia).
        int Relax(bool burnt)
        {
            int count = 0;
            for (ulong seed = 1; seed <= 30; seed++)
            {
                var run = Awake(hour: 20, seed: 42800 + seed, edit: SandboxFixtures.WithoutPastimeSessions);
                var world = run.World;
                var npc = run.Rafael;
                var home = HomeOf(world, npc);
                if (burnt) BurnOut(world, npc, "lamp");
                Assert.Equal(burnt, RoomLighting.DarkByBurntLight(world, home, PieceOf(world, home, "sofa"), world.ObjectCatalog!, 0));
                long now = world.CurrentDate.TotalMilliseconds;
                HomeLife.Add(world, npc, "fun", -60, now);
                for (int k = 0; k < 3; k++)
                {
                    ObjectUsage.Stop(world, Ctx(world), npc);
                    npc.SetCurrentActionAtMs(ActionType.Idle, now);
                    if (HomePlan.Pastime(world, Ctx(world), npc, now + k * 10 * 60_000L) is not null && npc.BodyTask?.Use == "relax") count++;
                }
            }

            return count;
        }

        int lit = Relax(burnt: false), dark = Relax(burnt: true);
        output.WriteLine($"sofá às 20 h (90 escolhas): com luz {lit}, sala escura {dark}");
        if (Environment.GetEnvironmentVariable("LW428_OUT") is { Length: > 0 } path) File.AppendAllText(path, $"sofá às 20 h (90 escolhas): com luz {lit}, sala escura {dark}" + Environment.NewLine);
        Assert.True(lit >= 10, $"com luz, o sofá é escolhido ({lit})");
        Assert.True(dark <= lit / 2, $"no escuro, o sofá perde para a TV e o resto ({lit} → {dark})");
    }

    [Fact]
    public void The_household_replaces_the_burnt_lamp_itself_with_a_bulb_bought_at_the_market()
    {
        var run = Awake(hour: 9, edit: SandboxFixtures.WithoutDailyCar); // #296: o caixa do mercado em dois dias é o da lâmpada; a compra e o salário do mundo com o carro caem em outra hora
        var world = run.World;
        var home = HomeOf(world, run.Rafael);
        int piece = PieceOf(world, home, "lamp");
        var market = world.Workplaces.Single(w => w.Stock.ContainsKey(new ResourceType(62)));
        long stock = market.Stock[new ResourceType(62)], treasury = market.Treasury.Amount;
        BurnOut(world, run.Rafael, "lamp");
        var members = HouseholdOf(world, run.Rafael).Members.ToHashSet();
        long? by = null;
        long household = HouseholdOf(world, run.Rafael).Id.Value;
        var fixedNotices = new Dictionary<long, long>(); // o aviso do conserto (o livro guarda só os recentes)
        Live(run, 2, w =>
        {
            by ??= BrokenOf(w, run.Rafael, "lamp")?.By;
            foreach (var n in w.Careers!.Notices)
                if (n.Kind == "wear-fixed" && n.Household == household) fixedNotices[n.Id] = n.Amount;
        });
        Assert.Null(BrokenOf(world, run.Rafael, "lamp")); // trocada
        Assert.True(by is { } who && members.Contains(new NpcId(who)), "quem trocou é da casa (sem técnico)");
        Assert.Equal(stock - 1, market.Stock.GetValueOrDefault(new ResourceType(62))); // a lâmpada saiu do mercado
        Assert.True(market.Treasury.Amount >= treasury + ItemOf(world, "lamp").RepairCost, "o mercado recebeu a lâmpada");
        Assert.Equal(ItemOf(world, "lamp").RepairCost, Assert.Single(fixedNotices).Value); // pagou só a lâmpada
        Assert.True(WearNow(world, run.Rafael, "lamp") < 0.05, "a lâmpada nova é nova (só as horas acesa desde a troca)");
        Assert.Null(FurnitureWear.Refusal(world, home.Id.Value, piece, "on")); // acende de novo
    }

    [Fact]
    public void The_fridge_wears_by_the_hours_it_runs_and_an_old_one_breaks_where_a_new_one_does_not()
    {
        var run = Awake();
        var world = run.World;
        double start = WearNow(world, run.Rafael, "fridge");
        long now = world.CurrentDate.TotalMilliseconds;
        Hourly(world, run.Rafael, now);
        Assert.Equal(start + 1 / ItemOf(world, "fridge").LifeHours, WearNow(world, run.Rafael, "fridge"), 12); // uma hora gelando, uma hora de vida

        int? BreaksAfter(double age)
        {
            var r = Awake();
            FurnitureWear424Tests.Age(r.World, r.Rafael, "fridge", age);
            long t = r.World.CurrentDate.TotalMilliseconds;
            for (int h = 0; h < 2 * 365 * 24; h++)
            {
                Hourly(r.World, r.Rafael, t + h * Hour);
                if (BrokenOf(r.World, r.Rafael, "fridge") is not null) return h;
            }

            return null;
        }

        int? old = BreaksAfter(1.6), fresh = BreaksAfter(0);
        output.WriteLine($"geladeira de 1,6 vida quebrou em {old} h; a nova: {fresh?.ToString() ?? "não quebrou"}");
        Assert.NotNull(old); // a velha quebra em dois anos ligada
        Assert.Null(fresh); // a nova, não
        Hourly(run.World, run.Rafael, now + Hour);
        Assert.Equal(start + 2 / ItemOf(world, "fridge").LifeHours, WearNow(world, run.Rafael, "fridge"), 12);
        (HouseOf(world, run.Rafael).Broken ??= []).Add(new BrokenStorage { Object = "fridge", UntilMs = now + 30 * Hour, Cost = 60, Piece = PieceOf(world, HomeOf(world, run.Rafael), "fridge") });
        Hourly(run.World, run.Rafael, now + 2 * Hour);
        Assert.Equal(start + 2 / ItemOf(world, "fridge").LifeHours, WearNow(world, run.Rafael, "fridge"), 12); // quebrada não gela: não gasta
    }

    [Fact]
    public void A_broken_washer_sends_the_laundry_to_the_hand_wash()
    {
        var run = Awake();
        var world = run.World;
        var home = HomeOf(world, run.Rafael);
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        Assert.Equal("laundry", HomePlan.LaundryPiece(world, run.Rafael, home, world.ObjectCatalog!, pieces)?.Use);
        (HouseOf(world, run.Rafael).Broken ??= []).Add(new BrokenStorage { Object = "washer", UntilMs = world.CurrentDate.TotalMilliseconds + 48 * Hour, Cost = 35, Piece = PieceOf(world, home, "washer") });
        Assert.Equal("handwash", HomePlan.LaundryPiece(world, run.Rafael, home, world.ObjectCatalog!, pieces)?.Use); // a máquina parada: lava à mão
    }

    [Fact]
    public void The_burnt_lamp_and_the_hours_lit_go_into_the_snapshot_and_the_hash()
    {
        var run = Awake();
        var world = run.World;
        string before = WorldSnapshot.CanonicalHash(world);
        BurnOut(world, run.Rafael, "lamp");
        Assert.NotEqual(before, WorldSnapshot.CanonicalHash(world));
        var copy = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(copy));
        var house = copy.Food!.Of(run.Rafael.Household!.Value.Value)!;
        Assert.Contains(house.Broken!, b => b.Object == "lamp" && b.Piece is not null);
        Assert.Contains(house.Wear!, w => w.Object == "lamp" && w.Hours > 2 * ItemOf(world, "lamp").LifeHours);
    }

    [Fact]
    public void The_loader_checks_the_run_and_refuses_the_old_daily_fridge_break()
    {
        foreach (var (edit, hint) in new (Action<JsonObject>, string)[]
                 {
                     (r => WearOf(r)["items"]![0]!["run"] = "lit", "Wear.items[0].run"), // o chuveiro não tem luz
                     (r => WearOf(r)["items"]![0]!["run"] = "on", "Wear.items[0].run"), // nem é peça de guarda
                     (r =>
                     {
                         var spoil = Catalog()["Spoilage"]!.DeepClone();
                         spoil["storage"]![0]!["breakPerDay"] = 0.0003;
                         r["Spoilage"] = spoil;
                     }, "breakPerDay"),
                 })
        {
            var root = SandboxFixtures.Parse();
            edit(root);
            var loaded = LivingWorld.Simulation.Scenarios.ScenarioLoaderV2.LoadWorld(root.ToJsonString());
            Assert.False(loaded.IsSuccess);
            Assert.Contains(hint, loaded.Error);
        }
    }

    private static JsonNode Catalog() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!;

    private static JsonObject WearOf(JsonObject root)
    {
        var wear = Catalog()["Wear"]!.DeepClone().AsObject();
        root["Wear"] = wear;
        return wear;
    }

    // ------------------------------------------------------------------------------------------------ a medida de 60 dias

    internal sealed record Long(double LitHours, int Burnt, int Replaced, double DarkHours, long Spent, int ColdBroke, long LampCoins, string Others);

    /// <summary>O controle sem luz acesa: as luminárias perdem o uso de ligar (nada as acende) e o desgaste delas não tem uso que some.</summary>
    internal static void NoLight(JsonObject root)
    {
        var catalog = Catalog();
        var objects = root["Objects"] as JsonArray ?? (JsonArray)(root["Objects"] = new JsonArray());
        foreach (var id in Lamps)
        {
            var lamp = catalog["Objects"]!.AsArray().First(o => o!["id"]!.ToString() == id)!.DeepClone().AsObject();
            var uses = lamp["uses"]!.AsArray();
            foreach (var on in uses.Where(u => u!["id"]!.ToString() == "on").ToList()) uses.Remove(on);
            objects.Add(lamp);
        }

        var copy = WearOf(root);
        foreach (var item in copy["items"]!.AsArray())
            if (Lamps.Contains(item!["object"]!.ToString())) item["uses"] = new JsonArray();
    }

    /// <summary>60 dias do sandbox: as horas acesas das luminárias, as lâmpadas queimadas e as trocadas, as horas de gente acordada num cômodo escuro de noite com a luz dele queimada, o que as
    /// casas pagaram de conserto e de peça, as quebras da geladeira e do freezer, as moedas das lâmpadas e as outras quebras por objeto.</summary>
    internal static Long Measure(ulong seed, bool light)
    {
        var run = Couple(body: false, 7, seed, light ? null : NoLight);
        var world = run.World;
        var catalog = world.ObjectCatalog!;
        double lit = 0, dark = 0;
        int burnt = 0, replaced = 0, coldBroke = 0;
        long spent = 0, lampCoins = 0;
        var others = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var open = new HashSet<(long House, string Obj, int? Piece)>();
        long last = world.CurrentDate.TotalMilliseconds;
        long lastNotice = world.Careers?.Notices is { Count: > 0 } n0 ? n0[^1].Id : -1;
        Live(run, 60, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            double hours = (now - last) / (double)Hour;
            last = now;
            foreach (var on in w.Lights?.On ?? [])
                if (w.FindBuilding(new BuildingId(on.Building)) is { } b && HomeFurniture.Of(b, catalog) is var pieces && on.Piece < pieces.Count && Lamps.Contains(pieces[on.Piece].Id)) lit += hours;

            var now2 = new HashSet<(long, string, int?)>();
            foreach (var house in w.Food?.Houses ?? [])
                foreach (var b in house.Broken ?? [])
                {
                    var key = (house.Household, b.Object, b.Piece);
                    now2.Add(key);
                    if (open.Contains(key)) continue;
                    if (Lamps.Contains(b.Object)) burnt++;
                    else if (Cold.Contains(b.Object)) coldBroke++;
                    else others[b.Object] = others.GetValueOrDefault(b.Object) + 1;
                }

            foreach (var key in open)
                if (!now2.Contains(key) && Lamps.Contains(key.Obj)) replaced++;
            open.Clear();
            open.UnionWith(now2);

            foreach (var notice in w.Careers?.Notices ?? [])
            {
                if (notice.Id <= lastNotice || notice.Kind is not ("wear-fixed" or "food-fixed")) continue;
                spent += notice.Amount;
                if (notice.Text.Contains("lâmpada")) lampCoins += notice.Amount;
            }

            if (w.Careers?.Notices is { Count: > 0 } ns) lastNotice = ns[^1].Id;
            if (RoomLighting.IsDarkIndoors(w, 0)) dark += hours * DarkPeople(w, catalog);
        });
        return new Long(Math.Round(lit, 1), burnt, replaced, Math.Round(dark, 1), spent, coldBroke, lampCoins, string.Join(",", others.Select(kv => $"{kv.Key}:{kv.Value}")));
    }

    /// <summary>Quantas pessoas acordadas estão agora num cômodo de casa cuja luz (todas as luminárias dele) está queimada.</summary>
    private static int DarkPeople(WorldState world, ObjectCatalog catalog)
    {
        int count = 0;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.CurrentAction is ActionType.Sleep or ActionType.Travel || npc.Interior is not { } inside || world.FindBuilding(inside.Building) is not { } home) continue;
            if (BuildingRooms.Of(home, catalog).RoomAt(inside.Floor.Value, inside.LocalCell)?.Kind is not { } room) continue;
            var pieces = HomeFurniture.Of(home, catalog);
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i].Spot is { } s && Lamps.Contains(pieces[i].Id) && HomeFurniture.RoomOf(home, catalog, s) == room)
                {
                    if (RoomLighting.DarkByBurntLight(world, home, i, catalog, 0)) count++;
                    break;
                }
        }

        return count;
    }

    [Trait("Speed", "Slow")]
    [Trait("Category", "Scenario")]
    [Fact]
    public void In_sixty_days_lamps_burn_by_the_hours_lit_and_the_household_replaces_them_and_without_light_none_burns()
    {
        ulong[] seeds = [7, 11, 99, 275, 5, 42, 123, 280];
        var after = new Long[seeds.Length];
        var control = new Long[seeds.Length];
        Parallel.For(0, seeds.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            after[i] = Measure(seeds[i], light: true);
            control[i] = Measure(seeds[i], light: false);
        });
        var lines = seeds.Select((s, i) => $"semente {s}: {after[i]} | controle sem luz {control[i]}").ToArray();
        foreach (var line in lines) output.WriteLine(line);
        if (Environment.GetEnvironmentVariable("LW428_OUT") is { Length: > 0 } path) File.WriteAllLines(path, lines);
        for (int i = 0; i < seeds.Length; i++)
        {
            Assert.True(after[i].LitHours > 500, $"semente {seeds[i]}: as luzes quase não acenderam ({after[i]})");
            Assert.Equal(0, control[i].LitHours, 9); // o controle: nenhuma luz acesa
            Assert.Equal(0, control[i].Burnt); // e nenhuma queima
            Assert.True(after[i].Replaced >= after[i].Burnt - 1, $"semente {seeds[i]}: lâmpada queimada que a casa não trocou ({after[i]})"); // a última pode ter queimado nos últimos dias
        }

        Assert.True(seeds.Where((_, i) => after[i].Burnt >= 1).Count() >= seeds.Length / 2, "menos da metade das sementes viu uma lâmpada queimar em 60 dias");
        Assert.True(after.Sum(a => a.Replaced) >= 1, "nenhuma lâmpada trocada pela casa");
        Assert.True(after.Sum(a => a.LampCoins) >= after.Sum(a => a.Replaced) * 1, "a troca saiu do bolso da casa");
    }
}
