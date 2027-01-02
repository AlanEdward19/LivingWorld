using System.Text.Json.Nodes;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#1426: o dinheiro que a cidade paga volta: a casa com folga gasta parte dela e a prefeitura ajusta o imposto pela reserva.</summary>
[Trait("Speed", "Slow")]
public sealed class CityBudget1426Tests
{
    private const int Newspaper = 26, Corporation = 25, Hospital = 40;
    private const string Spare = "folga", CityBill = "iptu";

    private sealed class Log : IWorldEventSink
    {
        public readonly List<WorldEvent> Events = [];
        public void Record(WorldEvent evt) => Events.Add(evt);
    }

    private static JsonObject Json(string period = "noite-do-berco")
    {
        string scenarios = Path.Combine(SandboxFixtures.RepoRoot(), "scenarios");
        var (json, ids) = PeriodPacks.Split(File.ReadAllText(Path.Combine(scenarios, "periods", $"{period}.json"))).Value;
        var packs = ids.Select(id => WorldPack.Parse(File.ReadAllText(Path.Combine(scenarios, "packs", id, "pack.json"))).Value!).ToList();
        return JsonNode.Parse(WorldPackMerger.Apply(json, packs).Value!.Json)!.AsObject();
    }

    private static WorldState Town(string period = "noite-do-berco")
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Json(period).ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        return loaded.Value.World;
    }

    private static TickContext Ctx(WorldState world, IWorldEventSink? log = null) => new(world, world.Rng, world.Scheduler, log);

    private static Workplace Place(WorldState world, int type) => world.Workplaces.Single(w => w.LocationType.Id == type);

    private static City BigCity(WorldState world) => world.FindCity(Place(world, Corporation).City)!;

    private static long Coins(WorldState world) => world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount);

    /// <summary>A casa de quem trabalha no jornal, com <paramref name="each"/> moedas por morador.</summary>
    private static (Household Home, List<Npc> Members) House(WorldState world, long each)
    {
        var job = world.Careers!.Jobs.First(j => j.Employer == Place(world, Newspaper).Id.Value);
        var home = world.FindHousehold(world.FindNpc(new NpcId(job.Npc))!.Household!.Value)!;
        var members = home.Members.Select(m => world.FindNpc(m)!).ToList();
        foreach (var n in members)
        {
            n.TryDebitWallet(n.Wallet);
            n.CreditWallet(new Money(each));
        }

        return (home, members);
    }

    /// <summary>A conta da folga vence hoje nesta casa; as outras contas não emitem.</summary>
    private static void BillToday(WorldState world, Household home, string bill)
    {
        world.Careers!.Bills.Clear();
        world.Careers.AddBill(new BillState { Household = home.Id.Value, Bill = bill, NextIssueDay = 0 });
    }

    /// <summary>A hora do dia em que as contas andam.</summary>
    private static long BillTime(WorldState world) => CareerWork.CatalogOf(world)!.Rules.BillHour * (long)WorldMillis.PerHour;

    private static void Spend(WorldState world, CityId city, long coins)
    {
        for (int month = 0; month < 48; month++) world.RecordTreasury(city, month * world.Calendar.HoursPerMonth, 0, coins);
    }

    /// <summary>Saiu uma pessoa da redação: quem procura emprego vê a vaga dela, e só ela. Sem o dado, a vaga só abre quando a redação fica vazia; sem caixa para a folha com mais um, não abre.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public void A_post_left_in_a_staffed_building_opens_again(bool data, bool rich, bool opens)
    {
        var json = Json();
        if (!data) json["Careers"]!["rules"]!.AsObject().Remove("openingStaffIsPost");
        var loaded = ScenarioLoaderV2.LoadWorld(json.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        var paper = Place(world, Newspaper);
        long id = paper.Id.Value;
        var staff = world.Careers!.Jobs.Where(j => j.Employer == id).ToList();
        Assert.True(staff.Count > 2);
        var left = world.FindNpc(new NpcId(staff[0].Npc))!;
        Assert.DoesNotContain(CareerWork.Vacancies(world, left), v => v.Employer.Id.Value == id); // cheia
        world.Careers.RemoveJob(left.Id.Value);
        if (!rich) paper.TryDebitTreasury(new Money(paper.Treasury.Amount - 5_000)); // paga três turnos, não a folha de um mês

        var open = CareerWork.Vacancies(world, left).Where(v => v.Employer.Id.Value == id).ToList();
        if (opens) Assert.Equal(1, Assert.Single(open).Free);
        else Assert.Empty(open);
    }

    /// <summary>Cada turma de cada prédio (os dois quartéis, o hospital, a delegacia, a redação): o quadro é a equipe da abertura e cabe no prédio; cheia, não chama ninguém; vazia, chama o quadro inteiro, e as outras turmas não
    /// tomam o lugar dela.</summary>
    [Theory]
    [InlineData("noite-do-berco")]
    [InlineData("campina-do-poente")]
    public void Every_crew_of_every_building_keeps_its_own_posts(string period)
    {
        var world = Town(period);
        var ledger = world.Careers!;
        var catalog = CareerWork.CatalogOf(world)!;
        foreach (var place in world.Workplaces) place.CreditTreasury(new Money(1_000_000));
        var crews = ledger.Jobs.Where(j => catalog.Find(j.Career)!.OnSite).GroupBy(j => (j.Employer, j.Career)).ToList();
        Assert.Contains(crews, c => c.Count() > 1);
        foreach (var building in crews.GroupBy(c => c.Key.Employer))
            Assert.True(building.Sum(c => c.Count()) <= world.FindWorkplace(new WorkplaceId(building.Key))!.MaxVacancies);
        foreach (var crew in crews)
        {
            var (employer, career) = crew.Key;
            var people = crew.ToList();
            var one = world.FindNpc(new NpcId(people[0].Npc))!; // quem já faz o serviço tem a prática que a vaga pede
            List<CareerWork.Vacancy> Open() => CareerWork.Vacancies(world, one).Where(v => v.Employer.Id.Value == employer && v.Career.OnSite && ledger.Posts!.Exists(p => p.Employer == employer && p.Career == v.Career.Id)).ToList();
            Assert.Empty(Open());
            foreach (var job in people) ledger.RemoveJob(job.Npc);
            var found = Open();
            Assert.True(found.Count == 1, $"{career} no local {employer}: {found.Count} vagas; lugares {world.FindWorkplace(new WorkplaceId(employer))!.MaxVacancies}, prática {catalog.Find(career)!.Levels[0].MinSkill}");
            var open = found[0];
            Assert.Equal((career, people.Count), (open.Career.Id, open.Free));
            foreach (var job in people) ledger.AddJob(job);
        }
    }

    /// <summary>A noite e o dia do quartel pagam o mesmo: a vaga vai primeiro para a turma a que falta mais gente do quadro.</summary>
    [Fact]
    public void The_crew_that_misses_more_of_its_people_is_filled_first()
    {
        var world = Town("campina-do-poente");
        var ledger = world.Careers!;
        var station = world.Workplaces.Single(w => w.LocationType.Id == 30 && w.MaxVacancies == 8);
        long id = station.Id.Value;
        var seeker = world.AliveNpcIndex.Alive.First(n => CareerWork.WorkingAge(world, n) && n.Household is not null && ledger.JobOf(n.Id.Value) is null);
        foreach (string crew in new[] { "bombeiro-dia-a", "bombeiro-noite-b", "bombeiro-noite-b" }) ledger.RemoveJob(ledger.Jobs.First(j => j.Employer == id && j.Career == crew).Npc);
        var open = CareerWork.Vacancies(world, seeker).Where(v => v.Employer.Id.Value == id).ToList();
        Assert.Equal(["bombeiro-dia-a", "bombeiro-noite-b"], open.Select(v => v.Career.Id).Order());
        Assert.Equal("bombeiro-noite-b", CareerWork.BestVacancy(world, seeker, open)!.Career.Id);
    }

    [Fact]
    public void The_opening_staff_data_is_checked()
    {
        var json = Json();
        json["Careers"]!["rules"]!["openingStaffIsPost"] = 3;
        Assert.Contains("openingStaffIsPost", ScenarioLoaderV2.LoadWorld(json.ToJsonString()).Error);
    }

    [Fact]
    public void A_house_with_money_to_spare_spends_part_of_it_in_the_town()
    {
        var world = Town();
        var (home, members) = House(world, 10_000);
        var paper = Place(world, Newspaper);
        foreach (var n in members) HomeLife.Add(world, n, "fun", -60, world.CurrentDate.TotalMilliseconds);
        double fun = HomeLife.Value(world, members[0], "fun", world.CurrentDate.TotalMilliseconds)!.Value;
        BillToday(world, home, Spare);
        var surplus = CareerWork.CatalogOf(world)!.FindBill(Spare)!.Surplus!;
        long all = Coins(world), till = paper.Treasury.Amount, purse = world.FindCity(home.City)!.Treasury.Amount, rich = members.Sum(n => n.Wallet.Amount), due = (long)((rich - 4000L * members.Count) * 0.05);

        CareerWork.TickBills(world, Ctx(world), BillTime(world));

        Assert.True(due > 0);
        Assert.Equal(rich - due, members.Sum(n => n.Wallet.Amount));
        long tax = (long)(due * surplus.SalesTax);
        Assert.Equal(till + (long)((due - tax) * surplus.PayTo.Single(p => p.LocationType == Newspaper).Share), paper.Treasury.Amount);
        Assert.Equal(purse + tax, world.FindCity(home.City)!.Treasury.Amount); // a cidade só fica com o imposto da compra
        Assert.Equal(all, Coins(world));
        Assert.True(HomeLife.Value(world, members[0], "fun", world.CurrentDate.TotalMilliseconds) > fun);
    }

    [Fact]
    public void A_house_without_money_to_spare_spends_nothing()
    {
        var world = Town();
        var (home, members) = House(world, 4000);
        BillToday(world, home, Spare);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        Assert.Equal(4000L * members.Count, members.Sum(n => n.Wallet.Amount));
        Assert.Equal(0, world.Careers!.BillOf(home.Id.Value, Spare)!.Open);
    }

    [Fact]
    public void A_shop_with_nobody_working_sells_nothing_and_the_house_keeps_that_part()
    {
        var world = Town();
        var (home, members) = House(world, 10_000);
        var paper = Place(world, Newspaper);
        Empty(world, paper);
        BillToday(world, home, Spare);
        long till = paper.Treasury.Amount, all = Coins(world), rich = members.Sum(n => n.Wallet.Amount);
        double open = CareerWork.CatalogOf(world)!.FindBill(Spare)!.Surplus!.PayTo.Where(p => p.LocationType != Newspaper).Sum(p => p.Share);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        Assert.Equal(till, paper.Treasury.Amount);
        Assert.InRange(rich - members.Sum(n => n.Wallet.Amount), 1, (long)(6000L * members.Count * 0.05 * open) + 1);
        Assert.Equal(all, Coins(world));
    }

    /// <summary>Tudo fechado: não há passeio, nem gasto, nem diversão, nem moeda para a bolsa. Vale também para a conta que já estava aberta.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(500)]
    public void With_every_shop_shut_the_house_spends_nothing_and_gains_nothing(long billed)
    {
        var world = Town();
        var (home, members) = House(world, 10_000);
        foreach (var payee in CareerWork.CatalogOf(world)!.FindBill(Spare)!.Surplus!.PayTo)
            foreach (var place in world.Workplaces.Where(w => w.LocationType.Id == payee.LocationType || payee.Also?.Contains(w.LocationType.Id) == true)) Empty(world, place);
        foreach (var n in members) HomeLife.Add(world, n, "fun", -60, world.CurrentDate.TotalMilliseconds);
        double fun = HomeLife.Value(world, members[0], "fun", world.CurrentDate.TotalMilliseconds)!.Value;
        BillToday(world, home, Spare);
        var state = world.Careers!.BillOf(home.Id.Value, Spare)!;
        if (billed > 0) (state.Open, state.DueMs, state.NextIssueDay) = (billed, BillTime(world), 28);
        long rich = members.Sum(n => n.Wallet.Amount), purse = world.FindCity(home.City)!.Treasury.Amount;
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        Assert.Equal(0, state.Open);
        Assert.Equal(rich, members.Sum(n => n.Wallet.Amount));
        Assert.Equal(purse, world.FindCity(home.City)!.Treasury.Amount);
        Assert.Equal(fun, HomeLife.Value(world, members[0], "fun", world.CurrentDate.TotalMilliseconds)!.Value, 6);
    }

    /// <summary>A casa de cada cidade gasta no negócio da cidade dela: o jornal de Centrolândia faz o papel do de Megalópolis para quem mora lá, e fechado o dela, vale o de fora.</summary>
    [Fact]
    public void Each_town_spends_in_its_own_shops_of_the_same_kind()
    {
        var world = Town("campina-do-poente");
        var bill = CareerWork.CatalogOf(world)!.FindBill(Spare)!;
        var (mine, other) = (world.Workplaces.Single(w => w.LocationType.Id == 179), Place(world, Newspaper));
        Assert.NotEqual(mine.City, other.City);
        var home = world.Households.First(h => !h.IsEmpty && h.City == mine.City);
        long[] Paid()
        {
            var before = (mine.Treasury.Amount, other.Treasury.Amount);
            Assert.True(SpareMoney.PayOut(world, bill, home, 10_000, world.CurrentDate.TotalMilliseconds) > 0);
            return [mine.Treasury.Amount - before.Item1, other.Treasury.Amount - before.Item2];
        }

        Assert.True(Paid() is [> 0, 0]);
        Empty(world, mine);
        Assert.True(Paid() is [0, > 0]);
    }

    /// <summary>A casa com alguém conduzido por um jogador: nenhum passeio sai sozinho, e o imposto sobre a poupança vem escrito na conta, que espera por ele.</summary>
    [Fact]
    public void The_players_house_sees_the_savings_tax_written_in_the_bill()
    {
        var world = Town();
        var (home, members) = House(world, 100_000);
        Assert.True(members[0].Incarnate("jogador").IsSuccess);
        world.Careers!.CityTaxes = [new CityTax { City = home.City.Value, Pm = 1000, ToldPm = 1000 }];
        BillToday(world, home, CityBill);
        world.Careers.AddBill(new BillState { Household = home.Id.Value, Bill = Spare, NextIssueDay = 0 });
        long rich = members.Sum(n => n.Wallet.Amount);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        Assert.Equal(rich, members.Sum(n => n.Wallet.Amount));
        Assert.Equal(0, world.Careers.BillOf(home.Id.Value, Spare)!.Open);
        var state = world.Careers.BillOf(home.Id.Value, CityBill)!;
        Assert.True(state.SavingsTax > 0);
        Assert.Equal(CareerWork.CatalogOf(world)!.FindBill(CityBill)!.Fixed, state.Open - state.SavingsTax);
        Assert.Contains(world.Careers.Notices, n => n.Kind == "bill-issued" && n.Text.Contains($"{state.SavingsTax} são imposto sobre a poupança da casa.", StringComparison.Ordinal));
        Assert.Equal(state.SavingsTax, CareerViews.Of(world, members[0])!.Bills.Single(b => b.Id == CityBill).SavingsTax);

        var back = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world)); // salvar e carregar guarda o imposto, a conta e o quadro dos locais
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(back));
        Assert.Equal(1000, CityBudget.PmOf(back, back.FindCity(home.City)!));
        Assert.Equal(1000, back.Careers!.CityTaxes![0].ToldPm);
        Assert.Equal(state.SavingsTax, back.Careers.BillOf(home.Id.Value, CityBill)!.SavingsTax);
        Assert.Equal(world.Careers.Posts!.Count, back.Careers.Posts!.Count);
        Assert.True(CareerWork.PayBill(world, Ctx(world), members[0], CityBill, BillTime(world)).IsSuccess);
        Assert.Equal(0, state.SavingsTax);
    }

    /// <summary>A notícia sai quando o imposto começa, a cada quarto do teto e quando acaba; e perto da reserva ele não sobe e desce todo mês.</summary>
    [Fact]
    public void The_news_tells_when_the_tax_starts_and_ends_and_it_does_not_flicker()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var (rules, city) = (catalog.CityBudget!, BigCity(world));
        foreach (var place in world.Workplaces.Where(w => w.City == city.Id)) place.TryDebitTreasury(place.Treasury); // ninguém a cobrar: a bolsa é a que o teste põe
        Spend(world, city.Id, 30_000);
        long target = 30_000L * rules.ReserveDays / world.Calendar.DaysPerMonth;
        var log = new Log();
        long day = rules.FirstDay;
        void Month(double full)
        {
            city.TryDebitTreasury(city.Treasury);
            city.CreditTreasury(new Money((long)(target * full)));
            CityBudget.Tick(world, Ctx(world, log), catalog, day);
            day += rules.EveryDays;
        }

        string[] News() => log.Events.Where(e => e.Kind == WorldEventKind.CityTaxChanged && e.Payload.StartsWith(city.Id.Value.ToString(), StringComparison.Ordinal)).Select(e => e.Payload.Split('|')[^1]).ToArray();
        for (int i = 0; i < 6; i++) Month(i % 2 == 0 ? 0.98 : 1.0); // falta menos de um passo: nada
        Assert.Empty(News());
        for (int i = 0; i < 8; i++) Month(0.5);
        Assert.Equal(["comecou", "subiu"], News());
        int pm = CityBudget.PmOf(world, city);
        for (int i = 0; i < 6; i++) Month(1 - (pm + (i % 2 == 0 ? 20 : -20)) / 1000.0); // a bolsa oscila em volta do mesmo ponto: o imposto fica
        Assert.Equal(pm, CityBudget.PmOf(world, city));
        for (int i = 0; i < 9; i++) Month(1.1);
        Assert.Equal(["comecou", "subiu", "baixou", "acabou"], News());
    }

    /// <summary>Dois quartéis da mesma cidade: o repasse se divide pelo quadro; o que está com o caixa abaixo de um ano de folha recebe ao menos a folha da semana.</summary>
    [Fact]
    public void A_short_service_gets_its_payroll_and_a_full_one_no_more_than_that()
    {
        var world = Town("campina-do-poente");
        var catalog = CareerWork.CatalogOf(world)!;
        var service = catalog.PublicServices!.Single(s => s.EmployerType == 30);
        var stations = world.Workplaces.Where(w => w.LocationType.Id == 30 && w.MaxVacancies is 6 or 8).OrderBy(w => w.MaxVacancies).ToList();
        long week = catalog.Rules.WeekDays;
        long Payroll(Workplace w) => CareerWork.WeeklyWages(world.Careers!, catalog, w.Id.Value) * service.EveryDays / week;
        long Share(Workplace w)
        {
            var same = stations.Where(o => o.City == w.City).ToList();
            return ServiceIncome.Served(world, service, world.FindCity(w.City)!) * service.PerPerson * world.Careers!.StaffOf(w.Id.Value) / same.Sum(o => world.Careers.StaffOf(o.Id.Value));
        }

        long[] Paid()
        {
            var before = stations.Select(w => w.Treasury.Amount).ToArray();
            ServiceIncome.PayPublicServices(world, Ctx(world), catalog, service.FirstDay);
            return stations.Select((w, i) => w.Treasury.Amount - before[i]).ToArray();
        }

        foreach (var city in world.Cities) city.CreditTreasury(new Money(1_000_000));
        Assert.Equal([6, 8], stations.Select(w => world.Careers!.StaffOf(w.Id.Value)));
        foreach (var w in stations) w.CreditTreasury(new Money(5_000_000));
        Assert.Equal(stations.Select(w => Math.Min(Share(w), Payroll(w))), Paid()); // com reserva de sobra, no máximo a folha
        foreach (var w in stations) w.TryDebitTreasury(w.Treasury);
        long all = Coins(world);
        Assert.Equal(stations.Select(w => Math.Max(Share(w), Payroll(w))), Paid()); // com o caixa baixo, ao menos a folha
        Assert.Equal(all, Coins(world));
    }

    /// <summary>A bolsa que não cobre o repasse não cria moeda: cada serviço leva a mesma parte, a cidade avisa uma vez, e avisa de novo quando volta a pagar com folga.</summary>
    [Fact]
    public void A_purse_that_cannot_pay_cuts_every_service_alike_and_tells_it_once()
    {
        var world = Town("campina-do-poente");
        var catalog = CareerWork.CatalogOf(world)!;
        var city = BigCity(world);
        var types = catalog.PublicServices!.Select(s => s.EmployerType).ToHashSet();
        var places = world.Workplaces.Where(w => w.City == city.Id && types.Contains(w.LocationType.Id)).ToList();
        long day = catalog.PublicServices!.Max(s => s.FirstDay);
        var sink = new Log();
        long[] Pay(long purse)
        {
            city.TryDebitTreasury(city.Treasury);
            city.CreditTreasury(new Money(purse + CareerWork.PensionReserve(world, catalog, city)));
            foreach (var w in places) w.TryDebitTreasury(w.Treasury);
            long all = Coins(world);
            ServiceIncome.PayPublicServices(world, new TickContext(world, world.Rng, world.Scheduler, sink), catalog, day);
            Assert.Equal(all, Coins(world));
            return places.Select(w => w.Treasury.Amount).ToArray();
        }

        List<string> Told() => sink.Events.Where(e => e.Kind == WorldEventKind.CityTaxChanged && e.Payload.StartsWith(city.Id.Value.ToString(), StringComparison.Ordinal)).Select(e => e.Payload.Split('|')[5]).ToList();
        var full = Pay(10_000_000);
        Assert.True(full.Count(c => c > 0) > 1);
        Assert.Empty(Told());

        var half = Pay(full.Sum() / 2);
        for (int i = 0; i < full.Length; i++) Assert.InRange(half[i], full[i] / 2 - 1, full[i] / 2 + 1);
        Pay(full.Sum() / 2);
        Pay(full.Sum() + 1); // paga tudo, mas sem folga: ainda não é notícia
        Assert.Equal(["cortou"], Told());
        Pay(full.Sum() * 3);
        Assert.Equal(["cortou", "repos"], Told());
    }

    private static void Empty(WorldState world, Workplace place)
    {
        foreach (var job in world.Careers!.Jobs.Where(j => j.Employer == place.Id.Value).ToList()) world.Careers.RemoveJob(job.Npc);
    }

    [Fact]
    public void A_short_purse_raises_the_tax_slowly_and_only_idle_money_pays()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var (rules, city) = (catalog.CityBudget!, BigCity(world));
        Spend(world, city.Id, 400_000);
        city.TryDebitTreasury(city.Treasury);
        var (corporation, hospital) = (Place(world, Corporation), Place(world, Hospital));
        hospital.CreditTreasury(new Money(5_000_000)); // o serviço que a cidade paga não paga imposto
        var small = Place(world, 28);
        long all = Coins(world), rich = corporation.Treasury.Amount, clinic = hospital.Treasury.Amount, shop = small.Treasury.Amount;
        var log = new Log();
        long day = rules.FirstDay;
        for (int i = 1; i <= 5; i++, day += rules.EveryDays)
        {
            CityBudget.Tick(world, Ctx(world, log), catalog, day);
            Assert.Equal(i * rules.StepPm, CityBudget.PmOf(world, city));
        }

        Assert.True(corporation.Treasury.Amount < rich);
        Assert.Equal(clinic, hospital.Treasury.Amount);
        Assert.Equal(shop, small.Treasury.Amount); // abaixo do que a regra deixa guardar
        Assert.Equal(all, Coins(world));
        var news = Assert.Single(log.Events, e => e.Kind == WorldEventKind.CityTaxChanged && e.Payload.StartsWith(city.Id.Value.ToString(), StringComparison.Ordinal));
        Assert.EndsWith("|comecou", news.Payload);
    }

    [Fact]
    public void A_full_purse_lowers_the_tax_back_to_nothing()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var (rules, city) = (catalog.CityBudget!, BigCity(world));
        world.Careers!.CityTaxes = [new CityTax { City = city.Id.Value, Pm = rules.StepPm }];
        long rich = Place(world, Corporation).Treasury.Amount;
        CityBudget.Tick(world, Ctx(world), catalog, rules.FirstDay);
        Assert.Equal(0, CityBudget.PmOf(world, city));
        Assert.Equal(rich, Place(world, Corporation).Treasury.Amount);
        Assert.Equal(1, CityBudget.ContractShare(world, catalog, city));
    }

    [Theory]
    [InlineData(100_000, true)]
    [InlineData(5_000, false)]
    public void Only_the_house_with_high_savings_sees_a_dearer_city_bill(long each, bool dearer)
    {
        var world = Town();
        var (home, members) = House(world, each);
        world.Careers!.CityTaxes = [new CityTax { City = home.City.Value, Pm = 1000 }];
        BillToday(world, home, CityBill);
        long before = members.Sum(n => n.Wallet.Amount);
        CareerWork.TickBills(world, Ctx(world), BillTime(world));
        var state = world.Careers.BillOf(home.Id.Value, CityBill)!;
        long charged = state.Open + state.Paid, usual = CareerWork.CatalogOf(world)!.FindBill(CityBill)!.Fixed;
        Assert.Equal(dearer, charged > usual);
        Assert.True(charged >= usual);
        Assert.True(members.Sum(n => n.Wallet.Amount) <= before);
    }

    [Fact]
    public void A_short_purse_hires_less_from_outside_up_to_the_limit()
    {
        var world = Town();
        var catalog = CareerWork.CatalogOf(world)!;
        var city = BigCity(world);
        world.Careers!.CityTaxes = [new CityTax { City = city.Id.Value, Pm = 1000 }];
        Assert.Equal(1 - catalog.CityBudget!.ContractCut, CityBudget.ContractShare(world, catalog, city), 9);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_pension_an_empty_village_cannot_pay_comes_from_the_rich_neighbour(bool budget)
    {
        var root = Json();
        if (!budget) root["Careers"]!["cityBudget"] = null;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var catalog = CareerWork.CatalogOf(world)!;
        var big = BigCity(world);
        var old = world.Npcs.First(n => n.Household is { } h && world.FindHousehold(h)!.City != big.Id && n.AgeYears(world.CurrentDate) >= catalog.Pension!.MinAgeYears);
        var home = world.FindCity(world.FindHousehold(old.Household!.Value)!.City)!;
        foreach (var city in world.Cities) if (city.Id != big.Id) city.TryDebitTreasury(city.Treasury);
        var (wallet, rich, all) = (old.Wallet.Amount, big.Treasury.Amount, Coins(world));

        CareerWork.PayPensions(world, Ctx(world), catalog, catalog.Pension!.FirstDay, 0);

        Assert.Equal(budget ? wallet + catalog.Pension.Amount : wallet, old.Wallet.Amount);
        Assert.Equal(0, home.Treasury.Amount);
        Assert.Equal(budget, big.Treasury.Amount < rich);
        Assert.Equal(all, Coins(world));
    }

    [Theory]
    [InlineData("reserveDays", "0")]
    [InlineData("companyPerYear", "1.5")]
    [InlineData("houseBill", "\"aluguel\"")]
    public void A_wrong_budget_is_refused(string key, string value)
    {
        var root = Json();
        var budget = JsonNode.Parse(File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scenarios", "catalog", "hero-trades.json")))!["Careers"]!["cityBudget"]!.DeepClone();
        budget[key] = JsonNode.Parse(value);
        root["Careers"]!["cityBudget"] = budget;
        Assert.Contains("cityBudget", ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Error);
    }

    [Fact]
    public void A_world_without_the_blocks_keeps_no_tax_state()
    {
        var root = Json();
        root["Careers"]!["cityBudget"] = null;
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var catalog = CareerWork.CatalogOf(world)!;
        Assert.Null(catalog.CityBudget);
        CityBudget.Tick(world, Ctx(world), catalog, 112);
        Assert.Null(world.Careers!.CityTaxes);
        Assert.Equal(1, CityBudget.ContractShare(world, catalog, BigCity(world)));
    }
}
