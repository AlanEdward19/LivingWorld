using LivingWorld.Api.World;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Players;

/// <summary>Um comando de jogador vindo da rota HTTP ou do canal persistente. <c>Mode</c> só com <c>Incarnate</c> (posse plena é
/// do admin); <c>Dx</c>/<c>Dy</c> com <c>Move</c>; <c>NpcId</c> é o alvo no <c>Incarnate</c> e no <c>Strike</c>. AD-197c: <c>UntilHour</c>
/// (hora do dia) com <c>Sleep</c>; sem ela, dormir acelerando. AD-197d: <c>Interaction</c> (door, stock, stall, bed, person, house),
/// <c>TargetId</c>, <c>Verb</c>, <c>ResourceId</c> e <c>Quantity</c> com <c>Interact</c>. AD-197u: <c>Run</c> com <c>Walk</c> pede correr; #1361: <c>Pace</c> é quanto do próprio poder de correr ele quer (0 = a corrida de qualquer pessoa, 100 ou ausente = tudo).</summary>
public sealed record PlayerCommandRequest(PlayerCommandKind Kind, long? NpcId = null, ActionType? Action = null, string? PowerId = null,
    LivingWorld.Domain.Population.PossessionMode Mode = LivingWorld.Domain.Population.PossessionMode.Common, int Dx = 0, int Dy = 0,
    int? UntilHour = null, string? Interaction = null, long? TargetId = null, string? Verb = null, int? ResourceId = null,
    long? Quantity = null, Guid? CityId = null, long? SampleNumber = null, CharacterFilter? Filter = null, int? Count = null,
    CharacterSpec? Spec = null, bool Run = false, int Seq = 0, int? Speed = null, bool UntilReturn = false, int? X = null, int? Y = null, long? BuildingId = null, string? Label = null, bool? On = null, double? Z = null, double? SeenDeathPercent = null, int? Pace = null, bool Aloft = false, IReadOnlyList<string?>? Slots = null, bool? Held = null, bool Cancel = false, bool Push = false, double? Pitch = null);

/// <summary>O que a interação fez, com a sessão de conversa aberta e a pose.</summary>
public sealed record InteractedView(string Kind, long Id, string Verb, long Quantity, long Value, long? SessionId, PlayerPose? Pose, string? Outcome, string? Note);

/// <summary>AD-197c: o tempo visto pelo jogador. <c>Rhythm</c>: Fast, RealTime, Accelerated ou Manual; <c>CanSkip</c>: pode dormir
/// acelerado ou acelerar (só quem joga sozinho); <c>Skipping</c>/<c>Sleeping</c>/<c>UntilMs</c>: o pulo em curso;
/// <c>LastWakeReason</c>: o que encerrou o último (golpe, fogo, fome, sede, chamado, hora, descansado, outro jogador, comando).
/// #220: <c>Growth</c>, só para a criança pequena (o que o corpo já faz e os alvos de crescer); <c>Growing</c>, o pulo em curso é crescer.
/// #535 (AD-391): <c>SkipHoursPerSecond</c>, as horas de mundo por segundo real do pulo (o degrau depois da última velocidade da régua).
/// #908: <c>Danger</c>, o que ameaça a vida do corpo agora (sede, fome, frio); <c>Loss</c>, de que morreu o corpo que ele conduzia; <c>Lodging</c>, a pensão onde ele mora e o aluguel; #1186: <c>Engagement</c>, o que diz o noivo que o espera. Omitidos sem nada a dizer.</summary>
public sealed record PlayerTimeView(
    string Rhythm, int TickDeltaMs, double TimeScale, int PlayersPresent, bool CanSkip, bool Skipping, bool Sleeping, long? UntilMs,
    string? LastWakeReason, int Speed = 1, int MaxSpeed = 3, IReadOnlyList<int>? Speeds = null, int WalkMaxSpeed = 10,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] PlayerGrowthView? Growth = null,
    bool Growing = false, double SkipHoursPerSecond = 8,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<BodyDangerView>? Danger = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] BodyLossView? Loss = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] BodyLodgingView? Lodging = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? SelfCare = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool HeldForCare = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LifeOfferView>? Proposals = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] HomeNoticeView? HomeNotice = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Population.Family.EngagementNoticeView? Engagement = null);

/// <summary>A pose do corpo do jogador na resposta de um comando. <c>AirMs</c> (ms no ar) só na resposta do pulo (AD-197u). #248: <c>Seq</c> é o
/// último número de comando de andar aplicado e <c>AtMs</c> o instante de mundo da pose.</summary>
public sealed record PlayerPose(
    string PlayerId, long NpcId, int X, int Y, long? BuildingId, int Floor, long ReadyInMs, double Fx, double Fy, double SpeedMps,
    double CellMeters, bool Running,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] int? AirMs = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] CombatView? Combat = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Players.WalkDrag? Ground = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Players.BusyView? Busy = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] int Seq = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] long AtMs = 0,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<LivingWorld.Simulation.Objects.QueueView>? Queue = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.SocialEvent? Social = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Players.CustodyView? Custody = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? WorldScale = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? RunFed = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? RunHeldBy = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? RunGrip = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? RunCeiling = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? RunLeftS = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? RunSkid = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? Breath = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SnareView>? Snares = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] InArmsView? InArms = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] TalkView? Talk = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Barred = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)] bool Stuck = false,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] double? StopM = null); // #1426: preso no gelo: o passo só o força

/// <summary>#1361: este corpo vai nos braços de alguém: quem o leva, e se já pediu para descer.</summary>
public sealed record InArmsView(long By, string Name, bool Asked);

/// <summary>A resposta de um comando: status HTTP (200, 400, 404, 409) e o corpo (sucesso) ou o erro.</summary>
public sealed record PlayerReply(int Status, object? Body, string? Error)
{
    public bool Ok => Status == StatusCodes.Status200OK;
}

/// <summary>Fila única de aplicação dos comandos de jogador por branch (ADR-0048, AD-197a): todo comando, venha da rota HTTP ou do
/// canal persistente, é aplicado sob a mesma trava do laço do relógio (<see cref="SavedWorldLibrary.Gate"/>), no limite entre
/// ticks, na ordem em que chega à trava; o aceito vai para o registro do hospedeiro e para o disco antes da resposta. Sob pausa do
/// admin todo comando é recusado com 409 sem mudar o mundo (aprovado pelo dono em 2026-11-23).</summary>
public sealed partial class PlayerCommandGateway(
    WorldHost host, SimulationHost simulation, PlayerService players, SavedWorldLibrary library, PlayerLogStore log,
    LivingWorld.Simulation.Llm.ConversationSessionStore? conversations = null)
{
    public const string PausedError = "conflict: mundo pausado pelo admin";

    /// <summary>Só para o par de mutação do teste: falso desliga a recusa sob pausa (o teste da pausa tem de reprovar).</summary>
    public bool EnforcePause { get; set; } = true;

    public PlayerLogStore Log => log;

    /// <summary>#271: quem está vivo do outro lado (canal aberto ou pedido recente). Trocável nos testes para um relógio falso.</summary>
    public PlayerPresence Presence { get; set; } = new(TimeProvider.System);

    /// <summary>O relógio real do hospedeiro (nunca do motor); os testes põem um falso.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    private DateTimeOffset _lastDeadCheck;

    /// <summary>#271: solta o corpo de quem passou do prazo do cenário sem sinal (<c>Players.SessionDeadAfterSeconds</c>); chamado a cada ciclo do laço,
    /// no máximo uma vez por segundo real. Quem solta é o comando <c>Release</c> do motor (registrado e reproduzível). Devolve quantos soltou.
    /// A chamada que aplica a trava do mundo é do chamador (o laço já a tem).</summary>
    public int ReleaseDeadSessions()
    {
        var world = host.Current;
        if (world.Players.SessionDeadAfter is not { } seconds) return 0; // #225: ausente no cenário = o prazo padrão
        var clock = Clock.GetUtcNow();
        if ((clock - _lastDeadCheck).Duration() < TimeSpan.FromSeconds(1)) return 0; // no máximo uma conferência por segundo real
        _lastDeadCheck = clock;
        var controllers = new List<string>();
        foreach (var npc in world.Npcs)
            if (npc.IsAlive && npc.ControllerId is { } id) controllers.Add(id);
        if (controllers.Count == 0) return 0;
        return Release(world, Presence.Dead(controllers, TimeSpan.FromSeconds(seconds)));
    }

    /// <summary>#542 (AD-382): o mundo acabou de sair do disco (o processo subiu ou carregou um mundo salvo) e ninguém pode estar do
    /// outro lado ainda: todo corpo que veio conduzido no save é solto já, pela regra da saída (AD-366: o personagem próprio sai do
    /// mundo e volta onde estava; a vida tomada retoma a vida). Sem isto o corpo preso contava como jogador presente (o mundo não
    /// entrava no ritmo "sem jogador") e, com o mundo aberto pausado, o prazo da sessão morta nem corria. Quem soltou entra no
    /// registro como <c>Release</c>, como a sessão morta; quem reconecta encarna de novo. Devolve quantos soltou.</summary>
    public int ReleaseBodiesOnOpen()
    {
        lock (library.Gate)
        {
            var world = host.Current;
            var controllers = new List<string>();
            foreach (var npc in world.Npcs)
                if (npc.IsAlive && npc.ControllerId is { } id && !controllers.Contains(id)) controllers.Add(id);
            return controllers.Count == 0 ? 0 : Release(world, controllers);
        }
    }

    /// <summary>#690: o jogador atravessou de universo e segue no corpo que chegou (o hospedeiro o troca, não é comando dele: a pausa da
    /// travessia não o impede). Falso se a pessoa não o aceita: ela fica no mundo, livre.</summary>
    public bool Embody(string playerId, NpcId npcId, PossessionMode mode)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            Presence.Touch(playerId);
            log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs);
            var before = players.Log.Last;
            bool taken = players.Incarnate(world, npcId, playerId, mode).IsSuccess;
            if (taken) AppendSince(before);
            return taken;
        }
    }

    /// <summary>#1466: o jogador larga o corpo, que segue vivendo no mundo enquanto o tempo avança. Quem o devolve é <see cref="Resume"/>.</summary>
    public bool LetLive(string playerId)
    {
        bool left = Conducted(world => players.LetLive(world, playerId)).IsSuccess;
        if (left) Mind.Forget(playerId);
        return left;
    }

    /// <summary>#1466: o jogador volta ao corpo que deixou vivendo, já no passo fino de quem joga (como quem encarna, #600).</summary>
    public bool Resume(string playerId, NpcId npcId, PossessionMode mode)
    {
        lock (library.Gate)
        {
            if (!Embody(playerId, npcId, mode)) return false;
            var before = players.Log.Last;
            simulation.AdoptRhythm(players);
            if (!ReferenceEquals(players.Log.Last, before)) AppendSince(before);
            return true;
        }
    }

    /// <summary>#690: o jogador chega ao universo aberto no corpo <paramref name="arrived"/>: o outro eu dele aqui segue a própria vida
    /// (<see cref="PlayerCommands.Supersede"/>).</summary>
    public void Supersede(string playerId, NpcId arrived, bool own)
    {
        lock (library.Gate) PlayerCommands.Supersede(host.Current, library.ContextOf(host.Current), playerId, arrived, own);
    }

    /// <summary>#691: o personagem próprio de quem não está no jogo chegou a este mundo: sai dele já, como o de quem sai do jogo (#63), e volta onde estava com o dono.</summary>
    public void StepOut(string playerId, NpcId npcId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (world.FindNpc(npcId) is not { IsAlive: true } npc || !PlayerAway.IsOwnCharacter(world, npc, playerId)) return;
            PlayerAway.Leave(world, library.ContextOf(world), npc);
        }
    }

    private int Release(LivingWorld.Simulation.Core.WorldState world, List<string> dead)
    {
        if (dead.Count == 0) return 0;
        int released = 0;
        log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs);
        int recorded = players.Log.Count;
        foreach (string id in dead)
            if (players.ReleaseDead(world, id).IsSuccess)
            {
                released++;
                Presence.Forget(id);
                Mind.Forget(id); // #207
            }
        foreach (var record in players.Log.Since(recorded)) log.Append(record);
        return released;
    }

    /// <summary>#240: a pausa de popup (pedido do jogador que joga sozinho). O laço não roda tick enquanto ela vale; os comandos do popup
    /// continuam aceitos (só a pausa do admin recusa). Trocável nos testes para um relógio falso.</summary>
    public PopupHold Hold { get; set; } = new(TimeProvider.System);

    private Guid _holdWorld;

    /// <summary>Liga/solta o hold do jogador e lembra de qual mundo ele é (trocar de mundo o derruba).</summary>
    public bool SetHold(string playerId, bool on)
    {
        bool held = Hold.Set(playerId, on);
        if (held) _holdWorld = library.CurrentId;
        return held;
    }

    /// <summary>O mundo está parado por um popup: hold vivo, só um jogador conectado e no máximo um corpo conduzido no mundo.
    /// Um hold pedido em outro mundo (carregar/criar no meio) não vale: o mundo novo anda sem esperar o popup do antigo.</summary>
    public bool PopupHolding
    {
        get
        {
            if (!Hold.IsActive) return false;
            if (_holdWorld != library.CurrentId) { Hold.Clear(); return false; }
            lock (library.Gate) return PlayerService.PlayersPresent(host.Current) <= 1;
        }
    }

    /// <summary>Recusa da pausa do admin antes de ler o pedido (decisão do dono: pausa = 409 em toda rota do jogador).</summary>
    public PlayerReply? PauseRefusal() =>
        EnforcePause && simulation.IsPaused ? new PlayerReply(StatusCodes.Status409Conflict, null, PausedError) : null;

    /// <summary>AD-197q: nomes do período (ofício) para os cartões do criador de personagem; sem ele, só os ids.</summary>
    public LivingWorld.Api.Visual.Observable.PresentationNameResolver? Names { get; set; }

    /// <summary>#690: por que um personagem que atravessou para outro universo não volta mais (nulo = volta); quem sabe é o multiverso.</summary>
    public Func<NpcId, string?>? LostAbroad { get; set; }

    /// <summary>#1442: quem pode ser a vida com que este mundo do Modo carreira começou (mais de um só com nomes repetidos). Quem sabe é o período; nulo = ninguém.</summary>
    public Func<WorldState, IReadOnlyList<long>>? ChosenLife { get; set; }

    /// <summary>#1442: o personagem próprio de quem joga neste mundo, se ele pode voltar a ser dele (também o que espera fora do mundo); nulo se não há.</summary>
    public object? OwnOf(string playerId)
    {
        if (playerId.Length == 0) return null;
        lock (library.Gate)
        {
            var world = host.Current;
            if (!world.Players.Enabled) return null;
            bool Returns(Npc npc) => (npc.IsAlive || npc.IsAway) && (npc.ControllerId is null || npc.ControllerId == playerId)
                && world.Multiverse?.IsAbsent(npc.Id) != true && LostAbroad?.Invoke(npc.Id) is null;
            // No save de antes, a vida da campanha ainda não estava marcada: vale a mesma regra de quem entra nela
            var own = world.Npcs.FirstOrDefault(n => n.PlayerCharacterOf == playerId && Returns(n))
                ?? (ChosenLife?.Invoke(world) is [var life] && world.FindNpc(new NpcId(life)) is { PlayerCharacterOf: null } chosen && Returns(chosen) ? chosen : null);
            return own is null ? null : new { npcId = own.Id.Value, name = own.Name, away = own.IsAway };
        }
    }

    public PlayerReply Execute(string playerId, PlayerCommandRequest command)
    {
        Presence.Touch(playerId); // #271: todo comando é sinal de vida (o do incarnate traz o id no corpo, não na rota)
        lock (library.Gate)
        {
            if (EnforcePause && simulation.IsPaused) return new PlayerReply(StatusCodes.Status409Conflict, null, PausedError);
            var world = host.Current;
            if (command.Kind == PlayerCommandKind.Switch && OwnBody(world, playerId) is { } own) return own;
            if (command is { Kind: PlayerCommandKind.Incarnate, NpcId: { } wanted } && world.FindNpc(new NpcId(wanted))?.PlayerCharacterOf == playerId
                && LostAbroad?.Invoke(new NpcId(wanted)) is { } lost) return new PlayerReply(StatusCodes.Status409Conflict, null, lost);
            log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs);
            if (command is { Kind: PlayerCommandKind.Character, Spec: { Powers: not null } picked } && Catalog is { } catalog) command = command with { Spec = catalog.Fill(world, picked) }; // #1368
            var before = players.Log.Last;
            var captive = BeforeOrder(world, playerId, command.Kind); // #207
            // #63 (AD-366): o personagem próprio que volta ao mundo recebe o relatório do que mudou enquanto esteve fora
            var away = command.Kind == PlayerCommandKind.Incarnate && world.FindNpc(new NpcId(command.NpcId ?? -1)) is
            { IsAway: true, AwaySinceMs: { } since, DisappearedAtTick: { } gone } back && back.PlayerCharacterOf == playerId
                ? (Since: since, Gone: gone) : ((long Since, long Gone)?)null;
            var reply = command.Kind switch
            {
                PlayerCommandKind.Incarnate => Map(players.Incarnate(world, new NpcId(command.NpcId ?? -1), playerId, command.Mode,
                        command.NpcId is { } whom && world.FindNpc(new NpcId(whom)) is { PlayerCharacterOf: null } && ChosenLife?.Invoke(world).Contains(whom) == true),
                    _ => away is { } a && world.FindNpc(new NpcId(command.NpcId!.Value)) is { } npc
                        ? new { npcId = command.NpcId, playerId, returned = ReturnReport.Of(world, npc, world.CurrentDate.TotalMilliseconds - a.Since, a.Gone) }
                        : (object)new { npcId = command.NpcId, playerId }),
                PlayerCommandKind.Switch => Map(players.Switch(world, new NpcId(command.NpcId ?? -1), playerId),
                    _ => new { npcId = command.NpcId, playerId }), // #252: troca de corpo sem sumir
                PlayerCommandKind.Move => Map(players.Move(world, playerId, command.Dx, command.Dy),
                    _ => PoseOf(world, playerId)),
                PlayerCommandKind.Strike => Map(players.Strike(world, playerId, new NpcId(command.NpcId ?? -1)),
                    hit => StrikeView(world, playerId, hit)),
                PlayerCommandKind.Dodge => Map(players.Guard(world, playerId, CombatGuard.Dodge), _ => PoseOf(world, playerId)),
                PlayerCommandKind.Block => Map(players.Guard(world, playerId, CombatGuard.Block, command.Held), _ => PoseOf(world, playerId)),
                PlayerCommandKind.Persuade => Map(players.Persuade(world, playerId), told => told is null ? new { playerId } : (object)new { playerId, told }), // #209: o que a pessoa lembrou ao ceder
                PlayerCommandKind.Act => Map(players.Act(world, playerId, command.Action, command.PowerId),
                    _ => new { playerId, Action = command.Action?.ToString() }),
                PlayerCommandKind.Sleep when command.UntilHour is { } bad && (bad < 0 || bad >= world.Calendar.HoursPerDay) =>
                    new PlayerReply(StatusCodes.Status400BadRequest, null, "untilHour: fora das horas do dia"),
                PlayerCommandKind.Sleep => Map(players.Sleep(world, playerId,
                        command.UntilHour is { } hour ? PlayerService.NextHourOfDayMs(world, hour) : null),
                    _ => TimeOf(world, playerId)),
                PlayerCommandKind.Speed => Map(players.SetSpeed(world, simulation, playerId, command.Speed ?? -1), _ => TimeOf(world, playerId)),
                PlayerCommandKind.Accelerate when command.UntilReturn && (PlayerCommands.ControlledBy(world, playerId) is not { } body
                    || LivingWorld.Simulation.Careers.CareerWork.NextReturnMs(world, body) is null) =>
                    new PlayerReply(StatusCodes.Status409Conflict, null, $"{PlayerCommands.Conflict} ninguém da casa está no trabalho"), // #267
                PlayerCommandKind.Accelerate => Map(players.Accelerate(world, playerId, command.UntilReturn
                        ? LivingWorld.Simulation.Careers.CareerWork.NextReturnMs(world, PlayerCommands.ControlledBy(world, playerId)!) : null),
                    _ => TimeOf(world, playerId)),
                PlayerCommandKind.Wake => players.Skip?.PlayerId == playerId
                    ? Map(players.EndSkip(world, "jogador"), _ => TimeOf(world, playerId))
                    : new PlayerReply(StatusCodes.Status409Conflict, null, $"{PlayerCommands.Conflict} sem pulo de tempo em curso"),
                PlayerCommandKind.Walk => Map(players.Walk(world, playerId, command.Dx, command.Dy, command.Run, command.Seq, command.Pace, command.Push), _ => command.Push ? PushedPose(world, playerId, command.Dx, command.Dy) : PoseOf(world, playerId)),
                PlayerCommandKind.Jump => Map(players.Jump(world, playerId), air => PoseOf(world, playerId, air)),
                // ADR-0073: a resposta é a lista de poderes já com o efeito do comando (energia, recarga, forma)
                PlayerCommandKind.UsePower => Map(players.UsePower(world, playerId, command.PowerId ?? "", command.NpcId, command.X, command.Y, command.Z, command.SeenDeathPercent, command.Aloft, command.Held, command.Cancel, command.Held is null ? 1 : PaceNow(world), command.Pitch),
                    use => new { playerId, use, powers = players.Powers(world, playerId) }),
                PlayerCommandKind.Charge when command.Label == "focus" => Map(players.Focus(world, playerId, command.On ?? true), _ => new { playerId, powers = players.Powers(world, playerId) }), // #1369
                PlayerCommandKind.Charge => Map(players.Charge(world, playerId, command.On ?? true), _ => new { playerId, powers = players.Powers(world, playerId) }),
                PlayerCommandKind.Form => Map(players.Form(world, playerId, command.Label, command.SeenDeathPercent), _ => new { playerId, powers = players.Powers(world, playerId) }),
                // #1452: a barra de atalhos (só apresentação) e a mão do corpo
                PlayerCommandKind.Hotbar => Map(players.SetHotbar(world, playerId, command.Slots), _ => new { playerId, slots = PlayerService.Hotbar(world, playerId) }),
                PlayerCommandKind.Hand => Map(players.Hand(world, playerId, command.Verb ?? "", command.ResourceId), _ => new { playerId }),
                PlayerCommandKind.Interrupt => Map(players.Interrupt(world, playerId), _ => PoseOf(world, playerId)),
                PlayerCommandKind.Go => Map(players.Go(world, playerId, command.X, command.Y, command.NpcId, command.BuildingId, command.Label), _ => PoseOf(world, playerId)), // #267
                PlayerCommandKind.Interact => Map(players.Interact(world, playerId, command.Interaction ?? "", command.TargetId ?? -1,
                    command.Verb ?? "", command.ResourceId, command.Quantity), done => Interacted(world, playerId, done)),
                PlayerCommandKind.Sample => Map(players.Sample(world, playerId, new CityId(command.CityId ?? Guid.Empty),
                    command.Filter ?? CharacterFilter.None, command.Count ?? CharacterCreation.DefaultCount), sample => SampleView(world, sample)),
                PlayerCommandKind.Create => Map(players.Create(world, playerId, new CityId(command.CityId ?? Guid.Empty),
                    new NpcId(command.NpcId ?? -1), command.SampleNumber ?? -1),
                    npc => new { npcId = npc.Id.Value, playerId, cityId = npc.City.Value }),
                PlayerCommandKind.Character when command.Spec is null => new PlayerReply(StatusCodes.Status400BadRequest, null, "spec: obrigatório"),
                PlayerCommandKind.Character => Map(players.Character(world, playerId, command.Spec!),
                    npc => new
                    {
                        npcId = npc.Id.Value,
                        playerId,
                        cityId = npc.City.Value,
                        character = CharacterView(world, npc, command.Spec!.Role ?? new CharacterRole(), npc.Wallet.Amount,
                            command.Spec.Role?.RelativeId is { } relative ? world.FindNpc(new NpcId(relative)) : null),
                    }),
                PlayerCommandKind.Grow => Map(players.Grow(world, playerId, PlayerCommands.ControlledBy(world, playerId) is { } young
                        ? PlayerBody.TargetMs(world, young, command.Label) : null), _ => TimeOf(world, playerId)), // #220: label birthday|playable
                PlayerCommandKind.Logout => Map(players.Logout(world, playerId),
                    npc => new { npcId = npc.Id.Value, playerId, disappearedAtTick = npc.DisappearedAtTick, away = npc.IsAway, dazed = npc.Will is { Dazed: true } }),
                _ => new PlayerReply(StatusCodes.Status400BadRequest, null, "comando: não é de jogador"),
            };
            // #600: quem acabou de entrar num corpo já age no passo fino (o guia segura o relógio antes do primeiro tick)
            if (reply.Ok
                && command.Kind is PlayerCommandKind.Incarnate or PlayerCommandKind.Switch or PlayerCommandKind.Create or PlayerCommandKind.Character)
                simulation.AdoptRhythm(players);
            if (reply.Ok && PlayerService.IsOrder(command.Kind, command.Dx != 0 || command.Dy != 0)) simulation.ReleaseCareHold(); // #1187: agiu, o tempo volta
            if (players.Log.Last is { } accepted && !ReferenceEquals(accepted, before)) AppendSince(before);
            if (reply.Ok && command.Kind is (PlayerCommandKind.Incarnate or PlayerCommandKind.Switch or PlayerCommandKind.Logout)) Mind.Forget(playerId);
            if (captive is { } held && reply.Ok) AfterOrder(world, playerId, command, held); // #207: a pessoa presa pensa sobre a ordem
            return reply;
        }
    }

    /// <summary>Grava no disco o que o registro ganhou depois de <paramref name="before"/> (um comando pode registrar dois: o fim do
    /// pulo de tempo e o próprio comando).</summary>
    private void AppendSince(PlayerCommandRecord? before)
    {
        int from = before is null ? 0 : (int)before.Sequence + 1;
        foreach (var record in players.Log.Since(from)) log.Append(record);
    }

    /// <summary>AD-197q: as cidades de onde dá para sair como pessoa nova: quantos o agregado de cada uma tem e quantos já são
    /// detalhados. Só lê.</summary>
    public object Origins()
    {
        lock (library.Gate)
        {
            var world = host.Current;
            var cities = world.ActiveCities()
                .Select(c => new
                {
                    cityId = c.Id.Value,
                    name = c.Name,
                    aggregateCount = c.AggregatePool.Count,
                    detailedCount = world.Npcs.Count(n => n.IsAlive && n.City == c.Id),
                })
                .OrderByDescending(c => c.aggregateCount).ThenBy(c => c.name, StringComparer.Ordinal)
                .ToList();
            return new { cities };
        }
    }

    /// <summary>AD-197q: a amostra como o cliente a mostra (nomes do ofício e da cidade de nascimento resolvidos aqui).</summary>
    private object SampleView(LivingWorld.Simulation.Core.WorldState world, CharacterSample sample)
    {
        var names = Names?.For(world);
        string CityName(Guid id) => world.FindCity(new CityId(id))?.Name ?? "";
        return new
        {
            cityId = sample.CityId,
            cityName = CityName(sample.CityId),
            sample = sample.Sample,
            aggregateCount = sample.AggregateCount,
            matching = sample.Matching,
            candidates = sample.Candidates.Select(c => new
            {
                npcId = c.NpcId,
                name = c.Name,
                sex = c.Sex.ToString(),
                ageYears = c.AgeYears,
                professionId = c.ProfessionId,
                profession = names?.Profession(c.ProfessionId, c.Sex) ?? "",
                cultureId = c.CultureId,
                wealth = c.Wealth,
                health = c.Health,
                personality = c.Personality,
                bornInCityId = c.BornInCityId,
                bornIn = CityName(c.BornInCityId),
                yearsInCity = c.YearsInCity,
                willPrevents = c.WillPrevents,
            }).ToList(),
        };
    }

    /// <summary>AD-197c: o tempo como o jogador o vê: o ritmo em vigor, se pode pular o tempo, o pulo em curso e o que o acordou.</summary>
    public PlayerTimeView Time(string playerId)
    {
        lock (library.Gate) return TimeOf(host.Current, playerId);
    }

    private PlayerTimeView TimeOf(LivingWorld.Simulation.Core.WorldState world, string playerId)
    {
        var plan = simulation.LastPlan;
        var skip = players.Skip?.PlayerId == playerId ? players.Skip : null;
        bool canSkip = simulation.AutoRhythm && PlayerService.CanSkip(world, playerId) && !simulation.IsPaused;
        var body = PlayerCommands.ControlledBy(world, playerId);
        return new PlayerTimeView(
            plan.Mode.ToString(), plan.DeltaMs, world.Players.Time.TimeScale, PlayerService.PlayersPresent(world),
            canSkip, skip is not null, skip?.Sleeping == true, skip?.UntilMs, players.LastWakeReason,
            simulation.EffectiveSpeed(world), world.Players.Time.MaxPlayerSpeed, world.Players.Time.SpeedList, world.Players.Time.WalkMaxSpeed,
            body is null ? null : PlayerBody.GrowthOf(world, body, canSkip, skip is not null), skip?.Grow == true, simulation.SkipHoursPerSecond(world),
            Danger: body is null ? null : BodyPeril.Of(world, body), Loss: body is null ? BodyPeril.LossOf(world, playerId) : null,
            Lodging: body is null ? null : PlayerHome.LodgingOf(world, body),
            SelfCare: body is not null && BodyCare.IsOwn(body) ? BodyCare.OwnCareOn(world, body) : null, HeldForCare: simulation.HeldForCare && simulation.PlayerPaused(world),
            Proposals: body is null || LifeOffers.For(world, body) is not { Count: > 0 } asked ? null : asked,
            HomeNotice: body is null ? null : PlayerHome.NoticeOf(world, body), // #171: o prazo para sair da casa
            Engagement: body is null ? null : LivingWorld.Simulation.Population.Family.EngagementText.NoticeOf(world, body)); // #1186: o noivo que espera
    }

    /// <summary>#1368: quem conduz o mundo dá ou tira um poder; vai ao registro do jogador, porque o replay do mundo precisa dele.</summary>
    public Result<LivingWorld.Domain.Extraordinary.ExtraordinaryCarrierState> GivePower(string actor, NpcId npcId, string powerId, string origin, System.Text.Json.Nodes.JsonObject? parcel, string? mastery = null) =>
        Conducted(world => players.GivePower(world, actor, npcId, powerId, origin, parcel, mastery));

    public Result<LivingWorld.Domain.Extraordinary.ExtraordinaryCarrierState?> TakePower(string actor, NpcId npcId, string powerId) =>
        Conducted(world => players.TakePower(world, actor, npcId, powerId));

    private Result<T> Conducted<T>(Func<LivingWorld.Simulation.Core.WorldState, Result<T>> command)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs);
            var before = players.Log.Last;
            var result = command(world);
            if (players.Log.Last is { } accepted && !ReferenceEquals(accepted, before)) AppendSince(before);
            return result;
        }
    }

    /// <summary>Avanço do admin (<c>step</c>, <c>advance-year</c>) pelo registro do jogador (AD-197c): o replay roda os mesmos ticks.</summary>
    public PlayerReply Advance(string actor, long ticks, int deltaMs)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs);
            var before = players.Log.Last;
            var reply = Map(players.Advance(world, host.Clock, actor, ticks, deltaMs), _ => new { ticks, deltaMs });
            if (players.Log.Last is { } accepted && !ReferenceEquals(accepted, before)) AppendSince(before);
            return reply;
        }
    }

    /// <summary>A posição autoritativa do corpo depois do passo (o cliente reconcilia por ela). AD-197d: <c>buildingId</c> do prédio
    /// em cuja planta o corpo está (nulo na rua). AD-197u: <c>running</c> (corre agora) e, só na resposta do pulo, <c>airMs</c>.</summary>
    /// <summary>#259: até quanto tempo de mundo depois de uma interação social ela segue na pose como "o último fato" (o cliente avisa uma vez por instante).</summary>
    private const long SocialNoticeMs = 5 * 60_000;

    /// <summary>#1448: a pose de quem empurra sem andar, com o que o barra no rumo que ele pede.</summary>
    private PlayerPose PushedPose(LivingWorld.Simulation.Core.WorldState world, string playerId, int dx, int dy) =>
        PoseOf(world, playerId) is { InArms: null } pose && PlayerCommands.ControlledBy(world, playerId) is { } npc ? pose with { Barred = PlayerGround.Barrier(world, npc, (dx, dy)) } : PoseOf(world, playerId);

    private PlayerPose PoseOf(LivingWorld.Simulation.Core.WorldState world, string playerId, int? airMs = null)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return new PlayerPose(playerId, -1L, 0, 0, null, 0, 0L, 0.0, 0.0, 0.0, world.Players.CellM, false, airMs);
        bool running = npc.Fine is { Run: true } && (npc.Fine.HeadingX != 0 || npc.Fine.HeadingY != 0);
        var bearer = LiftedPeople.BearerOf(world, npc); // #1361: vai onde vai quem o leva, e não anda por si
        var fine = PlayerWalk.FineOf(world, bearer ?? npc, world.CurrentDate.TotalMilliseconds); // #630: a mesma de que o próximo passo parte (a porta pelo E não deixa o corpo na soleira)
        double speed = bearer is null ? PlayerWalk.TriesMps(world, npc) : 0, made = bearer is null && HighSpeed.Keeps(world, npc) ? HighSpeed.KeptMps(world, npc) : running ? HighSpeed.MpsOf(world, npc) : 0; // #1361: o passo que ele tenta e o que faz de verdade
        var hold = HighSpeed.HoldOf(world, npc);
        bool iced = LivingWorld.Simulation.Extraordinary.Realtime.PowerElements.IsIced(world, npc);
        bool runs = made > world.Players.RunMaxMps && HighSpeed.CeilingOf(world, npc) is not null; // #1361: corre por poder agora
        return new PlayerPose(
            playerId,
            npc.Id.Value,
            npc.CurrentLocation.X,
            npc.CurrentLocation.Y,
            PlayerGround.InsideBuilding(world, npc),
            PlayerGround.FloorOf(npc),
            Math.Max(0, npc.StepReadyAtMs - world.CurrentDate.TotalMilliseconds),
            fine.X / (double)FinePose.PerCell,
            fine.Y / (double)FinePose.PerCell,
            speed,
            world.Players.CellM,
            running,
            airMs,
            PlayerCombat.View(world, npc),
            WalkGround(world, npc),
            LivingWorld.Simulation.Players.PlayerTasks.Of(world, npc) is { } busy
                ? busy with { Accelerated = players.Skip is { Task: true } skip && skip.PlayerId == playerId }
                : null,
            npc.Fine?.Seq ?? 0, // #248: o último número de comando de andar que o motor aplicou; o cliente reaplica os seguintes
            world.CurrentDate.TotalMilliseconds, // #248: o instante de mundo (ms) desta pose
            LivingWorld.Simulation.Objects.ObjectUsage.QueueOf(world, npc), // #255: a fila de ações do corpo
            LivingWorld.Simulation.Objects.SocialInteractions.LastFor(world, npc, SocialNoticeMs), // #259: o último fato social do corpo, para o aviso curto
            LivingWorld.Simulation.Players.PlayerCustody.View(world, npc), // #165: preso, por quê e quanto falta
            simulation.WorldScale(world, players), // #1163: quanto do tempo de todos o mundo anda agora, por ele correr; nulo = o de sempre
            hold?.Share, // #1361: o que sobra da corrida por poder (0 a 1) e o que a segura: fome, frio, fraqueza, energia; nulo = inteira
            hold?.Why,
            runs && HighSpeed.Grip(world, npc) is < 0.9 and var grip ? Math.Round(grip, 2) : null, // #1361: o chão que não segura a curva
            runs ? Math.Round(Math.Min(1, made / HighSpeed.CeilingOf(world, npc)!.Value), 3) : null, // #1361: quanto do próprio teto ele usa agora
            runs && HighSpeed.LeftSeconds(world, npc, felt: true) is { } left ? Math.Round(left, 1) : null, // #1361: segundos de quem joga até a fome derrubá-lo neste passo
            runs && HighSpeed.SkidOf(world, npc) is > 0.01 and var skid ? Math.Round(skid, 2) : null, // #1361: o quanto derrapa (1 = mais um puxão e cai)
            LivingWorld.Simulation.Extraordinary.Realtime.PowerBreath.Share(world, npc) is { } breath ? Math.Round(breath, 3) : null, // #1361: o fôlego da corrida (0 a 1)
            HighSpeed.SnaresNear(world, npc), // #1361: o que alguém armou no chão ali perto
            bearer is null ? null : new InArmsView(bearer.Id.Value, bearer.Name, bearer.Arms?.AskedDownMs is not null),
            Talks.ViewOf(world, npc), // #1450: a conversa do corpo, ou como ela acabou
            iced ? "Preso no gelo: continue andando para se soltar" : bearer is null ? PlayerGround.Barrier(world, npc) : null, iced, // #1448
            runs && HighSpeed.StopMeters(world, npc) is { } stops ? Math.Round(stops, 2) : null); // #1361: quanto o corpo desliza se soltar agora
    }

    /// <summary>#1450: o mundo ainda tem <paramref name="npcId"/> em conversa com o corpo deste jogador.</summary>
    public bool StillTalks(string playerId, long npcId)
    {
        lock (library.Gate)
            return PlayerCommands.ControlledBy(host.Current, playerId) is { } me && Talks.PartnerOf(host.Current, me)?.Id.Value == npcId;
    }

    /// <summary>#1450: a janela foi fechada (ou a fala de despedida dita): é o jogador se despedindo. Sem conversa em curso, nada.</summary>
    public void SayGoodbye(string playerId, long npcId)
    {
        if (StillTalks(playerId, npcId)) Execute(playerId, new PlayerCommandRequest(PlayerCommandKind.Interact, Interaction: "person", TargetId: npcId, Verb: Talks.GoodbyeVerb));
    }

    /// <summary>#234: a resposta do golpe: o que houve, o dano, a reação do alvo e a recarga (o que o cliente anima), mais a pose.</summary>
    private object StrikeView(LivingWorld.Simulation.Core.WorldState world, string playerId, StrikeResult hit) => new
    {
        playerId,
        targetId = hit.TargetId,
        outcome = hit.Outcome.ToString(),
        damage = hit.Damage,
        lethal = hit.Lethal,
        reaction = hit.Reaction == CombatReaction.None ? null : hit.Reaction.ToString(),
        reactionMs = hit.Reaction == CombatReaction.None ? 0L : Math.Max(0L, hit.ReactionUntilMs - world.CurrentDate.TotalMilliseconds),
        readyInMs = hit.ReadyInMs,
        pose = PoseOf(world, playerId),
    };

    /// <summary>#238: o chão sob o corpo e o que atrasa o passo (terreno, carga, sono, tempo, corpo), no mesmo rumo de <see cref="PlayerWalk.TriesMps"/>.</summary>
    private static LivingWorld.Simulation.Players.WalkDrag? WalkGround(LivingWorld.Simulation.Core.WorldState world, LivingWorld.Domain.Population.Npc npc)
    {
        var at = npc.CurrentLocation;
        int hx = Math.Sign(npc.Fine?.HeadingX ?? 0), hy = Math.Sign(npc.Fine?.HeadingY ?? 0);
        var ahead = hx == 0 && hy == 0 ? new LivingWorld.Domain.Geography.CellCoord(at.X + 1, at.Y)
            : new LivingWorld.Domain.Geography.CellCoord(at.X + hx, at.Y + hy);
        return npc.Interior is null && world.Map.TryGetCell(ahead, out _) ? LivingWorld.Simulation.Players.PlayerWalk.DragOf(world, npc, at, ahead) : null;
    }

    /// <summary>#1295: por que <paramref name="npcId"/> não quer conversa com quem o jogador conduz; nulo se não há motivo.</summary>
    public string? HostilityOf(string playerId, long npcId)
    {
        lock (library.Gate)
            return PlayerCommands.ControlledBy(host.Current, playerId) is { } me && host.Current.FindNpc(new NpcId(npcId)) is { } other
                ? !HandReach.Level(host.Current, me, other) ? "não ouve você dessa altura" // #1368
                : LivingWorld.Simulation.Llm.Hostility.Against(host.Current, other, me, LivingWorld.Simulation.Llm.ConversationAvailabilityPolicy.PlayerRules)
                : null;
    }

    /// <summary>AD-197d: o que a interação fez, a pose depois dela e, na conversa aceita, a sessão aberta para o chat de sempre.</summary>
    private object Interacted(LivingWorld.Simulation.Core.WorldState world, string playerId, InteractionResult done)
    {
        long? session = null;
        if (done is { Kind: "person", Verb: "talk" } && conversations is not null && world.FindNpc(new NpcId(done.Id)) is { } other)
        {
            var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, new WorldRngRegistry(world.Seed),
                new LivingWorld.Simulation.Scheduling.EventScheduler());
            session = conversations.StartConversation(other, world.NeedsRules, LivingWorld.Simulation.Llm.ConversationAvailabilityPolicy.PlayerRules,
                null, ctx, LivingWorld.Api.Conversation.ConversationEndpoints.ExpireAfterTicks, playerId).Session?.SessionId;
        }
        return new InteractedView(done.Kind, done.Id, done.Verb, done.Quantity, done.Value, session, PoseOf(world, playerId), done.Outcome, done.Note);
    }

    /// <summary>#243: as árvores tocadas (cortadas em parte ou até o toco) com a madeira que cada uma tem agora: o que o cliente desenha em
    /// lugar da árvore natural. Esparso: só as tocadas; a árvore que ninguém cortou segue a regra do cliente.</summary>
    public object Trees()
    {
        lock (library.Gate)
        {
            var world = host.Current;
            return new
            {
                trees = LivingWorld.Simulation.Players.PlayerNature.Touched(world)
                    .Select(t => new { x = t.Cell.X, y = t.Cell.Y, left = t.Left, capacity = t.Capacity, stage = LivingWorld.Simulation.Players.PlayerNature.StageOf(t.Left, t.Capacity) })
                    .ToList(),
                // #258: onde o cenário não tem árvore (quintal limpo, rua e calçada): o cliente não as desenha ali
                clear = LivingWorld.Simulation.Players.PlayerNature.Clear(world).Select(z => new { x = z.X, y = z.Y, w = z.Width, h = z.Height }).ToList(),
            };
        }
    }

    /// <summary>#956: a pose sem comando: não anda, não para e não entra no registro.</summary>
    public PlayerPose? Pose(string playerId)
    {
        lock (library.Gate)
            return PlayerCommands.ControlledBy(host.Current, playerId) is null ? null : PoseOf(host.Current, playerId);
    }

    /// <summary>#248: a máscara de passos ao redor do corpo (a regra do chão do motor: parede, porta, soleira, canto, entre prédios, borda) e
    /// quantas pessoas a célula comporta: o cliente prevê o passo consultando isto, sem regra própria. <c>x</c>/<c>y</c> é a célula do canto
    /// de cima à esquerda; <c>mask</c>, <c>size</c>×<c>size</c> linha a linha, um bit por vizinha (<c>(dy+1)*3+(dx+1)</c>). Nulo sem corpo.</summary>
    public object? Ground(string playerId, int radius)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            if (PlayerCommands.ControlledBy(world, playerId) is not { } npc) return null;
            radius = Math.Clamp(radius, 2, 12);
            var at = PlayerGround.PoseOf(world, npc);
            int floor = PlayerGround.FloorOf(npc);
            return new
            {
                x = at.X - radius,
                y = at.Y - radius,
                size = 2 * radius + 1,
                floor,
                buildingId = PlayerGround.InsideBuilding(world, npc),
                crowdLimit = world.Players.CellCrowd,
                mask = PlayerGround.Mask(world, floor, npc.Interior?.Building, at, radius, npc),
            };
        }
    }

    /// <summary>AD-197d: o que o corpo do jogador alcança agora (a oferta do motor); nulo sem corpo.</summary>
    public IReadOnlyList<InteractionOffer>? Reach(string playerId)
    {
        lock (library.Gate) return PlayerService.Reach(host.Current, playerId);
    }

    /// <summary>ADR-0073: poderes, formas e energia do corpo do jogador; nulo se ele não conduz ninguém.</summary>
    public LivingWorld.Simulation.Extraordinary.Realtime.PowersView? Powers(string playerId)
    {
        lock (library.Gate) return players.Powers(host.Current, playerId);
    }

    /// <summary>#1452: quantas vezes o relógio de quem joga o mundo anda agora.</summary>
    private double PaceNow(LivingWorld.Simulation.Core.WorldState world) =>
        simulation.Plan(world, players) is var plan ? plan.DeltaMs * plan.TicksPerSecond / 1000.0 : 1;

    /// <summary>#1452: a barra de atalhos guardada; nulo se ele ainda não arrumou a sua ou não conduz ninguém.</summary>
    public IReadOnlyList<string?>? Hotbar(string playerId)
    {
        lock (library.Gate) return PlayerService.Hotbar(host.Current, playerId);
    }

    /// <summary>O que a pessoa presa vê e sente (posse plena, AD-197e), só para quem a possui; nulo se não há posse plena.</summary>
    public CaptiveView? Captive(string playerId)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            return PlayerCommands.ControlledBy(world, playerId) is { } npc ? PossessionWill.View(world, npc, world.CurrentDate.TotalHours) : null;
        }
    }

    /// <summary>Troca a duração do tick do mundo (ADR-0050) pela mesma fila e pelo mesmo registro dos comandos: o replay reproduz a
    /// sequência de Δ. Quem pede é o admin (<paramref name="actor"/>).</summary>
    public PlayerReply SetTickDelta(string actor, int deltaMs)
    {
        lock (library.Gate)
        {
            var world = host.Current;
            log.BeforeCommand(library.CurrentId.ToString("D"), world, players.Log.TickDeltaMs);
            var before = players.Log.Last;
            var reply = Map(players.SetTickDelta(world, actor, deltaMs), _ => new { tickDeltaMs = deltaMs });
            if (players.Log.Last is { } accepted && !ReferenceEquals(accepted, before)) AppendSince(before);
            return reply;
        }
    }

    private static PlayerReply Map<T>(Result<T> result, Func<T, object> ok)
    {
        if (result.IsSuccess) return new PlayerReply(StatusCodes.Status200OK, ok(result.Value!), null);
        string error = result.Error!;
        if (error.StartsWith(PlayerCommands.NotFound, StringComparison.Ordinal)) return new PlayerReply(StatusCodes.Status404NotFound, null, error);
        if (error.StartsWith(PlayerCommands.Conflict, StringComparison.Ordinal)) return new PlayerReply(StatusCodes.Status409Conflict, null, error);
        return new PlayerReply(StatusCodes.Status400BadRequest, null, error);
    }
}
