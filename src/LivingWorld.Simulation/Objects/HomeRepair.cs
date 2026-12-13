using LivingWorld.Domain.Behavior;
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
/// livre-arbítrio é como o NPC; sem ele, o jogador escolhe "Consertar" na roda da casa.</summary>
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
        if (RulesOf(world) is not { } rules || rules.Use.Id != useId || rules.Item(descriptor.Id) is null) return null;
        var anchor = descriptor.Uses?.FirstOrDefault(u => !u.Hidden && u.Slot is not null) ?? descriptor.Uses?.FirstOrDefault();
        return anchor is null ? rules.Use : rules.Use with { Slot = anchor.Slot, Facing = anchor.Facing };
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

    private static long Wallets(WorldState world, Household household)
    {
        long sum = 0;
        foreach (var m in household.Members)
            if (world.FindNpc(m) is { IsAlive: true } n) sum += n.Wallet.Amount;
        return sum;
    }

    /// <summary>Tira até <paramref name="amount"/> das carteiras da casa (em ordem de id); devolve quanto tirou.</summary>
    private static long Charge(WorldState world, Household household, long amount)
    {
        long left = amount;
        foreach (var n in household.Members.OrderBy(m => m.Value).Select(world.FindNpc).OfType<Npc>().Where(n => n.IsAlive))
        {
            long take = Math.Min(left, n.Wallet.Amount);
            if (take > 0 && n.TryDebitWallet(new Money(take)).IsSuccess) left -= take;
            if (left == 0) break;
        }

        return amount - left;
    }

    /// <summary>O que a casa ainda paga pelo conserto de <paramref name="b"/> (a peça já comprada pelo morador que tentou saiu do custo).</summary>
    private static long Due(BrokenStorage b) => Math.Max(0, b.Cost);

    /// <summary>As horas do conserto pelo prazo do dado (o caminho de antes) da peça <paramref name="obj"/>: o do desgaste ou o da guarda.</summary>
    private static double RepairHoursOf(WorldState world, string obj) =>
        FurnitureWear.RulesOf(world)?.Item(obj)?.RepairHours ?? FoodSpoilage.RulesOf(world)?.Storage.FirstOrDefault(s => s.Object == obj && s.BreakPerDay > 0)?.RepairHours ?? 0;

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
        foreach (var house in houses.ToList())
        {
            if (house.Broken is not { Count: > 0 } broken || world.FindHousehold(new HouseholdId(house.Household)) is not { Dwelling: not null } household) continue;
            foreach (var b in broken.ToList())
            {
                if (rules.Item(b.Object) is not { } item) continue;
                if (b.By is { } by && !Valid(world, household, b, item, by)) { b.By = null; b.Pro = false; world.FoodChanged(); }
                if (b.By is null) Assign(world, rules, household, b, item, nowMs);
                if (b.By is not { } who || world.FindNpc(new NpcId(who)) is not { } npc) continue;
                if (b.Pro) Dispatch(world, ctx, npc, nowMs);
                else TryStart(world, ctx, rules, household, house, b, item, npc, nowMs);
            }
        }
    }

    /// <summary>Quem foi escolhido ainda pode: vivo; o morador ainda mora na casa e sabe; o ofício ainda tem o emprego que atende chamados e não está nas mãos do jogador sem livre-arbítrio.</summary>
    private static bool Valid(WorldState world, Household household, BrokenStorage b, RepairItem item, long by)
    {
        if (world.FindNpc(new NpcId(by)) is not { IsAlive: true } npc || SkillOf(npc, item) < item.MinSkill) return false;
        if (!b.Pro) return household.Members.Contains(npc.Id);
        return Calls(world, npc, item) && (npc.ControllerId is null || CriticalNeeds.FreeWill(world, npc));
    }

    /// <summary>O emprego de <paramref name="npc"/> atende chamados da habilidade da peça.</summary>
    private static bool Calls(WorldState world, Npc npc, RepairItem item) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && CareerWork.CatalogOf(world)?.Find(job.Career) is { Calls: true, SkillId: { } skill } && skill == item.Skill;

    private static void Assign(WorldState world, RepairRules rules, Household household, BrokenStorage b, RepairItem item, long nowMs)
    {
        Npc? best = null;
        if (!b.SelfFailed)
            foreach (var m in household.Members)
                if (world.FindNpc(m) is { IsAlive: true } n && Adult(world, n) && (n.ControllerId is null || CriticalNeeds.FreeWill(world, n)) && SkillOf(n, item) >= item.MinSkill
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
            if (world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true } n && n.City == household.City && Calls(world, n, item) && SkillOf(n, item) >= item.MinSkill && (n.ControllerId is null || CriticalNeeds.FreeWill(world, n))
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
        if (npc.ControllerId is not null && !CriticalNeeds.FreeBody(world, npc)) return; // o jogador conduz: ele escolhe "Consertar" na roda
        int hour = (int)(nowMs % ((long)world.Calendar.HoursPerDay * WorldMillis.PerHour) / WorldMillis.PerHour);
        if (hour < rules.FromHour || hour >= rules.ToHour || !Free(world, npc, household, nowMs)) return;
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave <= nowMs + (item.WorkMin + rules.SlackMin) * MinuteMs) return;
        Begin(world, ctx, rules, household, house, b, item, npc, nowMs);
    }

    /// <summary>O corpo está livre em casa para começar: vivo, dentro dela, acordado, sem ir a lugar nenhum, sem tarefa que não seja por vontade, sem fila e sem necessidade crítica.</summary>
    private static bool Free(WorldState world, Npc npc, Household household, long nowMs) =>
        npc.IsAlive && household.Dwelling is { } d && PlayerGround.InsideBuilding(world, npc) == d.Value && npc.CurrentAction is not (ActionType.Sleep or ActionType.Travel or ActionType.Work)
        && !CareerWork.IsAway(world, npc) && !Visits.Holds(world, npc) && !Fainting.Holds(npc) && npc.BodyTask is null or { Action: ObjectUsage.Action, Auto: true } && npc.UseQueue is not { Count: > 0 }
        && !ObjectUsage.HasCriticalNeed(world, npc, nowMs) && !CriticalNeeds.InCare(world, npc, nowMs);

    /// <summary>Começa o uso de consertar na peça; o morador compra a peça agora (as moedas vão à loja que a vende). Falso se não deu para começar.</summary>
    private static bool Begin(WorldState world, TickContext ctx, RepairRules rules, Household household, HouseFood house, BrokenStorage b, RepairItem item, Npc npc, long nowMs)
    {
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
                if (!b.Pro || b.By != pro.Id.Value || b.CalledMs >= bestAt || rules.Item(b.Object) is not { } item) continue;
                if (world.FindHousehold(new HouseholdId(house.Household)) is not { Dwelling: { } d } household || Wallets(world, household) < Due(b)) continue;
                if (!Repairing(pro, rules) && !SomeoneHome(world, household, d.Value)) continue;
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
        if (RulesOf(world) is not { } rules || Repairing(pro, rules) || pro.BodyTask is not null || Fainting.Holds(pro)) return;
        if (CallFor(world, pro, nowMs) is not { } call) return;
        if (AtHouse(world, pro, call.Household))
        {
            if (!Begin(world, ctx, rules, call.Household, call.House, call.Broken, call.Item, pro, nowMs)) Poll(ctx, pro, nowMs);
            return;
        }

        if (pro.CurrentAction == ActionType.Travel && pro.TravelPurpose == ActionType.Work) return; // a caminho: a conferência marcada o pega na chegada
        Behavior.Decision.BehaviorDecisionSystem.GoToWorkNow(world, ctx, pro); // o destino do trabalho é a casa do chamado
        Poll(ctx, pro, nowMs);
    }

    private static void Poll(TickContext ctx, Npc pro, long nowMs) => ctx.ScheduleEventAtMs(nowMs + PollMs, CareerSystem.SystemName, $"{PollEvent}|{pro.Id.Value}|{nowMs + PollMs}");

    /// <summary>O evento <c>rp</c>: o ofício a caminho do chamado chegou? Conserta; ainda andando, confere de novo.</summary>
    internal static void OnPoll(WorldState world, TickContext ctx, Npc pro)
    {
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (RulesOf(world) is not { } rules || Repairing(pro, rules) || CallFor(world, pro, nowMs) is not { } call) return;
        if (AtHouse(world, pro, call.Household) && pro.BodyTask is null) { if (!Begin(world, ctx, rules, call.Household, call.House, call.Broken, call.Item, pro, nowMs)) Poll(ctx, pro, nowMs); }
        else if (pro.CurrentAction == ActionType.Travel) Poll(ctx, pro, nowMs);
        else if (pro.BodyTask is null) Dispatch(world, ctx, pro, nowMs);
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
