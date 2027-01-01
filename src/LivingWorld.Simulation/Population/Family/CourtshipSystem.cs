using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Body;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Family;

/// <summary>Score de atração, gates de elegibilidade e cortejo agendado.</summary>
[LivingCapability("RELATIONSHIPS", Events = [WorldEventKind.EngagementStrained])]
public sealed class CourtshipSystem : ISimulationSystem
{
    private static readonly AttractionFactor[] AttractionFactors = Enum.GetValues<AttractionFactor>();
    private static readonly RelationshipAxis[] RelationshipAxes = Enum.GetValues<RelationshipAxis>();
    public const string SystemName = "population-courtship";

    /// <summary>Escala compartilhada de normalização para eixos <c>[0,100]</c> (Health,
    /// Relationship, Skills no cap default do cenário).</summary>
    private const double HundredScale = 100.0;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    /// <summary>Ascendência por pessoa, só durante um tick (derivada): o tabu de parentesco a consulta para cada par.</summary>
    private readonly Dictionary<long, HashSet<long>> _lineage = [];

    /// <summary>Terra e casas vagas, dote e vontade já contados nesta rodada (AD-158, #192): nada casa durante o <see cref="Tick"/>,
    /// só no fim do namoro.</summary>
    private readonly MarriageRound _round = new();

    public void Tick(WorldState world, TickContext ctx)
    {
        var familyRules = world.FamilyRules;
        var populationRules = world.PopulationRules;
        var lifeStageRules = world.LifeStageRules;
        var now = world.CurrentDate;
        Dictionary<NpcId, HashSet<NpcId>>? acquaintances = null;
        _lineage.Clear();
        _round.Clear();

        foreach (var seeker in world.Npcs
                     .Where(n => IsSeekerEligible(n, world, lifeStageRules, now))
                     .OrderBy(n => n.Id.Value))
        {
            // OrderBy materializa o filtro inicial; um pretendente anterior pode ter escolhido este NPC.
            if (!IsSeekerEligible(seeker, world, lifeStageRules, now)) continue;
            acquaintances ??= IndexAcquaintances(world);
            var candidates = CollectCandidates(world, seeker.Id, lifeStageRules, now, acquaintances);
            if (candidates.Count == 0)
                continue;

            if (familyRules.NeutralDriftEnabled)
            {
                TryNeutralDriftPairing(world, ctx, seeker, candidates, populationRules, now, familyRules, _lineage);
                continue;
            }

            var best = PickBestByAttraction(world, seeker, candidates, familyRules, populationRules, now, _lineage, _round);
            if (best is null)
                continue;

            TryStartOrReject(world, ctx, seeker, best, populationRules, now, familyRules, _lineage, _round);
        }

        AskDriven(world, acquaintances);
    }

    /// <summary>#955: a corte a quem um jogador conduz é uma proposta: de quem mais o quer entre os livres que sabem dele, pela régua de qualquer corte.</summary>
    private static void AskDriven(WorldState world, Dictionary<NpcId, HashSet<NpcId>>? acquaintances)
    {
        MarriageRound? round = null; // terra, casas vagas e vontade contadas uma vez para todos os pretendentes (#192)
        foreach (var driven in LivingWorld.Simulation.Players.LifeOfferActs.DrivenOf(world))
        {
            if (!IsAdult(driven, world.LifeStageRules, world.CurrentDate) || !MayCourt(driven, world, world.CurrentDate)) continue;
            acquaintances ??= IndexAcquaintances(world);
            Npc? best = null;
            double most = 0;
            foreach (var suitor in CollectCandidates(world, driven.Id, world.LifeStageRules, world.CurrentDate, acquaintances))
                if (Wish(world, suitor, driven, round ??= new()) is var (want, no) && no is null && want > most) (best, most) = (suitor, want);
            if (best is not null) LivingWorld.Simulation.Players.LifeOfferActs.AskCourtship(world, driven, best);
        }
    }

    /// <summary>#955: quanto <paramref name="who"/> quer <paramref name="other"/> e, se não aceita namorar, por quê (a régua de <see cref="TryStartOrReject"/>, só o lado dele).</summary>
    internal static (double Want, CourtshipRejectionReason? No) Wish(WorldState world, Npc who, Npc other, MarriageRound? round = null)
    {
        var now = world.CurrentDate;
        var lineage = new Dictionary<long, HashSet<long>>();
        if (Reject(world, who, other, now, world.PopulationRules, lineage) is { } veto) return (0, veto);
        double want = Preference(who, other, world.Relationships.GetValueOrDefault(new RelationshipKey(who.Id, other.Id)), world.FamilyRules, world.PopulationRules, now)
            * RegardSignal(world, other, now.TotalHours) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, who, other); // #1226
        double threshold = ThresholdOf(world, who);
        if (want < threshold) return (want, CourtshipRejectionReason.SemAfinidade);
        if (world.FamilyRules.Names.NameSignalOnAcceptance) want *= NameSignal(world, who, other, world.FamilyRules, lineage);
        if (want < threshold) return (want, CourtshipRejectionReason.MesmoNome);
        if (want * HouseholdMeans.MarriageReadiness(world, who, other, round) >= threshold) return (want, null);
        return (want, world.FamilyRules.Marriage is not null && MarriageMeans.CanSetUp(world, who, other, round) && MarriageMeans.Willingness(world, who, round) < 1
            ? CourtshipRejectionReason.NaoQuerCasar : CourtshipRejectionReason.SemMeios);
    }

    /// <summary>#955: o namoro aceito por quem um jogador conduz (ou pedido por ele): começa como qualquer outro. O motivo, se já não pode.</summary>
    internal static string? Begin(WorldState world, TickContext ctx, Npc driven, Npc other)
    {
        foreach (var person in new[] { driven, other })
            if (!person.IsAlive || !IsAdult(person, world.LifeStageRules, world.CurrentDate) || !MayCourt(person, world, world.CurrentDate))
                return "um dos dois já não está livre para namorar";
        if (Reject(world, driven, other, world.CurrentDate, world.PopulationRules, []) is { } veto)
            return veto == CourtshipRejectionReason.Incesto ? "vocês são parentes próximos demais" : "a idade não permite";
        StartCourtship(world, ctx, driven, other, world.FamilyRules);
        return null;
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        var parts = evt.Payload!.Split('|');
        var idA = new NpcId(long.Parse(parts[0]));
        var idB = new NpcId(long.Parse(parts[1]));

        var a = world.FindNpc(idA);
        var b = world.FindNpc(idB);
        if (a is null || b is null)
        {
            a?.EndCourtship();
            b?.EndCourtship();
            return;
        }

        // #955: a espera de um namoro que a resposta do jogador já encerrou: não mexe no namoro novo de ninguém
        if (parts.Length > 2 && a.CourtingWith != b.Id && b.CourtingWith != a.Id) return;

        if (!(a.IsAlive || a.IsAway) || !(b.IsAlive || b.IsAway)) // #691: quem está fora do mundo não morreu: a espera por ele é logo abaixo
        {
            if (a.IsAlive) a.EndCourtship();
            if (b.IsAlive) b.EndCourtship();
            return;
        }

        if (a.CourtingWith != b.Id || b.CourtingWith != a.Id)
        {
            a.EndCourtship();
            b.EndCourtship();
            return;
        }

        if (!IsSingle(a, world) || !IsSingle(b, world))
        {
            a.EndCourtship();
            b.EndCourtship();
            return;
        }

        // #923, #955: casar é de quem conduz: ele recebe a proposta, e o casamento espera a resposta dele ou que ele solte o corpo. Quem ninguém conduz desiste
        // quando a paciência dele acaba (#1186, <see cref="EngagementPatience"/>), contada só enquanto há um lado livre esperando; é ela que dá o prazo da proposta
        // #691: quem deixou este universo, ou saiu do jogo, não casa à distância: quem ficou, conduzido ou não, espera por ele com a mesma paciência
        if (a.ControllerId is not null || b.ControllerId is not null || a.IsAway || b.IsAway)
        {
            int waited = parts.Length > 2 ? int.Parse(parts[2], System.Globalization.CultureInfo.InvariantCulture) : 0;
            var waiting = a.IsAway || b.IsAway ? (!a.IsAway ? a : !b.IsAway ? b : null) : a.ControllerId is null ? a : b.ControllerId is null ? b : null;
            var patience = PatienceOf(world);
            long next = patience.Enabled ? (long)patience.ReviewDays * world.Calendar.HoursPerDay : world.Calendar.HoursPerMonth;
            long until;
            if (a.IsAway) EngagementPatience.Pause(a); // o relógio de quem está fora não anda
            if (b.IsAway) EngagementPatience.Pause(b);
            if (waiting is null)
            {
                EngagementPatience.Pause(a);
                EngagementPatience.Pause(b);
                until = ctx.CurrentTick + (long)Math.Min(PatienceMonths(world, a, b), PatienceMonths(world, b, a)) * world.Calendar.HoursPerMonth;
            }
            else
            {
                var driven = waiting == a ? b : a;
                bool over = patience.Enabled ? EngagementPatience.Review(world, ctx, patience, waiting, driven, waited * world.Calendar.DaysPerMonth)
                    : waited >= PatienceMonths(world, waiting, driven);
                if (over)
                {
                    LivingWorld.Simulation.Players.LifeOfferActs.MarriageLapsed(world, ctx, driven, waiting);
                    if (!patience.Enabled) GiveUp(world, ctx, driven, waiting);
                    a.EndCourtship();
                    b.EndCourtship();
                    return;
                }
                until = patience.Enabled ? EngagementPatience.EndOf(world, patience, waiting, driven)
                    : ctx.CurrentTick + (PatienceMonths(world, waiting, driven) - waited) * (long)world.Calendar.HoursPerMonth;
            }
            // o terceiro campo conta os meses de quem espera calado e marca o evento como espera; com a paciência, o tempo fica em quem espera
            ctx.ScheduleEvent(ctx.CurrentTick + next, Name, FormattableString.Invariant($"{parts[0]}|{parts[1]}|{(waiting is null || patience.Enabled ? waited : waited + 1)}")
                + (parts.Length > 3 ? "|" + parts[3] : ""));
            if (a.IsAway || b.IsAway) return; // não há a quem perguntar
            // com os dois conduzidos não há paciência de ninguém para refazer: vale o prazo do primeiro pedido
            if (a.ControllerId is not null) LivingWorld.Simulation.Players.LifeOfferActs.AskMarriage(world, a, b, until, moves: waiting is not null);
            if (b.ControllerId is not null) LivingWorld.Simulation.Players.LifeOfferActs.AskMarriage(world, b, a, until, moves: waiting is not null);
            return;
        }

        // #192: prometidos sem casa ou sem renda esperam juntar, até o que o costume tolera de noivado. Conta à parte (o quarto campo) dos
        // meses que esperaram por quem um jogador conduz: uma espera não gasta a outra
        if (Holdings.HasLivelihood(world, a, b) && !MarriageMeans.CanSetUp(world, a, b))
        {
            int waited = parts.Length > 3 ? int.Parse(parts[3], System.Globalization.CultureInfo.InvariantCulture) + 1 : 1;
            int days = world.FamilyRules.CourtshipDurationDays;
            // de culturas diferentes, vale o costume que espera mais, como o enxoval de MarriageMeans.Need: o resultado não depende da ordem do par
            int months = Math.Max(MarriageMeans.CustomOf(world, a)?.BetrothalMonths ?? 0, MarriageMeans.CustomOf(world, b)?.BetrothalMonths ?? 0);
            if (waited * (long)days <= months * (long)world.Calendar.DaysPerMonth)
            {
                ctx.ScheduleEvent(world.CurrentDate.AddDays(days).TotalHours, SystemName,
                    string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{parts[0]}|{parts[1]}|{(parts.Length > 2 ? parts[2] : "0")}|{waited}"));
                return;
            }
        }

        Conclude(world, ctx, a, b);
    }

    private static EngagementRules PatienceOf(WorldState world) => world.FamilyRules.Engagement ?? EngagementRules.Default;

    /// <summary>#955: por quantos meses alguém espera a resposta de quem ama. Uma conta só: a de <see cref="EngagementPatience"/> (#1186); com ela desligada, a norma,
    /// mais em quem é leal e menos em quem é impulsivo.</summary>
    internal static int PatienceMonths(WorldState world, Npc npc, Npc? other = null)
    {
        var rules = PatienceOf(world);
        double months = rules.Enabled ? EngagementPatience.DaysOf(world, rules, npc, other, npc.Engagement is { Over: false } wait ? wait.Hurt : 0, out _) / world.Calendar.DaysPerMonth
            : world.FamilyRules.Unions.EngagementWaitMonths * (1 + (npc.Personality.Loyalty - npc.Personality.Impulsivity) / 200.0);
        return Math.Max(1, (int)Math.Round(months, MidpointRounding.AwayFromZero));
    }

    /// <summary>#955: quem um jogador conduz não casou (recusou, ou os dois conduzidos deixaram o prazo passar): o namoro termina, e quem ouviu o não se magoa (#1186).</summary>
    internal static void GiveUp(WorldState world, TickContext ctx, Npc driven, Npc other)
    {
        if (driven.CourtingWith != other.Id || other.CourtingWith != driven.Id) return;
        ctx.LogEvent(WorldEventKind.CourtshipRejected,
            $"{CourtshipRejectionReason.SemResposta}|{other.Id.Value}|{driven.Id.Value}", sourceSystem: "CourtshipSystem");
        if (PatienceOf(world) is { Enabled: true } rules) EngagementPatience.TurnedDown(world, ctx, rules, driven, other);
        driven.EndCourtship();
        other.EndCourtship();
    }

    /// <summary>O fim do namoro com os dois de acordo: casam, se ainda têm do que viver e se a família não desfaz o noivado.</summary>
    internal static bool Conclude(WorldState world, TickContext ctx, Npc a, Npc b)
    {
        // AD-158: no fim do namoro a posse vaga pode ter ido a outro casal; sem do que viver, não casam. #192: nem sem ter juntado para a casa no tempo de noivado
        if (!Holdings.HasLivelihood(world, a, b) || !MarriageMeans.CanSetUp(world, a, b))
        {
            ctx.LogEvent(WorldEventKind.CourtshipRejected,
                $"{CourtshipRejectionReason.SemMeios}|{a.Id.Value}|{b.Id.Value}", sourceSystem: "CourtshipSystem");
            a.EndCourtship();
            b.EndCourtship();
            return false;
        }

        // #165: a família do outro desfaz o noivado de quem tem má fama, uma vez só, na hora do casamento (o furto, a violência)
        if (LivingWorld.Simulation.Crime.Fame.BreaksEngagement(world, ctx, a, b))
        {
            ctx.LogEvent(WorldEventKind.CourtshipRejected,
                $"{CourtshipRejectionReason.MaFama}|{a.Id.Value}|{b.Id.Value}", sourceSystem: "CourtshipSystem");
            a.EndCourtship();
            b.EndCourtship();
            return false;
        }

        ctx.LogEvent(WorldEventKind.CourtshipSucceeded, OrderedPairPayload(a.Id, b.Id), sourceSystem: "CourtshipSystem");
        MarriageSystem.Marry(world, ctx, a, b);
        a.EndCourtship();
        b.EndCourtship();
        return true;
    }

    public static CourtshipRejectionReason? Reject(
        Npc a, Npc b, WorldDate now, PopulationRules populationRules)
    {
        if (IsFirstDegreeRelative(a, b))
            return CourtshipRejectionReason.Incesto;

        if (!IsFertilityCompatible(a, b, populationRules, now))
            return CourtshipRejectionReason.ForaDaFaixaEtaria;

        return null;
    }

    /// <summary>Recusa no mundo (AD-136): além do 1º grau e da idade, o tabu de parentesco do cenário pela genealogia.</summary>
    internal static CourtshipRejectionReason? Reject(
        WorldState world, Npc a, Npc b, WorldDate now, PopulationRules populationRules, Dictionary<long, HashSet<long>>? lineage)
    {
        if (Reject(a, b, now, populationRules) is { } reason) return reason;
        return Kinship.IsTaboo(world, a, b, lineage) ? CourtshipRejectionReason.Incesto : null;
    }

    /// <summary>O quanto <paramref name="evaluator"/> quer <paramref name="target"/> (AD-136, achado 24): cada um avalia o
    /// que o outro tem — saúde, posição, habilidade, a fertilidade da idade, a afinidade de língua, o próprio vínculo com ele e
    /// a aparência — e quem é ambicioso pesa mais a posição. Assimétrico: os dois só namoram se cada um quiser o outro.</summary>
    public static double Preference(
        Npc evaluator, Npc target, Relationship? evaluatorToTarget, FamilyRules rules, PopulationRules populationRules, WorldDate now)
    {
        double totalWeight = 0, weightedSum = 0;
        foreach (var factor in AttractionFactors)
        {
            double weight = rules.AttractionWeight(factor);
            if (weight == 0) continue;
            if (factor == AttractionFactor.Appearance && (evaluator.Appearance is null || target.Appearance is null)) continue;
            if (factor == AttractionFactor.Status) weight *= 0.5 + evaluator.Personality.Ambition / HundredScale;
            double value = factor switch
            {
                AttractionFactor.Age => IndividualAgeFactor(target, populationRules, now) * AgeFit(evaluator, target, rules.Unions, now),
                AttractionFactor.Health => target.Health / HundredScale,
                AttractionFactor.Status => StatusFactor(target),
                AttractionFactor.Skill => SkillFactor(target),
                AttractionFactor.CulturalAffinity => CulturalAffinityOf(evaluator, target),
                AttractionFactor.ExistingRelationship => SideOf(evaluatorToTarget, rules.Bonds is not null),
                AttractionFactor.Appearance => Appearance.Similarity(evaluator.Appearance!, target.Appearance!),
                _ => 0.0,
            };
            weightedSum += weight * value;
            totalWeight += weight;
        }
        return totalWeight == 0 ? 0 : weightedSum / totalWeight;
    }

    public static double AttractionScore(
        Npc a,
        Npc b,
        Relationship? aToB,
        Relationship? bToA,
        FamilyRules rules,
        PopulationRules populationRules,
        WorldDate now)
    {
        double totalWeight = 0;
        double weightedSum = 0;

        foreach (var factor in AttractionFactors)
        {
            double weight = rules.AttractionWeight(factor);
            if (weight == 0)
                continue;
            // sem aparência (mundo sem AppearanceRules) o fator não existe: não entra na média, o score é o de antes
            if (factor == AttractionFactor.Appearance && (a.Appearance is null || b.Appearance is null))
                continue;

            double normalized = NormalizeFactor(factor, a, b, aToB, bToA, populationRules, now, rules.Bonds is not null);
            weightedSum += weight * normalized;
            totalWeight += weight;
        }

        return totalWeight == 0 ? 0 : weightedSum / totalWeight;
    }

    internal static bool IsFirstDegreeRelative(Npc a, Npc b)
    {
        if (a.Id == b.MotherId || a.Id == b.FatherId || b.Id == a.MotherId || b.Id == a.FatherId)
            return true;

        return a.MotherId == b.MotherId
               && a.FatherId == b.FatherId
               && a.MotherId is not null
               && a.FatherId is not null;
    }

    private static void TryNeutralDriftPairing(
        WorldState world,
        TickContext ctx,
        Npc seeker,
        List<Npc> candidates,
        PopulationRules populationRules,
        WorldDate now,
        FamilyRules familyRules,
        Dictionary<long, HashSet<long>> lineage)
    {
        var eligible = candidates
            .Where(c => Reject(world, seeker, c, now, populationRules, lineage) is null)
            .OrderBy(c => c.Id.Value)
            .ToList();
        if (eligible.Count == 0)
            return;

        int index = (int)(ctx.OneShot($"courtship-drift-{seeker.Id.Value}-{now.TotalHours}").NextDouble() * eligible.Count);
        if (index >= eligible.Count)
            index = eligible.Count - 1;

        StartCourtship(world, ctx, seeker, eligible[index], familyRules);
    }

    private static void TryStartOrReject(
        WorldState world,
        TickContext ctx,
        Npc seeker,
        Npc candidate,
        PopulationRules populationRules,
        WorldDate now,
        FamilyRules familyRules,
        Dictionary<long, HashSet<long>> lineage,
        MarriageRound round)
    {
        var reject = Reject(world, seeker, candidate, now, populationRules, lineage);
        if (reject is { } reason)
        {
            ctx.LogEvent(
                WorldEventKind.CourtshipRejected,
                $"{reason}|{seeker.Id.Value}|{candidate.Id.Value}", sourceSystem: "CourtshipSystem");
            return;
        }

        var aToB = world.Relationships.GetValueOrDefault(new RelationshipKey(seeker.Id, candidate.Id));
        var bToA = world.Relationships.GetValueOrDefault(new RelationshipKey(candidate.Id, seeker.Id));
        // cada um tem de querer o outro (AD-136); AD-183: cada um pesa o nome do outro (fama da linhagem) e, se a regra manda, o
        // mesmo nome de família sem ascendente comum conhecido, como na escolha
        long tick = now.TotalHours;
        double wants = Preference(seeker, candidate, aToB, familyRules, populationRules, now) * RegardSignal(world, candidate, tick) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, seeker, candidate);
        double wanted = Preference(candidate, seeker, bToA, familyRules, populationRules, now) * RegardSignal(world, seeker, tick) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, candidate, seeker);
        double seekerThreshold = ThresholdOf(world, seeker), candidateThreshold = ThresholdOf(world, candidate);
        double name = familyRules.Names.NameSignalOnAcceptance ? NameSignal(world, seeker, candidate, familyRules, lineage) : 1;
        if (wants * name < seekerThreshold || wanted * name < candidateThreshold)
        {
            var why = wants >= seekerThreshold && wanted >= candidateThreshold
                ? CourtshipRejectionReason.MesmoNome : CourtshipRejectionReason.SemAfinidade;
            ctx.LogEvent(
                WorldEventKind.CourtshipRejected,
                $"{why}|{seeker.Id.Value}|{candidate.Id.Value}", sourceSystem: "CourtshipSystem");
            return;
        }
        wants *= name;
        wanted *= name;

        // AD-145: os dois se querem, mas cada um pesa se o casal tem com o que montar casa (trabalho, economias)
        if (wants * HouseholdMeans.MarriageReadiness(world, seeker, candidate, round) < seekerThreshold
            || wanted * HouseholdMeans.MarriageReadiness(world, candidate, seeker, round) < candidateThreshold)
        {
            var why = familyRules.Marriage is not null && MarriageMeans.CanSetUp(world, seeker, candidate, round)
                && Math.Min(MarriageMeans.Willingness(world, seeker, round), MarriageMeans.Willingness(world, candidate, round)) < 1
                ? CourtshipRejectionReason.NaoQuerCasar : CourtshipRejectionReason.SemMeios;
            ctx.LogEvent(
                WorldEventKind.CourtshipRejected,
                $"{why}|{seeker.Id.Value}|{candidate.Id.Value}", sourceSystem: "CourtshipSystem");
            return;
        }

        StartCourtship(world, ctx, seeker, candidate, familyRules);
    }

    /// <summary>Exigência para aceitar um par (AD-139): a do cenário, menor no jovem no pico do impulso da adolescência
    /// (escolha precipitada).</summary>
    internal static double ThresholdOf(WorldState world, Npc npc)
    {
        double threshold = world.FamilyRules.CourtshipThreshold
            / LivingWorld.Simulation.Cognition.Aspirations.Aspirations.Push(world, npc, LivingWorld.Domain.Cognition.Aspirations.AspirationGoal.Family); // #148: quem quer casar pede menos do par
        var rules = Endocrine.Rules(world);
        if (!rules.Enabled || rules.PrecipitousCourtship <= 0) return threshold;
        return threshold * (1 - rules.PrecipitousCourtship * Endocrine.AdolescentDrive(world, npc, world.CurrentDate.TotalHours));
    }

    private static void StartCourtship(WorldState world, TickContext ctx, Npc a, Npc b, FamilyRules familyRules)
    {
        a.StartCourtship(b.Id);
        b.StartCourtship(a.Id);
        ctx.LogEvent(WorldEventKind.CourtshipStarted, OrderedPairPayload(a.Id, b.Id), sourceSystem: "CourtshipSystem");

        var dueDate = world.CurrentDate.AddDays(familyRules.CourtshipDurationDays);
        ctx.ScheduleEvent(dueDate.TotalHours, SystemName, OrderedPairPayload(a.Id, b.Id));
    }

    /// <summary>AD-183: o nome do outro na preferência, ×(1 + peso × nome), nome = boa fama menos má fama vistas (−1..1), cada uma
    /// com a da linhagem na cidade. Ninguém quer casar na casa do ladrão; a casa do fundador é bom partido.</summary>
    internal static double RegardSignal(WorldState world, Npc target, long now)
    {
        double gain = world.FamilyRules.Names.ReputationCourtshipGain;
        if (gain <= 0 || (world.Honor is null && (!world.CrimeOn || world.Crime!.Records.Count == 0))) return 1;
        return Math.Max(0, 1 + gain * LivingWorld.Simulation.Population.Naming.Honor.RegardOf(world, target, now));
    }

    /// <summary>AD-178: multiplicador da preferência quando os dois levam o mesmo nome de família sem ascendente comum conhecido.</summary>
    internal static double NameSignal(WorldState world, Npc a, Npc b, FamilyRules rules, Dictionary<long, HashSet<long>>? lineage)
    {
        double factor = rules.Names.SameFamilyCourtshipFactor;
        if (factor >= 1 || !LivingWorld.Simulation.Population.Naming.NameBonds.SameLineage(a, b)) return 1;
        return Kinship.SharesKnownAncestor(world, a, b, lineage) ? 1 : factor;
    }

    /// <summary>O melhor para o pretendente (pela preferência dele) entre os que o aceitariam; sem ninguém que o aceite, o
    /// que ele mais quer (a recusa fica registrada). Candidato vetado (parentesco, idade) não bloqueia os válidos.</summary>
    private static Npc? PickBestByAttraction(
        WorldState world,
        Npc seeker,
        List<Npc> candidates,
        FamilyRules familyRules,
        PopulationRules populationRules,
        WorldDate now,
        Dictionary<long, HashSet<long>> lineage,
        MarriageRound round)
    {
        Npc? best = null, bestAccepting = null;
        double bestScore = double.NegativeInfinity, bestAcceptingScore = double.NegativeInfinity;
        Npc? firstRejected = null;
        double seekerRegard = RegardSignal(world, seeker, now.TotalHours); // AD-183: o nome do pretendente, visto por todos

        foreach (var candidate in candidates.OrderBy(c => c.Id.Value))
        {
            if (Reject(world, seeker, candidate, now, populationRules, lineage) is not null)
            {
                firstRejected ??= candidate;
                continue;
            }
            var aToB = world.Relationships.GetValueOrDefault(new RelationshipKey(seeker.Id, candidate.Id));
            var bToA = world.Relationships.GetValueOrDefault(new RelationshipKey(candidate.Id, seeker.Id));
            // AD-178: o mesmo nome de família, onde a genealogia não alcança, é tomado por sinal de parentesco
            double nameSignal = NameSignal(world, seeker, candidate, familyRules, lineage);
            double score = Preference(seeker, candidate, aToB, familyRules, populationRules, now) * nameSignal
                * RegardSignal(world, candidate, now.TotalHours) * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, seeker, candidate);
            if (score > bestScore) (bestScore, best) = (score, candidate);
            // AD-145: entre os que o aceitariam, o melhor com os meios do casal pesados pelos dois
            double ready = score * HouseholdMeans.MarriageReadiness(world, seeker, candidate, round);
            if (Preference(candidate, seeker, bToA, familyRules, populationRules, now) * nameSignal * seekerRegard * LivingWorld.Simulation.Cultures.PeopleOpinions.Factor(world, candidate, seeker)
                    * HouseholdMeans.MarriageReadiness(world, candidate, seeker, round)
                    >= ThresholdOf(world, candidate)
                && ready > bestAcceptingScore)
                (bestAcceptingScore, bestAccepting) = (ready, candidate);
        }

        // Sem alternativa válida, preserva a rejeição nomeada observável do primeiro candidato vetado.
        return bestAccepting ?? best ?? firstRejected;
    }

    private static Dictionary<NpcId, HashSet<NpcId>> IndexAcquaintances(WorldState world)
    {
        var index = new Dictionary<NpcId, HashSet<NpcId>>();
        // Índice derivado, sem efeitos no mundo; a ordem é aplicada antes de escolher um candidato.
        foreach (var key in world.Relationships.Keys)
        {
            if (!index.TryGetValue(key.From, out var from)) index[key.From] = from = [];
            if (!index.TryGetValue(key.To, out var to)) index[key.To] = to = [];
            from.Add(key.To);
            to.Add(key.From);
        }
        return index;
    }

    private static List<Npc> CollectCandidates(
        WorldState world, NpcId seekerId, LifeStageRules lifeStageRules, WorldDate now,
        Dictionary<NpcId, HashSet<NpcId>> acquaintances)
    {
        var result = new List<Npc>();
        if (world.FamilyRules.Bonds is { } bonds)
        {
            foreach (var partnerId in ProspectsOf(world, seekerId, bonds, acquaintances).OrderBy(id => id.Value))
                if (world.FindNpc(partnerId) is { } prospect && IsCandidateEligible(prospect, world, lifeStageRules, now)) result.Add(prospect);
            return result;
        }

        if (!acquaintances.TryGetValue(seekerId, out var known)) return result;
        foreach (var partnerId in known.OrderBy(id => id.Value))
        {
            var candidate = world.FindNpc(partnerId);
            if (candidate is not null && IsCandidateEligible(candidate, world, lifeStageRules, now)) result.Add(candidate);
        }
        return result;
    }

    /// <summary>De quem um solteiro sabe (AD-128): quem ele conhece, quem os parentes e os amigos dele conhecem (é assim que
    /// se é apresentado) e, numa comunidade em que todo mundo se conhece de vista, todos os moradores.</summary>
    private static HashSet<NpcId> ProspectsOf(
        WorldState world, NpcId seekerId, SocialBondRules bonds, Dictionary<NpcId, HashSet<NpcId>> acquaintances)
    {
        var prospects = new HashSet<NpcId>();
        if (world.FindNpc(seekerId) is not { } seeker) return prospects;

        acquaintances.TryGetValue(seekerId, out var known);
        if (known is not null) prospects.UnionWith(known);

        void Introduce(NpcId? through)
        {
            if (through is { } id && acquaintances.TryGetValue(id, out var theirs)) prospects.UnionWith(theirs);
        }

        Introduce(seeker.MotherId);
        Introduce(seeker.FatherId);
        if (known is not null)
            foreach (var friendId in known)
                if (world.Relationships.TryGetValue(new RelationshipKey(seekerId, friendId), out var tie) && tie.Affection >= bonds.IntroductionAffection)
                    Introduce(friendId);

        var neighbors = CommunityOf(world, seeker.City, bonds.CommunitySize);
        if (neighbors is not null) prospects.UnionWith(neighbors);
        prospects.Remove(seekerId);
        return prospects;
    }

    /// <summary>Vivos da cidade, ou <c>null</c> se ela passa do tamanho em que todos se conhecem. Memo do último pedido.</summary>
    private static List<NpcId>? CommunityOf(WorldState world, CityId city, int communitySize)
    {
        var members = new List<NpcId>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.City != city) continue;
            if (members.Count >= communitySize) return null;
            members.Add(npc.Id);
        }
        return members;
    }

    private static bool IsSeekerEligible(Npc npc, WorldState world, LifeStageRules lifeStageRules, WorldDate now) =>
        npc.IsAlive
        && npc.ControllerId is null // #923: cortejar e aceitar corte são de quem conduz
        && IsAdult(npc, lifeStageRules, now)
        && MayCourt(npc, world, now)
        && !LivingWorld.Simulation.Cognition.Aspirations.Aspirations.PutsOffMarriage(world, npc); // #148

    private static bool IsCandidateEligible(Npc npc, WorldState world, LifeStageRules lifeStageRules, WorldDate now) =>
        IsSeekerEligible(npc, world, lifeStageRules, now);

    /// <summary>Livre para namorar em <paramref name="now"/>: solteiro, sem par, e sem contrato de serviço em curso, que não deixa casar (#192).</summary>
    internal static bool MayCourt(Npc npc, WorldState world, WorldDate now) =>
        IsSingle(npc, world)
        && npc.CourtingWith is null
        && (npc.Service is not { } service || now.TotalHours >= service.BoundUntilTick);

    private static bool IsAdult(Npc npc, LifeStageRules lifeStageRules, WorldDate now)
    {
        var stage = lifeStageRules.LifeStageOf(npc.AgeYears(now));
        return stage is LifeStage.Adult or LifeStage.Elder;
    }

    /// <summary>Livre para cortejar (AD-136): sem cônjuge, ou viúvo depois do luto do cenário; e, depois de uma separação,
    /// passado o tempo que a norma pede para unir-se de novo.</summary>
    internal static bool IsSingle(Npc npc, WorldState world)
    {
        var rules = world.FamilyRules.Unions;
        var now = world.CurrentDate;
        if (npc.Union is { } union && union.CourtFromTick > now.TotalHours) return false;
        if (npc.Spouse is not { } spouseId)
            return true;

        var spouse = world.FindNpc(spouseId);
        if (spouse is { IsAlive: true } or { IsAway: true }) return false; // #63: o cônjuge fora do mundo segue casado até ser dado por morto
        if (spouse?.DeathDate is not { } widowed) return true;
        int mourning = npc.Sex == Sex.Female ? rules.WidowMourningMonths : rules.WidowerMourningMonths;
        return now.TotalHours - widowed.TotalHours >= (long)mourning * now.Calendar.HoursPerMonth;
    }

    private static bool IsFertilityCompatible(Npc a, Npc b, PopulationRules rules, WorldDate now)
    {
        if (a.Sex == b.Sex)
            return false;

        // idade de casar por sexo (AD-130): a mulher na janela fértil; o homem sem teto
        return rules.IsMarriageableAge(a.Sex, a.AgeYears(now)) && rules.IsMarriageableAge(b.Sex, b.AgeYears(now));
    }

    private static double NormalizeFactor(
        AttractionFactor factor,
        Npc a,
        Npc b,
        Relationship? aToB,
        Relationship? bToA,
        PopulationRules populationRules,
        WorldDate now,
        bool bondsByFamiliarity)
    {
        return factor switch
        {
            AttractionFactor.Age => PairAgeFactor(a, b, populationRules, now),
            AttractionFactor.Health => (a.Health / HundredScale + b.Health / HundredScale) / 2.0,
            AttractionFactor.Status => (StatusFactor(a) + StatusFactor(b)) / 2.0,
            AttractionFactor.Skill => (SkillFactor(a) + SkillFactor(b)) / 2.0,
            AttractionFactor.CulturalAffinity => CulturalAffinityOf(a, b),
            AttractionFactor.ExistingRelationship => ExistingRelationshipFactor(aToB, bToA, bondsByFamiliarity),
            AttractionFactor.Appearance => Appearance.Similarity(a.Appearance!, b.Appearance!),
            _ => 0.0,
        };
    }

    /// <summary>Afinidade cultural pelo idioma que cada um fala (criação, Fase 21c), não pela etnia de nascimento.</summary>
    internal static double CulturalAffinityOf(Npc a, Npc b) =>
        LivingWorld.Simulation.Ontogeny.OntogenyMechanic.SpokenCulture(a) == LivingWorld.Simulation.Ontogeny.OntogenyMechanic.SpokenCulture(b) ? 1.0 : 0.0;

    private static double PairAgeFactor(Npc a, Npc b, PopulationRules rules, WorldDate now)
    {
        double fa = IndividualAgeFactor(a, rules, now);
        double fb = IndividualAgeFactor(b, rules, now);
        return (fa + fb) / 2.0;
    }

    /// <summary>Atração pela idade = fertilidade relativa da idade, por sexo (AD-130): a da mulher cai depois dos 30 e
    /// zera na menopausa; a do homem fica alta até os 40 e cai devagar na velhice.</summary>
    private static double IndividualAgeFactor(Npc npc, PopulationRules rules, WorldDate now)
    {
        int ageYears = npc.AgeYears(now);
        if (!rules.IsMarriageableAge(npc.Sex, ageYears))
            return 0.0;

        double exactAge = (now.TotalHours - npc.BirthDate.TotalHours) / (double)now.Calendar.HoursPerYear;
        return rules.Fertility.RelativeFertility(npc.Sex, exactAge);
    }

    /// <summary>Quão perto da idade que o avaliador procura o outro está (AD-136): o homem procura alguém uns anos mais
    /// nova, a mulher alguém uns anos mais velho, e o interesse cai em linha até a tolerância do cenário.</summary>
    private static double AgeFit(Npc evaluator, Npc target, UnionRules rules, WorldDate now)
    {
        double hoursPerYear = now.Calendar.HoursPerYear;
        double gap = (evaluator.BirthDate.TotalHours - target.BirthDate.TotalHours) / hoursPerYear; // > 0: o outro é mais velho
        double wanted = evaluator.Sex == Sex.Male ? -rules.PreferredAgeGapYears : rules.PreferredAgeGapYears;
        return Math.Clamp(1 - Math.Abs(gap - wanted) / rules.AgeToleranceYears, 0, 1);
    }

    private static double StatusFactor(Npc npc)
    {
        double wealth = Math.Min(1.0, npc.Wallet.Amount / HundredScale);
        double profession = npc.Profession != ProfessionType.None ? 1.0 : 0.5;
        return (wealth + profession) / 2.0;
    }

    // ponytail: normaliza sobre os mesmos 13 ids fixos (0..12) — teto histórico
    // preservado como constante de normalização, não decisão sobre quais habilidades existem
    // (SkillType/SkillSet aceitam id livre, mas nenhum período hoje declara catálogo
    // de habilidades maior/menor que esse). Se um período vier a declarar mais/menos
    // habilidades relevantes pro score de atração, virar contagem data-driven (ex.: via
    // SkillsRules) é o upgrade natural.
    private static readonly SkillType[] KnownSkillTypesForScoring =
        Enumerable.Range(0, 13).Select(id => new SkillType(id)).ToArray();

    private static double SkillFactor(Npc npc)
    {
        double sum = 0;
        foreach (var skill in KnownSkillTypesForScoring)
            sum += npc.Skills.Get(skill) / HundredScale;

        return sum / KnownSkillTypesForScoring.Length;
    }

    /// <summary>Com <see cref="FamilyRules.Bonds"/> (AD-128) confiança e afeto deixam de saturar em 100 para qualquer colega.
    /// Quem é da mesma comunidade ou foi apresentado vale o que o par saturado valia antes (0,5: conhecido de vista e de
    /// fama), e a amizade de verdade soma até o dobro. O cortejo começa pela atração; o vínculo se faz durante ele.</summary>
    private static double SideOf(Relationship? rel, bool bondsByFamiliarity)
    {
        if (rel is null)
            return bondsByFamiliarity ? 0.5 : 0.0;
        if (bondsByFamiliarity)
            return 0.5 + 0.5 * Math.Min(1.0, (rel.Trust + rel.Affection) / (2 * HundredScale));
        double sum = 0;
        foreach (var axis in RelationshipAxes)
            sum += rel.Get(axis) / HundredScale;
        return sum / RelationshipAxes.Length;
    }

    private static double ExistingRelationshipFactor(Relationship? aToB, Relationship? bToA, bool bondsByFamiliarity)
    {
        double SideAverage(Relationship? rel)
        {
            if (rel is null)
                return bondsByFamiliarity ? 0.5 : 0.0;
            if (bondsByFamiliarity)
                return 0.5 + 0.5 * Math.Min(1.0, (rel.Trust + rel.Affection) / (2 * HundredScale));

            double sum = 0;
            foreach (var axis in RelationshipAxes)
                sum += rel.Get(axis) / HundredScale;
            return sum / RelationshipAxes.Length;
        }

        return (SideAverage(aToB) + SideAverage(bToA)) / 2.0;
    }

    private static string OrderedPairPayload(NpcId a, NpcId b) =>
        a.Value <= b.Value ? $"{a.Value}|{b.Value}" : $"{b.Value}|{a.Value}";
}
