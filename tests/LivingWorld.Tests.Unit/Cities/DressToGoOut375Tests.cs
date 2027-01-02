using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#375/#376 (AD-310): vestir-se para sair. Na porta, quem está de pijama (o tipo <c>indoors</c> no dado) troca pela roupa do motivo da saída e, no frio, põe o agasalho por cima; sem roupa
/// limpa, a do cesto antes do pijama; a porta vale como acordado (a decisão a chama no passo em que a pessoa larga o sono). A espera pelo turno no frio e o posto ao ar livre (o chão em volta da
/// lavoura) contam como frio previsto; o posto coberto abriga as horas do turno (só o caminho e a volta são na rua).
/// Mesma regra para NPC e o corpo do jogador no livre-arbítrio. Controles: sem a flag, sai de pijama; dia ameno, sem agasalho; posto coberto, sem agasalho.</summary>
public class DressToGoOut375Tests
{
    private static JsonObject Clothes() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "clothes.json")))!["Clothes"]!.DeepClone().AsObject();

    private static JsonObject Careers() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "careers.json")))!["Careers"]!.DeepClone().AsObject();

    private static Action<JsonObject> EditClothes(Action<JsonObject> change) => root =>
    {
        var clothes = Clothes();
        change(clothes);
        root["Clothes"] = clothes;
    };

    /// <summary>O controle: o mesmo dado sem a flag <c>indoors</c> no pijama (o comportamento de antes).</summary>
    internal static void NoIndoors(JsonObject root) =>
        EditClothes(c => Assert.True(c["kinds"]!.AsArray().Single(k => (string)k!["id"]! == "sleep")!.AsObject().Remove("indoors")))(root);

    private static long Now(Run run) => run.World.CurrentDate.TotalMilliseconds;

    /// <summary>A pessoa acordada em casa, à toa, de pijama (o agasalho no armário); o resto das peças como estão.</summary>
    private static void Pajamas(Run run, Npc npc)
    {
        var home = run.World.FindHousehold(npc.Household!.Value)!;
        npc.SetCurrentActionAtMs(ActionType.Idle, Now(run));
        if (!CriticalNeeds.AtHomeNow(run.World, npc)) npc.MoveTo(home.Location, 0);
        var state = npc.Wardrobe!;
        var pj = state.Items.First(g => g.Kind == "sleep");
        var items = state.Items.Select(g => g.Id == pj.Id ? g with { Place = GarmentPlace.Worn, WornMs = 0, ReadyMs = 0 }
            : g.Place == GarmentPlace.Worn ? g with { Place = GarmentPlace.Closet } : g).ToList();
        npc.SetWardrobe(state with { Items = items, Worn = pj.Id, WornSinceMs = Now(run), Over = null, OverSinceMs = 0, Fresh = false, Wet = false });
        Assert.True(CriticalNeeds.AtHomeNow(run.World, npc), $"{npc.Name} em casa");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)] // o corpo do jogador (Marina) no livre-arbítrio: a mesma regra
    public void Leaving_from_bed_through_the_door_swaps_the_pajamas_and_takes_the_coat_on_a_cold_morning(bool body)
    {
        foreach (var indoors in new[] { true, false })
        {
            var run = Couple(body, 7, 275, indoors ? null : NoIndoors);
            var who = body ? run.Marina : run.Rafael;
            if (body) CriticalNeeds.SetFreeWill(run.World, who, true);
            Pajamas(run, who);
            who.SetCurrentActionAtMs(ActionType.Sleep, Now(run)); // da cama: a decisão chama a porta no passo em que larga o sono (a ação ainda é Sleep)
            var door = PlayerGround.DoorOf(HomeLife.HomeOf(run.World, who)!)!.Value.Doorstep;
            Assert.True(Wardrobe.ApparentAt(run.World, door) < Wardrobe.Rules(run.World)!.Moments.ColdBelowC, "a manhã do teste precisa ser fria na soleira");
            Wardrobe.Door(run.World, who, Now(run));

            var state = who.Wardrobe!;
            if (!indoors) { Assert.Equal("sleep", state.WornGarment!.Kind); continue; } // controle: sem a flag, vai de pijama (e o pijama não leva agasalho)
            Assert.Equal(body ? "uniform" : "work", state.WornGarment!.Kind); // o turno perto: a roupa do turno, não o pijama (#1534: a Marina dá aula, e a escola tem uniforme)
            Assert.Equal("cold", state.OverGarment?.Kind);
        }
    }

    /// <summary>O achado da medida de 14 dias, por construção: na manhã fria, o Seu Joaquim em casa, acordado, antes de abrir a loja, é posto de pijama (o agasalho no armário), e o mundo anda 12 h
    /// (a agenda, a porta, a loja). Devolve (passos de pijama fora de casa, passos fora de casa), como a medida conta.</summary>
    private static (int Pajama, int Away) PajamasAtHome(Action<JsonObject>? edit)
    {
        const string name = "Seu Joaquim";
        var run = Couple(body: false, 7, 275, edit);
        var who = run.World.Npcs.Single(n => n.Name == name);
        var home = HomeLife.HomeOf(run.World, who)!;
        Pajamas(run, who);
        long stop = Now(run) + 12 * WorldMillis.PerHour;
        int pajama = 0, away = 0;
        while (Now(run) < stop)
        {
            run.Host.Cycle(run.Service);
            if (who.CurrentAction == ActionType.Sleep || CareerWork.IsAway(run.World, who) || PlayerGround.InsideBuilding(run.World, who) == home.Id.Value) continue;
            away++;
            if (who.Wardrobe!.WornGarment?.Kind == "sleep") pajama++;
        }

        return (pajama, away);
    }

    [Fact]
    public void Who_is_put_in_pajamas_at_home_goes_out_dressed_and_without_the_flag_spends_the_day_out_in_pajamas()
    {
        var now = PajamasAtHome(null);
        var before = PajamasAtHome(NoIndoors);
        Assert.True(now.Away > 0 && before.Away > 0, $"saiu de casa: {now} | {before}");
        Assert.Equal(0, now.Pajama); // a porta troca o pijama pela roupa da saída
        Assert.Equal(before.Away, before.Pajama); // o controle: sem a flag, o dia inteiro fora de pijama (109 de 109 passos)
    }

    [Fact]
    public void Leaving_from_bed_on_a_mild_day_swaps_the_pajamas_and_leaves_the_coat_hanging()
    {
        var run = Couple(body: false, 7, 275, EditClothes(c => c["moments"]!["coldBelowC"] = -30)); // ameno agora e pela curva do dia inteiro
        var lucia = run.World.Npcs.Single(n => n.Name == "Dona Lúcia");
        Pajamas(run, lucia);
        lucia.SetCurrentActionAtMs(ActionType.Sleep, Now(run)); // da cama, como no braço frio
        Wardrobe.Door(run.World, lucia, Now(run));
        Assert.Equal("out", lucia.Wardrobe!.WornGarment!.Kind); // sem turno: a roupa de sair
        Assert.Null(lucia.Wardrobe!.Over);
    }

    [Fact]
    public void Without_clean_clothes_the_door_takes_the_least_worn_from_the_hamper_and_never_the_pajamas()
    {
        foreach (var clean in new[] { false, true })
        {
            var run = Couple(body: false, 7, 275, EditClothes(c => c["moments"]!["coldBelowC"] = -30));
            var lucia = run.World.Npcs.Single(n => n.Name == "Dona Lúcia");
            Pajamas(run, lucia);
            var rules = Wardrobe.Rules(run.World)!;
            var state = lucia.Wardrobe!;
            long day = (long)(rules.Find("home")!.CleanHours * WorldMillis.PerHour);
            int i = 0;
            var items = state.Items.Select(g => g.Kind is "sleep" or "cold" ? g // tudo de sair no cesto, uma peça de casa menos usada que as outras
                : g with { Place = clean && g.Kind == "work" ? GarmentPlace.Closet : GarmentPlace.Hamper, WornMs = clean && g.Kind == "work" ? 0 : g.Kind == "home" && i++ == 0 ? day / 2 : 2 * day }).ToList();
            lucia.SetWardrobe(state with { Items = items });
            var least = items.Single(g => g.Kind == "home" && g.WornMs == day / 2);
            Wardrobe.Door(run.World, lucia, Now(run));

            var worn = lucia.Wardrobe!.WornGarment!;
            Assert.NotEqual("sleep", worn.Kind);
            if (clean) { Assert.Equal("work", worn.Kind); Assert.Equal(0, worn.WornMs); continue; } // controle: com uma peça limpa que serve (o substituto do dado), ela antes do cesto
            Assert.Equal(least.Id, worn.Id); // do cesto, a menos usada
        }
    }

    /// <summary>O turno da noite (das 2 às 10) e a linha do frio entre a madrugada na rua e a madrugada dentro de um prédio: a saída à 1 h e a volta às 10 h são amenas, a madrugada no turno não.
    /// Seu Joaquim com o mercado no tipo da lavoura (o posto é o chão em volta, ao ar livre) leva o agasalho; com o mercado do cenário (#386) e Seu Tomás (a marcenaria), o piso do prédio, não.</summary>
    [Fact]
    public void The_open_air_post_counts_its_cold_hours_as_forecast_cold_and_the_covered_post_does_not()
    {
        var careers = Careers();
        foreach (var id in new[] { "comercio", "marcenaria" })
        {
            var level = careers["careers"]!.AsArray().Single(c => (string)c!["id"]! == id)!["levels"]![0]!;
            level["startHour"] = 2;
            level["hours"] = 8;
        }

        var probe = Couple(body: false, 1, 275, root => root["Careers"] = careers.DeepClone());
        var (cold, mild) = Window(probe, probe.World.Npcs.Single(n => n.Name == "Seu Joaquim"));
        // #386: o mercado tem o tipo de lugar dele (o posto é o piso: coberto); o posto ao ar livre é o do mercado com o tipo da lavoura (o controle, como era) ou o chão em volta de uma lavoura
        foreach (var (name, asField) in new[] { ("Seu Joaquim", true), ("Seu Joaquim", false), ("Seu Tomás", false) })
        {
            var run = Couple(body: false, 1, 275, root =>
            {
                root["Careers"] = careers.DeepClone();
                EditClothes(c => c["moments"]!["coldBelowC"] = (cold + mild) / 2)(root);
                if (asField) MarketPlace386Tests.MarketAsField(root); // por último: troca o tipo também no que este teste pôs no dado
            });
            var who = run.World.Npcs.Single(n => n.Name == name);
            var job = run.World.Careers!.JobOf(who.Id.Value)!;
            var place = run.World.FindWorkplace(new WorkplaceId(job.Employer))!;
            bool covered = place.Building is not null && !LivingWorld.Simulation.Cities.WorkStands.IsField(place);
            Assert.Equal(!asField, covered); // os postos da loja e do mercado são o piso; os do mercado como lavoura, o chão em volta
            Pajamas(run, who);
            Wardrobe.Dress(run.World, who, Wardrobe.Rules(run.World)!, Now(run), "work");
            Assert.NotNull(CareerWork.OnSiteShiftEndMs(run.World, who, Now(run)));
            Wardrobe.Door(run.World, who, Now(run));
            Assert.Equal(covered ? null : "cold", who.Wardrobe!.OverGarment?.Kind);
        }
    }

    /// <summary>A sensação na soleira de Seu Joaquim pela curva de hoje: a mais fria entre as horas do turno (2 h às 9 h) e, das horas na rua (agora, a volta às 10 h), a mais fria; o teste precisa
    /// de uma faixa em que a madrugada na rua fica abaixo da linha e, com o abrigo do prédio, acima, e o caminho fica acima.</summary>
    private static (double Cold, double Mild) Window(Run run, Npc who)
    {
        var world = run.World;
        var rules = Wardrobe.Rules(world)!;
        var at = PlayerGround.DoorOf(HomeLife.HomeOf(world, who)!)!.Value.Doorstep;
        var row = WeatherNow.RowAt(world, at)!;
        int perDay = world.Calendar.HoursPerDay;
        long hourNow = world.CurrentDate.TotalHours;
        double tempNow = WeatherNow.TemperatureAt(world, at, hourNow), range = (row.MaxCenti - row.MinCenti) / 200.0, shapeNow = WeatherNow.DiurnalShape((int)(hourNow % perDay), perDay);
        double Feel(int h) => WeatherNow.ApparentC(tempNow + (WeatherNow.DiurnalShape((int)((hourNow + h) % perDay), perDay) - shapeNow) * range, row);
        double coldest = Enumerable.Range(1, 8).Min(Feel), walks = Math.Min(Feel(0), Feel(9));
        Assert.True(coldest + rules.Moments.IndoorC > walks && walks > coldest, $"a madrugada ({coldest:0.0}) precisa ser mais fria que o caminho ({walks:0.0}) e o abrigo ({rules.Moments.IndoorC}) passar dele");
        return (coldest, Math.Min(walks, coldest + rules.Moments.IndoorC));
    }

    /// <summary>Em 14 dias, acordados e fora do turno fora do mapa, longe de casa (fora do prédio dela): os passos de simulação de pijama; e, em amostras de 10 min com frio onde a pessoa está
    /// (a sensação + o abrigo do prédio), quantas sem o agasalho e, delas, quem tem cargo e espera de roupa do cargo.</summary>
    internal sealed record Outing(int PajamaSteps, int ColdAway, int ColdAwayBare, int Waiting, int WaitingBare);

    internal static Outing Measure(ulong seed, Action<JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var rules = Wardrobe.Rules(run.World)!;
        int pajama = 0, away = 0, awayBare = 0, waiting = 0, waitingBare = 0;
        long last = -1;
        Live(run, 14, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            bool sample = now / 600_000 != last;
            last = now / 600_000;
            foreach (var n in w.Npcs)
            {
                if (!n.IsAlive || n.Wardrobe is not { } wr || n.CurrentAction == ActionType.Sleep || CareerWork.IsAway(w, n)) continue;
                var job = w.Careers?.JobOf(n.Id.Value);
                if (job is { ArriveMs: > 0, ReturnMs: 0 } && job.WorkEndMs > now) continue; // no posto: a medida do posto é a do Layers361
                var inside = PlayerGround.InsideBuilding(w, n);
                if (HomeLife.HomeOf(w, n) is { } home && inside == home.Id.Value) continue;
                if (wr.WornGarment?.Kind == "sleep") pajama++;
                if (!sample || Wardrobe.ApparentAt(w, n.CurrentLocation) is not { } feel || feel + (inside is null ? 0 : rules.Moments.IndoorC) >= rules.Moments.ColdBelowC) continue;
                away++;
                if (wr.Over is null) awayBare++;
                if (job is null || wr.WornGarment?.Kind is not ("work" or "uniform")) continue;
                waiting++;
                if (wr.Over is null) waitingBare++;
            }
        });
        return new Outing(pajama, away, awayBare, waiting, waitingBare);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void In_fourteen_days_nobody_goes_out_in_pajamas_nor_waits_for_the_shift_in_the_cold_without_the_coat()
    {
        // #382: na cidade sem caixa e sem a espera da ida rápida, o mundo em que o controle foi achado (com eles a agenda da Dona Lúcia muda e o pijama na rua do controle muda de semente)
        // #387: e o vigia acordado de manhã (o achado era quase todo ele saindo do sono da tarde); #369: e sem o carinho da hora de deitar (sem ele o controle da semente 99 não mostra o pijama);
        // #378: e sem a desistência do largo vazio (Social.rules.outing), que muda a agenda de quem sai; AD-322: e com o gesto da luz gastando o despertar (a semente 99 sai sem agasalho 10 vezes contra 3 do controle);
        // #289: e com o dado de antes de #289 (com ele, neste mundo sem a #378, a agenda da semente 99 muda e a Marina fica 2 h parada no largo de roupa de casa enquanto o meio-dia esfria)
        // #1234: e sem a pia nova do vizinho (com ela a semente 277 espera o turno 50 vezes, e a amostra pede mais de 50)
        // #1534: e sem a roupa em peças nem as lojas novas (com elas a semente 277 espera o turno no frio 47 vezes, e a amostra pede mais de 50)
        static JsonObject World382(JsonObject root) { var w = SandboxFixtures.WithoutFashion(SandboxFixtures.WithoutEssentials1234(root)); w = BedCuddle369Tests.WithoutBedtime(SandboxFixtures.WithoutMissedNight(SandboxFixtures.WithoutFreshRunGap(SandboxFixtures.WithoutCityTreasury(root)))); SocialOuting378Tests.WithoutOuting(w); LightSwitch322Tests.WithoutGoOn(w); SmallRealisms289Tests.Before(w); return w; }
        var runs = new[] { 5UL, 99UL, 277UL }.Select(seed => (Seed: seed, Now: Measure(seed, root => World382(root)), Before: Measure(seed, root => NoIndoors(World382(root))))).ToList();
        string table = string.Join("; ", runs.Select(r => $"semente {r.Seed}: {r.Now} | sem indoors {r.Before}"));
        // o controle do achado (sem a flag, gente de pijama na rua) é por construção: o teste do Seu Joaquim posto de pijama em casa, acima. Aqui, a agenda de cada semente decide quem sai da cama
        // direto para a rua (3/27/61 passos nas sementes 277/5/99 quando achado), e uma mudança de agenda em outro sistema tira ou põe o pijama do controle de uma semente
        foreach (var (_, now, before) in runs)
        {
            Assert.Equal(0, now.PajamaSteps); // com a flag, ninguém
            Assert.True(now.ColdAway > 100 && now.ColdAwayBare <= before.ColdAwayBare, table); // no frio fora de casa, nunca pior que o controle
            Assert.True(now.Waiting > 50, table);
            Assert.Equal(0, now.WaitingBare); // #376: quem espera o turno no frio, de roupa do cargo, está de agasalho
        }

        // Somadas (#380): no frio fora de casa, quase sempre com o agasalho. O que sobra não passa pela porta de casa: a volta da visita na casa do vizinho com o frio da hora seguinte, o agasalho
        // no cesto (os 4 da semente 277, os mesmos 4 da main)
        Assert.True(runs.Sum(r => r.Now.ColdAwayBare) < 0.02 * runs.Sum(r => r.Now.ColdAway), table);
    }
}
