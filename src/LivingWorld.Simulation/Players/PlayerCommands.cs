using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>Jogador é um NPC com controlador externo (Fase 25): encarnar só grava <see cref="Npc.ControllerId"/>; a ação pedida
/// substitui a escolha autônoma na <c>BehaviorDecisionSystem</c> e passa pela mesma resolução; sair é desaparecimento
/// (<see cref="Disappearance"/>, o mesmo caminho do NPC do motor que some), não congelamento. Encarnar quem estava sumido é a volta
/// tardia (<see cref="LateReturn"/>). Erros começam com <c>not_found:</c> ou <c>conflict:</c> para a borda mapear 404 e 409.</summary>
public static class PlayerCommands
{
    public const string NotFound = "not_found:";
    public const string Conflict = "conflict:";

    /// <summary>AD-197e: a pessoa possuída (posse comum) recusou a ordem; a borda responde 409 com o motivo e o mundo não muda.</summary>
    public const string Refused = "conflict: recusa:";

    /// <summary>Ações do catálogo que o jogador escolhe. <c>Travel</c> nasce da resolução de outra ação; <c>UsePower</c> (AD-196)
    /// exige um poder que o NPC porta, e a invocação sai da mesma lista de oportunidades do motor.</summary>
    public static readonly IReadOnlySet<ActionType> Choosable =
        new HashSet<ActionType>
        {
            ActionType.Eat, ActionType.Sleep, ActionType.Work, ActionType.Socialize, ActionType.Idle, ActionType.Buy, ActionType.UsePower,
        };

    /// <summary>Vínculo (0–100) a partir do qual alguém dá pela falta do desaparecido.</summary>
    public const double CloseBond = Disappearance.CloseBond;

    public static Result<Unit> Incarnate(WorldState world, TickContext ctx, NpcId npcId, string playerId,
        PossessionMode mode = PossessionMode.Common, bool chosen = false)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return Result<Unit>.Fail("playerId: obrigatório");
        var npc = world.FindNpc(npcId);
        bool own = npc is not null && PlayerAway.IsOwnCharacter(world, npc, playerId);
        if (npc is { IsAway: true }) // #63 (AD-366): fora do mundo só o dono o traz de volta, no mesmo lugar
        {
            if (!own) return Result<Unit>.Fail($"{NotFound} NPC fora do mundo");
            if (world.Multiverse?.IsAbsent(npc.Id) == true) return Result<Unit>.Fail($"{Conflict} {npc.Name} está em outro universo; volte por lá");
            if (ControlledBy(world, playerId) is not null) return Result<Unit>.Fail($"{Conflict} jogador já controla outro NPC");
            PlayerAway.Return(world, ctx, npc);
        }
        if (npc is null || !npc.IsAlive) return Result<Unit>.Fail($"{NotFound} NPC ausente ou morto");
        if (npc.ControllerId == playerId) return Result<Unit>.Ok(Unit.Value); // #271: reconectar com a mesma identidade recupera o corpo (a sessão caiu sem sair)
        if (npc.ControllerId is not null) return Result<Unit>.Fail($"{Conflict} NPC já tem controlador");
        if (ControlledBy(world, playerId) is not null) return Result<Unit>.Fail($"{Conflict} jogador já controla outro NPC");

        if (chosen && !own && world.Players.Enabled && npc.PlayerCharacterOf is null) // #1442: a vida escolhida no Modo carreira é personagem do jogador, como a que ele cria: não há outra pessoa ali, e ela espera a ordem dele
        {
            npc.MarkPlayerCharacter(playerId);
            own = true;
        }
        if (mode == PossessionMode.Common && !own && PossessionContest.Prevents(world, npc, ctx.CurrentTick)) // AD-197f: vontade forte não deixa entrar (#63: no próprio personagem não há outra vontade a vencer)
            return Result<Unit>.Fail($"{Refused} a vontade de {npc.Name} impede a posse");
        if (npc.DisappearedAtTick is not null) LateReturn.Apply(world, ctx, npc, LateReturn.ByPlayer); // voltar depois de sumido
        var result = npc.Incarnate(playerId);
        if (!result.IsSuccess) return result;
        // #63 (AD-366): o personagem próprio não é possuído: não há outra pessoa presa nem vontade a disputar
        if (!own && mode == PossessionMode.Full) npc.SetPossession(PossessionMode.Full, ctx.CurrentTick); // AD-197e: a pessoa fica presa
        else if (!own) PossessionContest.Begin(world, ctx, npc); // AD-197f: a disputa de vontade começa
        StopOnPossession(world, npc);
        if (own) // #1442: o que ele fazia antes de o jogador chegar (o fogão, a ida) não é ordem do jogador
        {
            PlayerTasks.Interrupt(world, ctx, npc);
            npc.SetUseQueue(null);
        }
        LivingWorld.Simulation.Extraordinary.Realtime.PowerCommands.StopCharge(world, ctx, npc); // #958: a carga que ele fazia sozinho não é ordem do jogador
        PlayerSettle.OutOfTheWall(world, ctx, npc); // #227: nunca preso na parede de um prédio (só o corpo conduzido; o sumiço não passa por aqui)
        PlayerSettle.FineToBody(world, npc); // #225: a pose fina de quando foi solto não vale mais: o corpo está onde o motor o pôs
        LivingWorld.Simulation.Objects.MoodMechanic.Hourly(world, npc, world.CurrentDate.TotalMilliseconds); // #262: quem o jogador conduz já nasce com os desejos do momento (a troca de corpo passa por aqui)
        if (world.Careers is not null) LivingWorld.Simulation.Careers.CareerWork.NoticeOnTakeover(world, npc, world.CurrentDate.TotalMilliseconds); // #267: o aviso do turno vale também para quem assume depois da hora
        // AD-196: encarnar não é fato do mundo (ninguém dentro dele percebe quem conduz): fica no registro de sessões do hospedeiro
        if (!world.Players.Enabled)
            ctx.LogEvent(WorldEventKind.PlayerIncarnated, $"{npc.Id.Value}|{playerId}", sourceSystem: "PlayerCommands");
        return result;
    }

    /// <summary>#252 (sandbox): troca de corpo. O jogador solta o NPC que conduz, sem sumir (a pessoa volta à vontade do motor, na casa e no
    /// trabalho dela; é o que <see cref="Logout"/> NÃO faz) e passa a conduzir <paramref name="targetId"/> no mesmo modo de posse. Uma peça só:
    /// se o alvo não pode ser tomado (morto, já conduzido, vontade que impede na posse comum) nada muda e o jogador continua no corpo de antes.</summary>
    public static Result<Unit> Switch(WorldState world, TickContext ctx, NpcId targetId, string playerId)
    {
        var current = ControlledBy(world, playerId);
        if (current is null) return Result<Unit>.Fail($"{NotFound} jogador não controla nenhum NPC");
        var target = world.FindNpc(targetId);
        if (target is null || !target.IsAlive) return Result<Unit>.Fail($"{NotFound} NPC ausente ou morto");
        if (target.Id == current.Id) return Result<Unit>.Fail($"{Conflict} jogador já controla este NPC");
        if (target.ControllerId is not null) return Result<Unit>.Fail($"{Conflict} NPC já tem controlador");
        if (world.Careers is not null && LivingWorld.Simulation.Careers.CareerWork.IsAway(world, target)) return Result<Unit>.Fail($"{Conflict} {target.Name} {AwayWords.Of(world, target)}"); // #263, #868: fora do mapa
        var mode = current.ControlMode ?? PossessionMode.Common;
        if (mode == PossessionMode.Common && PossessionContest.Prevents(world, target, ctx.CurrentTick))
            return Result<Unit>.Fail($"{Refused} a vontade de {target.Name} impede a posse");

        PossessionWill.Release(world, current, ctx.CurrentTick);
        PossessionContest.End(world, current, ctx.CurrentTick);
        ReleaseBody(world, current); // o corpo solto recomeça a escolha do motor (quem dormia segue dormindo)
        return Incarnate(world, ctx, targetId, playerId, mode);
    }

    /// <summary>#222: possuído, o corpo para o que fazia (a viagem, o trabalho, a refeição, o sono) e fica à toa esperando o jogador;
    /// antes a ação do motor seguia e o corpo "não parava". Só no caminho do jogador; o tick comum não muda.</summary>
    internal static void StopOnPossession(WorldState world, Npc npc)
    {
        TakeTheWheel(world, npc);
        if (world.Stranded is not null) LivingWorld.Simulation.Population.Family.StrandedChildren.CallOff(world, npc); // #201
        if (npc.CurrentAction != ActionType.Idle)
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        npc.SetControlledAction(ActionType.Idle);
        WakeNow(world, npc);
    }

    /// <summary><paramref name="action"/> nulo devolve a escolha ao motor. <paramref name="powerId"/> só vale com
    /// <see cref="ActionType.UsePower"/> e tem de ser um poder que o NPC porta.</summary>
    public static Result<Unit> Act(WorldState world, NpcId npcId, string playerId, ActionType? action, string? powerId = null)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null || npc.ControllerId != playerId) return Result<Unit>.Fail($"{NotFound} jogador não controla este NPC");
        if (ActRefusal(world, npc, action, powerId) is { } refused) return refused;
        bool caring = action != npc.CurrentAction && BodyCare.Underway(world, npc);
        npc.SetControlledAction(action, powerId);
        if (action == ActionType.Idle) BodyCare.Yield(world, npc); // #908: parar é parar: nem o cuidado segue, nem a refeição ou o sono ordenados viram cuidado
        else if (caring) BodyCare.Stop(world, npc); // #908: a ordem para na hora o que o corpo fazia por conta própria
        WakeNow(world, npc); // AD-197c: o corpo conduzido obedece no próximo tick fino, não na hora cheia
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Por que a ordem não vale para este corpo agora, sem mudar o mundo; nulo se vale.</summary>
    internal static Result<Unit>? ActRefusal(WorldState world, Npc npc, ActionType? action, string? powerId = null)
    {
        if (PossessedByPower(world, npc) is { } taken) return taken;
        // #220: chorar é a voz da criança pequena (chama quem cuida, como a de todo bebê); para os demais, fora do que se escolhe
        if (action is { } chosen && !Choosable.Contains(chosen) && !(chosen == ActionType.Cry && PlayerBody.IsSmallChild(world, npc)))
            return Result<Unit>.Fail("action: fora do que o jogador pode escolher");
        if (action == ActionType.UsePower && !world.Players.Enabled) return Result<Unit>.Fail("action: fora do que o jogador pode escolher");
        if (action == ActionType.UsePower && !Carries(world, npc, powerId))
            return Result<Unit>.Fail("powerId: o NPC não porta esse poder");
        return null;
    }

    /// <summary>AD-197c (ADR-0050, decisão 2): quem é tocado pelo jogador é despertado pelo evento, no próximo tick fino. De hora em
    /// hora nada muda (o despertar de sempre).</summary>
    internal static void WakeNow(WorldState world, Npc npc)
    {
        if (world.FineTime && npc.IsAlive) world.ReplaceNpcWakeAtMs(npc.Id.Value, world.CurrentDate.TotalMilliseconds + 1);
    }

    /// <summary>AD-197f: o controlador pediu <paramref name="action"/> e quem convive compara com o costume da pessoa.</summary>
    internal static void Witness(WorldState world, TickContext ctx, NpcId npcId, ActionType? action)
    {
        if (world.FindNpc(npcId) is { } npc) PossessionWitness.OnAction(world, ctx, npc, action);
    }

    /// <summary>AD-197f: quem possui tenta convencer a pessoa a ceder (posse comum): tira resistência, uma vez por hora.
    /// #209: cedendo, a pessoa lembra uma coisa que quem possui não sabia (a frase devolvida; nula se não falta nada).</summary>
    public static Result<string?> Persuade(WorldState world, TickContext ctx, NpcId npcId, string playerId)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null || npc.ControllerId != playerId) return Result<string?>.Fail($"{NotFound} jogador não controla este NPC");
        if (PossessedByPower(world, npc) is { } taken) return Result<string?>.Fail(taken.Error!);
        if (PossessionContest.Persuade(world, npc, ctx.CurrentTick))
            return Result<string?>.Ok(PossessorLore.Tell(world, npc)); // #209: cedeu: lembra uma coisa que quem possui não sabia
        return Result<string?>.Fail("persuade: sem disputa de vontade agora (posse plena, regra desligada ou já tentou nesta hora)");
    }

    /// <summary>AD-197g: o personagem do jogador possuído por poder não obedece a ele enquanto a outra vontade conduz o corpo; ele
    /// resiste pela mesma regra de qualquer pessoa (<see cref="PossessionContest"/>).</summary>
    internal static Result<Unit>? PossessedByPower(WorldState world, Npc npc) =>
        LivingWorld.Simulation.Extraordinary.Mechanics.ControlMechanic.IsPossessed(world, npc)
            ? Result<Unit>.Fail($"{Refused} outra vontade conduz o corpo de {npc.Name}")
            : null;

    private static bool Carries(WorldState world, Npc npc, string? powerId) =>
        !string.IsNullOrWhiteSpace(powerId)
        && world.ExtraordinaryCarriers.Any(c => c.CarrierId == npc.Id && c.PowerIds.Contains(powerId));

    public static Npc? ControlledBy(WorldState world, string playerId) =>
        world.Npcs.FirstOrDefault(n => n.IsAlive && n.ControllerId == playerId);

    /// <summary>AD-197e/197d: um passo na direção pedida (−1..1 em cada eixo): intenção, não posição. Parte de onde o corpo está agora
    /// (a pose: no meio da rota, se viajava) e o motor valida o chão (<see cref="PlayerGround.Step"/>: dentro do mapa, sem parede, entre
    /// fora e dentro só pela porta, sem gente na célula). Andar é tomar o rumo: a viagem do motor para ali e, sem ação pedida, o corpo
    /// fica à toa onde o jogador o deixou (<see cref="TakeTheWheel"/>). A recusa não muda o mundo.</summary>
    public static Result<Unit> Move(WorldState world, TickContext ctx, NpcId npcId, string playerId, int dx, int dy)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null || npc.ControllerId != playerId) return Result<Unit>.Fail($"{NotFound} jogador não controla este NPC");
        if (PossessedByPower(world, npc) is { } taken) return taken;
        if (dx is < -1 or > 1 || dy is < -1 or > 1 || (dx == 0 && dy == 0)) return Result<Unit>.Fail("move: direção inválida");
        var from = PlayerGround.PoseOf(world, npc);
        var target = new LivingWorld.Domain.Geography.CellCoord(from.X + dx, from.Y + dy);
        var valid = LivingWorld.Simulation.Visibility.PlayerMovementValidator.Validate(world, npc, target, from);
        if (!valid.IsSuccess) return valid;
        return Walk(world, ctx, npc, from, target);
    }

    /// <summary>AD-197j: o passo já validado no chão, no tempo do corpo: antes do fim do passo anterior é recusado (o mundo não muda);
    /// dado, a posição muda (dentro do prédio, no andar em que está), o próximo passo só vem depois do tempo deste
    /// (<see cref="PaceMs"/>) e andar gasta energia (sono) na medida desse tempo.</summary>
    internal static Result<Unit> Walk(WorldState world, TickContext ctx, Npc npc, LivingWorld.Domain.Geography.CellCoord from,
        LivingWorld.Domain.Geography.CellCoord to)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var rules = world.Players;
        if (rules.PaceOn && now < npc.StepReadyAtMs)
            return Result<Unit>.Fail(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"move: o corpo ainda está no passo anterior (faltam {npc.StepReadyAtMs - now} ms)"));
        if (LivingWorld.Simulation.Objects.Doors.Barred(world, ctx, npc, from, to) is { } barred) return Result<Unit>.Fail(barred); // #325: o banheiro trancado: bate e não entra
        long pace = rules.PaceOn ? PaceMs(world, npc, from, to) : 0;
        TakeTheWheel(world, npc);
        if (PowerMobility.AirOf(world, npc) is not null) return Result<Unit>.Ok(Unit.Value); // ADR-0073: tomou o corpo em pleno voo: antes do passo, desce
        var left = npc.CurrentLocation;
        npc.MoveTo(to, ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201: a que já está no colo segue com ele até em casa
        if (npc.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: { } origin })
            npc.MoveWithinBuilding(new LivingWorld.Domain.Geography.CellCoord(to.X - origin.X, to.Y - origin.Y));
        LivingWorld.Simulation.Objects.Doors.Step(world, ctx, npc, from, to); // #325: cruzou uma porta: a abre (ou fecha atrás de si) e os passos soam
        LivingWorld.Simulation.Cosmos.Landings.WalkedBy(world, ctx, npc); // #697: quem ele leva nos braços vai junto
        if (rules.PaceOn) npc.Step(now + pace, rules.StepSleep * pace / (double)WorldMillis.PerHour, now);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>AD-197j: quanto leva o passo de <paramref name="from"/> a <paramref name="to"/> para este corpo, pela mesma conta da viagem de
    /// qualquer NPC (<see cref="LivingWorld.Simulation.Emergence.Mobility.TravelMs"/>: o caminho e o terreno, o corpo e a saúde, a carga,
    /// o chão do dia), mais lento com sono abaixo de <see cref="PlayerRules.Tired"/> (até 1,5× com o sono em 0).</summary>
    public static long PaceMs(WorldState world, Npc npc, LivingWorld.Domain.Geography.CellCoord from, LivingWorld.Domain.Geography.CellCoord to)
    {
        long ms = LivingWorld.Simulation.Emergence.Mobility.TravelMs(world, npc, from, to,
            LivingWorld.Simulation.Behavior.Needs.BodyMechanic.MovementCostMultiplier(world, npc), LivingWorld.Simulation.Climate.WeatherNow.SlowsTravel(world, from, out _) && PlayerGround.Sheltered(world, from, to), step: true); // só confere o teto quando o tempo atrasaria o passo
        double sleep = npc.SleepAt(world.CurrentDate.TotalHours);
        double tired = 1 + Math.Max(0, world.Players.Tired - sleep) / Math.Max(1, world.Players.Tired) * 0.5;
        return (long)Math.Ceiling(ms * tired / LivingWorld.Simulation.Objects.BodySymptoms.WalkFactor(world, npc, world.CurrentDate.TotalMilliseconds)); // #320: a tontura deixa o passo mais lento
    }

    /// <summary>AD-197d/197j: o jogador conduz o corpo com as próprias pernas: a viagem em curso para onde ele está (a pose); no térreo a
    /// planta onde o motor o pôs é deixada (a posição passa a ser a célula do mundo), acima do térreo ele segue no andar; sem ação pedida,
    /// fica à toa em vez de o motor o mandar de volta para a rota.</summary>
    internal static void TakeTheWheel(WorldState world, Npc npc)
    {
        var road = LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.RoadOf(world, npc);
        PowerMobility.StopFlight(world, null, npc); // ADR-0073: quem viajava voando desce de onde está, nunca para dentro do prédio de baixo
        var pose = PlayerGround.PoseOf(world, npc);
        if (npc.CurrentAction == ActionType.Travel)
            npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        var left = npc.CurrentLocation;
        if (pose != left) npc.MoveTo(pose, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, world.CurrentDate.TotalHours); // #201
        if (npc.Interior is { Floor.Value: 0 }) npc.ExitBuilding();
        if (npc.ControlledAction is null) npc.SetControlledAction(ActionType.Idle);
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.PayRoad(world, null, npc, road); // #872: o que já andou da ida
        LivingWorld.Simulation.Invention.Hands.OnTheWayOut(world, npc); // #1228
    }

    /// <summary>AD-197e: golpe no alvo ao alcance (a mesma célula ou a vizinha) pelo mesmo caminho da briga de qualquer NPC
    /// (<c>Violence.Fight</c>: dano pela força, ferimento ou morte, testemunha, denúncia, justiça, mágoa, vingança). Na posse comum
    /// a pessoa recusa ferir quem ela valoriza muito (<see cref="PossessionWill"/>); na plena ela não recusa, mas sofre presa.</summary>
    public static Result<Unit> Strike(WorldState world, TickContext ctx, NpcId npcId, string playerId, NpcId targetId)
    {
        var done = StrikeWithResult(world, ctx, npcId, playerId, targetId);
        return done.IsSuccess ? Result<Unit>.Ok(Unit.Value) : Result<Unit>.Fail(done.Error!);
    }

    /// <summary>#234: o golpe com o que o cliente precisa (<see cref="StrikeResult"/>). O alcance é em metros e há recarga
    /// (<see cref="PlayerCombat.StrikeRefusal"/>, que fica no lugar do alcance de uma célula; <c>CombatTiming</c> desligado volta a ele e ao golpe imediato); o alvo
    /// atingido decide o que faz (<see cref="PlayerCombat"/>).</summary>
    public static Result<StrikeResult> StrikeWithResult(WorldState world, TickContext ctx, NpcId npcId, string playerId, NpcId targetId)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null || npc.ControllerId != playerId) return Result<StrikeResult>.Fail($"{NotFound} jogador não controla este NPC");
        if (PossessedByPower(world, npc) is { } taken) return Result<StrikeResult>.Fail(taken.Error!);
        if (world.FindNpc(targetId) is not { IsAlive: true } target || target.Id == npc.Id)
            return Result<StrikeResult>.Fail($"{NotFound} alvo ausente ou morto");
        // AD-197c: no passo fino o alcance é o da pose de agora (quem passa pela rua no meio da viagem está ao alcance)
        if (!world.Players.CombatOn && (LivingWorld.Simulation.Behavior.Decision.TravelPose.Reach(world, npc, target) > 1 || !HandReach.Touches(world, npc, target)))
            return Result<StrikeResult>.Fail("strike: alvo fora do alcance");
        if (!world.CrimeOn) return Result<StrikeResult>.Fail("strike: violência desligada no cenário");
        if (PlayerCombat.StrikeRefusal(world, npc, target) is { } tooFar) return Result<StrikeResult>.Fail(tooFar); // #234: metros e recarga

        if (HarmRefusal(world, npc, target, ctx.CurrentTick) is { } unwilling) return Result<StrikeResult>.Fail(unwilling);

        var result = PlayerCombat.Strike(world, ctx, npc, target); // fere pelo caminho da briga e o alvo decide a reação (#234)
        PossessionWitness.OnStrike(world, ctx, npc, target); // AD-197f: quem convive estranha
        if (!world.Players.CombatOn || result.Reaction == CombatReaction.None) WakeNow(world, target); // AD-197c: quem apanha reage já
        return Result<StrikeResult>.Ok(result);
    }

    /// <summary>O quanto ferir vai contra a pessoa conduzida: vínculo (AD-197e) e, com a disputa de vontade, também os valores (AD-197f). Na posse
    /// comum ela pode recusar (o motivo); na plena não recusa, mas a objeção fica gravada. Vale para o golpe e para o poder que fere.</summary>
    internal static string? HarmRefusal(WorldState world, Npc npc, Npc target, long tick)
    {
        double care = PossessionContest.On(world) ? PossessionContest.HarmWeight(world, npc, target) : PossessionWill.CareFor(world, npc, target);
        bool against = world.Players.Enabled && care >= world.Players.RefuseHarmCare; // LW_AD196=off: sem vontade na posse
        // AD-197f: na posse comum é uma disputa de vontade (valores, vínculos, cansaço, controle)
        if (npc.ControlMode != PossessionMode.Full && PossessionContest.Refuses(world, npc, target, tick))
            return string.Create(CultureInfo.InvariantCulture,
                $"{Refused} {npc.Name} não fere {target.Name} (peso {PossessionContest.HarmWeight(world, npc, target):0})");
        if (npc.ControlMode == PossessionMode.Full)
            npc.RecordCaptiveObjection(target.Id.Value, against ? (int)Math.Round(care) : 0, tick);
        return null;
    }

    /// <summary>#234: o corpo levanta a guarda (esquiva ou bloqueio) por uma janela curta. Recusa não muda o mundo.</summary>
    public static Result<Unit> Guard(WorldState world, NpcId npcId, string playerId, CombatGuard guard, bool held = false)
    {
        var npc = world.FindNpc(npcId);
        if (npc is null || npc.ControllerId != playerId) return Result<Unit>.Fail($"{NotFound} jogador não controla este NPC");
        if (PossessedByPower(world, npc) is { } taken) return taken;
        return held ? PlayerCombat.HoldBlock(world, npc) : PlayerCombat.Guard(world, npc, guard);
    }

    /// <summary>#271: a sessão do jogador morreu (o hospedeiro ficou sem sinal dele pelo prazo do cenário): o corpo volta à vontade do motor, na casa e no
    /// trabalho dele, como na troca de corpo e no sair que mantém a vida; nunca some. Quem reconecta com a mesma identidade o encarna de novo.</summary>
    public static Result<Npc> ReleaseDead(WorldState world, TickContext ctx, string playerId)
    {
        var npc = ControlledBy(world, playerId);
        if (npc is null) return Result<Npc>.Fail($"{NotFound} jogador não controla nenhum NPC");
        Leave(world, ctx, npc, playerId); // #63: a sessão morta é o jogador fora do jogo: a mesma regra do sair
        return Result<Npc>.Ok(npc);
    }

    /// <summary>#63 (AD-366): o jogador saiu do jogo (sair ou sessão morta). O personagem próprio sai do mundo
    /// (<see cref="PlayerAway"/>); a pessoa possuída retoma a própria vida pela regra da posse: com vontade, já; esgotada pela
    /// posse, atordoada até a vontade voltar (<see cref="PossessionContest.LeftDazed"/>). A posse plena (admin) só solta.
    /// Devolve falso se o subsistema do jogador está desligado (quem chama segue o caminho de antes).</summary>
    private static bool Leave(WorldState world, TickContext ctx, Npc npc, string playerId)
    {
        PossessionWill.Release(world, npc, ctx.CurrentTick);
        if (PlayerAway.IsOwnCharacter(world, npc, playerId))
        {
            PlayerAway.Leave(world, ctx, npc);
            return true;
        }
        PossessionContest.End(world, npc, ctx.CurrentTick); // AD-197f: o cansaço fica e recupera
        ReleaseBody(world, npc);
        if (!world.Players.Enabled) return false;
        PossessionContest.LeftDazed(world, npc, ctx.CurrentTick);
        return true;
    }

    /// <summary>#690: <paramref name="playerId"/> chegou de outro universo no corpo <paramref name="arrived"/>. Quem ele conduzia aqui não sai do
    /// mundo (não é o jogador que sai do jogo): retoma a própria vida, ao lado de quem chegou. Com <paramref name="own"/>, o personagem
    /// dele passa a ser o corpo que chegou, e o outro eu que esperava fora do mundo volta a ele.</summary>
    internal static void Supersede(WorldState world, TickContext ctx, string playerId, NpcId arrived, bool own)
    {
        foreach (var other in world.Npcs.Where(n => n.Id != arrived && (n.ControllerId == playerId || own && n.PlayerCharacterOf == playerId)).ToArray())
        {
            if (own && other.PlayerCharacterOf == playerId) other.MarkPlayerCharacter(null);
            if (other.ControllerId == playerId)
            {
                PossessionWill.Release(world, other, ctx.CurrentTick);
                PossessionContest.End(world, other, ctx.CurrentTick);
                ReleaseBody(world, other);
            }
            else if (other is { IsAway: true, DeathDate: null } && world.Multiverse?.IsAbsent(other.Id) != true)
                Rejoin(world, ctx, other);
        }
    }

    /// <summary>#1466: o corpo segue no mundo por conta própria, envelhece e pode morrer, também quando é o personagem do jogador (que ao sair do jogo sairia
    /// do mundo, <see cref="PlayerAway"/>). Ele continua sendo o personagem dele: quem volta o encarna de novo.</summary>
    public static Result<Npc> LetLive(WorldState world, TickContext ctx, string playerId)
    {
        if (ControlledBy(world, playerId) is not { } npc) return Result<Npc>.Fail($"{NotFound} jogador não controla nenhum NPC");
        PossessionWill.Release(world, npc, ctx.CurrentTick);
        PossessionContest.End(world, npc, ctx.CurrentTick);
        ReleaseBody(world, npc);
        return Result<Npc>.Ok(npc);
    }

    /// <summary>#690, #691: quem esperava fora do mundo pelo jogador volta a ele e retoma a própria vida.</summary>
    internal static void Rejoin(WorldState world, TickContext ctx, Npc npc)
    {
        PlayerAway.Return(world, ctx, npc);
        LateReturn.Apply(world, ctx, npc, LateReturn.ByPlayer);
        npc.Reappear();
        LivingWorld.Simulation.Population.Lifecycle.MortalitySystem.CoverUntilNextSweep(world, ctx, npc);
        LivingWorld.Simulation.Behavior.Needs.NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, ctx.CurrentTick + 1);
    }

    /// <summary>#273: o corpo solto volta ao motor. Quem dormia segue dormindo (soltá-lo no meio da noite o acordava e ele ficava com sono 14); o resto recomeça a escolha do zero. O motor o acorda já.</summary>
    internal static void ReleaseBody(WorldState world, Npc npc)
    {
        if (npc.CurrentAction != ActionType.Sleep) npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        PlayerService.PutAway(world, npc); // #1452
        npc.ReleaseController();
        WakeNow(world, npc);
    }

    /// <summary>#217: um corpo que o jogador conduzia morreu e voltou à vida. Se entretanto ele assumiu outro, o que voltou é solto como na
    /// troca de corpo (<see cref="Switch"/>), seja a pessoa possuída ou o personagem próprio: um jogador conduz um corpo só. Sem outro, ele o retoma.</summary>
    internal static void BackFromTheDead(WorldState world, Npc npc, long tick)
    {
        if (npc.ControllerId is not { } player || !world.Npcs.Any(n => n.IsAlive && n.ControllerId == player && n.Id != npc.Id)) return;
        PossessionWill.Release(world, npc, tick);
        PossessionContest.End(world, npc, tick);
        ReleaseBody(world, npc);
    }

    /// <summary>Logout (#63, AD-366): o personagem próprio sai do mundo e a pessoa possuída retoma a vida (<see cref="Leave"/>).
    /// Quem estava preso na posse plena é solto antes e vive a posse (AD-197e). Sem o subsistema do jogador (<c>LW_AD196=off</c>)
    /// vale o AD-111: o NPC some pelo mesmo caminho do NPC do motor que some (<see cref="Disappearance"/>), ou só solta o corpo se
    /// o cenário diz que sair não desfaz a vida (#246, AD-237).</summary>
    public static Result<Npc> Logout(WorldState world, TickContext ctx, string playerId)
    {
        var npc = ControlledBy(world, playerId);
        if (npc is null) return Result<Npc>.Fail($"{NotFound} jogador não controla nenhum NPC");
        if (world.Players.Enabled)
        {
            Leave(world, ctx, npc, playerId);
            return Result<Npc>.Ok(npc);
        }
        PossessionWill.Release(world, npc, ctx.CurrentTick);
        PossessionContest.End(world, npc, ctx.CurrentTick);
        if (world.Players.KeepsLifeOnLogout)
        {
            ReleaseBody(world, npc);
            return Result<Npc>.Ok(npc);
        }
        Disappearance.Apply(world, ctx, npc, playerId);
        return Result<Npc>.Ok(npc);
    }
}
