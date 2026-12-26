using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Serviço antes do casamento (#192, <see cref="ServiceCustom"/>), <c>Monthly</c>. Uma vez por ano, antes do namoro, o jovem
/// solteiro que a casa cheia, a falta de trabalho ou o próprio temperamento empurram procura uma casa que precise de braço (criança
/// pequena, velho, nenhum filho crescido) e possa pagar; muda-se para ela, come da despensa dela e recebe a soldada do ano. O contrato
/// de um ano não deixa casar. Todo ano ele decide se renova: quem já juntou para montar casa e está na idade dá aviso e namora. Todo
/// mês, quem perdeu a casa que servia (morte, ruína, partida) ou engravidou volta para a sua.</summary>
[LivingCapability("FAMILY_SERVICE", Events = [WorldEventKind.ServiceBegan, WorldEventKind.ServiceEnded, WorldEventKind.DowryPaid],
    Consumers = ["population.courtship", "economy.wallet", "behavior.home", "timeline.family"])]
public sealed class ServiceSystem : ISimulationSystem
{
    public const string SystemName = "population-service";

    /// <summary>Meses de gasto da casa que quem toma criado guarda além da soldada e da comida do ano. Escolha do modelo.</summary>
    private const int HostReserveMonths = 6;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.FamilyRules.Marriage is null || !world.EconomyRules.Enabled) return;
        bool fair = ctx.CurrentTick % world.Calendar.HoursPerYear == 0; // a feira de contratar é uma por ano
        List<Npc>? serving = null, seeking = null;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Service is not null) (serving ??= []).Add(npc);
            else if (fair && Seeks(world, ctx, npc)) (seeking ??= []).Add(npc);
        }
        var driven = fair ? LivingWorld.Simulation.Players.LifeOfferActs.DrivenOf(world) : [];
        var round = fair && serving is not null ? new MarriageRound() : null; // as casas vagas se contam uma vez, não por criado
        if (serving is not null)
            foreach (var npc in serving)
                if (WhyEnds(world, npc) is { } why)
                {
                    End(world, ctx, npc, why);
                    round?.Clear(); // mudou de casa: a conta de antes não vale
                }
                else if (world.IsHeld(npc.Id)) npc.SetService(npc.Service! with { PaidUntilTick = npc.Service.PaidUntilTick + world.Calendar.HoursPerMonth }); // #165: o mês preso não rende soldada
                else if (fair) Renew(world, ctx, npc, round!);
        if (seeking is not null || driven.Count > 0) Place(world, ctx, seeking ?? [], driven);
    }

    private static ServiceCustom? CustomOf(WorldState world, Npc npc) => MarriageMeans.CustomOf(world, npc)?.Service;

    // ---------------------------------------------------------------- entrar

    private static bool Seeks(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.ControllerId is not null || Push(world, npc) is not { } push) return false; // #923, #955: quem é conduzido recebe a proposta
        double temper = 0.5 + (npc.Personality.Openness + npc.Personality.Ambition) / 200.0;
        return ctx.DrawFor("service-leave", unchecked(npc.Id.Value * 1_000_003L + ctx.CurrentTick)) < CustomOf(world, npc)!.Leaning * push * temper;
    }

    /// <summary>Quanto a casa dele e a falta de trabalho o empurram a servir; nulo se não pode ir.</summary>
    private static double? Push(WorldState world, Npc npc)
    {
        if (CustomOf(world, npc) is not { Leaning: > 0 } custom) return null;
        int age = npc.AgeYears(world.CurrentDate);
        if (age < FromAge(world, custom) || age > custom.ToAge || !Free(world, npc) || npc.CourtingWith is not null || world.IsHeld(npc.Id)) return null; // #165: preso não procura casa
        if (world.HouseholdCare?.IsCaregiver(npc.Id.Value) == true) return null; // #151: cuida de um velho da casa: não o larga
        if (npc.Household is not { } id || world.FindHousehold(id) is not { PendingRelocationCity: null } home) return null;
        if (world.Crime?.WardOf(npc.Id.Value) is not null) return null; // #165: espera o pai ou a mãe sair da prisão ou do cativeiro com quem o acolheu
        int kids = 0, grown = 0;
        foreach (var memberId in home.Members)
        {
            if (memberId == npc.Id || world.FindNpc(memberId) is not { IsAlive: true } m) continue;
            if (IsChild(world, m)) kids++; else if (!world.IsHeld(memberId)) grown++; // #165: quem está preso não cuida
        }
        if (grown == 0 && kids > 0) return null; // a casa depende dele
        double crowd = Math.Min(1, (kids + grown) / 6.0);
        double push = grown == 0 ? 1 : 0.2 + 0.4 * crowd + (npc.Employer is null ? 0.4 : 0);
        if (world.FamilyRules.Kin is not null) push += 0.4 * Want(world, home); // #173: a casa que tem pouco que comer manda os filhos servir
        return push;
    }

    /// <summary>Idade de ir servir: a do costume, ou a menor que a criação fora de casa permite (#173).</summary>
    private static int FromAge(WorldState world, ServiceCustom custom) =>
        world.FamilyRules.Kin is { } kin ? Math.Min(custom.FromAge, kin.ServeFromAge) : custom.FromAge;

    /// <summary>Solteiro, sem gravidez e sem filho a criar. O personagem próprio de um jogador ausente não entra: quem muda a vida dele é o dono.</summary>
    private static bool Free(WorldState world, Npc npc)
    {
        if ((npc.PlayerCharacterOf is not null && npc.ControllerId is null) || npc.PregnantUntil is not null || npc.Spouse is not null || (npc.Union?.Unions ?? 0) > 0) return false;
        return !HasChildHere(world, npc);
    }

    private static bool HasChildHere(WorldState world, Npc npc)
    {
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home) return false;
        foreach (var memberId in home.Members)
            if (world.FindNpc(memberId) is { IsAlive: true } m && (m.MotherId == npc.Id || m.FatherId == npc.Id)) return true;
        return false;
    }

    /// <summary>Quanto falta (0..1) à despensa da casa para um mês de comida de todos.</summary>
    private static double Want(WorldState world, Household home)
    {
        double month = home.Members.Count * (double)world.Calendar.DaysPerMonth;
        double food = home.Stock.GetValueOrDefault(new LivingWorld.Domain.Geography.ResourceType(world.EconomyRules.FoodResourceId));
        return month <= 0 ? 0 : Math.Clamp(1 - food / month, 0, 1);
    }

    /// <summary>O laço de quem procura com quem manda na casa: o dele, ou (#173) o dos pais, que arranjam a casa para o filho.</summary>
    private static double Liking(WorldState world, Npc npc, Npc head)
    {
        double liking = Tie(world, npc.Id, head.Id);
        if (world.FamilyRules.Kin is null) return liking;
        if (npc.MotherId is { } mother) liking = Math.Max(liking, 0.8 * Tie(world, mother, head.Id));
        if (Fatherhood.Role(world, npc) is { } father) liking = Math.Max(liking, 0.8 * Tie(world, father, head.Id));
        return liking;
    }

    private static double Tie(WorldState world, NpcId from, NpcId to) =>
        world.Relationships.TryGetValue(new RelationshipKey(from, to), out var tie) ? tie.Affection / 100.0 : 0;

    private sealed class Host(Household home, Npc head, double need, int room)
    {
        public Household Home { get; } = home;
        public Npc Head { get; } = head;
        public double Need { get; } = need;
        public int Room { get; set; } = room;
    }

    private static void Place(WorldState world, TickContext ctx, List<Npc> seeking, IReadOnlyList<Npc> driven)
    {
        var hosts = Hosts(world, driven);
        if (hosts.Count == 0) return;
        foreach (var npc in seeking)
        {
            if (Best(world, hosts, npc, conducted: false) is not { } best)
            {
                // nenhuma casa livre o quis: bate à porta da que um jogador chefia, que responde (#955)
                if (driven.Count > 0 && Best(world, hosts, npc, conducted: true) is { } asked)
                    LivingWorld.Simulation.Players.LifeOfferActs.AskServant(world, asked.Head, npc, YearWage(world, asked.Head));
                continue;
            }
            best.Room--;
            Begin(world, ctx, npc, best.Home, best.Head);
        }
        foreach (var npc in driven)
            if (npc.Service is null && Push(world, npc) is not null && Best(world, hosts, npc, conducted: false) is { } host)
                LivingWorld.Simulation.Players.LifeOfferActs.AskServe(world, npc, host.Head, host.Home, YearWage(world, npc));
    }

    private static Host? Best(WorldState world, List<Host> hosts, Npc npc, bool conducted)
    {
        Host? best = null;
        double bestScore = 0;
        foreach (var host in hosts)
        {
            if (host.Room <= 0 || host.Home.City != npc.City || host.Home.Id == npc.Household || host.Head.ControllerId is not null != conducted) continue;
            double score = host.Need * (0.5 + Liking(world, npc, host.Head));
            if (score > bestScore) (best, bestScore) = (host, score);
        }
        return best;
    }

    private static long YearWage(WorldState world, Npc npc) => CustomOf(world, npc) is { } custom ? (long)(world.Calendar.MonthsPerYear * Wage(world, custom)) : 0;

    /// <summary>#955: o sim de quem um jogador conduz, como criado ou como dono da casa. O motivo, se o trato já não cabe.</summary>
    internal static string? TakeAsked(WorldState world, TickContext ctx, Npc youth, Npc head, long house)
    {
        if (youth.Service is not null || Push(world, youth) is null) return "quem ia servir já não pode ir";
        if (Hosts(world, LivingWorld.Simulation.Players.LifeOfferActs.DrivenOf(world)).Find(h => h.Home.Id.Value == house && h.Head.Id == head.Id) is not { } host || host.Home.City != youth.City
            || host.Home.Id == youth.Household) return "a casa já não precisa de criado, ou não tem com que pagar";
        Begin(world, ctx, youth, host.Home, head);
        return null;
    }

    /// <summary>Casas que tomam criado: com chefe crescido que não serve, moradia, precisão de braço e moeda para o ano dele. Entram as chefiadas por alguém de
    /// <paramref name="driven"/>, que só tomam criado se ele disser sim.</summary>
    private static List<Host> Hosts(WorldState world, IReadOnlyList<Npc> driven)
    {
        var hosts = new List<Host>();
        double board = HouseholdMeans.MonthlyCostPerPerson(world);
        int childMax = world.LifeStageRules.ChildMaxAge, months = world.Calendar.MonthsPerYear;
        var owners = world.FamilyRules.Kin is null ? null : new HashSet<NpcId>(world.Workplaces.Where(w => w.Owner is not null).Select(w => w.Owner!.Value)); // #173: uma vez por feira
        foreach (var home in world.Households)
        {
            if (home.IsEmpty || home.Dwelling is null || home.PendingRelocationCity is not null) continue;
            if (world.FindNpc(home.Head) is not { IsAlive: true, Service: null } head || (head.ControllerId is not null && !driven.Contains(head)) || IsChild(world, head) || world.IsHeld(home.Head)) continue; // #923: tomar criado é de quem conduz; #165: preso não toma
            if (CustomOf(world, head) is not { } custom) continue;
            int kids = 0, hands = 0, frail = 0, serving = 0, living = 0;
            long purse = 0;
            foreach (var id in home.Members)
            {
                if (world.FindNpc(id) is not { IsAlive: true } m) continue;
                living++;
                if (m.Service is not null) { serving++; continue; }
                bool held = world.IsHeld(id); // #165: a boca conta, a moeda e o braço de quem está preso não
                if ((m.ControllerId is null || m.Id == head.Id) && !held) purse += m.Wallet.Amount; // #923: o dinheiro de quem é conduzido só banca criado que ele mesmo tomar como chefe
                int age = m.AgeYears(world.CurrentDate);
                if (age <= childMax) kids++;
                else if (world.LifeStageRules.LifeStageOf(age) == LifeStage.Elder) frail++;
                else if (m.Id != head.Id && m.Id != head.Spouse && !held) hands++;
            }
            double need = 0.3 * Math.Min(3, kids) + 0.4 * Math.Min(2, frail) + (hands == 0 ? 0.4 : 0);
            if (hands == 0 && owners?.Contains(head.Id) == true) need += 0.4; // #173: mestre sem aprendiz
            if (need < 0.5) continue;
            double year = months * (board + Wage(world, custom));
            double spare = purse - HostReserveMonths * board * living - serving * year;
            int room = (int)Math.Min((need >= 1 ? custom.MaxPerHouse : 1) - serving, Math.Floor(spare / year)); // pouca precisão, um só; muita, quantos a casa sustenta: onde há criado costuma haver mais de um
            if (room > 0) hosts.Add(new Host(home, head, need, room));
        }
        hosts.Sort((a, b) => a.Home.Id.Value.CompareTo(b.Home.Id.Value));
        return hosts;
    }

    private static double Wage(WorldState world, ServiceCustom custom)
    {
        var wages = world.EconomyRules.WageByProfession;
        if (wages.Count == 0) return 0;
        long least = long.MaxValue;
        foreach (long w in wages.Values) if (w > 0 && w < least) least = w;
        return least == long.MaxValue ? 0 : custom.WageShare * least;
    }

    internal static void Begin(WorldState world, TickContext ctx, Npc npc, Household host, Npc head)
    {
        var origin = npc.Household is { } id ? world.FindHousehold(id) : null;
        npc.SetService(new ServiceState(origin?.Id.Value ?? -1, ctx.CurrentTick, ctx.CurrentTick + world.Calendar.HoursPerYear, ctx.CurrentTick));
        MoveHome(world, ctx, npc, origin, host);
        if (world.FamilyRules.Kin is { ServiceTeaches: true } && head.Profession != ProfessionType.None) npc.AssignMentor(head.Id); // #173
        ctx.LogEvent(WorldEventKind.ServiceBegan, $"{npc.Id.Value}|{head.Id.Value}|{host.Id.Value}|{origin?.Id.Value ?? -1}", sourceSystem: SystemName);
    }

    /// <summary>Muda de casa; a casa que ele deixa vazia vai com a despensa, que não se perde.</summary>
    private static void MoveHome(WorldState world, TickContext ctx, Npc npc, Household? from, Household to)
    {
        if (from is { Members.Count: 1 })
            foreach (var (resource, amount) in from.Stock.OrderBy(kv => kv.Key.Id).ToList())
                if (amount > 0 && from.Withdraw(resource, amount).IsSuccess) to.Deposit(resource, amount);
        UnionDissolution.Move(world, ctx, npc, from, to);
    }

    // ---------------------------------------------------------------- ficar

    /// <summary>A virada do contrato: a soldada do ano, e a decisão de ficar mais um ano preso ou ficar livre para namorar.</summary>
    private static void Renew(WorldState world, TickContext ctx, Npc npc, MarriageRound round)
    {
        bool paid = PayWage(world, ctx, npc);
        if (npc.ControllerId is not null) // #923: largar o serviço ou se prender por mais um ano é de quem conduz
        {
            npc.SetService(npc.Service! with { BoundUntilTick = ctx.CurrentTick });
            return;
        }
        if (!paid || npc.AgeYears(world.CurrentDate) >= CustomOf(world, npc)!.LeaveAge)
        {
            End(world, ctx, npc, paid ? "idade" : "sem-paga");
            round.Clear();
            return;
        }
        bool ready = npc.PlayerCharacterOf is not null // o costume não prende mais um ano o personagem de um jogador
                     || (MarriageMeans.Willingness(world, npc, round) >= world.FamilyRules.CourtshipThreshold && MarriageMeans.HasHalfTheSetup(world, npc, round));
        var state = npc.Service!;
        npc.SetService(state with { BoundUntilTick = ready ? ctx.CurrentTick : ctx.CurrentTick + world.Calendar.HoursPerYear });
    }

    /// <summary>A soldada dos meses que faltam pagar, da carteira de quem manda na casa e dos seus. Quem ganha fora serve pela cama e
    /// pela comida. Falso se a casa não pagou nem metade.</summary>
    private static bool PayWage(WorldState world, TickContext ctx, Npc npc)
    {
        var state = npc.Service!;
        long months = (ctx.CurrentTick - state.PaidUntilTick) / world.Calendar.HoursPerMonth;
        if (months <= 0) return true;
        npc.SetService(state with { PaidUntilTick = ctx.CurrentTick });
        if (npc.Employer is not null || CustomOf(world, npc) is not { } custom) return true;
        long due = (long)(months * Wage(world, custom)), paid = 0;
        if (due <= 0 || npc.Household is not { } id || world.FindHousehold(id) is not { } home) return true;
        foreach (var memberId in home.Members.OrderByDescending(m => m == home.Head).ThenBy(m => m.Value).ToList())
        {
            if (paid >= due) break;
            if (world.FindNpc(memberId) is not { IsAlive: true, Service: null } payer || payer.Wallet.Amount <= 0 || world.IsHeld(memberId)) continue;
            if (payer.ControllerId is not null && memberId != home.Head) continue; // #923: quem é conduzido só paga o criado que tomou como chefe
            long take = Math.Min(due - paid, payer.Wallet.Amount);
            if (!payer.TryDebitWallet(new Money(take)).IsSuccess) continue;
            npc.CreditWallet(new Money(take));
            paid += take;
        }
        return paid * 2 >= due;
    }

    // ---------------------------------------------------------------- sair

    private static string? WhyEnds(WorldState world, Npc npc)
    {
        if (CustomOf(world, npc) is null) return "idade";
        if (npc.Household is not { } id || world.FindHousehold(id) is not { } home || !HasMaster(world, home)) return "casa-acabou";
        if (home.IsHomeless) return "casa-acabou";
        if (npc.ControllerId is not null) return null; // #923: o resto é decisão, e a decisão é de quem conduz
        if (npc.PregnantUntil is not null || HasChildHere(world, npc)) return "gravidez";
        // a casa dele ficou só com crianças, ou com o pai ou a mãe que depende e não tem quem cuide: ele é preciso lá
        if (world.FindHousehold(new HouseholdId(npc.Service!.Origin)) is { IsEmpty: false } origin && origin.City == npc.City
            && (!HouseholdRedistribution.HasLivingAdultOrElder(world, origin, world.LifeStageRules, world.CurrentDate) || ParentNeedsCare(world, npc, origin))) return "voltou";
        return null;
    }

    /// <summary>#151: o pai ou a mãe de <paramref name="npc"/> mora em <paramref name="origin"/>, depende de cuidado e não tem ninguém.</summary>
    private static bool ParentNeedsCare(WorldState world, Npc npc, Household origin)
    {
        if (world.HouseholdCare is not { Elders.Count: > 0 } book || HouseholdCare.Rules(world) is not { } rules
            || !HouseholdCare.CanCare(world, rules, npc, world.CurrentDate.TotalHours)) return false;
        bool Alone(NpcId? id) => id is { } who && origin.Members.Contains(who) && !world.IsHeld(who) && book.ElderOf(who.Value) is { Dependent: true, Caregiver: null };
        return Alone(npc.MotherId) || Alone(Fatherhood.Role(world, npc));
    }

    /// <summary>Alguém crescido da própria família da casa (não um criado) mora nela.</summary>
    internal static bool HasMaster(WorldState world, Household home)
    {
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true, Service: null } m && !IsChild(world, m)) return true;
        return false;
    }

    /// <summary>Fim do serviço: recebe o que lhe devem e volta para a casa de onde veio (se ainda tem gente e fica na cidade), a de um
    /// parente, ou uma só dele. Os filhos dele vão junto.</summary>
    internal static void End(WorldState world, TickContext ctx, Npc npc, string why)
    {
        if (npc.Service is not { } state) return;
        var host = npc.Household is { } id ? world.FindHousehold(id) : null;
        Close(world, ctx, npc, why);
        var children = new List<Npc>();
        if (host is not null)
            foreach (var memberId in host.Members)
                if (world.FindNpc(memberId) is { IsAlive: true } m && (m.MotherId == npc.Id || m.FatherId == npc.Id) && IsChild(world, m)) children.Add(m);
        var home = world.FindHousehold(new HouseholdId(state.Origin)) is { IsEmpty: false, PendingRelocationCity: null } origin && origin.City == npc.City
            ? origin : null;
        if (home is null)
            foreach (var kin in UnionDissolution.KinHomes(world, npc))
                if (kin.Id != host?.Id && kin.City == npc.City) { home = kin; break; }
        if (home is null)
        {
            home = new Household(world.NextHouseholdIdAndAdvance(), host?.Location ?? npc.CurrentLocation, npc.Id, [npc.Id], city: npc.City);
            world.AddHousehold(home);
        }
        // a casa em que servia nunca fica para ele: se a família dela acabou, a despensa que sobrou é da cidade
        if (host is not null && !HasFamily(world, host, null) && host.Members.All(m => m == npc.Id || children.Any(c => c.Id == m)))
            EstateSystem.ForfeitPantry(world, host, null, npc.City);
        foreach (var child in children) UnionDissolution.Move(world, ctx, child, host, home);
        UnionDissolution.Move(world, ctx, npc, host, home);
    }

    /// <summary>Mora em <paramref name="home"/> alguém da própria família da casa, de qualquer idade (quem está fora do mundo por um tempo
    /// conta), além de <paramref name="gone"/>? Criado e filho de criado não são da família.</summary>
    internal static bool HasFamily(WorldState world, Household home, NpcId? gone)
    {
        foreach (var id in home.Members)
            if (id != gone && world.FindNpc(id) is { Service: null } m && (m.IsAlive || m.IsAway) && !IsOfServant(world, home, m)) return true;
        return false;
    }

    private static bool IsOfServant(WorldState world, Household home, Npc child)
    {
        if (!IsChild(world, child)) return false;
        foreach (var id in home.Members)
            if ((child.MotherId == id || child.FatherId == id) && world.FindNpc(id) is { IsAlive: true, Service: not null }) return true;
        return false;
    }

    /// <summary>A casa que é de <paramref name="npc"/>: a de onde ele saiu para servir (se ainda existe), ou aquela em que mora.</summary>
    internal static Household? OwnHome(WorldState world, Npc npc) => npc.Service is { } state
        ? world.FindHousehold(new HouseholdId(state.Origin)) is { IsEmpty: false } origin ? origin : null
        : npc.Household is { } id ? world.FindHousehold(id) : null;

    /// <summary>Alguém deixou <paramref name="home"/> sem morrer (banido, emigrado, sumido): se da família não sobrou ninguém, a despensa vai a
    /// <paramref name="keeper"/> ou à cidade e os criados voltam para as casas deles.</summary>
    internal static void AfterLeaving(WorldState world, TickContext ctx, Household home, Npc? keeper, CityId from)
    {
        if (!HasFamily(world, home, null)) EstateSystem.ForfeitPantry(world, home, keeper, from);
        if (!home.IsEmpty) Dismiss(world, ctx, home, "casa-acabou");
    }

    /// <summary>Voltou ao mundo: os meses fora não rendem soldada, como os de quem está preso.</summary>
    internal static void SkipAway(Npc npc, long now, long awayMs)
    {
        if (npc.Service is { } state) npc.SetService(state with { PaidUntilTick = Math.Min(now, state.PaidUntilTick + awayMs / WorldMillis.PerHour) });
    }

    /// <summary>Encerra o contrato sem mudar ninguém de casa (quem casa ou parte já tem para onde ir).</summary>
    internal static void Close(WorldState world, TickContext ctx, Npc npc, string why)
    {
        if (npc.Service is not { } state) return;
        PayWage(world, ctx, npc);
        npc.SetService(null);
        if (world.FamilyRules.Kin is { ServiceTeaches: true } && npc.Mentor is { } master && world.FindNpc(master)?.Household == npc.Household) npc.ClearMentor();
        double years = (ctx.CurrentTick - state.SinceTick) / (double)world.Calendar.HoursPerYear;
        ctx.LogEvent(WorldEventKind.ServiceEnded,
            string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{npc.Id.Value}|{npc.Household?.Value ?? -1}|{years:F1}|{why}"), sourceSystem: SystemName);
    }

    /// <summary>A casa muda de cidade, se desfaz ou perde o último crescido da família: os criados dela voltam para as deles.
    /// <paramref name="leaving"/> = quem está saindo e não conta mais como dono.</summary>
    internal static void Dismiss(WorldState world, TickContext ctx, Household home, string why, NpcId? leaving = null)
    {
        if (world.FamilyRules.Marriage is null) return;
        List<Npc>? serving = null;
        bool master = false;
        foreach (var id in home.Members)
        {
            if (id == leaving || world.FindNpc(id) is not { IsAlive: true } m) continue;
            if (m.Service is not null) (serving ??= []).Add(m);
            else if (!IsChild(world, m)) master = true;
        }
        if (serving is null || (master && why != "mudanca")) return;
        foreach (var npc in serving) End(world, ctx, npc, why);
    }

    private static bool IsChild(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;
}
