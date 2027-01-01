using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#361: a roupa em camadas. O agasalho (o tipo <c>outer</c> do frio) vai POR CIMA da roupa do momento: posto na porta no frio (agora ou antes da volta), pendurado ao entrar em casa amena,
/// molhado primeiro pela chuva; o calor das camadas soma e cada peça suja pelo próprio tempo. Cada regra tem o braço de controle: sem o bloco <c>layers</c> no dado, uma peça por vez (#316/#359).</summary>
public class Layers361Tests
{
    private static JsonObject Clothes() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();

    /// <summary>O controle: o mesmo dado sem o bloco <c>layers</c> (o uso <c>overUse</c> fica e não faz nada).</summary>
    internal static void NoLayers(JsonObject root)
    {
        var clothes = Clothes();
        Assert.True(clothes.Remove("layers"));
        root["Clothes"] = clothes;
    }

    private static Action<JsonObject> Edit(Action<JsonObject> change, bool layers = true) => root =>
    {
        var clothes = Clothes();
        if (!layers) Assert.True(clothes.Remove("layers"));
        change(clothes);
        root["Clothes"] = clothes;
    };

    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>Veste a roupa <paramref name="kind"/> por baixo (guardada, limpa) e, com <paramref name="coatDirt"/>, o agasalho por cima com essa sujeira (fração de <c>cleanHours</c>).</summary>
    private static void Wear(Run run, Npc npc, string kind, double? coatDirt = null)
    {
        var rules = Wardrobe.Rules(run.World)!;
        long now = Now(run);
        var state = npc.Wardrobe!;
        var under = state.Items.First(g => g.Kind == kind && g.Place != GarmentPlace.Worn);
        var coat = state.Items.Single(g => g.Kind == "cold");
        long coatMs = (long)((coatDirt ?? 0) * rules.Find("cold")!.CleanHours * WorldMillis.PerHour);
        var items = state.Items.Select(g =>
            g.Id == under.Id ? g with { Place = GarmentPlace.Worn, WornMs = 0, ReadyMs = 0 }
            : g.Id == coat.Id ? g with { Place = coatDirt is null ? GarmentPlace.Closet : GarmentPlace.Worn, WornMs = coatMs, ReadyMs = 0 }
            : g.Place == GarmentPlace.Worn ? g with { Place = GarmentPlace.Closet } : g).ToList();
        npc.SetWardrobe(state with { Items = items, Worn = under.Id, WornSinceMs = now, Over = coatDirt is null ? null : coat.Id, OverSinceMs = coatDirt is null ? 0 : now, Fresh = false, Wet = false });
    }

    [Fact]
    public void Leaving_for_the_shift_on_a_cold_morning_puts_the_coat_over_the_work_clothes_and_without_layers_it_does_not()
    {
        foreach (var layers in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275, layers ? null : NoLayers);
            var rafael = run.Rafael;
            Assert.True(CriticalNeeds.AtHomeNow(run.World, rafael), "Rafael começa em casa");
            Assert.True(Wardrobe.ApparentAt(run.World, rafael.CurrentLocation) < Wardrobe.Rules(run.World)!.Moments.ColdBelowC, "a manhã do teste precisa ser fria");
            Wear(run, rafael, "work");
            Wardrobe.Door(run.World, rafael, Now(run), Now(run) + 10 * WorldMillis.PerHour, offMap: true);

            var state = rafael.Wardrobe!;
            Assert.Equal("work", state.WornGarment!.Kind); // a roupa do turno fica por baixo
            if (!layers) { Assert.Null(state.Over); continue; } // controle: uma peça por vez, sai sem agasalho
            Assert.Equal("cold", state.OverGarment!.Kind);
            Assert.Equal(GarmentPlace.Worn, state.OverGarment.Place);
            Assert.Equal(-1, state.OverSinceMs); // no empregador fica no cabide: não suja até a volta
        }
    }

    [Fact]
    public void A_mild_doorstep_leaves_the_coat_hanging_and_a_cold_evening_before_the_return_takes_it()
    {
        // ameno agora e pela curva do dia inteiro: a linha do frio bem abaixo de qualquer sensação do sandbox
        var mild = Couple(body: false, 7, 275, Edit(c => c["moments"]!["coldBelowC"] = -30));
        Wear(mild, mild.Rafael, "work");
        Wardrobe.Door(mild.World, mild.Rafael, Now(mild), Now(mild) + 10 * WorldMillis.PerHour, offMap: true);
        Assert.Null(mild.Rafael.Wardrobe!.Over);

        // à tarde a soleira fica acima da linha, mas a volta cai na noite fria: a previsão do dia leva o agasalho; sem a volta marcada além do lookAheadHours, não
        var run = Couple(body: false, 13, 275);
        var who = run.World.Npcs.First(n => n.Wardrobe is not null && n.AgeYears(run.World.CurrentDate) >= 16 && CriticalNeeds.AtHomeNow(run.World, n));
        var door = PlayerGround.DoorOf(HomeLife.HomeOf(run.World, who)!)!.Value.Doorstep;
        double feel = Wardrobe.ApparentAt(run.World, door)!.Value;
        foreach (var back in new[] { 12, 0 })
        {
            var evening = Couple(body: false, 13, 275, Edit(c => c["moments"]!["coldBelowC"] = feel - 1));
            var same = evening.World.FindNpc(who.Id)!;
            Wear(evening, same, "out");
            Wardrobe.Door(evening.World, same, Now(evening), back == 0 ? -1 : Now(evening) + back * WorldMillis.PerHour);
            Assert.Equal(back == 0 ? null : "cold", same.Wardrobe!.OverGarment?.Kind);
        }
    }

    [Fact]
    public void The_warmth_of_the_layers_adds_up_and_without_layers_the_best_garment_counts()
    {
        foreach (var layers in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275, Edit(c => { c["kinds"]!.AsArray().Single(k => k!["id"]!.ToString() == "work")!["warmthC"] = 2; c["moments"]!["coldBelowC"] = 35; }, layers)); // a linha do frio alta: dentro de casa também se sente
            var rules = Wardrobe.Rules(run.World)!;
            Assert.Equal(layers ? 2 + rules.Find("cold")!.WarmthC : rules.Find("cold")!.WarmthC, Wardrobe.BestWarmthC(run.World, run.Rafael)); // a noite ao relento: as duas camadas somam
            if (!layers) continue;

            Wear(run, run.Rafael, "work", coatDirt: 0);
            double layered = Wardrobe.Measure(run.World, run.Rafael, "chill", Now(run))!.Value;
            Wear(run, run.Rafael, "work");
            double single = Wardrobe.Measure(run.World, run.Rafael, "chill", Now(run))!.Value;
            Assert.True(single > layered, $"o agasalho por cima não esquentou ({single} → {layered})");
            Assert.True(layered == 0 || single - layered == rules.Find("cold")!.WarmthC, $"o frio caiu {single - layered}, não o calor do agasalho");
        }
    }

    [Fact]
    public void Each_layer_gets_dirty_by_its_own_time_and_the_coat_hung_at_work_does_not()
    {
        var run = Couple(body: false, 7, 275);
        var rules = Wardrobe.Rules(run.World)!;
        var rafael = run.Rafael;
        Wear(run, rafael, "work", coatDirt: 0);
        long later = Now(run) + 3 * WorldMillis.PerHour;
        var state = rafael.Wardrobe!;
        Assert.Equal(3 / rules.Find("work")!.CleanHours, Wardrobe.Dirt(rules, state, state.WornGarment!, later), 6);
        Assert.Equal(3 / rules.Find("cold")!.CleanHours, Wardrobe.Dirt(rules, state, state.OverGarment!, later), 6); // o agasalho suja devagar (cleanHours dele)

        Wardrobe.Door(run.World, rafael, Now(run), Now(run) + 10 * WorldMillis.PerHour, offMap: true); // sai para o empregador: o agasalho fica no cabide de lá
        state = rafael.Wardrobe!;
        Assert.Equal(0, Wardrobe.Dirt(rules, state, state.OverGarment!, later), 6);
        Assert.True(Wardrobe.Dirt(rules, state, state.WornGarment!, later) > 0); // a roupa de baixo segue no corpo
    }

    [Fact]
    public void Coming_home_in_the_rain_the_coat_gets_wet_first_and_the_clothes_beneath_stay_dry_and_without_layers_they_get_wet()
    {
        foreach (var layers in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275, layers ? null : NoLayers);
            foreach (var r in run.World.Weather!.Regions) { r.Kind = Precipitation.Rain; r.PrecipTenths = 200; }
            Wear(run, run.Rafael, "work", coatDirt: layers ? 0.2 : null);
            Wardrobe.CameHome(run.World, run.Rafael);

            var state = run.Rafael.Wardrobe!;
            Assert.Equal(!layers, state.Wet); // sem camadas a roupa do corpo molha e pede troca
            if (!layers) continue;
            Assert.Null(state.Over);
            Assert.Equal(GarmentPlace.Drying, state.Items.Single(g => g.Kind == "cold").Place); // o agasalho molhado vai secar
            Assert.Equal("work", state.WornGarment!.Kind);
        }
    }

    /// <summary>Dona Lúcia (aposentada, sem turno a esperar) em casa, à toa: o braço da casa amena sem saída marcada (#376: quem sai para o turno no frio dentro de <c>shiftLeadMin</c> não pendura).</summary>
    private static Npc LuciaAtHome(Run run)
    {
        var lucia = run.World.Npcs.Single(n => n.Name == "Dona Lúcia");
        var home = run.World.FindHousehold(lucia.Household!.Value)!;
        lucia.SetCurrentActionAtMs(ActionType.Idle, Now(run));
        if (lucia.CurrentLocation != home.Location) lucia.MoveTo(home.Location, 0);
        Assert.True(CriticalNeeds.AtHomeNow(run.World, lucia), "Dona Lúcia em casa");
        Assert.Null(HomePlan.NextCommitment(run.World, lucia, Now(run))); // sem turno: nada a esperar
        return lucia;
    }

    [Fact]
    public void At_home_the_coat_hangs_by_the_door_when_the_house_is_mild_and_goes_on_when_it_is_cold_inside()
    {
        var warm = Couple(body: false, 7, 275, Edit(c => c["moments"]!["indoorC"] = 30)); // a casa abriga muito: dentro está ameno
        var lucia = LuciaAtHome(warm);
        Wear(warm, lucia, "home", coatDirt: 0.1);
        Wardrobe.AtHome(warm.World, lucia, Now(warm));
        Assert.Null(lucia.Wardrobe!.Over);
        Assert.Equal(GarmentPlace.Closet, lucia.Wardrobe!.Items.Single(g => g.Kind == "cold").Place); // pendurado na porta

        foreach (var layers in new[] { true, false })
        {
            var cold = Couple(body: false, 7, 275, Edit(c => c["moments"]!["indoorC"] = 0, layers)); // a casa não abriga: dentro faz o frio da manhã
            Wear(cold, cold.Rafael, "home");
            Wardrobe.AtHome(cold.World, cold.Rafael, Now(cold));
            Assert.Equal(layers ? "cold" : null, cold.Rafael.Wardrobe!.OverGarment?.Kind); // controle: sem camadas nada vai por cima
            Assert.Equal("home", cold.Rafael.Wardrobe!.WornGarment!.Kind);
        }
    }

    /// <summary>#357 (AD-307): quem já saiu para o turno (a porta pôs o agasalho) e ainda dá o último passo dentro de casa não o pendura na casa amena: antes ia ao posto na rua sem ele (semente 279, o
    /// comerciante: 48 amostras no frio sem agasalho no posto em 14 dias). #376: à toa, esperando a hora de sair para o turno (dentro de <c>shiftLeadMin</c>) com a manhã fria lá fora, também fica (a
    /// espera conta como frio previsto). Controle: à toa sem turno a esperar (Dona Lúcia), o mesmo agasalho vai para a porta.</summary>
    [Fact]
    public void Who_is_already_leaving_for_the_shift_keeps_the_coat_the_door_put_on()
    {
        foreach (var action in new[] { ActionType.Work, ActionType.Travel, ActionType.Idle })
        {
            var run = Couple(body: false, 7, 275, Edit(c => c["moments"]!["indoorC"] = 30)); // a casa abriga muito: dentro está ameno
            var next = HomePlan.NextCommitment(run.World, run.Rafael, Now(run));
            Assert.True(next is { } c && c.Leave - Now(run) <= Wardrobe.Rules(run.World)!.Moments.ShiftLeadMin * 60_000L, "Rafael sai para o turno dentro da janela de se vestir para ele");
            Wear(run, run.Rafael, "work", coatDirt: 0.1);
            run.Rafael.SetCurrentActionAtMs(action, Now(run));
            Wardrobe.AtHome(run.World, run.Rafael, Now(run));
            Assert.Equal("cold", run.Rafael.Wardrobe!.OverGarment?.Kind);
        }

        var idle = Couple(body: false, 7, 275, Edit(c => c["moments"]!["indoorC"] = 30));
        var lucia = LuciaAtHome(idle);
        Wear(idle, lucia, "work", coatDirt: 0.1);
        Wardrobe.AtHome(idle.World, lucia, Now(idle));
        Assert.Null(lucia.Wardrobe!.OverGarment?.Kind); // sem saída à vista, a casa amena pendura o agasalho
    }

    [Fact]
    public void The_pajamas_hang_the_coat_and_the_interview_reads_the_clothes_beneath_it()
    {
        var run = Couple(body: false, 7, 275);
        var rules = Wardrobe.Rules(run.World)!;
        Wear(run, run.Rafael, "home", coatDirt: 0.1);
        Wardrobe.Dress(run.World, run.Rafael, rules, Now(run), "sleep");
        Assert.Equal("sleep", run.Rafael.Wardrobe!.WornGarment!.Kind);
        Assert.Null(run.Rafael.Wardrobe!.Over); // de pijama o agasalho fica pendurado

        Wear(run, run.Rafael, "work", coatDirt: 0);
        var state = run.Rafael.Wardrobe!;
        var dirty = state.Items.Select(g => g.Id == state.Worn ? g with { WornMs = (long)(2 * rules.Find("work")!.CleanHours * WorldMillis.PerHour), Parts = null } : g).ToList();
        run.Rafael.SetWardrobe(state with { Items = dirty });
        Assert.Equal(1 - rules.Effects.DirtyInterview, Wardrobe.InterviewFactor(run.World, run.Rafael, Now(run)), 6); // (Parts nulo: o estilo da roupa se mede no FashionTests, #1534) o agasalho limpo no cabide não esconde a roupa suja de baixo
    }

    [Fact]
    public void The_neighbor_leaving_for_a_visit_on_a_cold_morning_puts_the_coat_on_at_the_door_and_without_layers_does_not()
    {
        foreach (var layers in new[] { true, false })
        {
            var run = Couple(body: false, 7, 275, root => { SmallRealisms289Tests.OldVisits(root); if (!layers) NoLayers(root); }); // #289: a visita da manhã fria é do costume de antes (hoje só 2 h depois de levantar); o teste é sobre o agasalho
            var world = run.World;
            var lucia = world.Npcs.Single(n => n.Name == "Dona Lúcia");
            var home = world.FindHousehold(lucia.Household!.Value)!;
            lucia.SetCurrentActionAtMs(ActionType.Idle, Now(run));
            if (lucia.CurrentLocation != home.Location) lucia.MoveTo(home.Location, 0);
            Wear(run, lucia, "home");
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            bool left = false;
            for (int i = 0; i < 6000 && !left; i++)
            {
                lucia.SetSocial(45, world.CurrentDate.TotalHours);
                run.Clock.Tick(world, 500);
                left = Visits.TryDecide(world, ctx, lucia);
            }

            Assert.True(left, "Dona Lúcia precisa sair para a visita");
            Assert.True(Wardrobe.ApparentAt(world, lucia.CurrentLocation) < Wardrobe.Rules(world)!.Moments.ColdBelowC, "a soleira precisa estar fria");
            Assert.Equal(layers ? "cold" : null, lucia.Wardrobe!.OverGarment?.Kind); // #360: antes a porta a via já na soleira (fora de casa) e o agasalho ficava no armário
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o corpo do jogador (Marina conduzida): o mesmo uso do guarda-roupa
    public void The_wardrobe_use_puts_the_coat_on_and_takes_it_off_and_without_layers_does_nothing(bool body)
    {
        foreach (var layers in new[] { true, false })
        {
            var run = Couple(body, 7, 275, layers ? null : NoLayers);
            var marina = run.Marina;
            var rules = Wardrobe.Rules(run.World)!;
            var ctx = new TickContext(run.World, run.World.Rng, run.World.Scheduler);
            Wear(run, marina, "home");
            Wardrobe.OnUseDone(run.World, ctx, marina, rules.OverUse!, Now(run));
            Assert.Equal(layers ? "cold" : null, marina.Wardrobe!.OverGarment?.Kind);
            Assert.Equal("home", marina.Wardrobe!.WornGarment!.Kind);
            Wardrobe.OnUseDone(run.World, ctx, marina, rules.OverUse!, Now(run) + 60_000);
            Assert.Null(marina.Wardrobe!.Over);
        }
    }

    [Fact]
    public void The_client_sees_the_coat_over_the_outfit_and_the_contract_only_adds_a_field()
    {
        var run = Couple(body: false, 7, 275);
        Wear(run, run.Rafael, "work");
        var plain = Wardrobe.View(run.World, run.Rafael, Now(run))!;
        Assert.Null(plain.Outer);
        Assert.DoesNotContain("outer", JsonSerializer.Serialize(plain, new JsonSerializerOptions(JsonSerializerDefaults.Web))); // sem agasalho, o mesmo contrato de antes

        Wear(run, run.Rafael, "work", coatDirt: 0.5);
        var layered = Wardrobe.View(run.World, run.Rafael, Now(run))!;
        Assert.Equal("work", layered.Kind);
        Assert.Equal("cold", layered.Outer!.Kind);
        Assert.Equal(Wardrobe.Rules(run.World)!.Find("cold")!.Color, layered.Outer.Color);
        Assert.Equal(50, layered.Outer.Dirt);
        var json = JsonNode.Parse(JsonSerializer.Serialize(layered, new JsonSerializerOptions(JsonSerializerDefaults.Web)))!;
        Assert.Equal("cold", json["outer"]!["kind"]!.ToString());
        Assert.Equal("work", json["kind"]!.ToString());
    }

    internal sealed record Cold(int Away, int AwayBare, int Post, int PostCold, int Needed, int NeededOut, int NeededOutAway, Coat359Tests.Reach Reach);

    /// <summary>14 dias do sandbox, a cada 10 min, acordados no mapa: fora de casa com frio (a sensação, mais o abrigo de um prédio, abaixo de <c>coldBelowC</c>), quantas vezes sem agasalho; no posto do
    /// bairro, quantas vezes com frio no corpo (<c>chill</c>); com frio onde estão e um agasalho só, quantas vezes ele está fora de alcance (secando ou, sem a peça de cima no dado, no cesto); e as medidas do #359.</summary>
    internal static Cold Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        int away = 0, bare = 0, post = 0, postCold = 0, needed = 0, neededOut = 0, neededOutAway = 0;
        long last = -1;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (now / 600_000 == last) return;
            last = now / 600_000;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wr || n.CurrentAction == ActionType.Sleep || CareerWork.IsAway(w, n)) continue;
                if (w.Careers?.JobOf(n.Id.Value) is { ArriveMs: > 0, ReturnMs: 0 } job && job.WorkEndMs > now)
                {
                    post++;
                    if (Wardrobe.Measure(w, n, "chill", now) > 0) postCold++;
                }

                if (Wardrobe.ApparentAt(w, n.CurrentLocation) is not { } feel) continue;
                var inside = PlayerGround.InsideBuilding(w, n);
                if (feel + (inside is null ? 0 : rules.Moments.IndoorC) >= rules.Moments.ColdBelowC) continue; // onde está não faz frio (a casa abriga)
                bool coat = wr.Items.Any(g => g.Place == GarmentPlace.Worn && rules.Find(g.Kind)?.Outer == true);
                bool outside = HomeLife.HomeOf(w, n) is not { } home || inside != home.Id.Value;
                if (outside) { away++; if (!coat) bare++; }
                if (wr.Items.Count(g => g.Kind == "cold") != 1) continue;
                needed++;
                var only = wr.Items.Single(g => g.Kind == "cold");
                if (only.Place == GarmentPlace.Drying && only.ReadyMs > now || only.Place == GarmentPlace.Hamper && !rules.Find("cold")!.Outer) { neededOut++; if (outside) neededOutAway++; }
            }
        });
        return new Cold(away, bare, post, postCold, needed, neededOut, neededOutAway, Coat359Tests.Measure(seed, edit));
    }

    /// <summary>As três sementes juntas (#386: com o mercado coberto, as horas de Seu Joaquim no posto saíram do "fora de casa no frio" e do "frio onde está": cada semente sozinha tem 110 a 212 amostras
    /// fora, e o agasalho fora de alcance 6, 28 e 43 em 337, 358 e 814; as amostras e a razão do agasalho valem somadas, com os limites de antes; o resto segue por semente).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_fourteen_cold_days_who_goes_out_in_the_cold_wears_the_coat_and_the_post_is_no_longer_cold()
    {
        int away = 0, controlAway = 0, needed = 0, neededOut = 0;
        // #409: mais uma semente (a 5): sem a hora de espera no posto antes do turno, as três somam 297 no frio fora de casa, e o mínimo para medir é 300
        foreach (var seed in new[] { 275UL, 11UL, 280UL, 5UL })
        {
            // #369 (AD-315): sem o carinho na hora de deitar, que muda a agenda da noite (a medida é o agasalho; com ele, 275 sai com o único agasalho secando)
            var layers = Measure(seed, root => BedCuddle369Tests.WithoutBedtime(root));
            var control = Measure(seed, root => { BedCuddle369Tests.WithoutBedtime(root); NoLayers(root); });
            var open = Measure(seed, root => { BedCuddle369Tests.WithoutBedtime(root); NoLayers(root); MarketPlace386Tests.MarketAsField(root); }); // #386: o posto do mercado é o piso; sem camadas e com o mercado como lavoura, o posto ao ar livre do dado antigo
            (away, controlAway, needed, neededOut) = (away + layers.Away, controlAway + control.Away, needed + layers.Needed, neededOut + layers.NeededOut);
            double bare = layers.AwayBare / (double)layers.Away, before = control.AwayBare / (double)control.Away;
            double post = layers.PostCold / (double)layers.Post, postBefore = open.PostCold / (double)open.Post;

            Assert.True(layers.Away > 50 && control.Away > 50 && layers.Post > 300, $"{seed}: pouco frio fora de casa para medir ({layers.Away}, {control.Away}, posto {layers.Post})");
            Assert.True(bare < 0.25 && bare < before / 3, $"{seed}: fora de casa no frio sem agasalho {bare:P1} com camadas, {before:P1} sem");
            Assert.True(post < 0.1 && post < postBefore / 5, $"{seed}: frio no posto {post:P1} com camadas, {postBefore:P1} sem");
            Assert.True(layers.NeededOutAway == 0, $"{seed}: fora de casa no frio com o único agasalho secando: {layers.NeededOutAway} de {layers.NeededOut}"); // #357: o que sobra é em casa (o agasalho seca da chuva enquanto o dono está lá); ninguém sai sem ele
            var (r, c) = (layers.Reach, control.Reach);
            Assert.True(r.Washes >= 4, $"{seed}: lavagens de agasalho {r.Washes} com camadas, {c.Washes} sem"); // o agasalho ainda vai lavar (a régua do #359); menos que sem camadas: pendurado em casa, só suja na rua
            Assert.True(r.MeanDirt < 0.6 && r.Dirty < r.CoatWorn / 10, $"{seed}: o agasalho vestido com sujeira média {r.MeanDirt:0.00}, sujo de vez {r.Dirty} de {r.CoatWorn}"); // usado mais, não fica imundo
        }

        Assert.True(away > 300 && controlAway > 300, $"pouco frio fora de casa para medir ({away}, {controlAway})");
        Assert.True(neededOut / (double)needed < 0.06, $"o agasalho fora de alcance com frio onde a pessoa está {neededOut} de {needed}");
    }
}
