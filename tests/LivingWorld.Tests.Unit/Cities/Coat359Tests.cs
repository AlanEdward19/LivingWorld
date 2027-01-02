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

    /// <summary>Na entrevista o agasalho fica no cabide da porta: o agasalho imundo não tira a chance. Controle: sem a bandeira, a mesma peça imunda é a roupa avaliada e tira.</summary>
    [Fact]
    public void The_filthy_coat_hangs_by_the_door_at_the_interview_and_without_the_flag_it_costs_the_chance()
    {
        foreach (var outer in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275, outer ? null : NoOuter);
            var (world, rafael) = (run.World, run.Rafael);
            var rules = Wardrobe.Rules(world)!;
            SetCoat(world, rafael, GarmentPlace.Worn, 1.2);
            rafael.SetWardrobe(rafael.Wardrobe! with { Items = [.. rafael.Wardrobe!.Items.Select(g => g with { Parts = null })] }); // só a sujeira: o estilo da roupa na entrevista (#1534) se mede no FashionTests
            double factor = Wardrobe.InterviewFactor(world, rafael, world.CurrentDate.TotalMilliseconds);
            Assert.Equal(outer ? 1 : 1 - rules.Effects.DirtyInterview, factor, 6);
        }
    }

    /// <summary>O controle da lavagem antes de deitar: o mesmo dado sem <c>laundry.outerOnDress</c>.</summary>
    private static void NoWashOnDress(JsonObject root)
    {
        var clothes = Clothes();
        Assert.True(clothes["laundry"]!.AsObject().Remove("outerOnDress"));
        root["Clothes"] = clothes;
    }

    /// <summary>Veste o pijama (a peça de dormir guardada) e devolve a fila de usos depois da regra da lavagem antes de deitar.</summary>
    private static IReadOnlyList<string> BedtimeQueue(Run run, Npc npc)
    {
        var state = npc.Wardrobe!;
        var pajamas = state.Items.First(g => g.Kind == "sleep" && g.Place != GarmentPlace.Hamper);
        npc.SetWardrobe(state with { Items = [.. state.Items.Select(g => g.Id == pajamas.Id ? g with { Place = GarmentPlace.Worn } : g.Place == GarmentPlace.Worn ? g with { Place = GarmentPlace.Closet } : g)], Worn = pajamas.Id });
        npc.SetUseQueue(null);
        Wardrobe.WashOuterNext(run.World, npc, Wardrobe.Rules(run.World)!, run.World.CurrentDate.TotalMilliseconds);
        return (npc.UseQueue ?? []).Select(q => q.Use).ToList();
    }

    [Fact]
    public void Going_to_bed_with_the_only_coat_dirty_in_the_hamper_washes_it_first_and_without_the_data_it_waits()
    {
        var rules = Wardrobe.Rules(Couple(body: false, 7, 275).World)!;
        IReadOnlyList<string> Queue(Action<JsonObject>? edit, double dirt, bool body = false, bool served = true)
        {
            var run = Couple(body, 7, 275, edit);
            var who = body ? run.Marina : run.Rafael;
            long now = run.World.CurrentDate.TotalMilliseconds;
            if (served) foreach (var n in new[] { run.Marina, run.Rafael }) HomePlan.NoteServed(run.World, n, "hunger", now); // #505: o café da casa já foi (às 7 h ele está para começar e a lavagem espera por ele, a regra da #316)
            Assert.Equal(!served, HomePlan.MealAtHand(run.World, who, now));
            SetCoat(run.World, who, GarmentPlace.Hamper, dirt);
            return BedtimeQueue(run, who);
        }

        Assert.Contains(Queue(null, rules.OuterWashAnywayAt + 0.1)[0], rules.Laundry.Loads.Keys); // imundo: a lavagem entra na frente da fila, antes da cama
        Assert.Contains(Queue(null, rules.OuterWashAnywayAt + 0.1, body: true)[0], rules.Laundry.Loads.Keys); // o corpo do jogador livre, igual
        Assert.Empty(Queue(null, rules.OuterWashAt - 0.3)); // ainda limpo: não lava por ele
        Assert.Empty(Queue(NoWashOnDress, rules.OuterWashAnywayAt + 0.1)); // controle: sem o dado, espera o cesto encher
        Assert.Empty(Queue(NoOuter, rules.OuterWashAnywayAt + 0.1)); // controle: sem a peça de cima
        Assert.Empty(Queue(null, rules.OuterWashAnywayAt + 0.1, served: false)); // #505: com o café da casa para começar, a lavagem espera por ele (a regra da #316 também na fila de antes da cama)
    }

    [Fact]
    public void The_day_plan_washes_for_the_dirty_coat_only_when_it_dries_before_its_owner_needs_it()
    {
        int Due(Action<JsonObject>? edit, double dirt)
        {
            var run = Couple(body: false, 7, 275, edit);
            SetCoat(run.World, run.Marina, GarmentPlace.Closet, 0); // só o agasalho dele em jogo
            SetCoat(run.World, run.Rafael, GarmentPlace.Hamper, dirt);
            return Wardrobe.OuterDue(run.World, run.Marina, run.World.CurrentDate.TotalMilliseconds);
        }

        Assert.Equal(1, Due(Mild, 0.95)); // dia ameno: a casa lava pelo agasalho sem esperar o cesto encher (a cláusula outerDue do plano)
        Assert.Equal(0, Due(null, 0.95)); // a manhã fria do dono: não seca antes de ele precisar, espera a janela
        Assert.Equal(0, Due(Mild, 0.5)); // ainda limpo
        Assert.Equal(0, Due(root => { Mild(root); ColdKind((JsonObject)root["Clothes"]!).Remove("outer"); }, 0.95)); // controle: sem a peça de cima
        Assert.Contains(HomePlan.Of(Couple(body: false, 7, 275).World)!.Pastimes!.Items, i => i.Kind == "laundry" && i.When.Any(c => c.Kind == "outerDue"));
    }

    [Fact]
    public void The_dirty_coat_goes_into_a_full_load_first_and_without_the_flag_waits_its_turn()
    {
        GarmentPlace AfterFullLoad(Action<JsonObject> edit)
        {
            var run = Couple(body: false, 7, 275, edit);
            var (first, owner) = run.Marina.Id.Value < run.Rafael.Id.Value ? (run.Marina, run.Rafael) : (run.Rafael, run.Marina);
            SetCoat(run.World, owner, GarmentPlace.Hamper, 1.2);
            var mine = first.Wardrobe!;
            var filler = Enumerable.Range(0, 20).Select(i => new Garment(mine.NextId + i, "home", 100, 3_600_000, GarmentPlace.Hamper)).ToList();
            first.SetWardrobe(mine with { Items = [.. mine.Items, .. filler], NextId = mine.NextId + filler.Count }); // o cesto de quem vem antes cheio: mais que uma máquina
            Laundry(run, first);
            return CoatPlace(owner);
        }

        Assert.Equal(GarmentPlace.Drying, AfterFullLoad(Mild)); // é por ele que a lavagem começou
        Assert.Equal(GarmentPlace.Hamper, AfterFullLoad(root => { Mild(root); ColdKind((JsonObject)root["Clothes"]!).Remove("outer"); })); // controle: a ordem do cesto, ele fica
    }

    /// <summary>#341: a casa sem abrigo (<c>indoorC</c> 0) nas duas pontas: a medida da #359 conta como frio a hora em casa com frio lá fora; com o abrigo na roupa de dentro (a casa amena não pede o agasalho)
    /// sobrava só a rua (vestido em 14% das horas de frio, contra 38%, e lavado de 2 a 6 vezes em 14 dias em vez de 10 a 13, por sujar menos: sujeira média até 0,34 nas duas).</summary>
    private static void NoShelter(JsonObject root) => root["Clothes"]!["moments"]!["indoorC"] = 0;

    internal sealed record Reach(int Samples, int OutOfReach, int Rained, int CoatWorn, double MeanDirt, int Dirty, int Washes);

    /// <summary>14 dias do sandbox, a cada 10 min: das pessoas acordadas abaixo da linha do frio, com um agasalho só, quantas vezes ele está fora de alcance (secando no varal, ou no cesto quando o cesto
    /// não se veste); quantas vezes o vestem, a sujeira média dele vestido (e quantas vezes vestido sujo de vez) e quantas lavagens de agasalho.</summary>
    internal static Reach Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        bool outer = rules.Find("cold")!.Outer;
        int samples = 0, away = 0, rained = 0, worn = 0, dirty = 0;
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
                if (coat.Place == GarmentPlace.Drying && coat.ReadyMs > now && coat.WornMs > 0) rained++; // molhado da chuva, não lavado
                if (coat.Place == GarmentPlace.Worn && Wardrobe.Dirt(rules, wr, coat, now) is var d) { worn++; dirt += d; if (d >= 1) dirty++; }
            }
        });
        return new Reach(samples, away, rained, worn, worn == 0 ? 0 : dirt / worn, dirty, washed.Count);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_fourteen_cold_days_the_only_coat_is_rarely_out_of_reach_and_still_gets_washed()
    {
        int dirty = 0, coatWorn = 0;
        double wornGain = 0;
        var seeds = new[] { 275UL, 11UL, 280UL, 5UL, 99UL };
        foreach (var seed in seeds)
        {
            // #389: no mundo atual (com a #387); a lavagem da peça que vai faltar lava o único agasalho da Dona Lúcia (a 275 dava sujeira média 0,84 nela sem a #389)
            var flag = Measure(seed, r => { Layers361Tests.NoLayers(r); NoShelter(r); }); // #361: as regras do #359 medidas sozinhas, com uma peça por vez (com camadas o agasalho também sai de casa e volta molhado; Layers361Tests mede isso)
            var control = Measure(seed, r => { NoOuter(r); NoShelter(r); });
            double share = flag.OutOfReach / (double)flag.Samples, before = control.OutOfReach / (double)control.Samples;
            if (seed is 275 or 11 or 280) { dirty += flag.Dirty; coatWorn += flag.CoatWorn; } // só estas três na conta da sujeira: as outras, limpas, folgariam o limite

            Assert.True(flag.Samples > 2000 && control.Samples > 2000, $"pouco frio para medir ({flag.Samples}, {control.Samples})");
            // #607: contra o controle conta só o que a regra decide, a peça no varal da lavagem ou parada no cesto; a chuva molha o agasalho nos dois braços (na 11, com a flag, os 76 fora de alcance são todos de chuva).
            // Antes a razão levava a chuva junto e passava por pouco (2,7% contra 8,6%, teto de 1/3); sem ela, 0,0% contra 4,1% na 11 e 2,3% contra 22,6% na 275, teto de 1/5. Em 12 sementes a pior razão é 0,10
            double washed = (flag.OutOfReach - flag.Rained) / (double)flag.Samples, washedBefore = (control.OutOfReach - control.Rained) / (double)control.Samples;
            Assert.True(share < 0.06 && share < before && washed < washedBefore / 5, $"fora de alcance {share:P1} com a flag, {before:P1} sem; pela lavagem {washed:P1} contra {washedBefore:P1} (semente {seed})");
            // #368: a parte do frio acordado com ele vestido (as duas corridas têm amostras diferentes: na 280 a diferença de amostras, 93, passa a diferença de vestido, 16)
            double worn = flag.CoatWorn / (double)flag.Samples, wornBefore = control.CoatWorn / (double)control.Samples;
            wornGain += (worn - wornBefore) / seeds.Length;
            Assert.True(flag.Washes >= 4, $"só {flag.Washes} lavagens de agasalho em 14 dias (semente {seed})"); // o agasalho ainda vai lavar (num dia ameno, ou sujo de vez)
            Assert.True(flag.MeanDirt < 0.6, $"o agasalho vestido com sujeira média {flag.MeanDirt:0.00} (semente {seed})"); // a higiene não piora sem limite
        }

        // #380: a parte vestida é a média das cinco sementes, com piso de 2 pontos (antes: mais que zero em cada uma das três, isoladas da comida por tipo da #505; a 280 passava por 0,5). A hora de deitar e
        // de lavar oscila com a agenda: em 16 sementes o ganho é sempre positivo, de 0,4 a 12,2 pontos (média 5,6, desvio 2,8); nestas cinco, 5,9
        Assert.True(wornGain >= 0.02, $"o agasalho vestido só {100 * wornGain:0.0} pontos a mais do frio com a flag, na média das {seeds.Length} sementes");

        // #371: vestido sujo de vez, as três sementes juntas (#380: soma de sementes com margem medida). Uma só oscila com a noite em que a pessoa deita sem trocar de roupa: o pijama
        // (outerOnDress) é o que põe o agasalho sujo para lavar antes de deitar, e na 275 o dia 5 passou a ser uma dessas noites
        // (juntas: 273 de 5287, 5,2%; antes da #371, 183 de 5068, 3,6%; a 275 sozinha 10,5%)
        Assert.True(dirty < coatWorn / 10, $"o agasalho vestido sujo de vez {dirty} de {coatWorn} nas três sementes");
    }
}
