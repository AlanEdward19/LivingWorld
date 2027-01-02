using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Economy.Labor.Daily;
using LivingWorld.Simulation.Invention;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#955, #1088, #1065: cada tipo de proposta: a pergunta (chamada pelo sistema que decidiria pelo morador), o sim (a mesma função do morador, com a
/// mesma regra) e o não. O texto diz quem propõe, o que muda e quanto custa.</summary>
internal static class LifeOfferActs
{
    internal const string Debt = "debt", Courtship = "courtship", Marriage = "marriage", Shotgun = "wed-pregnancy", Child = "child", Move = "move-city", Emigrate = "emigrate",
        Orphan = "orphan", Partner = "partner", Lend = "lend", Pawn = "pawn", Job = "job", Site = "site", Day = "day", House = "house", Repair = "repair",
        Fish = "fish", Piece = "piece", Material = "material", Idea = "idea", Lodging = "lodging", Hosted = "hosted", Welcome = "welcome",
        Serve = "serve", Servant = "servant", Custom = "custom", NewTrade = "new-trade",
        Bed = "bed", Night = "night", Host = "host", Meal = "meal", Goods = "goods", Racket = "racket", Shark = "shark";

    private const string FoodLoan = "food";

    /// <summary>Quem um jogador conduz, em ordem de id; vazio (e sem custo) sem jogador.</summary>
    internal static IReadOnlyList<Npc> DrivenOf(WorldState world)
    {
        var driven = world.AliveNpcIndex.Driven;
        return driven.Count < 2 ? driven : [.. driven.OrderBy(n => n.Id.Value)];
    }

    private static string Coins(long amount) => amount == 1 ? "1 moeda" : string.Create(CultureInfo.InvariantCulture, $"{amount} moedas");

    private static string By(Npc who, string man, string woman) => Gendered.Pick(man, woman, who.Sex);

    // ---------------------------------------------------------------- família

    /// <summary>#1504: a família do crime cobra proteção da loja de quem um jogador conduz.</summary>
    internal static void AskRacket(WorldState world, Npc to, Npc from, long due, Workplace shop) => LifeOffers.Propose(world, Racket, to, from,
        $"{{who}} cobra {Coins(due)} de proteção da sua loja.", "Pagar sai do caixa da loja. Recusar, ou não responder, pode custar o que há nas prateleiras. Você também pode denunciar à guarda.",
        amount: due, subject: shop.Id.Value);

    /// <summary>#1504: a família do crime cobra a parcela do que emprestou a quem um jogador conduz.</summary>
    internal static void AskShark(WorldState world, Npc to, Npc from, long due, long balance) => LifeOffers.Propose(world, Shark, to, from,
        $"{{who}} veio cobrar {Coins(due)} do que você deve à família.", $"Você ainda deve {Coins(balance)}. Se não pagar, a dívida cresce, e quem cobra pode vir atrás de você.", amount: due);

    internal static void AskCourtship(WorldState world, Npc to, Npc from) => LifeOffers.Propose(world, Courtship, to, from,
        "{who} quer namorar você.", string.Create(CultureInfo.InvariantCulture, $"Vocês namoram por {world.FamilyRules.CourtshipDurationDays} dias; depois, a escolha de casar é sua."));

    internal static void AskMarriage(WorldState world, Npc to, Npc from, int months) =>
        AskMarriage(world, to, from, world.CurrentDate.TotalHours + (long)months * world.Calendar.HoursPerMonth);

    /// <summary>O pedido vale até a paciência de quem espera acabar (#1186): ela muda com o que ele vive, e o prazo do pedido de pé muda junto.</summary>
    internal static void AskMarriage(WorldState world, Npc to, Npc from, long untilTick, bool moves = true)
    {
        if (LifeOffers.OpenOf(world, to, Marriage, from.Id.Value) is { } open)
        {
            if (moves) LifeOffers.Until(world, open, untilTick);
        }
        else LifeOffers.Propose(world, Marriage, to, from, "{who} quer casar com você.", $"Vocês passam a morar juntos e a dividir a casa. {By(from, "Ele", "Ela")} espera a sua resposta só até o prazo; depois desiste e o namoro acaba.",
            untilTick: untilTick);
    }

    /// <summary>Quem esperava <paramref name="driven"/> desistiu: o pedido cai sem outra recusa.</summary>
    internal static void MarriageLapsed(WorldState world, TickContext ctx, Npc driven, Npc from)
    {
        if (LifeOffers.OpenOf(world, driven, Marriage, from.Id.Value) is { } open) LifeOffers.Lapse(world, ctx, open);
    }

    /// <summary>#192: a casa que precisa de braço chama quem um jogador conduz para servir nela por um ano.</summary>
    internal static void AskServe(WorldState world, Npc to, Npc head, Household host, long yearWage) => LifeOffers.Propose(world, Serve, to, head,
        "{who} chama você para servir na casa dela por um ano.".Replace("dela", By(head, "dele", "dela"), StringComparison.Ordinal),
        $"Você muda para lá: cama, comida e {Coins(yearWage)} no fim do ano. No primeiro ano o contrato não deixa namorar; sair antes é escolha sua.",
        amount: yearWage, subject: host.Id.Value);

    /// <summary>#192: um jovem pede para servir na casa que um jogador chefia.</summary>
    internal static void AskServant(WorldState world, Npc head, Npc youth, long yearWage) => LifeOffers.Propose(world, Servant, head, youth,
        "{who} quer servir na sua casa por um ano.",
        $"{By(youth, "Ele", "Ela")} mora com vocês, come da despensa e ajuda no que precisa. No fim do ano você paga {Coins(yearWage)}.", amount: yearWage);

    internal static void AskShotgun(WorldState world, Npc to, Npc from) => LifeOffers.Propose(world, Shotgun, to, from,
        to.Sex == Sex.Male ? "{who} está grávida de você, e a família dela pede o casamento." : "{who}, pai da criança que você espera, quer casar com você.",
        "Vocês passam a morar juntos. Sem casamento, a vila fica sabendo, e a criança nasce fora da união.");

    /// <summary>Quem um jogador conduz está tentando ter um filho? Se ainda não disse, o cônjuge pergunta. Sem cônjuge, não.</summary>
    internal static bool TriesForChild(WorldState world, Npc npc, Npc? spouse)
    {
        if (spouse is null) return false;
        if (LifeOffers.Agreed(world, npc, Child, spouse.Id.Value) is not null) return true;
        if (spouse.ControllerId is null || LifeOffers.Agreed(world, spouse, Child, npc.Id.Value) is not null)
            LifeOffers.Propose(world, Child, npc, spouse, "{who} quer ter um filho com você.",
                $"Pelos próximos {LifeOffers.RulesOf(world).ChildMonths} meses vocês tentam. A gravidez pode vir ou não, e a criança depende de vocês.");
        return false;
    }

    internal static void AskMove(WorldState world, Household household, Npc head, City city)
    {
        foreach (var npc in Adults(world, household))
            LifeOffers.Propose(world, Move, npc, head.Id == npc.Id ? null : head,
                head.Id == npc.Id ? $"A sua família viveria melhor em {city.Name}." : $"{{who}} quer levar a família para {city.Name}.",
                "A casa inteira viaja com o que tem, você também. Empregos daqui ficam para trás.", subject: household.Id.Value, place: city.Id.Value.ToString());
    }

    private static IEnumerable<Npc> Adults(WorldState world, Household household) => household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>()
        .Where(n => n is { IsAlive: true, ControllerId: not null } && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) is not LifeStage.Child);

    internal static void AskEmigrate(WorldState world, Npc to, CityId city) => LifeOffers.Propose(world, Emigrate, to, null,
        $"Há trabalho do seu ofício em {world.FindCity(city)?.Name}.", "Você parte só, com o seu dinheiro, e deixa a casa de agora.", place: city.Value.ToString());

    internal static void AskOrphan(WorldState world, Npc to, Npc child) => LifeOffers.Propose(world, Orphan, to, child,
        $"{{who}} ficou {By(child, "sozinho", "sozinha")} e precisa de quem {By(child, "o", "a")} crie.",
        $"{By(child, "Ele", "Ela")} e os irmãos pequenos que estiverem juntos vêm morar com você e passam a depender da sua casa.");

    // ---------------------------------------------------------------- dinheiro

    internal static void AskPartner(WorldState world, Npc to, Npc founder, long amount)
    {
        if (amount > 0) LifeOffers.Propose(world, Partner, to, founder, $"{{who}} vai abrir um negócio e chama você para sócio com {Coins(amount)}.",
            "O dinheiro só sai quando a oficina abrir. Você recebe a sua parte do lucro; se ela falir, perde o que pôs.", amount: amount);
    }

    internal static void AskLoan(WorldState world, Npc to, Npc borrower, LoanOffer terms, LoanPurpose purpose)
    {
        bool food = purpose == LoanPurpose.Food;
        LifeOffers.Propose(world, Lend, to, borrower, $"{{who}} pede {Coins(terms.Amount)} emprestadas{(food ? " para pôr comida em casa" : " para o negócio")}.",
            $"Devolve {Coins(terms.Due)} em {terms.TermMonths} parcelas de {Coins(terms.Installment)}. {(food ? "O dinheiro sai agora." : "O dinheiro só sai quando o negócio fechar.")} Se não pagar, você perde o que faltar.",
            amount: terms.Amount, place: food ? FoodLoan : null, months: terms.TermMonths, urgent: food);
    }

    internal static void AskPledge(WorldState world, Npc owner, Workplace shop, LoanOffer terms, long capacity) => LifeOffers.Propose(world, Pawn, owner, terms.Lender,
        $"{(terms.Lender is null ? "A cidade" : "{who}")} empresta {Coins(terms.Amount)} para a sua oficina fechar a folha.",
        $"{terms.TermMonths} parcelas de {Coins(terms.Installment)}, {Coins(terms.Due)} ao todo. A oficina fica em garantia: sem pagar, você a perde. Sem o empréstimo, quem não cabe na folha é dispensado.",
        amount: terms.Amount, subject: shop.Id.Value, place: capacity.ToString(CultureInfo.InvariantCulture), months: terms.TermMonths);

    // ---------------------------------------------------------------- trabalho

    internal static void AskJob(WorldState world, Npc npc, Workplace to, ProfessionType trade, Workplace? now)
    {
        long wage = world.EconomyRules.WageByProfession.GetValueOrDefault(trade.Id);
        long current = now is null ? 0 : world.EconomyRules.WageByProfession.GetValueOrDefault(npc.Profession.Id);
        LifeOffers.Propose(world, Job, npc, to.Owner is { } boss && world.FindNpc(boss) is { IsAlive: true } owner && owner.Id != npc.Id ? owner : null,
            now is null ? $"Há uma vaga para você: {Coins(wage)} por mês." : $"Uma oficina quer você: {Coins(wage)} por mês.",
            now is null ? "Você passa a ter horário e salário." : $"Você deixa o emprego de agora, que paga {Coins(current)} por mês.",
            amount: wage, subject: to.Id.Value, place: trade.Id.ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>#96: o que ele já faz virou ofício, e um morador passaria a exercê-lo. Mudar de ofício é escolha de quem conduz.</summary>
    internal static void AskTrade(WorldState world, Npc npc, LivingWorld.Domain.Population.Trades.EmergentTrade trade)
    {
        var wages = world.EconomyRules.WageByProfession;
        long wage = wages.GetValueOrDefault(trade.ProfessionId), now = wages.GetValueOrDefault(npc.Profession.Id);
        LifeOffers.Propose(world, NewTrade, npc, null, trade.Activity switch
        {
            LivingWorld.Domain.Population.Trades.TradeActivity.SiteWork => "A cidade já trata o trabalho nas obras, que é o seu, como um ofício.",
            LivingWorld.Domain.Population.Trades.TradeActivity.Fishing => "A cidade já trata a pesca, de que você vive, como um ofício.",
            LivingWorld.Domain.Population.Trades.TradeActivity.Hunting => "A cidade já trata a caça, de que você vive, como um ofício.",
            _ => "Você junta duas artes no mesmo trabalho, e a cidade já trata isso como um ofício novo.",
        }, trade.LocationTypeId is null ? "Você passa a ter esse ofício. O de antes continua valendo quando houver vaga nele."
            : $"Você passa a ter esse ofício, no mesmo lugar, por {Coins(wage)} por mês (hoje são {Coins(now)}).", amount: wage, subject: trade.ProfessionId);
    }

    internal static void AskSite(WorldState world, Npc npc, WorkSite site) => LifeOffers.Propose(world, Site, npc, null,
        $"Uma obra na cidade paga {Coins(SiteWork.DayPayFor(world, npc, site))} por dia de trabalho.",
        npc.Employer is null ? "Você recebe pelas horas que trabalhar nela." : "Você larga o emprego de agora e recebe pelas horas que trabalhar nela.",
        amount: SiteWork.DayPayFor(world, npc, site), place: site.Label, urgent: true);

    internal static void AskDayJob(WorldState world, Npc npc, DayJobKind kind, long payer, int days) => LifeOffers.Propose(world, Day, npc, null,
        $"Uma fazenda chama você para a ceifa: {Coins(DayWork.DayPay(world))} por dia.", $"O trato vale por {days} dias; você recebe pelas horas que estiver lá.",
        amount: DayWork.DayPay(world), subject: payer, urgent: true);

    // ---------------------------------------------------------------- casa

    /// <summary>A casa vazia para quem está na rua, ou (com <paramref name="leaveBy"/>) para quem recebeu ordem de sair: o trato e quanto custa.</summary>
    internal static void AskHouse(WorldState world, Npc npc, Building house, Economy.Tenure.HomeOffer? deal, long leaveBy = 0) =>
        LifeOffers.Propose(world, House, npc, null, leaveBy > 0 ? "Há uma casa vazia na cidade, e vocês têm de sair de onde moram." : "Há uma casa vazia na cidade, e a sua família está na rua.",
            TermsOf(deal), amount: deal is { } d ? d.Price + d.Rent : 0, subject: house.Id.Value, untilTick: leaveBy > 0 ? leaveBy : null);

    /// <summary>#171: o que muda ao entrar na casa, no trato do dono dela.</summary>
    internal static string TermsOf(Economy.Tenure.HomeOffer? deal) => deal switch
    {
        { Kind: "venda" } sale => $"Vocês compram a casa por {Coins(sale.Price)}, da sua carteira e da família, e ela passa a ser sua.",
        { Kind: "aluguel" } let => $"Vocês alugam a casa por {Coins(let.Rent)} por mês, que saem da carteira da família. Com o aluguel atrasado, têm de sair.",
        { Kind: "familia" } => "A casa é de um parente: vocês moram lá sem pagar.",
        { Kind: "abrigo" } => "A casa é da cidade, que abriga vocês sem cobrar.",
        { Kind: "propria" } => "A casa já é da sua família: vocês se mudam sem pagar nada.",
        _ => "Vocês se mudam para ela sem pagar nada, e ela passa a ser de vocês.",
    };

    /// <summary>Quem responde pela casa quando um jogador conduz alguém dela: o adulto conduzido de menor id; nulo se não há.</summary>
    internal static Npc? DeciderOf(WorldState world, Household household) =>
        world.AliveNpcIndex.Driven.Count == 0 ? null : DrivenDecider(world, household);

    // separado (custo): a captura de quem procura nasce na entrada do método, e a pergunta acima se faz a cada decisão, quase sempre sem jogador
    private static Npc? DrivenDecider(WorldState world, Household household) =>
        Adults(world, household).Where(n => !LeavesToFamily(world, household, n)).OrderBy(n => n.Id.Value).FirstOrDefault();

    /// <summary>#171: quem deve ao jogador deu calote: ele cobra (a garantia, a corte) ou perdoa. Falso se não há o que cobrar: a dívida se perde.</summary>
    internal static bool AskDebt(WorldState world, Loan loan)
    {
        if (!world.TenureOn || world.FindNpc(new NpcId(loan.Lender)) is not { } lender || world.FindNpc(new NpcId(loan.Borrower)) is not { IsAlive: true } debtor) return false;
        long excess = Economy.Tenure.Pledges.ExcessOf(world, loan), installment = Economy.Tenure.Pledges.CourtInstallment(world, loan);
        bool pledged = loan.House > 0 || loan.Parcel > 0;
        if (!pledged && installment <= 0) return false;
        string gain = pledged ? $"Você fica com a {(loan.House > 0 ? "casa" : "terra")} dada em garantia{(excess > 0 ? $" e devolve até {Coins(excess)} do que ela vale a mais" : "")}."
            : $"A corte manda pagar {Coins(installment)} por mês, e a amizade esfria.";
        LifeOffers.Propose(world, Debt, lender, debtor, $"{debtor.Name} não paga o que deve a você: {Coins(loan.Balance)}.", $"{gain} Se recusar, a dívida se perde.", amount: excess, subject: loan.Id);
        return true;
    }

    /// <summary>Alguém da casa é o personagem próprio de um jogador e espera a ordem dele (#1187)? Onde a família muda de teto, ele responde antes; o corpo
    /// possuído e quem ligou o cuidado automático seguem como antes.</summary>
    internal static bool Waiting(WorldState world, Household household) =>
        world.AliveNpcIndex.Driven.Count > 0 && Adults(world, household).Any(n => BodyCare.Waits(world, n) && (n.Id == household.Head || !LeavesToFamily(world, household, n)));

    /// <summary>#165: preso, ele não tem como dizer sim a um teto; havendo outro adulto livre em casa, a família acha o dela sem esperar a pena acabar (só o que não
    /// custa nada). A pensão sai da carteira de quem chefia: essa continua à espera dele.</summary>
    private static bool LeavesToFamily(WorldState world, Household household, Npc held) => world.IsHeld(held.Id) && household.Members.Any(m => m != held.Id && !world.IsHeld(m)
        && world.FindNpc(m) is { IsAlive: true, ControllerId: null } free && world.LifeStageRules.LifeStageOf(free.AgeYears(world.CurrentDate)) is not LifeStage.Child);

    /// <summary>A pensão com vaga: a família sem teto entra se ele quiser, sabendo quanto custa por mês.</summary>
    internal static void AskLodging(WorldState world, Household household, Building house, long rent)
    {
        foreach (var npc in Adults(world, household))
            LifeOffers.Propose(world, Lodging, npc, null, $"A pensão tem vaga: {Coins(rent)} por mês.",
                "A sua família dorme lá e o aluguel sai todo mês da carteira de quem chefia a casa. Sem pagar, vocês voltam para a rua.", amount: rent, subject: house.Id.Value);
    }

    /// <summary>#831: alguém quer receber a família dele, que perdeu a casa.</summary>
    internal static void AskHosted(WorldState world, Household household, Npc host)
    {
        foreach (var npc in Adults(world, household))
            LifeOffers.Propose(world, Hosted, npc, host, "{who} oferece a casa para a sua família ficar até ter outra.",
                "Vocês dormem lá e dividem a mesa e a água da casa. Sem isso, sobra um abrigo improvisado, ou a rua.", subject: household.Id.Value, urgent: true);
    }

    /// <summary>#831: a família que perdeu a casa pede um lugar na dele: é parente, ou gosta dele.</summary>
    internal static void AskTakeIn(WorldState world, Household home, Npc guest)
    {
        foreach (var npc in Adults(world, home))
            LifeOffers.Propose(world, Welcome, npc, guest, "{who} perdeu a casa e pede para ficar na sua com a família.",
                "Eles comem da sua despensa e bebem da sua água até terem casa. Se você não quiser, eles se arranjam na rua.", subject: guest.Household!.Value.Value, urgent: true);
    }

    // a casa que atende gente de fora (#186)

    /// <summary>Uma cama de aluguel para quem mora apertado, de favor ou na rua.</summary>
    internal static void AskBed(WorldState world, Npc npc, Building building)
    {
        var house = building.Open!;
        bool alone = npc.Household is { } h && world.FindHousehold(h) is { } home && LivingWorld.Simulation.Cities.Houses.OpenHouseDecision.LeavesChildrenAlone(world, npc, home);
        LifeOffers.Propose(world, Bed, npc, world.FindNpc(new NpcId(house.Keeper)), $"{{who}} aluga uma cama por {Coins(house.BedRent)} por mês.",
            $"Você passa a morar lá e leva a sua parte da despensa; o aluguel sai todo mês da sua carteira. Sem pagar, você perde a cama.{(alone ? " As crianças da sua casa ficam sem nenhum adulto." : "")}",
            amount: house.BedRent, subject: building.Id.Value);
    }

    /// <summary>A casa de quem um jogador conduz serve mesa ou aluga cama: continua?</summary>
    internal static void AskHost(WorldState world, Npc npc, Household home, Building building) => LifeOffers.Propose(world, Host, npc, null,
        building.Open!.Beds > 0 && building.Open.Seats > 0 ? "A sua casa serve mesa e aluga cama a quem chega. Quer continuar?" : building.Open.Beds > 0 ? "A sua casa aluga cama a quem chega. Quer continuar?" : "A sua casa serve mesa a quem chega. Quer continuar?",
        $"Quem estiver em casa atende e recebe o dinheiro; a comida servida sai da despensa de vocês. O sim vale por {LifeOffers.RulesOf(world).HostMonthsOrDefault} meses. Sem ele a porta fica fechada.", subject: home.Id.Value);

    internal static void AskMeal(WorldState world, Npc npc, Npc host, Building building, (bool Hungry, long Price) order) => LifeOffers.Propose(world, Meal, npc, host,
        order.Hungry ? $"{{who}} oferece um lugar à mesa: a refeição custa {Coins(order.Price)}." : $"{{who}} oferece um lugar à mesa: um copo custa {Coins(order.Price)}.",
        "O dinheiro sai da sua carteira agora. Enquanto estiver aqui, você também pode pedir.", amount: order.Price, subject: building.Id.Value, untilTick: world.CurrentDate.TotalHours + 2);

    internal static void AskGoods(WorldState world, Npc npc, Npc host, Building building, (long Units, long Cost) take)
    {
        if (take.Units > 0) LifeOffers.Propose(world, Goods, npc, host, $"A sua despensa está curta: {{who}} vende {take.Units} {(take.Units == 1 ? "porção" : "porções")} de comida por {Coins(take.Cost)}.",
            "A comida vai para a despensa da sua casa.", amount: take.Cost, subject: building.Id.Value, untilTick: world.CurrentDate.TotalHours + 2);
    }

    internal static void AskRepair(WorldState world, Npc npc, Building building, long cost) => LifeOffers.Propose(world, Repair, npc, null,
        "O seu prédio está danificado.", $"O conserto custa cerca de {Coins(cost)}, que saem da sua carteira conforme a obra anda. Sem ele, o dano fica.",
        amount: cost, subject: building.Id.Value);

    // ---------------------------------------------------------------- compras (#1088)

    internal static void AskFish(WorldState world, Npc buyer, Npc seller, long units, long cost) => LifeOffers.Propose(world, Fish, buyer, seller,
        $"{{who}} pescou mais do que come e oferece {units} {(units == 1 ? "peixe" : "peixes")} por {Coins(cost)}.", "O peixe vai para a despensa da sua casa.",
        amount: cost, place: units.ToString(CultureInfo.InvariantCulture), urgent: true);

    internal static void AskPiece(WorldState world, Npc buyer, long item, long price) => LifeOffers.Propose(world, Piece, buyer, null,
        $"No mercado há uma peça que resolveria um problema da sua casa, por {Coins(price)}.", "A peça vai para a sua casa.", amount: price, subject: item, urgent: true);

    internal static void AskMaterial(WorldState world, Npc npc, int resource, long cost, long units = 0) => LifeOffers.Propose(world, Material, npc, null,
        $"O mercado tem material para a peça que você está fazendo, por {Coins(cost)}.", "Com ele a peça fica pronta antes. Sem comprar, você busca o material na natureza.",
        amount: cost, subject: resource, place: units > 0 ? units.ToString(CultureInfo.InvariantCulture) : null, urgent: true);

    /// <summary>#1187: o personagem próprio só passa as horas numa invenção se o jogador quis: a ideia vem como proposta e o sim vale para a tentativa seguinte.
    /// <paramref name="what"/>: 1, um barco; 2, algo para carregar.</summary>
    internal static bool Tries(WorldState world, Npc npc, bool rolled, int what)
    {
        if (!BodyCare.IsOwn(npc)) return rolled;
        if (LifeOffers.Agreed(world, npc, Idea, null, what) is { } yes)
        {
            LifeOffers.Spend(world, yes);
            return true;
        }
        if (rolled)
            LifeOffers.Propose(world, Idea, npc, null, what == 1 ? "Você teve uma ideia para ir mais longe na água." : "Você teve uma ideia para carregar mais de uma vez.",
                "Você passa horas na bancada e gasta material. Pode não dar certo.", subject: what);
        return false;
    }

    // ---------------------------------------------------------------- os costumes

    /// <summary>#149: o casamento, o velório ou o batizado de gente dele: o convite vem como proposta, e quem conduz o corpo é que vai (ou não).</summary>
    internal static void AskCustom(WorldState world, Npc to, Invitation call, Npc host, Household? home)
    {
        string who = PossessorLore.NameFor(world, to, host);
        long now = world.CurrentDate.TotalHours, days = call.FromTick / world.Calendar.HoursPerDay - now / world.Calendar.HoursPerDay;
        string when = days <= 0 ? "hoje" : days == 1 ? "amanhã" : $"em {days} dias";
        string where = home is { IsHomeless: false } && home.Location == new CellCoord(call.X, call.Y) ? home.Id == to.Household ? "na sua casa" : "na casa da família" : "no largo";
        LifeOffers.Propose(world, Custom, to, null,
            call.Kind switch
            {
                CustomKind.Funeral => $"Você foi chamado ao velório de {who}.",
                CustomKind.Wedding => $"Você foi chamado à festa do casamento de {who}.",
                _ => $"Você foi chamado ao batizado na família de {who}.",
            },
            $"É {when}, às {call.FromTick % world.Calendar.HoursPerDay} h, {where}. Se aceitar, vá até lá na hora: o corpo não sai sem você.",
            subject: call.EventId, place: string.Create(CultureInfo.InvariantCulture, $"{call.Kind}|{call.X}|{call.Y}|{call.FromTick}|{call.ToTick}|{call.Of}|{call.With}"), untilTick: Math.Max(call.FromTick, now + 1));
    }

    private static Invitation InvitationOf(LifeOffer offer)
    {
        string[] f = offer.Place!.Split('|');
        long N(int i) => long.Parse(f[i], CultureInfo.InvariantCulture);
        return new Invitation(Enum.Parse<CustomKind>(f[0]), (int)N(1), (int)N(2), N(3), N(4), offer.Subject, N(5), N(6));
    }

    /// <summary>#149: a festa de <paramref name="gone"/> não vai mais acontecer: a proposta de ir a ela sai da mesa.</summary>
    internal static void WithdrawCustom(WorldState world, long gone) => WithdrawCustom(world, call => call.Needs(gone));

    internal static void WithdrawCustom(WorldState world, Predicate<Invitation> off)
    {
        if (world.LifeOffers is { Open.Count: > 0 } book && book.Open.Exists(o => o.Kind == Custom && off(InvitationOf(o))))
            world.LifeOfferBook().Open.RemoveAll(o => o.Kind == Custom && off(InvitationOf(o)));
    }

    // ---------------------------------------------------------------- respostas

    /// <summary>O sim: faz o que foi proposto pela função do morador; nulo se deu certo, senão o motivo.</summary>
    internal static string? Accept(WorldState world, TickContext ctx, Npc npc, LifeOffer offer)
    {
        var from = offer.From is { } id ? world.FindNpc(new NpcId(id)) : null;
        if (offer.From is not null && from is not { IsAlive: true, IsAway: false }) return "quem propôs já não está aqui";
        if (OutOfCell(offer.Kind) is { } outside && PlayerCustody.WordOf(world, npc) is { } held) return $"{held}, {outside}";
        long now = ctx.CurrentTick;
        var rules = LifeOffers.RulesOf(world);
        long pledge = now + (long)rules.PledgeDays * world.Calendar.HoursPerDay;
        switch (offer.Kind)
        {
            case Racket:
                return Organizations.Rackets.PlayerPays(world, npc, offer.From!.Value, offer.Subject, offer.Amount); // #1504
            case Shark:
                return Organizations.Loansharks.PlayerPays(world, ctx, npc, offer.Amount); // #1504
            case RiteVisits.Offer:
                return RiteVisits.Accept(world, npc, offer.From!.Value, offer.Subject); // #1279
            case Courtship:
                return CourtshipSystem.Begin(world, ctx, npc, from!);
            case Marriage:
                return Marry(world, ctx, npc, from!);
            case Shotgun:
                return NatalitySystem.Settle(world, ctx, npc, from!, yes: true);
            case Serve:
                return ServiceSystem.TakeAsked(world, ctx, npc, from!, offer.Subject);
            case Servant:
                return ServiceSystem.TakeAsked(world, ctx, from!, npc, npc.Household?.Value ?? 0);
            case Child:
                LifeOffers.Agree(world, npc, Child, from!.Id.Value, 0, 0, now + (long)rules.ChildMonths * world.Calendar.HoursPerMonth);
                return null;
            case Move:
                if (npc.Household is not { } h || world.FindHousehold(h) is not { PendingRelocationCity: null } home || home.Id.Value != offer.Subject) return "a família já não está à espera";
                return MoveFamily(world, ctx, npc, home, CityOf(world, offer.Place));
            case Emigrate:
                return Leave(world, ctx, npc, CityOf(world, offer.Place));
            case Orphan:
                return TakeIn(world, ctx, npc, from!);
            case Partner:
                if (npc.Wallet.Amount < offer.Amount) return $"faltam moedas: são {offer.Amount}";
                LifeOffers.Agree(world, npc, Partner, offer.From, 0, offer.Amount, pledge);
                return null;
            case Lend:
                if (npc.Wallet.Amount < offer.Amount) return $"faltam moedas: são {offer.Amount}";
                if (offer.Place != FoodLoan)
                {
                    LifeOffers.Agree(world, npc, Lend, offer.From, 0, offer.Amount, pledge);
                    return null;
                }
                if (OwesFood(world, from!)) return "outra pessoa já emprestou";
                Lending.Grant(world, ctx, Lending.TermsBetween(world, npc, from!, offer.Amount, offer.Months), from!, LoanPurpose.Food, workplace: 0);
                return null;
            case Pawn:
                if (world.FindWorkplace(new WorkplaceId(offer.Subject)) is not { Closed: false } shop || shop.Owner != npc.Id) return "a oficina já não é sua";
                if (Lending.Find(world, npc, offer.Amount, offer.Months, collateral: true, long.Parse(offer.Place!, CultureInfo.InvariantCulture), purpose: LoanPurpose.Working) is not { } terms)
                    return "ninguém empresta nesses termos agora";
                return WorkingCapitalSystem.Pledge(world, ctx, npc, shop, terms) > 0 ? null : "o empréstimo não fechou";
            case Job:
                return BehaviorDecisionSystem.TakeJob(world, ctx, npc, offer.Subject, int.Parse(offer.Place!, CultureInfo.InvariantCulture));
            case Site:
                return SiteWork.Join(world, ctx, npc, offer.Place!);
            case NewTrade:
                return LivingWorld.Simulation.Population.Trades.TradeEmergenceSystem.TakeUpAsked(world, ctx, npc, offer.Subject);
            case Day:
                return DayLabourSystem.TakeAsked(world, ctx, npc, offer.Subject);
            case House:
                return LifeRequests.Occupy(world, ctx, npc, offer.Subject, offer.Amount);
            case Debt:
                if (world.Credit?.Loans.Find(l => l.Id == offer.Subject && l.Lender == npc.Id.Value) is not { } owed) return "a dívida já acabou";
                Debts.WriteOff(world, ctx, owed, 0, "cobranca", lenderWill: true, maxBack: offer.Amount); // devolve no máximo o combinado
                return null;
            case Hosted or Welcome:
                var guest = world.FindHousehold(new HouseholdId(offer.Subject));
                var host = (offer.Kind == Hosted ? from : npc)!;
                return guest is not { LostHome: true, IsEmpty: false } ? offer.Kind == Hosted ? "vocês já têm teto" : "eles já acharam um teto"
                    : TakingIn.Welcome(world, ctx, guest, host) ? null : offer.Kind == Hosted ? $"{host.Name} já não tem como receber vocês" : "a sua casa já não tem como receber ninguém";
            case Lodging:
                return npc.Household is { } family && world.FindHousehold(family) is { Dwelling: null } lodger ? LodgingSystem.Lodge(world, lodger, offer.Subject, offer.Amount) : "vocês já têm teto";
            case Repair:
                return LifeRequests.Mend(world, ctx, npc, offer.Subject);
            case Fish:
                return FishingOuting.BuyOffered(world, npc, from!, long.Parse(offer.Place!, CultureInfo.InvariantCulture), offer.Amount);
            case Piece:
                return InventionMarket.BuyListed(world, ctx, npc, offer.Subject, offer.Amount);
            case Material:
                if (npc.Wallet.Amount < offer.Amount) return $"faltam moedas: são {offer.Amount}";
                if (offer.Place is { } units) return DesignWorkshop.BuyAgreed(world, npc, (int)offer.Subject, long.Parse(units, CultureInfo.InvariantCulture), offer.Amount);
                LifeOffers.Agree(world, npc, Material, null, offer.Subject, offer.Amount, pledge);
                return null;
            case Idea:
                LifeOffers.Agree(world, npc, Idea, null, offer.Subject, 0, now + 2L * world.Calendar.HoursPerMonth);
                return null;
            case Custom:
                LivingWorld.Simulation.Behavior.Needs.Customs.Accept(world, npc, InvitationOf(offer));
                return null;
            case Bed:
                return LivingWorld.Simulation.Cities.Houses.OpenHouseSystem.TakeBed(world, ctx, npc, offer.Subject, offer.Amount);
            case Host:
                LifeOffers.Agree(world, npc, Host, null, offer.Subject, 0, now + (long)rules.HostMonthsOrDefault * world.Calendar.HoursPerMonth);
                return null;
            case Meal or Goods:
                return LivingWorld.Simulation.Cities.Houses.OpenHouses.Buy(world, npc, offer.Subject, goods: offer.Kind == Goods, offer.Amount, now);
            default:
                return "proposta desconhecida";
        }
    }

    /// <summary>#165: o sim que pede sair, trabalhar ou cuidar de alguém, e que quem está preso ou sequestrado não tem como cumprir: o motivo. Nulo no que cabe numa
    /// cela (a palavra dada e a moeda combinada). A proposta segue aberta: recusar e ver depois valem sempre.</summary>
    private static string? OutOfCell(string kind) => kind switch
    {
        NewTrade => "você não tem como trocar de ofício",
        Job or Site or Day => "você não tem como trabalhar",
        House or Lodging or Hosted or Bed => "você não tem como se mudar",
        Welcome => "você não tem como receber ninguém",
        Move or Emigrate => "você não viaja",
        Repair => "você não tem como cuidar da obra",
        Custom or RiteVisits.Offer => "você não tem como ir",
        Orphan => "você não tem como cuidar de ninguém",
        Serve or Servant => "o serviço espera você sair",
        Fish or Piece or Material or Meal or Goods => "você não tem como buscar a compra",
        Idea => "você não tem como ir à bancada",
        _ => null,
    };

    /// <summary>Quem já deve um empréstimo de comida não toma outro.</summary>
    internal static bool OwesFood(WorldState world, Npc npc) => world.Credit?.Loans.Any(l => l.Borrower == npc.Id.Value && l.Purpose == LoanPurpose.Food) == true;

    /// <summary>O que o sim respondeu: o de sempre, ou por que ainda não aconteceu nada.</summary>
    internal static string Accepted(WorldState world, LifeOffer offer) =>
        offer.Kind == Debt && world.Credit?.Loans.Find(l => l.Id == offer.Subject) is { } owed && Economy.Tenure.Pledges.Waits(world, owed)
            ? "A casa dada em garantia não está em condição de ser tomada agora. A dívida continua, e a pergunta volta quando a casa estiver de pé ou quando o prazo acabar." : "Você aceitou.";

    /// <summary>O não (ou o prazo que passou): só o que ficou à espera da resposta precisa de um fim.</summary>
    internal static void Declined(WorldState world, TickContext ctx, Npc npc, LifeOffer offer)
    {
        if (offer.From is not { } id || world.FindNpc(new NpcId(id)) is not { } from) return;
        if (offer.Kind == Marriage) CourtshipSystem.GiveUp(world, ctx, npc, from);
        else if (offer.Kind == Shotgun) NatalitySystem.Settle(world, ctx, npc, from, yes: false);
        else if (offer.Kind == Racket) Organizations.Rackets.PlayerRefuses(world, ctx, npc, from, offer.Subject); // #1504
        else if (offer.Kind == Shark) Organizations.Loansharks.PlayerMisses(world, ctx, npc, from, offer.Amount); // #1504
        else if (offer.Kind == Debt && world.Credit?.Loans.Find(l => l.Id == offer.Subject && l.Lender == npc.Id.Value) is { } owed)
            Debts.WriteOff(world, ctx, owed, 0, "perdao", lenderWill: false);
    }

    /// <summary>O jogador largou o corpo com a proposta de pé: a vida volta a decidir por ele, como por qualquer morador.</summary>
    internal static void Released(WorldState world, TickContext ctx, Npc npc, LifeOffer offer)
    {
        if (offer.Kind == Shotgun) Declined(world, ctx, npc, offer);
        else if (offer.Kind == Custom) LivingWorld.Simulation.Behavior.Needs.Customs.Accept(world, npc, InvitationOf(offer));
    }

    private static string? Marry(WorldState world, TickContext ctx, Npc npc, Npc other)
    {
        if (npc.CourtingWith != other.Id || other.CourtingWith != npc.Id) return "o namoro acabou";
        if (other.ControllerId is not null && LifeOffers.Agreed(world, other, Marriage, npc.Id.Value) is null) // os dois conduzidos: vale quando o segundo aceitar
        {
            LifeOffers.Agree(world, npc, Marriage, other.Id.Value, 0, 0, ctx.CurrentTick + world.Calendar.HoursPerMonth);
            return null;
        }
        if (MarriageMeans.WhatIsMissing(world, npc, other) is { } missing) return missing; // #192: o pedido segue de pé enquanto juntam
        return CourtshipSystem.Conclude(world, ctx, npc, other) ? null : "o casamento não saiu: falta com que viver, ou a família não quis";
    }

    internal static City? CityOf(WorldState world, string? id) => Guid.TryParse(id, out var city) ? world.FindActiveCity(new CityId(city)) : null;

    internal static string? MoveFamily(WorldState world, TickContext ctx, Npc npc, Household home, City? to)
    {
        if (to is null || to.Id == npc.City) return "a cidade já não recebe ninguém";
        if (PlayerCustody.WordOf(world, npc) is { } held) return $"{held}, você não viaja";
        if (LivingWorld.Simulation.Climate.Gales.HoldsDepartures(world)) return "com este vendaval ninguém viaja";
        MigrationSystem.Relocate(world, ctx, home, npc.City, to.Id);
        return null;
    }

    internal static string? Leave(WorldState world, TickContext ctx, Npc npc, City? to)
    {
        if (to is null || to.Id == npc.City) return "a cidade já não recebe ninguém";
        if (PlayerCustody.WordOf(world, npc) is { } held) return $"{held}, você não viaja";
        if (LivingWorld.Simulation.Climate.Gales.HoldsDepartures(world)) return "com este vendaval ninguém viaja";
        if (!EmigrationSystem.MayLeave(world, world.FamilyRules.Pressure?.Emigration ?? EmigrationRules.Default, npc, world.CurrentDate))
            return "para partir só, você precisa estar sem emprego nem serviço, sem namoro e sem ninguém que dependa de você";
        EmigrationSystem.MoveTo(world, ctx, npc, to.Id);
        return null;
    }

    /// <summary>A criança (e os irmãos pequenos da mesma casa) vem morar com quem o jogador conduz.</summary>
    internal static string? TakeIn(WorldState world, TickContext ctx, Npc npc, Npc child)
    {
        if (npc.Household is not { } mine || world.FindHousehold(mine) is not { } home) return "você não tem casa para acolher ninguém";
        if (child.Household == mine) return "ela já mora com você";
        if (world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) != LifeStage.Child) return "já cresceu e se vira só";
        string bond = OrphanCareSystem.KinIds(world, child).Contains(npc.Id) ? "parente" : "comunidade";
        var group = world.FindHousehold(child.Household ?? default)?.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>()
            .Where(n => n.IsAlive && n.Id != child.Id && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Child
                && (child.MotherId is { } m && n.MotherId == m || child.FatherId is { } f && n.FatherId == f)).ToList() ?? [];
        OrphanCareSystem.Move(world, ctx, child, npc, bond, detach: child.Household is not null);
        foreach (var sibling in group) OrphanCareSystem.Move(world, ctx, sibling, npc, bond, detach: true);
        return null;
    }
}
