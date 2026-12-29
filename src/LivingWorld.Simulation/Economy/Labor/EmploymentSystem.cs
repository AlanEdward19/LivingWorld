using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Labor;

/// <summary>Liga NPC adulto desempregado a um <see cref="Workplace"/> com vaga livre,
/// <c>Daily</c> (vaga não precisa reagir por hora). Respeita
/// <see cref="EconomyRules.Enabled"/> (desligar a economia desliga este sistema
/// também).</summary>
[LivingCapability("EMPLOYMENT", Events = [WorldEventKind.Hired, WorldEventKind.Fired], Consumers = ["inspector.employment"])]
[RunsAfter(typeof(BehaviorDecisionSystem))]
public sealed class EmploymentSystem : ISimulationSystem
{
    public const string SystemName = "economy-employment";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!world.EconomyRules.Enabled) return;

        ReleaseTheDead(world, ctx);
        var vacancyIndex = VacancyIndex.BuildForTick(world);

        // Desliga primeiro quem ficou órfão (Workplace sumiu ou o próprio NPC morreu) — nunca um
        // Npc.Employer aponta pra Workplace inexistente ao fim do tick.
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Employer is not { } employerId) continue;
            var workplace = world.FindWorkplace(employerId);
            if (workplace is not null && npc.IsAlive) continue;

            workplace?.Fire(npc.Id);
            npc.Fire();
            ctx.LogEvent(WorldEventKind.Fired, $"{npc.Id.Value}|{employerId.Value}", sourceSystem: "EmploymentSystem");
        }

        // AD-149: passada a ceifa, a fazenda solta as mãos da ceifa que a terra não paga
        var workplaces = world.Workplaces; // em ordem de id (a lista do mundo cresce por id)
        for (int i = 0; i < workplaces.Count; i++)
        {
            var workplace = workplaces[i];
            if (LivingWorld.Simulation.Economy.Production.CropSystem.HandsPastTheHarvest(world, workplace) is not { } released) continue;
            foreach (var npc in released)
            {
                workplace.Fire(npc.Id);
                npc.Fire();
                ctx.LogEvent(WorldEventKind.Fired, $"{npc.Id.Value}|{workplace.Id.Value}", sourceSystem: "EmploymentSystem");
            }
        }

        if (LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world) is not null) return; // #285: com o catálogo de carreiras (o sandbox), o emprego é o da carreira (jornal, candidatura, entrevista), o mesmo para jogador e NPC; a vaga não é preenchida por sorteio de ofício
        var needs = new Dictionary<WorkplaceId, bool>(); // #151: "precisa de mais uma mão" é a mesma resposta para todos que procuram, até alguém ser contratado
        foreach (var npc in JobSeekers(world))
        {
            if (WorkplaceThatHires(world, vacancyIndex, npc, needs: needs, heardOf: true) is not { } workplace) continue; // #163: só a vaga de que ele sabe
            if (LivingWorld.Simulation.Crime.Fame.EmployerRefuses(world, ctx, npc, workplace.Id.Value)) continue; // #165: a má fama
            if (LivingWorld.Simulation.Players.BodyCare.IsOwn(npc)) // #955: o emprego do personagem próprio é escolha do jogador
            {
                LivingWorld.Simulation.Players.LifeOfferActs.AskJob(world, npc, workplace, LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, npc), null); // #96: pelo ofício do lugar, que tem salário
                continue;
            }
            if (!workplace.Hire(npc.Id).IsSuccess) continue;
            needs.Clear();
            npc.Hire(workplace.Id);
            npc.ChangeTrade(LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, npc), ctx.CurrentTick); // #96: volta ao ofício do lugar
            ctx.LogEvent(WorldEventKind.Hired, $"{npc.Id.Value}|{workplace.Id.Value}", sourceSystem: "EmploymentSystem");
        }
    }

    /// <summary>Adultos vivos sem emprego, em ordem de id; AD-183: com a regra, quem tem nome melhor (boa fama menos má fama,
    /// com a da linhagem) vem antes, e a vaga escassa vai a ele (ordenação estável: empate fica na ordem de id).</summary>
    private static IEnumerable<LivingWorld.Domain.Population.Npc> JobSeekers(WorldState world)
    {
        var seekers = new List<LivingWorld.Domain.Population.Npc>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Employer is not null || !npc.IsAlive || world.Crime?.Court?.CustodyOf(npc.Id.Value) is not null) continue; // #165: o preso não procura emprego
            int age = npc.AgeYears(world.CurrentDate);
            if (!LivingWorld.Simulation.Population.Family.HouseholdCare.CanBeHired(world, npc, world.LifeStageRules.LifeStageOf(age)) || !world.PopulationRules.IsTradeAge(age)) continue; // #532 (AD-375)
            seekers.Add(npc);
        }
        double referral = world.EconomyRules.DayLabour?.ReferralWeight ?? 0; // #172: quem tem conhecido no ofício é indicado
        bool names = world.FamilyRules.Names.ReputationHiringOrder && (world.Honor is not null || world.CrimeOn);
        if (seekers.Count < 2 || (!names && referral <= 0 && world.Organizations is null)) return seekers;
        long now = world.CurrentDate.TotalHours;
        var regard = new double[seekers.Count];
        bool any = false;
        for (int i = 0; i < seekers.Count; i++)
        {
            regard[i] = (names ? LivingWorld.Simulation.Population.Naming.Honor.RegardOf(world, seekers[i], now) : 0)
                + (referral > 0 ? referral * Daily.Acquaintance.InTrade(world, seekers[i]) : 0);
            // #116: o membro leva o nome da organização dele
            if (world.Organizations is not null) regard[i] += LivingWorld.Simulation.Organizations.OrganizationMechanic.HiringRegard(world, seekers[i]);
            any |= regard[i] != 0;
        }
        if (!any) return seekers;
        return Enumerable.Range(0, seekers.Count).OrderByDescending(i => regard[i]).Select(i => seekers[i]).ToList();
    }

    /// <summary>A oficina da cidade que contrataria <paramref name="npc"/> hoje: a primeira com vaga do ofício dele, que paga a
    /// folha, e que precisa da mão — a encomenda pede (AD-144) e a terra paga o que ela come (AD-149). Nula: não há lugar
    /// para ele. A emigração usa a mesma pergunta (<c>EmigrationSystem</c>). <paramref name="heardOf"/> (#163): só as vagas de que ele sabe; a que ninguém lhe
    /// contou não esconde a do lado.</summary>
    internal static Workplace? WorkplaceThatHires(WorldState world, VacancyIndex vacancyIndex, LivingWorld.Domain.Population.Npc npc, CityId? city = null,
        Dictionary<WorkplaceId, bool>? needs = null, bool heardOf = false)
    {
        var trade = LivingWorld.Simulation.Population.Trades.TradeWork.PlacedTradeOf(world, npc); // #96: o pedreiro pelo ofício que tinha
        if (!world.EconomyCatalog.LocationTypeByProfession.TryGetValue(trade.Id, out var locationTypeId)) return null;
        if (world.StreetsOn && world.StreetRules.NearestJob) return NearestThatHires(world, npc, trade, locationTypeId, city ?? npc.City, needs, heardOf);
        var workplace = vacancyIndex.FirstWorkplaceWithVacancy(locationTypeId, city ?? npc.City);
        if (heardOf && workplace is not null && !LivingWorld.Simulation.Cognition.BiasMechanic.KnowsOpening(world, npc, workplace))
            workplace = NextHeardOf(world, npc, workplace);
        if (workplace is null || !Payroll.CanTakeOn(world, workplace, trade, npc)) return null;
        return NeedsAnother(world, workplace, needs) ? workplace : null;
    }

    /// <summary>A encomenda pede e a terra paga mais uma mão; <paramref name="needs"/> guarda a resposta enquanto ninguém é contratado.</summary>
    private static bool NeedsAnother(WorldState world, Workplace workplace, Dictionary<WorkplaceId, bool>? needs)
    {
        if (needs is not null && needs.TryGetValue(workplace.Id, out bool known)) return known;
        bool answer = LivingWorld.Simulation.Economy.Production.ToolMechanic.NeedsHands(world, workplace)
            && LivingWorld.Simulation.Economy.Production.CropSystem.LandNeedsHands(world, workplace);
        if (needs is not null) needs[workplace.Id] = answer;
        return answer;
    }

    /// <summary>#163: a primeira com vaga ele não conhece: a seguinte, em ordem de id, de que ele sabe.</summary>
    private static Workplace? NextHeardOf(WorldState world, LivingWorld.Domain.Population.Npc npc, Workplace unknown)
    {
        var workplaces = world.Workplaces;
        for (int i = 0; i < workplaces.Count; i++)
        {
            var workplace = workplaces[i];
            if (workplace.Id.Value > unknown.Id.Value && !workplace.Closed && workplace.LocationType.Id == unknown.LocationType.Id && workplace.City == unknown.City
                && workplace.Employees.Count < workplace.MaxVacancies && LivingWorld.Simulation.Cognition.BiasMechanic.KnowsOpening(world, npc, workplace)) return workplace;
        }
        return null;
    }

    /// <summary>AD-185: entre as oficinas do ofício na cidade com vaga hoje, que pagam e precisam da mão, a mais perto da casa de
    /// quem procura pela rota (empate: a de menor id). Sem casa, de onde a pessoa está.</summary>
    private static Workplace? NearestThatHires(WorldState world, LivingWorld.Domain.Population.Npc npc,
        LivingWorld.Domain.Population.ProfessionType trade, int locationTypeId, CityId city, Dictionary<WorkplaceId, bool>? needs, bool heardOf)
    {
        var from = npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home ? home.Location : npc.CurrentLocation;
        Workplace? best = null;
        double bestCost = double.MaxValue;
        var workplaces = world.Workplaces; // em ordem de id (a lista do mundo cresce por id)
        for (int i = 0; i < workplaces.Count; i++)
        {
            var workplace = workplaces[i];
            if (workplace.Closed || workplace.LocationType.Id != locationTypeId || workplace.City != city
                || workplace.Employees.Count >= workplace.MaxVacancies) continue;
            if (!Payroll.CanTakeOn(world, workplace, trade, npc) || !NeedsAnother(world, workplace, needs)) continue;
            double cost = LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostOf(world, from, workplace.Location).Cost;
            if (cost < bestCost || (cost == bestCost && best is not null && workplace.Id.Value < best.Id.Value))
            {
                if (heardOf && !LivingWorld.Simulation.Cognition.BiasMechanic.KnowsOpening(world, npc, workplace)) continue;
                best = workplace;
                bestCost = cost;
            }
        }
        return best;
    }

    /// <summary>Quem morreu deixa a vaga (AD-128). O laço acima só percorre os vivos, então o morto ficava na folha da oficina
    /// para sempre: a vaga nunca abria, a geração seguinte crescia sem emprego e sem salário, e o morto nem ia para o
    /// arquivo frio (continuava "referenciado"). Varre as folhas uma vez por dia, em ordem de id.</summary>
    private static void ReleaseTheDead(WorldState world, TickContext ctx)
    {
        List<NpcId>? gone = null;
        var workplaces = world.Workplaces;
        for (int w = 0; w < workplaces.Count; w++)
        {
            var workplace = workplaces[w];
            gone?.Clear();
            var employees = workplace.Employees;
            for (int i = 0; i < employees.Count; i++)
                if (world.FindNpc(employees[i]) is not { IsAlive: true })
                    (gone ??= []).Add(employees[i]);
            if (gone is null || gone.Count == 0) continue;

            gone.Sort((a, b) => a.Value.CompareTo(b.Value));
            foreach (var employeeId in gone)
            {
                workplace.Fire(employeeId);
                world.FindNpc(employeeId)?.Fire();
                ctx.LogEvent(WorldEventKind.Fired, $"{employeeId.Value}|{workplace.Id.Value}", sourceSystem: "EmploymentSystem");
            }
        }
    }
}
