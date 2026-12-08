using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#359: o único agasalho no frio. A peça de cima (<c>outer</c> no tipo do dado) não vai ao cesto a cada banho, a lavagem deixa de fora o último agasalho do dono quando ele vai sentir frio antes de
/// secar (lava num dia ameno, ou quando já está sujo de vez) e, no frio, o agasalho do cesto ainda se veste, sujo. Cada regra tem o braço de controle: sem a flag, o comportamento antigo volta.</summary>
public class Coat359Tests
{
    private static JsonObject Clothes() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();

    private static JsonObject ColdKind(JsonObject clothes) => clothes["kinds"]!.AsArray().Single(k => k!["id"]!.ToString() == "cold")!.AsObject();

    /// <summary>O controle: o mesmo dado sem a flag <c>outer</c> no agasalho.</summary>
    internal static void NoOuter(JsonObject root)
    {
        var clothes = Clothes();
        Assert.True(ColdKind(clothes).Remove("outer"));
        root["Clothes"] = clothes;
    }

    /// <summary>Um dia ameno para a roupa: a linha do frio bem abaixo de qualquer sensação do sandbox.</summary>
    private static void Mild(JsonObject root)
    {
        var clothes = Clothes();
        clothes["moments"]!["coldBelowC"] = -30;
        root["Clothes"] = clothes;
    }

    /// <summary>Põe o agasalho da pessoa em <paramref name="place"/> com a sujeira <paramref name="dirt"/> (fração de <c>cleanHours</c>); vestido, a pessoa o veste desde agora.</summary>
    private static Garment SetCoat(WorldState world, Npc npc, GarmentPlace place, double dirt, bool fresh = false)
    {
        var rules = Wardrobe.Rules(world)!;
        long now = world.CurrentDate.TotalMilliseconds;
        var state = npc.Wardrobe!;
        var coat = state.Items.Single(g => g.Kind == "cold");
        var other = state.Items.First(g => g.Kind == "home");
        long wornMs = (long)(dirt * rules.Find("cold")!.CleanHours * WorldMillis.PerHour);
        var items = state.Items.Select(g =>
            g.Id == coat.Id ? g with { Place = place, WornMs = wornMs, ReadyMs = 0 }
            : g.Place == GarmentPlace.Worn ? g with { Place = GarmentPlace.Closet } : g).ToList();
        int worn = place == GarmentPlace.Worn ? coat.Id : other.Id;
        if (place != GarmentPlace.Worn) items = items.Select(g => g.Id == other.Id ? g with { Place = GarmentPlace.Worn } : g).ToList();
        npc.SetWardrobe(state with { Items = items, Worn = worn, WornSinceMs = now, Fresh = fresh, Wet = false });
        return coat;
    }

    private static GarmentPlace CoatPlace(Npc npc) => npc.Wardrobe!.Items.Single(g => g.Kind == "cold").Place;

    private static void Laundry(Run run, Npc who) =>
        Wardrobe.OnUseDone(run.World, new TickContext(run.World, run.World.Rng, run.World.Scheduler), who, "laundry", run.World.CurrentDate.TotalMilliseconds);

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o corpo do jogador (Marina conduzida) segue as mesmas regras
    public void After_the_shower_the_coat_goes_back_to_the_wardrobe_and_without_the_flag_to_the_hamper(bool body)
    {
        foreach (var outer in new[] { true, false })
        {
            var run = Couple(body, 7, 275, outer ? null : NoOuter);
            var marina = run.Marina;
            Assert.Equal(body, marina.ControllerId is not null);
            SetCoat(run.World, marina, GarmentPlace.Worn, 0.3, fresh: true); // saiu do banho de agasalho, pouco usado (acima do 0,25 da regra do banho)
            Wardrobe.Dress(run.World, marina, Wardrobe.Rules(run.World)!, run.World.CurrentDate.TotalMilliseconds, "home");

            Assert.Equal("home", marina.Wardrobe!.WornGarment!.Kind);
            Assert.Equal(outer ? GarmentPlace.Closet : GarmentPlace.Hamper, CoatPlace(marina)); // o agasalho vai por cima: o banho não o suja
        }
    }

    [Fact]
    public void The_wash_leaves_out_the_last_coat_when_its_owner_will_be_cold_before_it_dries_and_washes_it_otherwise()
    {
        GarmentPlace AfterWash(Action<JsonObject>? edit, double dirt)
        {
            var run = Couple(body: false, 7, 275, edit);
            SetCoat(run.World, run.Rafael, GarmentPlace.Hamper, dirt);
            Laundry(run, run.Marina);
            return CoatPlace(run.Rafael);
        }

        var cold = Couple(body: false, 7, 275);
        Assert.True(Wardrobe.ApparentAt(cold.World, cold.Rafael.CurrentLocation) < Wardrobe.Rules(cold.World)!.Moments.ColdBelowC, "a manhã do teste precisa ser fria");

        Assert.Equal(GarmentPlace.Hamper, AfterWash(null, 0.7)); // frio: o último agasalho fica de fora da lavagem
        Assert.Equal(GarmentPlace.Drying, AfterWash(Mild, 0.7)); // dia ameno: lava
        Assert.Equal(GarmentPlace.Drying, AfterWash(null, 1.2)); // sujo de vez: lava assim mesmo
        Assert.Equal(GarmentPlace.Drying, AfterWash(NoOuter, 0.7)); // controle: sem a flag, lava o cesto inteiro como antes
    }

    [Fact]
    public void A_second_coat_on_hand_lets_the_dirty_one_be_washed_even_in_the_cold()
    {
        var run = Couple(body: false, 7, 275);
        SetCoat(run.World, run.Rafael, GarmentPlace.Hamper, 0.7);
        var state = run.Rafael.Wardrobe!;
        run.Rafael.SetWardrobe(state with { Items = [.. state.Items, new Garment(state.NextId, "cold", 100, 0, GarmentPlace.Closet)], NextId = state.NextId + 1 });
        Laundry(run, run.Marina);

        Assert.Contains(run.Rafael.Wardrobe!.Items, g => g.Kind == "cold" && g.Place == GarmentPlace.Drying); // há outro agasalho guardado: o sujo vai lavar
    }

    [Fact]
    public void In_the_cold_the_coat_in_the_hamper_is_still_worn_dirty_and_kept_and_without_the_flag_it_is_not()
    {
        foreach (var outer in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275, outer ? null : NoOuter);
            var (world, rafael) = (run.World, run.Rafael);
            var rules = Wardrobe.Rules(world)!;
            long now = world.CurrentDate.TotalMilliseconds;
            SetCoat(world, rafael, GarmentPlace.Hamper, 1.2); // o único agasalho, sujo, no cesto
            Assert.Equal(outer ? rules.Find("cold")!.WarmthC : 0, Wardrobe.BestWarmthC(world, rafael)); // a noite ao relento conta o agasalho do cesto

            Wardrobe.Dress(world, rafael, rules, now, "cold");
            if (!outer)
            {
                Assert.Equal("home", rafael.Wardrobe!.WornGarment!.Kind); // controle: o substituto do dado, o agasalho fica no cesto
                continue;
            }

            Assert.Equal("cold", rafael.Wardrobe!.WornGarment!.Kind);
            Assert.True(Wardrobe.Measure(world, rafael, "dirt", now) >= 100); // sujo: a sujeira cobra o que o dado já cobra
            Wardrobe.Sweat(world, rafael, now);
            Assert.Equal(HomeLife.BaseRate(rafael, HomeLife.Catalog(world)!.Find("hygiene")!) * rules.Effects.DirtyHygieneFactor, rafael.ExtraNeeds!["hygiene"].DecayRatePerHour, 6);
            Assert.Contains(MoodMechanic.Moments(world, rafael, now), m => m.Id == "dirty-clothes");

            Wardrobe.Dress(world, rafael, rules, now + 60_000, "cold");
            Assert.Equal("cold", rafael.Wardrobe!.WornGarment!.Kind); // no frio fica com ele: não troca o agasalho sujo pela roupa de casa
        }
    }

    internal sealed record Reach(int Samples, int OutOfReach, int CoatWorn, double MeanDirt, int Dirty, int Washes);

    /// <summary>14 dias do sandbox, a cada 10 min: das pessoas acordadas abaixo da linha do frio, com um agasalho só, quantas vezes ele está fora de alcance (secando no varal, ou no cesto quando o cesto
    /// não se veste); quantas vezes o vestem, a sujeira média dele vestido (e quantas vezes vestido sujo de vez) e quantas lavagens de agasalho.</summary>
    internal static Reach Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        bool outer = rules.Find("cold")!.Outer;
        int samples = 0, away = 0, worn = 0, dirty = 0;
        double dirt = 0;
        var washed = new HashSet<(long, int, long)>();
        long last = -1;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            foreach (var n in w.Npcs)
                foreach (var g in n.Wardrobe?.Items ?? [])
                    if (g.Kind == "cold" && g.Place == GarmentPlace.Drying && g.WornMs == 0) washed.Add((n.Id.Value, g.Id, g.ReadyMs));
            if (now / 600_000 == last) return;
            last = now / 600_000;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wr || n.CurrentAction == ActionType.Sleep) continue;
                if (Wardrobe.ApparentAt(w, n.CurrentLocation) is not { } feel || feel >= rules.Moments.ColdBelowC || wr.Items.Count(g => g.Kind == "cold") != 1) continue;
                samples++;
                var coat = wr.Items.Single(g => g.Kind == "cold");
                if (coat.Place == GarmentPlace.Drying && coat.ReadyMs > now || coat.Place == GarmentPlace.Hamper && !outer) away++;
                if (coat.Place == GarmentPlace.Worn && Wardrobe.Dirt(rules, wr, coat, now) is var d) { worn++; dirt += d; if (d >= 1) dirty++; }
            }
        });
        return new Reach(samples, away, worn, worn == 0 ? 0 : dirt / worn, dirty, washed.Count);
    }

    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275UL)]
    [InlineData(11UL)]
    [InlineData(280UL)]
    public void In_fourteen_cold_days_the_only_coat_is_rarely_out_of_reach_and_still_gets_washed(ulong seed)
    {
        var flag = Measure(seed);
        var control = Measure(seed, NoOuter);
        double share = flag.OutOfReach / (double)flag.Samples, before = control.OutOfReach / (double)control.Samples;

        Assert.True(flag.Samples > 2000 && control.Samples > 2000, $"pouco frio para medir ({flag.Samples}, {control.Samples})");
        Assert.True(share < 0.06 && share < before / 3, $"fora de alcance {share:P1} com a flag, {before:P1} sem");
        Assert.True(flag.CoatWorn > control.CoatWorn, $"o agasalho vestido {flag.CoatWorn} com a flag, {control.CoatWorn} sem");
        Assert.True(flag.Washes >= 4, $"só {flag.Washes} lavagens de agasalho em 14 dias"); // o agasalho ainda vai lavar (num dia ameno, ou sujo de vez)
        Assert.True(flag.MeanDirt < 0.8 && flag.Dirty < flag.CoatWorn / 3, $"o agasalho vestido com sujeira média {flag.MeanDirt:0.00}, sujo de vez {flag.Dirty} de {flag.CoatWorn}"); // a higiene não piora sem limite
    }
}
