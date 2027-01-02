using LivingWorld.Domain.Cities;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Organizations;

/// <summary>O que se faz com uma organização (#116): fundar, admitir, sair, suceder, socorrer e dissolver. Serve a qualquer tipo; quem
/// chega depois (governo, escola, facção) usa estes mesmos passos. Moeda só muda de dono.</summary>
public static class OrganizationMechanic
{
    public const string SourceSystem = "organizations";

    /// <summary>Por que esta pessoa não pode ser membro, ou nulo se pode. Só olha.</summary>
    public static string? Ineligible(WorldState world, OrganizationType type, CityId city, int? profession, Npc npc)
    {
        if (!npc.IsAlive || npc.IsAway) return "Npc: não está vivo no mundo";
        if (npc.City != city) return "Npc: não mora na cidade-sede";
        if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child) return "Npc: ainda é criança";
        if (npc.AgeYears(world.CurrentDate) < type.MinAge) return "Npc: ainda é jovem demais";
        if (type.Cities is { } cities && world.FindActiveCity(city)?.Name is { } town && !cities.Contains(town)) return "Npc: este tipo não existe na cidade dele";
        if (type.Side is { } side && world.DoubleLifeOf(npc.Id.Value)?.Side != side) return "Npc: não vive essa vida dupla";
        if (type.Racket is { } racket && Rackets.Barred(world, racket, npc) is { } barred) return barred; // #1504
        if (type.SameProfession && (npc.Profession == ProfessionType.None || (profession is { } trade && !TradeWork.Practises(world, npc, trade))))
            return "Npc: não é do ofício";
        if (type.Professions.Count > 0 && !type.Professions.Contains(npc.Profession.Id) && !type.Professions.Contains(TradeWork.RootOf(world, npc.Profession.Id))) return "Npc: o ofício não forma este tipo";
        return null;
    }

    /// <summary>Funda com os membros dados e escolhe o primeiro líder pela regra do tipo. Recusa, sem tocar no mundo, tipo que o
    /// cenário não declara, gente de menos ou alguém que não pode ser membro.</summary>
    public static Result<Organization> Found(WorldState world, TickContext ctx, string typeId, CityId city, IReadOnlyList<Npc> founders)
    {
        if (world.Organizations is not { } ledger || world.OrganizationRules!.Find(typeId) is not { } type)
            return Result<Organization>.Fail("Type: o cenário não declara este tipo");
        var people = founders.DistinctBy(n => n.Id).OrderBy(n => n.Id.Value).ToList();
        if (people.Count < type.FoundingMembers) return Result<Organization>.Fail("Founders: gente de menos");
        int? profession = type.SameProfession ? TradeWork.RootOf(world, people[0].Profession.Id) : null; // #96: quem juntou outra habilidade ao ofício é da mesma guilda
        foreach (var npc in people)
            if (Ineligible(world, type, city, profession, npc) is { } why) return Result<Organization>.Fail(why);

        long tick = ctx.CurrentTick;
        var organization = new Organization(ledger.TakeId(), type.Id, city, profession, tick, [.. people.Select(n => n.Id.Value)],
            [.. people.Select(n => new OrganizationMember(n.Id.Value, tick, OrganizationMember.Member))]);
        ledger.Add(organization);
        var leader = Successor(world, type, organization)!;
        organization.Lead(leader.Id.Value, tick);
        ctx.LogEvent(WorldEventKind.OrganizationFounded,
            $"{organization.Id}|{leader.Id.Value}|{type.Id}|{city.Value}|{people.Count}", sourceSystem: SourceSystem);
        Naming.Denominating.AtBirth(world, ctx, Naming.Denominating.OfOrganization(organization.Id), leader.Culture.Id, leader.Id.Value);
        return Result<Organization>.Ok(organization);
    }

    /// <summary>Por que os membros não aceitam quem bate à porta, ou nulo se aceitam. A mesma decisão para o morador e para o personagem de um jogador (#813).</summary>
    internal static string? Refusal(WorldState world, TickContext ctx, OrganizationType type, Organization organization, Npc npc)
    {
        if (TrustOfAcquaintances(world, organization, npc.Id) is not { } trust) return "ninguém de lá conhece você";
        if (trust < type.AdmissionTrust) return "quem conhece você lá ainda não confia o bastante";
        return type.Guarantee is not null && world.Credit?.DefaultedSince(npc.Id.Value, ctx.CurrentTick
                - (long)world.EconomyRules.Credit!.DefaultMemoryYears * world.Calendar.HoursPerYear) == true
            ? "lá não se aceita quem deixou de pagar uma dívida" : null; // quem avaliza não aceita mau pagador
    }

    /// <summary>Admite um membro. Recusa, sem tocar no mundo, quem não pode ser membro ou já é.</summary>
    public static Result<Organization> Admit(WorldState world, TickContext ctx, long organizationId, Npc npc)
    {
        if (world.Organizations?.Find(organizationId) is not { IsActive: true } organization
            || world.OrganizationRules!.Find(organization.Type) is not { } type)
            return Result<Organization>.Fail("Organization: não existe ou já acabou");
        if (organization.Has(npc.Id.Value)) return Result<Organization>.Fail("Npc: já é membro");
        if (Ineligible(world, type, organization.City, organization.Profession, npc) is { } why) return Result<Organization>.Fail(why);
        world.Organizations.Join(organization, npc.Id.Value, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.OrganizationJoined, $"{organization.Id}|{npc.Id.Value}|{type.Id}", sourceSystem: SourceSystem);
        return Result<Organization>.Ok(organization);
    }

    /// <summary>A morte tira a pessoa das filiações dela (por índice). A causa da sucessão é o evento da morte.</summary>
    internal static void OnDeath(WorldState world, TickContext ctx, Npc npc, long deathEvent)
    {
        if (world.Organizations is not { } ledger) return;
        foreach (var organization in ledger.Of(npc.Id.Value).ToList())
            Depart(world, ctx, organization, npc.Id.Value, deathEvent);
    }

    /// <summary>Alguém deixa a organização: se liderava, assume outro pela regra do tipo; se sobrou gente de menos, ela acaba.</summary>
    internal static void Depart(WorldState world, TickContext ctx, Organization organization, long npc, long cause)
    {
        bool led = organization.CurrentLeader == npc;
        world.Organizations!.Leave(organization, npc, ctx.CurrentTick);
        var type = world.OrganizationRules!.Find(organization.Type);
        if (type is null || organization.Members.Count < type.MinMembers)
        {
            Dissolve(world, ctx, organization, cause);
            return;
        }
        if (!led || Successor(world, type, organization) is not { } next) return;
        organization.Lead(next.Id.Value, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.OrganizationLeaderChanged,
            $"{organization.Id}|{next.Id.Value}|{npc}|{type.Id}|{type.Succession}", sourceSystem: SourceSystem, causeEventId: cause);
    }

    /// <summary>#1504: o líder perdeu o posto sem sair (está preso): assume outro pela regra do tipo.</summary>
    internal static void Pass(WorldState world, TickContext ctx, Organization organization, long from)
    {
        if (world.OrganizationRules!.Find(organization.Type) is not { } type || Successor(world, type, organization) is not { } next || next.Id.Value == from) return;
        organization.Lead(next.Id.Value, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.OrganizationLeaderChanged, $"{organization.Id}|{next.Id.Value}|{from}|{type.Id}|{type.Succession}", sourceSystem: SourceSystem);
    }

    /// <summary>As cidades de duas organizações iguais se fundiram: uma passa a ser a outra, com a gente (cada um com a antiguidade que
    /// tinha) e a caixa. Quem recebe segue com o líder dela.</summary>
    internal static void Merge(WorldState world, TickContext ctx, Organization from, Organization into)
    {
        into.Credit(from.Treasury);
        from.TryDebit(from.Treasury);
        if (from.Debts is { } owed) // #1504: quem ficou com a caixa cobra
        {
            into.Debts = [.. (into.Debts ?? []).Concat(owed).OrderBy(d => d.Npc)];
            from.Debts = null;
        }
        var members = from.Members.ToList();
        world.Organizations!.End(from, ctx.CurrentTick);
        long ended = ctx.LogEvent(WorldEventKind.OrganizationDissolved, $"{from.Id}|{from.Type}|{from.City.Value}|{members.Count}",
            sourceSystem: SourceSystem);
        if (world.Credit is { } book)
            foreach (var loan in book.Loans)
                if (loan.Guarantor == from.Id) loan.Guarantor = into.Id; // quem ficou com a caixa responde pelo aval
        foreach (var member in members)
        {
            if (into.Has(member.Npc)) continue;
            world.Organizations.Receive(into, member);
            ctx.LogEvent(WorldEventKind.OrganizationJoined, $"{into.Id}|{member.Npc}|{into.Type}", sourceSystem: SourceSystem, causeEventId: ended);
        }
    }

    /// <summary>Fim: a caixa é repartida entre os membros que restam. #786: o credor vem antes, e o pior caso do que ela ainda avaliza
    /// fica reservado na lápide até a última dessas dívidas fechar (<see cref="ReleaseReserve"/>).</summary>
    private static void Dissolve(WorldState world, TickContext ctx, Organization organization, long cause)
    {
        long reserve = Math.Min(organization.Treasury.Amount, Pledged(world, organization.Id));
        var members = organization.Members.Select(m => m.Npc).Order().ToList();
        ShareOut(world, ctx, organization, organization.Treasury.Amount - reserve, members);
        if (reserve > 0) organization.SetHeirs(members);
        int left = organization.Members.Count;
        world.Organizations!.End(organization, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.OrganizationDissolved, $"{organization.Id}|{organization.Type}|{organization.City.Value}|{left}",
            sourceSystem: SourceSystem, causeEventId: cause);
    }

    /// <summary>Uma dívida avalizada fechou. Se a organização já acabou e era a última, o que sobrou da reserva vai aos membros do fim.</summary>
    internal static void ReleaseReserve(WorldState world, TickContext ctx, long organizationId)
    {
        if (organizationId <= 0 || world.Organizations?.Find(organizationId) is not { IsActive: false, Heirs: { } heirs } organization
            || world.CreditBook.Loans.Exists(l => l.Guarantor == organizationId)) return;
        ShareOut(world, ctx, organization, organization.Treasury.Amount, heirs);
        organization.SetHeirs(null);
    }

    /// <summary>Tira <paramref name="cash"/> da caixa e reparte entre os vivos da lista (o troco ao de menor id); sem nenhum, vai à cidade.</summary>
    private static void ShareOut(WorldState world, TickContext ctx, Organization organization, long cash, IReadOnlyList<long> among)
    {
        if (cash <= 0 || !organization.TryDebit(new Money(cash))) return;
        var heirs = among.Select(id => world.FindNpc(new NpcId(id))).Where(n => n is { IsAlive: true })
            .Select(n => n!).OrderBy(n => n.Id.Value).ToList();
        if (heirs.Count > 0)
        {
            long share = cash / heirs.Count;
            for (int i = 0; i < heirs.Count; i++) heirs[i].CreditWallet(new Money(share + (i == 0 ? cash - share * heirs.Count : 0)));
        }
        else if (SeatOf(world, organization.City) is { } city)
        {
            city.CreditTreasury(new Money(cash));
            world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: cash, spending: 0);
        }
        else organization.Credit(new Money(cash)); // sem gente nem cidade, a moeda não some
    }

    /// <summary>A cidade-sede ou, se ela se fundiu, a que a absorveu.</summary>
    internal static City? SeatOf(WorldState world, CityId id)
    {
        var city = world.FindCity(id);
        while (city?.MergedIntoCityId is { } next) city = world.FindCity(next);
        return city;
    }

    /// <summary>Quem assume pela regra do tipo (empate: quem entrou antes, depois o menor id). Quem já se mudou ou trocou de ofício e
    /// sai na virada do mês, ou é conduzido por um jogador (que não escolheu liderar), só assume se não houver outro.</summary>
    internal static Npc? Successor(WorldState world, OrganizationType type, Organization organization) =>
        Successor(world, type, organization, staying: true) ?? Successor(world, type, organization, staying: false);

    private static Npc? Successor(WorldState world, OrganizationType type, Organization organization, bool staying)
    {
        Npc? best = null;
        double bestScore = double.NegativeInfinity;
        foreach (var member in organization.Members) // em ordem de entrada
        {
            if (world.FindNpc(new NpcId(member.Npc)) is not { IsAlive: true } npc) continue;
            if (staying && (npc.ControllerId is not null || (type.Racket is not null && world.Crime?.Holds(npc.Id.Value) == true))) continue; // #1504: preso não manda
            if (staying && Ineligible(world, type, organization.City, organization.Profession, npc) is not null) continue;
            double score = type.Succession switch
            {
                SuccessionRules.Skilled => SkillOf(world, npc),
                SuccessionRules.Trusted => TrustFromMembers(world, organization, npc.Id),
                _ => 0, // o mais antigo: o primeiro da ordem de entrada
            };
            if (score <= bestScore) continue;
            (best, bestScore) = (npc, score);
        }
        return best;
    }

    private static double SkillOf(WorldState world, Npc npc) =>
        world.SkillsFor(LivingWorld.Simulation.Scenarios.ScenarioRunner.DefaultSkillsRules).SkillByProfession.TryGetValue(npc.Profession.Id, out var skill)
            ? npc.Skills.Get(skill) : 0;

    /// <summary>A confiança média dos membros em alguém, contando quem não o conhece como zero.</summary>
    private static double TrustFromMembers(WorldState world, Organization organization, NpcId npc)
    {
        double sum = 0;
        int others = 0;
        foreach (var member in organization.Members)
        {
            if (member.Npc == npc.Value) continue;
            others++;
            sum += Trust(world, new NpcId(member.Npc), npc);
        }
        return others == 0 ? 0 : sum / others;
    }

    /// <summary>A confiança dos membros que conhecem a pessoa (média), ou nulo se nenhum a conhece.</summary>
    internal static double? TrustOfAcquaintances(WorldState world, Organization organization, NpcId npc)
    {
        double sum = 0;
        int known = 0;
        foreach (var member in organization.Members)
        {
            if (!world.Relationships.TryGetValue(new RelationshipKey(new NpcId(member.Npc), npc), out var tie)) continue;
            sum += tie.Trust;
            known++;
        }
        return known == 0 ? null : sum / known;
    }

    internal static double Trust(WorldState world, NpcId from, NpcId to) =>
        world.Relationships.TryGetValue(new RelationshipKey(from, to), out var tie) ? tie.Trust : 0;

    /// <summary>Socorro da caixa comum à casa em aperto: cada organização de cada morador cobre o que falta, até o teto por pedido.
    /// Entra no caminho da ajuda mútua, depois da família e dos vizinhos e antes da esmola da cidade. Devolve o que ainda falta.</summary>
    internal static long Relieve(WorldState world, TickContext ctx, IReadOnlyList<Npc> household, Npc recipient, long deficit, string aidSystem)
    {
        if (world.Organizations is not { } ledger) return deficit;
        foreach (var member in household)
            foreach (var organization in ledger.Of(member.Id.Value))
            {
                if (deficit <= 0) return deficit;
                if (world.OrganizationRules!.Find(organization.Type)?.Relief is not { } relief) continue;
                long give = Math.Min(deficit, (long)Math.Ceiling(organization.Treasury.Amount * relief.TreasuryShare));
                if (give <= 0 || !organization.TryDebit(new Money(give))) continue;
                recipient.CreditWallet(new Money(give));
                deficit -= give;
                ctx.LogEvent(WorldEventKind.AidGiven, $"org-{organization.Id}|{recipient.Id.Value}|{give}", sourceSystem: aidSystem);
            }
        return deficit;
    }

    /// <summary>A organização que pode responder por mais <paramref name="worst"/> de dívida do membro (a de menor id), ou nulo. Conta
    /// tudo o que ela já avaliza (<see cref="Pledged"/>).</summary>
    internal static Organization? GuarantorOf(WorldState world, Npc borrower, long worst)
    {
        if (world.Organizations is not { } ledger) return null;
        foreach (var organization in ledger.Of(borrower.Id.Value))
        {
            if (world.OrganizationRules!.Find(organization.Type)?.Guarantee is not { } guarantee) continue;
            if (worst + Pledged(world, organization.Id) <= organization.Treasury.Amount * guarantee.TreasuryShare) return organization;
        }
        return null;
    }

    /// <summary>O pior caso do que a organização avaliza: saldo mais as multas que ainda cabem no teto de cada contrato.</summary>
    private static long Pledged(WorldState world, long organizationId)
    {
        long pledged = 0;
        if (world.Credit is { } book)
            foreach (var loan in book.Loans)
                if (loan.Guarantor == organizationId) pledged += Math.Max(0, loan.Balance) + Math.Max(0, loan.ChargeCap - loan.Charged);
        return pledged;
    }

    /// <summary>A caixa responde pelo aval: tira dela até <paramref name="amount"/>, que quem chama entrega ao credor.</summary>
    internal static long DrawGuarantee(WorldState world, long organizationId, long amount)
    {
        if (organizationId <= 0 || world.Organizations?.Find(organizationId) is not { } organization) return 0;
        long pay = Math.Min(amount, organization.Treasury.Amount);
        return pay > 0 && organization.TryDebit(new Money(pay)) ? pay : 0;
    }

    /// <summary>Quem deixou a caixa comum pagar a dívida dele perde o lugar; se ela já acabou, perde a parte na sobra da reserva.</summary>
    internal static void Expel(WorldState world, TickContext ctx, long organizationId, long npc, long cause)
    {
        if (world.Organizations?.Find(organizationId) is not { } organization) return;
        if (organization.Heirs is { } heirs) organization.SetHeirs([.. heirs.Where(h => h != npc)]);
        if (!organization.IsActive || !organization.Has(npc)) return;
        long left = ctx.LogEvent(WorldEventKind.OrganizationLeft, $"{organization.Id}|{npc}|{organization.Type}",
            sourceSystem: SourceSystem, causeEventId: cause);
        Depart(world, ctx, organization, npc, left);
    }

    /// <summary>Quanto mais rápido se aprende com este mestre por causa da organização dele (a que mais ensina); 1 sem nenhuma.</summary>
    internal static double TeachingFactor(WorldState world, Npc master)
    {
        double best = 0;
        if (world.Organizations is { } ledger)
            foreach (var organization in ledger.Of(master.Id.Value))
                best = Math.Max(best, world.OrganizationRules!.Find(organization.Type)?.Teaching ?? 0);
        return 1 + best;
    }

    /// <summary>Alguma organização tem esta pessoa como líder.</summary>
    internal static bool Leads(WorldState world, NpcId npc)
    {
        if (world.Organizations is not { } ledger) return false;
        foreach (var organization in ledger.Of(npc.Value)) if (organization.CurrentLeader == npc.Value) return true;
        return false;
    }

    /// <summary>O que o nome das organizações de alguém soma ao dele na fila da contratação: a melhor delas, de −peso a +peso.</summary>
    internal static double HiringRegard(WorldState world, Npc npc)
    {
        double best = 0;
        bool any = false;
        foreach (var organization in world.Organizations!.Of(npc.Id.Value))
        {
            if (world.OrganizationRules!.Find(organization.Type) is not { HiringWeight: > 0 } type) continue;
            double regard = type.HiringWeight * (organization.Reputation - Organization.NeutralReputation) / (100 - Organization.NeutralReputation);
            if (!any || regard > best) best = regard;
            any = true;
        }
        return best;
    }
}
