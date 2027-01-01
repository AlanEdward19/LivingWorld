using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#427 (AD-332): quem conserta a peça quebrada da casa é uma pessoa, em dado (<c>Repair</c>). Na lista de conserto da casa (o chuveiro queimado, a torneira que pinga, o fogão, a geladeira,
/// <see cref="FoodSpoilage"/>), cada peça ganha quem a conserta: primeiro o morador com a habilidade da peça (o maior, desempate pelo menor id), que compra só a peça (as moedas vão à loja que a vende),
/// espera estar em casa, acordado, sem compromisso perto e dentro do horário do dado, e conserta na peça (o uso <c>Repair.use</c>, com a pose dele), com a chance de falhar pela habilidade; falhou, a casa
/// chama quem é do ofício. Sem morador que saiba, o ofício que atende chamados (<c>CareerDef.Calls</c>, a mesma habilidade) é chamado: no horário do posto, com gente em casa para abrir e dinheiro para
/// pagar, vai a pé até a casa (o destino do trabalho vira a casa do chamado, a mesma viagem do corpo), conserta e recebe a mão de obra na carteira (a peça vai à loja). O prazo vem da agenda dele e da
/// casa, não de um número. Sem ninguém (o controle sem o ofício), o caminho de antes (o prazo <c>repair.hours</c>, pago à loja). A mesma regra para o jogador e o NPC: o corpo conduzido com o
/// livre-arbítrio é como o NPC; sem ele, o jogador escolhe "Consertar" na roda da casa. #430 (AD-351): com <c>Repair.shop</c> o morador não compra a peça de casa: vai a pé à loja que tem a peça de
/// reposição no estoque (o caminho das compras, <see cref="ShopTrip"/>), compra no balcão e, de volta, conserta. A loja fechada na chegada ou sem a peça: o conserto espera.</summary>
public static class HomeRepair
{
    /// <summary>O evento do ofício a caminho do chamado (no <see cref="CareerSystem"/>): <c>rp|npc|ms</c>.</summary>
    public const string PollEvent = "rp";

    private const long MinuteMs = 60_000L;
    private const long PollMs = 2 * MinuteMs;

    public static RepairRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Repair;

    /// <summary>A peça tem uma pessoa para consertar: não espera o prazo do dado (o caminho de antes).</summary>
    internal static bool ByPerson(WorldState world, BrokenStorage b) => b.By is not null && RulesOf(world) is not null;

    /// <summary>O uso de consertar na peça <paramref name="descriptor"/> (a pose e o efeito do dado, o lugar do primeiro uso dela), ou nulo se não é o uso de consertar ou a peça não se conserta.</summary>
    internal static ObjectUseDef? UseOn(WorldState world, ObjectDescriptor descriptor, string useId)
    {
        if (RulesOf(world) is not { } rules || rules.Use.Id != useId || rules.Item(descriptor.Id) is not { } item) return null;
        var anchor = descriptor.Uses?.FirstOrDefault(u => !u.Hidden && u.Slot is not null) ?? descriptor.Uses?.FirstOrDefault();
        var use = item.Pose is { } pose ? rules.Use with { Pose = pose } : rules.Use; // #428: a lâmpada se troca em pé
        return anchor is null ? use : use with { Slot = anchor.Slot, Facing = anchor.Facing };
    }

    /// <summary>O catálogo que o cliente vê: cada peça que se conserta ganha o uso de consertar (a pose e o lugar), para quem a conserta aparecer na peça.</summary>
    public static IReadOnlyList<ObjectDescriptor> Served(WorldState world, IReadOnlyList<ObjectDescriptor> objects)
    {
        if (RulesOf(world) is not { } rules) return objects;
        var list = new ObjectDescriptor[objects.Count];
        for (int i = 0; i < objects.Count; i++)
            list[i] = UseOn(world, objects[i], rules.Use.Id) is { } use ? objects[i] with { Uses = [.. objects[i].Uses ?? [], use] } : objects[i];
        return list;
    }

    private static double SkillOf(Npc npc, RepairItem item) => npc.Skills.Get(new SkillType(item.Skill));

    private static bool Adult(WorldState world, Npc npc) => npc.AgeYears(world.CurrentDate) >= 16;

    internal static long Wallets(WorldState world, Household household)
    {
        long sum = 0;
        foreach (var m in household.Members)
            if (world.FindNpc(m) is { IsAlive: true, Service: null } n) sum += n.Wallet.Amount; // #192: a soldada do criado é dele
        return sum;
    }

    /// <summary>Tira até <paramref name="amount"/> das carteiras da casa (em ordem de id); devolve quanto tirou.</summary>
    internal static long Charge(WorldState world, Household household, long amount)
    {
        long left = amount;
        foreach (var n in household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n is { IsAlive: true, Service: null }))
        {
            long take = Math.Min(left, n.Wallet.Amount);
            if (take > 0 && n.TryDebitWallet(new Money(take)).IsSuccess) left -= take;
            if (left == 0) break;
        }

        return amount - left;
    }

    /// <summary>O que a casa ainda paga pelo conserto de <paramref name="b"/> (a peça já comprada pelo morador que tentou saiu do custo).</summary>
    private static long Due(BrokenStorage b) => Math.Max(0, b.Cost);

    /// <summary>As horas do conserto pelo prazo do dado (o caminho de antes) da peça <paramref name="obj"/>: o do desgaste (#428: também a geladeira).</summary>
    private static double RepairHoursOf(WorldState world, string obj) => FurnitureWear.RulesOf(world)?.Item(obj)?.RepairHours ?? 0;

    /// <summary>O índice da peça quebrada na mobília da casa: o do móvel gasto, ou a primeira peça posta do objeto (a geladeira, o freezer).</summary>
    private static int PieceOf(WorldState world, Household household, BrokenStorage b)
    {
        if (b.Piece is { } piece) return piece;
        if (world.ObjectCatalog is not { } catalog || household.Dwelling is not { } d || world.FindBuilding(d) is not { } home) return -1;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && pieces[i].Id == b.Object) return i;
        return -1;
    }

    /// <summary>O nome da parte que se conserta: o do dado do conserto, o do desgaste ("a resistência do chuveiro") ou o do objeto.</summary>
    private static string NameOf(WorldState world, string obj) =>
        RulesOf(world)?.Item(obj)?.Name ?? FurnitureWear.RulesOf(world)?.Item(obj)?.Name ?? world.ObjectCatalog?.Find(obj)?.Name ?? obj;

    /// <summary>De hora em hora (no <see cref="CareerSystem"/>): cada peça quebrada que uma pessoa pode consertar ganha quem conserta (o morador que sabe; sem ele, o ofício que atende chamados), o morador
    /// começa quando pode e o ofício chamado vai à casa no horário dele. Sem o bloco, nada.</summary>
    public static void Hourly(WorldState world, TickContext ctx, long nowMs)
    {
        if (RulesOf(world) is not { } rules || world.Food?.Houses is not { Count: > 0 } houses) return;
        HashSet<long>? waiting = null;
        foreach (var house in houses.ToList())
        {
            if (house.PartTrip is { } stale && nowMs - stale.BackMs > WorldMillis.PerHour) // #694: com a folga de uma passada (de hora em hora ela corre antes da volta de minutos atrás, e a peça nunca chegava); #430: a volta que não chegou (quem foi morreu ou mudou de casa no caminho): a ida acaba, a casa volta a poder buscar a peça
            {
                house.PartTrip = null;
                world.FoodLedger().PartsOut--;
                world.FoodChanged();
            }

            if (house.Broken is not { Count: > 0 } broken || world.FindHousehold(new HouseholdId(house.Household)) is not { Dwelling: not null } household) continue;
            foreach (var b in broken.ToList())
            {
                if (rules.Item(b.Object) is not { } item) continue;
                if (HomePlan.ReplacementOrdered(world, household, b.Object)) // #422: a casa já comprou a nova pelo plano (a caminho ou no depósito): ninguém conserta a velha, o chamado sai
                {
                    if (b.By is { } doing && !(world.FindNpc(new NpcId(doing)) is { } fixer && Repairing(fixer, rules))) { b.By = null; b.Pro = false; world.FoodChanged(); }
                    continue;
                }

                if (b.By is { } by && !Valid(world, household, b, item, by)) { b.By = null; b.Pro = false; world.FoodChanged(); }
                if (b.By is null) Assign(world, rules, household, b, item, nowMs);
                if (b.By is not { } who || world.FindNpc(new NpcId(who)) is not { } npc) continue;
                if (b.Pro)
                {
                    Dispatch(world, ctx, npc, nowMs);
                    if (!Repairing(npc, rules) && CallFor(world, npc, nowMs) is null && OnShift(world, npc, nowMs) && (waiting ??= []).Add(npc.Id.Value))
                        for (long at = nowMs + DoorCheckMs; at < nowMs + WorldMillis.PerHour; at += DoorCheckMs) PollAt(ctx, npc, at); // #431: a porta
                }
                else if (Calls(world, npc, item) && OnShift(world, npc, nowMs)) Dispatch(world, ctx, npc, nowMs); // #431: o ofício conserta a casa dele no turno, como um chamado
                else TryStart(world, ctx, rules, household, house, b, item, npc, nowMs);
            }
        }
    }

    /// <summary>#431: no turno, com o chamado e ninguém em casa na hora cheia, o ofício confere a porta de novo de tempos em tempos dentro da hora (quem chega do trabalho às 18h15 o recebe às 18h15,
    /// não na hora cheia seguinte, já fora do turno). Sem isso, a casa de quem trabalha no mesmo horário que ele não era atendida nunca.</summary>
    private const long DoorCheckMs = 15 * MinuteMs;

    internal static bool OnShift(WorldState world, Npc pro, long nowMs) => world.Careers?.JobOf(pro.Id.Value) is { ArriveMs: > 0 } job && nowMs < job.WorkEndMs;

    /// <summary>Quem foi escolhido ainda pode: vivo; o morador ainda mora na casa e sabe; o ofício ainda tem o emprego que atende chamados e não está nas mãos do jogador sem livre-arbítrio.</summary>
    private static bool Valid(WorldState world, Household household, BrokenStorage b, RepairItem item, long by)
    {
        if (world.FindNpc(new NpcId(by)) is not { IsAlive: true } npc || SkillOf(npc, item) < item.MinSkill) return false;
        if (!b.Pro) return household.Members.Contains(npc.Id) && (!NeedsTrip(world, b, item, npc) || Carries(world, item)); // #430: sem loja que venda a peça, o morador não tem como consertar
        return Calls(world, npc, item) && (npc.ControllerId is null || CriticalNeeds.FreeWill(world, npc));
    }

    /// <summary>O emprego de <paramref name="npc"/> atende chamados da habilidade da peça.</summary>
    private static bool Calls(WorldState world, Npc npc, RepairItem item) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && CareerWork.CatalogOf(world)?.Find(job.Career) is { Calls: true, SkillId: { } skill } && skill == item.Skill;

    private static void Assign(WorldState world, RepairRules rules, Household household, BrokenStorage b, RepairItem item, long nowMs)
    {
        Npc? best = null;
        if (!b.SelfFailed) // #430: sem loja que venda a peça na cidade, quem sabe não tem com que consertar (o ofício traz a dele)
            foreach (var m in household.Members)
                if (world.FindNpc(m) is { IsAlive: true } n && Adult(world, n) && (!NeedsTrip(world, b, item, n) || Carries(world, item)) && (n.ControllerId is null || CriticalNeeds.FreeWill(world, n)) && SkillOf(n, item) >= item.MinSkill
                    && (best is null || SkillOf(n, item) > SkillOf(best, item) || SkillOf(n, item) == SkillOf(best, item) && n.Id.Value < best.Id.Value)) best = n;
        if (best is not null)
        {
            b.By = best.Id.Value;
            b.Pro = false;
            b.CalledMs = nowMs;
            world.FoodChanged();
            return;
        }

        if (world.Careers is not { Jobs.Count: > 0 } ledger || Wallets(world, household) < Due(b)) return; // sem com que pagar, a casa não chama (espera, como o conserto de antes)
        foreach (var job in ledger.Jobs)
            if (world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true } n && n.City == household.City && n.Household != household.Id && Calls(world, n, item) && SkillOf(n, item) >= item.MinSkill && (n.ControllerId is null || CriticalNeeds.FreeWill(world, n))
                && (best is null || SkillOf(n, item) > SkillOf(best, item) || SkillOf(n, item) == SkillOf(best, item) && n.Id.Value < best.Id.Value)) best = n;
        if (best is null) return; // ninguém do ofício: o caminho de antes (o prazo do dado)
        b.By = best.Id.Value;
        b.Pro = true;
        b.CalledMs = nowMs;
        world.FoodChanged();
        Tell(world, rules, household, "called", nowMs, 0, ("{who}", best.Name), ("{item}", NameOf(world, b.Object)));
    }

    /// <summary>O morador começa o conserto se pode agora: em casa, acordado, sem tarefa (o passatempo cede), sem necessidade crítica, no horário do dado, com tempo antes do próximo compromisso e com
    /// dinheiro para a peça (ou já com ela). Compra a peça ao começar.</summary>
    private static void TryStart(WorldState world, TickContext ctx, RepairRules rules, Household household, HouseFood house, BrokenStorage b, RepairItem item, Npc npc, long nowMs)
    {
        if (npc.BodyTask is { Action: ObjectUsage.Action, Use: { } use } && use == rules.Use.Id) return; // já está consertando
        if (house.PartTrip is not null) return; // #430: alguém da casa está na loja buscando a peça
        if (npc.ControllerId is not null && !CriticalNeeds.FreeBody(world, npc)) return; // o jogador conduz: ele escolhe "Consertar" na roda
        int hour = (int)(nowMs % ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour) / WorldMillis.PerHour);
        if (hour < rules.FromHour || hour >= rules.ToHour || !Free(world, npc, household, nowMs)) return;
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave <= nowMs + (item.WorkMin + rules.SlackMin) * MinuteMs) return;
        if (NeedsTrip(world, b, item, npc)) Fetch(world, ctx, rules, household, house, b, item, npc, nowMs, ordered: false); // #430: primeiro a ida à loja da peça; o conserto, na volta
        else Begin(world, ctx, rules, household, house, b, item, npc, nowMs);
    }

    // ------------------------------------------------------------------------------------------------ #430: a ida à loja da peça

    /// <summary>A peça ainda precisa ser buscada na loja: com <c>Repair.shop</c>, o morador sem a peça comprada e com peça a pagar. O ofício traz a dele (#431: também na própria casa: quem é do
    /// ofício que atende chamados da habilidade conserta a casa dele com a peça que leva, como na casa do freguês; a peça é paga à loja ao começar).</summary>
    private static bool NeedsTrip(WorldState world, BrokenStorage b, RepairItem item, Npc npc) =>
        RulesOf(world)?.Shop is not null && !b.Pro && b.PartCoins == 0 && Math.Min(item.Part, b.Cost) > 0 && !Calls(world, npc, item);

    /// <summary>Alguma loja em funcionamento trabalha com a peça de reposição, mesmo sem ela no estoque agora (o fornecedor repõe): sem nenhuma, o morador não tem onde buscar a peça.
    /// #428: a peça da troca é a do item (a lâmpada, no mercado), senão a de <c>Repair.shop</c>.</summary>
    private static bool Carries(WorldState world, RepairItem item)
    {
        if (RulesOf(world) is not { Shop: not null } rules || rules.PartResource(item) is not { } part) return false;
        var resource = new ResourceType(part);
        foreach (var w in world.Workplaces)
            if (!w.Closed && w.Stock.ContainsKey(resource)) return true;
        return false;
    }

    /// <summary>A loja com a peça de reposição no estoque (a de menor id), ou nula: falta a peça.</summary>
    private static Workplace? PartStore(WorldState world, int part)
    {
        var resource = new ResourceType(part);
        Workplace? best = null;
        foreach (var w in world.Workplaces)
            if (!w.Closed && w.Stock.GetValueOrDefault(resource) >= 1 && (best is null || w.Id.Value < best.Id.Value)) best = w;
        return best;
    }

    /// <summary>A ida de <paramref name="npc"/> à loja da peça, ou nula (também para o HUD do corpo ausente).</summary>
    public static PartTrip? TripOf(WorldState world, Npc npc) =>
        world.Food is { PartsOut: > 0 } food && npc.Household is { } h && food.Of(h.Value)?.PartTrip is { } trip && trip.Npc == npc.Id.Value ? trip : null;

    /// <summary>A pessoa está na loja buscando a peça do conserto (fora do mapa).</summary>
    public static bool IsAway(WorldState world, Npc npc) => TripOf(world, npc) is not null;

    /// <summary>Sai para a loja que tem a peça (as guardas comuns da ida a pé: a loja aberta na chegada, a volta com tempo para o conserto antes do próximo compromisso, a refeição da casa primeiro), se a
    /// casa tem com que pagar a peça. <paramref name="ordered"/>: a ordem do jogador. Devolve o motivo de não ter saído, ou nulo.</summary>
    private static string? Fetch(WorldState world, TickContext ctx, RepairRules rules, Household household, HouseFood house, BrokenStorage b, RepairItem item, Npc npc, long nowMs, bool ordered)
    {
        if (rules.Shop is not { } shop) return "sem loja da peça";
        if (PartStore(world, rules.PartResource(item) ?? shop.Resource) is not { } store) return "a loja não tem a peça";
        if (Wallets(world, household) < Math.Min(item.Part, b.Cost)) return "sem dinheiro para a peça";
        if (ShopTrip.Plan(world, npc, store, shop.WalkMin, shop.StayMin, rules.SlackMin + item.WorkMin, nowMs, ordered) is not { } plan)
            return CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, store.LocationType.Id, nowMs + ShopTrip.WalkMs(world, npc, store, shop.WalkMin))
                ? "a loja está fechada na chegada" : "não dá tempo antes do próximo compromisso";
        house.PartTrip = new PartTrip { Npc = npc.Id.Value, Object = b.Object, Store = store.Id.Value, AtMs = plan.AtMs, BackMs = plan.BackMs };
        world.FoodLedger().PartsOut++;
        world.FoodChanged();
        Wardrobe.Outing(world, npc, nowMs, store.Location); // a roupa de sair (no frio, o agasalho), como para o mercado
        ShopTrip.Leave(world, ctx, npc, plan, "ra", "rb", nowMs, store.Location, store, ShopTrip.WalkMs(world, npc, store, shop.WalkMin));
        return null;
    }

    /// <summary>Os eventos da ida: na chegada (<c>ra</c>) a compra da peça no balcão; na volta (<c>rb</c>) entra em casa e começa o conserto com a peça na mão. Evento que já não é o da ida dela sai sem efeito.</summary>
    public static void TripEvent(WorldState world, TickContext ctx, Npc npc, long atMs, string stage)
    {
        if (npc.Household is not { } hid || world.Food?.Of(hid.Value) is not { PartTrip: { } trip } house || trip.Npc != npc.Id.Value || world.FindHousehold(hid) is not { } household) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (stage == "ra" && trip.AtMs == atMs && !trip.Done)
        {
            trip.Done = true;
            if (npc.IsAlive) Counter(world, npc, household, house, trip, nowMs);
            world.FoodChanged();
            return;
        }

        if (stage != "rb" || trip.BackMs != atMs) return;
        house.PartTrip = null;
        world.FoodLedger().PartsOut--;
        world.FoodChanged();
        ShopTrip.Return(world, ctx, npc);
        if (!npc.IsAlive || Crime.Seizure.Holds(world, npc) || RulesOf(world) is not { } rules || house.Broken?.FirstOrDefault(x => x.Object == trip.Object && x.By == npc.Id.Value && !x.Pro && x.PartCoins > 0) is not { } b
            || rules.Item(b.Object) is not { } item) return; // sem a peça (a loja sem ela, a casa sem dinheiro): o conserto espera
        bool ownChoice = npc.ControllerId is null || CriticalNeeds.FreeBody(world, npc);
        if (ownChoice && ObjectUsage.HasCriticalNeed(world, npc, nowMs)) return; // o crítico primeiro; a hora seguinte retoma o conserto com a peça já em casa
        Begin(world, ctx, rules, household, house, b, item, npc, nowMs); // a peça na mão: o conserto (o jogador mandou; o NPC foi para isso)
    }

    /// <summary>#1264: pega no meio da ida: a peça já paga fica com a casa, que a põe quando puder.</summary>
    internal static void CutTrip(WorldState world, TickContext ctx, Npc npc)
    {
        if (TripOf(world, npc) is not { } trip) return;
        trip.BackMs = world.CurrentDate.TotalMilliseconds;
        TripEvent(world, ctx, npc, trip.BackMs, "rb");
    }

    /// <summary>No balcão: a loja aberta com a peça no estoque e a casa com com que pagar; a peça sai do estoque, as moedas vão ao caixa e a peça fica comprada (fora do custo que falta).</summary>
    private static void Counter(WorldState world, Npc npc, Household household, HouseFood house, PartTrip trip, long nowMs)
    {
        if (RulesOf(world) is not { Shop: { } shop } rules || world.FindWorkplace(new WorkplaceId(trip.Store)) is not { Closed: false } store) return;
        WorkTalk.AtCounter(world, npc, store, nowMs); // #357: o freguês e quem atende trocam umas palavras no balcão
        var b = house.Broken?.FirstOrDefault(x => x.Object == trip.Object && !x.Pro && x.PartCoins == 0);
        if (b is null || rules.Item(b.Object) is not { } item) return;
        var resource = new ResourceType(rules.PartResource(item) ?? shop.Resource); // #428: a lâmpada é do mercado
        if (store.Stock.GetValueOrDefault(resource) < 1) return;
        long part = Math.Min(item.Part, b.Cost);
        if (part <= 0 || Wallets(world, household) < part || !store.Withdraw(resource, 1).IsSuccess) return;
        long paid = Charge(world, household, part);
        store.CreditTreasury(new Money(paid));
        world.RecordTrade(store.Id, resource, nowMs / ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour), 1, paid);
        b.PartCoins = paid;
        b.Cost = Math.Max(0, b.Cost - paid); // a peça comprada sai do que a casa ainda deve pelo conserto
    }

    /// <summary>O corpo está livre em casa para começar: vivo, dentro dela, acordado, sem ir a lugar nenhum, sem tarefa que não seja por vontade, sem fila e sem necessidade crítica.</summary>
    private static bool Free(WorldState world, Npc npc, Household household, long nowMs) =>
        npc.IsAlive && household.Dwelling is { } d && PlayerGround.InsideBuilding(world, npc) == d.Value && npc.CurrentAction is not (ActionType.Sleep or ActionType.Travel or ActionType.Work)
        && !CareerWork.IsAway(world, npc) && !Visits.Holds(world, npc) && !Fainting.Holds(npc) && npc.BodyTask is null or { Action: ObjectUsage.Action, Auto: true } && npc.UseQueue is not { Count: > 0 }
        && !ObjectUsage.HasCriticalNeed(world, npc, nowMs) && !CriticalNeeds.InCare(world, npc, nowMs);

    /// <summary>Começa o uso de consertar na peça; o morador compra a peça agora (as moedas vão à loja que a vende). Falso se não deu para começar.</summary>
    private static bool Begin(WorldState world, TickContext ctx, RepairRules rules, Household household, HouseFood house, BrokenStorage b, RepairItem item, Npc npc, long nowMs)
    {
        if (HomePlan.ReplacementOrdered(world, household, b.Object)) return false; // #422: a nova já foi comprada: não começa o conserto da velha
        long part = b.PartCoins > 0 || b.Pro ? 0 : Math.Min(item.Part, b.Cost);
        if (part > 0 && Wallets(world, household) < part) return false;
        int piece = PieceOf(world, household, b);
        if (piece < 0 || household.Dwelling is not { } dwelling) return false;
        ObjectUsage.YieldAuto(world, ctx, npc);
        if (npc.BodyTask is null && nowMs < npc.StepReadyAtMs) npc.Step(nowMs, 0, nowMs); // à toa: o despertar marcado não segura o corpo (como quem é chamado)
        if (!ObjectUsage.Begin(world, ctx, npc, dwelling.Value, piece, rules.Use.Id, item.WorkMin * MinuteMs).IsSuccess) return false;
        if (part > 0)
        {
            long paid = Charge(world, household, part);
            FoodSpoilage.CreditSeller(world, household, b.Object, paid);
            b.PartCoins = paid;
            b.Cost = Math.Max(0, b.Cost - paid); // a peça comprada sai do que a casa ainda deve pelo conserto (se o morador não conseguir, quem vier cobra só a mão de obra)
            world.FoodChanged();
        }

        return true;
    }

    /// <summary>A casa e a peça do chamado de <paramref name="pro"/> que dá para atender agora, ou nulo: no turno dele (já chegou ao posto e o horário não acabou), o chamado mais antigo, com alguém
    /// acordado em casa para abrir a porta e dinheiro para pagar.</summary>
    private static (Household Household, HouseFood House, BrokenStorage Broken, RepairItem Item)? CallFor(WorldState world, Npc pro, long nowMs)
    {
        if (RulesOf(world) is not { } rules || world.Food?.Houses is not { Count: > 0 } houses || world.Careers?.JobOf(pro.Id.Value) is not { ArriveMs: > 0 } job || nowMs >= job.WorkEndMs) return null;
        (Household, HouseFood, BrokenStorage, RepairItem)? best = null;
        long bestAt = long.MaxValue;
        foreach (var house in houses)
        {
            if (house.Broken is not { Count: > 0 } broken) continue;
            foreach (var b in broken)
            {
                if (b.By != pro.Id.Value || b.CalledMs >= bestAt || rules.Item(b.Object) is not { } item) continue;
                bool own = !b.Pro && pro.Household?.Value == house.Household && Calls(world, pro, item); // #431: a casa dele, pelo turno (a peça que ele leva; a porta é dele)
                if (!b.Pro && !own) continue;
                if (world.FindHousehold(new HouseholdId(house.Household)) is not { Dwelling: { } d } household || Wallets(world, household) < (own ? Math.Min(item.Part, b.Cost) : Due(b))) continue;
                if (!own && !Repairing(pro, rules) && !SomeoneHome(world, household, d.Value)) continue;
                best = (household, house, b, item);
                bestAt = b.CalledMs;
            }
        }

        return best;
    }

    private static bool Repairing(Npc npc, RepairRules rules) => npc.BodyTask is { Action: ObjectUsage.Action, Use: { } use } && use == rules.Use.Id;

    private static bool SomeoneHome(WorldState world, Household household, long dwelling)
    {
        foreach (var m in household.Members)
            if (world.FindNpc(m) is { IsAlive: true } n && Adult(world, n) && n.CurrentAction != ActionType.Sleep && !CareerWork.IsAway(world, n) && PlayerGround.InsideBuilding(world, n) == dwelling) return true;
        return false;
    }

    /// <summary>O destino do trabalho de quem é do ofício com um chamado que dá para atender agora: a casa do chamado (a mesma viagem do posto). Nulo sem chamado (o posto de sempre).</summary>
    internal static CellCoord? CallDestinationOf(WorldState world, Npc npc) =>
        RulesOf(world) is null || world.Careers is null ? null : CallFor(world, npc, world.CurrentDate.TotalMilliseconds) is { } call ? call.Household.Location : null;

    /// <summary>#491: o bairro tem serviço para <paramref name="pro"/>: um chamado já dele (esperando a porta ou o dinheiro) ou uma quebra na casa dele que o ofício conserta. Com isso, ele não sai
    /// para um chamado de fora do mapa (o bairro primeiro).</summary>
    internal static bool Pending(WorldState world, Npc pro)
    {
        if (RulesOf(world) is not { } rules || world.Food?.Houses is not { Count: > 0 } houses) return false;
        foreach (var house in houses)
            if (house.Broken is { Count: > 0 } broken)
                foreach (var b in broken)
                    if (b.By == pro.Id.Value || pro.Household is { } own && house.Household == own.Value && rules.Item(b.Object) is { } item && Calls(world, pro, item)) return true;
        return false;
    }

    /// <summary>O corpo do ofício está no chamado (a caminho, na casa ou consertando) dentro do turno: o tempo conta como posto (é trabalho, pago pelo horário do cargo).</summary>
    internal static bool OnCall(WorldState world, Npc npc)
    {
        if (RulesOf(world) is not { } rules || CallFor(world, npc, world.CurrentDate.TotalMilliseconds) is not { } call) return false;
        return Repairing(npc, rules) || npc.CurrentAction == ActionType.Travel && npc.TravelPurpose == ActionType.Work || AtHouse(world, npc, call.Household);
    }

    private static bool AtHouse(WorldState world, Npc npc, Household household) =>
        npc.CurrentAction != ActionType.Travel && (npc.CurrentLocation == household.Location || household.Dwelling is { } d && PlayerGround.InsideBuilding(world, npc) == d.Value);

    /// <summary>O ofício e o chamado: chegou à casa, conserta; no posto (ou à toa no turno), vai até ela; a caminho, confere de novo daqui a pouco.</summary>
    private static void Dispatch(WorldState world, TickContext ctx, Npc pro, long nowMs)
    {
        if (RulesOf(world) is not { } rules || Repairing(pro, rules) || pro.BodyTask is not (null or { Action: ObjectUsage.Action, Auto: true }) || Fainting.Holds(pro) || OutsideCall.Out(world, pro)) return; // #491: fora do bairro num chamado, atende na volta
        if (CallFor(world, pro, nowMs) is not { } call) return;
        ObjectUsage.YieldAuto(world, ctx, pro); // #431: o passatempo cede ao chamado no turno (a TV não segura quem está de serviço), como cede ao conserto do morador
        if (AtHouse(world, pro, call.Household))
        {
            if (!Begin(world, ctx, rules, call.Household, call.House, call.Broken, call.Item, pro, nowMs)) Poll(ctx, pro, nowMs);
            return;
        }

        if (pro.CurrentAction == ActionType.Travel && pro.TravelPurpose == ActionType.Work) // a caminho, também por decisão dele (a volta ao turno já vai à casa do chamado): confere na chegada
        {
            Poll(ctx, pro, nowMs);
            return;
        }

        Behavior.Decision.BehaviorDecisionSystem.GoToWorkNow(world, ctx, pro); // o destino do trabalho é a casa do chamado
        Poll(ctx, pro, nowMs);
    }

    private static void Poll(TickContext ctx, Npc pro, long nowMs) => PollAt(ctx, pro, nowMs + PollMs);

    private static void PollAt(TickContext ctx, Npc pro, long atMs) => ctx.ScheduleEventAtMs(atMs, CareerSystem.SystemName, $"{PollEvent}|{pro.Id.Value}|{atMs}");

    /// <summary>O evento <c>rp</c>: o ofício a caminho do chamado chegou? Conserta; ainda andando, confere de novo.</summary>
    internal static void OnPoll(WorldState world, TickContext ctx, Npc pro)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (RulesOf(world) is not { } rules || Repairing(pro, rules) || OutsideCall.Out(world, pro) || CallFor(world, pro, nowMs) is not { } call) return;
        if (AtHouse(world, pro, call.Household) && pro.BodyTask is null) { if (!Begin(world, ctx, rules, call.Household, call.House, call.Broken, call.Item, pro, nowMs)) Poll(ctx, pro, nowMs); }
        else if (pro.CurrentAction == ActionType.Travel) Poll(ctx, pro, nowMs);
        else if (pro.BodyTask is null) Dispatch(world, ctx, pro, nowMs);
        else if (pro.BodyTask is { Action: ObjectUsage.Action, Auto: true }) Dispatch(world, ctx, pro, nowMs); // o passatempo cede ao conserto
        else Poll(ctx, pro, nowMs); // #349: chegou com fome e foi comer: acaba e conserta (antes a conferência morria aqui, até a hora cheia seguinte)
    }

    /// <summary>O uso de consertar acabou por inteiro (<see cref="ObjectUsage"/>): sorteia se deu certo pela habilidade, treina a habilidade e, consertada, paga (o morador já pagou a peça; o ofício
    /// recebe a mão de obra na carteira e a peça vai à loja) e tira a peça da lista. Falhou: o morador desiste (a casa chama o ofício); o ofício tenta de novo.</summary>
    internal static void OnUseDone(WorldState world, TickContext ctx, Npc npc, BodyTask task, long nowMs)
    {
        if (RulesOf(world) is not { } rules || world.Food is null) return;
        foreach (var house in world.Food.Houses)
        {
            if (house.Broken is not { Count: > 0 } broken || world.FindHousehold(new HouseholdId(house.Household)) is not { Dwelling: { } d } household || d.Value != task.Building) continue;
            var b = broken.FirstOrDefault(x => x.By == npc.Id.Value && PieceOf(world, household, x) == task.Piece);
            if (b is null || rules.Item(b.Object) is not { } item) return;
            double skill = SkillOf(npc, item);
            double hours = (task.UntilMs - task.StartedAtMs) / (double)WorldMillis.PerHour;
            if (rules.PracticePerHour > 0) npc.GainSkill(new SkillType(item.Skill), rules.PracticePerHour * hours, 100);
            string name = NameOf(world, b.Object);
            if (world.Rng.OneShot($"repair-{house.Household}-{b.Object}-{task.Piece}-{nowMs}").NextDouble() < rules.FailChance(item, skill))
            {
                if (!b.Pro)
                {
                    b.By = null;
                    b.SelfFailed = true;
                    b.UntilMs = Math.Max(b.UntilMs, nowMs + (long)(RepairHoursOf(world, b.Object) * WorldMillis.PerHour)); // sem o ofício, o conserto pelo prazo do dado conta de agora (a casa chama a loja agora)
                }

                world.FoodChanged();
                Tell(world, rules, household, "failed", nowMs, 0, ("{who}", npc.Name), ("{item}", name));
                if (b.Pro) Poll(ctx, npc, nowMs);
                else if (Calls(world, npc, item) && OnShift(world, npc, nowMs)) BackToPost(world, ctx, npc, nowMs); // #431: o ofício volta ao turno
                return;
            }

            if (b.Pro)
            {
                long due = Due(b), taken = Charge(world, household, due);
                long partShare = b.PartCoins > 0 ? 0 : Math.Min(item.Part, taken), labor = taken - partShare;
                if (labor > 0) npc.CreditWallet(new Money(labor));
                FoodSpoilage.CreditSeller(world, household, b.Object, partShare);
                FoodSpoilage.Repaired(world, household, house, b, taken, Text(rules, "pro", ("{who}", npc.Name), ("{item}", name), ("{coins}", N(taken)), ("{labor}", N(labor)), ("{part}", N(partShare))), nowMs);
                BackToPost(world, ctx, npc, nowMs);
            }
            else
            {
                long part = b.PartCoins;
                FoodSpoilage.Repaired(world, household, house, b, part, Text(rules, "self", ("{who}", npc.Name), ("{item}", name), ("{coins}", N(part)), ("{part}", N(part)), ("{labor}", "0")), nowMs);
                if (Calls(world, npc, item) && OnShift(world, npc, nowMs)) BackToPost(world, ctx, npc, nowMs); // #431: consertou a casa dele no turno: outro chamado ou o posto
            }

            return;
        }
    }

    /// <summary>O ofício terminou o chamado: outro chamado, o posto ou, fora do horário, a vida dele.</summary>
    private static void BackToPost(WorldState world, TickContext ctx, Npc pro, long nowMs)
    {
        if (world.Careers?.JobOf(pro.Id.Value) is { ArriveMs: > 0 } job && nowMs < job.WorkEndMs)
        {
            Behavior.Decision.BehaviorDecisionSystem.GoToWorkNow(world, ctx, pro);
            if (CallFor(world, pro, nowMs) is not null) Poll(ctx, pro, nowMs);
            return;
        }

        pro.SetCurrentActionAtMs(ActionType.Idle, nowMs);
        PlayerCommands.WakeNow(world, pro);
    }

    /// <summary>As peças quebradas da casa de <paramref name="npc"/> que ele sabe consertar e pode começar agora (o jogador escolhe na roda): o índice da peça, o nome da parte e o preço da peça.</summary>
    public static IReadOnlyList<(int Piece, string Name, long Part)> Fixable(WorldState world, Npc npc)
    {
        var list = new List<(int, string, long)>();
        if (RulesOf(world) is not { } rules || npc.Household is not { } h || world.FindHousehold(h) is not { } household || world.Food?.Of(h.Value)?.Broken is not { Count: > 0 } broken || !Adult(world, npc)) return list;
        foreach (var b in broken)
            if (rules.Item(b.Object) is { } item && !b.Pro && (b.By is null || b.By == npc.Id.Value) && SkillOf(npc, item) >= item.MinSkill && PieceOf(world, household, b) is >= 0 and var piece)
                list.Add((piece, NameOf(world, b.Object), b.PartCoins > 0 ? 0 : Math.Min(item.Part, b.Cost)));
        return list;
    }

    /// <summary>O jogador manda consertar a peça <paramref name="piece"/>: a mesma regra (a habilidade da peça, a compra da peça, o uso de consertar), sem a hora do dado: quem decide a hora é ele.</summary>
    public static Result<string> StartBy(WorldState world, TickContext ctx, Npc npc, int piece)
    {
        if (RulesOf(world) is not { } rules || npc.Household is not { } h || world.FindHousehold(h) is not { } household || world.Food?.Of(h.Value) is not { Broken: { } broken } house)
            return Result<string>.Fail($"{PlayerCommands.Conflict} interact: nada quebrado em casa");
        var b = broken.FirstOrDefault(x => PieceOf(world, household, x) == piece && !x.Pro && (x.By is null || x.By == npc.Id.Value));
        if (b is null || rules.Item(b.Object) is not { } item || SkillOf(npc, item) < item.MinSkill) return Result<string>.Fail($"{PlayerCommands.Conflict} interact: não sabe consertar essa peça");
        long? before = b.By;
        b.By = npc.Id.Value;
        b.Pro = false;
        if (NeedsTrip(world, b, item, npc)) // #430: a mesma regra do NPC: primeiro a peça na loja (a hora é do jogador; a loja aberta na chegada e o turno continuam valendo)
        {
            string? why = house.PartTrip is not null ? "alguém da casa já foi buscar a peça" : CareerWork.IsAway(world, npc) ? "já está fora de casa"
                : !CriticalNeeds.AtHomeNow(world, npc) ? "precisa estar em casa (a ida sai da porta de casa)" : Fetch(world, ctx, rules, household, house, b, item, npc, world.CurrentDate.TotalMilliseconds, ordered: true);
            if (why is not null)
            {
                b.By = before;
                return Result<string>.Fail($"{PlayerCommands.Conflict} interact: não dá para buscar a peça agora: {why}");
            }

            world.FoodChanged();
            return Result<string>.Ok($"Foi buscar a peça de {NameOf(world, b.Object)} na loja");
        }

        if (!Begin(world, ctx, rules, household, house, b, item, npc, world.CurrentDate.TotalMilliseconds))
        {
            b.By = before;
            return Result<string>.Fail($"{PlayerCommands.Conflict} interact: não dá para consertar agora (o corpo ocupado ou sem dinheiro para a peça)");
        }

        world.FoodChanged();
        return Result<string>.Ok($"Consertando {NameOf(world, b.Object)}");
    }

    private static string N(long v) => v.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static string Text(RepairRules rules, string key, params (string Key, string Value)[] fill)
    {
        string text = rules.Texts?.GetValueOrDefault(key) ?? key;
        foreach (var (k, v) in fill) text = text.Replace(k, v);
        return text;
    }

    private static void Tell(WorldState world, RepairRules rules, Household household, string kind, long nowMs, long coins, params (string Key, string Value)[] fill)
    {
        if (rules.Texts?.ContainsKey(kind) != true || CareerWork.CatalogOf(world) is not { } careers) return;
        var who = household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().FirstOrDefault(n => n.IsAlive);
        if (who is null) return;
        world.CareersLedger().Notify(nowMs, who.Id.Value, household.Id.Value, "repair-" + kind, Text(rules, kind, fill), coins, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
