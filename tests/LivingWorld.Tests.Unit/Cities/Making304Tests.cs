using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Snapshot;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#304: a invenção no sandbox (bloco <c>Making</c>): quem tem oficina e uma falta imagina, paga, faz e erra; o que dá certo entra no catálogo e os outros compram, usam e copiam.</summary>
public class Making304Tests(ITestOutputHelper output)
{
    /// <summary>O mundo de controle: o mesmo sandbox sem o bloco.</summary>
    internal static void Off(JsonObject root)
    {
        var extends = root["CatalogExtends"]!.AsArray();
        extends.Remove(extends.Single(e => e!.GetValue<string>() == "making"));
    }

    internal static JsonObject Block() => JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "making.json")))!["Making"]!.DeepClone().AsObject();

    /// <summary>O bloco com <paramref name="change"/> aplicado.</summary>
    internal static Action<JsonObject> With(Action<JsonObject> change) => root =>
    {
        var block = Block();
        change(block);
        root["Making"] = block;
    };

    internal static int Owners(WorldState world, string id, bool notInventor)
    {
        var kind = world.Makings!.Kinds.Single(k => k.Id == id);
        var maker = world.FindNpc(new NpcId(kind.Inventor));
        int n = 0;
        foreach (var building in world.Buildings)
        {
            if (building.Edit is not { } edit || !edit.Added.Any(p => p.Id == id && !p.Gone)) continue;
            if (!notInventor || maker is null || HomeLife.HomeOf(world, maker)?.Id != building.Id) n++;
        }

        return n;
    }

    internal static string Show(WorldState world) => string.Join("\n", (world.Makings?.Kinds ?? []).Select(k =>
    {
        var item = world.ObjectCatalog!.Home!.Item(k.Id)!;
        return string.Create(CultureInfo.InvariantCulture,
            $"  {k.Id} '{k.Name}' por {world.FindNpc(new NpcId(k.Inventor))?.Name} dia {k.AtMs / 86_400_000} motivo {k.Motive} preço {item.Price} horas {item.Craft!.Hours} material {string.Join('+', item.Craft.Materials.Select(m => $"{m.Value}×{m.Key}"))} casas {Owners(world, k.Id, false)} (outras {Owners(world, k.Id, true)}) sabem {k.Makers.Count} idas {k.Trips}/{k.OtherTrips} m/s {item.Ride?.Mps}");
    })) + "\n  tentativas " + string.Join(' ', (world.Makings?.Tries ?? []).Select(t => $"{world.FindNpc(new NpcId(t.Npc))?.Name}:{t.Failures}@{t.Day}"))
        + " andou(h) " + string.Join(' ', (world.Makings?.Walked ?? []).Select(w => string.Create(CultureInfo.InvariantCulture, $"{w.Household}:{w.Minutes / 60:0.00}")));

    /// <summary>A medida da issue (sem asserção). Só roda com <c>LW_304_MEASURE=dias</c>, sementes em <c>LW_304_SEEDS</c>, saída em <c>LW_304_OUT</c>.</summary>
    [Fact]
    [Trait("Category", "Perf")]
    public void Measure_what_is_invented()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("LW_304_MEASURE"), out int days)) return;
        foreach (ulong seed in (Environment.GetEnvironmentVariable("LW_304_SEEDS") ?? "275").Split(',').Select(ulong.Parse))
        {
            bool off = Environment.GetEnvironmentVariable("LW_304_OFF") == "1";
            var run = Couple(body: false, 7, seed, off ? Off : Environment.GetEnvironmentVariable("LW_304_IDLE") == "1" ? With(b => b["dailyChance"] = 0.0) : null);
            long before = GC.GetTotalAllocatedBytes(true);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Live(run, days);
            var w = run.World;
            string line = string.Create(CultureInfo.InvariantCulture, $"semente {seed} {days} dias {watch.ElapsedMilliseconds} ms {(GC.GetTotalAllocatedBytes(true) - before) / 1_048_576} MiB alocados vivos {w.Npcs.Count(n => n.IsAlive)} saúde {w.Npcs.Where(n => n.IsAlive).Average(n => n.Health):0.0} moeda {w.Npcs.Where(n => n.IsAlive).Sum(n => n.Wallet.Amount)} loja {w.FindWorkplace(new WorkplaceId(3))!.Treasury.Amount}\n{(off ? "" : Show(w))}\n");
            output.WriteLine(line);
            if (Environment.GetEnvironmentVariable("LW_304_OUT") is { Length: > 0 } path) File.AppendAllText(path, line);
        }
    }

    // ---------------- o mundo longo (aceite) ----------------

    /// <summary>Aceite da #304: num sandbox longo, ninguém manda, nascem ao menos uma peça e um veículo por decisão de um morador, com material, horas e moeda de verdade, e outros compram e usam.</summary>
    [Theory]
    [InlineData(275)]
    [InlineData(7)]
    [InlineData(11)]
    [Trait("Category", "Scenario")]
    [Trait("Speed", "Slow")]
    public void In_a_long_sandbox_someone_invents_a_piece_and_a_vehicle_and_others_buy_and_use_them(int seed)
    {
        var run = Couple(body: false, 7, (ulong)seed);
        Live(run, 90);
        var world = run.World;
        output.WriteLine(Show(world));
        var kinds = world.Makings!.Kinds;
        Assert.Contains(kinds, k => k.Ride is not null && k.OtherTrips > 0 && Owners(world, k.Id, notInventor: true) > 0);
        Assert.Contains(kinds, k => k.Ride is null && Owners(world, k.Id, notInventor: true) > 0);
        Assert.All(kinds, k =>
        {
            var item = world.ObjectCatalog!.Home!.Item(k.Id)!;
            Assert.True(item.Craft!.Hours > 0 && item.Craft.Materials.Values.Sum() > 0);
            Assert.True(item.Price >= item.Craft.Hours * 9, $"{k.Name}: o preço paga as horas"); // o salário é 7
            Assert.NotNull(world.ObjectCatalog.Find(k.Id));
        });
        Assert.All(world.Npcs, n => Assert.True(n.IsAlive));
    }

    // ---------------- ausente = o mundo de antes ----------------

    [Fact]
    public void Without_the_block_nobody_invents_and_nothing_enters_the_snapshot()
    {
        var run = Couple(body: false, 7, 275, Off);
        Live(run, 3);
        Assert.Null(run.World.Makings);
        string snapshot = WorldSnapshot.Serialize(run.World);
        Assert.DoesNotContain("\"Makings\"", snapshot);
        Assert.DoesNotContain("\"Making\"", snapshot);
    }

    // ---------------- da falta à prateleira ----------------

    /// <summary>Um mundo em que a casa do casal quer <paramref name="wanted"/> e não tem onde pôr, com a invenção apressada.</summary>
    private static Run Cramped(string wanted, Action<JsonObject>? change = null, bool everyHome = false)
    {
        var run = Couple(body: false, 7, 275, With(b =>
        {
            b["dailyChance"] = 1.0;
            b["successBase"] = 1.0;
            b["wish"]!["chance"] = 100;
            b.Remove("ride");
            change?.Invoke(b);
        }));
        foreach (var house in run.World.Households)
            if (everyHome || house.Id == run.Marina.Household) Making.NoRoom(run.World, house.Id.Value, wanted, run.World.CurrentDate.TotalMilliseconds);
        return run;
    }

    [Fact]
    public void A_prototype_costs_the_makers_money_the_shops_material_and_bench_hours_and_no_coin_is_born()
    {
        var run = Cramped("plant", everyHome: true);
        var world = run.World;
        var shop = world.FindWorkplace(new WorkplaceId(3))!;
        long wood = 0, wallet = 0, hours = 0;
        bool started = false;
        Live(run, 5, w =>
        {
            var maker = w.Npcs.Single(n => n.Name == "Seu Tomás");
            if (!started && w.Makings!.Works.Count == 1)
            {
                started = true;
                var order = w.Careers!.Crafts!.Single(c => c.Maker == maker.Id.Value);
                Assert.True(order is { Started: true, Price: 0 });
                Assert.True(shop.Stock.GetValueOrDefault(new ResourceType(40)) < wood, "a madeira sai do estoque");
                Assert.True(maker.Wallet.Amount < wallet, "quem inventa paga o material");
                hours = order.NeedMs / WorldMillis.PerHour;
                Assert.Empty(w.Makings.Kinds); // a ideia ainda não é uma peça
            }

            wood = shop.Stock.GetValueOrDefault(new ResourceType(40));
            wallet = maker.Wallet.Amount;
        });
        Assert.True(started && hours >= 2);
        var kind = Assert.Single(world.Makings!.Kinds);
        Assert.Equal("plant", kind.Motive);
        Assert.Contains("plant", world.ObjectCatalog!.Home!.Item(kind.Id)!.Parts!);
    }

    [Fact]
    public void The_new_piece_does_what_both_did_takes_the_old_ones_place_and_counts_as_both()
    {
        var run = Cramped("plant", everyHome: true);
        var world = run.World;
        Live(run, 14);
        var kind = world.Makings!.Kinds[0];
        var catalog = world.ObjectCatalog!;
        var (a, b, made) = (catalog.Find(kind.A!)!, catalog.Find(kind.B!)!, catalog.Find(kind.Id)!);
        foreach (var use in a.Uses!.Concat(b.Uses!)) Assert.Contains(made.Uses!, u => u.Id == use.Id);
        Assert.Equal(catalog.Home!.Item(kind.A!)!.Beauty + catalog.Home.Item(kind.B!)!.Beauty, catalog.Home.Item(kind.Id)!.Beauty);
        Assert.True(catalog.Home.Haul!.HeftOf(kind.A!)!.Kg >= catalog.Home.Haul.HeftOf(kind.B!)!.Kg, "a mais pesada leva a outra");
        var wish = catalog.Needs!.DayPlan!.Goals!.Items.Single(g => g.Buy == kind.Id);
        Assert.Contains(wish.Replaces, new[] { kind.A, kind.B });

        var buyer = world.Buildings.First(x => x.Edit?.Added.Any(p => p.Id == kind.Id && !p.Gone) == true);
        Assert.DoesNotContain(HomeFurniture.Of(buyer, catalog), p => p.Id == wish.Replaces && p.Spot is not null);
        var owner = world.Npcs.First(n => HomeLife.HomeOf(world, n)?.Id == buyer.Id);
        Assert.False(Making.Cramped(world, owner.Household!.Value.Value, kind.Id, world.CurrentDate.TotalMilliseconds));
    }

    [Fact]
    public void A_piece_that_does_not_fit_together_is_lost_with_its_wood_and_never_reaches_the_catalog()
    {
        var run = Cramped("plant", b => { b["successBase"] = 0.0; b["successPerSkill"] = 0.0; }, everyHome: true);
        int before = run.World.ObjectCatalog!.Objects.Count;
        Live(run, 5);
        Assert.Empty(run.World.Makings!.Kinds);
        Assert.Contains(run.World.Makings.Tries, t => t.Failures == 1);
        Assert.Equal(before, run.World.ObjectCatalog.Objects.Count);
    }

    [Fact]
    public void Without_a_lack_or_without_the_skill_nobody_has_the_idea()
    {
        var content = Couple(body: false, 7, 275, With(b => { b["dailyChance"] = 1.0; b["ride"]!["walkedHours"] = 168; }));
        content.World.Makings?.Cramped.Clear();
        Making.Hourly(content.World, null!, content.World.CareersLedger(), content.World.ObjectCatalog!.Careers!, 10 * (long)WorldMillis.PerHour);
        Assert.True(content.World.Makings is null or { Works.Count: 0 });

        var unskilled = Cramped("plant", b => b["minSkill"] = 100, everyHome: true);
        Live(unskilled, 3);
        Assert.Empty(unskilled.World.Makings!.Works);
        Assert.Empty(unskilled.World.Makings.Kinds);
    }

    [Fact]
    public void Another_maker_learns_the_piece_by_making_it_and_the_first_copy_takes_longer()
    {
        var run = Cramped("plant", everyHome: true);
        var world = run.World;
        Live(run, 5);
        var kind = world.Makings!.Kinds[0];
        var item = world.ObjectCatalog!.Home!.Item(kind.Id)!;
        long now = world.CurrentDate.TotalMilliseconds, other = world.Npcs.Single(n => n.Name == "Paulo").Id.Value;
        Assert.DoesNotContain(other, kind.Makers);

        var first = new LivingWorld.Simulation.Careers.CraftOrder { Object = kind.Id, NeedMs = item.Craft!.Hours * (long)WorldMillis.PerHour };
        Making.FirstCopy(world, first, other);
        Assert.Equal((long)(1.5 * item.Craft.Hours * WorldMillis.PerHour), first.NeedMs);
        Assert.False(Making.Finished(world, null, first, now)); // vai à prateleira como as outras
        Assert.Contains(other, kind.Makers);

        var second = new LivingWorld.Simulation.Careers.CraftOrder { Object = kind.Id, NeedMs = first.NeedMs };
        Making.FirstCopy(world, second, other);
        Assert.Equal(((long?)null, first.NeedMs), (second.Maker, second.NeedMs)); // já sabe
    }

    /// <summary>Quem começou a primeira cópia deixou a oficina ou morreu: a peça e a madeira dela não ficam presas na bancada. Quem está na oficina a termina: quem já sabe, no tempo comum; quem não sabe, aprende.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void A_first_copy_whose_maker_is_gone_is_finished_by_who_is_at_the_bench(bool knows, bool died)
    {
        var run = Cramped("plant", everyHome: true);
        var world = run.World;
        Live(run, 5);
        var kind = world.Makings!.Kinds[0];
        var item = world.ObjectCatalog!.Home!.Item(kind.Id)!;
        long now = world.CurrentDate.TotalMilliseconds;
        var careers = world.Careers!;
        var job = careers.Jobs.First(j => LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world)!.Find(j.Career)?.Workshop is not null);
        var workshop = LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world)!.Find(job.Career)!.Workshop!;
        var gone = world.Npcs.First(n => n.IsAlive && n.Id.Value != job.Npc && !kind.Makers.Contains(n.Id.Value));
        careers.RemoveJob(gone.Id.Value);
        if (died) gone.Die(world.CurrentDate);
        kind.Makers.Remove(job.Npc);
        if (knows) kind.Makers.Add(job.Npc);
        careers.Crafts = null;
        world.Makings.Works.Clear();
        long hour = WorldMillis.PerHour, common = item.Craft!.Hours * hour, first = (long)(common * world.ObjectCatalog.Making!.CopyHoursFactor);
        var order = new LivingWorld.Simulation.Careers.CraftOrder { Seq = ++careers.NextCraft, Employer = job.Employer, Object = kind.Id, Resource = item.Resource, NeedMs = first, DoneMs = hour, Started = true, Maker = gone.Id.Value };
        careers.Crafts = [order];
        var shop = world.FindWorkplace(new WorkplaceId(job.Employer))!;
        var resource = new ResourceType(item.Resource);
        long before = shop.Stock.GetValueOrDefault(resource);

        LivingWorld.Simulation.Careers.Workshop.Work(world, null, job, workshop, (knows ? common : first) - hour, now);

        Assert.DoesNotContain(careers.Crafts ?? [], c => c.Seq == order.Seq);
        Assert.Equal(before + 1, shop.Stock.GetValueOrDefault(resource));
        Assert.Contains(job.Npc, kind.Makers);
        Assert.DoesNotContain(gone.Id.Value, kind.Makers);
    }

    /// <summary>O mesmo pelo caminho de verdade: a marceneira começa a primeira cópia na bancada, morre ou é demitida pelas faltas, e quem a oficina contrata no lugar termina a peça com as horas
    /// já feitas, sem gastar madeira de novo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_new_hire_finishes_the_first_copy_of_who_died_or_was_fired(bool died)
    {
        var run = Cramped("plant", everyHome: true);
        var world = run.World;
        Live(run, 5);
        var kind = world.Makings!.Kinds[0];
        var home = world.ObjectCatalog!.Home!;
        var item = home.Item(kind.Id)!;
        long now = world.CurrentDate.TotalMilliseconds, hour = WorldMillis.PerHour;
        var careers = world.Careers!;
        var catalog = LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world)!;
        var job = careers.Jobs.First(j => catalog.Find(j.Career)?.Workshop is not null);
        var workshop = catalog.Find(job.Career)!.Workshop!;
        var gone = world.FindNpc(new NpcId(job.Npc))!;
        var shop = world.FindWorkplace(new WorkplaceId(job.Employer))!;
        careers.Crafts = null;
        world.Makings.Works.Clear();
        kind.Makers.Remove(gone.Id.Value);
        foreach (var other in home.Items) // a prateleira só pede esta peça
            if (other is { Craft: not null, Price: > 0 }) shop.Deposit(new ResourceType(other.Resource), workshop.Keep, world.EconomyRules);
        var resource = new ResourceType(item.Resource);
        shop.Withdraw(resource, shop.Stock.GetValueOrDefault(resource));
        foreach (var (key, need) in item.Craft!.Materials) shop.Deposit(new ResourceType(int.Parse(key, System.Globalization.CultureInfo.InvariantCulture)), need, world.EconomyRules);

        LivingWorld.Simulation.Careers.Workshop.Work(world, null, job, workshop, hour, now);
        var copy = Assert.Single(careers.Crafts!);
        Assert.Equal((kind.Id, (long?)gone.Id.Value, hour), (copy.Object, copy.Maker, copy.DoneMs));
        var materials = item.Craft.Materials.Keys.Select(k => shop.Stock.GetValueOrDefault(new ResourceType(int.Parse(k, System.Globalization.CultureInfo.InvariantCulture)))).ToList();

        var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
        if (died) LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, ctx, gone, LivingWorld.Domain.History.WorldEventKind.OldAge);
        else
        {
            job.Absences = catalog.Rules.AbsencesToFire - 1;
            LivingWorld.Simulation.Careers.CareerWork.Absent(world, ctx, gone, now);
            Assert.Null(careers.JobOf(gone.Id.Value));
        }

        var fresh = world.Npcs.First(n => n.IsAlive && n.Id != gone.Id && !kind.Makers.Contains(n.Id.Value));
        careers.RemoveJob(fresh.Id.Value);
        var hired = LivingWorld.Simulation.Careers.CareerWork.Hire(world, fresh, job.Career, 0, shop, now);
        Assert.True(hired.IsSuccess, hired.Error);
        LivingWorld.Simulation.Careers.Workshop.Work(world, null, hired.Value!, workshop, copy.NeedMs - hour, now);

        Assert.DoesNotContain(careers.Crafts ?? [], c => c.Seq == copy.Seq);
        Assert.Equal(1, shop.Stock.GetValueOrDefault(resource));
        Assert.Equal(materials, item.Craft.Materials.Keys.Select(k => shop.Stock.GetValueOrDefault(new ResourceType(int.Parse(k, System.Globalization.CultureInfo.InvariantCulture)))).ToList());
        Assert.Contains(fresh.Id.Value, kind.Makers);
        Assert.DoesNotContain(gone.Id.Value, kind.Makers);
    }

    // ---------------- o veículo ----------------

    private static MakingRide Nature(Action<JsonObject>? change = null)
    {
        var run = Couple(body: false, 7, 275, With(b => change?.Invoke(b)));
        return run.World.ObjectCatalog!.Making!.Ride!;
    }

    [Fact]
    public void Physics_judges_the_ride_by_its_measures()
    {
        var nature = Nature();
        var good = new RideShape(2, 0.6, 0.04, 1.1, 0.06);
        Assert.InRange(good.Speed(nature), 2.0, 5.0); // mais que a pé, menos que um carro
        Assert.True(good.Holds(nature));
        Assert.False((good with { Beam = 0.03 }).Holds(nature)); // a trave fina quebra com quem senta
        Assert.True((good with { Diameter = 0.9, Thick = 0.02 }).Speed(nature) > (good with { Diameter = 0.3 }).Speed(nature)); // roda grande rola melhor
        Assert.True((good with { Thick = 0.3 }).Speed(nature) < good.Speed(nature)); // peso custa
        Assert.Equal(0, (good with { Wheels = 1 }).Speed(nature));
        Assert.True(good.Speed(nature with { PowerW = 150 }) > good.Speed(nature));
    }

    [Fact]
    public void A_ride_shortens_the_trip_of_who_takes_it_and_whoever_stays_goes_on_foot()
    {
        var run = Couple(body: false, 7, 275, With(_ => { }));
        var world = run.World;
        var nature = world.ObjectCatalog!.Making!.Ride!;
        var home = HomeLife.HomeOf(world, run.Marina)!;
        world.AddKind(new ObjectDescriptor("made-1", "vehicle", [], 0, []), new HomeItem("made-1", "seat", 60, 0, 1000, Ride: new HomeRide(2.8, 2)), new HomeHeft(20, 300),
            new PlanGoal("made-1", "made-1", "x", 0, []));
        world.MakingsLedger().Kinds.Add(new MadeKind { Id = "made-1", Inventor = -1, Ride = new RideShape(2, 0.6, 0.04, 1.1, 0.06) });
        long now = world.CurrentDate.TotalMilliseconds, walk = 20 * 60_000L;
        Assert.Equal(walk, Making.TripMs(world, run.Marina, walk, now)); // ainda não tem

        var edit = HomeCommands.Editable(world, home);
        edit.Added.Add(new LivingWorld.Domain.Cities.Buildings.EditedPiece("made-1", 0, 0, 2, 2, 0));
        edit.Touch();
        long ride = Making.Commute(world, run.Marina, walk, now + 4 * WorldMillis.PerHour, now);
        Assert.Equal((long)(walk * world.Players.WalkMps / 2.8), ride);
        Assert.Equal(walk, Making.Commute(world, run.Rafael, walk, now + 4 * WorldMillis.PerHour, now)); // Marina o levou
        Assert.Equal(2 * walk / (double)WorldMillis.PerHour, Making.WalkedHours(world, run.Rafael, now), 6);
        Assert.Equal((1L, 1L), (world.Makings!.Kinds[0].Trips, world.Makings.Kinds[0].OtherTrips));
        Assert.Equal(ride, Making.TripMs(world, run.Rafael, walk, now + 5 * WorldMillis.PerHour)); // ela voltou
        Assert.True(nature.MinGain > 1);
    }

    /// <summary>A busca de lugar monta o andar uma vez; a resposta é a mesma de validar cada célula e giro do zero (<c>HomeCommands.Placement</c>), em toda casa e peça.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Looking_for_a_place_gives_the_same_answer_as_trying_every_cell()
    {
        var world = Couple(body: false).World;
        var catalog = world.ObjectCatalog!;
        int found = 0, none = 0;
        foreach (var house in world.Households.Where(h => h.Dwelling is not null).Select(h => world.FindBuilding(h.Dwelling!.Value)!).DistinctBy(b => b.Id))
        {
            var pieces = HomeFurniture.Of(house, catalog);
            var floors = LivingWorld.Simulation.Cities.BuildingLayoutCache.Of(house).Layout.FloorLayouts;
            foreach (var item in catalog.Home!.Items)
            {
                bool Fits(HomeFitSpot at) => HomeCommands.Placement(house, catalog, catalog.Home, pieces, -1, item, at.Floor, new CellCoord(at.X, at.Y), at.Facing) is null;
                if (HomeFit.Nearest(house, catalog, catalog.Home, item.Object, 0, null, 0) is { } spot) { found++; Assert.True(Fits(spot), $"{item.Object} em {spot}"); continue; }
                none++;
                for (int f = 0; f < floors.Count; f++)
                    foreach (var c in floors[f].Cells)
                        for (int turn = 0; turn < 360; turn += 90) Assert.False(Fits(new HomeFitSpot(f, c.Cell.X, c.Cell.Y, turn)), $"{item.Object} cabia");
            }
        }

        Assert.True(found > 20 && none > 5, $"cabem {found}, não cabem {none}");
    }

    // ---------------- determinismo e borda ----------------

    [Fact]
    [Trait("Speed", "Slow")]
    public void Same_seed_same_inventions_and_the_reopened_world_goes_on_the_same()
    {
        string Hash(out WorldState world) { var run = Cramped("plant", everyHome: true); Live(run, 6); world = run.World; return WorldSnapshot.CanonicalHash(run.World); }
        string first = Hash(out var world);
        Assert.Equal(first, Hash(out _));
        Assert.NotEmpty(world.Makings!.Kinds);
        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(first, WorldSnapshot.CanonicalHash(back));
        Assert.NotNull(back.ObjectCatalog!.Find(world.Makings.Kinds[0].Id));
        Assert.Equal(world.Makings.Kinds[0].Name, back.Makings!.Kinds[0].Name);
    }

    [Theory]
    [InlineData("dailyChance", 2)]
    [InlineData("skills", 3)]
    [InlineData("aspiration", 1)]
    [InlineData("maxKinds", 0)]
    [InlineData("jointHours", 1.5)]
    [InlineData("texts", 1)]
    [InlineData("ride", 1)]
    [InlineData("wish", 1)]
    public void The_block_is_checked_at_the_edge_and_the_error_names_the_field(string field, double value)
    {
        var root = SandboxFixtures.Parse();
        With(b => b[field] = value)(root);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains($"Making.{field}", loaded.Error);
    }

    [Fact]
    public void A_bad_measure_of_the_ride_names_its_path()
    {
        var root = SandboxFixtures.Parse();
        With(b => b["ride"]!["powerW"] = -5)(root);
        Assert.Contains("Making.ride.powerW", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    /// <summary>Um sandbox gravado pela <c>main</c> de antes da #304 reabre com o mesmo hash e segue sem o bloco: ninguém passa a inventar nele.</summary>
    [Fact]
    public void A_sandbox_saved_before_making_reopens_with_the_same_hash_and_goes_on_without_it()
    {
        var world = OldSaves.Open(OldSaves.Sandbox);

        Assert.Equal(OldSaves.SandboxHash, OldSaves.HashBeforeConversion(world, OldSaves.Text(OldSaves.Sandbox)));
        new WorldClock(ScenarioRunner.DefaultSystems()).Run(world, 24 * 5);
        Assert.Null(world.Makings);
    }
}
