using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#384 (AD-311): quem deita troca de roupa antes. Sem pijama limpo, o do cesto ainda se veste (<c>rewearUpTo</c> no dado), sem trocar um sujo por outro; a lavagem do fim da tarde deixa de fora o
/// último pijama de quem deita antes de ele secar (a previsão da cama lê o hábito aprendido, circular em volta da meia-noite); com o guarda-roupa ocupado, a pessoa espera a vez. Mesma regra para NPC e
/// o corpo do jogador livre. Controles: sem o dado, deita de roupa do dia; o cochilo de dia (o sono acima da linha da cama) não troca.</summary>
public class BedClothes384Tests
{
    private static JsonObject Clothes() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();

    /// <summary>O controle: o pijama sem <c>rewearUpTo</c> (o comportamento de antes: o do cesto não se veste nem fica de fora da lavagem).</summary>
    internal static void NoRewear(JsonObject root)
    {
        var clothes = Clothes();
        Assert.True(clothes["kinds"]!.AsArray().Single(k => (string)k!["id"]! == "sleep")!.AsObject().Remove("rewearUpTo"));
        root["Clothes"] = clothes;
    }

    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>Os pijamas da pessoa no cesto com as sujeiras dadas (fração de <c>cleanHours</c>); ela de roupa de casa limpa.</summary>
    private static List<Garment> PajamasInHamper(Run run, Npc npc, params double[] dirt)
    {
        var rules = Wardrobe.Rules(run.World)!;
        var state = npc.Wardrobe!;
        var pjs = state.Items.Where(g => g.Kind == "sleep").ToList();
        Assert.Equal(dirt.Length, pjs.Count);
        var home = state.Items.First(g => g.Kind == "home");
        long hour = (long)(rules.Find("sleep")!.CleanHours * WorldMillis.PerHour);
        var items = state.Items.Select(g => pjs.FindIndex(p => p.Id == g.Id) is var i and >= 0 ? g with { Place = GarmentPlace.Hamper, WornMs = (long)(dirt[i] * hour), ReadyMs = 0 }
            : g.Id == home.Id ? g with { Place = GarmentPlace.Worn, WornMs = 0 } : g.Place == GarmentPlace.Worn ? g with { Place = GarmentPlace.Closet } : g).ToList();
        npc.SetWardrobe(state with { Items = items, Worn = home.Id, WornSinceMs = Now(run), Over = null, OverSinceMs = 0, Fresh = false, Wet = false });
        return items.Where(g => g.Kind == "sleep").ToList();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o corpo do jogador (Marina) no livre-arbítrio: a mesma regra
    public void Without_a_clean_pajama_the_least_worn_from_the_hamper_goes_to_bed_and_without_the_data_the_day_clothes_stay(bool body)
    {
        foreach (var rewear in new[] { true, false })
        {
            var run = Couple(body, 7, 275, rewear ? null : NoRewear);
            var who = body ? run.Marina : run.Rafael;
            if (body) CriticalNeeds.SetFreeWill(run.World, who, true);
            var pjs = PajamasInHamper(run, who, 1.5, 1.2);
            Wardrobe.Dress(run.World, who, Wardrobe.Rules(run.World)!, Now(run), "sleep");
            var worn = who.Wardrobe!.WornGarment!;
            if (!rewear) { Assert.NotEqual("sleep", worn.Kind); continue; } // controle: sem o dado, o pijama do cesto não se veste
            Assert.Equal(pjs[1].Id, worn.Id); // o menos usado do cesto
        }
    }

    [Fact]
    public void Past_the_rewear_line_the_hamper_pajama_is_not_worn()
    {
        var run = Couple(body: false, 7, 275);
        PajamasInHamper(run, run.Rafael, 2.5, 2.2); // acima de rewearUpTo: sujo de vez
        Wardrobe.Dress(run.World, run.Rafael, Wardrobe.Rules(run.World)!, Now(run), "sleep");
        Assert.NotEqual("sleep", run.Rafael.Wardrobe!.WornGarment!.Kind);
    }

    [Fact]
    public void Lying_in_a_dirty_pajama_does_not_swap_it_for_another_from_the_hamper()
    {
        var run = Couple(body: false, 7, 275);
        var pjs = PajamasInHamper(run, run.Rafael, 1.5, 1.2);
        Wardrobe.Dress(run.World, run.Rafael, Wardrobe.Rules(run.World)!, Now(run), "sleep");
        run.Rafael.SetCurrentActionAtMs(ActionType.Sleep, Now(run));
        var state = run.Rafael.Wardrobe!; // o vestido fica sujo de vez; o outro do cesto, menos
        run.Rafael.SetWardrobe(state with { Items = state.Items.Select(g => g.Id == pjs[1].Id ? g with { WornMs = (long)(1.8 * pjs[0].WornMs) } : g).ToList() });
        Assert.False(Wardrobe.NeedsChange(run.World, run.Rafael, Now(run))); // trocar um pijama sujo por outro do cesto não adianta

        state = run.Rafael.Wardrobe!; // o outro secando: sem limpo, o sujo que ainda se veste fica (sem isso ia para a roupa de casa e voltava do cesto: 8,5 trocas por dia)
        run.Rafael.SetWardrobe(state with { Items = state.Items.Select(g => g.Id == pjs[1].Id ? g with { Place = GarmentPlace.Drying, WornMs = 0, ReadyMs = Now(run) + WorldMillis.PerHour } : g).ToList() });
        Assert.False(Wardrobe.NeedsChange(run.World, run.Rafael, Now(run)));
    }

    /// <summary>A lavagem às <paramref name="hour"/> h, com a cama aprendida às 21 h (o hábito circular: -180 min) e os dois pijamas do Rafael no cesto: quantos ficam fora da lavagem.</summary>
    private static int LeftOut(int hour, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, hour, 275, edit);
        var pr = run.World.Careers!.RhythmFor(run.Rafael.Id.Value);
        pr.BedMin = -180;
        pr.BedKnown = true;
        PajamasInHamper(run, run.Rafael, 0.8, 0.9);
        Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), run.Rafael, "laundry", Now(run));
        return run.Rafael.Wardrobe!.Items.Count(g => g.Kind == "sleep" && g.Place == GarmentPlace.Hamper);
    }

    [Fact]
    public void The_late_afternoon_wash_leaves_out_the_last_pajama_of_who_goes_to_bed_before_it_dries()
    {
        Assert.Equal(1, LeftOut(17)); // seca às 23 h, a cama é às 21 h: o menos usado fica para a noite
        Assert.Equal(0, LeftOut(8)); // controle: de manhã seca antes da cama, lava os dois
        Assert.Equal(0, LeftOut(17, NoRewear)); // controle: sem o dado, lava os dois
    }

    /// <summary>O vigia que deita à tarde, antes do turno: com o sono, na hora de a roupa secar, um ponto acima da linha da cama, uma volta na rua basta para ele deitar antes. O último pijama fica fora da lavagem.</summary>
    [Fact]
    public void The_wash_leaves_out_the_last_pajama_of_who_may_go_to_bed_as_it_dries()
    {
        int LeftOutWith(double above, Action<JsonObject>? edit = null)
        {
            var run = Couple(body: false, 13, 275, edit);
            var marcos = run.World.Npcs.Single(n => n.Name == "Marcos");
            long Ready() => Now(run) + 6 * WorldMillis.PerHour; // o varal de um dia seco
            bool TurnToday() => marcos.CurrentAction != ActionType.Sleep && HomePlan.NextCommitment(run.World, marcos, Now(run))!.Value.Leave == Now(run) + 8 * WorldMillis.PerHour; // de pé, e sai às 21 h de hoje
            for (int day = 0; day < 14 && !(TurnToday() && Wardrobe.ReadyAt(run.World, marcos, Wardrobe.Rules(run.World)!, Now(run)) == Ready()); day++) Live(run, 1, _ => { });
            Assert.True(TurnToday());
            long ready = Ready();
            Assert.True(marcos.SetBuiltinNeedAtMs("sleep", 100, Now(run)));
            double fall = 100 - marcos.SleepNeed.ValueAtMs(ready);
            Assert.True(marcos.SetBuiltinNeedAtMs("sleep", Rhythm.Rules(run.World)!.Bed.NeverAbove + above + fall, Now(run)));
            PajamasInHamper(run, marcos, 0.8, 0.9);
            Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), marcos, "laundry", Now(run));
            Assert.All(marcos.Wardrobe!.Items.Where(g => g.Kind == "sleep" && g.Place == GarmentPlace.Drying), g => Assert.Equal(ready, g.ReadyMs));
            return marcos.Wardrobe!.Items.Count(g => g.Kind == "sleep" && g.Place == GarmentPlace.Hamper);
        }

        Assert.Equal(1, LeftOutWith(1));
        Assert.Equal(1, LeftOutWith(4)); // a caminhada longa do catálogo tira 5,5 pontos além da vigília: quatro acima da linha ainda pode ir à cama
        Assert.Equal(0, LeftOutWith(4, NoTiringWalk)); // controle: sem saída que canse, a folga é a do ritmo, e quatro pontos bastam para lavar os dois
    }

    private static void NoTiringWalk(JsonObject root)
    {
        var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        root["DayPlan"] = plan;
        foreach (var item in plan["pastimes"]!["items"]!.AsArray())
            if (item!["outing"]?["effects"] is JsonArray effects)
                foreach (var tires in effects.Where(e => (string)e!["need"]! == "sleep").ToList()) effects.Remove(tires);
    }

    [Fact]
    public void The_morning_wash_leaves_out_the_last_pajama_of_who_is_going_to_bed_now()
    {
        int LeftOutWith(double sleep)
        {
            var run = Couple(body: false, 8, 275);
            run.World.Careers!.RemoveJob(run.Rafael.Id.Value); // sem o turno das 9 h: nada o impede de deitar agora
            Assert.True(run.Rafael.SetBuiltinNeedAtMs("sleep", sleep, Now(run)));
            Assert.Equal(sleep < 50, Rhythm.WantsBed(run.World, run.Rafael, Now(run))); // a premissa: exausto e sem compromisso logo, quer a cama
            PajamasInHamper(run, run.Rafael, 0.8, 0.9);
            Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), run.Marina, "laundry", Now(run));
            return run.Rafael.Wardrobe!.Items.Count(g => g.Kind == "sleep" && g.Place == GarmentPlace.Hamper);
        }

        Assert.Equal(1, LeftOutWith(10)); // #607: voltou exausto e quer a cama já (o vigia da noite às 6:15): a lavagem deixa o menos usado
        Assert.Equal(0, LeftOutWith(95)); // controle: descansado, de manhã lava os dois
    }

    [Fact]
    public void With_the_wardrobe_taken_at_bedtime_the_person_waits_her_turn()
    {
        foreach (var taken in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275);
            var home = HomeLife.HomeOf(run.World, run.Rafael)!;
            var ctx = new TickContext(run.World, run.World.Rng, run.World.Scheduler);
            run.Rafael.SetCurrentActionAtMs(ActionType.Sleep, Now(run)); // indo deitar: quer o pijama, de roupa do dia
            Assert.True(Wardrobe.NeedsChange(run.World, run.Rafael, Now(run)));
            if (taken)
            {
                var catalog = run.World.ObjectCatalog!;
                var pieces = HomeFurniture.Of(home, catalog);
                int piece = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Spot is not null && catalog.Find(pieces[i].Id)?.Uses is { } uses && uses.Any(u => u.Id == "dress"));
                Assert.True(ObjectUsage.Begin(run.World, ctx, run.Marina, home.Id.Value, piece, "dress").IsSuccess); // o cônjuge no guarda-roupa
            }

            Assert.Equal(taken, Wardrobe.WaitsToDress(run.World, run.Rafael, Now(run)));
        }
    }

    [Fact]
    public void The_daytime_nap_on_the_sofa_keeps_the_day_clothes()
    {
        var run = Couple(body: false, 14, 275); // de tarde, descansado: o sono acima da linha da cama
        Assert.True(run.Rafael.SetBuiltinNeedAtMs("sleep", Rhythm.Rules(run.World)!.Bed.NeverAbove + 10, Now(run)));
        Assert.True((HomeLife.Value(run.World, run.Rafael, "sleep", Now(run)) ?? 0) >= Rhythm.Rules(run.World)!.Bed.NeverAbove);
        Assert.False(Rhythm.WantsBed(run.World, run.Rafael, Now(run)));
        Wardrobe.Dress(run.World, run.Rafael, Wardrobe.Rules(run.World)!, Now(run), "home");
        Assert.False(Wardrobe.NeedsChange(run.World, run.Rafael, Now(run))); // o cochilo não pede o pijama
        Assert.False(Wardrobe.WaitsToDress(run.World, run.Rafael, Now(run)));
    }

    internal sealed record LieDowns(int Bed, int BedDayClothes, int Naps, int NapsDayClothes);

    /// <summary>14 dias do sandbox: cada vez que alguém deita, se é a cama (o sono abaixo da linha <c>neverAbove</c> do ritmo) ou o cochilo, e se de roupa do dia (fora do pijama).</summary>
    internal static LieDowns Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        double never = Rhythm.Rules(run.World)!.Bed.NeverAbove;
        var prev = new Dictionary<long, ActionType?>();
        int bed = 0, bedDay = 0, naps = 0, napsDay = 0;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wr) continue;
                var before = prev.GetValueOrDefault(n.Id.Value);
                prev[n.Id.Value] = n.CurrentAction;
                if (n.CurrentAction != ActionType.Sleep || before == ActionType.Sleep) continue;
                bool day = wr.WornGarment?.Kind != "sleep";
                if ((HomeLife.Value(w, n, "sleep", now) ?? 100) < never) { bed++; if (day) bedDay++; }
                else { naps++; if (day) napsDay++; }
            }
        });
        return new LieDowns(bed, bedDay, naps, napsDay);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_fourteen_days_nobody_goes_to_bed_in_day_clothes_and_the_daytime_nap_keeps_them()
    {
        var runs = new[] { 275UL, 11UL, 280UL, 3UL, 438UL }.Select(seed => (Seed: seed, Now: Measure(seed), Before: Measure(seed, NoRewear))).ToList();
        string table = string.Join("; ", runs.Select(r => $"semente {r.Seed}: {r.Now} | sem rewearUpTo {r.Before}"));
        foreach (var (_, now, _) in runs)
        {
            Assert.True(now.Bed > 80, table);
            Assert.Equal(0, now.BedDayClothes); // na cama, sempre de pijama (na main: 35 nas três sementes); #961: a 3 é a do vigia que deita à tarde, antes do turno, com os dois pijamas no varal; a 438, a do vigia que caminhou à tarde (a conta dava 76 de sono às 19 h, ele chegava com 71)
        }

        Assert.True(runs.Sum(r => r.Before.BedDayClothes) > 0, table); // controle: sem o pijama do cesto, gente deita de roupa do dia (4/6/9 nas sementes 275/11/280)

        var coat = Coat359Tests.Measure(275UL, r => { Layers361Tests.NoLayers(r); SandboxFixtures.WithoutFoodKinds505(r); }); // #505 (AD-365): na agenda do Coat359 (sem a comida por tipo; com ela, 332 de 2793) // o Coat359 da semente 275 sozinha volta abaixo de 10% (na main 10,5%: a noite em que se deitava sem trocar de roupa)
        Assert.True(coat.Dirty < coat.CoatWorn / 10, $"semente 275: o agasalho vestido sujo de vez {coat.Dirty} de {coat.CoatWorn}");
    }
}
