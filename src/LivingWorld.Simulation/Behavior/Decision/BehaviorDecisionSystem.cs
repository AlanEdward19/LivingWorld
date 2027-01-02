using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Economy.Market;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Decision;

/// <summary>Escolhe a ação do tick de cada NPC vivo: rotina diária por
/// padrão, utility AI só quando alguma necessidade supera o limiar de urgência do cenário, com
/// bônus de continuidade (histerese), conclusão de ação ao atingir a duração máxima declarada, e
/// deslocamento com custo real quando a ação vencedora exige um local diferente do atual.
/// <c>Sleep</c> usa um lugar de descanso alcançável (chão/moradia/cama); sem caminho o NPC
/// bloqueia no local atual em vez de teleportar.</summary>
[LivingCapability("BEHAVIOR", Events = [WorldEventKind.TheftDiscovered, WorldEventKind.VisitorArrived, WorldEventKind.VisitorLeft], Consumers = ["map.npc.action"])]
[RunsAfter(typeof(NeedsDecaySystem))]
public sealed partial class BehaviorDecisionSystem : IRunsBetweenHours
{
    public const string SystemName = "behavior-decision";

    private const double NonNeedBaselineUtility = 50.0;

    /// <summary>Déficit a partir do qual uma necessidade de sobrevivência (fome, sede, sono) deixa de
    /// competir como "mais uma preferência" e passa a escalar: ninguém trabalha até morrer de sede só
    /// porque a personalidade pesa muito em Work (peso até ~2,3 × 50 já passa de 100, o teto linear).</summary>
    internal const int CriticalDeficit = 80;
    private const double CriticalEscalation = 3.0;

    /// <summary>Despensa que uma ida ao mercado tenta formar e abaixo da qual a casa pede reposição.</summary>
    private const int ProvisionTargetDays = 2;
    internal const int PurchaseDaysOfSupply = 4;

    /// <summary>Quem mora longe do mercado repõe a despensa para a ida e a volta, não só para o dia: cada dia de caminho
    /// (ida e volta) soma um dia à meta, e a compra cobre a meta mais uma folga.</summary>
    private const int ProvisionSlackDays = 2;
    private const int MaxProvisionDays = 14;

    /// <summary>Fração da meta de dias abaixo da qual a casa sai para repor.</summary>
    private const double RestockShortfall = 0.5;
    private const long MinimumPurchaseQuantity = 10;
    private const int WellDaysOfSupply = 2;
    private const long WellMinimumDraw = 4;

    private static readonly ActionType[] AllActions = Enum.GetValues<ActionType>()
        .Where(a => a is not (ActionType.UsePower or ActionType.Steal))
        .ToArray();

    private readonly SkillsRules? _skillsRules;

    // Reaproveitado a cada tick (o tick é serial e o conjunto só vive dentro dele): criar e redimensionar um conjunto novo
    // com a posição de todos os NPCs vivos era 5% dos bytes alocados por tick a 10.000 NPCs.
    private readonly GroundOccupancy _occupancy = [];

    // Mesmo reaproveitamento para os caches por cidade: valem só dentro do tick e são esvaziados no início dele.
    private readonly Dictionary<CityId, long> _cityPopulationCache = [];
    private readonly Dictionary<CityId, CityBounds> _cityBoundsCache = [];

    // AD-142: grupos da ação em conta e da vencedora, reaproveitados (o tick é serial)
    private readonly double[] _brainGroups = new double[2 * BrainState.Groups];

    // AD-197l: relações da decisão reaproveitadas de NPC em NPC (o tick é serial e o contexto sem rastro vive só na decisão)
    private readonly LazyRelationshipFacts _relations = new(null!, default);

    // AD-197m: o contexto da decisão sem rastro, reaproveitado de NPC em NPC (Reset reescreve todos os campos)
    private readonly DecisionContext _context = new(default, 0, default, default, null, [], [], [], [], default!, null);

    /// <summary>AD-287 (#245): a vida interior da decisão sem rastro, reescrita de NPC em NPC como o contexto (só se lê por valor).</summary>
    private readonly InnerLifeSnapshot _inner = new(default, 0);

    /// <summary>#353: quem saiu neste tick e chega dentro da mesma hora (decidido de novo no destino, neste tick), reaproveitado de tick em tick.</summary>
    private readonly List<Npc> _arrivedNow = [];
    private readonly Dictionary<long, int> _sameHour = [];

    /// <summary>#353: quantas idas de segundos a mesma pessoa faz dentro de uma hora cheia (ir à fonte e voltar com a água); a seguinte
    /// chega no próximo despertar. Um teto contra o vaivém sem fim no mesmo tick (antes de #406, a solidão crítica "viajava" sem destino
    /// entre casa e posto), não uma regra do mundo.</summary>
    private const int SameHourTrips = 2;

    public BehaviorDecisionSystem(SkillsRules? skillsRules = null) => _skillsRules = skillsRules;

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Hourly;

    public void Tick(WorldState world, TickContext ctx)
    {
        var rules = world.NeedsRules;
        var catalog = world.ActionCatalog;
        long now = ctx.CurrentTick;
        long nowMs = world.CurrentDate.TotalMilliseconds; // AD-197c: no passo fino, ação começa e termina dentro da hora
        bool fine = world.FineTime;
        var marketIndex = MarketIndex.BuildForTick(world);
        var laborIndex = LaborValueIndex.BuildForTick(world);
        var targets = TargetsForTick(world);

        // A ocupação do começo do tick sai do índice por célula (#153: o conjunto com a posição de todos os vivos era refeito a cada hora),
        // com os passos desta função por cima, pra ordem dentro do próprio tick continuar correta.
        var occupancy = _occupancy;
        occupancy.Restart(world.AliveNpcIndex);
        foreach (var constructCell in world.ExtraordinaryConstructs.SelectMany(construct => construct.Footprint))
            occupancy.Add(constructCell);

        // Cache de população por cidade, uma entrada calculada na primeira vez que a cidade é
        // consultada neste tick (não todas de uma vez — nem toda cidade tem NPC completando ação
        // ambiente na mesma hora). Sem isso, CityPopulationQuery.Population (O(população)) era
        // chamada a cada NPC dentro de MoveOneAmbientStep. A contagem não muda dentro do próprio
        // tick por causa de passeio ambiente (só afeta CurrentLocation, não City), então o
        // resultado é idêntico ao recalculado por chamada.
        var cityPopulationCache = _cityPopulationCache;
        var cityBoundsCache = _cityBoundsCache;
        cityPopulationCache.Clear();
        cityBoundsCache.Clear();

        var innerNeeds = InnerNeeds.TablesOf(rules); // #147: nulo sem catálogo: nada abaixo lê ou escreve estado novo

        // AD-142: cérebro (experimento atrás de flag); desligado, nada abaixo lê ou escreve estado novo
        bool brainOn = world.BrainOn;
        var brainGroups = _brainGroups;

        _arrivedNow.Clear();
        _sameHour.Clear();
        bool gale = LivingWorld.Simulation.Climate.Gales.Threat(world) > 0, unsettled = gale || LivingWorld.Simulation.Climate.Gales.Unsettled(world); // #317
        foreach (var npc in WithSameHourArrivals(world, targets))
        {
            var stage = world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate));
            // #255: quem usa um objeto da casa (banho, vaso, TV...) fica nisso até acabar; o fim do uso o acorda, a decisão da hora não o tira dali
            LivingWorld.Simulation.Objects.ObjectUsage.SettleDue(world, ctx, npc);
            LivingWorld.Simulation.Objects.ObjectUsage.SettleHousemates(world, ctx, npc); // #1147: a peça que quem mora junto já largou não parece ocupada
            if (npc.BodyTask is { Action: LivingWorld.Simulation.Objects.SocialInteractions.Action }) LivingWorld.Simulation.Objects.SocialInteractions.SettleDue(world, ctx, npc); // #259
            // #298 (#320): o desmaio vencido acorda aqui (tonto, o episódio do dado), antes de a decisão da hora pôr outro uso no lugar: o evento de volta a si da mesma hora pode vir depois
            if (npc.BodyTask is { Action: LivingWorld.Simulation.Objects.Fainting.FaintAction } fainted && nowMs >= fainted.UntilMs) LivingWorld.Simulation.Objects.Fainting.Wake(world, ctx, npc, fainted.StartedAtMs);
            // #1505: quem está numa viagem de trem fica fora da rotina até voltar (o passo da viagem o solta)
            if (LivingWorld.Simulation.Railways.RailTrips.Holds(npc))
            {
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #273: a necessidade crítica interrompe a ação longa (cozinhar, andar, conversar, usar, refeição, viagem): cuida primeiro, retoma depois
            if (npc.ExtraNeeds is not null && LivingWorld.Simulation.Objects.CriticalNeeds.InterruptLong(world, ctx, npc, nowMs))
            {
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            if (npc.BodyTask is { Action: LivingWorld.Simulation.Objects.ObjectUsage.Action or LivingWorld.Simulation.Objects.SocialInteractions.Action or LivingWorld.Simulation.Objects.Fainting.FaintAction or LivingWorld.Simulation.Objects.Fainting.AidAction or LivingWorld.Simulation.Objects.Fainting.RetchAction or LivingWorld.Simulation.Objects.WashWork.Action } && LivingWorld.Simulation.Players.PlayerTasks.Of(world, npc) is not null || LivingWorld.Simulation.Players.PossessionPursuit.Holds(npc, nowMs) || LivingWorld.Simulation.Players.PossessionTreatment.Holds(npc, nowMs)) // #320: caído ou acudindo, também (#322: vomitando na rua; #954: indo até o corpo possuído)
            {
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #210: quem apaga ou foge de um incêndio fica fora da rotina até ele acabar (o fim do fogo o solta)
            if (LivingWorld.Simulation.Fire.Fires.Holds(npc))
            {
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #272: quem está numa visita de vizinho (a caminho, à porta, dentro da casa de outro, voltando) fica fora da rotina até ela acabar (o evento da visita o solta)
            // #422: também quem foi buscar o móvel na loja (a pé ou de carro): o corpo anda no mapa e a volta o solta
            if (LivingWorld.Simulation.Objects.Visits.Holds(world, npc) || LivingWorld.Simulation.Objects.HomeHaulTrip.Holds(world, npc)) // #503: e quem foi junto no carro erguer a peça
            {
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // AD-154: quem está preso num sequestro fica fora da rotina, no cativeiro (come do que o sequestrador tem)
            // #165: e o preso da corte, o asilado e o banido escondido, com a comida de quem paga por eles
            if (world.Crime is { AnyHeld: true } && !(world.Multiverse?.Ongoing is not null && LivingWorld.Simulation.Multiverse.Passages.Holds(world, npc.Id)) // #1166: quem foge por uma passagem não se deita
                && (LivingWorld.Simulation.Crime.Kidnapping.Hold(world, npc, now) || LivingWorld.Simulation.Crime.CourtCustody.Hold(world, npc, now)))
            {
                LivingWorld.Simulation.Cities.Visits.CityVisits.Held(world, ctx, npc, now); // #204: a visita de quem foi preso acabou
                if (innerNeeds is not null) InnerNeeds.Settle(world, innerNeeds, npc, nowMs); // #147: na cela a falta corre, e não tira ninguém de lá
                NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #164: a caminho de um furto, na busca de quem foi levado ou na taverna: o evento da chegada o devolve à rotina
            if (world.Crime?.Errands is not null && LivingWorld.Simulation.Crime.Errands.Holds(world, npc))
            {
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #697: quem caiu do céu espera onde caiu, ou vai nos braços de quem o achou, até ter uma casa
            if (LivingWorld.Simulation.Cosmos.Landings.Holds(world, npc))
            {
                LivingWorld.Simulation.Cosmos.Landings.Ride(world, ctx, npc);
                continue;
            }
            // #1166: quem atravessa em etapas, e quem corre por causa disso, só decide quando acabar (o fim o acorda)
            if (world.Multiverse?.Ongoing is not null && LivingWorld.Simulation.Multiverse.Passages.Holds(world, npc.Id))
            {
                NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #263: quem está no turno de trabalho (fora do mapa) fica fora da rotina até voltar
            if (world.Careers is not null && LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc))
            {
                NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            if (fine && npc.Combat is { HeldUntilMs: > 0 } bound && bound.HeldUntilMs > nowMs && LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.IsHeld(world, npc))
            {
                world.ReplaceNpcWakeAtMs(npc.Id.Value, bound.HeldUntilMs); // ADR-0073: preso, não decide nem viaja até se soltar
                continue;
            }
            if (fine && LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.DownAtMs(world, npc) is var down && down > nowMs)
            {
                world.ReplaceNpcWakeAtMs(npc.Id.Value, down); // ADR-0073: no meio do salto ou da queda, decide quando pousar
                continue;
            }
            // #234: quem apanhou do jogador e marcou o revide (ou acode a quem pediu ajuda) golpeia na hora marcada
            if (npc.Combat is { RetaliateAtMs: > 0 }) LivingWorld.Simulation.Players.PlayerCombat.OnWake(world, ctx, npc, nowMs);
            if (npc.Combat?.Shaken is not null && LivingWorld.Simulation.Players.Aftershock.Holds(world, ctx, npc, nowMs)) continue; // #1460: quem apanhou, ou viu, ainda não voltou ao que fazia
            if (!npc.IsAlive && (rules.SelfCare is { DeathEndsTheDecision: true } || LivingWorld.Simulation.Extraordinary.Realtime.PowerToll.Weighs(world, npc))) continue; // #1232; #1158: o poder com que revidou o matou
            // AD-197f: a disputa de vontade da posse comum é checada quando o possuído desperta (sem evento agendado)
            if (npc.Will is { Controlled: true }) LivingWorld.Simulation.Players.PossessionContest.OnWake(world, ctx, npc, now);
            else if (npc.Will is { Dazed: true }) LivingWorld.Simulation.Players.PossessionContest.OnWakeDazed(world, npc, now); // #63: retoma o corpo quando a vontade volta
            if (npc.ControllerId is not null) LivingWorld.Simulation.Extraordinary.Realtime.PowerCommands.StopFullCharge(world, ctx, npc); // #958: em qualquer mundo, com ou sem o catálogo de necessidades
            bool possessed = ControlMechanic.IsPossessed(world, npc);
            if (npc.Invitation is not null) Customs.Expire(world, npc, now); // #149
            if (!possessed)
            {
                if (npc.Aspiration is { ExtraHours: > 0 }) PersonalRhythm.CountStay(world, npc, stage, nowMs); // #148: antes de a vontade ou a ação mudar
                LivingWorld.Simulation.Cognition.Aspirations.Aspirations.OnWake(world, ctx, npc, stage, _skillsRules, now); // #148: de tempos em tempos pesa o que quer da vida
                EvaluateProfessionSwitch(world, ctx, npc, laborIndex, stage);
            }

            if (innerNeeds is not null) InnerNeeds.Settle(world, innerNeeds, npc, nowMs); // #147: antes de a ação acabar e o corpo sair do lugar
            long startedBefore = npc.ActionStartedAtTick;
            var actionBefore = npc.CurrentAction;
            bool justCompleted = TryCompleteAction(
                world, npc, rules, catalog, now, nowMs, marketIndex, ctx, occupancy,
                cityPopulationCache, cityBoundsCache);
            if (!npc.IsAlive && (rules.SelfCare is { DeathEndsTheDecision: true } || LivingWorld.Simulation.Extraordinary.Realtime.PowerToll.Weighs(world, npc))) continue; // #1232; #1158: morreu de usar o próprio poder
            if (justCompleted && actionBefore == ActionType.Steal && world.Crime?.Errands is not null && LivingWorld.Simulation.Crime.Errands.Holds(world, npc))
            {
                // #164: decidiu furtar e saiu a caminho do alvo
                if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            if (unsettled) StandWhereTheBodyIs(world, npc, now, nowMs, occupancy); // #317
            if (npc.ExtraNeeds is not null)
            {
                LivingWorld.Simulation.Objects.Rhythm.Sync(world, ctx, npc, nowMs); // #281: deitou/acordou de fato: o livro da pessoa aprende o ritmo e o cônjuge de sono leve acorda
                LivingWorld.Simulation.Objects.HomeLife.Kidney(world, npc, nowMs); // #301: deitou ou levantou: a bexiga enche no ritmo do sono ou da vigília
            }
            LivingWorld.Simulation.Population.Presence.Encounters.Settle(world, ctx, npc); // #68: quem leva algo a alguém que está aqui entrega
            SettleCarried(world, npc, now); // AD-147: devolve em casa; longe, bebe do que leva se a sede é crítica
            // #201: a pequena que alguém leva segue com ele: come e bebe do que ele tem, dorme ou fica quieta
            var carrier = npc.CarriedBy is null ? null : LivingWorld.Simulation.Population.Family.ChildCare.CarrierOf(world, npc);
            // e a que ainda não anda e ficou só fora de casa fica onde está, até alguém achá-la
            if ((carrier is not null ? LivingWorld.Simulation.Population.Family.ChildCare.Held(world, npc, carrier, now)
                : world.Stranded is null ? null : LivingWorld.Simulation.Population.Family.StrandedChildren.Keep(world, ctx, npc, now)) is { } kept)
            {
                if (justCompleted || kept != npc.CurrentAction) StartAction(world, ctx, npc, kept, now, nowMs, fine);
                world.WakeCounters.RecordWake(npc.Id.Value, actionBefore, npc.CurrentAction, withoutEffect: !justCompleted && npc.ActionStartedAtTick == startedBefore);
                if (carrier is null) world.ReplaceNpcWakeAtMs(npc.Id.Value, nowMs + LivingWorld.Simulation.Population.Family.StrandedChildren.StepMs(world));
                else if (fine) NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, null, stage);
                else NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, null, stage);
                continue;
            }
            // #1450: quem aceitou conversar para onde está; o trabalho ou a refeição em curso segue, a ida não
            if (npc.Talk is not null && LivingWorld.Simulation.Players.Talks.StaysUntil(world, npc, nowMs) is { } stays)
            {
                if (justCompleted || npc.CurrentAction is null or ActionType.Travel) StartAction(world, ctx, npc, ActionType.Idle, now, nowMs, fine);
                world.WakeCounters.RecordWake(npc.Id.Value, actionBefore, npc.CurrentAction, withoutEffect: !justCompleted && npc.ActionStartedAtTick == startedBefore);
                world.ReplaceNpcWakeAtMs(npc.Id.Value, Math.Min(stays, nowMs + 60_000));
                continue;
            }
            // #246 (6º teste): o sono que a cama delegou (uso do catálogo ou livre-arbítrio) acabou: a ordem volta a "à toa". Sem isto o corpo ficava com a ordem Sono para sempre,
            // a ação Sono sem descanso e o livre-arbítrio (que só age sem ordem) nunca mais se cuidava: bexiga 0, higiene 0 e saúde caindo
            if (justCompleted && actionBefore == ActionType.Sleep && npc.ControllerId is not null && npc.ControlledAction == ActionType.Sleep) npc.SetControlledAction(ActionType.Idle);

            ActionType chosen;
            ActionType? travelPurpose = null;
            bool departing = false;
            bool lookAgain = false; // #353: começou a esperar no lugar de ver gente com alguém ao alcance
            if (possessed && ControlMechanic.TryDelegatedAction(world, npc, justCompleted, out var delegated))
            {
                chosen = delegated;
                if (justCompleted || chosen != npc.CurrentAction)
                {
                    StartAction(world, ctx, npc, chosen, now, nowMs, fine);
                    ctx.LogEvent(
                        WorldEventKind.ExtraordinaryEffectApplied,
                        $"{npc.Id.Value}|possessed-action|{chosen}", sourceSystem: SystemName);
                }
            }
            else
            {
                var continuityAction = justCompleted ? null : npc.CurrentAction;

                PendingPowerInvocation? pendingPower = null;
                ActionType candidate;
                int buySource = 0; // AD-148, só contagem: 1 utilidade, 2 rotina (despensa baixa ou choro)
                bool civic = false; // #1020: de guarda no turno, ou chamado à corte
                ActionType? routineNow = null; // #353: a rotina com a antecipação da ida, contada uma vez por decisão (a escolha e o _onDuty)
                bool pressed = HasUrgentNeedForDecision(npc, rules, now), waits = pressed && CompanyWaits(world, npc, rules, catalog, stage, now, ref routineNow); // #1428
                bool urgent = pressed && (!waits || MayUsePower(world, npc))
                    || LivingWorld.Simulation.Extraordinary.Opportunity.AfterlifeOpportunity.Presses(world, npc, now); // #217: o morto que ela quer de volta tira da rotina
                if (urgent && SelfCare.OnlyLonelyTooYoung(world, npc, rules, now)) urgent = false; // #978
                bool workHour = LivingWorld.Simulation.Observation.PurchaseTally.Diagnose && npc.Employer is not null
                    && (routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage)) == ActionType.Work;
                var diag = world.PurchaseTally;
                // #908: sem ordem, o corpo conduzido com sede, fome ou sono urgentes decide como qualquer morador; sem urgência, só acaba o cuidado que começou
                if (urgent && npc.Household is null) LivingWorld.Simulation.Population.Family.SoloHousehold.EnsureFor(world, npc); // qualquer um, conduzido ou não
                bool bodyNeed = npc.ControlledAction == ActionType.Idle && urgent
                    && (IsUrgent(npc.HungerAt(now), rules) || IsUrgent(npc.ThirstAt(now), rules) || IsUrgent(npc.SleepAt(now), rules))
                    && LivingWorld.Simulation.Players.BodyCare.Presses(world, npc); // #958: na luta e na forma, só o que mata
                bool washes = !possessed && !bodyNeed && npc.ControlledAction == ActionType.Idle && FetchesWashWater(world, npc, marketIndex)
                    && LivingWorld.Simulation.Players.BodyCare.Due(world, npc, true, nowMs); // sem teto, a água do banho
                bool caring = washes || !possessed && npc.ControlledAction == ActionType.Idle && LivingWorld.Simulation.Players.BodyCare.Due(world, npc, bodyNeed, nowMs);
                if (caring) LivingWorld.Simulation.Extraordinary.Realtime.PowerCommands.StopCharge(world, ctx, npc); // #958: ir se cuidar encerra a carga, como na ordem do jogador
                if (npc.ControlledAction is { } playerAction && !(caring && bodyNeed))
                {
                    // Controlador externo: troca só a escolha. A resolução abaixo (percepção, passos, viagem) é a de qualquer NPC.
                    candidate = washes ? ActionType.Buy : caring ? LivingWorld.Simulation.Players.BodyCare.Carry(world, npc, justCompleted) : playerAction;
                    if (playerAction == ActionType.UsePower) // AD-196: a invocação sai da mesma lista de oportunidades do motor
                        (candidate, pendingPower) = ControlledPower(world, npc, now);
                }
                else if (urgent)
                {
                    var probe = world.DecisionProbe is { Listening: true } listening ? listening : null; // #143: só no observatório
                    bool logTrace = ShouldRecordCognitionTrace(world, npc), recordTrace = logTrace || probe is not null;
                    var provision = ProvisionViewFor(world, npc, marketIndex); // AD-148
                    var context = DecisionContextBuilder.Build(world, npc, now, recordTrace ? null : _relations, // AD-197l: sem rastro, não sai da decisão
                            provisionTargetDays: provision.TargetDays * PsycheMechanic.HoardFactor(world, npc, now),
                            foodUnitPrice: provision.FoodPrice, shopperOut: provision.ShopperOut, foodStallKnownEmpty: provision.FoodStallEmpty, marketDanger: provision.Danger,
                            reuseContext: recordTrace ? null : _context, reuseInner: recordTrace ? null : _inner); // AD-197m: idem o contexto inteiro (AD-287: e a vida interior)
                    var decision = SelectByUtility(
                        context,
                        rules,
                        world.EconomyRules,
                        continuityAction,
                        wakeReason: justCompleted ? WakeReason.ActionCompleted : WakeReason.UrgentNeed,
                        previousIntent: npc.CurrentIntent,
                        captureTrace: recordTrace,
                        eligibility: caring ? LivingWorld.Simulation.Players.BodyCare.Limit(EligibilityOf(world, npc)) : EligibilityOf(world, npc),
                        brainGains: brainOn ? BrainMechanic.GainsFor(world.BrainRules!, npc, now) : null,
                        recountWinner: brainOn);
                    candidate = decision.Action;
                    if (caring && bodyNeed) candidate = CareOverLeisure(context, rules, world.EconomyRules, EligibilityOf(world, npc), candidate); // #1442
                    pendingPower = decision.PendingPower;
                    // #246 (6º teste): com sono urgente à noite o Work da utilidade (base + personalidade) vencia o sono: o parceiro "trabalhava" de madrugada até o sono chegar a 8
                    if (candidate == ActionType.Work && npc.ExtraNeeds is not null && npc.ControllerId is null && IsUrgent(npc.SleepAt(now), rules)
                        && (routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage)) != ActionType.Work)
                        candidate = ActionType.Sleep;
                    if (waits && candidate != ActionType.UsePower) // #1428: quem tem um poder pesa usá-lo e decide pela utilidade, mas a ronda, o luto, a cólica e o frio valem para ele como para os outros
                        (candidate, civic) = LivingWorld.Simulation.Crime.CivicDuty.Now(world, npc, now, justCompleted) is { } called ? (called, true)
                            : (MoodShapesRoutine(world, ctx, npc, candidate, now, out _), false);
                    if (candidate == ActionType.Work) candidate = WorkOutsideTheShift(world, npc, rules, catalog, stage, now, ref routineNow); // #1428
                    // #275: na hora de deitar (dado) quem está cansado e ninguém conduz não troca a cama por conversa: a utilidade punha "Socialize" às 03:00 com sono 15 e o casal vivia com a noite quebrada
                    // #336: e quem já dorme segue até descansar (a regra da rotina, RestedWake.ReBedLevel): quem mora só, com a companhia baixa, saía da cama de 10 em 10 min à meia-noite para "conversar" sozinho
                    // #359: e quem acordou descansado no escuro, perto da hora dele (o cochilo do bloco `wake`), segue deitado: o comerciante que mora só acordava às 01:50 com a companhia em 18 e "conversava" sozinho até as 04:00
                    if (candidate == ActionType.Socialize && npc.ExtraNeeds is not null && npc.ControllerId is null && (LivingWorld.Simulation.Objects.CriticalNeeds.ShouldBeInBed(world, npc, nowMs)
                        || npc.CurrentAction == ActionType.Sleep && npc.SleepNeed.ValueAtMs(nowMs) < LivingWorld.Simulation.Objects.RestedWake.ReBedLevel(world, npc)
                        || npc.CurrentAction == ActionType.Sleep && LivingWorld.Simulation.Objects.RestedWake.StaysInBed(world, npc, nowMs)))
                        candidate = ActionType.Sleep;
                    buySource = 1;
                    // AD-185: a sede sem água em casa nem no que leva vai à fonte quando ela fica mais perto que o mercado (ou sem com que
                    // pagar), qualquer que fosse a escolha (sem água nem moeda a utilidade não via saída e a pessoa morria de sede em casa);
                    // e quem está em casa com a água acabada vai buscá-la para a casa (a criança que chora, o resto da família)
                    // #202: com a regra da presença, a sede de quem não vai à fonte chama alguém que venha a pé; sem ela, o acudir na hora de AD-185
                    bool waterByHand = LivingWorld.Simulation.Population.Presence.WaterErrand.On(world);
                    if (waterByHand) LivingWorld.Simulation.Population.Presence.WaterErrand.Cry(world, ctx, npc, now);
                    else LivingWorld.Simulation.Economy.Supply.WaterFetch.SickGetsWaterBrought(world, npc, now);
                    bool forWater = true; // #406: a ida que a água escolheu tem destino (a fonte, a casa com a água)
                    if (LivingWorld.Simulation.Economy.Supply.WaterFetch.OnTheWay(world, npc)
                        && (100 - npc.HungerAt(now) < LivingWorld.Simulation.Economy.Supply.WaterFetch.StarvingDeficit || candidate == ActionType.Travel
                            || LivingWorld.Simulation.Economy.Supply.WaterFetch.ThirstFirst(world, npc, now))) // a caminho da água: segue, salvo fome à beira da morte (com a sede também, segue)
                        candidate = ActionType.Travel;
                    else if (ThirstGoesToSource(world, npc, now, marketIndex, candidate, catalog, justBought: justCompleted && npc.CurrentAction == ActionType.Buy))
                        candidate = ActionType.Travel;
                    else if (100 - Math.Min(npc.HungerAt(now), npc.ThirstAt(now)) < LivingWorld.Simulation.Economy.Supply.WaterFetch.StarvingDeficit
                             && LivingWorld.Simulation.Population.Presence.Encounters.WantsToGo(world, npc, now, urgentOnly: true))
                        candidate = ActionType.Travel; // #68: a ida já começada, ou a que não pode esperar, segue
                    else if (LivingWorld.Simulation.Economy.Supply.Freight.Presses(world, npc, now))
                        (candidate, forWater) = (ActionType.Work, false); // #179: o portador na estrada segue
                    else if (!waterByHand && LivingWorld.Simulation.Economy.Supply.WaterFetch.NeighbourWatersChild(world, npc, now))
                        candidate = ActionType.Eat; // o vizinho trouxe água: a criança bebe
                    else if (candidate is not (ActionType.Eat or ActionType.Buy or ActionType.Travel)
                             && LivingWorld.Simulation.Economy.Supply.WaterFetch.ThirstyAwayWithWaterHome(world, npc, now))
                        candidate = ActionType.Eat; // volta para beber da despensa
                    else if (!civic && candidate is not (ActionType.Travel or ActionType.Eat or ActionType.Buy)
                             && LivingWorld.Simulation.Economy.Supply.WaterFetch.HomeDry(world, npc)
                             && LivingWorld.Simulation.Economy.Supply.WaterFetch.WantsToFetch(world, npc, now))
                        candidate = ActionType.Travel;
                    else forWater = false;
                    // #406: a solidão crítica que a utilidade manda "viajar" sem motivo (a ida sem destino ia e voltava entre a casa e o posto) vai atrás de
                    // companhia pelo caminho de sempre (a conversa: a ida com destino de AD-186/#378, a conversa em casa, a visita) ou, sem como conversar, fica
                    if (candidate == ActionType.Travel && !forWater && !civic) candidate = LonelyInsteadOfAimless(world, npc, now);
                    // #196: a solidão sem companhia ao alcance deixava à toa em casa, meses a fio, quem mora só e tem uma peça por fazer: a hora livre é da bancada
                    if (candidate == ActionType.Idle && !waits && LivingWorld.Simulation.Invention.PrototypeBench.FillsLoneliness(world, npc, rules.UrgencyThreshold)) candidate = ActionType.Work;
                    if (workHour) diag.UrgentAtWork[Math.Min(15, (int)candidate)]++;
                    if (brainOn)
                    {
                        // AD-167: os grupos da vencedora só são recontados quando a escolha vai ser guardada (quem segue no que faz não guarda)
                        if (BrainRememberStores(npc, candidate, justCompleted))
                            FillWinnerGroups(decision, brainGroups);
                        BrainRemember(world, npc, candidate, brainGroups.AsSpan(BrainState.Groups, BrainState.Groups), now, justCompleted);
                        if (LivingWorld.Simulation.Observation.BrainDecisionTally.Diagnose) // AD-160: sonda, só o brain-trace liga
                            ProbeBrain(npc, DecisionContextBuilder.Build(world, npc, now, provisionTargetDays: provision.TargetDays * PsycheMechanic.HoardFactor(world, npc, now),
                                foodUnitPrice: provision.FoodPrice, shopperOut: provision.ShopperOut, foodStallKnownEmpty: provision.FoodStallEmpty, marketDanger: provision.Danger),
                                rules, world.EconomyRules, continuityAction,
                                EligibilityOf(world, npc), candidate, now);
                    }

                    probe?.Urgent(decision.Terms, decision.Action, candidate);
                    if (logTrace)
                        world.CognitionLog.Record(npc.Id, now, decision.Trace);
                }
                else if (LivingWorld.Simulation.Crime.CivicDuty.Now(world, npc, now, justCompleted) is { } duty) (candidate, buySource, civic) = (duty, 2, true); // #1020: a ronda e a corte
                else
                {
                    // despensa baixa para a distância do mercado: quem tem dinheiro vai repor sem esperar a sede (à noite dorme)
                    // a rotina só é consultada aqui: quem decide por urgência ou por controlador não a lê
                    candidate = NonUrgentCandidate(
                        world, npc, PlanNow(world, npc, routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage), waits, now), stage, marketIndex);
                    buySource = 2;
                    // #281: o ritmo da pessoa (sono, luz, cronotipo, hábito, cônjuge, compromisso) decide a cama e o ócio; a rotina só cobre trabalho e as demais ações (não há faixa de sono nem de convívio por hora do relógio)
                    if (candidate is ActionType.Idle or ActionType.Socialize or ActionType.Sleep && npc.ControlledAction is null && LivingWorld.Simulation.Objects.Rhythm.Applies(world, npc))
                        candidate = npc.CurrentAction == ActionType.Sleep || LivingWorld.Simulation.Objects.Rhythm.WantsBed(world, npc, nowMs) || LivingWorld.Simulation.Objects.RestedWake.StaysInBed(world, npc, nowMs) ? ActionType.Sleep : ActionType.Idle; // #281: quem acordou descansada (o banheiro de madrugada) no escuro e perto da hora dela, em casa, volta a dormitar
                    // playtest 7: quem já descansou não volta a se deitar pela rotina (a noite acaba quando o sono enche ou na hora de acordar; sem isto recomeçava o sono a cada hora)
                    if (candidate == ActionType.Sleep && npc.SleepRecoverPerHour > 0 && npc.ControlledAction is null
                        && npc.SleepNeed.ValueAtMs(nowMs) >= LivingWorld.Simulation.Objects.RestedWake.ReBedLevel(world, npc)
                        && !LivingWorld.Simulation.Objects.RestedWake.StaysInBed(world, npc, nowMs)) // #280: com o bloco `wake` só volta à cama se o sono caiu de verdade
                        candidate = ActionType.Idle;
                    if (workHour) { diag.NonUrgentAtWork++; if (candidate == ActionType.Buy) diag.RestockAtWork++; }
                    var beforeMood = candidate;
                    candidate = MoodShapesRoutine(world, ctx, npc, candidate, now, out bool byBody); // AD-138: luto e vergonha recolhem
                    var afterMood = candidate; // #143
                    // #147: quem o luto ou a vergonha recolheu fica recolhido; fora disso, a necessidade baixa escolhe o tempo livre
                    // #149: a hora do costume a que foi chamado é compromisso, não tempo livre: nem o que falta por dentro nem o gosto de ficar no posto a desfaz
                    bool atCustom = npc.Invitation is not null && candidate == ActionType.Socialize && LivingWorld.Simulation.Behavior.Needs.Customs.PlaceNow(world, npc) is not null;
                    if (innerNeeds is not null && candidate == beforeMood && !atCustom) candidate = InnerNeeds.ShapeRoutine(world, innerNeeds, ctx, npc, candidate, justCompleted, now);
                    bool bySelf = candidate != afterMood; // #143: o que falta por dentro escolheu; a ceia, logo abaixo, é costume da casa
                    if (candidate is ActionType.Sleep && SupperBeforeSleep(world, npc, catalog, now)) candidate = ActionType.Eat; // AD-157b
                    if (workHour && candidate != beforeMood) diag.MoodAtWork++;
                    var beforeBrain = candidate;
                    if (brainOn && !atCustom) candidate = BrainWeighsRoutine(world, npc, candidate, now, justCompleted, catalog, stage); // AD-160b: tempo livre
                    if (world.DecisionProbe is { Listening: true } probe) probe.Calm(beforeMood, afterMood, byBody, bySelf: bySelf || candidate != beforeBrain); // #143
                    if (!atCustom) candidate = TalksOnlyWithSomeone(world, npc, beforeBrain, candidate, now); // #1428
                }

                if (npc.ControlledAction is null && WashComesFirst(world, npc, candidate, justCompleted, now) && FetchesWashWater(world, npc, marketIndex)) candidate = ActionType.Buy; // #1223
                if (SelfCare.SupperBeforeBed(world, npc, candidate, catalog, stage, now)) candidate = ActionType.Eat; // #999
                if (MealTimeAtHome(world, npc, candidate, now)) candidate = ActionType.Eat; // AD-157b
                if (npc.ControllerId is null && (candidate is ActionType.Idle or ActionType.Socialize) && LivingWorld.Simulation.Objects.CriticalNeeds.HungryAwayFromPantry(world, npc, nowMs)) candidate = ActionType.Eat; // #1147
                candidate = LivingWorld.Simulation.Objects.BodySymptoms.Constrain(world, npc, candidate, nowMs); // #320: a náusea tira a vontade de comer, a febre pede deitar
                if (npc.ControlledAction is null && HouseHungerSendsShopper(world, npc, candidate, now)) candidate = ActionType.Buy; // AD-184, #1215
                if (candidate == ActionType.Sleep && npc.ControlledAction is null && SelfCare.AnswersCall(world, npc, now) is { } answer) candidate = answer; // #1292
                else if (urgent) SelfCare.WakesSomeone(world, npc, now);
                // #191: na carestia, a fome de quem não tem comida nem como comprar vai à cozinha do celeiro, a qualquer hora em que chame
                if (world.Dearth is { Over: not null }) LivingWorld.Simulation.Economy.Relief.DearthKitchen.Hears(world, npc);
                bool toKitchen = world.Dearth is not null && npc.ControlledAction is null
                    && LivingWorld.Simulation.Economy.Relief.DearthKitchen.Outweighs(world, npc, now, candidate, urgent)
                    && LivingWorld.Simulation.Economy.Relief.DearthKitchen.Calls(world, npc, now) is not null;
                if (toKitchen) candidate = ActionType.Eat;
                var beforeSteps = candidate;
                candidate = ApplyPerception(world, npc, candidate);
                // #831: quem perdeu a casa não foge de quem está fraco ao lado: segue com o que escolheu. A fuga, refeita a cada despertar, o prendia parado até morrer de sede
                // com água consigo, ou o levava da venda para o abrigo e de volta, dia e noite, sem comprar a comida que havia; e a fraqueza dele assustava o seguinte
                if (candidate == ActionType.Travel && beforeSteps != ActionType.Travel && npc.Household is { } lost && world.FindHousehold(lost) is { LostHome: true })
                    candidate = beforeSteps;
                if (workHour && !urgent && candidate != beforeSteps) diag.PerceptionAtWork++;
                beforeSteps = candidate;
                candidate = ConstrainByDevelopment(world, npc, candidate);
                if (workHour && !urgent && candidate != beforeSteps) diag.DevelopmentAtWork++;
                // só quem já decidiu buscar comida ou água (comer, comprar) pensa em furtar: o resto das decisões urgentes não paga a conta
                // AD-166: o furto também passa pelo marco (Steal pede cognição social); antes entrava depois dele e a criança furtava
                if (!toKitchen && urgent && candidate is ActionType.Eat or ActionType.Buy && npc.ControlledAction is null && world.TheftRules.Enabled
                    && ConstrainByDevelopment(world, npc, ActionType.Steal) == ActionType.Steal && TheftResolver.Wants(world, npc, now))
                    candidate = ActionType.Steal; // fome sem comida nem como comprar + temperamento + algo a levar (AD-150)
                var sickAware = LivingWorld.Simulation.Health.SickBehavior.Constrain(world, npc, candidate, now); // de cama ou cuidando (AD-137)
                if (workHour && !urgent && sickAware != candidate) { if (sickAware == ActionType.Idle) diag.CareAtWork++; else diag.SickAtWork++; }
                // a cama troca a ação (comer, comprar) depois do marco: a troca também passa pelo desenvolvimento (AD-140). A
                // criança de cama que não pode ir comprar come (o plano de comida usa a despensa e a compra assistida), em vez
                // de ficar parada e morrer de sede com água em casa
                candidate = sickAware == candidate ? candidate
                    : sickAware == ActionType.Buy && ConstrainByDevelopment(world, npc, ActionType.Buy) != ActionType.Buy
                        ? ConstrainByDevelopment(world, npc, ActionType.Eat)
                        : ConstrainByDevelopment(world, npc, sickAware);
                if (candidate == ActionType.Socialize && npc.ControllerId is null && LivingWorld.Simulation.Extraordinary.Study.StudyShift.Company(world, npc)) candidate = ActionType.Work; // #1371: na hora do posto, a gente que se quer ver está lá
                // #151: último terço da gestação, resguardo, velhice e dia de cuidar tiram do trabalho
                if (candidate == ActionType.Work && npc.ControlledAction is null && LivingWorld.Simulation.Population.Family.HouseholdCare.KeepsFromWork(world, npc, now)) candidate = ActionType.Idle;
                // #298: a casa do sandbox compra pela ida ao mercado (Groceries); a ida à banca da vila (AD-148) a deixava em Buy sem fim
                // #404: e quem está na cama ou a caminho dela segue para a cama (a compra é do OnWake, com o mercado aberto): com a despensa vazia e a fome urgente, o "à toa" tirava da cama, hora após hora, quem não tinha como comprar
                if (candidate == ActionType.Buy && npc.ControlledAction is null && LivingWorld.Simulation.Objects.Groceries.Handles(world, npc))
                    candidate = LivingWorld.Simulation.Objects.CriticalNeeds.RulesOf(world) is { SleepFirst: not null } && LivingWorld.Simulation.Objects.Rhythm.Applies(world, npc)
                        && (npc.CurrentAction == ActionType.Sleep && npc.SleepNeed.ValueAtMs(nowMs) < LivingWorld.Simulation.Objects.ObjectUse.RestedLevel(world, npc) || LivingWorld.Simulation.Objects.Rhythm.WantsBed(world, npc, nowMs)) ? ActionType.Sleep : ActionType.Idle;

                if (LivingWorld.Simulation.Cities.Visits.CityVisits.Any(world)) candidate = LivingWorld.Simulation.Cities.Visits.CityVisits.Steer(world, ctx, npc, candidate, now); // #204: quem está numa visita a outra cidade segue nela
                if (caring) candidate = LivingWorld.Simulation.Players.BodyCare.Limit(candidate); // #908: trabalhar, conversar e usar poder são do jogador

                LivingWorld.Simulation.Objects.SocialOuting.Look(world, npc, nowMs, marketIndex); // #378: o que a pessoa vê no lugar de ver gente (a espera sem ninguém, a desistência)
                if (world.Careers is { Outings.Count: > 0 }) LivingWorld.Simulation.Objects.PastimeOuting.Look(world, npc, nowMs); // #297: a chegada ao largo, a estada, a volta
                bool lesson = !civic && npc.Invitation is not null && !(urgent && candidate == ActionType.Idle) && LivingWorld.Simulation.Extraordinary.Study.StudyLessons.Calls(world, npc, candidate, nowMs); // #1371: a hora da aula vem antes do lazer, dos cuidados da casa e do fim do turno; urgência com "à toa" é fome ou sede de quem espera o mercado
                if (lesson) candidate = ActionType.Socialize;
                // #242: quem está de folga sai; quem deixou o turno por humor, corpo ou cuidado de doente (a rotina diz trabalho) fica onde está
                _onDuty = civic || !lesson && candidate is ActionType.Idle or ActionType.Socialize && world.StreetRules.AfterWorkOutings && !LivingWorld.Simulation.Players.Aftershock.KeepsFromWork(world, npc)
                    && (routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage)) == ActionType.Work;
                // #426: quem quer conversar fora de casa e não está na hora do turno pode sair atrás de companhia de onde está (a casa do conhecido, o largo, a casa com a família)
                _offDutyAway = candidate == ActionType.Socialize && npc.Household is { } offHh && world.FindHousehold(offHh) is { } offHome && npc.CurrentLocation != offHome.Location
                    && (routineNow ??= RoutineWithCommuteLead(world, npc, catalog, stage)) != ActionType.Work
                    ? (world.CacheKey, npc.Id.Value, world.CurrentDate.TotalMilliseconds) : default;
                // #255: sem nada urgente, quem ninguém conduz e está à toa em casa cuida das necessidades do catálogo (banho, vaso, TV) pelos usos dos objetos,
                // antes de sair a passeio ou de se deitar (quem vai dormir passa no vaso)
                // #258: o parceiro fora de casa com uma necessidade da casa urgente (bexiga, higiene) volta para ela: o destino é a cama da casa, e lá o cuidado acontece
                if (npc.ControllerId is null && npc.ExtraNeeds is not null && candidate is ActionType.Idle or ActionType.Socialize && !lesson && CareCallsHome(world, npc, nowMs))
                    candidate = ActionType.Sleep;
                // #258: a casa que a pessoa mantém (luz ao escurecer, apagar ao dormir ou sair, preparar a refeição) pelos usos do catálogo
                // #872: quem larga a ida no meio para onde está, e o que escolheu começa dali (a volta para casa é uma ida nova). Antes o corpo voltava num tick à célula de onde tinha saído
                if (fine && OnTheRoad(world, npc) && (justCompleted || BreaksOff(world, npc, candidate, marketIndex)) && StopOnTheWay(world, ctx, npc, nowMs, occupancy)
                    && LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.DownAtMs(world, npc) is var landing && landing > nowMs)
                {
                    world.ReplaceNpcWakeAtMs(npc.Id.Value, landing); // ADR-0073: ia voando: desce ali e decide no chão
                    continue;
                }
                bool tended = !lesson && !urgent && npc.ControllerId is null && LivingWorld.Simulation.Objects.HomeTending.Applies(world)
                    && LivingWorld.Simulation.Objects.HomeTending.TryTend(world, ctx, npc, candidate,
                        world.Lights is not null && candidate != ActionType.Sleep && RefineForLocation(world, npc, candidate, marketIndex) == ActionType.Travel);
                // AD-322: o interruptor é instantâneo (o uso acaba ao chegar à peça): quem acendeu a luz ao lado de onde está segue no mesmo despertar (o cuidado, o passatempo, a conversa). Antes o gesto
                // gastava o despertar e o próximo só vinha um checkMin depois: dez minutos de pé ao lado da TV, e a noite partida em sentadas. Dado: AutoLight.goOnAfterSwitch
                if (tended && npc.BodyTask is null && npc.UseQueue is not { Count: > 0 } && world.ObjectCatalog?.Needs?.AutoLight is { GoOnAfterSwitch: true }) tended = false;
                // #404: a casa sem o que comer: a ida ao mercado vem antes do cuidado que pode esperar (o banho, a roupa, a TV); o crítico do corpo vem antes dela. Quem acabou de
                // levantar descansado (o sono completou neste despertar) já está de pé: com o mercado aberto vai agora, em vez de perder a última hora dele para a conversa
                // #317: no vendaval ninguém sai para a compra, salvo quem está à beira de morrer ou sai por quem está
                bool shopped = !lesson && !tended && !(gale && LivingWorld.Simulation.Climate.Gales.Shelters(world, npc, now)) && (npc.ControllerId is null || LivingWorld.Simulation.Objects.CriticalNeeds.FreeBody(world, npc)) && npc.ExtraNeeds is not null && candidate is ActionType.Idle or ActionType.Socialize or ActionType.Sleep && (npc.CurrentAction != ActionType.Sleep || justCompleted)
                    && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc) && !LivingWorld.Simulation.Objects.ObjectUsage.HasCriticalNeed(world, npc, nowMs, LivingWorld.Simulation.Objects.Groceries.CriticalFirst(world, npc, nowMs))
                    && LivingWorld.Simulation.Objects.Groceries.ShopsFirst(world, ctx, npc, nowMs, woke: justCompleted && npc.CurrentAction == ActionType.Sleep);
                // #412 (bedtime.chain): de hora em hora a rotina da noite cabe na hora: o cuidado seguinte começa quando o anterior acabou, e só o que passa de agora ocupa a próxima
                bool bedChain = candidate == ActionType.Sleep && LivingWorld.Simulation.Objects.ObjectUsage.Chains(world, npc, nowMs);
                // #1147: a necessidade crítica também não espera a hora cheia: quem passou a hora à toa em casa vai ao vaso assim que ele vaga, e come em seguida
                long freeMs = bedChain ? npc.StepReadyAtMs : LivingWorld.Simulation.Objects.ObjectUsage.PressingSinceMs(world, npc, nowMs) ?? nowMs;
                bool cared, caredBefore;
                int chained = 0;
                do
                {
                    cared = tended || shopped || !lesson && npc.ExtraNeeds is not null && npc.ControllerId is null && (candidate == ActionType.Sleep ? npc.SleepAt(now) > 15 && npc.CurrentAction != ActionType.Sleep && !LivingWorld.Simulation.Objects.CriticalNeeds.LateForBed(world, npc, nowMs) && !LivingWorld.Simulation.Objects.CriticalNeeds.BackToBed(world, npc, nowMs) : !urgent || LivingWorld.Simulation.Objects.ObjectUsage.HasCriticalNeed(world, npc, nowMs))
                        && candidate is ActionType.Idle or ActionType.Socialize or ActionType.Sleep
                        && LivingWorld.Simulation.Objects.ObjectUsage.TryCare(world, ctx, npc, candidate == ActionType.Sleep ? 25 : 0,
                            candidate == ActionType.Sleep ? LivingWorld.Simulation.Objects.CriticalNeeds.RulesOf(world)?.Bedtime?.Before : null, // #271: antes de deitar, o que o dado manda (vaso, banho)
                            candidate == ActionType.Sleep && LivingWorld.Simulation.Objects.CriticalNeeds.RulesOf(world) is { SleepFirst: not null, Seek: { } bodySeek } && LivingWorld.Simulation.Objects.CriticalNeeds.ShouldBeInBed(world, npc, nowMs) ? bodySeek : null, chained); // #396: na hora da cama, a TV espera
                    // #396: passada a rotina da noite (bedtime.routineMin), o pijama ainda vem antes da cama (a rotina não começa outro cuidado, mas ninguém deita de roupa do dia)
                    if (!cared && candidate == ActionType.Sleep && npc.CurrentAction != ActionType.Sleep && npc.ControllerId is null && npc.ExtraNeeds is not null && npc.Wardrobe is not null
                        && LivingWorld.Simulation.Objects.CriticalNeeds.LateForBed(world, npc, nowMs) && LivingWorld.Simulation.Objects.Wardrobe.TryDress(world, ctx, npc, nowMs, forBed: true) is not null)
                        cared = true;
                    // #301: o vaso ocupado (o cônjuge) na hora de deitar: espera a vez à toa em vez de deitar com a bexiga abaixo do bedtime.before e levantar de madrugada
                    if (!cared && candidate == ActionType.Sleep && npc.CurrentAction != ActionType.Sleep && npc.ControllerId is null && npc.ExtraNeeds is not null && npc.SleepAt(now) > 15
                        && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc) && LivingWorld.Simulation.Objects.ObjectUsage.WaitsTurnBeforeBed(world, npc, LivingWorld.Simulation.Objects.CriticalNeeds.RulesOf(world)?.Bedtime?.Before))
                        cared = true;
                    // #384: o guarda-roupa ocupado na hora de deitar (o cônjuge se trocando): espera a vez do pijama à toa em vez de deitar de roupa do dia
                    if (!cared && candidate == ActionType.Sleep && npc.CurrentAction != ActionType.Sleep && npc.ControllerId is null && npc.ExtraNeeds is not null && npc.Wardrobe is not null && npc.SleepAt(now) > 15
                        && LivingWorld.Simulation.Objects.Wardrobe.WaitsToDress(world, npc, nowMs))
                        cared = true;
                    // #397: o banho de antes da cama não veio (nem a vez dele): indo deitar, o pijama vem agora (o banho, quando vem, vem antes do pijama: uma troca só)
                    if (!cared && candidate == ActionType.Sleep && npc.CurrentAction != ActionType.Sleep && npc.ControllerId is null && npc.ExtraNeeds is not null && npc.Wardrobe is not null
                        && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc) && LivingWorld.Simulation.Objects.Wardrobe.HeldForShower(world, npc, nowMs)
                        && (LivingWorld.Simulation.Objects.Wardrobe.WaitsShowerRoom(world, npc, nowMs) || LivingWorld.Simulation.Objects.Wardrobe.TryDress(world, ctx, npc, nowMs, forBed: true) is not null)) // #410: o banheiro trancado: espera a vez do banho
                        cared = true;
                    // #369: cuidado o que vem antes da cama, quem vai deitar em casa propõe o carinho a quem dorme com ele (o dado: Social.interactions[].initiative.bedtime); o sono
                    // urgente é a própria hora de deitar (outra urgência já trocou a cama por comer ou beber)
                    if (!cared && candidate == ActionType.Sleep && npc.CurrentAction != ActionType.Sleep && npc.ExtraNeeds is not null && world.ObjectCatalog?.Social is not null
                        && (npc.ControllerId is null || LivingWorld.Simulation.Objects.CriticalNeeds.FreeBody(world, npc)) && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc))
                        cared = LivingWorld.Simulation.Objects.SocialInteractions.TryBedtime(world, ctx, npc);
                    // #268: o corpo que o jogador conduz, sem ordem, com a necessidade crítica: o aviso e o livre-arbítrio (se cuida sozinho, como no Sims)
                    // #275: quem ninguém conduz, em casa e à toa, decide e se cuida pelo MESMO caminho (aviso à parte): a hora de deitar, o que procura abaixo do seek, o crítico, a conta; não há regra só de jogador
                    // #277: a "rotina de trabalho" de quem tem emprego com turno é só o pano de fundo até a hora de sair (o turno o leva): em casa, ele cuida de si e come antes de sair, em vez de ficar parado "indo trabalhar"
                    bool beforeShift = npc.ControllerId is null && npc.ExtraNeeds is not null && LivingWorld.Simulation.Objects.HomePlan.CaresDuring(world, candidate)
                        && !(candidate == ActionType.Work && LivingWorld.Simulation.Extraordinary.Study.StudyShift.Works(world, npc, now) && !LivingWorld.Simulation.Objects.ObjectUsage.HasCriticalNeed(world, npc, nowMs)); // #1371: a hora do posto chegou: sai // #278: o dado (DayPlan.careDuring) diz em que rotina quem está em casa ainda se cuida; nada escondido
                    // #301: quem sai da cama direto para o turno levanta primeiro (o cuidado de quem dorme não procura nada): passa no banheiro e no que a antecipação pede antes de sair, em vez de levar a bexiga da noite para o trabalho
                    if (beforeShift && candidate == ActionType.Work && npc.CurrentAction == ActionType.Sleep && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc))
                        npc.SetCurrentActionAtMs(ActionType.Idle, nowMs);
                    caredBefore = cared; // pela procura (TryCare/TryTend): o OnWake abaixo não roda
                    if (!cared && !lesson && npc.ExtraNeeds is not null && (npc.ControllerId is not null || (candidate is ActionType.Idle or ActionType.Socialize or ActionType.Sleep or ActionType.Eat || beforeShift) && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc))
                        && LivingWorld.Simulation.Objects.CriticalNeeds.OnWake(world, ctx, npc, nowMs)) cared = true;
                    if (!cared || freeMs >= nowMs || ++chained > MaxChainedCares || npc.BodyTask is null || !LivingWorld.Simulation.Objects.ObjectUsage.FollowOn(world, ctx, npc, freeMs, nowMs)) break;
                    freeMs = bedChain || LivingWorld.Simulation.Objects.ObjectUsage.PressingSinceMs(world, npc, nowMs) is not null ? npc.StepReadyAtMs : nowMs;
                    tended = shopped = false;
                }
                while (true);
                // #263: rever os desejos (HomePlan.Goals) não ocupa o corpo: quem em casa já escolheu o que fazer pela procura também os pesa neste despertar (a mesma regra do OnWake). Antes só quem ficava à toa
                // sem nada a procurar revia: quem chegava do turno e emendava banho e TV nunca pesava a diversão baixa da volta
                if (caredBefore && npc.ControllerId is null && npc.ExtraNeeds is not null && LivingWorld.Simulation.Objects.HomePlan.Of(world) is not null && LivingWorld.Simulation.Objects.CriticalNeeds.FreeWill(world, npc))
                    LivingWorld.Simulation.Objects.HomePlan.Goals(world, ctx, npc, nowMs);
                if (!cared && !lesson && !urgent && candidate is ActionType.Idle or ActionType.Socialize && world.Careers is { Outings.Count: > 0 }) cared = LivingWorld.Simulation.Objects.PastimeOuting.Enjoy(world, ctx, npc); // #1371: na taverna que escolheu, pede o que quer
                // #259: sem nada a cuidar, quem está só e à toa procura companhia (interação social do catálogo, o mesmo caminho do jogador)
                if (!cared && !lesson && !urgent && npc.ControllerId is null && candidate is ActionType.Idle or ActionType.Socialize && world.ObjectCatalog?.Social is not null)
                    cared = LivingWorld.Simulation.Objects.SocialInteractions.TryInitiate(world, ctx, npc) // #272: sem a quem chamar em casa, o vizinho; #357: só e com a companhia abaixo da linha do dado, a procura já é a decisão de ir
                        || !gale && !civic && LivingWorld.Simulation.Objects.Visits.TryDecide(world, ctx, npc, planned: LivingWorld.Simulation.Objects.HomePlan.Lonely(world, npc, nowMs));
                // #297: o passatempo escolheu sair ao largo: este despertar é a ida, pela viagem da folga (o destino vem da saída guardada; a porta, a roupa e o caminho são os de sempre)
                if (cared && world.Careers is { Outings.Count: > 0 } && LivingWorld.Simulation.Objects.PastimeOuting.HeadsOut(world, npc) && npc.BodyTask is null) { cared = false; candidate = ActionType.Idle; }
                chosen = cared ? ActionType.Idle
                    : npc.ControllerId is not null && npc.ControlledAction == ActionType.Idle && !(caring && candidate != ActionType.Idle)
                    ? ActionType.Idle // #222: o corpo do jogador "à toa" fica onde está (não vai à toa em casa); o jogador o conduz
                    : ResolveWithStepCap(npc.Id.Value, candidate, world, npc, marketIndex, rules.MaxActionSelectionSteps);
                // #410: no mundo dos usos (eatByUse) comer em casa é um uso: a ação Eat que o motor escolhe para o corpo que se cuida sozinho vira a refeição ou o lanche do catálogo; sem uso que comece
                // (sem apetite, a mesa ocupada, nada que o uso coma) a pessoa fica à toa em casa. Antes a ação abstrata tirava uma refeição da despensa ao acabar, por fora do uso (e às vezes depois dele)
                if (chosen == ActionType.Eat && (npc.ControllerId is null || caring || LivingWorld.Simulation.Objects.CriticalNeeds.FreeBody(world, npc)) && LivingWorld.Simulation.Objects.CriticalNeeds.EatsByUse(world, npc)
                    && LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc))
                {
                    LivingWorld.Simulation.Objects.CriticalNeeds.EatByUse(world, ctx, npc, now, nowMs);
                    chosen = ActionType.Idle;
                }
                // #694: o choro de fome atendido: a conta de Comer só vê a comida da lista, e com o básico seco (arroz e feijão) sozinho na despensa a pequena chorava horas ao lado dos pais até a fome zerar.
                // Quem está ali com idade a serve pelo mesmo uso; sem nada que o uso coma, o choro continua
                else if (chosen == ActionType.Cry && npc.ControllerId is null && LivingWorld.Simulation.Objects.CriticalNeeds.EatsByUse(world, npc) && npc.Household is { } cradleId && world.FindHousehold(cradleId) is { } cradle)
                {
                    if (LivingWorld.Simulation.Objects.CriticalNeeds.AtHomeNow(world, npc))
                    {
                        if (LivingWorld.Simulation.Population.Family.ChildCare.CryAnswered(world, cradle, npc, now)
                            && LivingWorld.Simulation.Objects.CriticalNeeds.EatByUse(world, ctx, npc, now, nowMs) is not null) chosen = ActionType.Idle;
                    }
                    else if (LivingWorld.Simulation.Population.Family.ChildCare.MinderAtHome(world, cradle, npc)) (candidate, chosen) = (ActionType.Sleep, ActionType.Travel); // no quintal, a passos da porta: quem está em casa a traz para dentro
                }
                bool covering = false; // #317: o vendaval manda para debaixo de teto, ou segura quem já está
                if (LivingWorld.Simulation.Climate.Gales.Cover(world, npc, candidate, chosen, now) is { } cover)
                    (chosen, candidate, covering) = (cover, cover == ActionType.Sleep ? cover : ActionType.Idle, cover == ActionType.Travel);
                _onDuty = false;
                if (!lesson && chosen == ActionType.Socialize && candidate == ActionType.Socialize && IsRestless(world, npc)) (chosen, candidate) = (ActionType.Idle, ActionType.Idle); // #1428: sem aonde ir, não conversa sozinha
                // AD-184: a hora de beber (em casa, acordado ou indo deitar, a sede na linha da refeição): um copo do pote, sem trocar a ação
                if (chosen is not (ActionType.Eat or ActionType.Travel))
                    LivingWorld.Simulation.Economy.Supply.WaterFetch.SipAtHome(world, npc, chosen,
                        chosen == ActionType.Sleep ? Objects.ObjectUse.DurationHours(world, npc, ActionType.Sleep, catalog) : 0, now);
                // AD-185: em casa, com sede urgente e água na despensa, bebe antes de sair (a mudança de cidade levava a criança com
                // sede para uma viagem de um dia, ao lado da água de casa)
                if (chosen == ActionType.Travel && urgent && LivingWorld.Simulation.Economy.Supply.WaterFetch.ThirstyAtHomeWithWater(world, npc, now))
                    LivingWorld.Simulation.Economy.Supply.WaterFetch.DrinkFromPantry(world, npc, now); // só a água: a comida fica
                travelPurpose = chosen == ActionType.Travel
                    && (candidate is ActionType.Work or ActionType.Sleep or ActionType.Buy or ActionType.Eat or ActionType.Socialize
                        || (candidate == ActionType.Idle && world.StreetRules.AfterWorkOutings)) // #242: o passeio de quem está à toa
                    ? candidate
                    : covering ? ActionType.Idle : null;
                // #279 (P1-d): a intenção de ir atrás de companhia só vale enquanto a ação É a ida. Quem vai dormir, comer, trabalhar ou se cuidar largou a ida: o destino guardado ("Active" por dias) decidia saídas à toa
                // (CompanyTargetOf) e acordava o corpo pelo roteador de atenção. Vale para todo o mundo, na urgência ou fora dela; se a conversa ainda importa a utilidade a escolhe e fixa outra
                if (npc.IntentStatus == IntentStatus.Active && npc.CurrentIntent == ActionType.Socialize && chosen != ActionType.Socialize && !(chosen == ActionType.Travel && IsOutingPurpose(world, travelPurpose))) // chegar e conversar é o fim da ida: ApplySocialize a completa (invalidar antes registrava a saída bem-sucedida como falha)
                {
                    npc.InvalidateIntent();
                    world.InventionTally.IntentsDropped++;
                }

                if (justCompleted || chosen != npc.CurrentAction)
                {
                    if (!justCompleted && npc.CurrentAction == ActionType.Sleep && catalog.Rhythm?.Light is not null) RestForHoursSlept(world, npc, catalog, now, nowMs); // #606
                    if (npc.CurrentAction == ActionType.Work && npc.ExtraNeeds is not null) LivingWorld.Simulation.Careers.CareerWork.ClosePlain(world, npc, nowMs); // #279: o fim do turno fora da hora cheia paga o pedaço final
                    if (npc.CurrentAction == ActionType.Idle) FreeHands.Spend(world, npc, _skillsRules, nowMs); // #1428
                    departing = chosen == ActionType.Travel;
                    if (departing && candidate == ActionType.Eat) FeltHomeForMeal(world, npc); // AD-147: longe da despensa
                    if (departing && candidate == ActionType.Socialize && travelPurpose == ActionType.Socialize) world.InventionTally.CompanyTrips++;
                    // AD-179: o diarista que larga a jornada no meio (fome, sede, fim da rotina) conta as horas que fez no trecho
                    if (!justCompleted && LivingWorld.Simulation.Invention.FishingOuting.AtShore(world, npc))
                        LivingWorld.Simulation.Invention.FishingOuting.Clock(world, ctx, npc, npc.ActionStartedAtTick, now); // #176
                    else if (!justCompleted && npc.CurrentAction == ActionType.Work
                        && (npc.Employer is null || LivingWorld.Simulation.Cities.Streets.SiteWork.IsHelper(world, npc)))
                        LivingWorld.Simulation.Cities.Streets.SiteWork.Clock(world, ctx, npc, npc.ActionStartedAtTick, now);
                    if (candidate == ActionType.Buy && (departing || npc.CurrentAction != ActionType.Travel))
                    {
                        if (buySource == 1) world.PurchaseTally.BuyByUtility++;
                        else world.PurchaseTally.BuyByRestock++;
                    }
                    StartAction(world, ctx, npc, chosen, now, nowMs, fine);
                    // #353: quem começa a esperar ali mesmo (o turno acabou no mercado, a conversa no largo) olha em volta agora: o olhar de antes da decisão via o turno, e a espera sem
                    // ninguém só começava a contar no fim da ação de horas (sem a ida fantasma de 1–2 h que antes separava as ações, a desistência de #398 vale também para essa espera). Quem estava
                    // ao alcance pode ir embora ainda nesta hora (o turno que acabou junto): de hora em hora ela olha de novo na seguinte
                    if (chosen != ActionType.Travel) lookAgain = LivingWorld.Simulation.Objects.SocialOuting.Look(world, npc, nowMs, marketIndex);
                    if (chosen == ActionType.UsePower && pendingPower is not null)
                        npc.PendingPowerInvocation = pendingPower;
                    if (chosen is ActionType.Buy or ActionType.Eat)
                        EnsureFoodIntent(npc, chosen, now);
                }
            }

            if (npc.CurrentAction == ActionType.Travel)
                npc.SetTravelPurpose(travelPurpose);
            if (departing && travelPurpose == ActionType.Idle && fine && OutdoorsRulesFor(world, npc) is not null) StoppedOutdoors(world, npc, now, ctx); // #594: a parada na rua acabou ali
            if (departing && IsOutingPurpose(world, travelPurpose)) PinCompanyTarget(world, npc, now); // AD-186: o destino vale a ida toda
            if (npc.Arms is not null && (departing || npc.CurrentAction != ActionType.Travel)) LivingWorld.Simulation.Population.Family.ChildCare.OnDecided(world, ctx, npc); // #201: a saída que não aconteceu
            if (departing) TakeSmallChildren(world, ctx, npc, marketIndex, now); // #201: antes de arrumar a carga e de medir a ida
            if (departing && world.InventionOn) LivingWorld.Simulation.Invention.AirCrossing.OnDeparture(world, npc); // #178: o vento da saída decide o meio
            if (departing) PackOnDeparture(world, npc, marketIndex, now); // AD-147: ao sair de casa, leva o que a viagem vai pedir
            if (departing && LivingWorld.Simulation.Objects.SocialOuting.RulesOf(world) is not null) // #488: quem esperava gente ali com ela como a única companhia fica só a partir de agora
                LivingWorld.Simulation.Objects.SocialOuting.Left(world, npc, null, nowMs, marketIndex); // o destino só se pede se houver quem fica (custo)
            world.WakeCounters.RecordWake(npc.Id.Value, actionBefore, npc.CurrentAction, withoutEffect: !justCompleted && npc.ActionStartedAtTick == startedBefore);
            var held = npc.TravelStand;
            var leg = fine ? TravelLegNow(world, npc, marketIndex, reserve: true) : null;
            if (leg is { } aimed && (departing ? LeaveFromPose(world, npc, aimed.To) : TurnOnTheWay(world, ctx, npc, aimed.To, nowMs, held))) // #614: de onde o corpo está
            {
                if (world.InventionOn) LivingWorld.Simulation.Invention.AirCrossing.OnDeparture(world, npc); // #178: a ida nova sai dali, com o vento de agora
                leg = TravelLegNow(world, npc, marketIndex);
            }
            // #607: a ida para onde a pessoa já está não é viagem: a companhia está ali (AD-186), ou ela já chegou à casa nova da mudança e quer dormir. Faz ali mesmo agora; antes ficava "em viagem" sem sair do
            // lugar até o próximo despertar (20 min na conversa, 4 h na cama)
            // #614: o mesmo para quem está no canteiro para onde ia passear: o corpo já está lá, só o lugar de trabalho fica noutra célula (saltava para a porta da fazenda e voltava andando)
            bool there = departing && fine && leg is { } near && StandsAlready(world, npc, near.To, now, occupancy);
            if (there) leg = null;
            if (departing && fine && leg is null && (there || travelPurpose is ActionType.Socialize or ActionType.Sleep) && !ExtraordinaryLocomotion.Resolve(world, npc).HasModifier)
            {
                departing = false;
                StartAction(world, ctx, npc, travelPurpose ?? ActionType.Idle, now, nowMs, fine);
                npc.SetTravelPurpose(null);
                LivingWorld.Simulation.Objects.SocialOuting.Look(world, npc, nowMs, marketIndex);
            }
            // #151: quem conduz a mudança de cidade já chegou, mas a casa só muda na hora cheia: até lá todo destino é o da mudança, onde a pessoa já está. Espera ali à toa; antes quem queria ir
            // trabalhar ou comprar ficava "em viagem" sem perna até o próximo despertar (78 min, semente 11 da Vila)
            // o mesmo para quem busca a criança que ficou: por um instante o destino não é mais o da mudança, e a ida à toa acabava onde começou
            else if (departing && fine && leg is null && (AwaitsTheMove(world, npc) || rules.SelfCare is not null && TravelDestinationOf(world, npc, marketIndex) == npc.CurrentLocation))
            {
                departing = false;
                StartAction(world, ctx, npc, ActionType.Idle, now, nowMs, fine);
                npc.SetTravelPurpose(null);
            }
            // #872: no meio da ida, a vontade nova não tem para onde ir (o passeio sem lugar): larga a ida e fica à toa onde está; antes chegava ao destino velho e lá ficava "em viagem" até o próximo despertar (18 min)
            else if (!departing && fine && leg is null && OnTheRoad(world, npc) && StopOnTheWay(world, ctx, npc, nowMs, occupancy))
            {
                npc.SetTravelPurpose(null);
                LivingWorld.Simulation.Objects.SocialOuting.Look(world, npc, nowMs, marketIndex);
            }
            // #361: quem sai de casa a pé se veste na porta (no frio, o agasalho); #375: o caminho até a cama noutra célula da casa não é sair (antes a porta vestia a roupa da rua em quem ia deitar)
            if (departing && npc.Wardrobe is not null && LeavesHome(world, npc, leg?.To ?? TravelDestinationOf(world, npc, marketIndex))) LivingWorld.Simulation.Objects.Wardrobe.Door(world, npc, nowMs, to: TravelDestinationOf(world, npc, marketIndex)); // #388: o frio do destino também conta
            if (fine) // AD-197h: a chegada no instante do caminho em ms; a perna fica no viajante para a pose de cada tick
            {
                if (leg is { } planned)
                {
                    npc.SetTravelLeg(planned.To, planned.EndMs);
                    LivingWorld.Simulation.Players.HighSpeed.Departed(world, ctx, npc); // #1361
                    StepOutFor(world, npc, planned.To); // #371: a caminho de fora do prédio, já fora dele (a passada horária só o tirava na hora cheia)
                }
                NpcWakeScheduler.RescheduleAtMs(world, npc, rules, catalog, leg?.EndMs, stage);
            }
            else
            {
                var arrival = TravelArrival(world, npc, marketIndex);
                // #353: a ida de hora em hora que não ocupa a hora (segundos de caminho) chega agora: a pessoa é decidida de novo neste tick, já no destino,
                // e o despertar sai dessa decisão (agendar aqui seria conta jogada fora); a que ocupa horas grava a perna, e a pose de cada hora fica no caminho
                if (departing && arrival?.Tick == now && ArrivesThisHour(npc)) _arrivedNow.Add(npc);
                else
                {
                    NpcWakeScheduler.RescheduleAfterHour(world, ctx, npc, rules, catalog, now, arrival?.Tick, stage, lookAgain ? now + 1 : null);
                    if (departing) SetHourlyLeg(world, npc, arrival, now);
                }
            }
        }
    }

    /// <summary>#353: conta a ida instantânea da pessoa neste tick; falso passado o teto (<see cref="SameHourTrips"/>) e na ida sem motivo
    /// (a que sobra depois de #406, que manda a solidão crítica atrás de companhia: a fonte, a fuga, a vontade de sair de quem não está só): essa
    /// chega no próximo despertar, como antes, em vez de ir e voltar várias vezes no mesmo tick (decisões a mais sem nada mudar no mundo).</summary>
    private bool ArrivesThisHour(Npc npc)
    {
        if (npc.TravelPurpose is null) return false;
        int trips = _sameHour.GetValueOrDefault(npc.Id.Value);
        if (trips >= SameHourTrips) return false;
        _sameHour[npc.Id.Value] = trips + 1;
        return true;
    }

    /// <summary>O começo da pessoa que a decisão lê (<see cref="MemoryHint"/>): errar para mais ou para menos só muda o custo.</summary>
    private const int NpcBytes = 640;

    /// <summary>#353: o lote do tick e, depois dele, quem saiu e chegou dentro da mesma hora (a ida de segundos): a chegada e a ação do motivo
    /// (o turno, a compra, a cama) começam no tick da saída, pela mesma decisão de quem chega (até <see cref="SameHourTrips"/> idas por
    /// pessoa e tick; a seguinte chega no próximo despertar). A lista cresce enquanto é lida (por índice).</summary>
    private IEnumerable<Npc> WithSameHourArrivals(WorldState world, IReadOnlyList<Npc> batch)
    {
        long today = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        for (int i = 0; i < batch.Count; i++)
        {
            // #167 (custo): quem vem logo atrás na fila já vai sendo buscado na memória: primeiro a pessoa, depois o plano do dia dela
            if (i + 4 < batch.Count) MemoryHint.Fetch(batch[i + 4], NpcBytes);
            if (i + 2 < batch.Count) PersonalRhythm.Expect(world, batch[i + 2].Id, today);
            yield return batch[i];
        }
        for (int i = 0; i < _arrivedNow.Count; i++)
        {
            if (!_arrivedNow[i].IsAlive) continue;
            world.WakeCounters.RecordSameHourArrival();
            yield return _arrivedNow[i];
        }
    }

    /// <summary>Fase 21: rotina, percepção e controlador externo passam pelo mesmo marco que a utility. O marco vale para a <b>intenção</b>: a
    /// viagem ou compra que o refino de local acrescenta para atender uma intenção elegível (ir à cama, à comida) é assistida — quem não anda é levado. Ação cujo
    /// marco o NPC não alcançou vira Idle (sempre elegível). O choro por fome sai da utility, que é quem decide quando o bebê tem fome.</summary>
    internal static ActionType ConstrainByDevelopment(WorldState world, Npc npc, ActionType action)
    {
        // #532 (AD-375): abaixo da idade de ofício do período ninguém trabalha (NPC ou jogador): a ação de trabalho vira o à toa
        if (action == ActionType.Work && !world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))) return ActionType.Idle;
        var ontogeny = world.OntogenyRules;
        if (!ontogeny.Enabled || ontogeny.IsEligible(npc.Development, action)) return action;
        if (action == ActionType.Buy && SelfCare.BuysForSelf(world, npc)) return action; // #1229
        return ActionType.Idle;
    }

    /// <summary>O que a utility pode escolher: o que o desenvolvimento já alcançou (Fase 21) e, abaixo da idade de ofício do período
    /// (#532, AD-375), sem a ação de trabalho: a criança escolhe entre o que de fato pode fazer, não perde a vez para o trabalho.</summary>
    internal static ActionEligibility EligibilityOf(WorldState world, Npc npc)
    {
        var eligibility = LivingWorld.Simulation.Ontogeny.OntogenyMechanic.EligibilityFor(world.OntogenyRules, npc.Development);
        if (!eligibility.Allows(ActionType.Buy) && SelfCare.BuysForSelf(world, npc)) eligibility = eligibility with { BlockedMask = eligibility.BlockedMask & ~(1u << (int)ActionType.Buy) }; // #1229
        return world.PopulationRules.IsTradeAge(npc.AgeYears(world.CurrentDate))
            ? eligibility
            : eligibility with { BlockedMask = eligibility.BlockedMask | (1u << (int)ActionType.Work) };
    }

    internal static IReadOnlyList<Npc> TargetsForTick(WorldState world) => world.NpcWakeBatch;

    /// <summary>Só grava rastro quando o NPC está materializado (linha em
    /// <see cref="WorldState.Npcs"/>) e dentro do escopo observacional com detalhe cosmético
    /// pleno — ver <see cref="MaterializationSystem.HasFullCosmeticDetail"/>; nunca para pool
    /// agregado nem NPC aproximado (ex.: interior sem escopo de prédio).</summary>
    private static bool ShouldRecordCognitionTrace(WorldState world, Npc npc) =>
        world.FindNpc(npc.Id) is not null
        && MaterializationSystem.HasFullCosmeticDetail(world, npc);

    private static bool TryCompleteAction(
        WorldState world, Npc npc, NeedsRules rules, ActionCatalog catalog, long now, long nowMs,
        MarketIndex marketIndex, TickContext ctx, GroundOccupancy occupancy,
        Dictionary<CityId, long> cityPopulationCache, Dictionary<CityId, CityBounds> cityBoundsCache)
    {
        if (npc.CurrentAction is not { } action) return false;

        if (action == ActionType.Travel && TravelDestinationOf(world, npc, marketIndex) is { } destination && destination != npc.CurrentLocation
            && LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Reaches(world, npc, npc.CurrentLocation, destination)) // #184: sem ponte não se atravessa: a ida acaba onde está
        {
            var from = npc.CurrentLocation;
            var extraordinary = ExtraordinaryLocomotion.Resolve(world, npc);
            if (extraordinary.HasModifier && !world.FineTime) // ADR-0073: no passo fino a viagem por poder é em ms, como a de todos
            {
                var advance = ExtraordinaryLocomotion.Advance(
                    world, npc, destination, now, occupancy, extraordinary, ctx);
                if (npc.Arms is not null) LivingWorld.Simulation.Population.Family.ChildCare.OnMoved(world, npc, from, npc.CurrentLocation, now, occupancy); // #201
                return advance.Reached;
            }

            long walkMs = -1;
            var headed = destination; // onde a ida acaba: a água e o vento (#178) contam até lá, como na saída
            if (world.FineTime)
            {
                // AD-197h: no passo fino a viagem dura o caminho em ms (um trajeto curto leva minutos)
                var end = LivingWorld.Simulation.Cities.StandReservation.EndOf(world, npc, destination); // #772: até o posto guardado
                if (npc.TravelLegTo is { } heading && heading != end) return false; // #872: o destino mudou no caminho: ela vira onde está; a conta da ida nova pelo relógio da antiga a dava por chegada
                // #660: a ida gravada de hora em hora chega quando a perna diz (a pose anda por ela), e acerta a sobra na conta de hora em
                // hora: a pé (mesmo de quem voa agora) e sem o chão de dentro do lote, como foi cobrada na saída
                if (OnHourlyLegTo(npc, destination))
                {
                    if (nowMs < npc.TravelLegEndMs) return false;
                    walkMs = Mobility.TravelMs(world, npc, npc.TravelOrigin, destination, BodyMechanic.MovementCostMultiplier(world, npc), step: true);
                }
                else
                {
                    headed = end;
                    long tripMs = LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.TripMs(world, npc, npc.TravelOrigin, end);
                    if (nowMs - npc.ActionStartedAtMs < tripMs) return false;
                    LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.PayTrip(world, ctx, npc, tripMs); // ADR-0073: voar ou correr por poder custa
                }
            }
            else
            {
                // AD-197c: em ms; #353: de hora em hora, as horas cheias mais perto do caminho real com a sobra das idas de antes
                walkMs = Mobility.TravelMs(world, npc, npc.TravelOrigin, destination, BodyMechanic.MovementCostMultiplier(world, npc));
                if (Underway(nowMs, npc.ActionStartedAtMs, Mobility.HourlyTicks(world, npc, walkMs))) return false;
            }
            if (world.IsExtraordinaryConstructCell(destination)) return false;
            if (walkMs >= 0) Mobility.SettleHourlyTrip(npc, walkMs, nowMs - npc.ActionStartedAtMs); // #353: o cobrado a mais ou a menos fica para a próxima ida

            PayGround(world, ctx, npc, npc.TravelOrigin, destination, npc.ActionStartedAtMs, headed);
            if (world.InventionOn && world.InventionRules!.Cargo is not null) LivingWorld.Simulation.Invention.DesignSights.OnArrived(world, npc, destination); // #176: o que se vê ao chegar
            // #488: de hora em hora quem sai do posto segue nele durante a hora da ida (#353/#354); quem chega fora do prédio na mesma hora já não está nele. Antes a pose seguia a do posto e,
            // no fim do passeio, a pessoa "via" os colegas que saíam junto: não contava a espera sozinha e ficava as 2–3 h da conversa parada ali
            if (LivingWorld.Simulation.Objects.SocialOuting.LeavingWakes(world)) StepOutFor(world, npc, destination);
            MoveTracked(npc, destination, now, occupancy);
            if (npc.Arms is not null) LivingWorld.Simulation.Population.Family.ChildCare.OnMoved(world, npc, from, destination, now, occupancy); // #201
            LivingWorld.Simulation.Cities.StandReservation.Take(world, npc, destination); // #772: a viagem acabou no posto: está nele, comece o turno já ou não
            LivingWorld.Simulation.Climate.Gales.OnArrived(world, npc, destination); // #317: o abrigo cheio de gente
            LivingWorld.Simulation.Invention.Leavings.OnArrived(world, ctx, npc, destination); // AD-168: o espólio no caminho
            LivingWorld.Simulation.Economy.Supply.Freight.OnArrived(world, npc, destination); // #179: pega ou entrega o frete
            LivingWorld.Simulation.Economy.Supply.WaterFetch.OnArrived(world, ctx, npc, destination); // AD-185: fonte ou casa da ida de água
            LivingWorld.Simulation.Population.Presence.Encounters.OnArrived(world, ctx, npc, destination); // #68: o encontro
            if (IsOutingPurpose(world, npc.TravelPurpose)) LivingWorld.Simulation.Cities.Houses.OpenHouses.Serve(world, npc, now); // #186: chegou à mesa de alguém
            return true;
        }

        if (!(action == ActionType.Sleep && LivingWorld.Simulation.Objects.ObjectUse.Rested(world, npc, nowMs)) // playtest 7: descansou, acorda
            && (world.FineTime
                ? nowMs - npc.ActionStartedAtMs < LivingWorld.Simulation.Objects.ObjectUse.DurationMs(world, npc, action, catalog) // AD-197h
                : Underway(nowMs, npc.ActionStartedAtMs, LivingWorld.Simulation.Objects.ObjectUse.DurationHours(world, npc, action, catalog))))
            return false;

        // #222: o corpo do jogador não passeia nem anda sozinho no trabalho: quem o move é o jogador (walk)
        // #908: menos o que ele come, compra e dorme por conta própria, sem ordem: isso acaba e vale como para qualquer morador
        if (npc.ControllerId is not null && npc.ControlledAction == ActionType.Idle && !LivingWorld.Simulation.Players.BodyCare.Underway(world, npc)) return false;

        // Sem workplace real (Employer nulo), Work nunca fabrica deslocamento —
        // NPC bloqueado fica onde está em vez de "trabalhar" andando à toa sem destino nenhum.
        if (action is ActionType.Idle or ActionType.Socialize && world.StreetRules.AmbientStepsByHour)
        {
            // AD-192 (08c 146): o passeio e a conversa andam pelo relógio (os passos das horas que a ação durou), não um por ação
            int steps = AmbientSteps(npc.ActionStartedAtTick, now, world.StreetRules.AmbientStepsPerHour);
            for (int step = 0; step < steps; step++)
                MoveOneAmbientStep(world, npc, ctx, now, action, occupancy, cityPopulationCache, cityBoundsCache, step);
        }
        else if (action is ActionType.Idle or ActionType.Socialize
            || (action == ActionType.Work && npc.Employer is not null && !LivingWorld.Simulation.Cities.Streets.SiteWork.HelpingNow(world, npc)
                && !LivingWorld.Simulation.Invention.FishingOuting.AtShore(world, npc)
                && !LivingWorld.Simulation.Behavior.Needs.PersonalRhythm.FollowsTheLight(world, npc))) // #149: o turno da luz acaba no posto, de onde todos saem pelo mesmo caminho (o passo dava a cada um uma rota nova)
            MoveOneAmbientStep(world, npc, ctx, now, action, occupancy, cityPopulationCache, cityBoundsCache);

        // AD-142: a ação que a utilidade escolheu e o cérebro guardou ensina pelo alívio que deu
        bool learn = world.BrainOn && npc.Brain?.PendingAction == action;
        var felt = learn && !world.BrainRules!.ValuesSustenance ? FeltNow(world, npc, now) : default; // AD-160b: mede só no fim
        long startedAt = npc.ActionStartedAtTick;
        ApplyActionEffect(world, npc, action, marketIndex, now, ctx);
        if (LivingWorld.Simulation.Invention.FishingOuting.AtShore(world, npc))
            LivingWorld.Simulation.Invention.FishingOuting.Clock(world, ctx, npc, startedAt, now); // #176
        else if (action == ActionType.Work && (npc.Employer is null || LivingWorld.Simulation.Cities.Streets.SiteWork.IsHelper(world, npc)))
            LivingWorld.Simulation.Cities.Streets.SiteWork.Clock(world, ctx, npc, startedAt, now); // AD-179, AD-184 (ajudante)
        if (learn) BrainLearnOnCompletion(world, npc, action, felt, startedAt, now, ctx);
        return true;
    }

    /// <summary>AD-197c: a ação começada em <paramref name="startedMs"/> ainda não cumpriu <paramref name="hours"/> horas. Na hora cheia
    /// é a conta de antes em horas (<c>now - início &lt; duração</c>).</summary>
    internal static bool Underway(long nowMs, long startedMs, long hours) =>
        hours >= long.MaxValue / WorldMillis.PerHour || nowMs - startedMs < hours * WorldMillis.PerHour;

    /// <summary>AD-197c: no passo fino a ação começa no instante do tick (dentro da hora); de hora em hora, na hora cheia, como antes.</summary>
    private static void StartAction(WorldState world, TickContext ctx, Npc npc, ActionType action, long now, long nowMs, bool fine)
    {
        if (fine) StopOnTheWay(world, ctx, npc, nowMs); // #872: a ação que toma o lugar de uma ida em curso começa onde o corpo está
        bool lyingDown = action == ActionType.Sleep && npc.CurrentAction != ActionType.Sleep;
        if (lyingDown && npc.SleepRecoverPerHour > 0) // #273: a cama melhor recupera mais; #288: a taxa da noite vem da curva (quem deita mais cansado recupera mais depressa, a noite não cresce na proporção)
            npc.PrepareSleep(LivingWorld.Simulation.Objects.BedQuality.Factor(world, npc) * LivingWorld.Simulation.Objects.ObjectUse.NightFactor(world, npc, npc.SleepNeed.ValueAtMs(nowMs)));
        if (lyingDown && npc.Wardrobe is not null) LivingWorld.Simulation.Objects.Wardrobe.LieDown(world, npc, nowMs); // #416: deita de pijama (a cama de verdade, não o cochilo)
        if (fine) npc.SetCurrentActionAtMs(action, nowMs);
        else npc.SetCurrentAction(action, now);
        BiasMechanic.Began(world, npc, action, now); // #163: o hábito daquela parte do dia
        if (action == ActionType.Work) LivingWorld.Simulation.Invention.PrototypeBench.Begin(world, npc, npc.ActionStartedAtTick); // #196: a sessão na bancada
        if (lyingDown && npc.ExtraNeeds is not null && LivingWorld.Simulation.Objects.SleepPlace.Settle(world, npc, ctx)) // #314: deita na cama (ou cochila no sofá), não na célula do último uso
            LivingWorld.Simulation.Objects.Doors.LieDown(world, npc); // #325: quem deita fecha o quarto se há por quê (e o último tranca a porta da rua)
    }

    private static BrainMechanic.Felt FeltNow(WorldState world, Npc npc, long now) =>
        BrainMechanic.Feel(world, npc, now, world.EconomyRules.FoodResourceId, world.EconomyRules.WaterResourceId);

    /// <summary>Move e mantém `occupancy` coerente com a posição real dentro do mesmo tick — sem
    /// isso, um NPC que já andou nesta rodada continuaria "fantasma" na célula antiga pros
    /// próximos NPCs avaliados no mesmo `Tick` (ou "preso" na nova, bloqueando a si mesmo).</summary>
    /// <summary>População da cidade memoizada por tick — ver comentário no início de
    /// <see cref="Tick"/>.</summary>
    private static long PopulationOf(WorldState world, CityId city, Dictionary<CityId, long> cache)
    {
        if (!cache.TryGetValue(city, out var population))
            cache[city] = population = CityPopulationQuery.Population(world, city);
        return population;
    }
}
