using LivingWorld.Domain.Economy;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

// Parte de BehaviorDecisionSystem — alocação de trabalho: quem vai para qual oficina.
public sealed partial class BehaviorDecisionSystem
{
    private static ProfessionType? NoneIfSentinel(ProfessionType profession) =>
        profession == ProfessionType.None ? null : profession;

    /// <summary>Quanto o trabalho na melhor oficina precisa valer a mais que o da atual para um empregado trocar.</summary>
    private const double JobSwitchMargin = 1.25;

    /// <summary>Carência entre trocas de emprego, em dias.</summary>
    private const int JobChangeCooldownDays = 30;

    private const int EmployedReviewEveryHours = 6;

    /// <summary>O adulto escolhe a oficina onde o trabalho dele vale mais (valor do trabalho × habilidade na profissão
    /// da oficina), na própria cidade e só com vaga real. Desempregado aceita qualquer ganho; empregado só troca se a
    /// melhor vale <see cref="JobSwitchMargin"/> vezes a atual e a carência passou. A troca é atômica (sai e entra no
    /// mesmo tick, sem demissão sem destino) e o ofício acompanha o emprego. Empate mantém o que já é.</summary>
    private void EvaluateProfessionSwitch(
        WorldState world, TickContext ctx, Npc npc, LaborValueIndex labor, LifeStage stage)
    {
        if (_skillsRules is not { } basis) return;
        if (stage != LifeStage.Adult || !world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))) return; // #532 (AD-375): nem antes da idade de ofício
        if (LivingWorld.Simulation.Careers.CareerWork.CatalogOf(world) is not null) return; // #285: com o catálogo de carreiras (o sandbox) o emprego é o da carreira (jornal, candidatura): a vaga do prédio não é tomada pela troca de ofício

        bool asks = npc.ControllerId is not null && (npc.Employer is not null || LivingWorld.Simulation.Players.BodyCare.IsOwn(npc)); // #923, #955: largar o emprego (e, no personagem próprio, tomar um) é de quem conduz
        if (asks && !world.EconomyRules.Enabled) return;

        long now = ctx.CurrentTick;
        long cooldown = (long)JobChangeCooldownDays * world.CurrentDate.Calendar.HoursPerDay;
        if (npc.LastJobChangeTick is { } lastChange && now - lastChange < cooldown) return;

        // Quem já tem emprego repensa o ofício a cada 6 h (escalonado por id), não a cada despertar.
        if (npc.Employer is not null && (now + npc.Id.Value) % EmployedReviewEveryHours != 0) return;

        var rules = world.SkillsFor(basis); // #96: com os ofícios do mundo
        var catalog = world.EconomyCatalog;
        if (catalog.LocationTypeByProfession.Count == 0) return;

        var current = npc.Employer is { } employerId ? world.FindWorkplace(employerId) : null;
        // emprego que não paga não vale nada para quem trabalha: é o que faz o trabalhador sair da oficina falida
        double currentValue = current is null || !LivingWorld.Simulation.Economy.Labor.Payroll.CanPay(world, current, npc.Profession)
            ? 0
            : PersonalValue(npc, rules, catalog, labor, current) * PayPull(world, current);
        // E20 (AD-155): o dono não larga a própria oficina enquanto ela paga: a oficina é dele, não um emprego a trocar
        if (currentValue > 0 && current!.Owner == npc.Id && world.EconomyRules.Venture is { OwnerKeepsShop: true }) return;
        // #148: quem quer dominar o ofício não o larga por um salário melhor enquanto ele paga
        if (currentValue > 0 && LivingWorld.Simulation.Cognition.Aspirations.Aspirations.Wants(world, npc, LivingWorld.Domain.Cognition.Aspirations.AspirationGoal.Mastery)) return;

        Workplace? best = null;
        double bestValue = 0, bestCost = double.NaN;
        // AD-185: no empate de valor (as fazendas iguais do primeiro dia), a oficina mais perto de casa pela rota
        bool nearest = world.StreetsOn && world.StreetRules.NearestJob;
        var from = npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home ? home.Location : npc.CurrentLocation;
        var candidates = labor.In(npc.City);
        for (int i = 0; i < candidates.Length; i++)
        {
            var workplace = candidates[i];
            if (workplace == current || workplace.Employees.Count >= workplace.MaxVacancies) continue;
            if (ProfessionFor(catalog, labor, workplace.LocationType.Id, npc.Profession) is not { } offered) continue;
            if (!LivingWorld.Simulation.Economy.Labor.Payroll.CanTakeOn(world, workplace, offered, npc)) continue;
            // AD-149: a terra cheia não toma mais uma mão que não paga o que come (a mesma regra da contratação)
            if (!LivingWorld.Simulation.Economy.Production.CropSystem.LandNeedsHands(world, workplace)) continue;

            double value = PersonalValue(npc, rules, catalog, labor, workplace) * PayPull(world, workplace);
            if (value > bestValue)
            {
                best = workplace;
                bestValue = value;
                bestCost = double.NaN;
            }
            else if (nearest && value == bestValue && best is not null)
            {
                if (double.IsNaN(bestCost)) bestCost = LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostOf(world, from, best.Location).Cost;
                double cost = LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostOf(world, from, workplace.Location).Cost;
                if (cost < bestCost) { best = workplace; bestCost = cost; }
            }
        }

        if (best is null) return;
        if (current is not null && bestValue <= currentValue * JobSwitchMargin / PeersInTrade(world, npc, best, bestValue, currentValue)) return;

        var profession = ProfessionFor(catalog, labor, best.LocationType.Id, npc.Profession)!.Value;
        if (!world.EconomyRules.Enabled)
        {
            // Sem economia não há emprego a trocar: só o ofício acompanha o que vale mais.
            npc.ChangeTrade(profession, now); // #449: guarda o ofício que deixou e quando
            return;
        }

        if (asks)
        {
            LivingWorld.Simulation.Players.LifeOfferActs.AskJob(world, npc, best, profession, current);
            return;
        }
        MoveToJob(ctx, npc, current, best, profession, now);
    }

    /// <summary>#955: a vaga aceita por quem um jogador conduz: a mesma troca do morador. O motivo, se ela já não está de pé.</summary>
    internal static string? TakeJob(WorldState world, TickContext ctx, Npc npc, long workplace, int profession)
    {
        if (world.FindWorkplace(new WorkplaceId(workplace)) is not { Closed: false } to || to.City != npc.City) return "a oficina já não está lá";
        if (to.Employees.Count >= to.MaxVacancies) return "a vaga já foi preenchida";
        if (!LivingWorld.Simulation.Economy.Labor.Payroll.CanPay(world, to, new ProfessionType(profession))) return "a oficina já não tem como pagar";
        MoveToJob(ctx, npc, npc.Employer is { } id ? world.FindWorkplace(id) : null, to, new ProfessionType(profession), ctx.CurrentTick);
        return null;
    }

    /// <summary>#163: a vontade de trocar pelo ofício dos seus. Só se conta quando pode mudar a escolha.</summary>
    private static double PeersInTrade(WorldState world, Npc npc, Workplace best, double bestValue, double currentValue)
    {
        double weight = BiasMechanic.RulesOf(world).PeerWeight;
        double margin = currentValue * JobSwitchMargin;
        if (weight == 0 || bestValue * (1 + weight) <= margin || bestValue * (1 - weight / 2) > margin) return 1;
        return BiasMechanic.PeerPull(world, npc, best.LocationType, static (world, other, type) => other.Employer is { } e && world.FindWorkplace(e)?.LocationType == type);
    }

    private static void MoveToJob(
        TickContext ctx, Npc npc, Workplace? from, Workplace to, ProfessionType profession, long now)
    {
        if (from is not null)
        {
            // Quem troca de emprego saiu, não foi demitido: o evento de contratação no destino já conta a troca (AD-128).
            from.Fire(npc.Id);
            npc.Fire();
        }

        to.Hire(npc.Id);
        npc.Hire(to.Id);
        npc.ChangeTrade(profession, now); // #449 (AD-348): guarda o ofício que deixou e quando
        npc.MarkJobChange(now);
        ctx.LogEvent(WorldEventKind.Hired, $"{npc.Id.Value}|{to.Id.Value}", sourceSystem: "LaborAllocation");
    }

    /// <summary>#170: a oficina que paga acima da tabela puxa gente, a que paga abaixo a perde.</summary>
    private static double PayPull(WorldState world, Workplace workplace) => LivingWorld.Simulation.Economy.Labor.WageMarket.PmOf(world, workplace) / 1000.0;

    private static double PersonalValue(
        Npc npc, SkillsRules rules, EconomyCatalog catalog, LaborValueIndex labor, Workplace workplace)
    {
        var profession = ProfessionFor(catalog, labor, workplace.LocationType.Id, npc.Profession);
        double skillWeight = profession is { } p && rules.SkillByProfession.TryGetValue(p.Id, out var skillType)
            ? 1.0 + npc.Skills.Get(skillType) / rules.Cap
            : 1.0;
        // o ofício que combina com a pessoa vale mais para ela (AD-136): quem foi empurrado para o que não combina troca quando pode
        double fit = profession is { } offered ? Population.Skills.VocationMechanic.JobValueFit(rules, npc, offered) : 1.0;
        return labor.ValueOf(workplace, npc) * skillWeight * fit;
    }

    /// <summary>Ofício que trabalha num tipo de local: o atual se já mapeia para ele, senão o de menor id que mapeia.</summary>
    private static ProfessionType? ProfessionFor(
        EconomyCatalog catalog, LaborValueIndex labor, int locationTypeId, ProfessionType current)
    {
        if (catalog.LocationTypeByProfession.TryGetValue(current.Id, out var currentType) && currentType == locationTypeId)
            return current;

        return labor.ProfessionAt(locationTypeId) is { } id ? new ProfessionType(id) : null;
    }
}
