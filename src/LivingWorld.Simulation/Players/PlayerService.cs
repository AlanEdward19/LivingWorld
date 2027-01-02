using System.Text.Json.Serialization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Catalog;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary><see cref="TickDelta"/> (ADR-0050) não é comando de jogador: é a troca da duração do tick do mundo, que entra no mesmo
/// registro porque o replay precisa da mesma sequência de Δ para dar o mesmo mundo.</summary>
/// AD-197c: <see cref="Advance"/> é o avanço do admin (<c>step</c>, <c>advance-year</c>: <see cref="PlayerCommandRecord.Ticks"/> ticks de
/// <see cref="PlayerCommandRecord.DeltaMs"/>); <see cref="Sleep"/> e <see cref="Accelerate"/> pulam o tempo de quem joga sozinho
/// (<see cref="PlayerCommandRecord.UntilMs"/>: dormir até o instante; nulo, acelerar); <see cref="Wake"/> encerra o pulo (o motivo em
/// <see cref="PlayerCommandRecord.Reason"/>).
/// AD-197d: <see cref="Interact"/> é interagir com o que está perto (<see cref="PlayerCommandRecord.Interaction"/>,
/// <see cref="PlayerCommandRecord.Verb"/>, alvo em <see cref="PlayerCommandRecord.TargetId"/>, recurso e quantidade).
/// AD-197k: <see cref="Walk"/> é o rumo do passo solto (<see cref="PlayerCommandRecord.Dx"/>/<see cref="PlayerCommandRecord.Dy"/> em milésimos;
/// AD-197u: <see cref="PlayerCommandRecord.Run"/> pede correr). <see cref="Jump"/> é o pulo (AD-197u). #234: <see cref="Dodge"/> e <see cref="Block"/> levantam a guarda do corpo.
/// AD-197q: <see cref="Sample"/> é pedir uma amostra do agregado ao criador de personagem (<see cref="PlayerCommandRecord.CityId"/>,
/// <see cref="PlayerCommandRecord.SampleNumber"/>, <see cref="PlayerCommandRecord.Filter"/>, <see cref="PlayerCommandRecord.Count"/>);
/// <see cref="Create"/> é entrar como um dos candidatos dela (<see cref="PlayerCommandRecord.NpcId"/>).
/// AD-197t: <see cref="Character"/> é montar a pessoa no criador (<see cref="PlayerCommandRecord.Spec"/>: tudo o que o jogador escolheu).
/// ADR-0073: <see cref="UsePower"/> usa um poder (<see cref="PlayerCommandRecord.PowerId"/>, com alvo ou célula), <see cref="Charge"/> começa ou para de
/// carregar energia (<see cref="PlayerCommandRecord.Verb"/>) e <see cref="Form"/> troca de forma (<see cref="PlayerCommandRecord.Interaction"/>; nula volta ao corpo).
/// #1368: <see cref="GivePower"/> e <see cref="TakePower"/> são de quem conduz o mundo, não do corpo: a pessoa em <see cref="PlayerCommandRecord.NpcId"/>, a origem em
/// <see cref="PlayerCommandRecord.Origin"/> e o que o mundo recebeu em <see cref="PlayerCommandRecord.Parcel"/>.
/// #1466: <see cref="LetLive"/> é o jogador deixar o corpo viver sozinho, no mundo, enquanto o tempo avança.
/// #220: <see cref="Grow"/> é a criança pequena crescer com o tempo acelerado até <see cref="PlayerCommandRecord.UntilMs"/>.
public enum PlayerCommandKind { Incarnate, Act, Logout, Move, Strike, Persuade, TickDelta, Advance, Sleep, Accelerate, Wake, Interact, Walk, Sample, Create, Character, Jump, Dodge, Block, Interrupt, Switch, Speed, Go, Release, Grow, UsePower, Charge, Form, GivePower, TakePower, LetLive, Hotbar, Hand }


/// <summary>Um comando de jogador, no instante do mundo em que foi aplicado (antes do tick seguinte rodar), em milissegundos
/// (<see cref="AtMs"/>, ADR-0050; no <c>players.log</c> o campo segue <c>Tick</c>, em horas na hora cheia: registro antigo carrega
/// convertido). <see cref="DeltaMs"/> só no <see cref="PlayerCommandKind.TickDelta"/>. <see cref="Sequence"/> é a ordem de
/// chegada no hospedeiro: com vários jogadores no mesmo branch, é a ordem única de aplicação. <see cref="Mode"/> é o da posse
/// (AD-197e); <see cref="Dx"/>/<see cref="Dy"/> a intenção de passo do <c>move</c>; <see cref="TargetId"/> o alvo do golpe.
/// <see cref="Refused"/>: a pessoa possuída recusou (posse comum) e o mundo não mudou; <see cref="Reason"/> diz por quê.</summary>
public sealed record PlayerCommandRecord(
    [property: JsonPropertyName("Tick"), JsonConverter(typeof(HourCompatibleMillisJsonConverter))] long AtMs,
    long Sequence, string PlayerId, PlayerCommandKind Kind, long? NpcId = null, ActionType? Action = null,
    string? PowerId = null, PossessionMode? Mode = null, int? Dx = null, int? Dy = null, long? TargetId = null,
    bool Refused = false, string? Reason = null, int? DeltaMs = null, long? Ticks = null, long? UntilMs = null,
    string? Interaction = null, string? Verb = null, int? ResourceId = null, long? Quantity = null,
    Guid? CityId = null, long? SampleNumber = null, CharacterFilter? Filter = null, int? Count = null,
    CharacterSpec? Spec = null, bool? Run = null, int? Seq = null, double? HeightM = null, int? Pace = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Origin = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] System.Text.Json.Nodes.JsonObject? Parcel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Push = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mastery = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string?>? Slots = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Held = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] double? Pitch = null);

/// <summary>Registro de sessões do hospedeiro (AD-196): quem encarnou, agiu, andou, golpeou e saiu, na ordem em que o mundo
/// aplicou. Fica fora do snapshot e do hash (não é fato do mundo); reaplicar o registro a partir do snapshot do começo reproduz o
/// mesmo mundo (<see cref="PlayerReplay"/>). Entram os comandos aceitos e as recusas da vontade do possuído (AD-197e), estas
/// marcadas: o recusado não mudou nada, e o replay confere que ele é recusado de novo.</summary>
public sealed class PlayerSessionLog
{
    private readonly List<PlayerCommandRecord> _records = [];
    private readonly Lock _gate = new();

    public IReadOnlyList<PlayerCommandRecord> Records
    {
        get { lock (_gate) return [.. _records]; }
    }

    /// <summary>Quantos comandos há no registro: quem persiste grava os que vieram depois de uma contagem (<see cref="Since"/>).</summary>
    public int Count
    {
        get { lock (_gate) return _records.Count; }
    }

    /// <summary>Os comandos registrados a partir da posição <paramref name="index"/>.</summary>
    public IReadOnlyList<PlayerCommandRecord> Since(int index)
    {
        lock (_gate) return index >= _records.Count ? [] : _records.GetRange(index, _records.Count - index);
    }

    /// <summary>O último comando registrado (nulo se nenhum): quem persiste o registro grava um por vez.</summary>
    public PlayerCommandRecord? Last
    {
        get { lock (_gate) return _records.Count == 0 ? null : _records[^1]; }
    }

    /// <summary>Duração do tick com que o hospedeiro roda o mundo agora (ADR-0050). Começa em uma hora.</summary>
    public int TickDeltaMs
    {
        get { lock (_gate) return _tickDeltaMs; }
    }

    private int _tickDeltaMs = WorldMillis.HourTick;

    internal void Append(PlayerCommandRecord record)
    {
        lock (_gate)
        {
            _records.Add(record with { Sequence = _records.Count });
            if (record.Kind == PlayerCommandKind.TickDelta) _tickDeltaMs = record.DeltaMs!.Value;
        }
    }
}

/// <summary>Borda dos comandos de jogador, no mesmo molde de <c>WorldAuthoringService</c>. Todo comando aceito (e toda recusa da
/// vontade do possuído) vai para o <see cref="Log"/>.</summary>
public sealed partial class PlayerService(IWorldEventSink sink, PlayerSessionLog? log = null)
{
    public PlayerSessionLog Log { get; } = log ?? new PlayerSessionLog();

    private TickContext Context(WorldState world) => new(world, world.Rng, world.Scheduler, sink);

    private void Record(WorldState world, string playerId, PlayerCommandKind kind, long? npcId, PlayerCommandRecord? with = null)
    {
        if (npcId is { } body && BodyCare.IsOrder(kind, with) && world.FindNpc(new NpcId(body)) is { } driven) // #908: a ordem aceita interrompe o cuidado do corpo
        {
            if (kind is not (PlayerCommandKind.Incarnate or PlayerCommandKind.Switch)) BodyCare.Drop(world, Context(world), driven); // #1442: entrar em alguém não é ordem: o que a pessoa fazia segue até o jogador mandar
            BodyCare.Yield(world, driven);
        }
        Log.Append((with ?? new PlayerCommandRecord(0, 0, playerId, kind)) with
        {
            AtMs = world.CurrentDate.TotalMilliseconds,
            PlayerId = playerId,
            Kind = kind,
            NpcId = npcId,
        });
    }

    /// <summary>#1187: o comando aceito é o jogador mandando no corpo (<see cref="BodyCare.IsOrder"/>), dormir e acelerar também.</summary>
    public static bool IsOrder(PlayerCommandKind kind, bool moved) =>
        kind is PlayerCommandKind.Sleep or PlayerCommandKind.Accelerate || (kind == PlayerCommandKind.Walk ? moved : BodyCare.IsOrder(kind, null));

    /// <summary>#1442: no registro do <c>Incarnate</c>: a pessoa é a vida que o jogador escolheu no Modo carreira, e passa a ser o personagem dele.</summary>
    public const string ChosenLife = "chosen-life";

    public Result<Unit> Incarnate(WorldState world, NpcId npcId, string playerId, PossessionMode mode = PossessionMode.Common, bool chosen = false)
    {
        var result = PlayerCommands.Incarnate(world, Context(world), npcId, playerId, mode, chosen);
        bool refused = !result.IsSuccess && result.Error!.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal); // AD-197f
        if (result.IsSuccess && world.FindNpc(npcId) is { } body) Talks.Drop(world, body); // #1450: reabriu o jogo: a janela da conversa já não existe
        if (result.IsSuccess || refused)
            Record(world, playerId, PlayerCommandKind.Incarnate, npcId.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Incarnate, Mode: mode == PossessionMode.Full ? mode : null, Verb: chosen ? ChosenLife : null,
                    Refused: refused, Reason: refused ? result.Error : null));
        return result;
    }

    /// <summary>#252: troca de corpo (ver <see cref="PlayerCommands.Switch"/>); entra no registro como o comando aceito, com o alvo em <c>NpcId</c>.</summary>
    public Result<Unit> Switch(WorldState world, NpcId targetId, string playerId)
    {
        var result = PlayerCommands.Switch(world, Context(world), targetId, playerId);
        bool refused = !result.IsSuccess && result.Error!.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal);
        if (result.IsSuccess || refused)
            Record(world, playerId, PlayerCommandKind.Switch, targetId.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Switch, Refused: refused, Reason: refused ? result.Error : null));
        return result;
    }

    public Result<Unit> Act(WorldState world, string playerId, ActionType? action, string? powerId = null)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Unit>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if ((AwayRefusal(world, npc, action ?? ActionType.Idle) ?? LiftedPeople.Refusal(world, npc, action)) is { } away) return Result<Unit>.Fail(away); // #263: no turno de trabalho o corpo não responde
        if (PlayerCustody.ActRefusal(world, npc, action) is { } held) return Result<Unit>.Fail(held); // #165
        EndSkipOnCommand(world, playerId);
        bool home = PossessorLore.SeesHome(world, npc); // #209
        var result = PlayerCommands.Act(world, npc.Id, playerId, action, powerId);
        if (result.IsSuccess) PossessorLore.RememberHome(world, npc, home);
        if (result.IsSuccess) PlayerCommands.Witness(world, Context(world), npc.Id, action); // AD-197f: quem convive compara com o costume
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Act, npc.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Act, Action: action, PowerId: powerId));
        return result;
    }

    /// <summary>#263: fora (no trabalho, no mercado) o corpo não responde. #220 (AD-369): e o que o desenvolvimento do corpo ainda não
    /// alcança (<paramref name="needs"/>: andar, conversar, trabalhar...) é recusado pela regra de todo NPC (<see cref="PlayerBody"/>).
    /// <paramref name="speaks"/>: é conversa com quem está ao lado, na mesma altura; vale também no ar.</summary>
    private static string? AwayRefusal(WorldState world, Npc npc, ActionType? needs = null, bool speaks = false)
    {
        if (Impacts.Refusal(world, npc) is { } down) return down; // #1191
        if (needs is ActionType.Travel && LivingWorld.Simulation.Railways.RailTrips.Aboard(world, npc.Id) is { } trip) return $"{PlayerCommands.Conflict} {trip.Line.Name} está em movimento: desça em {trip.Line.Stops[trip.Seat.To].Name}"; // #1505
        if (needs is { } action && PlayerBody.Refusal(world, npc, action) is { } young) return young;
        if (!speaks && needs is not (null or ActionType.Travel or ActionType.UsePower) && LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.Aloft(world, npc))
            return $"{PlayerCommands.Conflict} {npc.Name} está no ar: pouse antes"; // ADR-0073
        if (needs is ActionType.Travel && LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.IsHeld(world, npc))
            return $"{PlayerCommands.Conflict} {npc.Name} está {LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.HeldWord(npc)}"; // ADR-0073
        if (!LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc)) return null;
        if (world.Careers?.JobOf(npc.Id.Value) is { ReturnMs: > 0 } job)
            return $"{PlayerCommands.Conflict} você está no trabalho até {LivingWorld.Simulation.Careers.CareerWork.Clock(world, job.ReturnMs)}";
        // #298: no mercado, no posto ou na loja (fora do mapa) o corpo também não anda nem age: a volta é do motor
        if (LivingWorld.Simulation.Careers.CareerWork.ErrandOf(world, npc) is { } errand)
            return $"{PlayerCommands.Conflict} você está {ErrandPlace(errand.Kind, errand.Place)} e volta {LivingWorld.Simulation.Careers.CareerWork.When(world, errand.BackMs)}";
        return world.Careers?.JobOf(npc.Id.Value) is { } employed
            ? $"{PlayerCommands.Conflict} você está no trabalho até {LivingWorld.Simulation.Careers.CareerWork.Clock(world, employed.ReturnMs)}" : null;
    }

    private static string ErrandPlace(string kind, string? place) => kind switch
    {
        "market" => "no mercado",
        "fair" => "na feira", // #349
        "stall" => "vendendo na feira", // #1027
        "store" => place is { } shop ? $"nas compras ({shop})" : "nas compras",
        "meal" => place is { } eatery ? $"comendo fora ({eatery})" : "comendo fora",
        "doctor" => place is { } name ? $"no {name}" : "no médico",
        "remedy" => "comprando remédio",
        "clothes" => "na loja de roupa",
        "parts" => "buscando a peça do conserto", // #430
        _ => "fora de casa",
    };

    /// <summary>Intenção de passo (−1..1 em cada eixo), não posição: o motor decide onde o corpo chega.</summary>
    public Result<Unit> Move(WorldState world, string playerId, int dx, int dy)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Unit>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if ((AwayRefusal(world, npc, ActionType.Travel) ?? LiftedPeople.Refusal(world, npc, ActionType.Travel)) is { } away) return Result<Unit>.Fail(away); // #263: no turno de trabalho o corpo não responde
        if (LivingWorld.Simulation.Extraordinary.Realtime.PowerMobility.AirOf(world, npc) is not null) return Result<Unit>.Fail($"{PlayerCommands.Conflict} move: {npc.Name} está no ar"); // ADR-0073: no ar só o passo solto
        if (PlayerGround.PoseOf(world, npc) is var at && PlayerCustody.LeaveRefusal(world, npc, new(at.X + dx, at.Y + dy)) is { } held) return Result<Unit>.Fail(held); // #165
        EndSkipOnCommand(world, playerId);
        bool home = PossessorLore.SeesHome(world, npc); // #209
        var result = PlayerCommands.Move(world, Context(world), npc.Id, playerId, dx, dy);
        if (result.IsSuccess) PossessorLore.RememberHome(world, npc, home);
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Move, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Move, Dx: dx, Dy: dy));
        return result;
    }

    public Result<StrikeResult> Strike(WorldState world, string playerId, NpcId target)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<StrikeResult>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if (AwayRefusal(world, npc, ActionType.Travel) is { } away) return Result<StrikeResult>.Fail(away); // #263: no turno de trabalho o corpo não responde
        EndSkipOnCommand(world, playerId);
        var result = PlayerCommands.StrikeWithResult(world, Context(world), npc.Id, playerId, target);
        bool refused = !result.IsSuccess && result.Error!.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal);
        if (result.IsSuccess || refused)
            Record(world, playerId, PlayerCommandKind.Strike, npc.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Strike, TargetId: target.Value, Refused: refused,
                    Reason: refused ? result.Error : null));
        return result;
    }

    /// <summary>#234: levanta a guarda (esquiva ou bloqueio) por uma janela curta; a recusa (409) não muda o mundo nem entra no registro.</summary>
    /// <param name="hold">#1446, só no bloqueio: verdadeiro = quem joga segura o botão (ergue ou renova); falso = soltou; nulo = a janela curta de sempre.</param>
    public Result<Unit> Guard(WorldState world, string playerId, CombatGuard guard, bool? hold = null)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Unit>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if (hold == false)
        {
            if (PlayerCombat.LowerBlock(world, npc))
                Record(world, playerId, PlayerCommandKind.Block, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Block, Held: false));
            return Result<Unit>.Ok(Unit.Value);
        }
        bool held = guard == CombatGuard.Block && LivingWorld.Simulation.Extraordinary.Realtime.PowerCombat.CanBlockHeld(world, npc); // #1426: preso e de pé, ainda apara
        if ((AwayRefusal(world, npc, held ? null : ActionType.Travel) ?? (held ? PlayerBody.Refusal(world, npc, ActionType.Travel) : null)) is { } away) return Result<Unit>.Fail(away); // #263: no turno de trabalho o corpo não responde
        EndSkipOnCommand(world, playerId);
        var kind = guard == CombatGuard.Dodge ? PlayerCommandKind.Dodge : PlayerCommandKind.Block;
        var result = PlayerCommands.Guard(world, npc.Id, playerId, guard, held: hold == true);
        if (result.IsSuccess) Record(world, playerId, kind, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, kind, Held: hold));
        return result;
    }

    /// <summary>AD-197d: interagir com o que está perto (<see cref="PlayerInteractions"/>). A recusa da vontade (ordem contra o que a
    /// pessoa valoriza) também vai ao registro, como a do golpe.</summary>
    public Result<InteractionResult> Interact(WorldState world, string playerId, string kind, long id, string verb, int? resourceId = null,
        long? quantity = null)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<InteractionResult>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        bool speaks = kind == "person" && (verb == "talk" || verb.StartsWith("social:", StringComparison.Ordinal)) && HandReach.Speaks(world, npc, id);
        if (verb != LiftedPeople.LetVerb && (AwayRefusal(world, npc, PlayerBody.ForInteraction(kind, verb), speaks) ?? (verb == "strike" ? null : LiftedPeople.Refusal(world, npc, PlayerBody.ForInteraction(kind, verb)))) is { } away) return Result<InteractionResult>.Fail(away); // #263: no turno de trabalho o corpo não responde; #1361: caído, ainda diz se deixa que o levem
        if (PlayerCustody.InteractRefusal(world, npc, kind) is { } held) return Result<InteractionResult>.Fail(held); // #165
        EndSkipOnCommand(world, playerId);
        bool home = PossessorLore.SeesHome(world, npc); // #209
        var result = PlayerInteractions.Interact(world, Context(world), npc, kind, id, verb, resourceId, quantity);
        if (result.IsSuccess) PossessorLore.RememberHome(world, npc, home);
        if (result.IsSuccess) BeginTaskSkip(world, npc, playerId); // #241: ação longa com o mundo só dele: o tempo acelera até acabar
        bool refused = !result.IsSuccess && result.Error!.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal);
        if (result.IsSuccess || refused)
            Record(world, playerId, PlayerCommandKind.Interact, npc.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Interact, TargetId: kind == PlayerInteractions.WillKind ? npc.Id.Value : id, Refused: refused, // #1442: a troca é sempre do corpo conduzido, diga o pedido o que disser
                    Reason: refused ? result.Error : null, Interaction: kind, Verb: verb, ResourceId: resourceId, Quantity: quantity));
        return result;
    }

    /// <summary>#267: "ir até" uma célula, uma pessoa ou um prédio: o corpo anda sozinho pela rota do motor (<see cref="PlayerGo"/>); 409 ocupado, longe demais ou sem rota. Entra no registro com o alvo já resolvido.</summary>
    public Result<Unit> Go(WorldState world, string playerId, int? x, int? y, long? person, long? building, string? label)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Unit>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if ((AwayRefusal(world, npc, ActionType.Travel) ?? LiftedPeople.Refusal(world, npc, ActionType.Travel)) is { } away) return Result<Unit>.Fail(away);
        var target = PlayerGo.Resolve(world, npc, x, y, person, building);
        if (!target.IsSuccess) return Result<Unit>.Fail(target.Error!);
        if (PlayerCustody.LeaveRefusal(world, npc, target.Value.Cell) is { } held) return Result<Unit>.Fail(held); // #165
        EndSkipOnCommand(world, playerId);
        bool home = PossessorLore.SeesHome(world, npc); // #209
        var result = PlayerGo.Begin(world, Context(world), npc, target.Value, label);
        if (result.IsSuccess) PossessorLore.RememberHome(world, npc, home);
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Go, npc.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Go, Dx: target.Value.Cell.X, Dy: target.Value.Cell.Y, TargetId: target.Value.Person, Interaction: label));
        return result;
    }

    /// <summary>AD-197k: o rumo do passo solto (milésimos por eixo; 0, 0 para): o motor anda o corpo pelo rumo anterior até agora.</summary>
    public Result<Unit> Walk(WorldState world, string playerId, int dx, int dy, bool run = false, int seq = 0, int? pace = null, bool push = false)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<Unit>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        var asked = (X: dx, Y: dy);
        long lastMs = npc.Fine?.CmdMs ?? 0;
        push = push && !PlayerGround.OverFence(world, npc, asked.X, asked.Y); // #1441: no ar por cima da cerca, quem empurrava já passa, sem esperar a tela abrir caminho
        if (push) (dx, dy) = (0, 0); // #1448: quer ir para lá, e o desenho já o segura: o corpo fica; a tecla de correr continua apertada (#1456)
        bool iced = (asked.X != 0 || asked.Y != 0) && LivingWorld.Simulation.Extraordinary.Realtime.PowerElements.IsIced(world, npc); // #1426: andar preso no gelo é forçá-lo
        if (AwayRefusal(world, npc, !iced && (asked.X != 0 || asked.Y != 0) ? ActionType.Travel : null) is { } away) return Result<Unit>.Fail(away); // #263: no turno de trabalho o corpo não responde
        if (iced)
        {
            EndSkipOnCommand(world, playerId);
            LivingWorld.Simulation.Extraordinary.Realtime.PowerElements.Struggle(world, npc);
            Record(world, playerId, PlayerCommandKind.Walk, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Walk, Dx: asked.X, Dy: asked.Y, Run: run ? true : null, Seq: seq > 0 ? seq : null, Pace: run ? pace : null, Push: push ? true : null));
            return Result<Unit>.Ok(Unit.Value);
        }
        if (PlayerCustody.WalkRefusal(world, npc, dx, dy) is { } held) return Result<Unit>.Fail(held); // #165: na beira da cela, com o motivo e o prazo
        // #618 (AD-407): rumo zero é parar ou só perguntar a pose (o cliente pede a cada 1,5 s perto de prédio e ao fim de uma ação);
        // no pulo o corpo já está parado, então só o passo de verdade é o jogador agindo e encerra o pulo
        if (dx != 0 || dy != 0) EndSkipOnCommand(world, playerId);
        LivingWorld.Simulation.Objects.SocialInteractions.WalkOut(world, Context(world), npc, dx, dy); // #1450: andar encerra
        bool home = PossessorLore.SeesHome(world, npc); // #209
        var result = PlayerWalk.Walk(world, Context(world), npc, dx, dy, run, seq, pace);
        if (push && result.IsSuccess) PlayerWalk.Push(world, Context(world), npc, asked.X, asked.Y, lastMs);
        if (result.IsSuccess && (dx != 0 || dy != 0)) LivingWorld.Simulation.Extraordinary.Realtime.PowerCommands.StopCharge(world, Context(world), npc); // ADR-0073: só carrega parado
        if (result.IsSuccess) PossessorLore.RememberHome(world, npc, home);
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Walk, npc.Id.Value, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Walk, Dx: asked.X, Dy: asked.Y, Run: run ? true : null, Seq: seq > 0 ? seq : null, Pace: run ? pace : null, Push: push ? true : null));
        return result;
    }

    /// <summary>AD-197u: o corpo pula (<see cref="PlayerJump"/>): o motor decide; a recusa (409) não muda o mundo nem entra no registro.
    /// Devolve o tempo no ar em ms.</summary>
    public Result<int> Jump(WorldState world, string playerId)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<int>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if ((AwayRefusal(world, npc, ActionType.Travel) ?? LiftedPeople.Refusal(world, npc, ActionType.Travel)) is { } away) return Result<int>.Fail(away); // #263: no turno de trabalho o corpo não responde
        if (PlayerJump.Refusal(world, npc) is { } refused) return Result<int>.Fail(refused); // recusado: nada muda, nem o pulo de tempo
        EndSkipOnCommand(world, playerId);
        var result = PlayerJump.Jump(world, npc);
        if (result.IsSuccess) Record(world, playerId, PlayerCommandKind.Jump, npc.Id.Value);
        return result;
    }

    /// <summary>#241: interrompe a ação que ocupa o corpo (cortar madeira...): o que já saiu da árvore fica nas mãos e o
    /// corpo volta a andar. Sem ação em andamento, 409 e nada muda (nem entra no registro).</summary>
    public Result<BusyView> Interrupt(WorldState world, string playerId)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<BusyView>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        if (PlayerTasks.Of(world, npc) is not null && Skip?.PlayerId == playerId) EndSkip(world, "comando"); // #241: parar a ação solta o salto (volta ao 1:1)
        var done = PlayerTasks.Interrupt(world, Context(world), npc);
        if (done.IsSuccess) Record(world, playerId, PlayerCommandKind.Interrupt, npc.Id.Value);
        return done;
    }

    /// <summary>AD-197d: o que o corpo do jogador alcança agora e o que pode fazer ali (só lê).</summary>
    public static IReadOnlyList<InteractionOffer>? Reach(WorldState world, string playerId) =>
        PlayerCommands.ControlledBy(world, playerId) is { } npc ? PlayerInteractions.Offers(world, npc) : null;

    /// <summary>#271: o hospedeiro deu a sessão por morta: solta o corpo (ver <see cref="PlayerCommands.ReleaseDead"/>); entra no registro como <c>Release</c>.</summary>
    public Result<Npc> ReleaseDead(WorldState world, string playerId)
    {
        var result = PlayerCommands.ReleaseDead(world, Context(world), playerId);
        if (result.IsSuccess) Record(world, playerId, PlayerCommandKind.Release, result.Value!.Id.Value);
        return result;
    }

    /// <summary>#1466: o jogador larga o corpo e ele segue no mundo como qualquer morador (<see cref="PlayerCommands.LetLive"/>).</summary>
    public Result<Npc> LetLive(WorldState world, string playerId)
    {
        EndSkipOnCommand(world, playerId);
        var result = PlayerCommands.LetLive(world, Context(world), playerId);
        if (result.IsSuccess) Record(world, playerId, PlayerCommandKind.LetLive, result.Value!.Id.Value);
        return result;
    }

    /// <summary>AD-197f: convencer a pessoa possuída a ceder (posse comum).</summary>
    public Result<string?> Persuade(WorldState world, string playerId)
    {
        if (PlayerCommands.ControlledBy(world, playerId) is not { } npc)
            return Result<string?>.Fail($"{PlayerCommands.NotFound} jogador não controla nenhum NPC");
        EndSkipOnCommand(world, playerId);
        var result = PlayerCommands.Persuade(world, Context(world), npc.Id, playerId);
        if (result.IsSuccess) Record(world, playerId, PlayerCommandKind.Persuade, npc.Id.Value);
        return result;
    }

    public Result<Npc> Logout(WorldState world, string playerId)
    {
        EndSkipOnCommand(world, playerId);
        var result = PlayerCommands.Logout(world, Context(world), playerId);
        if (result.IsSuccess) Record(world, playerId, PlayerCommandKind.Logout, result.Value!.Id.Value);
        return result;
    }

    /// <summary>AD-197q: amostras do criador de personagem dadas a cada jogador (número → cidade, filtro, tamanho). Estado do
    /// hospedeiro, fora do mundo: o replay o refaz pelos comandos <see cref="PlayerCommandKind.Sample"/> do registro.</summary>
    private readonly Dictionary<string, Dictionary<long, (CityId City, CharacterFilter Filter, int Count)>> _samples = [];

    /// <summary>AD-197q: uma amostra nova do agregado de <paramref name="cityId"/> (pedir outra é outro comando, também registrado).
    /// O número é a posição do comando no registro; o replay passa o gravado (<paramref name="sampleNumber"/>).</summary>
    public Result<CharacterSample> Sample(WorldState world, string playerId, CityId cityId, CharacterFilter filter, int count,
        long? sampleNumber = null)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return Result<CharacterSample>.Fail("playerId: obrigatório");
        long number = sampleNumber ?? Log.Count;
        var result = CharacterCreation.Candidates(world, cityId, number, filter, count);
        if (!result.IsSuccess) return result;
        if (!_samples.TryGetValue(playerId, out var issued)) _samples[playerId] = issued = [];
        issued[number] = (cityId, filter, count);
        Record(world, playerId, PlayerCommandKind.Sample, null, new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Sample,
            CityId: cityId.Value, SampleNumber: number, Filter: filter == CharacterFilter.None ? null : filter, Count: count));
        return result;
    }

    /// <summary>AD-197q: entra como <paramref name="npcId"/> da amostra <paramref name="sampleNumber"/> que este jogador pediu: a
    /// pessoa sai do agregado (materializa) e é encarnada. Recusa (409/404) não muda o mundo nem vai ao registro, salvo a da vontade.</summary>
    public Result<Npc> Create(WorldState world, string playerId, CityId cityId, NpcId npcId, long sampleNumber)
    {
        if (!_samples.TryGetValue(playerId ?? "", out var issued) || !issued.TryGetValue(sampleNumber, out var sample) || sample.City != cityId)
            return Result<Npc>.Fail($"{PlayerCommands.Conflict} amostra desconhecida para este jogador e cidade: peça uma amostra");
        EndSkipOnCommand(world, playerId!);
        var result = CharacterCreation.Enter(world, Context(world), playerId!, cityId, npcId, sampleNumber, sample.Filter, sample.Count);
        bool refused = !result.IsSuccess && result.Error!.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal);
        if (result.IsSuccess || refused)
            Record(world, playerId!, PlayerCommandKind.Create, npcId.Value, new PlayerCommandRecord(0, 0, playerId!, PlayerCommandKind.Create,
                CityId: cityId.Value, SampleNumber: sampleNumber, Refused: refused, Reason: refused ? result.Error : null));
        if (result.IsSuccess) issued.Clear(); // entrou: as amostras dadas já não servem
        return result;
    }

    /// <summary>AD-197t: monta a pessoa que o jogador criou (nome, idade, traços, cidade, família ou chegada, dinheiro, aparência) e a
    /// encarna. O motor valida tudo antes: recusa (409) não muda o mundo nem vai ao registro, salvo a da vontade (como a de encarnar).</summary>
    public Result<Npc> Character(WorldState world, string playerId, CharacterSpec spec)
    {
        if (string.IsNullOrWhiteSpace(playerId)) return Result<Npc>.Fail("playerId: obrigatório");
        var resolved = CharacterBuilder.Resolve(world, playerId, spec);
        bool refused = !resolved.IsSuccess && resolved.Error!.StartsWith(PlayerCommands.Refused, StringComparison.Ordinal);
        if (!resolved.IsSuccess && !refused) return Result<Npc>.Fail(resolved.Error!);
        if (refused)
        {
            Record(world, playerId, PlayerCommandKind.Character, null,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Character, Refused: true, Reason: resolved.Error, Spec: spec));
            return Result<Npc>.Fail(resolved.Error!);
        }
        EndSkipOnCommand(world, playerId);
        var result = CharacterBuilder.Create(world, Context(world), playerId, spec);
        if (result.IsSuccess)
            Record(world, playerId, PlayerCommandKind.Character, result.Value!.Id.Value,
                new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Character, Spec: spec));
        return result;
    }

    /// <summary>#1368: quem conduz o mundo dá um poder a alguém. O registro leva o recorte: o replay não depende dos arquivos de pacote.</summary>
    public Result<ExtraordinaryCarrierState> GivePower(WorldState world, string requestedBy, NpcId npcId, string powerId, string origin, System.Text.Json.Nodes.JsonObject? parcel, string? mastery = null)
    {
        var result = PowerGifts.Give(world, Context(world), npcId, powerId, origin, parcel, mastery);
        if (result.IsSuccess)
            Record(world, requestedBy, PlayerCommandKind.GivePower, npcId.Value,
                new PlayerCommandRecord(0, 0, requestedBy, PlayerCommandKind.GivePower, PowerId: powerId, Origin: origin, Parcel: parcel, Mastery: mastery));
        return result;
    }

    public Result<ExtraordinaryCarrierState?> TakePower(WorldState world, string requestedBy, NpcId npcId, string powerId)
    {
        var result = PowerGifts.Take(world, Context(world), npcId, powerId);
        if (result.IsSuccess)
            Record(world, requestedBy, PlayerCommandKind.TakePower, npcId.Value, new PlayerCommandRecord(0, 0, requestedBy, PlayerCommandKind.TakePower, PowerId: powerId));
        return result;
    }

    /// <summary>Troca a duração do tick do mundo a partir de agora (ADR-0050): Δ em ms, que divide a hora. Quem pede é o hospedeiro
    /// (admin; na AD-197c, a troca de modo com jogador presente); vai para o registro para o replay reproduzir a mesma sequência de Δ.</summary>
    public Result<Unit> SetTickDelta(WorldState world, string requestedBy, int deltaMs)
    {
        if (!WorldMillis.IsValidTickDelta(deltaMs))
            return Result<Unit>.Fail($"Δ inválido: {deltaMs} ms não divide a hora (1 a 3.600.000 ms)");
        if (deltaMs != Log.TickDeltaMs)
            Record(world, requestedBy, PlayerCommandKind.TickDelta, null,
                new PlayerCommandRecord(0, 0, requestedBy, PlayerCommandKind.TickDelta, DeltaMs: deltaMs));
        world.TickDeltaMs = deltaMs; // AD-197c: o comando que vier antes do próximo tick já vê o modo novo (igual no replay)
        return Result<Unit>.Ok(Unit.Value);
    }
}

/// <summary>Reaplica um <see cref="PlayerSessionLog"/> sobre o mundo restaurado do snapshot do começo (AD-196): roda o relógio
/// até o tick de cada comando e o aplica na ordem de chegada. Mesmo snapshot e mesmo registro dão o mesmo mundo; a recusa
/// registrada tem de ser recusada de novo.</summary>
public static class PlayerReplay
{
    public static WorldState Run(
        string snapshotJson, IReadOnlyList<PlayerCommandRecord> records, WorldClock clock, IWorldEventSink sink, long untilMs)
    {
        var world = WorldSnapshot.Deserialize(snapshotJson);
        var service = new PlayerService(sink);
        int delta = WorldMillis.HourTick;
        foreach (var record in records.OrderBy(r => r.AtMs).ThenBy(r => r.Sequence))
        {
            AdvanceTo(clock, world, record.AtMs, delta);
            bool applied = record.Kind switch
            {
                PlayerCommandKind.Incarnate => service.Incarnate(world, new NpcId(record.NpcId!.Value), record.PlayerId,
                    record.Mode ?? PossessionMode.Common, record.Verb == PlayerService.ChosenLife).IsSuccess,
                PlayerCommandKind.Switch => service.Switch(world, new NpcId(record.NpcId!.Value), record.PlayerId).IsSuccess,
                PlayerCommandKind.Act => service.Act(world, record.PlayerId, record.Action, record.PowerId).IsSuccess,
                PlayerCommandKind.Move => service.Move(world, record.PlayerId, record.Dx ?? 0, record.Dy ?? 0).IsSuccess,
                PlayerCommandKind.Strike => service.Strike(world, record.PlayerId, new NpcId(record.TargetId!.Value)).IsSuccess,
                PlayerCommandKind.Persuade => service.Persuade(world, record.PlayerId).IsSuccess,
                PlayerCommandKind.TickDelta => service.SetTickDelta(world, record.PlayerId, record.DeltaMs!.Value).IsSuccess,
                PlayerCommandKind.Advance => service.Advance(world, clock, record.PlayerId, record.Ticks!.Value, record.DeltaMs!.Value).IsSuccess,
                PlayerCommandKind.Sleep => service.Sleep(world, record.PlayerId, record.UntilMs).IsSuccess,
                PlayerCommandKind.Accelerate => service.Accelerate(world, record.PlayerId, record.UntilMs).IsSuccess,
                PlayerCommandKind.Wake => service.EndSkip(world, record.Reason ?? "").IsSuccess,
                PlayerCommandKind.Walk => service.Walk(world, record.PlayerId, record.Dx ?? 0, record.Dy ?? 0, record.Run == true, record.Seq ?? 0, record.Pace, record.Push == true).IsSuccess,
                PlayerCommandKind.Jump => service.Jump(world, record.PlayerId).IsSuccess,
                PlayerCommandKind.Interrupt => service.Interrupt(world, record.PlayerId).IsSuccess,
                PlayerCommandKind.Go => service.Go(world, record.PlayerId, record.Dx, record.Dy, record.TargetId, null, record.Interaction).IsSuccess,
                PlayerCommandKind.UsePower => service.UsePower(world, record.PlayerId, record.PowerId!, record.TargetId, record.Dx, record.Dy, record.HeightM, held: record.Held, cancel: record.Verb == PlayerService.HeldCancel, pace: record.Pace ?? 1, pitch: record.Pitch).IsSuccess, // ADR-0073
                PlayerCommandKind.Charge when record.Verb is PlayerService.FocusOn or PlayerService.FocusOff => service.Focus(world, record.PlayerId, record.Verb == PlayerService.FocusOn).IsSuccess, // #1369
                PlayerCommandKind.Charge => service.Charge(world, record.PlayerId, record.Verb == PlayerService.ChargeOn).IsSuccess,
                PlayerCommandKind.Form => service.Form(world, record.PlayerId, record.Interaction).IsSuccess,
                PlayerCommandKind.GivePower => service.GivePower(world, record.PlayerId, new NpcId(record.NpcId!.Value), record.PowerId!, record.Origin!, record.Parcel, record.Mastery).IsSuccess, // #1368
                PlayerCommandKind.TakePower => service.TakePower(world, record.PlayerId, new NpcId(record.NpcId!.Value), record.PowerId!).IsSuccess,
                PlayerCommandKind.Hotbar => service.SetHotbar(world, record.PlayerId, record.Slots).IsSuccess, // #1452
                PlayerCommandKind.Hand => service.Hand(world, record.PlayerId, record.Verb!, record.ResourceId).IsSuccess,
                PlayerCommandKind.Release => service.ReleaseDead(world, record.PlayerId).IsSuccess, // #271
                PlayerCommandKind.LetLive => service.LetLive(world, record.PlayerId).IsSuccess, // #1466
                PlayerCommandKind.Grow => service.Grow(world, record.PlayerId, record.UntilMs).IsSuccess, // #220
                PlayerCommandKind.Speed => true, // #260: estado do hospedeiro; o que muda o mundo é o Δ, que vai no registro de Δ
                PlayerCommandKind.Dodge => service.Guard(world, record.PlayerId, CombatGuard.Dodge).IsSuccess,
                PlayerCommandKind.Block => service.Guard(world, record.PlayerId, CombatGuard.Block, record.Held).IsSuccess,
                PlayerCommandKind.Sample => service.Sample(world, record.PlayerId, new CityId(record.CityId!.Value),
                    record.Filter ?? CharacterFilter.None, record.Count ?? CharacterCreation.DefaultCount, record.SampleNumber).IsSuccess,
                PlayerCommandKind.Create => service.Create(world, record.PlayerId, new CityId(record.CityId!.Value),
                    new NpcId(record.NpcId!.Value), record.SampleNumber!.Value).IsSuccess,
                PlayerCommandKind.Character => service.Character(world, record.PlayerId, record.Spec!).IsSuccess,
                PlayerCommandKind.Interact => service.Interact(world, record.PlayerId, record.Interaction!, record.TargetId!.Value,
                    record.Verb!, record.ResourceId, record.Quantity).IsSuccess,
                _ => service.Logout(world, record.PlayerId).IsSuccess,
            };
            if (applied == record.Refused) throw new InvalidOperationException($"replay divergiu no comando {record.Sequence}");
            if (record.Kind == PlayerCommandKind.TickDelta) delta = record.DeltaMs!.Value;
        }

        AdvanceTo(clock, world, untilMs, delta);
        return world;
    }

    /// <summary>Os mesmos ticks que o hospedeiro rodou: Δ em vigor, parando em cada hora cheia (<see cref="WorldClock.Tick(WorldState, int)"/>).</summary>
    private static void AdvanceTo(WorldClock clock, WorldState world, long atMs, int delta)
    {
        while (world.CurrentDate.TotalMilliseconds < atMs)
            clock.Tick(world, delta);
        if (world.CurrentDate.TotalMilliseconds != atMs)
            throw new InvalidOperationException($"replay passou do instante {atMs} ms com Δ = {delta} ms");
    }
}
