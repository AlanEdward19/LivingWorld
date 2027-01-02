using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>A cadeia da corte (#165): prender, alimentar o preso de quem paga (a casa dele, os parentes, senão a cidade, que compra na
/// banca), a fiança da família, a soltura, a dívida da pena paga com o ganho ou com trabalho, e o banido que volta escondido. A
/// moeda só muda de mão. Tudo em ordem de chegada ou de id.</summary>
internal static class CourtCustody
{
    /// <summary>A hora de quem está preso, em asilo ou escondido (no lugar da rotina): fica na célula e, com fome ou sede, come de quem paga.</summary>
    public static bool Hold(WorldState world, Npc npc, long now)
    {
        if (LivingWorld.Simulation.Fire.FireRescue.Opened(world, npc.Id)) return false; // #1338: solto por causa do fogo, até ele acabar
        if (world.Crime?.Court?.CustodyOf(npc.Id.Value) is not { } held) return CellNursling.Hold(world, npc, now);
        StayPut(world, npc, new CellCoord(held.X, held.Y), now, indoors: held.Kind is CustodyKind.Hidden or CustodyKind.Asylum);
        int urgent = 100 - world.NeedsRules.UrgencyThreshold;
        if (npc.SleepAt(now) <= urgent) npc.SetSleep((int)(100 * world.RestPlaceCatalog.GroundEfficiency), now);
        var economy = world.EconomyRules;
        bool hungry = npc.HungerAt(now) <= urgent, thirsty = npc.ThirstAt(now) <= urgent;
        if (hungry || thirsty) held.Unfed = false; // basta faltar uma das duas coisas: a água de hoje não apaga a falta de comida
        if (hungry && Feed(world, npc, held, new ResourceType(economy.FoodResourceId), now) is { } food)
            npc.SetHunger(Math.Max(npc.HungerAt(now), LivingWorld.Simulation.Objects.ObjectUse.ConsumeLevel(world, food, LivingWorld.Domain.Objects.ObjectEffectTargets.Hunger)), now);
        if (thirsty && Feed(world, npc, held, new ResourceType(economy.WaterResourceId), now) is { } water)
            npc.SetThirst(Math.Max(npc.ThirstAt(now), LivingWorld.Simulation.Objects.ObjectUse.ConsumeLevel(world, water, LivingWorld.Domain.Objects.ObjectEffectTargets.Thirst)), now);
        return true;
    }

    /// <summary>Fica na célula, deitado; quem o jogador conduz anda pela cela (<see cref="LivingWorld.Simulation.Players.PlayerCustody"/>) e só
    /// deita se pediu. <paramref name="indoors"/>: no esconderijo e no asilo, o cômodo daquele prédio também é o lugar dele (#1050).</summary>
    internal static void StayPut(WorldState world, Npc npc, CellCoord cell, long now, bool indoors = false)
    {
        bool led = npc.ControllerId is not null;
        bool away = npc.CurrentLocation != cell
            || npc.Interior is { } room && !(indoors && LivingWorld.Simulation.Players.PlayerGround.At(world, cell)?.Building.Id == room.Building);
        if (away && !(led && LivingWorld.Simulation.Players.PlayerCustody.KeepsIn(world, npc, LivingWorld.Simulation.Players.PlayerGround.PoseOf(world, npc)))) Kidnapping.Put(npc, cell, now);
        if (led && npc.BodyTask is not null) return;
        var rest = led && npc.ControlledAction != ActionType.Sleep ? ActionType.Idle : ActionType.Sleep;
        if (npc.CurrentAction != rest) npc.SetCurrentAction(rest, now);
    }

    /// <summary>Uma porção de quem paga: a despensa da casa do preso, a dos parentes na cidade, senão a cidade compra numa banca. Nulo
    /// (e o preso marcado como sem sustento) quando ninguém tem.</summary>
    internal static ResourceType? Feed(WorldState world, Npc npc, Custody held, ResourceType resource, long now)
    {
        bool Take(HouseholdId? id) => id is { } h && world.FindHousehold(h) is { } home && home.Withdraw(resource, 1).IsSuccess;
        bool fed = held.FoodLeft > 0 && resource.Id == world.EconomyRules.FoodResourceId; // #1022: primeiro o que as visitas deixaram
        if (fed) held.FoodLeft--;
        else fed = Take(npc.Household);
        if (!fed)
            foreach (var kin in Violence.KinOf(world, npc))
                if (kin.City == npc.City && Take(kin.Household)) { fed = true; break; }
        if (!fed && held.Kind != CustodyKind.Hidden && world.FindActiveCity(new CityId(held.City)) is { } city)
            fed = BuyFromStall(world, city, resource, 1, now) == 1;
        if (!fed) { held.Unfed = true; return null; }
        world.RecordResourceConsumed(resource, 1);
        return resource;
    }

    /// <summary>A cidade compra numa banca dela (a mais barata; empate: a de menor id), com o próprio caixa. Devolve quanto levou.</summary>
    internal static long BuyFromStall(WorldState world, LivingWorld.Domain.Cities.City city, ResourceType resource, long units, long now)
    {
        long bought = 0;
        while (bought < units)
        {
            Workplace? stall = null;
            long price = 0;
            foreach (var shop in world.Workplaces)
            {
                if (shop.City != city.Id || shop.Closed || shop.Stock.GetValueOrDefault(resource) < 1 || !shop.Prices.TryGetValue(resource, out long asked)) continue;
                asked = Math.Max(1, asked);
                if (stall is null || asked < price || (asked == price && shop.Id.Value < stall.Id.Value)) (stall, price) = (shop, asked);
            }
            if (stall is null) break;
            long take = Math.Min(Math.Min(units - bought, stall.Stock.GetValueOrDefault(resource)), city.Treasury.Amount / price);
            if (take < 1 || !city.TryDebitTreasury(new Money(take * price)).IsSuccess) break;
            stall.Withdraw(resource, take);
            stall.CreditTreasury(new Money(take * price));
            world.RecordTreasury(city.Id, now, revenue: 0, spending: take * price);
            world.RecordTrade(stall.Id, resource, now / world.Calendar.HoursPerDay, take, take * price);
            bought += take;
        }
        return bought;
    }

    public static void Put(WorldState world, Npc npc, CustodyKind kind, long caseId, CellCoord cell, long? until, long now, Custody? from = null)
    {
        var court = world.Crime!.Court ??= new CourtLedger();
        var before = from ?? court.CustodyOf(npc.Id.Value); // #1022: a cesta e a última visita seguem com ele (da espera à pena)
        var crime = PrisonVisits.Rules(world) is null ? null : world.Crime.Cases.Find(c => c.Id == caseId);
        var fled = court.OutlawOf(npc.Id.Value); // quem fugiu e voltou: o caso já saiu do livro
        court.Custody.RemoveAll(c => c.Npc == npc.Id.Value);
        court.Custody.Add(new Custody
        {
            Npc = npc.Id.Value,
            Kind = kind,
            CaseId = caseId,
            City = npc.City.Value,
            StartTick = now,
            UntilTick = until,
            X = cell.X,
            Y = cell.Y,
            FoodLeft = before?.FoodLeft ?? 0,
            LastVisitTick = before?.LastVisitTick,
            Victim = crime is { Victim: >= 0 } ? crime.Victim : before?.Victim ?? fled?.Victim,
            Accuser = crime is { ReportedBy: >= 0 } ? crime.ReportedBy : before?.Accuser ?? fled?.Accuser,
        });
        Players.LiftedPeople.Freed(world, npc); // #1361: quem é preso sai dos braços de quem o levava
        Seizure.Take(world, npc, cell, now); // #296, #1264: a ida e o turno acabam ali
        CellNursling.Follow(world, npc, now);
    }

    /// <summary>Prende até a corte. A cadeia é a casa da guarda no centro da cidade (o prédio próprio é da #124).</summary>
    public static bool Arrest(WorldState world, TickContext ctx, Npc npc, long caseId, string crime, string how)
    {
        if (world.FindActiveCity(npc.City) is not { } city || world.Crime!.CaptivityOf(npc.Id.Value) is not null) return false;
        Put(world, npc, CustodyKind.Awaiting, caseId, city.Location, null, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, npc); // #201: a pequena que ele levava não fica na rua
        ctx.LogEvent(WorldEventKind.Arrested, $"{npc.Id.Value}|{caseId}|{crime}|{how}", Theft.SourceName);
        return true;
    }

    public static void Release(WorldState world, TickContext ctx, Custody held, string how, long bail = 0, bool silent = false, bool onward = false)
    {
        if (world.FindNpc(new NpcId(held.Npc)) is { } leaving) CellNursling.GoHome(world, leaving, ctx.CurrentTick, freed: true);
        world.Crime!.Court!.Custody.Remove(held);
        if (!onward) PrisonVisits.GiveBackFood(world, held); // #1022: quem vai da espera à pena leva a cesta
        if (world.FindNpc(new NpcId(held.Npc)) is not { IsAlive: true } npc) return;
        LivingWorld.Simulation.Health.Lactation.OnTakenOrBack(world, npc, ctx.CurrentTick);
        npc.SetCurrentAction(ActionType.Idle, ctx.CurrentTick);
        if (!silent)
            ctx.LogEvent(WorldEventKind.Released,
                $"{held.Npc}|{held.CaseId}|{how}|{bail}|{(ctx.CurrentTick - held.StartTick) / world.Calendar.HoursPerDay}", Theft.SourceName);
    }

    /// <summary>#1166: <paramref name="npc"/> vai deixar este mundo por uma passagem, e estava preso. Da cadeia e do asilo é fuga: a cela se esvazia, o
    /// caso se fecha, a fiança que houver se perde e ele vira fora da lei; se voltar, pode ser reconhecido e a corte o perdoa ou bane. Do esconderijo
    /// a cidade nem sabia. Do cativeiro de um sequestro, a vítima escapou.</summary>
    internal static void Vanished(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Crime is not { AnyHeld: true } ledger) return;
        if (ledger.CaptivityOf(npc.Id.Value) is { } captive)
        {
            captive.Wards = null; // #201: ele escapou para longe, e não para casa: a criança fica com quem a acolheu
            Kidnapping.Escape(world, ctx, captive, npc);
        }
        if (ledger.Court is not { } court || court.CustodyOf(npc.Id.Value) is not { } held) return;
        if (held.Kind == CustodyKind.Hidden)
        {
            court.Custody.Remove(held);
            return;
        }
        Release(world, ctx, held, held.Kind == CustodyKind.Asylum ? "fuga_asilo" : "fuga");
        var crime = ledger.Cases.Find(c => c.Id == held.CaseId);
        if (crime is not null) crime.Closed = true;
        SettleBond(world, npc.Id.Value, held.CaseId, forfeited: true);
        if (court.OutlawOf(npc.Id.Value) is { } again) again.SinceTick = ctx.CurrentTick;
        else court.Outlaws.Add(new Outlaw { Npc = npc.Id.Value, CaseId = held.CaseId, Kind = crime?.Kind ?? CrimeKind.Escape, City = held.City, SinceTick = ctx.CurrentTick }
            .Against(crime, held, PrisonVisits.Rules(world) is not null));
    }

    /// <summary>Solta quem espera a corte se a família paga a fiança: o próprio ou o parente que mais tem, acima de uma semana de jornal.</summary>
    public static bool TryBail(WorldState world, TickContext ctx, Npc npc, CrimeCase crime, WorldRng rng)
    {
        var rules = world.CrimeRules!.CourtOn!;
        if (crime.Kind is CrimeKind.Homicide or CrimeKind.Infanticide || world.FindActiveCity(new CityId(crime.City)) is null) return false;
        long bail = BailOf(world, crime);
        if (rng.NextDouble() >= rules.BailPayChance || PayerOf(world, npc, bail, crime.Kind) is not { } payer) return false;
        return PayBail(world, ctx, npc, crime, payer, bail);
    }

    internal static long BailOf(WorldState world, CrimeCase crime) =>
        Math.Max(world.CrimeRules!.CourtOn!.BailMinCoin, (long)(world.CrimeRules.CourtOn.BailMultiple * CourtSession.Owed(world, crime)));

    /// <summary>Algum parente pode e quer pagar a fiança (a mesma chance de quando ele foi preso)?</summary>
    internal static bool FamilyWouldPay(WorldState world, Npc npc, CrimeKind kind, long bail, WorldRng rng) =>
        rng.NextDouble() < world.CrimeRules!.CourtOn!.BailPayChance && PayerOf(world, npc, bail, kind) is not null;

    /// <summary>A fiança sai de <paramref name="payer"/> para o caixa da cidade e o preso é solto até o julgamento.</summary>
    internal static bool PayBail(WorldState world, TickContext ctx, Npc npc, CrimeCase crime, Npc payer, long bail)
    {
        if (world.FindActiveCity(new CityId(crime.City)) is not { } city || !payer.TryDebitWallet(new Money(bail)).IsSuccess) return false;
        city.CreditTreasury(new Money(bail));
        world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: bail, spending: 0);
        var court = world.Crime!.Court!;
        court.Bonds.Add(new BailBond { Npc = npc.Id.Value, CaseId = crime.Id, Payer = payer.Id.Value, City = crime.City, Coin = bail });
        if (court.CustodyOf(npc.Id.Value) is { } held) Release(world, ctx, held, "fianca", bail);
        return true;
    }

    /// <summary>Quem paga pela pessoa: ela mesma ou o parente (na mesma cidade) com mais moeda, se ainda lhe sobra uma semana de jornal.</summary>
    internal static Npc? PayerOf(WorldState world, Npc npc, long coin, CrimeKind kind)
    {
        long keep = 7 * LivingWorld.Simulation.Cities.Streets.PavingDecision.DayWage(world);
        if (npc.Wallet.Amount >= coin + keep) return npc;
        Npc? best = null;
        foreach (var kin in Violence.KinOf(world, npc))
            if (kin.City == npc.City && kin.Wallet.Amount >= coin + keep && !world.Crime!.Holds(kin.Id.Value) && RefusedBirths.MayHear(world, kind, kin)
                && (best is null || kin.Wallet.Amount > best.Wallet.Amount)) best = kin;
        return best;
    }

    /// <summary>O caso acabou: a fiança volta a quem pagou (quando o caixa tiver), ou se perde para a cidade se o acusado fugiu.</summary>
    public static void SettleBond(WorldState world, long npc, long caseId, bool forfeited)
    {
        if (world.Crime!.Court is not { } court) return;
        if (forfeited) court.Bonds.RemoveAll(b => b.Npc == npc && b.CaseId == caseId);
        else foreach (var bond in court.Bonds) if (bond.Npc == npc && bond.CaseId == caseId) bond.Due = true;
        ReturnBonds(world, court, world.CurrentDate.TotalHours);
    }

    internal static void ReturnBonds(WorldState world, CourtLedger court, long now)
    {
        for (int i = 0; i < court.Bonds.Count; i++)
        {
            var bond = court.Bonds[i];
            if (!bond.Due) continue;
            var payer = world.FindNpc(new NpcId(bond.Payer));
            long give = 0;
            if (payer is { IsAlive: true } && world.FindActiveCity(new CityId(bond.City)) is { } city)
            {
                give = Math.Min(bond.Coin, city.Treasury.Amount);
                if (give > 0 && city.TryDebitTreasury(new Money(give)).IsSuccess)
                {
                    payer.CreditWallet(new Money(give));
                    world.RecordTreasury(city.Id, now, revenue: 0, spending: give);
                    bond.Coin -= give;
                }
                if (bond.Coin > 0) continue; // o caixa não cobre hoje: a cidade segue devendo
            }
            court.Bonds.RemoveAt(i--); // devolvida, ou quem pagou já não vive (fica com a cidade)
        }
    }

    /// <summary>Paga a dívida da pena: um jornal por dia do que sobra acima da reserva, ou um dia de trabalho de quem não tem emprego (a
    /// cidade paga o jornal à vítima; o que se deve à cidade se paga com horas numa obra dela). Dívida de dois anos se perdoa.</summary>
    public static void PayDebts(WorldState world, CourtLedger court, long now)
    {
        if (court.Debts.Count == 0) return;
        long wage = LivingWorld.Simulation.Cities.Streets.PavingDecision.DayWage(world);
        court.Debts.RemoveAll(d => d.Coin <= 0 || now - d.SinceTick > 2 * world.Calendar.HoursPerYear || world.FindNpc(new NpcId(d.Npc)) is not { IsAlive: true });
        foreach (var debt in court.Debts)
        {
            var debtor = world.FindNpc(new NpcId(debt.Npc))!;
            if (court.CustodyOf(debt.Npc) is not null || world.FindActiveCity(new CityId(debt.City)) is not { } city) continue;
            var creditor = debt.Creditor >= 0 && world.FindNpc(new NpcId(debt.Creditor)) is { IsAlive: true } alive ? alive : null;
            long pay = Math.Min(Math.Min(debt.Coin, wage), debtor.Wallet.Amount - 5 * wage);
            if (pay > 0 && debtor.TryDebitWallet(new Money(pay)).IsSuccess)
            {
                if (creditor is not null) creditor.CreditWallet(new Money(pay));
                else
                {
                    city.CreditTreasury(new Money(pay));
                    world.RecordTreasury(city.Id, now, revenue: pay, spending: 0);
                }
                debt.Coin -= pay;
                continue;
            }
            if (world.HasWork(debtor) || debtor.City != city.Id || debtor.Health < 30
                || world.LifeStageRules.LifeStageOf(debtor.AgeYears(world.CurrentDate)) != LifeStage.Adult) continue;
            long day = Math.Min(debt.Coin, wage);
            if (creditor is not null)
            {
                if (!city.TryDebitTreasury(new Money(day)).IsSuccess) continue; // sem caixa a cidade não emprega ninguém hoje
                creditor.CreditWallet(new Money(day));
                world.RecordTreasury(city.Id, now, revenue: 0, spending: day);
            }
            debt.Coin -= day;
            if (world.StreetsOn && world.StreetRules.BuildNeedsCrew && LivingWorld.Simulation.Cities.Works.WorkQueue.ForLabour(world, city) is { } turn)
                turn.HoursBanked += Math.Max(0, Math.Min(world.StreetRules.CrewHoursPerDay, turn.TicksRemaining + turn.HaulHoursLeft - turn.HoursBanked));
        }
    }

    /// <summary>A criança deixa <paramref name="old"/> porque os adultos de lá estão presos: fica anotado por quem ela espera e com quem está.</summary>
    internal static void Entrust(WorldState world, Npc child, Household old, HouseholdId host)
    {
        var crime = world.Crime!;
        if (crime.WardOf(child.Id.Value) is { } had && world.IsTakenAway(new NpcId(had.Held))) { had.Home = host.Value; return; } // quem a acolhia também foi preso
        foreach (var member in old.Members)
        {
            if (member == child.Id) continue;
            if (crime.Court is { } court && court.AwayFromHome(member.Value))
            {
                court.Wards ??= [];
                court.Wards.RemoveAll(w => w.Child == child.Id.Value);
                court.Wards.Add(new Ward { Child = child.Id.Value, Held = member.Value, Home = host.Value });
                return;
            }
            if (crime.CaptivityOf(member.Value) is { } captive && world.FindNpc(member) is { } victim // #201: volta quando a vítima voltar, se era o adulto da casa
                && world.LifeStageRules.LifeStageOf(victim.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder)
            {
                (captive.Wards ??= []).Add(new Ward { Child = child.Id.Value, Held = member.Value, Home = host.Value });
                return;
            }
        }
    }

    /// <summary>Quem cuidava da criança já não está preso: ela volta para casa, se ainda está com quem a acolheu. Morto ou banido quem cuidava, ou
    /// crescida a criança, ela fica onde está.</summary>
    internal static void SendHome(WorldState world, CourtLedger court)
    {
        for (int i = 0; i < court.Wards!.Count; i++)
        {
            var ward = court.Wards[i];
            var held = world.FindNpc(new NpcId(ward.Held));
            if (held is { IsAlive: true } && court.AwayFromHome(ward.Held)) continue;
            court.Wards.RemoveAt(i--);
            GoBack(world, ward);
        }
    }

    /// <summary>A criança volta à casa de quem cuidava dela, se ele está vivo e ela ainda é criança e está com quem a acolheu.</summary>
    internal static void GoBack(WorldState world, Ward ward)
    {
        if (world.FindNpc(new NpcId(ward.Held)) is not { IsAlive: true, Household: { } homeId } parent || world.FindHousehold(homeId) is not { } home
            || world.FindNpc(new NpcId(ward.Child)) is not { IsAlive: true, Household: { } hostId } child || hostId.Value != ward.Home
            || world.LifeStageRules.LifeStageOf(child.AgeYears(world.CurrentDate)) != LifeStage.Child || hostId == homeId) return;
        if (world.FindHousehold(hostId) is { } host) LivingWorld.Simulation.Population.Family.HouseholdHead.Leave(world, host, child);
        child.LeaveHousehold(world.CurrentDate);
        home.AddMember(child.Id);
        child.JoinHousehold(homeId);
        LivingWorld.Simulation.Population.Family.StrandedChildren.AwaitFetching(world, child, parent); // #201: a que ainda não anda não volta sozinha
        LivingWorld.Simulation.Health.Lactation.OnTakenOrBack(world, child, world.CurrentDate.TotalHours); // #1258: volta ao peito da mãe, se o leite não secou
    }

    // --- fora da lei ---

    /// <summary>A casa dos seus na cidade de onde foi banido: do cônjuge que não casou de novo, de um dos pais, de um filho adulto.</summary>
    internal static Household? RefugeOf(WorldState world, Npc gone)
    {
        Household? HomeOf(NpcId? id) => id is { } who && world.FindNpc(who) is { IsAlive: true, Household: { } h } kin && kin.City == gone.City
            && !world.Crime!.Holds(kin.Id.Value) ? world.FindHousehold(h) : null;
        if (gone.Spouse is { } s && world.FindNpc(s)?.Spouse == gone.Id && HomeOf(s) is { } married) return married;
        if ((HomeOf(gone.MotherId) ?? HomeOf(gone.FatherId)) is { } parental) return parental;
        foreach (var kid in world.AliveNpcIndex.Alive)
            if ((kid.MotherId == gone.Id || kid.FatherId == gone.Id) && world.LifeStageRules.LifeStageOf(kid.AgeYears(world.CurrentDate)) != LifeStage.Child
                && HomeOf(kid.Id) is { } theirs) return theirs;
        return null;
    }

    /// <summary>O banido volta escondido para a casa dos seus, com o que levou na trouxa.</summary>
    public static bool ReturnHidden(WorldState world, TickContext ctx, Outlaw outlaw)
    {
        if (world.FindNpc(new NpcId(outlaw.Npc)) is not { Emigrated: true } npc || RefugeOf(world, npc) is not { } home) return false;
        long now = ctx.CurrentTick;
        if (!npc.ReturnFromExile(home.Location, 50, now)) return false;
        if (npc.Spouse is { } s && world.FindNpc(s) is { IsAlive: true } spouse && spouse.Spouse != npc.Id) npc.EndMarriage(); // casou de novo
        home.AddMember(npc.Id);
        npc.JoinHousehold(home.Id);
        world.AliveNpcIndex.OnBorn(npc);
        outlaw.Returns++;
        Put(world, npc, CustodyKind.Hidden, outlaw.CaseId, home.Location, null, now);
        LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, now + 1); // sem despertar agendado ele não come nem bebe
        ctx.LogEvent(WorldEventKind.OutlawReturned,
            $"{npc.Id.Value}|{outlaw.CaseId}|{home.Id.Value}|{(now - outlaw.SinceTick) / world.Calendar.HoursPerDay}", Theft.SourceName);
        return true;
    }
}
