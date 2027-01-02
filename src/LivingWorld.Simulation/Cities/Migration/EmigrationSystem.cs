using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Migration;

/// <summary>Quem não tem lugar vai embora (AD-145), <c>Monthly</c>. O adulto jovem solteiro, sem filho e sem gravidez, sem
/// trabalho e sem nenhuma vaga paga na cidade dele, decide partir no mês com a chance de <see cref="EmigrationRules"/> pesada
/// pelo próprio temperamento (abertura e ambição empurram, aversão a risco e laços seguram). Vai para outra cidade do mundo com
/// vaga paga, viajando como a migração de casa (<see cref="RelocationArrivalSystem"/> conclui); sem nenhuma, sai do mundo
/// simulado: deixa o dinheiro com quem fica, a vaga na casa, e não volta. Não é morte: evento <see cref="WorldEventKind.Emigrated"/>.
/// O <see cref="MigrationSystem"/> continua movendo a casa inteira; este move a pessoa que a casa não sustenta.</summary>
[LivingCapability("EMIGRATION", Events = [WorldEventKind.Emigrated], Consumers = ["timeline.emigration"])]
[RunsAfter(typeof(EmploymentSystem))]
public sealed class EmigrationSystem : ISimulationSystem
{
    public const string SystemName = "population-emigration";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.FamilyRules.Pressure?.Emigration is not { } rules) return;
        if (!rules.Enabled || !world.EconomyRules.Enabled || rules.DecisionPerYear <= 0) return;

        var now = world.CurrentDate;
        List<Npc>? leaving = null;
        VacancyIndex? vacancies = null;
        var fears = world.DiseaseRules.Evolution is { FlightPerFear: > 0 } && world.Infections.Count > 0 ? new Dictionary<CityId, double>() : null;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            bool wants = LivingWorld.Simulation.Cognition.Aspirations.Aspirations.Wants(world, npc, LivingWorld.Domain.Cognition.Aspirations.AspirationGoal.Move); // #148
            if (!MayLeave(world, rules, npc, now, wants)) continue;
            if (!wants && LivingWorld.Simulation.Population.Trades.TradeWork.Sustains(world, npc)) continue; // #96: vive da obra ou da pesca daqui
            if (npc.ControllerId is not null) // #923, #955: ir embora é de quem conduz: se há trabalho para ele noutra cidade, é uma proposta
            {
                vacancies ??= VacancyIndex.BuildForTick(world);
                if (EmploymentSystem.WorkplaceThatHires(world, vacancies, npc) is null && DestinationFor(world, npc, vacancies) is { } there)
                    LivingWorld.Simulation.Players.LifeOfferActs.AskEmigrate(world, npc, there);
                continue;
            }
            vacancies ??= VacancyIndex.BuildForTick(world);
            // AD-149: só conta a vaga que o contrataria (ofício dele, folha paga, a encomenda ou a terra pedem a mão); antes
            // qualquer vaga aberta segurava, e a forja de 40 vagas que só contrata pela encomenda segurava todo mundo
            // #148: quem quer viver noutro lugar parte também empregado ou com vaga aqui: para a cidade do mundo que o contrata ou, sem nenhuma, para fora dele
            double fear = FearIn(world, fears, npc.City); // #166: foge da doença temida quem não tem o que o prenda
            if (!wants && fear <= 0 && EmploymentSystem.WorkplaceThatHires(world, vacancies, npc) is not null) continue; // há lugar: a vida está aqui
            double chance = rules.DecisionPerYear / now.Calendar.MonthsPerYear * Drive(world, rules, npc) * (wants ? 1 : 1 - rules.HomeHoldNow * Kept(world, npc))
                * LivingWorld.Simulation.Cognition.Aspirations.Aspirations.Push(world, npc, LivingWorld.Domain.Cognition.Aspirations.AspirationGoal.Move);
            if (fear > 0) chance *= 1 + world.DiseaseRules.Evolution!.FlightPerFear * fear;
            if (ctx.DrawFor("emigration", unchecked(npc.Id.Value * 1_000_003L + ctx.CurrentTick)) >= chance) continue;
            (leaving ??= []).Add(npc);
        }

        if (leaving is null) return;
        foreach (var npc in leaving)
        {
            var destination = DestinationFor(world, npc, vacancies!);
            if (destination is { } city) MoveTo(world, ctx, npc, city);
            else LeaveWorld(world, ctx, npc);
        }
    }

    /// <summary>O medo de doença na cidade, uma conta por cidade no mês; abaixo do ponto em que a casa se fecharia, ninguém foge (0).</summary>
    private static double FearIn(WorldState world, Dictionary<CityId, double>? fears, CityId city)
    {
        if (fears is null) return 0;
        if (fears.TryGetValue(city, out double known)) return known;
        double fear = DiseaseEvolution.CityFear(world, city);
        return fears[city] = fear >= world.DiseaseRules.Evolution!.QuarantineFear ? fear : 0;
    }

    /// <summary>Solteiro sem cônjuge vivo, sem cortejo nem gravidez, na idade de partir, adulto, sem trabalho, e sem ninguém da
    /// casa que dependa dele (filho dele na casa, ou casa sem outro adulto com criança).</summary>
    internal static bool MayLeave(WorldState world, EmigrationRules rules, Npc npc, WorldDate now, bool leavesJob = false)
    {
        if (world.IsHeld(npc.Id) || LivingWorld.Simulation.Population.Family.HouseholdCare.IsDependent(world, npc.Id)) return false; // #165/#151: nem o preso nem quem depende de cuidado
        if (npc.Service is not null || (!leavesJob && world.HasWork(npc)) || npc.CourtingWith is not null || npc.PregnantUntil is not null) return false;
        int age = npc.AgeYears(now);
        if (age < rules.MinAgeYears || age > rules.MaxAgeYears) return false;
        if (world.LifeStageRules.LifeStageOf(age) != LifeStage.Adult) return false;
        if (npc.Spouse is { } spouseId && world.FindNpc(spouseId) is { IsAlive: true }) return false;
        if (npc.Household is not { } homeId || world.FindHousehold(homeId) is not { } home) return true;
        bool otherGrown = false, child = false;
        foreach (var memberId in home.Members)
        {
            if (memberId == npc.Id || world.FindNpc(memberId) is not { IsAlive: true } member) continue;
            if (world.LifeStageRules.LifeStageOf(member.AgeYears(now)) == LifeStage.Child)
            {
                if (member.MotherId == npc.Id || member.FatherId == npc.Id) return false;
                child = true;
            }
            else if (!world.IsHeld(member.Id) && !LivingWorld.Simulation.Population.Family.HouseholdCare.IsDependent(world, member.Id)) otherGrown = true; // o preso e quem depende de cuidado não ficam com a criança
        }
        return otherGrown || !child;
    }

    /// <summary>Vontade de partir (≈ 1 no temperamento médio sem laços): abertura e ambição empurram, aversão a risco segura, e
    /// os laços (pais vivos na cidade, o maior afeto por alguém dela) seguram até <see cref="EmigrationRules.TiesHold"/>.</summary>
    internal static double Drive(WorldState world, EmigrationRules rules, Npc npc)
    {
        var p = npc.Personality;
        double push = (p.Openness + p.Ambition) / 100.0 * (1.5 - p.RiskAversion / 100.0);
        double ties = 0;
        foreach (var parentId in new[] { npc.MotherId, npc.FatherId })
            if (parentId is { } id && world.FindNpc(id) is { IsAlive: true } parent && parent.City == npc.City) ties = 0.5;
        var relations = world.RelationshipsFrom(npc.Id);
        if (relations is not null)
            foreach (var relation in relations)
                ties = Math.Max(ties, relation.Affection / 100.0);
        return push * (1 - rules.TiesHold * Math.Clamp(ties, 0, 1))
            * LivingWorld.Simulation.Cognition.BiasMechanic.DareOf(world, npc)
            * LivingWorld.Simulation.Cognition.BiasMechanic.PeerPull(world, npc, static other => other.Emigrated); // #163: quem viu os seus partirem parte mais
    }

    /// <summary>#1426: quanto a casa da família segura quem ainda não tem trabalho (0 = nada). Nas casas de hoje, onde o filho crescido mora com os pais: a casa existe, não passa aperto, alguém dela
    /// trabalha, e ele é apegado aos seus. Nos outros mundos 0: ali partia mesmo o jovem que a terra não sustentava.</summary>
    internal static double Kept(WorldState world, Npc npc)
    {
        if (!LivingWorld.Simulation.Objects.Groceries.Handles(world, npc) || npc.Household is not { } id || world.FindHousehold(id) is not { Dwelling: not null } home
            || !LivingWorld.Simulation.Crime.Conscience.HasFamily(world, npc) || LivingWorld.Simulation.Crime.CrimeSystem.IsPoor(world, npc)) return 0;
        bool earns = false;
        double bond = npc.Personality.Loyalty;
        foreach (var memberId in home.Members)
        {
            if (memberId == npc.Id || world.FindNpc(memberId) is not { IsAlive: true } member) continue;
            earns |= world.HasWork(member);
            if (world.Relationships.TryGetValue(new RelationshipKey(npc.Id, memberId), out var tie)) bond = Math.Max(bond, tie.Affection);
        }
        return earns ? Math.Clamp(bond / 100.0, 0, 1) : 0;
    }

    /// <summary>A cidade ativa de menor id, que não seja a dele, onde uma oficina do ofício dele o contrataria; só com cidades ligadas.</summary>
    private static CityId? DestinationFor(WorldState world, Npc npc, VacancyIndex vacancies)
    {
        if (!world.CityRules.Enabled) return null;
        foreach (var city in world.ActiveCities().OrderBy(c => c.Id.Value))
            if (city.Id != npc.City && EmploymentSystem.WorkplaceThatHires(world, vacancies, npc, city.Id) is not null) return city.Id;
        return null;
    }

    /// <summary>Parte para outra cidade do mundo: casa própria de um só, levando o dinheiro, e a viagem da migração.</summary>
    internal static void MoveTo(WorldState world, TickContext ctx, Npc npc, CityId destination)
    {
        QuitJob(world, ctx, npc);
        EstateSystem.HandOverShops(world, npc, destination);
        LivingWorld.Simulation.Behavior.Needs.Customs.CallOff(world, npc); // #149: a festa dele não acontece sem ele
        LeaveHome(world, ctx, npc);
        SoloHousehold.Found(world, npc).BeginRelocation(destination);
        npc.SetCurrentAction(ActionType.Travel, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.Emigrated, $"{npc.Id.Value}|{destination.Value}|{npc.City.Value}", sourceSystem: SystemName);
    }

    /// <summary>Sai do mundo simulado: o dinheiro fica com quem ele deixa (um adulto da casa, senão os herdeiros); o caso
    /// que tivesse com alguém acaba; a vaga na casa se fecha. A moeda do mundo não muda.</summary>
    internal static void LeaveWorld(WorldState world, TickContext ctx, Npc npc)
    {
        QuitJob(world, ctx, npc);
        LivingWorld.Simulation.Cognition.Aspirations.Aspirations.OnLeavingWorld(world, ctx, npc); // #148
        LivingWorld.Simulation.Behavior.Needs.Customs.CallOff(world, npc); // #149
        var keeper = Keeper(world, npc);
        EstateSystem.Forfeit(world, ctx, npc, keeper, bundle: npc.Wallet.Amount); // paga o que deve, a oficina passa adiante como na morte e o dinheiro fica com quem ele deixa; sem ninguém, vai com ele
        if (world.TenureOn) LivingWorld.Simulation.Economy.Tenure.TitleEstate.Settle(world, ctx, npc, npc.Id.Value, "partida"); // #171: a casa, a terra e a cota também
        if (npc.Union?.AffairWith is { } lover && world.FindNpc(new NpcId(lover)) is { Union: { } theirs } other && theirs.AffairWith == npc.Id.Value)
            other.SetUnion(theirs with { AffairWith = null });

        LivingWorld.Simulation.Population.Family.ChildCare.HandOver(world, ctx, npc); // #201
        npc.LeaveWorld(world.CurrentDate);
        world.AliveNpcIndex.OnDied(npc);
        world.ForgetHealthOf(npc.Id);
        ctx.LogEvent(WorldEventKind.Emigrated, $"{npc.Id.Value}|fora|{npc.City.Value}", sourceSystem: SystemName);
        if (npc.Household is { } homeId && world.FindHousehold(homeId) is { } home)
        {
            HouseholdHead.Leave(world, home, npc);
            ServiceSystem.AfterLeaving(world, ctx, home, keeper, npc.City);
            HouseholdCleanup.DissolveIfEmpty(world, ctx, home);
        }
    }

    /// <summary>#148: larga o emprego para partir (só quem queria viver noutro lugar tem um), o do posto e o cargo do livro de carreiras.</summary>
    private static void QuitJob(WorldState world, TickContext ctx, Npc npc)
    {
        LivingWorld.Simulation.Careers.CareerWork.Quit(world, ctx, npc);
        if (npc.Employer is not { } job) return;
        world.FindWorkplace(job)?.Fire(npc.Id);
        npc.Fire();
    }

    /// <summary>Com quem fica o dinheiro: o adulto da casa de menor id; sem ninguém, o primeiro herdeiro da ordem do espólio.</summary>
    private static Npc? Keeper(WorldState world, Npc npc)
    {
        if (npc.Household is { } homeId && world.FindHousehold(homeId) is { } home)
            foreach (var memberId in home.Members.OrderBy(id => id.Value))
                if (memberId != npc.Id && world.FindNpc(memberId) is { IsAlive: true, Service: null } member // #192: o criado não fica com o que é do patrão
                    && world.LifeStageRules.LifeStageOf(member.AgeYears(world.CurrentDate)) != LifeStage.Child)
                    return member;
        return EstateSystem.HeirsOf(world, npc).FirstOrDefault();
    }

    private static void LeaveHome(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Household is not { } homeId || world.FindHousehold(homeId) is not { } home) return;
        HouseholdHead.Leave(world, home, npc);
        ServiceSystem.AfterLeaving(world, ctx, home, Keeper(world, npc), npc.City);
        npc.LeaveHousehold(world.CurrentDate);
        HouseholdCleanup.DissolveIfEmpty(world, ctx, home);
    }
}
