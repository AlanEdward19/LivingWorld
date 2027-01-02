using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Organizations;

/// <summary>#1504: o mês das famílias do crime (<see cref="RacketRules"/>). Cada loja fica na área da família mais perto e mais forte, então a que cai deixa as ruas dela para outra. O dono paga por medo ou recusa
/// e perde parte do estoque, o que é crime com vítima e pode ir à corte. O que entra paga os membros e os guardas que aceitam. Sem o campo no dado, nada roda e nada se sorteia.</summary>
internal static class Rackets
{
    /// <summary>O motivo do caso: é por ele que a corte e a guarda comprada reconhecem a cobrança.</summary>
    public const string Motive = "cobranca de protecao";

    public static RacketRules? Of(WorldState world, Organization organization) => world.OrganizationRules?.Find(organization.Type)?.Racket;

    public static void Month(WorldState world, TickContext ctx, IReadOnlyList<Organization> active)
    {
        if (world.OrganizationRules?.Types.Any(t => t.Racket is not null) != true) return;
        var families = active.Where(o => o.IsActive && Of(world, o) is not null).OrderBy(o => o.Id).ToList();
        foreach (var family in families) Replace(world, ctx, family);
        foreach (var shop in world.Workplaces.Where(w => !w.Closed).OrderBy(w => w.Id.Value).ToList())
            if (Holder(world, families, shop) is { } family) Charge(world, ctx, family, Of(world, family)!, shop);
            else if (shop.TakenIn is not null) shop.CountTakings(); // ninguém cobra aqui: o que entrou nestes meses não se deve a quem vier depois
        foreach (var family in families)
        {
            Loansharks.Month(world, ctx, family, family.Members.Select(m => Works(world, m.Npc)).OfType<Npc>().ToList());
            Share(world, family, Of(world, family)!);
        }
    }

    /// <summary>Chefe preso não manda: assume outro pela regra do tipo.</summary>
    private static void Replace(WorldState world, TickContext ctx, Organization family)
    {
        if (family.CurrentLeader is not { } boss || world.Crime?.Holds(boss) != true) return;
        var free = family.Members.Where(m => m.Npc != boss && Works(world, m.Npc) is not null).ToList();
        if (free.Count > 0) OrganizationMechanic.Pass(world, ctx, family, boss);
    }

    /// <summary>Quem sai à rua pela família: vivo, na cidade, solto e fora das mãos de um jogador.</summary>
    private static Npc? Works(WorldState world, long id) =>
        Free(world, id) is { ControllerId: null } npc ? npc : null;

    private static Npc? Free(WorldState world, long id) =>
        world.FindNpc(new NpcId(id)) is { IsAlive: true, IsAway: false } npc && world.Crime?.Holds(id) != true ? npc : null;

    /// <summary>A família que manda na porta desta loja: a força (os soltos) contra a distância da casa do chefe ou do negócio dela mais perto. Nulo para loja de membro e para lugar público.</summary>
    internal static Organization? Holder(WorldState world, IReadOnlyList<Organization> families, Workplace shop)
    {
        if (PublicPlace(world, shop)) return null;
        Organization? best = null;
        double strongest = 0;
        foreach (var family in families)
        {
            if (!family.IsActive || family.City != shop.City) continue;
            if (shop.Owner is { } owner && family.Has(owner.Value)) return null;
            if (family.CurrentLeader is not { } boss || world.FindNpc(new NpcId(boss)) is not { } head) continue;
            var seat = head.Household is { } id && world.FindHousehold(id) is { } home ? home.Location : head.CurrentLocation;
            int far = Steps(seat, shop.Location);
            foreach (var front in world.Workplaces) // o ponto da família também é dela: quem tem o bar manda na rua do bar
                if (!front.Closed && front.City == shop.City && front.Owner is { } who && family.Has(who.Value)) far = Math.Min(far, Steps(front.Location, shop.Location));
            double force = family.Members.Count(m => Works(world, m.Npc) is not null) / (20.0 + far);
            if (force > strongest) (best, strongest) = (family, force);
        }
        return best;
    }

    private static int Steps(CellCoord a, CellCoord b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);

    /// <summary>A cidade paga pelo serviço, ou algum tipo de família o declara poupado: a prefeitura, o presídio, o asilo.</summary>
    private static bool PublicPlace(WorldState world, Workplace shop) =>
        world.OrganizationRules!.Types.Any(t => t.Racket?.Spares?.Contains(shop.LocationType.Id) == true) || world.ObjectCatalog?.Careers?.PublicServices?.Any(s => s.EmployerType == shop.LocationType.Id) == true;

    private static void Charge(WorldState world, TickContext ctx, Organization family, RacketRules rules, Workplace shop)
    {
        if (shop.TakenIn is not { } came)
        {
            shop.CountTakings(); // o primeiro mês só conta
            return;
        }
        shop.CountTakings();
        long spare = shop.Treasury.Amount - Payroll.WorkingReserve(world, shop) - Careers.CareerWork.MonthOfWages(world, shop);
        long due = (long)Math.Floor(Math.Min(spare, came * rules.ProtectionShare));
        if (spare < rules.MinTill || due <= 0) return;
        var rng = ctx.OneShot($"racket-{family.Id}-{shop.Id.Value}-{ctx.CurrentTick}");
        var crew = family.Members.Select(m => Works(world, m.Npc)).OfType<Npc>().Where(n => n.Id.Value != family.CurrentLeader).ToList();
        if (crew.Count == 0) return;
        var collector = crew[(int)(rng.NextDouble() * crew.Count)];
        var owner = shop.Owner is { } id && world.FindNpc(id) is { IsAlive: true } alive ? alive : null;
        if (owner?.ControllerId is not null)
        {
            Players.LifeOfferActs.AskRacket(world, owner, collector, due, shop); // quem joga decide
            return;
        }
        // sem dono vivo, quem decide é o gerente: o risco é do patrão de fora, então a coragem é a média
        double fear = owner is null ? 0.5 : Math.Max(owner.Personality.RiskAversion / 100.0, PsycheMechanic.EmotionOf(world, owner, Emotion.Fear, ctx.CurrentTick));
        if (rng.NextDouble() >= rules.RefuseChance * (1 - fear))
        {
            Pay(shop, family, due);
            return;
        }
        Smash(world, ctx, rules, shop, collector, owner, rng);
    }

    private static bool Pay(Workplace shop, Organization family, long due)
    {
        if (!shop.TryDebitTreasury(new Money(due)).IsSuccess) return false;
        family.Credit(new Money(due));
        return true;
    }

    private static (Organization Family, Workplace Shop)? Behind(WorldState world, Npc owner, long collector, long shop)
    {
        if (world.FindWorkplace(new WorkplaceId(shop)) is not { Closed: false } place || place.Owner != owner.Id || world.Organizations is not { } ledger) return null;
        foreach (var family in ledger.Of(collector)) if (family.IsActive && Of(world, family) is not null) return (family, place);
        return null;
    }

    /// <summary>O jogador pagou: o erro diz por que não deu.</summary>
    internal static string? PlayerPays(WorldState world, Npc owner, long collector, long shop, long due) =>
        Behind(world, owner, collector, shop) is not { } behind ? "quem cobrava já não cobra" : Pay(behind.Shop, behind.Family, due) ? null : "o caixa da loja não tem isso agora";

    /// <summary>O jogador recusou, ou deixou passar o prazo.</summary>
    internal static void PlayerRefuses(WorldState world, TickContext ctx, Npc owner, Npc collector, long shop)
    {
        if (Behind(world, owner, collector.Id.Value, shop) is { } behind && collector.IsAlive)
            Smash(world, ctx, Of(world, behind.Family)!, behind.Shop, collector, owner, ctx.OneShot($"racket-refused-{collector.Id.Value}-{shop}-{ctx.CurrentTick}"));
    }

    /// <summary>O jogador foi à guarda. Anotaram: o caso anda com o nome de quem cobra, e a loja fica em paz. Não anotaram (<see cref="Heard"/>): a família soube, e quebra. Nulo: a cobrança já não vale, e nada aconteceu.</summary>
    internal static bool? PlayerReports(WorldState world, TickContext ctx, Npc owner, Npc collector, long shop, long due)
    {
        if (!world.CrimeOn || Behind(world, owner, collector.Id.Value, shop) is not { } behind) return null;
        var rng = ctx.OneShot($"racket-report-{collector.Id.Value}-{shop}-{ctx.CurrentTick}");
        var made = Justice.OnCrime(world, ctx, CrimeKind.Damage, collector, owner, owner.Id.Value, behind.Shop.Location, due, "moeda", Motive, caught: false, rng, victimKnows: true);
        var crime = world.Crime!.Cases.Find(c => c.Id == made.CaseId);
        if (crime is not null && crime.Accused == collector.Id.Value && rng.NextDouble() < Heard(world, crime))
        {
            Justice.Complain(world, ctx, crime, owner, collector, rng);
            return true;
        }
        Smash(world, ctx, Of(world, behind.Family)!, behind.Shop, collector, owner, rng, crime);
        return false;
    }

    /// <summary>Recusou: quebram parte do que há na loja. Há vítima, há quem viu, e a queixa segue o caminho de qualquer crime.</summary>
    private static void Smash(WorldState world, TickContext ctx, RacketRules rules, Workplace shop, Npc collector, Npc? owner, WorldRng rng, CrimeCase? known = null)
    {
        long worth = 0;
        foreach (var (good, amount) in shop.Stock.OrderBy(s => s.Key.Id).ToList())
        {
            long broken = (long)Math.Floor(amount * rules.SmashShare);
            if (broken <= 0 || !shop.Withdraw(good, broken).IsSuccess) continue;
            worth += broken * Math.Max(1, shop.Prices.GetValueOrDefault(good, 1));
        }
        if (worth == 0) return; // não havia o que quebrar: ficou na ameaça
        if (owner is not null) PsycheMechanic.Experience(world, owner, LifeEventKind.Robbed, collector.Id.Value, ctx.CurrentTick, place: shop.Location);
        if (known is not null) // a ameaça que ele denunciou e a quebra que veio dela são um caso só, pelo que se perdeu
        {
            known.Value = worth;
            foreach (var knower in known.Knowers) knower.Value = worth;
        }
        else if (world.CrimeOn) Justice.OnCrime(world, ctx, CrimeKind.Damage, collector, owner, owner?.Id.Value ?? -1, shop.Location, worth, "moeda", Motive, caught: false, rng, victimKnows: owner is not null);
    }

    /// <summary>A caixa paga os soltos e os guardas que aceitam; o resto fica para o mês ruim.</summary>
    private static void Share(WorldState world, Organization family, RacketRules rules)
    {
        long cash = family.Treasury.Amount;
        var crew = family.Members.Select(m => Free(world, m.Npc)).OfType<Npc>().OrderBy(n => n.Id.Value).ToList();
        int parts = crew.Sum(n => n.Id.Value == family.CurrentLeader ? rules.LeaderParts : 1);
        if (parts > 0)
        {
            long part = (long)Math.Floor(cash * rules.WageShare / parts);
            foreach (var npc in crew) Pay(family, npc, part * (npc.Id.Value == family.CurrentLeader ? rules.LeaderParts : 1));
        }
        var bought = Bent(world, family.City, rules).ToList();
        if (bought.Count == 0) return;
        long each = (long)Math.Floor(cash * rules.BribeShare / bought.Count);
        foreach (var guard in bought) Pay(family, guard, each);
    }

    private static void Pay(Organization family, Npc npc, long coins)
    {
        if (coins > 0 && family.TryDebit(new Money(coins))) npc.CreditWallet(new Money(coins));
    }

    private static IEnumerable<Npc> Bent(WorldState world, CityId city, RacketRules rules)
    {
        foreach (long id in world.Crime?.Court?.CityOf(city.Value)?.Guards ?? [])
            if (world.FindNpc(new NpcId(id)) is { IsAlive: true, ControllerId: null } guard
                && (guard.Personality.Conscientiousness + guard.Personality.Altruism) / 2.0 < rules.BribeBelow) yield return guard;
    }

    /// <summary>Quanto da chance de a queixa andar sobra (1 = toda): a guarda que a família do acusado comprou não anota.</summary>
    internal static double Heard(WorldState world, CrimeCase crime)
    {
        if (crime.Motive is not (Motive or Loansharks.Motive) || world.Organizations is not { } ledger) return 1;
        foreach (var family in ledger.Of(crime.Accused))
        {
            if (!family.IsActive || family.Treasury.Amount <= 0 || Of(world, family) is not { } rules || world.Crime?.Court?.CityOf(crime.City) is not { Guards.Count: > 0 } court) continue;
            return 1 - rules.HushPower * Bent(world, family.City, rules).Count() / court.Guards.Count;
        }
        return 1;
    }

    /// <summary>Por que a família não aceita esta pessoa, ou nulo: gente adulta que não anda do lado da lei. Vale também para o personagem do jogador.</summary>
    internal static string? Barred(WorldState world, RacketRules rules, Npc npc)
    {
        if (npc.AgeYears(world.CurrentDate) < rules.MinAge) return "Npc: ainda é jovem demais";
        return world.DoubleLifeOf(npc.Id.Value) is { Side: not "outlaw" } ? "Npc: não vive fora da lei" : null;
    }

    /// <summary>Por que esta pessoa não procuraria a família, ou nulo: procura quem já vive fora da lei ou está sem emprego e sem moeda.</summary>
    internal static string? Ineligible(WorldState world, RacketRules rules, Npc npc)
    {
        if (Barred(world, rules, npc) is { } barred) return barred;
        if (world.DoubleLifeOf(npc.Id.Value) is not null) return null;
        long daily = 2 * Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(world.EconomyRules.FoodResourceId, 1));
        return !world.HasWork(npc) && npc.Wallet.Amount < daily * rules.RecruitWalletDays && !world.Workplaces.Any(w => w.Owner == npc.Id && !w.Closed) ? null : "Npc: não precisa disto";
    }

    /// <summary>As organizações que o dado já traz prontas; erro com o caminho do campo, ou nulo.</summary>
    internal static string? Open(WorldState world)
    {
        if (world.OrganizationRules is not { Founded: { } founded } rules || world.Organizations is not { } ledger) return null;
        for (int i = 0; i < founded.Count; i++)
        {
            string at = $"Organizations.Founded[{i}]";
            if (rules.Find(founded[i].Type) is not { } type) return $"{at}.Type: o cenário não declara '{founded[i].Type}'";
            var people = new List<Npc>();
            foreach (string? name in founded[i].Members ?? [])
            {
                if (world.Npcs.FirstOrDefault(n => n.Name == name) is not { } npc) return $"{at}.Members: '{name}' não existe no cenário";
                if (people.Count > 0 && npc.City != people[0].City) return $"{at}.Members: '{name}' mora em outra cidade";
                if (people.Contains(npc)) return $"{at}.Members: '{name}' repetido";
                if (OrganizationMechanic.Ineligible(world, type, npc.City, null, npc) is { } why) return $"{at}.Members: '{name}' {why[(why.IndexOf(' ') + 1)..]}";
                people.Add(npc);
            }
            if (people.Count < type.MinMembers) return $"{at}.Members: menos que MinMembers";
            if (founded[i].Treasury < 0) return $"{at}.Treasury: negativo";
            foreach (int kind in founded[i].Businesses ?? [])
            {
                if (world.Workplaces.FirstOrDefault(w => w.LocationType.Id == kind && w.City == people[0].City && !w.Closed) is not { } shop) return $"{at}.Businesses: não há lugar de trabalho {kind} na cidade deles";
                if (shop.Owner is not null) return $"{at}.Businesses: o lugar {kind} já tem dono";
                shop.AssignOwner(people[0].Id);
            }
            long tick = world.CurrentDate.TotalHours;
            var organization = new Organization(ledger.TakeId(), type.Id, people[0].City, null, tick, [.. people.Select(n => n.Id.Value)],
                [.. people.Select(n => new OrganizationMember(n.Id.Value, tick, OrganizationMember.Member))], treasury: new Money(founded[i].Treasury));
            ledger.Add(organization);
            organization.Lead(people[0].Id.Value, tick);
        }
        return null;
    }
}
