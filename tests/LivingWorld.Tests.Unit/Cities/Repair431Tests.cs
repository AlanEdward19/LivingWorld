using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using Xunit.Abstractions;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;
using static LivingWorld.Tests.Unit.Cities.Repair427Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#431 (AD-352): o sandbox tem o ofício de reparos de verdade, em dado: Paulo, o filho do Seu Joaquim (mora com o pai, na casa própria da família), eletricista e encanador autônomo com a habilidade de
/// reparos. A casa sem ninguém que saiba chama uma pessoa (não o prazo do dado): ele vai a pé no turno dele, quando há alguém acordado em casa para abrir a porta, conserta e leva a mão de obra; a
/// renda dele é só o serviço. O ofício traz a peça também na própria casa.</summary>
public class Repair431Tests(ITestOutputHelper output)
{
    private const long Hour = WorldMillis.PerHour;
    private const long DayMs = 24L * Hour;
    internal const string Name = "Paulo";

    /// <summary>O controle: o sandbox de antes do #431.</summary>
    internal static void NoTradesman(JsonObject root) => SandboxFixtures.WithoutTradesman(root);

    private static Npc Tradesman(WorldState world) => world.AliveNpcIndex.Alive.Single(n => n.Name == Name);

    [Fact]
    public void The_sandbox_has_a_repair_tradesman_by_data_living_with_his_father()
    {
        var run = Couple(body: false);
        var world = run.World;
        var paulo = Tradesman(world);
        var father = world.AliveNpcIndex.Alive.Single(n => n.Name == "Seu Joaquim");
        var job = world.Careers!.JobOf(paulo.Id.Value)!;
        var career = CareerWork.CatalogOf(world)!.Find(job.Career)!;
        Assert.True(career.Calls); // o ofício que atende chamados
        Assert.Equal(career.SkillId, HomeRepair.RulesOf(world)!.Item("sink")!.Skill);
        Assert.True(paulo.Skills.Get(new LivingWorld.Domain.Population.Skills.SkillType(career.SkillId!.Value)) >= HomeRepair.RulesOf(world)!.Item("shower")!.MinSkill);
        Assert.Equal(father.Household, paulo.Household); // mora com o pai, na casa própria da família (o salário do pai e o aluguel da Helena sustentam a casa)
        Assert.Equal(0, career.Levels[job.Level].WagePerHour); // sem salário: a renda é o serviço
    }

    [Fact]
    public void A_house_without_anyone_who_knows_calls_the_tradesman_who_walks_there_is_let_in_repairs_and_is_paid()
    {
        var run = Home(fail: 0); // Marina livre em casa (abre a porta); ninguém do casal sabe consertar
        var world = run.World;
        var paulo = Tradesman(world);
        var home = HomeOf(world, run.Marina);
        var b = Break(world, run.Marina, "sink");
        long wallets = Wallets(run), pro = paulo.Wallet.Amount, cost = b.Cost, part = HomeRepair.RulesOf(world)!.Item("sink")!.Part;
        HomeRepair.Hourly(world, Ctx(world), world.CurrentDate.TotalMilliseconds);
        Assert.Equal(paulo.Id.Value, b.By); // uma pessoa, não o prazo do dado
        Assert.True(b.Pro);
        var seen = Until(run, b, home, 2 * DayMs);
        Assert.DoesNotContain(b, HouseOf(world, run.Marina).Broken ?? []);
        Assert.Contains(Name, seen); // andou até a casa, entrou e consertou lá dentro
        Assert.Equal(wallets - cost, Wallets(run));
        Assert.Equal(pro + cost - part, paulo.Wallet.Amount); // a mão de obra na carteira dele; a peça vai à loja
        Assert.Contains(world.Careers!.Notices, n => n.Kind == "wear-fixed" && n.Text.StartsWith(Name + " veio"));

        var control = Home(fail: 0, edit: NoTradesman); // sem o ofício no sandbox: ninguém vem
        var c = Break(control.World, control.Marina, "sink");
        HomeRepair.Hourly(control.World, Ctx(control.World), control.World.CurrentDate.TotalMilliseconds);
        Assert.Null(c.By);
        Assert.False(c.Pro);
    }

    /// <summary>A porta: o Seu Tomás trabalha das 9 às 17 na mesma loja do Paulo (10 às 19) e chega em casa depois das 18h. O vaso dele quebra de manhã: o Paulo o atende no mesmo dia, entre a chegada
    /// do Tomás e o fim do turno. Antes da conferência da porta dentro da hora, a hora cheia das 18h achava a casa vazia e a das 19h já estava fora do turno: o vaso ficava quebrado por semanas.</summary>
    [Fact]
    public void A_house_whose_owner_works_the_same_hours_is_served_the_same_day_between_his_arrival_and_the_end_of_the_shift()
    {
        var run = Couple(body: false, startHour: 7, seed: 275, root => Repair(root)["fail"] = new JsonObject { ["atMin"] = 0, ["atMax"] = 0 });
        var world = run.World;
        var tomas = world.AliveNpcIndex.Alive.Single(n => n.Name == "Seu Tomás");
        long dwelling = world.FindHousehold(tomas.Household!.Value)!.Dwelling!.Value.Value;
        var b = Break(world, tomas, "toilet");
        long broke = world.CurrentDate.TotalMilliseconds;
        long? home = null, started = null, fixedAt = null;
        Live(run, 1, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (home is null && now % DayMs >= 16 * Hour && PlayerGround.InsideBuilding(w, tomas) == dwelling) home = now; // o Tomás chega do trabalho
            if (started is null && Tradesman(w).BodyTask is { Use: "repair", Doing: true } t && t.Building == dwelling) started = now;
            if (fixedAt is null && HouseOf(w, tomas).Broken?.Contains(b) != true) fixedAt = now;
        });

        Assert.NotNull(home);
        Assert.NotNull(started); // o Paulo veio e consertou dentro da casa do Tomás
        double after = (started!.Value - home!.Value) / 60_000.0, at = home.Value % DayMs / (double)Hour;
        // a porta abriu às 17h15: a conferência dentro da hora o manda já (na hora cheia seguinte seriam 45 min a mais; chegando depois das 18h, fora do turno, nunca)
        Assert.True(after is >= 0 and <= 30, $"o Tomás chegou às {at:F2} h e o conserto começou {after:F0} min depois");
        Assert.True(fixedAt is { } f && f - broke < 14 * Hour, "o vaso quebrado de manhã é consertado no mesmo dia");
    }

    /// <summary>A casa dele no turno: o chuveiro da casa do Paulo e do pai (os dois trabalham o dia todo) quebra numa manhã de dia útil. Sem chamado de freguês, ele vai em casa no turno, conserta com a
    /// peça que leva e volta ao posto. Antes ele só podia consertar de folga: fica na loja depois do turno e de manhã não sobra tempo antes de sair (o chuveiro ficou 36 a 144 h quebrado).</summary>
    [Fact]
    public void On_shift_without_calls_the_tradesman_fixes_his_own_house_and_goes_back_to_the_post()
    {
        var run = Couple(body: false, startHour: 7, seed: 280, root => Repair(root)["fail"] = new JsonObject { ["atMin"] = 0, ["atMax"] = 0 });
        var world = run.World;
        var paulo = Tradesman(world);
        while (world.CurrentDate.TotalMilliseconds % DayMs < 11 * Hour) run.Host.Cycle(run.Service); // segunda às 11h, no turno
        var job = world.Careers!.JobOf(paulo.Id.Value)!;
        Assert.True(job.ArriveMs > 0, "no posto");
        var home = HomeOf(world, paulo);
        var b = Break(world, paulo, "shower");
        long broke = world.CurrentDate.TotalMilliseconds;
        long away = Math.Max(0, job.CallBackMs - broke); // #491: se está num chamado fora do bairro, a casa espera a volta dele
        long? started = null, fixedAt = null, backAt = null;
        Live(run, 1, w =>
        {
            long now = w.CurrentDate.TotalMilliseconds;
            if (started is null && paulo.BodyTask is { Use: "repair", Doing: true } t && t.Building == home.Id.Value) started = now;
            if (fixedAt is null && HouseOf(w, paulo).Broken?.Contains(b) != true) fixedAt = now;
            if (fixedAt is not null && backAt is null && paulo.CurrentAction == ActionType.Work && PlayerGround.InsideBuilding(w, paulo) != home.Id.Value) backAt = now;
        });

        Assert.NotNull(started);
        Assert.True(started!.Value - broke < 2 * Hour + away, $"começou {(started.Value - broke) / (double)Hour:F1} h depois de quebrar, no turno (fora do bairro mais {away / (double)Hour:F1} h)");
        Assert.True(fixedAt is { } f && f % DayMs < 19 * Hour, "consertado antes do fim do turno");
        Assert.NotNull(backAt); // e voltou ao posto
        Assert.True(backAt!.Value - fixedAt!.Value < Hour, $"voltou ao posto {(backAt.Value - fixedAt.Value) / (double)Hour:F1} h depois do conserto"); // #349: antes trocava de roupa e ficava nos passatempos de casa (3 h) em pleno turno
    }

    [Fact]
    public void The_tradesman_fixes_his_own_house_with_the_part_he_carries_even_with_the_shop_closed()
    {
        var run = Couple(body: false, startHour: 10);
        Live(run, 6); // domingo às 10h: a loja de móveis fechada (dias 0–5) e ele de folga em casa
        var world = run.World;
        var paulo = Tradesman(world);
        var store = world.FindWorkplace(new WorkplaceId(3))!;
        Assert.False(CareerWork.PlaceIsOpen(world, CareerWork.CatalogOf(world)!, store.LocationType.Id, world.CurrentDate.TotalMilliseconds));
        var home = HomeOf(world, paulo);
        var b = Break(world, paulo, "shower");
        long treasury = store.Treasury.Amount, part = HomeRepair.RulesOf(world)!.Item("shower")!.Part;
        bool trip = false;
        long end = world.CurrentDate.TotalMilliseconds + 11 * Hour; // até as 21h (o fim do horário de consertar do dado)
        var seen = new HashSet<string>();
        while (world.CurrentDate.TotalMilliseconds < end && HouseOf(world, paulo).Broken?.Contains(b) == true)
        {
            run.Host.Cycle(run.Service);
            trip |= HomeRepair.TripOf(world, paulo) is not null;
            foreach (var n in world.AliveNpcIndex.Alive)
                if (n.BodyTask is { Use: "repair", Doing: true } t && t.Building == home.Id.Value && PlayerGround.InsideBuilding(world, n) == home.Id.Value) seen.Add(n.Name);
        }

        Assert.DoesNotContain(b, HouseOf(world, paulo).Broken ?? []);
        Assert.Contains(Name, seen); // o ofício da casa conserta a casa dele
        Assert.False(trip); // sem ir à loja (fechada): a peça é a que o ofício leva
        Assert.True(store.Treasury.Amount >= treasury + part, $"a peça é paga à loja ({treasury} -> {store.Treasury.Amount})");
    }

    /// <summary>Quebra a pia da casa do casal (ninguém sabe consertar) a cada 2 dias, em horas espalhadas pela semana, por <paramref name="days"/> dias; devolve, por quebra, as horas até o conserto e
    /// se foi o ofício que consertou dentro da casa; e as entradas na carteira dele que não vieram de um conserto.</summary>
    internal static (List<(double WaitH, bool ByPro)> Waits, long Labor, long Other, int MinHunger, bool Alive, double Deadline) Calls(ulong seed, int days, Action<JsonObject>? edit = null, ITestOutputHelper? output = null)
    {
        var run = Couple(body: false, 7, seed, root => { Repair(root)["fail"] = new JsonObject { ["atMin"] = 0, ["atMax"] = 0 }; edit?.Invoke(root); });
        var w = run.World;
        var paulo = w.AliveNpcIndex.Alive.FirstOrDefault(n => n.Name == Name);
        long dwelling = w.FindHousehold(run.Marina.Household!.Value)!.Dwelling!.Value.Value;
        var waits = new List<(double, bool)>();
        BrokenStorage? open = null;
        long since = 0, prev = paulo?.Wallet.Amount ?? 0, labor = 0, other = 0, lastNotice = 0;
        int k = 0, minHunger = 100;
        bool proSeen = false, wasRepairing = false, wasOut = false;
        Live(run, days, world =>
        {
            long now = world.CurrentDate.TotalMilliseconds;
            if (paulo is not null)
            {
                if (paulo.BodyTask is { Use: "repair", Doing: true } t && t.Building == dwelling && PlayerGround.InsideBuilding(world, paulo) == dwelling) proSeen = true;
                long delta = paulo.Wallet.Amount - prev;
                bool sold = world.Careers!.Notices.Any(n => n.Id > lastNotice && Carpentry498Tests.SoldFurniture(n, paulo)); // #409: a cama velha do pai vendida à loja não é renda dele
                if (world.Careers.Notices.Count > 0) lastNotice = Math.Max(lastNotice, world.Careers.Notices.Max(n => n.Id));
                prev = paulo.Wallet.Amount;
                minHunger = Math.Min(minHunger, paulo.IsAlive ? paulo.HungerAt(world.CurrentDate.TotalHours) : 0);
                if (delta > 0 && (wasRepairing || wasOut)) labor += delta; // o conserto acabado paga a mão de obra (nesta casa, num chamado de outra ou, #491, num chamado fora do bairro)
                else if (delta > 0 && !sold)
                {
                    other += delta;
                    output?.WriteLine($"  entrada fora do conserto: +{delta} no dia {now / DayMs} às {now / (double)Hour % 24:F2} h ({paulo.CurrentAction}, {paulo.BodyTask?.Use})");
                }

                wasRepairing = paulo.BodyTask is { Use: "repair" };
                wasOut = LivingWorld.Simulation.Careers.OutsideCall.Out(world, paulo);
            }

            if (open is not null)
            {
                if (HouseOf(world, run.Marina).Broken?.Contains(open) == true) return;
                waits.Add(((now - since) / (double)Hour, proSeen));
                open = null;
                return;
            }

            if (now / DayMs < 1 + 2L * k || now % Hour != 0 || now / Hour % 24 != (7 + 5 * k) % 24) return;
            open = Break(world, run.Marina, "sink");
            since = now;
            proSeen = false;
            k++;
        });
        return (waits, labor, other, minHunger, paulo?.IsAlive ?? false, FurnitureWear.RulesOf(w)!.Item("sink")!.RepairHours);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Over_forty_days_the_tradesman_answers_every_call_sooner_than_the_data_deadline_and_lives_on_the_service()
    {
        // 40 dias: antes do dia ~43, em que o marceneiro sem salário da loja desaba em toda semente (#423, de antes do #431). A pia quebra a cada 2 dias em horas espalhadas pela semana (madrugada,
        // turno com o casal fora, fim de semana): a espera mede a porta (ele vem quando há alguém acordado em casa, no turno dele) contra o prazo do dado do caminho de antes.
        var seeds = new ulong[] { 275, 11, 280 };
        foreach (var s in seeds)
        {
            var with = Calls(s, 40, output: output);
            var control = Calls(s, 40, NoTradesman);
            double deadline = with.Deadline;
            output.WriteLine($"seed {s}: ofício {with.Waits.Count(x => x.ByPro)}/{with.Waits.Count} média {with.Waits.Average(x => x.WaitH):F1} h máx {with.Waits.Max(x => x.WaitH):F1} h, mão de obra {with.Labor}, "
                + $"outra entrada {with.Other}, fome mín {with.MinHunger} | controle {control.Waits.Count(x => x.ByPro)}/{control.Waits.Count} média {control.Waits.Average(x => x.WaitH):F1} h");
            Assert.All(with.Waits, x => Assert.True(x.ByPro, "cada pia quebrada foi consertada pelo ofício, dentro da casa"));
            Assert.True(with.Waits.Average(x => x.WaitH) < deadline, $"a espera média pelo ofício fica abaixo do prazo do dado ({deadline} h)");
            Assert.True(with.Labor > 0);
            Assert.Equal(0, with.Other); // a renda dele é só o serviço (o do bairro e, #491, o chamado de fora)
            // #296: a fome mínima se mede na agenda sem o carro: com ele, na 11, o Paulo cai na madrugada do dia 37 no defeito da #971 (à toa em casa, com comida, sem comer), que acontece igual sem o carro
            // (48 sementes de 28 dias: 7 episódios com ele, 8 sem)
            Assert.True(with.Alive && Calls(s, 40, r => SandboxFixtures.WithoutDailyCar(r)).MinHunger > 20, "ele come e vive da renda da casa e do serviço");
            Assert.All(control.Waits, x => Assert.False(x.ByPro)); // sem o ofício: o caminho de antes
        }
    }
}
