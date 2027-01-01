using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Production;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Trades;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Skills;

/// <summary>Aprendizado social e criação (AD-132), uma passada por dia sobre os vivos: treino deliberado, escola, o que a
/// criança aprende com os adultos da casa onde vive, observação e tutoria mestre-&gt;aprendiz, todas escaladas pela aptidão
/// da idade (<see cref="SkillLearningRules.Aptitude"/>: bebê não aprende ofício). A casa ensina até uma fração do que os
/// adultos dela sabem; do marco de aprendiz em diante o jovem ganha um mestre na cidade. Uma vez por mês por pessoa
/// (escalonado por id) a habilidade sem uso e a manual da velhice perdem um pouco, e a criança registra quem a está
/// criando; ao virar adulta, a personalidade recebe o ambiente compartilhado desses cuidadores (<see cref="RearingRules"/>).
/// <c>Midshift</c>, mesma posição de <see cref="SkillPracticeSystem"/> (antes de <see cref="ProductionSystem"/>).</summary>
[LivingCapability("SKILLS", Events = [LivingWorld.Domain.History.WorldEventKind.VocationChosen])]
[RunsAfter(typeof(EmploymentSystem))]
public sealed class SkillTeachingSystem : ISimulationSystem
{
    public const string SystemName = "population-skill-teaching";

    /// <summary>Custo nominal de treino deliberado — nenhum cenário declara um valor pra isso; constante de algoritmo mínima
    /// (mesmo espírito de <c>NonNeedBaselineUtility</c> em <see cref="BehaviorDecisionSystem"/>).</summary>
    private const long DeliberateTrainingCost = 1;

    /// <summary>Menor distância de habilidade (fração do teto) para alguém virar mestre de outro.</summary>
    private const double MentorMinGapOfCap = 0.15;

    private readonly SkillsRules _basis;
    private SkillsRules _rules; // #96: a base com os ofícios do mundo do tick em curso
    private readonly LifeStageRules _lifeStageRules;
    private readonly RearingRules _rearing;
    private SkillType[] _workSkills;
    private readonly List<Personality> _caregivers = [];
    private readonly List<Npc> _caregiverNpcs = [];

    /// <summary>Ganhos do dia da pessoa em processamento, aplicados numa única troca de <see cref="Npc.Skills"/>.</summary>
    private readonly List<(SkillType, double)> _pending = [];

    /// <summary>Mestres que já ensinaram hoje: o ensino treina uma vez por dia, não uma vez por aprendiz.</summary>
    private readonly HashSet<long> _taughtToday = [];
    private readonly Dictionary<LivingWorld.Domain.Geography.CellCoord, Npc?[]> _workersByCell = [];

    // #153: os vetores e índices do dia, reaproveitados no seguinte (a passada é serial e nada deles sai do sistema)
    private readonly Stack<Npc?[]> _spareWorkers = [];
    private readonly Dictionary<(WorkplaceId, int), Npc> _bestPerWorkplace = [];
    private readonly Dictionary<(CityId, int), Npc> _bestPerCity = [];

    public SkillTeachingSystem(SkillsRules rules, LifeStageRules lifeStageRules, RearingRules? rearing = null)
    {
        _basis = _rules = rules;
        _lifeStageRules = lifeStageRules;
        _rearing = rearing ?? RearingRules.Default;
        _workSkills = rules.WorkSkills();
    }

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Midshift;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (!_basis.Enabled) return; // flag de teste desliga o sistema
        var trades = world.TradesOf(_basis); // #96, #208: os ofícios que só este mundo tem
        if (!ReferenceEquals(trades, _rules)) (_rules, _workSkills) = (trades, trades.WorkSkills());

        var living = world.AliveNpcIndex.Alive; // vivos em ordem de id; aqui ninguém nasce nem morre
        var calendar = world.CurrentDate.Calendar;
        long day = ctx.CurrentTick / calendar.HoursPerDay;
        AssignMentors(world, living);
        AssignApprenticeMasters(world, living);
        _taughtToday.Clear();
        foreach (var spare in _workersByCell.Values) _spareWorkers.Push(spare);
        _workersByCell.Clear();

        var learning = _rules.Learning;
        var personality = world.NeedsRules.Psyche.PersonalityOrDefault;
        int tradeAge = world.PopulationRules.TradeAge;
        double choiceAge = Math.Max(learning.ApprenticeAgeYears, tradeAge); // #532 (AD-375): a escolha do ofício nunca antes da idade de ofício do período
        for (int i = 0; i < living.Count; i++)
        {
            var npc = living[i];
            if (!npc.IsAlive) continue; // o índice só sabe da morte registrada no mundo
            double age = (double)(world.CurrentDate.TotalHours - npc.BirthDate.TotalHours) / calendar.HoursPerYear;
            var stage = _lifeStageRules.LifeStageOf((int)age);
            if (stage == LifeStage.Child && _rearing.Enabled && world.BrainRules is { LearnFromCaregivers: true })
                FamilyLessons += ObserveFamily(world, npc);
            if (stage == LifeStage.Child && _rearing.Enabled && Due(day, npc, _rearing.SampleEveryDays))
                SampleRearing(world, npc);
            else if (stage != LifeStage.Child && npc.Rearing is { } record)
            {
                LivingWorld.Simulation.Cognition.PersonalityMechanic.GrowUp(world, npc, _rearing, record, ctx.CurrentTick);
                LivingWorld.Simulation.Population.Naming.Honor.OnChildRaised(world, npc, ctx.CurrentTick); // AD-186: criou um filho
            }

            var vocation = _rules.Vocation;
            if (vocation.Enabled)
            {
                // gosto por ofício cedo na vida (ainda com os pais por perto) e escolha do ofício na juventude (AD-136)
                // #532 (AD-375): quem ainda está abaixo da idade de ofício é jovem (escolhe depois) mesmo que a fase da vida já seja adulta
                bool youth = stage == LifeStage.Child || age < tradeAge;
                if (npc.Vocation is null && Due(day, npc, learning.MaintenanceEveryDays))
                    npc.SetVocation(VocationMechanic.NewTaste(world, ctx, npc, vocation, chosen: !youth));
                if (age >= choiceAge && (stage == LifeStage.Child ? npc.Vocation is not { Chosen: true } : npc.Vocation is { Chosen: false }))
                    VocationMechanic.Choose(world, ctx, npc, _rules, _lifeStageRules);
            }

            LivingWorld.Simulation.Cognition.PersonalityMechanic.Mature(world, npc, age, personality);
            double aptitude = learning.Aptitude(age) * PersonalityRules.Lean(personality.ConscientiousLearning, npc.Personality.Conscientiousness); // #150
            if (aptitude > 0)
            {
                if (stage == LifeStage.Adult) GainFromDeliberateTraining(world, npc, aptitude);
                if (stage == LifeStage.Child)
                {
                    GainFromSchool(npc, aptitude);
                    GainFromHousehold(world, npc, aptitude);
                }
                else if (npc.Service is not null && world.FamilyRules.Kin is { ServiceTeaches: true })
                    GainFromHousehold(world, npc, aptitude); // #173: quem serve aprende o que a casa sabe
                GainFromObservation(world, npc, aptitude);
                GainFromTutoring(world, npc, aptitude);
            }
            if (stage != LifeStage.Child && Due(day, npc, learning.MaintenanceEveryDays))
            {
                Maintain(npc, age, calendar.DaysPerMonth * calendar.MonthsPerYear);
                // AD-186: quem exerce o ofício e chegou à mestria ganha nome (uma vez)
                if (npc.Employer is not null && _rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var craft))
                    LivingWorld.Simulation.Population.Naming.Honor.OnMastery(world, npc, npc.Skills.Get(craft), _rules.Cap, ctx.CurrentTick);
            }
            npc.GainSkills(_pending, _rules.Cap);
            _pending.Clear();
        }
    }

    private static bool Due(long day, Npc npc, int everyDays) => (day + npc.Id.Value) % everyDays == 0;

    private LifeStage StageOf(WorldState world, Npc npc) => _lifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));

    private bool IsCaregiverAge(WorldState world, Npc npc) => StageOf(world, npc) is LifeStage.Adult or LifeStage.Elder;

    /// <summary>Em cada oficina, o empregado mais habilidoso na própria profissão vira mestre dos colegas adultos da mesma
    /// profissão que estão ao menos <see cref="MentorMinGapOfCap"/> do teto abaixo dele e ainda sem mestre. Escolha
    /// determinística: maior habilidade, desempate pelo menor Id.</summary>
    private void AssignMentors(WorldState world, IReadOnlyList<Npc> living)
    {
        Dictionary<(WorkplaceId, int), Npc>? masters = null;
        foreach (var npc in living)
        {
            if (!npc.IsAlive || npc.Employer is not { } employer || npc.Mentor is not null) continue;
            if (!_rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var skill)) continue;
            if (StageOf(world, npc) != LifeStage.Adult) continue;
            masters ??= BestPerWorkplace(world, living);
            if (Better(masters, employer, npc.Profession.Id, skill, npc) is not { } master)
            {
                // #96: quem juntou outra habilidade ao ofício ainda aprende o de origem com quem é melhor nele
                int root = TradeWork.RootOf(world, npc.Profession.Id);
                if (root == npc.Profession.Id || !_rules.SkillByProfession.TryGetValue(root, out var source)
                    || Better(masters, employer, root, source, npc) is not { } elder || elder.Profession.Id != root) continue;
                master = elder;
            }
            npc.AssignMentor(master.Id);
        }
    }

    private Npc? Better(Dictionary<(WorkplaceId, int), Npc> masters, WorkplaceId employer, int profession, SkillType skill, Npc npc) =>
        masters.TryGetValue((employer, profession), out var master) && master.Id != npc.Id
            && master.Skills.Get(skill) - npc.Skills.Get(skill) >= MentorMinGapOfCap * _rules.Cap ? master : null;

    private Dictionary<(WorkplaceId, int), Npc> BestPerWorkplace(WorldState world, IReadOnlyList<Npc> living)
    {
        var best = _bestPerWorkplace;
        best.Clear();
        foreach (var npc in living)
        {
            if (!npc.IsAlive || npc.Employer is not { } employer) continue;
            if (!_rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var skill)) continue;
            if (StageOf(world, npc) != LifeStage.Adult) continue;
            Offer(best, (employer, npc.Profession.Id), npc, skill);
            if (SourceOf(world, npc) is { } source) Offer(best, (employer, TradeWork.RootOf(world, npc.Profession.Id)), npc, source); // #96: e é mestre do ofício de que o dele nasceu
        }
        return best;
    }

    /// <summary>Do marco de aprendiz (<see cref="SkillLearningRules.ApprenticeAgeYears"/>) até virar adulto, o jovem sem
    /// mestre vai aprender o ofício que mais sabe (o que trouxe de casa; sem nada, o da própria profissão) com o adulto
    /// empregado mais habilidoso nele na própria cidade, se este estiver ao menos <see cref="MentorMinGapOfCap"/> do teto
    /// acima. O índice por (cidade, habilidade) só é montado no dia em que há aprendiz sem mestre.</summary>
    private void AssignApprenticeMasters(WorldState world, IReadOnlyList<Npc> living)
    {
        Dictionary<(CityId, int), Npc>? masters = null;
        foreach (var youth in living)
        {
            if (!youth.IsAlive || youth.Mentor is not null || StageOf(world, youth) != LifeStage.Child) continue;
            if (youth.AgeYears(world.CurrentDate) < _rules.Learning.ApprenticeAgeYears) continue;
            if (Inclination(youth) is not { } skill) continue;
            masters ??= BestPerCity(world, living);
            if (!masters.TryGetValue((youth.City, skill.Id), out var master)) continue;
            if (master.Skills.Get(skill) - youth.Skills.Get(skill) < MentorMinGapOfCap * _rules.Cap) continue;
            youth.AssignMentor(master.Id);
        }
    }

    private SkillType? Inclination(Npc youth)
    {
        // quem já escolheu o ofício (AD-136) aprende o dele; antes da escolha, o que mais sabe
        if (youth.Vocation is { Chosen: true } && _rules.SkillByProfession.TryGetValue(youth.Profession.Id, out var chosen))
            return chosen;
        SkillType? best = null;
        double bestLevel = 0;
        foreach (var skill in _workSkills)
        {
            double level = youth.Skills.Get(skill);
            if (level > bestLevel) (best, bestLevel) = (skill, level);
        }
        if (best is not null) return best;
        return _rules.SkillByProfession.TryGetValue(youth.Profession.Id, out var own) ? own : null;
    }

    private Dictionary<(CityId, int), Npc> BestPerCity(WorldState world, IReadOnlyList<Npc> living)
    {
        var best = _bestPerCity;
        best.Clear();
        foreach (var npc in living)
        {
            if (!npc.IsAlive || npc.Employer is null || StageOf(world, npc) != LifeStage.Adult) continue;
            if (!_rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var skill)) continue;
            Offer(best, (npc.City, skill.Id), npc, skill);
            if (SourceOf(world, npc) is { } source) Offer(best, (npc.City, source.Id), npc, source);
        }
        return best;
    }

    /// <summary>O melhor de cada chave; a lista vem em ordem de id, então no empate fica o de menor id.</summary>
    private static void Offer<TKey>(Dictionary<TKey, Npc> best, TKey key, Npc npc, SkillType skill) where TKey : notnull
    {
        if (!best.TryGetValue(key, out var current) || npc.Skills.Get(skill) > current.Skills.Get(skill)) best[key] = npc;
    }

    /// <summary>#96: a habilidade do ofício de que o de <paramref name="npc"/> nasceu; nula se ele não exerce um ofício nascido de outro.</summary>
    private SkillType? SourceOf(WorldState world, Npc npc) =>
        TradeWork.RootOf(world, npc.Profession.Id) is var root && root != npc.Profession.Id && _rules.SkillByProfession.TryGetValue(root, out var source) ? source : null;

    /// <summary>O que <paramref name="master"/> ensina a este aprendiz, ou a quem o vê trabalhar: a habilidade do ofício dele. #96: se o ofício dele nasceu de outro, a nova é para quem já a
    /// exerce ou a escolheu; os demais aprendem com ele o ofício de origem.</summary>
    private SkillType? TaughtBy(WorldState world, Npc master, Npc apprentice)
    {
        if (!_rules.SkillByProfession.TryGetValue(master.Profession.Id, out var own)) return null;
        if (apprentice.Profession == master.Profession || SourceOf(world, master) is not { } source) return own;
        return !TradeWork.Practises(world, apprentice, TradeWork.RootOf(world, master.Profession.Id)) && Inclination(apprentice) == own ? own : source;
    }

    /// <summary>Adulto dedica tempo livre (Idle) e dinheiro (pago ao Treasury do próprio empregador, sem cunhar nem destruir
    /// dinheiro) pra treinar a habilidade da própria profissão. Sem saldo, sem emprego ou sem profissão mapeada — sem-op.</summary>
    private void GainFromDeliberateTraining(WorldState world, Npc npc, double aptitude)
    {
        if (npc.CurrentAction != ActionType.Idle || LivingWorld.Simulation.Cognition.Aspirations.Aspirations.Wants(world, npc, LivingWorld.Domain.Cognition.Aspirations.AspirationGoal.Savings)) return; // #148: quem junta não gasta com isto
        if (!_rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var skillType)) return;
        if (npc.Employer is not { } employerId) return;
        if (world.FindWorkplace(employerId) is not { } workplace) return;
        double patience = LivingWorld.Simulation.Cognition.BiasMechanic.PatienceOf(world, npc); // #163: treinar é pagar hoje para saber depois
        if (patience < 1 && world.Rng.DrawFor("patience-training", unchecked(npc.Id.Value * 1_000_003L + world.CurrentDate.TotalHours)) >= patience) return;
        // #150: o ambicioso paga mais treino, o acomodado menos (em média, uma lição)
        double ambition = PersonalityRules.Lean(world.NeedsRules.Psyche.PersonalityOrDefault.AmbitiousTraining, npc.Personality.Ambition);
        int lessons = ambition == 1 ? 1 : (int)(ambition + world.Rng.DrawFor("ambition-training", unchecked(npc.Id.Value * 1_000_003L + world.CurrentDate.TotalHours)));
        if (lessons == 0 || !npc.TryDebitWallet(new Money(DeliberateTrainingCost * lessons)).IsSuccess) return;
        workplace.CreditTreasury(new Money(DeliberateTrainingCost * lessons));
        world.PurchaseTally.Training += lessons;

        double gain = _rules.Gain(npc.Skills.Get(skillType), SkillGainSource.DeliberateTraining, npc.RateGene.Value) * aptitude * lessons;
        _pending.Add((skillType, gain * _rules.LearnRateOf(skillType)));
    }

    /// <summary>Criança com profissão mapeada ganha pela escola, taxa de <see cref="SkillGainSource.School"/> — sem prédio
    /// nem vaga (o cenário que não tem escola declara taxa 0).</summary>
    private void GainFromSchool(Npc npc, double aptitude)
    {
        // sem ofício ainda (AD-136), a escola ensina aquilo para que a criança pende
        SkillType? target = _rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var own) ? own : Inclination(npc);
        if (target is not { } skillType) return;
        double gain = _rules.Gain(npc.Skills.Get(skillType), SkillGainSource.School, npc.RateGene.Value) * aptitude;
        if (gain > 0) _pending.Add((skillType, gain * _rules.LearnRateOf(skillType)));
    }

    /// <summary>A criança aprende o que os adultos da casa onde vive sabem (pais biológicos, adotivos, avós, tios, quem a
    /// acolheu), taxa de <see cref="SkillGainSource.Parental"/>: para cada ofício, com quem mais sabe dele na casa, até
    /// <see cref="SkillLearningRules.HouseholdCeilingFraction"/> do que essa pessoa sabe. Morar junto é o requisito; o
    /// tempo de convívio é o número de dias em que isso acontece.</summary>
    private void GainFromHousehold(WorldState world, Npc child, double aptitude)
    {
        if (child.Household is not { } householdId || world.FindHousehold(householdId) is not { } home) return;
        double grandparent = HouseholdCare.TeachingGain(world, home, child.Id); // #151: o avô que largou o ofício ensina em casa
        foreach (var skill in _workSkills)
        {
            double teacher = 0;
            for (int m = 0; m < home.Members.Count; m++) // por índice (#153): o foreach pela interface encaixotava um enumerador por ofício e criança
            {
                var memberId = home.Members[m];
                if (memberId == child.Id || world.FindNpc(memberId) is not { IsAlive: true } adult) continue;
                double level = adult.Skills.Get(skill);
                if (level > teacher && IsCaregiverAge(world, adult)) teacher = level;
            }
            double ceiling = teacher * _rules.Learning.HouseholdCeilingFraction;
            if (ceiling <= child.Skills.Get(skill)) continue;
            double rate = _rules.BaseRateBySource.GetValueOrDefault(SkillGainSource.Parental);
            double gain = SkillCurve.Gain(child.Skills.Get(skill), ceiling, rate) * child.RateGene.Value * aptitude * grandparent;
            if (gain > 0) _pending.Add((skill, gain * _rules.LearnRateOf(skill)));
        }
    }

    /// <summary>Quem está na mesma célula de alguém trabalhando (que não seja o próprio mestre) ganha a habilidade que o
    /// observado pratica, taxa de <see cref="SkillGainSource.Observation"/>, até o que o observado sabe; no máximo um
    /// observado por dia, o de menor Id.</summary>
    private void GainFromObservation(WorldState world, Npc observer, double aptitude)
    {
        Npc? observed = null;
        foreach (var other in WorkersAt(world, observer.CurrentLocation))
        {
            if (other is null) break;
            if (other.Id == observer.Id || other.Id == observer.Mentor) continue;
            observed = other;
            break;
        }

        if (observed is null) return;
        if (TaughtBy(world, observed, observer) is not { } skillType) return; // #96: a mesma habilidade que ele lhe ensinaria como mestre

        // Vendo, só se aprende o que o outro sabe: a curva tem teto na habilidade do observado.
        double known = Math.Min(observed.Skills.Get(skillType), _rules.Cap);
        if (observer.Skills.Get(skillType) >= known) return;
        double rate = _rules.BaseRateBySource.GetValueOrDefault(SkillGainSource.Observation);
        double gain = SkillCurve.Gain(observer.Skills.Get(skillType), known, rate) * observer.RateGene.Value * aptitude;
        if (gain > 0) _pending.Add((skillType, gain * _rules.LearnRateOf(skillType)));
    }

    /// <summary>AD-151: os três trabalhando de menor Id em cada célula, calculados uma vez por passada (a varredura da célula por
    /// observador era quadrática: com a vila toda na fazenda, 2× o custo do sistema). Ninguém muda de lugar nem de ação dentro da
    /// passada, então a escolha é a mesma: o primeiro que não é o próprio observador nem o mestre dele.</summary>
    private Npc?[] WorkersAt(WorldState world, LivingWorld.Domain.Geography.CellCoord cell)
    {
        if (_workersByCell.TryGetValue(cell, out var known)) return known;
        var lowest = _spareWorkers.Count > 0 ? _spareWorkers.Pop() : new Npc?[3];
        Array.Clear(lowest);
        foreach (var other in world.AliveNpcIndex.At(cell))
        {
            if (other.CurrentAction != ActionType.Work) continue;
            for (int k = 0; k < lowest.Length; k++)
            {
                if (lowest[k] is { } held && held.Id.Value <= other.Id.Value) continue;
                for (int j = lowest.Length - 1; j > k; j--) lowest[j] = lowest[j - 1];
                lowest[k] = other;
                break;
            }
        }
        _workersByCell[cell] = lowest;
        return lowest;
    }

    /// <summary>Aprendiz (<see cref="Npc.Mentor"/>) ganha a habilidade que o mestre pratica; mestre melhor (no ofício e no
    /// ensino) ensina mais. Mestre morto: o vínculo se encerra sem ganho. Alcançou o mestre: formado.</summary>
    private void GainFromTutoring(WorldState world, Npc apprentice, double aptitude)
    {
        if (apprentice.Mentor is not { } mentorId) return;

        var master = world.FindNpc(mentorId);
        if (master is not { IsAlive: true })
        {
            apprentice.ClearMentor();
            return;
        }

        if (TaughtBy(world, master, apprentice) is not { } skillType) return;

        double masterSkill = Math.Min(master.Skills.Get(skillType), _rules.Cap);
        if (apprentice.Skills.Get(skillType) >= masterSkill)
        {
            apprentice.ClearMentor(); // alcançou o mestre: formado
            return;
        }

        double masterTeaching = master.Skills.Get(_rules.TeachingSkill);
        double masterFactor = (masterSkill / _rules.Cap) * (1.0 + masterTeaching / _rules.Cap)
            * LivingWorld.Simulation.Organizations.OrganizationMechanic.TeachingFactor(world, master); // #786: a guilda obriga o mestre a ensinar

        double baseGain = _rules.Gain(apprentice.Skills.Get(skillType), SkillGainSource.Tutoring, apprentice.RateGene.Value);
        _pending.Add((skillType, baseGain * masterFactor * aptitude * _rules.LearnRateOf(skillType)));

        // Ensinar também treina o ensino: o mestre ganha em TeachingSkill pela taxa de prática, uma vez por dia de ensino.
        if (!_taughtToday.Add(master.Id.Value)) return;
        double teachGain = _rules.Gain(masterTeaching, SkillGainSource.Practice, master.RateGene.Value);
        master.GainSkill(_rules.TeachingSkill, teachGain, _rules.Cap);
    }

    /// <summary>Um período de manutenção (<see cref="SkillLearningRules.MaintenanceEveryDays"/> dias): o ofício que a pessoa
    /// exerce (empregada na profissão que o pratica) não cai por desuso; os outros caem; a habilidade manual cai também com
    /// a velhice.</summary>
    private void Maintain(Npc npc, double age, int daysPerYear)
    {
        var learning = _rules.Learning;
        SkillType? practiced = npc.Employer is not null && _rules.SkillByProfession.TryGetValue(npc.Profession.Id, out var own)
            ? own
            : null;
        foreach (var skill in _workSkills)
        {
            double level = npc.Skills.Get(skill);
            if (level <= 0) continue;
            double loss = level * learning.LossFraction(
                age, _rules.Keeps(practiced, skill), _rules.IsPhysical(skill), learning.MaintenanceEveryDays, daysPerYear);
            if (loss > 0) _pending.Add((skill, -loss));
        }
    }

    // Sonda por instância para o sandbox. O contador nunca participa da decisão.
    internal long FamilyLessons { get; private set; }

    /// <summary>#1546. Uma expectativa inicial apenas para a atividade presenciada em casa.
    /// A soma inteira independe da ordem dos cuidadores. Experiências anteriores prevalecem.</summary>
    internal int ObserveFamily(WorldState world, Npc child)
    {
        if (child.CurrentAction == ActionType.Sleep || child.Household is not { } id
            || world.FindHousehold(id) is not { } home || child.CurrentLocation != home.Location) return 0;
        Span<long> sums = stackalloc long[BrainState.Actions];
        Span<int> counts = stackalloc int[BrainState.Actions];
        sums.Clear();
        counts.Clear();
        var family = home.Members;
        for (int i = 0; i < family.Count; i++)
        {
            var adult = world.FindNpc(family[i]);
            if (adult is not { IsAlive: true, Brain: { } source, CurrentAction: { } action }
                || adult.CurrentLocation != child.CurrentLocation || adult == child
                || adult.Household != child.Household
                || !IsCaregiverAge(world, adult)) continue;
            int a = (int)action;
            if (source.ActionMeans[a] == BrainState.Unknown) continue;
            sums[a] += source.ActionMeans[a];
            counts[a]++;
        }

        int learned = 0;
        for (int a = 0; a < counts.Length; a++)
        {
            if (counts[a] == 0 || child.Brain?.ActionMeans[a] is not (null or BrainState.Unknown)) continue;
            short estimate = (short)Math.Round((double)sums[a] / counts[a], MidpointRounding.AwayFromZero);
            if (estimate == BrainState.Unknown) continue;
            if (child.Brain is null) child.SetBrain(BrainState.Neutral());
            child.Brain!.ActionMeans[a] = estimate;
            learned++;
        }

        if (learned > 0) child.TouchBrain();
        return learned;
    }

    /// <summary>Uma amostra da criação: os adultos e idosos vivos da casa onde a criança mora hoje, em ordem de id.</summary>
    private void SampleRearing(WorldState world, Npc child)
    {
        if (child.Household is not { } householdId || world.FindHousehold(householdId) is not { } home) return;
        _caregivers.Clear();
        _caregiverNpcs.Clear();
        int biological = 0;
        foreach (var memberId in home.Members.OrderBy(m => m.Value))
        {
            if (memberId == child.Id || world.FindNpc(memberId) is not { IsAlive: true } adult) continue;
            if (!IsCaregiverAge(world, adult)) continue;
            _caregivers.Add(adult.Nature); // #150: a deriva dos pais não vira herança
            _caregiverNpcs.Add(adult);
            if (memberId == child.MotherId || memberId == child.FatherId) biological++;
        }
        if (_caregivers.Count == 0) return;
        child.SetRearing((child.Rearing ?? RearingRecord.Empty).Add(_caregivers, biological));
        // AD-142: o que a criança aprende a valorizar puxa para o que os cuidadores valorizam
        if (world.BrainRules is { Enabled: true } brainRules)
            LivingWorld.Simulation.Cognition.BrainMechanic.Rear(brainRules, child, _caregiverNpcs, world);
    }
}
