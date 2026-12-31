using System.Globalization;
using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Players;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Api.Advance;

/// <summary>#1466: o pedido de avançar: por <paramref name="Years"/> anos, até a data <paramref name="UntilMs"/> ou até o acontecimento <paramref name="Happening"/> (um só dos
/// três). <paramref name="PersonId"/>: de quem é o acontecimento e quem importa a quem só observa; sem ele, o personagem de quem pede. <paramref name="Stops"/>: as paradas ligadas;
/// nulo, as que vêm ligadas. <paramref name="Body"/>: <see cref="AdvanceService.Live"/> ou <see cref="AdvanceService.Watch"/>.</summary>
public sealed record AdvanceRequest(string? PlayerId = null, int? Years = null, long? UntilMs = null, string? Happening = null, long? PersonId = null,
    IReadOnlyList<string>? Stops = null, string? Body = null);

/// <summary>#1466: quem estava num corpo quando se pediu o avanço. <paramref name="Back"/>: no fim, voltou ao corpo; <paramref name="Note"/>, por que não.</summary>
public sealed record AdvancePlayerView(string PlayerId, long NpcId, string Name, string Body, bool Agreed, bool? Back = null, string? Note = null);

/// <summary>#1466: o avanço agora. <paramref name="Phase"/>: none, waiting (falta o acordo de alguém), running, paused ou done. <paramref name="Progress"/> (0 a 1) e
/// <paramref name="LeftSeconds"/> só com destino certo; <paramref name="ReturnMs"/> é o instante salvo antes de começar.</summary>
public sealed record AdvanceView(string Phase, string? AskedBy = null, string? Goal = null, long FromMs = 0, long NowMs = 0, long UntilMs = 0, double? Progress = null, double? LeftSeconds = null,
    double? HoursPerSecond = null, long? ReturnMs = null, long People = 0, long Births = 0, long Deaths = 0, IReadOnlyList<AdvancePlayerView>? Players = null,
    string? Ended = null, string? EndedText = null, AdvanceSummary? Summary = null)
{
    public static readonly AdvanceView None = new("none");
}

public sealed record AdvanceReply(int Status, AdvanceView? View, string? Error = null)
{
    public bool Ok => Error is null;
}

/// <summary>#1466: «Avançar até». Conduz o laço no ritmo máximo, com os mesmos ticks do pulo, até uma data ou um acontecimento, e conta o que se passou. Não anda um tick
/// sequer por conta própria: põe o ritmo, ouve os acontecimentos e, depois de cada tick, diz se é hora de parar. Quem conduzia um corpo o larga no mundo (<see
/// cref="PlayerService.LetLive"/>): a pessoa envelhece e vive sozinha, e no fim o jogador volta a ela, se quis e se ela ainda vive.</summary>
public sealed class AdvanceService(WorldHost host, SimulationHost simulation, PlayerCommandGateway gateway, SavedWorldLibrary library,
    BufferingWorldEventSink sink, AdvanceOptions? options = null)
{
    /// <summary>O personagem vive sozinho e o jogador volta a ele no fim.</summary>
    public const string Live = "live";

    /// <summary>O personagem vive sozinho e o jogador fica só observando, também depois.</summary>
    public const string Watch = "watch";

    private sealed class Seat(string player, Npc npc, string body)
    {
        public string Player => player;
        public NpcId Npc => npc.Id;
        public string Name { get; } = npc.Name;
        public PossessionMode Mode { get; } = npc.ControlMode ?? PossessionMode.Common;
        public string Body { get; set; } = body;
        public bool Agreed { get; set; }
        public bool? Back { get; set; }
        public string? Note { get; set; }
    }

    private sealed class Run
    {
        public required Guid World;
        public required string AskedBy;
        public required string Goal;
        public required long UntilMs;
        public AdvanceHappening? Happening;
        public NpcId? Person;
        public required IReadOnlyList<AdvanceStop> Stops;
        public required List<Seat> Seats;
        public required long AskedAt;
        public string Phase = "waiting";
        public long FromMs;
        public long? ReturnMs;
        public (bool, int, int?) Controls;
        public AdminPauseState? WasPaused;
        public AdvanceTally? Tally;
        public AdvanceSummary? Summary;
        public string? Ended, EndedText;
        public readonly Dictionary<long, string> Matter = [];
        public readonly HashSet<(long, string)> Dangers = []; // os perigos que já estavam lá: só um novo para o tempo
        public readonly SpeedMeter Meter = new(10_000);
    }

    private Run? _run;
    private long _signal;

    public AdvanceOptions Options { get; } = options ?? new AdvanceOptions();

    /// <summary>O relógio real (um manual nos testes): o tempo que falta e a paciência com quem sumiu.</summary>
    public TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>none, waiting, running, paused ou done; para o status que o cliente já lê.</summary>
    public string Phase => _run?.Phase ?? "none";

    /// <summary>O avanço conduz o mundo: janela aberta de um jogador não o segura.</summary>
    public bool Running => _run?.Phase == "running";

    /// <summary>Antes de cada tick: quem entrou num corpo com o tempo voando não vive dias sem ser ouvido, e o avanço acaba ali. O mundo espera: o avanço está em pausa, ou acabou e o resumo ainda está aberto. Quem some por <see cref="AdvanceOptions.SilentMinutes"/> não prende o mundo.</summary>
    public bool Holds()
    {
        if (_run is not { } run || Left(run)) return false;
        if (run.Phase == "waiting") Settle(run);
        else if (run.Phase is "running" or "paused" && PlayerService.Bodies(host.Current) is [var taken, ..])
            Finish(run, "joined", $"Alguém entrou em {taken.Name}: o tempo volta ao ritmo de quem joga.");
        if (_run is not { Phase: "paused" or "done" }) return false;
        if (Clock.GetElapsedTime(_signal).TotalMinutes < Options.SilentMinutes) return true;
        if (run.Phase == "paused") Finish(run, "silence", "Ninguém deu mais sinal, e o avanço acabou aqui.");
        else _run = null;
        return false;
    }

    public AdvanceView View()
    {
        lock (library.Gate)
        {
            _signal = Clock.GetTimestamp();
            if (_run is not { } run || Left(run)) return AdvanceView.None;
            if (run.Phase == "waiting" && Clock.GetElapsedTime(run.AskedAt).TotalMinutes >= Options.SilentMinutes)
            {
                _run = null;
                return AdvanceView.None;
            }
            return Shown(run);
        }
    }

    private AdvanceView Shown(Run run)
    {
        var world = host.Current;
        long now = run.Summary?.ToMs ?? world.CurrentDate.TotalMilliseconds;
        double pace = run.Phase == "running" ? run.Meter.HoursPerSecond : 0;
        bool dated = run.Happening is null && run.Phase != "waiting";
        return new AdvanceView(run.Phase == "running" && simulation.IsPaused ? "paused" : run.Phase, run.AskedBy, run.Goal, run.FromMs, now, run.UntilMs,
            dated ? Math.Clamp((now - run.FromMs) / (double)Math.Max(1, run.UntilMs - run.FromMs), 0, 1) : null,
            dated && pace > 0 ? Math.Max(0, (run.UntilMs - now) / (double)WorldMillis.PerHour / pace) : null, pace > 0 ? pace : null, run.ReturnMs,
            run.Summary?.PeopleAfter ?? AdvanceTally.PeopleOf(world), run.Tally?.Births ?? 0, run.Tally?.Deaths ?? 0,
            [.. run.Seats.Select(s => new AdvancePlayerView(s.Player, s.Npc.Value, s.Name, s.Body, s.Agreed, s.Back, s.Note))], run.Ended, run.EndedText, run.Summary);
    }

    /// <summary>Pede o avanço. O administrador (<paramref name="admin"/>) começa já; quem joga, se é o único num corpo; com outros, quando todos concordarem.</summary>
    public AdvanceReply Ask(AdvanceRequest request, string? player, bool admin)
    {
        library.Settling?.Invoke(); // #691: o que um universo parado vive hoje acaba antes
        lock (library.Gate)
        {
            _signal = Clock.GetTimestamp();
            var world = host.Current;
            if (_run is { } open && !Left(open) && open.Phase != "done") return No(409, "Já há um avanço de tempo em curso.");
            if (library.Waits?.Invoke() == true) return No(409, MultiverseService.BusyError);
            if (!simulation.AutoRhythm || simulation.ManualDeltaMs is not null) return No(409, "O passo do tempo está fixado pelo administrador.");
            var body = player is null ? null : PlayerCommands.ControlledBy(world, player);
            if (!admin && body is null) return No(403, "Só o administrador, ou quem está num personagem, avança o tempo.");
            if (!admin && simulation.IsPaused) return No(409, PlayerCommandGateway.PausedError);
            if (request.Body is not (null or Live or Watch)) return No(400, $"body: {Live} ou {Watch}");

            var calendar = world.Calendar;
            long now = world.CurrentDate.TotalMilliseconds;
            long most = now + WorldMillis.FromHours(calendar.HoursPerYear * Options.MaxYears);
            if ((request.Years is null ? 0 : 1) + (request.UntilMs is null ? 0 : 1) + (request.Happening is null ? 0 : 1) != 1) return No(400, "Escolha um período, uma data ou um acontecimento.");
            if (request.Years is { } years && (years < 1 || years > Options.MaxYears)) return No(400, $"years: de 1 a {Options.MaxYears}");
            if (request.UntilMs is { } date && (date <= now || date > most)) return No(400, $"untilMs: depois de agora e a no máximo {Options.MaxYears} anos");
            AdvanceHappening? happening = null;
            if (request.Happening is { } wanted)
            {
                happening = Options.Happenings.FirstOrDefault(h => h.Id == wanted);
                if (happening is null) return No(400, $"happening: um de {string.Join(", ", Options.Happenings.Select(h => h.Id))}");
                if (happening.NeedsMultiverse && world.Multiverse is null) return No(409, happening.Tip ?? "Isso não acontece neste mundo.");
            }
            var person = request.PersonId is { } id ? world.FindNpc(new NpcId(id)) : body;
            if (request.PersonId is not null && person is not { IsAlive: true }) return No(400, "personId: essa pessoa não está viva neste mundo");
            if (happening?.Of is not null && person is null) return No(400, "Escolha antes de quem é esse acontecimento.");
            foreach (string stop in request.Stops ?? [])
                if (Options.Stops.All(s => s.Id != stop)) return No(400, $"stops: {string.Join(", ", Options.Stops.Select(s => s.Id))}");

            var run = new Run
            {
                World = library.CurrentId,
                AskedBy = player ?? "admin",
                AskedAt = Clock.GetTimestamp(),
                Goal = GoalOf(request, happening, person, world),
                UntilMs = request.UntilMs is { } at ? (at + WorldMillis.PerHour - 1) / WorldMillis.PerHour * WorldMillis.PerHour
                    : request.Years is { } count ? now + WorldMillis.FromHours(calendar.HoursPerYear * count) : most,
                Happening = happening,
                Person = person?.Id,
                Stops = [.. Options.Stops.Where(s => request.Stops?.Contains(s.Id) ?? s.On)],
                Seats = SeatsOf(world),
            };
            foreach (var seat in run.Seats)
                if (seat.Player == player) (seat.Body, seat.Agreed) = (request.Body ?? Live, true);
            _run = run;
            if (admin || run.Seats.All(s => s.Agreed)) Begin(run, world);
            return Yes(run);
        }
    }

    private static List<Seat> SeatsOf(WorldState world) =>
        [.. PlayerService.Bodies(world).Select(n => new Seat(n.ControllerId!, n, Live))];

    /// <summary>Quem saiu do jogo não segura os outros, e quem chegou também decide. Se quem pediu saiu, o pedido cai; se já não falta ninguém, o tempo anda.</summary>
    private void Settle(Run run)
    {
        var world = host.Current;
        run.Seats = [.. SeatsOf(world).Select(now => run.Seats.FirstOrDefault(s => s.Player == now.Player && s.Npc == now.Npc) ?? now)];
        if (run.Seats.All(s => s.Player != run.AskedBy)) _run = null;
        else if (run.Seats.All(s => s.Agreed) && !simulation.IsPaused && library.Waits?.Invoke() != true) Begin(run, world);
    }

    private static string GoalOf(AdvanceRequest request, AdvanceHappening? happening, Npc? person, WorldState world) =>
        happening is { } h ? h.Of is null ? $"Até {Lower(h.Label)}" : $"Até {Lower(h.Label)} ({person!.Name})"
        : request.Years is { } years ? years == 1 ? "Um ano" : $"{years} anos" : "Até a data escolhida";

    private static string Lower(string label) => char.ToLowerInvariant(label[0]) + label[1..];

    /// <summary>A resposta de um dos outros jogadores. Um não encerra o pedido; com o último sim, o tempo anda.</summary>
    public AdvanceReply Answer(string player, bool agree, string? body)
    {
        lock (library.Gate)
        {
            if (_run is not { Phase: "waiting" } run || Left(run)) return No(409, "Não há pedido de avanço esperando resposta.");
            var world = host.Current;
            Settle(run);
            if (run.Phase != "waiting" || _run is null) return No(409, "Não há pedido de avanço esperando resposta.");
            if (run.Seats.FirstOrDefault(s => s.Player == player) is not { } seat) return No(403, "Só quem está num personagem responde.");
            if (body is not (null or Live or Watch)) return No(400, $"body: {Live} ou {Watch}");
            if (!agree)
            {
                _run = null;
                return new AdvanceReply(200, AdvanceView.None);
            }
            (seat.Agreed, seat.Body) = (true, body ?? Live);
            if (!run.Seats.All(s => s.Agreed)) return Yes(run);
            if (simulation.IsPaused) return No(409, PlayerCommandGateway.PausedError);
            if (library.Waits?.Invoke() == true) return No(409, MultiverseService.BusyError);
            Begin(run, world);
            return Yes(run);
        }
    }

    /// <summary>Pausar, continuar, desistir ou fechar o resumo: o administrador, quem está no avanço ou quem conduz um corpo.</summary>
    public AdvanceReply Order(string order, string? player, bool admin)
    {
        lock (library.Gate)
        {
            _signal = Clock.GetTimestamp();
            if (_run is not { } run || Left(run)) return No(409, "Não há avanço de tempo em curso.");
            if (!admin && run.Seats.All(s => s.Player != player) && (player is null || PlayerCommands.ControlledBy(host.Current, player) is null))
                return No(403, "Só o administrador, ou quem está num personagem, o conduz.");
            switch (order, run.Phase)
            {
                case ("pause", "running"): run.Phase = "paused"; run.Meter.Reset(); break;
                case ("resume", "paused" or "running"): // andando, quem o segura é a pausa do administrador
                    if (simulation.IsPaused && !admin) return No(409, PlayerCommandGateway.PausedError);
                    simulation.Resume();
                    run.Phase = "running";
                    break;
                case ("stop", "running" or "paused"): Finish(run, "stopped", "Você parou aqui."); break;
                case ("stop", "waiting") or ("close", "done"):
                    _run = null;
                    return new AdvanceReply(200, AdvanceView.None);
                default: return No(409, "Isso não cabe agora.");
            }
            return Yes(run);
        }
    }

    private AdvanceReply Yes(Run run) => new(200, Shown(run));
    private static AdvanceReply No(int status, string error) => new(status, null, error);

    private void Begin(Run run, WorldState world)
    {
        run.ReturnMs = library.SaveToReturn(world) is { } saved ? WorldMillis.FromHours(saved) : null; // antes de qualquer mudança: quem volta acha o mundo e o corpo como estavam
        run.WasPaused = simulation.IsPaused ? simulation.AdminPause ?? new AdminPauseState(run.AskedBy, "pausa", world.CurrentDate.TotalHours, SimulationHost.SilentClientHours, true) : null;
        run.Controls = simulation.Controls;
        run.FromMs = world.CurrentDate.TotalMilliseconds;
        Care(run, world);
        foreach (var seat in run.Seats) gateway.LetLive(seat.Player);
        run.Tally = new AdvanceTally(world, Options, id => run.Matter.GetValueOrDefault(id.Value)).Begin();
        NewDanger(run, world); // o que já aflige o corpo não para o tempo na primeira hora
        var paces = world.Players.Time.LongPacesOn(world.Calendar);
        simulation.SetAccelerated(true, paces.FirstOrDefault(p => p.HoursPerSecond is null)?.Rung ?? paces.LastOrDefault()?.Rung ?? SimulationHost.SkipRung);
        simulation.Resume();
        sink.Heard = evt => Hear(run, world, evt);
        run.Phase = "running";
    }

    /// <summary>Quem importa: o corpo de cada um, a pessoa escolhida, quem se acompanha, e a família deles. Quem entrou na conta não sai: a viúva ainda chora o marido.</summary>
    private static void Care(Run run, WorldState world)
    {
        void Add(NpcId? id, string why)
        {
            if (id is { } known) run.Matter.TryAdd(known.Value, why);
        }
        var centers = run.Seats.Select(s => s.Npc).ToHashSet();
        foreach (var id in centers) Add(id, "personagem");
        if (run.Person is { } person && centers.Add(person)) Add(person, "acompanhada");
        foreach (var id in centers)
        {
            if (world.FindNpc(id) is not { } npc) continue;
            Add(npc.Spouse, "cônjuge");
            Add(npc.MotherId, "mãe");
            Add(npc.FatherId, "pai");
            if (npc.IsAlive && npc.Household is { } home && world.FindHousehold(home) is { } household)
                foreach (var member in household.Members) Add(member, "da casa");
        }
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.MotherId is { } mother && centers.Contains(mother) || npc.FatherId is { } father && centers.Contains(father)) Add(npc.Id, "filho");
            if (world.CognitionLog.IsWatchlisted(npc.Id)) Add(npc.Id, "acompanhada");
        }
    }

    private void Hear(Run run, WorldState world, WorldEvent evt)
    {
        if (!ReferenceEquals(host.Current, world) || run.Phase != "running") return;
        if (AdvanceTally.OfPeople(evt))
        {
            if (evt.Kind == WorldEventKind.Birth && ParentIn(run, world, evt)) run.Matter.TryAdd(AdvanceTally.PeopleIn(world, evt)[0].Value, "filho");
            if (run.Ended is null && ReasonOf(run, world, evt) is { } why) (run.Ended, run.EndedText) = (why, AdvanceTally.TextOf(world, evt));
        }
        run.Tally!.Hear(evt);
    }

    private static bool ParentIn(Run run, WorldState world, WorldEvent evt) =>
        AdvanceTally.PeopleIn(world, evt) is { Count: > 1 } born && born.Skip(1).Any(p => p == run.Person || run.Seats.Any(s => s.Npc == p));

    /// <summary>Este acontecimento para o tempo? O próprio procurado, uma parada ligada ou o fim do mundo.</summary>
    private static string? ReasonOf(Run run, WorldState world, WorldEvent evt)
    {
        if (run.Happening is { } wanted && wanted.Kinds.Contains(evt.Kind))
        {
            var people = wanted.Of is null ? null : AdvanceTally.PeopleIn(world, evt);
            if (people is null || (wanted.Of == AdvanceHappening.Child ? people.Skip(1) : people).Any(p => p == run.Person)) return "happened";
        }
        foreach (var stop in run.Stops)
            if (stop.Danger ? stop.Kinds.Contains(evt.Kind) && evt.Payload.Split('|') is { Length: > 1 } said && long.TryParse(said[1], CultureInfo.InvariantCulture, out long victim) && Mine(run).Any(p => p.Value == victim)
                : stop.Kinds.Contains(evt.Kind) && (!stop.OfThoseWhoMatter || AdvanceTally.PeopleIn(world, evt).Any(p => run.Matter.ContainsKey(p.Value)))) return stop.Id;
        return evt.Kind == WorldEventKind.WorldEnded ? "ended" : null;
    }

    /// <summary>Os corpos de quem avança e a pessoa escolhida.</summary>
    private static IEnumerable<NpcId> Mine(Run run)
    {
        foreach (var seat in run.Seats) yield return seat.Npc;
        if (run.Person is { } person && run.Seats.All(s => s.Npc != person)) yield return person;
    }

    /// <summary>O perigo que um desses corpos não corria no tick anterior: necessidade quase no fim, fogo ou frio que já fere, cama ou saúde baixa. O que passou volta a
    /// contar. Só lê o mundo; nulo sem perigo novo.</summary>
    private string? NewDanger(Run run, WorldState world)
    {
        string? told = null;
        foreach (var id in Mine(run))
        {
            if (world.FindNpc(id) is not { IsAlive: true } npc) continue;
            var now = new List<(string Id, string Text)>();
            foreach (var (need, level) in CareWatch.Dangers(world, npc))
                if (level == CareLevel.Last || (level == CareLevel.Danger && need is not ("hunger" or "thirst" or "sleep"))) now.Add((need, DangerText(world, need)));
            if (npc.Health < Options.DangerHealth) now.Add(("health", $"a saúde caiu a {npc.Health}"));
            if (SickBehavior.IsBedridden(world, id)) now.Add(("bed", "doença, de cama"));
            run.Dangers.RemoveWhere(d => d.Item1 == id.Value && now.All(n => n.Id != d.Item2));
            foreach (var (danger, text) in now)
                if (run.Dangers.Add((id.Value, danger))) told ??= $"{npc.Name} corre perigo: {text}.";
        }
        return told;
    }

    private static string DangerText(WorldState world, string id) => id switch
    {
        "hunger" => "fome",
        "thirst" => "sede",
        "sleep" => "exaustão",
        "cold" => "frio",
        "fire" => "fogo por perto",
        _ => HomeLife.Catalog(world)?.Find(id)?.Name.ToLowerInvariant() ?? id,
    };

    /// <summary>Depois de cada tick do laço, com o mundo preso: chegou, aconteceu, ou segue.</summary>
    public void AfterTick(WorldState world)
    {
        if (_run is not { Phase: "running" } run || Left(run)) return;
        var date = world.CurrentDate;
        run.Meter.Note(Clock.GetElapsedTime(0, Clock.GetTimestamp()).TotalMilliseconds, date.TotalMilliseconds);
        if (date.MillisecondOfHour == 0 && date.Hour == 0)
        {
            Care(run, world);
            if (date.Day == 0) run.Tally!.Sample();
        }
        if (run.Ended is null && run.Stops.FirstOrDefault(s => s.Danger) is { } watch && NewDanger(run, world) is { } danger) (run.Ended, run.EndedText) = (watch.Id, danger);
        if (run.Ended is { } why) Finish(run, why, run.EndedText!);
        else if (date.TotalMilliseconds >= run.UntilMs)
            Finish(run, run.Happening is null ? "arrived" : "never", run.Happening is null ? "Chegou a data." : $"Não aconteceu em {Options.MaxYears} anos.");
    }

    private void Finish(Run run, string why, string text)
    {
        (run.Ended, run.EndedText, run.Phase) = (why, text, "done");
        sink.Heard = null;
        var world = host.Current;
        run.Summary = run.Tally!.Close();
        simulation.Controls = run.Controls;
        foreach (var seat in run.Seats) Return(world, seat);
        if (run.WasPaused is { } pause) simulation.PauseFor(pause.Actor, pause.Reason, pause.MaxTicks, world.CurrentDate.TotalHours, pause.WhileSignalled);
        _signal = Clock.GetTimestamp();
    }

    private void Return(WorldState world, Seat seat)
    {
        if (world.FindNpc(seat.Npc) is not { IsAlive: true })
        {
            (seat.Back, seat.Note) = (false, $"{seat.Name} morreu durante o avanço.");
            return;
        }
        if (PlayerCommands.ControlledBy(world, seat.Player) is { } now) // voltou por conta própria, ou já joga com outra pessoa
        {
            seat.Back = now.Id == seat.Npc;
            if (seat.Back == false) seat.Note = $"{seat.Name} segue a própria vida: você já está em {now.Name}.";
            return;
        }
        if (seat.Body == Watch) return;
        if (world.FindNpc(seat.Npc)!.ControllerId is not null)
        {
            (seat.Back, seat.Note) = (false, $"Outra pessoa já joga com {seat.Name}.");
            return;
        }
        seat.Back = gateway.Resume(seat.Player, seat.Npc, seat.Mode);
        if (seat.Back == false) seat.Note = $"{seat.Name} não aceitou você de volta.";
    }

    /// <summary>O mundo aberto já não é o do avanço (abriu-se outro, voltou-se no tempo): ele não vale mais, e o ritmo dele não segue no mundo novo.</summary>
    private bool Left(Run run)
    {
        if (run.World == library.CurrentId) return false;
        if (run.Phase is "running" or "paused" && simulation.Accelerated) simulation.Controls = run.Controls;
        if (run.Phase is "running" or "paused") sink.Heard = null;
        _run = null;
        return true;
    }
}
