using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Lifecycle;

/// <summary>Espólio (estate-inheritance): na morte, a carteira do morto passa aos herdeiros em ordem fixa (cônjuge vivo,
/// depois filhos, depois pais, depois irmãos; sem ninguém, ao tesouro da cidade), em partes iguais com o resto ao de menor
/// id. A despensa do domicílio que fica sem ninguém vai ao domicílio do primeiro herdeiro (em vez de se perder) e a oficina
/// de que ele era dono passa ao herdeiro de menor id presente nela (ou, se nenhum está lá, ao de menor id). Nada é criado
/// nem destruído: o saldo do mundo é o mesmo antes e depois da morte. Chamado por <see cref="NpcDeath"/>, uma vez por morte.
/// AD-150 (achado 30), com <c>CrimeRules</c> ligado: a norma do cenário reparte — o cônjuge fica com a sua parte (a terça da
/// viúva) e os filhos com o resto em partes iguais; a oficina vai ao filho homem mais velho; a desigualdade e o temperamento
/// fazem herdeiros brigarem (<see cref="WorldEventKind.InheritanceDisputed"/>, mágoa que pode virar agressão).</summary>
public static class EstateSystem
{
    public const string SystemName = "EstateSystem";

    public static void Settle(WorldState world, TickContext ctx, Npc dead)
    {
        LivingWorld.Simulation.Population.Family.UnionSystem.OnDeath(world, dead); // luto de filho afasta o casal (AD-136)
        LivingWorld.Simulation.Extraordinary.Study.StudyMoney.Leave(world, dead); // #1371
        LivingWorld.Simulation.Economy.Credit.CreditEstate.PayDebts(world, ctx, dead); // AD-155: credores antes dos herdeiros
        if (world.TenureOn) LivingWorld.Simulation.Economy.Tenure.TitleEstate.Settle(world, ctx, dead, dead.Id.Value); // #171: casa, terra e cota
        long wallet = dead.Wallet.Amount;
        var owned = OwnedWorkplaces(world, dead);
        var household = dead.Household is { } householdId ? world.FindHousehold(householdId) : null;
        // #192: quem serve não é da família: a despensa de quem morava só com criados também passa aos herdeiros
        bool lastInHousehold = household is { } h && h.Members.Contains(dead.Id) && !ServiceSystem.HasFamily(world, h, dead.Id);
        long stockUnits = lastInHousehold ? household!.Stock.Values.Sum() : 0;
        if (wallet <= 0 && stockUnits <= 0 && owned.Count == 0) return;

        var norm = world.CrimeOn ? world.CrimeRules!.Inheritance : null;
        if (norm is not null && world.CultureModel is not null) // #115: a parte da viúva é a que a cidade acha justa
            norm = norm with { SpouseShare = Math.Clamp(norm.SpouseShare * LivingWorld.Simulation.Cultures.CultureMechanic.CityFactor(world, static m => m.SpouseShare, dead), 0, 1) };
        var heirs = norm is null ? HeirsOf(world, dead) : NormHeirs(world, dead);
        long toCity = 0;
        long[] shares = [];
        var (legacy, namesakeId) = NamesakeLegacy(world, dead, heirs, wallet);
        wallet -= legacy;
        if (wallet > 0)
        {
            if (heirs.Count > 0) shares = PayHeirs(dead, heirs, wallet, norm, noteInheritance: world.EconomyRules.Venture is not null);
            else toCity = PayCity(world, dead, wallet);
        }

        long movedStock = stockUnits > 0 && heirs.Count > 0 ? MoveStock(world, household!, heirs) : 0;
        if (stockUnits > movedStock && (heirs.Count > 0 || household!.Members.Count > 1)) ForfeitPantry(world, household!, null, dead.City); // sem casa de herdeiro, fica com a cidade e não com o criado
        var son = norm is { WorkplaceToEldestSon: true } && owned.Count > 0 ? EldestSon(world, dead, heirs) : null;
        int transferred = TransferWorkplaces(world, owned, son is null ? heirs : [son]);
        LivingWorld.Simulation.Extraordinary.Afterlife.Resurrection.NoteEstate(world, dead, heirs, shares, owned, namesakeId, legacy);
        foreach (var heir in heirs)
        {
            var relationship = world.GetOrCreateRelationship(new RelationshipKey(dead.Id, heir.Id), world.CurrentDate.TotalHours);
            relationship.ApplyEvent(RelationshipEventType.Inheritance, world.FamilyRules);
            relationship.MarkContact(world.CurrentDate.TotalHours);
        }

        ctx.LogEvent(
            WorldEventKind.EstateSettled,
            $"{dead.Id.Value}|{string.Join(',', heirs.Select(x => x.Id.Value))}|{(heirs.Count > 0 ? wallet : toCity)}|{movedStock}|{transferred}"
                + (legacy > 0 ? $"|{namesakeId}|{legacy}" : ""), // AD-183: o legado ao xará fica no evento
            sourceSystem: SystemName);
        if (norm is not null && heirs.Count >= 2) Disputes(world, ctx, dead, heirs, shares, son, wallet, norm);
    }

    /// <summary>#677: os bens de quem a justiça tirou do mundo (já fora dele, ainda na casa). Como no espólio, os credores recebem
    /// primeiro. A moeda vai a <paramref name="keeper"/> (quem fica na casa ou o herdeiro); sem ninguém, é confiscada para o caixa da
    /// cidade, menos <paramref name="bundle"/>, o que cabe na trouxa. A oficina passa ao filho homem mais velho ou ao herdeiro, senão
    /// ao oficial que trabalha nela, senão fica da cidade. Nada é criado nem destruído. Devolve a moeda confiscada.</summary>
    internal static long Forfeit(WorldState world, TickContext ctx, Npc gone, Npc? keeper, long bundle)
    {
        LivingWorld.Simulation.Economy.Credit.CreditEstate.PayDebts(world, ctx, gone);
        var owned = OwnedWorkplaces(world, gone);
        if (owned.Count > 0)
        {
            var norm = world.CrimeRules?.Inheritance;
            var heirs = norm is null ? HeirsOf(world, gone) : NormHeirs(world, gone);
            if (heirs.Count == 0 && keeper is not null) heirs = [keeper];
            var son = norm is { WorkplaceToEldestSon: true } ? EldestSon(world, gone, heirs) : null;
            TransferWorkplaces(world, owned, son is null ? heirs : [son]);
        }

        long wallet = gone.Wallet.Amount;
        if (keeper is not null)
        {
            if (wallet > 0 && gone.TryDebitWallet(new Money(wallet)).IsSuccess) keeper.CreditWallet(new Money(wallet));
            return 0;
        }

        long seized = wallet - Math.Max(0, bundle);
        return seized > 0 ? PayCity(world, gone, seized) : 0;
    }

    /// <summary>#148: o dono que se muda para outra cidade não toca a oficina de longe: ela passa a quem herdaria e vive onde ela está, senão ao oficial que trabalha nela, senão
    /// fica da cidade. O caixa e o estoque seguem na oficina.</summary>
    internal static void HandOverShops(WorldState world, Npc leaving, CityId destination)
    {
        var owned = OwnedWorkplaces(world, leaving).FindAll(w => w.City != destination);
        if (owned.Count == 0) return;
        var norm = world.CrimeRules?.Inheritance;
        var heirs = norm is null ? HeirsOf(world, leaving) : NormHeirs(world, leaving);
        foreach (var shop in owned)
        {
            var here = heirs.Where(h => h.City == shop.City).ToList();
            var son = norm is { WorkplaceToEldestSon: true } ? EldestSon(world, leaving, here) : null;
            TransferWorkplaces(world, [shop], son is null ? here : [son]);
            if (!world.CreditOn || world.Credit is not { } book) continue;
            foreach (var loan in book.Loans)
                if (loan.Workplace == shop.Id.Value && loan.Borrower == leaving.Id.Value) // a dívida segue a oficina; sem dono novo, é só dele
                    if (shop.Owner is { } owner) loan.Borrower = owner.Value; else loan.Workplace = 0;
        }
    }

    /// <summary>A despensa de quem morava só e foi tirado do mundo: vai para a casa de <paramref name="keeper"/> (o herdeiro); sem ninguém, para o
    /// estoque da cidade, de onde sai o socorro da corte. Sem cidade, fica na casa (a dissolução a registra como perda).</summary>
    internal static void ForfeitPantry(WorldState world, Household home, Npc? keeper, CityId from)
    {
        var heir = keeper is not null && ServiceSystem.OwnHome(world, keeper) is { } own && own.Id != home.Id ? own : null;
        var city = heir is null ? world.FindCity(from) : null;
        if (heir is null && city is null) return;
        foreach (var (resource, units) in home.Stock.OrderBy(kv => kv.Key.Id).ToList())
        {
            if (units <= 0 || !home.Withdraw(resource, units).IsSuccess) continue;
            if (heir is not null) heir.Deposit(resource, units);
            else city!.DepositStock(resource, units);
        }
    }

    /// <summary>Herdeiros pela norma (AD-150): cônjuge vivo e filhos vivos juntos (cônjuge primeiro, filhos por id); sem
    /// nenhum dos dois, pais e depois irmãos, como antes.</summary>
    internal static List<Npc> NormHeirs(WorldState world, Npc dead)
    {
        var heirs = new List<Npc>();
        if (dead.Spouse is { } spouseId && world.FindNpc(spouseId) is { IsAlive: true } spouse) heirs.Add(spouse);
        foreach (var child in world.AliveNpcIndex.Alive)
            if (Family.Fatherhood.Inherits(world, child, dead.Id)) heirs.Add(child);
        return heirs.Count > 0 ? heirs : HeirsOf(world, dead);
    }

    private static Npc? EldestSon(WorldState world, Npc dead, List<Npc> heirs)
    {
        Npc? eldest = null;
        foreach (var heir in heirs)
            if (Family.Fatherhood.Inherits(world, heir, dead.Id) && heir.Sex == Sex.Male
                && (eldest is null || heir.BirthDate.TotalHours < eldest.BirthDate.TotalHours))
                eldest = heir;
        return eldest;
    }

    /// <summary>Disputa (AD-150): cada par de herdeiros adultos que não é o casal pode brigar, mais quanto mais desigual a
    /// partilha (a oficina conta como a parte maior) e quanto menos agradáveis os dois; quem ficou com menos guarda mais mágoa.</summary>
    private static void Disputes(WorldState world, TickContext ctx, Npc dead, List<Npc> heirs, long[] shares, Npc? son, long wallet,
        LivingWorld.Domain.Crime.InheritanceRules norm)
    {
        if (norm.DisputeChance <= 0 || (wallet < norm.DisputeMinValue && son is null)) return;
        var rng = ctx.OneShot($"estate-dispute-{dead.Id.Value}");
        long top = Math.Max(1, shares.Length == 0 ? 1 : shares.Max());
        for (int i = 0; i < heirs.Count; i++)
            for (int j = i + 1; j < heirs.Count; j++)
            {
                Npc a = heirs[i], b = heirs[j];
                if (a.Spouse == b.Id || IsChild(world, a) || IsChild(world, b)) continue;
                long sa = i < shares.Length ? shares[i] : 0, sb = j < shares.Length ? shares[j] : 0;
                double unequal = Math.Abs(sa - sb) / (double)top + (son is not null && (son == a || son == b) ? 1.0 : 0.0);
                double temper = (2.0 - (a.Personality.Agreeableness + b.Personality.Agreeableness) / 100.0) / 2.0;
                if (rng.NextDouble() >= norm.DisputeChance * temper * (0.25 + unequal)) continue;
                bool aLost = sa < sb || (son is not null && son == b);
                LivingWorld.Simulation.Crime.Violence.AddGrudge(world, a.Id.Value, b.Id.Value, "heranca",
                    aLost ? norm.DisputeGrudge : norm.DisputeGrudge / 2, ctx.CurrentTick);
                LivingWorld.Simulation.Crime.Violence.AddGrudge(world, b.Id.Value, a.Id.Value, "heranca",
                    aLost ? norm.DisputeGrudge / 2 : norm.DisputeGrudge, ctx.CurrentTick);
                ctx.LogEvent(WorldEventKind.InheritanceDisputed, $"{a.Id.Value}|{b.Id.Value}|{dead.Id.Value}|{wallet}", SystemName);
            }
    }

    private static bool IsChild(WorldState world, Npc npc) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child;

    /// <summary>Herdeiros vivos, no primeiro grau que tem alguém, por id crescente (determinístico).</summary>
    internal static List<Npc> HeirsOf(WorldState world, Npc dead)
    {
        if (dead.Spouse is { } spouseId && world.FindNpc(spouseId) is { IsAlive: true } spouse)
            return [spouse];

        var children = world.Npcs.Where(n => n.IsAlive && Family.Fatherhood.Inherits(world, n, dead.Id)).OrderBy(n => n.Id.Value).ToList();
        if (children.Count > 0) return children;

        var parents = new List<Npc>();
        foreach (var parentId in new[] { dead.MotherId, Family.Fatherhood.Lawful(world, dead) })
            if (parentId is { } id && world.FindNpc(id) is { IsAlive: true } parent) parents.Add(parent);
        if (parents.Count > 0) return parents.OrderBy(n => n.Id.Value).ToList();

        return world.Npcs
            .Where(n => n.IsAlive && n.Id != dead.Id
                && ((dead.MotherId is { } m && n.MotherId == m) || (dead.FatherId is { } f && n.FatherId == f)))
            .OrderBy(n => n.Id.Value).ToList();
    }

    /// <summary>AD-178: o homenageado deixa ao xará vivo que não é herdeiro (o neto que leva o seu nome) uma fração da carteira
    /// antes da partilha; o de menor id, se houver mais de um. A moeda só muda de carteira. Devolve quanto saiu e a quem.</summary>
    private static (long Legacy, long Namesake) NamesakeLegacy(WorldState world, Npc dead, List<Npc> heirs, long wallet)
    {
        double share = world.FamilyRules.Names.NamesakeLegacyShare;
        long legacy = (long)(wallet * Math.Clamp(share, 0, 1));
        if (legacy <= 0) return (0, -1);
        Npc? namesake = null;
        foreach (var other in world.AliveNpcIndex.Alive)
            if ((namesake is null || other.Id.Value < namesake.Id.Value) && !heirs.Contains(other)
                && LivingWorld.Simulation.Population.Naming.NameBonds.IsNamesake(world, other, dead))
                namesake = other;
        if (namesake is null || !dead.TryDebitWallet(new Money(legacy)).IsSuccess) return (0, -1);
        namesake.CreditWallet(new Money(legacy));
        if (world.EconomyRules.Venture is not null) namesake.NoteInheritance(legacy);
        return (legacy, namesake.Id.Value);
    }

    /// <summary>Partes iguais com o resto ao primeiro; pela norma (AD-150), o cônjuge (primeiro da lista) fica com a sua parte
    /// e os filhos repartem o resto. Devolve a parte de cada herdeiro, na ordem da lista.</summary>
    private static long[] PayHeirs(Npc dead, List<Npc> heirs, long wallet, LivingWorld.Domain.Crime.InheritanceRules? norm,
        bool noteInheritance)
    {
        _ = dead.TryDebitWallet(new Money(wallet));
        var shares = new long[heirs.Count];
        bool spouseFirst = norm is not null && heirs.Count > 1 && dead.Spouse == heirs[0].Id;
        int first = spouseFirst ? 1 : 0;
        if (spouseFirst) shares[0] = (long)(wallet * Math.Clamp(norm!.SpouseShare, 0, 1));
        long rest = wallet - shares[0] * first;
        int count = heirs.Count - first;
        long share = rest / count;
        long remainder = rest - share * count;
        for (int i = first; i < heirs.Count; i++)
            shares[i] = share + (i == first ? remainder : 0);
        for (int i = 0; i < heirs.Count; i++)
        {
            if (shares[i] <= 0) continue;
            heirs[i].CreditWallet(new Money(shares[i]));
            if (noteInheritance) heirs[i].NoteInheritance(shares[i]); // AD-152: origem do capital
        }

        return shares;
    }

    private static long PayCity(WorldState world, Npc dead, long wallet)
    {
        if (world.FindCity(dead.City) is not { } city) return 0; // sem cidade: o dinheiro fica com o morto, como antes

        _ = dead.TryDebitWallet(new Money(wallet));
        city.CreditTreasury(new Money(wallet));
        world.RecordTreasury(city.Id, world.CurrentDate.TotalHours, revenue: wallet, spending: 0);
        return wallet;
    }

    private static long MoveStock(WorldState world, Household from, List<Npc> heirs)
    {
        var target = heirs.Select(h => ServiceSystem.OwnHome(world, h)).FirstOrDefault(x => x is not null && x.Id != from.Id);
        if (target is null) return 0;

        long moved = 0;
        foreach (var (resource, amount) in from.Stock.ToList())
        {
            if (amount <= 0 || !from.Withdraw(resource, amount).IsSuccess) continue;
            target.Deposit(resource, amount);
            moved += amount;
        }

        return moved;
    }

    private static List<Workplace> OwnedWorkplaces(WorldState world, Npc dead) =>
        world.Workplaces.Where(w => w.Owner == dead.Id).ToList();

    private static int TransferWorkplaces(WorldState world, List<Workplace> owned, List<Npc> heirs)
    {
        foreach (var workplace in owned)
        {
            var heir = heirs.FirstOrDefault(h => h.CurrentLocation == workplace.Location) ?? heirs.FirstOrDefault()
                ?? Journeyman(world, workplace);
            workplace.AssignOwner(heir?.Id);
        }

        return heirs.Count > 0 ? owned.Count : 0;
    }

    /// <summary>Sem herdeiro, a oficina passa ao oficial mais hábil que trabalha nela (AD-144), como o mestre que deixa a
    /// oficina ao melhor aprendiz; ninguém lá, fica sem dono (da cidade). Empate: o mais velho, depois o menor id.</summary>
    internal static Npc? Journeyman(WorldState world, Workplace workplace)
    {
        var skills = world.SkillsFor(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules);
        Npc? best = null;
        double bestSkill = -1;
        foreach (var id in workplace.Employees.OrderBy(e => e.Value))
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc) continue;
            if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LivingWorld.Domain.Population.Body.LifeStage.Child) continue;
            double skill = skills.SkillByProfession.TryGetValue(npc.Profession.Id, out var type) ? npc.Skills.Get(type) : 0;
            if (skill > bestSkill || (skill == bestSkill && best is not null && npc.BirthDate.TotalHours < best.BirthDate.TotalHours))
            {
                best = npc;
                bestSkill = skill;
            }
        }

        return best;
    }
}
