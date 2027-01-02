using System.Globalization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Houses;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Economy.Venture;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Favors;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#955, #1065: o que o jogador pede à vida: namorar, casar, separar-se, ter um filho, acolher, emprestar (à pessoa ao lado) e mudar de cidade, abrir um
/// negócio, ocupar, encomendar e consertar casa (de si). A oferta só lista o que cabe; quem decide é a regra do morador, e a recusa diz por quê.</summary>
internal static class LifeRequests
{
    internal const string Kind = "life";

    /// <summary>O alvo de quem decide por si (há pessoa com id 0).</summary>
    internal const long Self = -1;

    private const string ReportRacket = "report-racket";

    /// <summary>As partes da carteira que a roda sugere emprestar.</summary>
    private static readonly int[] LendParts = [10, 4, 2];

    internal static List<OfferUse> WithPerson(WorldState world, Npc npc, Npc other)
    {
        var uses = new List<OfferUse>();
        var now = world.CurrentDate;
        bool grown = Grown(world, npc), otherGrown = Grown(world, other);
        void Add(string verb, string text) => uses.Add(new OfferUse(verb, text, 0, null, false));
        Extraordinary.Study.StudyWheel.WithPerson(world, npc, other, uses); // #1371
        if (grown && otherGrown)
        {
            if (npc.Spouse == other.Id)
            {
                if (npc.Sex != other.Sex && LifeOffers.Agreed(world, npc, LifeOfferActs.Child, other.Id.Value) is null) Add("child", "Propor ter um filho");
                Add("separate", "Separar-se");
            }
            else if (npc.CourtingWith == other.Id) Add("marry", "Pedir em casamento");
            else if (npc.CourtingWith is null && CourtshipSystem.IsSingle(npc, world) && CourtshipSystem.Reject(npc, other, now, world.PopulationRules) is null) Add("court", "Pedir em namoro");
            if (world.CreditOn)
                foreach (long amount in LendParts.Select(p => npc.Wallet.Amount / p).Where(a => a > 0).Distinct())
                    Add(string.Create(CultureInfo.InvariantCulture, $"lend:{amount}"), $"Emprestar {amount} moedas");
        }
        else if (grown && NeedsHome(world, npc, other)) Add("takein", $"Acolher {(other.Sex == Sex.Female ? "a menina" : "o menino")}");
        if (other.ControllerId is null && PowerLessons.Aware(npc, other)) // quem outro jogador conduz não ensina nem aprende sem ele mandar; #1444: um pedido por poder que se pode aprender
        {
            foreach (var power in PowerLessons.Teachable(world, other, npc)) Add($"{PowerLessons.Learn}:{power.Id}", $"Pedir que ensine: {PowerLessons.NameOf(power)}");
            foreach (var power in PowerLessons.Teachable(world, npc, other)) Add($"{PowerLessons.Teach}:{power.Id}", $"Oferecer-se para ensinar: {PowerLessons.NameOf(power)}");
        }
        foreach (var (favor, rule) in FavorBook.Here(world, npc, other)) Add(string.Create(CultureInfo.InvariantCulture, $"{FavorBook.Kind}:{favor.Id}"), $"{rule.Act} (o que você prometeu)"); // #1444
        foreach (var need in FavorBook.CouldAsk(world, npc, other))
        {
            string what = FavorBook.Rules.Find(need.Kind)!.Name.ToLowerInvariant();
            Add($"{FavorBook.AskFor}:{need.Kind}", $"Pedir ajuda: {what}");
            if (FavorBook.Offered(FavorBook.Rules, need.Kind, npc) is > 0 and var coins) Add($"{FavorBook.AskFor}:{FavorBook.Paying}{need.Kind}", $"Pedir ajuda: {what}, por {coins} moedas");
        }
        return uses;
    }

    internal static List<OfferUse> ForSelf(WorldState world, Npc npc)
    {
        var uses = new List<OfferUse>();
        void Add(string verb, string text) => uses.Add(new OfferUse(verb, text, 0, null, false));
        if (npc.Service is not null) Add("quit-service", "Deixar o serviço e voltar para casa"); // #192: serve-se desde antes de crescer
        Extraordinary.Study.StudyWheel.ForSelf(world, npc, uses); // #1371
        Railways.RailTrips.ForSelf(world, npc, uses); // #1505
        if (LivingWorld.Simulation.Extraordinary.Realtime.PowerSickness.CareOffer(world, npc) is { } treats) Add(LivingWorld.Simulation.Extraordinary.Realtime.PowerSickness.CareVerb, treats); // #1323
        Transit.TransitRides.ForSelf(world, npc, uses); // #1367
        if (LifeOffers.OpenOf(world, npc, LifeOfferActs.Racket) is not null) Add(ReportRacket, "Denunciar à guarda quem cobra proteção"); // #1504
        if (!Grown(world, npc)) return uses;
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        if (world.FindActiveCity(npc.City) is { } city && world.StreetsOn)
        {
            if (home is { IsHomeless: true } && ShelterSystem.PlaceFor(world, home) is not null) Add("shelter", "Levantar um abrigo para a família");
            if (home is null || home.IsHomeless || home.Dwelling is null)
                foreach (var house in BuildWorks.VacantHouses(world, city).Where(b => !world.TenureOn || home is null || BuildWorks.DealFor(world, home, b, npc) is not null).Take(5))
                    Add($"occupy:{house.Id.Value}", $"Ocupar a casa vazia em {house.Position!.Value.X}, {house.Position.Value.Y}{Cost(world, home, house, npc)}");
            else if (world.TenureOn) // #171: a casa que já é dele (herdada, comprada) e está vazia: mudar é ordem dele
                foreach (var house in BuildWorks.VacantHouses(world, city).Where(b => world.Titles?.HomeOf(b.Id.Value)?.Owner == npc.Id.Value))
                    Add($"occupy:{house.Id.Value}", $"Mudar para a sua casa em {house.Position!.Value.X}, {house.Position.Value.Y}");
            if (home is not null && !HasOwnHouse(world, home) && !world.Ground!.Builds.Exists(w => w.Household == home.Id.Value && w.Kind == BuildKind.House))
            {
                Add("house-price", "Ver quanto custa uma casa");
                Add("house-build", $"Encomendar uma casa (cerca de {BuildWorks.PriceOf(world, city)} moedas)");
            }
            // #754: a casa interditada segue sendo a que ele pode mandar consertar
            if ((LivingWorld.Simulation.Fire.FireHomes.ClosedHomeOf(world, home) ?? home?.Dwelling) is { } mine && world.FindBuilding(mine) is { DamagePm: > 0, UnderWork: null } broken && !world.Ground!.Builds.Exists(w => w.Building == mine.Value))
                Add($"repair:{mine.Value}", $"Consertar a casa (cerca de {RepairWorks.CostOf(world, broken.DamagePm)} moedas)");
        }
        LodgingRequests.Offer(world, npc, home, Add); // #941: o quarto da pensão
        foreach (var (building, host) in OpenHouses.AtDoor(world, npc)) // #186: à porta de uma casa que atende
        {
            var house = building.Open!;
            var (hungry, price) = OpenHouses.Order(world, npc, world.CurrentDate.TotalHours, house);
            if (house.Seats > 0) Add($"table:{building.Id.Value}", hungry ? $"Comer à mesa da casa ({price} moedas)" : $"Beber um copo à mesa da casa ({price} moedas)");
            if (house.Seats > 0 && OpenHouses.ToTake(world, npc, house, host) is { Units: > 0 } take) Add($"door:{building.Id.Value}", $"Levar {take.Units} porções de comida ({take.Cost} moedas)");
            if (home is not null && OpenHouses.NightAt(world, npc, home, building) is { } nightly) Add($"night:{building.Id.Value}", $"Alugar a cama por esta noite ({nightly} moedas ao acordar)");
        }
        if (world.CityRules.Enabled)
            foreach (var other in world.ActiveCities().Where(c => c.Id != npc.City).OrderBy(c => c.Id.Value))
                Add($"move:{other.Id.Value}", $"Mudar para {other.Name}");
        if (Venture(world, npc) is { } trade) Add($"venture:{trade.LocationTypeId}", "Abrir um negócio do seu ofício");
        return uses;
    }

    private static string Cost(WorldState world, Household? home, LivingWorld.Domain.Cities.Buildings.Building house, Npc npc) =>
        home is null || !world.TenureOn ? "" : BuildWorks.DealFor(world, home, house, npc) switch
        {
            { Kind: "venda" } sale => $" (compra: {sale.Price} moedas)",
            { Kind: "aluguel" } let => $" (aluguel: {let.Rent} por mês)",
            _ => " (sem custo)",
        };

    private static bool HasOwnHouse(WorldState world, Household home) => home.Dwelling is { } d
        && !world.Households.Any(o => o.Id != home.Id && !o.IsEmpty && o.Dwelling == d && LivingWorld.Simulation.Economy.Tenure.Deeds.Before(world, o, home)) && PlayerInteractions.OwnedHome(world, d);

    private static bool Grown(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder;

    /// <summary>A criança sem pai nem mãe vivos que não mora com um parente.</summary>
    private static bool NeedsHome(WorldState world, Npc npc, Npc child) =>
        world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) == LifeStage.Child && (child.Household is null || child.Household != npc.Household)
        && !Alive(world, child.MotherId) && !Alive(world, child.FatherId)
        && !OrphanCareSystem.KinIds(world, child).Any(k => k != npc.Id && world.FindNpc(k) is { IsAlive: true } kin && kin.Household is not null && kin.Household == child.Household && Grown(world, kin));

    private static bool Alive(WorldState world, NpcId? id) => id is { } someone && world.FindNpc(someone) is { IsAlive: true };

    private static VentureTrade? Venture(WorldState world, Npc npc)
    {
        if (!world.EconomyRules.Enabled || world.EconomyRules.Venture is not { LocationTypeIds.Count: > 0 } rules || BuildWorks.HasWorkshop(world, npc)
            || world.Workplaces.Any(w => w.Owner == npc.Id && !w.Closed)) return null;
        foreach (int type in rules.LocationTypeIds.Distinct().OrderBy(t => t))
            if (VentureTrade.Of(world, world.SkillsFor(ScenarioRunner.DefaultSkillsRules), type) is { } trade && LivingWorld.Simulation.Population.Trades.TradeWork.Practises(world, npc, trade.Profession.Id) && npc.Skills.Get(trade.Skill) >= rules.MinSkill) return trade;
        return null;
    }

    /// <summary>Faz o que o jogador pediu; o erro diz por que não, e o mundo fica como estava.</summary>
    internal static Result<string> Do(WorldState world, TickContext ctx, Npc npc, long target, string verb)
    {
        var other = target >= 0 ? world.FindNpc(new NpcId(target)) : null;
        if (!(other is null ? ForSelf(world, npc) : WithPerson(world, npc, other)).Exists(u => u.Id == verb)) return No("isto não cabe agora");
        string head = verb.Split(':')[0], arg = verb.Contains(':') ? verb[(head.Length + 1)..] : "";
        if (Extraordinary.Study.StudyWheel.Owns(head)) return Extraordinary.Study.StudyWheel.Do(world, ctx, npc, other, head, arg); // #1371
        if (head == Transit.TransitRides.Verb) return Transit.TransitRides.Board(world, ctx, npc, arg); // #1367
        if (head == Railways.RailTrips.Verb) return Railways.RailTrips.Board(world, ctx, npc, arg); // #1505
        switch (head)
        {
            case ReportRacket: // #1504
                var demand = LifeOffers.OpenOf(world, npc, LifeOfferActs.Racket)!;
                LifeOffers.Lapse(world, ctx, demand);
                bool? heard = world.FindNpc(new NpcId(demand.From!.Value)) is { } thug ? Organizations.Rackets.PlayerReports(world, ctx, npc, thug, demand.Subject, demand.Amount) : null;
                return heard is { } noted ? Said("done", noted ? "A guarda anotou a queixa, com o nome de quem cobrava." : "A guarda não quis anotar, e a família ficou sabendo.")
                    : Said("refused", "Essa cobrança já não vale, e não há o que anotar.");
            case "court":
                if (CourtshipSystem.Wish(world, other!, npc).No is { } veto) return Said("refused", veto switch
                {
                    CourtshipRejectionReason.SemMeios => $"{other!.Name} gosta de você, mas acha que vocês ainda não têm com que montar casa.",
                    CourtshipRejectionReason.NaoQuerCasar => $"{other!.Name} gosta de você, mas ainda não pensa em casar.",
                    CourtshipRejectionReason.MesmoNome => $"{other!.Name} estranha vocês terem o mesmo nome de família.",
                    CourtshipRejectionReason.SemAfinidade => $"{other!.Name} ainda não gosta de você o bastante.",
                    _ => $"{other!.Name} não pode namorar você.",
                });
                return Done(CourtshipSystem.Begin(world, ctx, npc, other!), $"{other!.Name} aceitou namorar você.");
            case "marry":
                if (LifeOffers.OpenOf(world, npc, LifeOfferActs.Marriage, other!.Id.Value) is not { } open)
                    return Said("refused", $"{other.Name} quer conhecer você melhor: o namoro dura {world.FamilyRules.CourtshipDurationDays} dias antes do casamento.");
                return LifeOffers.Answer(world, ctx, npc, open.Id, LifeOffers.AcceptVerb) is { IsSuccess: false } not ? not : Said("done", $"Você e {other.Name} casaram.");
            case "separate":
                var harm = OrderHarm.Hurt(other!);
                if (PlayerOrders.Refusal(world, ctx, npc, harm, $"não deixa {other!.Name}") is { } no) return Result<string>.Fail(no);
                UnionDissolution.Separate(world, ctx, npc, other, world.FamilyRules.Unions.ModeFor(ctx.OneShot($"life-separate-{npc.Id.Value}-{ctx.CurrentTick}").NextDouble()));
                PlayerOrders.Objection(world, ctx, npc, harm);
                return Said("done", $"Você se separou de {other.Name}.");
            case "child":
                if (HouseholdMeans.FirstBirthReadiness(world, npc, other!, npc.Household is { } hh ? world.FindHousehold(hh) : null) <= 0.5)
                    return Said("refused", $"{other!.Name} prefere esperar: falta trabalho ou comida em casa.");
                LifeOffers.Agree(world, npc, LifeOfferActs.Child, other!.Id.Value, 0, 0, ctx.CurrentTick + (long)LifeOffers.RulesOf(world).ChildMonths * world.Calendar.HoursPerMonth);
                return Said("done", $"Você e {other.Name} vão tentar ter um filho.");
            case PowerLessons.Learn or PowerLessons.Teach: // #1444: a mesma regra dos moradores entre si; aqui é o jogador que pede ou oferece
                bool learns = head == PowerLessons.Learn;
                if (learns && !PowerLessons.Willing(world, other!, npc)) return Said("refused", $"{other!.Name} não tem confiança em você para isso.");
                if (!learns && !PowerLessons.Willing(world, other!, npc)) return Said("refused", $"{other!.Name} não quer aprender com você.");
                PowerLessons.Give(world, ctx, learns ? other! : npc, learns ? npc : other!, arg);
                return Said("done", learns ? $"{other!.Name} mostrou a você como lidar com o poder." : $"Você mostrou a {other!.Name} como lidar com o poder.");
            case FavorBook.Kind: // #1444: cumprir o que se prometeu, ou pedir o que falta
                return FavorBook.Act(world, ctx, npc, other!, long.Parse(arg, CultureInfo.InvariantCulture)) is { } did && did.IsSuccess ? Said("done", did.Value!) : did;
            case FavorBook.AskFor:
                return FavorBook.PlayerAsks(world, ctx, npc, other!, arg);
            case "takein":
                return Done(LifeOfferActs.TakeIn(world, ctx, npc, other!), $"{other!.Name} agora mora com você.");
            case "lend":
                return LendTo(world, ctx, npc, other!, long.Parse(arg, CultureInfo.InvariantCulture));
            case "occupy":
                return Done(Occupy(world, ctx, npc, long.Parse(arg, CultureInfo.InvariantCulture)), "Vocês se mudaram para a casa.");
            case LodgingRequests.RoomVerb:
                return Done(Ordered(world, ctx, npc, "não se muda", () => LodgingRequests.Take(world, npc, arg)), "O quarto é de vocês. O aluguel sai da carteira de quem chefia a casa, uma vez por mês.");
            case LodgingRequests.LeaveVerb:
                return Done(Ordered(world, ctx, npc, "não se muda", () => LodgingRequests.Leave(world, npc)), "Você saiu do quarto. O aluguel parou.");
            case "shelter":
                return Done(Ordered(world, ctx, npc, "não levanta o abrigo", () => ShelterSystem.Raise(world, ctx, world.FindHousehold(npc.Household!.Value)!)), "O abrigo está de pé: vocês dormem no chão, sem o vento e a chuva.");
            case "table" or "door":
                long at = long.Parse(arg, CultureInfo.InvariantCulture);
                return Done(OpenHouses.Buy(world, npc, at, goods: head == "door", long.MaxValue, ctx.CurrentTick), head == "door" ? "A comida vai para a sua despensa." : "Você foi atendido à mesa.");
            case "night":
                LifeOffers.Agree(world, npc, LifeOfferActs.Night, null, long.Parse(arg, CultureInfo.InvariantCulture), NightPrice(world, npc, arg), ctx.CurrentTick + world.Calendar.HoursPerDay);
                return Said("done", "A cama é sua por esta noite: deite-se aqui para dormir.");
            case "repair":
                return Done(Mend(world, ctx, npc, long.Parse(arg, CultureInfo.InvariantCulture)), "A obra do conserto abriu; você paga conforme ela anda.");
            case "house-price" or "house-build":
                return OrderHouse(world, ctx, npc, build: head == "house-build");
            case "move":
                var to = LifeOfferActs.CityOf(world, arg);
                var home = npc.Household is { } own ? world.FindHousehold(own) : null;
                bool leads = home is { PendingRelocationCity: null } && (home.Head == npc.Id || npc.Spouse == home.Head);
                return Done(leads ? LifeOfferActs.MoveFamily(world, ctx, npc, home!, to) : LifeOfferActs.Leave(world, ctx, npc, to), leads ? "A família parte com você." : "Você partiu.");
            case "quit-service":
                ServiceSystem.End(world, ctx, npc, "saiu");
                return Said("done", "Você deixou o serviço, recebeu o que lhe deviam e voltou para casa.");
            case LivingWorld.Simulation.Extraordinary.Realtime.PowerSickness.CareVerb: // #1323
                var (unwell, cared) = LivingWorld.Simulation.Extraordinary.Realtime.PowerSickness.AskCare(world, ctx, npc);
                return Done(unwell, cared);
            case "venture":
                return OpenVenture(world, ctx, npc);
            default:
                return No("pedido desconhecido");
        }
    }

    /// <summary>O preço que a oferta disse: é o que a noite cobra.</summary>
    private static long NightPrice(WorldState world, Npc npc, string building) =>
        world.FindBuilding(new BuildingId(long.Parse(building, CultureInfo.InvariantCulture))) is { } house && npc.Household is { } h && world.FindHousehold(h) is { } home
            ? OpenHouses.NightAt(world, npc, home, house) ?? 0 : 0;

    private static Result<string> No(string why) => Result<string>.Fail($"{PlayerCommands.Conflict} {why}");

    /// <summary>A resposta de outra pessoa não é erro: o cliente a mostra como fala.</summary>
    private static Result<string> Said(string outcome, string text) => Result<string>.Ok($"{outcome}|{text}");

    private static Result<string> Done(string? why, string text) => why is null ? Said("done", text)
        : why.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal) ? Result<string>.Fail(why) : No(why);

    private static readonly OrderHarm Harmless = new([]);

    /// <summary>As ordens da casa (#1065) passam pela vontade de quem é possuído, como vender a casa: recusa antes, objeção depois.</summary>
    private static string? Ordered(WorldState world, TickContext ctx, Npc npc, string what, Func<string?> act)
    {
        if (PlayerOrders.Refusal(world, ctx, npc, Harmless, what) is { } no) return no;
        if (act() is { } why) return why;
        PlayerOrders.Objection(world, ctx, npc, Harmless);
        return null;
    }

    internal static string? Occupy(WorldState world, TickContext ctx, Npc npc, long building, long? most = null) => Ordered(world, ctx, npc, "não se muda",
        () => BuildWorks.Occupy(world, ctx, npc, npc.Household is { } h && world.FindHousehold(h) is { } home ? home : SoloHousehold.Found(world, npc), building, most));

    internal static string? Mend(WorldState world, TickContext ctx, Npc npc, long building) => Ordered(world, ctx, npc, "não conserta a casa",
        () => RepairWorks.Order(world, ctx, npc, building));

    private static Result<string> OrderHouse(WorldState world, TickContext ctx, Npc npc, bool build)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home || world.FindActiveCity(npc.City) is not { } city) return No("você não tem família nesta cidade");
        var members = home.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive).ToList();
        var quote = new BuildWorks.HouseQuote();
        bool can = BuildWorks.StartHouse(world, ctx, city, home, members, npc.Id.Value, quote);
        long price = BuildWorks.PriceOf(world, city) + quote.Fee;
        if (!can) return No("não há lote de rua que caiba no que vocês têm");
        if (quote.Means < price) return No($"a casa custa cerca de {price} moedas, e vocês têm {quote.Means}");
        if (!build)
            return Said("done", $"Cerca de {price} moedas, pagas da sua carteira e da família conforme a obra anda. Lote em {quote.At!.Value.X}, {quote.At.Value.Y}; vocês têm {quote.Means}.");
        return Done(Ordered(world, ctx, npc, "não encomenda a casa", () => BuildWorks.StartHouse(world, ctx, city, home, members, npc.Id.Value) ? null : "a obra não abriu"),
            $"A obra abriu em {quote.At!.Value.X}, {quote.At.Value.Y}.");
    }

    /// <summary>Emprestar por iniciativa própria: só aceita quem está apertado e consegue pagar a parcela, como nos pedidos que o motor faz.</summary>
    private static Result<string> LendTo(WorldState world, TickContext ctx, Npc npc, Npc other, long amount)
    {
        var rules = world.EconomyRules.Credit!;
        if (LifeOfferActs.OwesFood(world, other)) return Said("refused", $"{other.Name} ainda deve um empréstimo e não quer outro antes de pagar.");
        long wage = other.Employer is null ? 0 : world.EconomyRules.WageByProfession.GetValueOrDefault(other.Profession.Id);
        if (other.Wallet.Amount >= VentureCapital.ReserveOf(world, world.EconomyRules.Venture!, other)) return Said("refused", $"{other.Name} agradece, mas não precisa.");
        var terms = Lending.TermsBetween(world, npc, other, amount, rules.FoodTermMonths);
        if (terms.Installment > rules.MaxInstallmentShare * wage) return Said("refused", $"{other.Name} não teria como pagar as parcelas de {terms.Installment} moedas.");
        Lending.Grant(world, ctx, terms, other, LoanPurpose.Food, workplace: 0);
        return Said("done", $"Você emprestou {amount} moedas a {other.Name}: {terms.TermMonths} parcelas de {terms.Installment}.");
    }

    private static Result<string> OpenVenture(WorldState world, TickContext ctx, Npc npc)
    {
        var rules = world.EconomyRules.Venture!;
        if (Venture(world, npc) is not { } trade) return No("o seu ofício não abre negócio aqui");
        var plan = VenturePlan.For(world, rules, trade, npc.City);
        if (plan.Margin <= 0) return No("a cidade não compraria o bastante para o negócio se pagar");
        var opened = VentureFounding.TryBuyClosed(world, ctx, rules, trade, plan, npc) ?? VentureFounding.TryFound(world, ctx, rules, trade, plan, npc);
        return opened is not null ? Said("done", "O negócio abriu.")
            : BuildWorks.HasWorkshop(world, npc) ? Said("done", "A obra da oficina começou.") : No("falta dinheiro, e ninguém empresta ou entra de sócio agora");
    }
}
