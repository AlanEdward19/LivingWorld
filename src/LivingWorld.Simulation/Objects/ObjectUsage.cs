using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Geography.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>Uma peça e o uso dela como o motor os resolveu: o prédio, a peça, o uso do catálogo e o lugar onde o corpo fica (milésimos de célula) e para onde olha.</summary>
public sealed record UseTarget(Building Building, int Piece, ObjectDescriptor Descriptor, ObjectUseDef Use, CellCoord Cell, int Floor, long FineX, long FineY, double Facing);

/// <summary>Uma ação da fila: o id do uso, o nome dele ("Tomar banho") e o do objeto ("Chuveiro").</summary>
public sealed record QueueView(string Use, string Label, string Object);

/// <summary>#255 (S2 do sandbox): usar um objeto da casa, tudo pelo catálogo (<see cref="ObjectUseDef"/>). O corpo, de jogador ou de NPC, anda até o lugar
/// de uso da peça (o motor leva, pelo mesmo chão do passo), vira para ela e só então a ação começa; ela dura o que o catálogo diz, a necessidade sobe
/// durante (em fatias, não de uma vez) e interromper mantém o que já subiu. Ocupa o corpo como a lenha (<see cref="BodyTask"/>), com fila de até
/// <see cref="Npc.MaxUseQueue"/> ações. Tudo determinístico: eventos agendados no tempo de mundo (<see cref="BodyTaskSystem"/>), sem tick por pessoa.</summary>
public static class ObjectUsage
{
    /// <summary>O <c>Action</c> do <see cref="BodyTask"/> de um uso de objeto.</summary>
    public const string Action = "use";

    private const long MinuteMs = 60_000;
    private const long SliceMinMs = 15_000;
    private const long SliceMaxMs = 5 * MinuteMs;

    /// <summary>Quanto o corpo espera por uma passagem que não abre (gente na frente) antes de desistir do uso.</summary>
    private const long GiveUpMs = 2 * MinuteMs;

    public static bool Active(Npc npc) => npc.BodyTask is { Action: Action };

    /// <summary>O uso que já passou do fim mas cujo evento ainda não correu (o tick chegou antes dele): assenta agora, para nada ser perdido nem sobrescrito.</summary>
    public static void SettleDue(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.BodyTask is { Action: Action } task && world.CurrentDate.TotalMilliseconds >= task.UntilMs && task.Doing) Step(world, ctx, npc, task.StartedAtMs);
    }

    /// <summary>#1147 (<c>bedtime.chain</c>): de hora em hora, o uso de quem mora junto que já acabou dentro da hora que passou assenta antes de esta pessoa decidir. Sem isto o vaso usado das 18:00 às 18:05 ainda parecia ocupado às 19:00
    /// para quem decidia antes do evento do fim: a casa inteira esperava, o vaso ficava vazio e só às 20:00 alguém ia (um uso a cada duas horas; a família de cinco perdia o sono, a saúde, o emprego e a comida na fila).</summary>
    internal static void SettleHousemates(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.FineTime || npc.ExtraNeeds is null || npc.Household is not { } household || world.FindHousehold(household) is not { Members.Count: > 1 } home || CriticalNeeds.RulesOf(world) is not { Bedtime.Chain: true }) return;
        foreach (var member in home.Members)
            if (member != npc.Id && world.FindNpc(member) is { IsAlive: true, BodyTask: { Action: Action, Doing: true } } mate) SettleDue(world, ctx, mate);
    }

    /// <summary>A peça e o uso resolvidos (ou o motivo da recusa). Não olha quem usa.</summary>
    public static Result<UseTarget> Resolve(WorldState world, long buildingId, int piece, string useId)
    {
        if (world.ObjectCatalog is not { } catalog || world.FindBuilding(new BuildingId(buildingId)) is not { Position: { } origin } building)
            return Result<UseTarget>.Fail($"{PlayerCommands.NotFound} o prédio não tem móveis");
        var pieces = HomeFurniture.Of(building, catalog);
        if (piece < 0 || piece >= pieces.Count || pieces[piece].Spot is not { } spot)
            return Result<UseTarget>.Fail($"{PlayerCommands.NotFound} a peça não está na casa");
        if (catalog.Find(pieces[piece].Id) is not { } descriptor || (descriptor.Uses?.FirstOrDefault(u => u.Id == useId) ?? HomeRepair.UseOn(world, descriptor, useId)) is not { } use) // #427: consertar a peça quebrada (o uso do dado do conserto, no lugar do primeiro uso dela)
            return Result<UseTarget>.Fail($"{PlayerCommands.NotFound} esse objeto não tem esse uso");
        var cell = new CellCoord(origin.X + spot.Cell.X, origin.Y + spot.Cell.Y);
        double turns = spot.Facing / 360.0, cos = DeterministicMath.CosTurns(turns), sin = DeterministicMath.SinTurns(turns);
        double sx = use.Slot?[0] ?? 0.0, sz = use.Slot?[1] ?? 0.0;
        double cellM = Math.Max(0.1, world.Players.CellM);
        // #266: o lugar do uso é medido a partir do centro da pegada (a cama de 1×2 deita no meio), e o corpo fica dentro dela
        var body = FurnitureBody.Of(descriptor, cell, spot.Facing);
        var (cx, cy) = ObjectFootprint.CenterOffset(body.Width, body.Depth, spot.Facing);
        var cells = body.Cells.ToList();
        long fx = cell.X * FinePose.PerCell + 500 + (long)Math.Round((cx + (sx * cos + sz * sin) / cellM) * FinePose.PerCell);
        long fy = cell.Y * FinePose.PerCell + 500 + (long)Math.Round((cy + (-sx * sin + sz * cos) / cellM) * FinePose.PerCell);
        fx = Math.Clamp(fx, cells.Min(c => c.X) * FinePose.PerCell + 40, (cells.Max(c => c.X) + 1) * FinePose.PerCell - 40);
        fy = Math.Clamp(fy, cells.Min(c => c.Y) * FinePose.PerCell + 40, (cells.Max(c => c.Y) + 1) * FinePose.PerCell - 40);
        cell = new CellCoord((int)Math.Floor((double)fx / FinePose.PerCell), (int)Math.Floor((double)fy / FinePose.PerCell));
        if (!OnOwnFloor(building, spot.Floor, new CellCoord(cell.X - origin.X, cell.Y - origin.Y))) // #324: o corpo de quem usa fica no piso da casa dona da peça, nunca do outro lado da divisa
            return Result<UseTarget>.Fail($"{PlayerCommands.Conflict} o lugar de uso dessa peça fica fora da casa");
        return Result<UseTarget>.Ok(new UseTarget(building, piece, descriptor, use, cell, spot.Floor, fx, fy, spot.Facing + use.Facing));
    }

    /// <summary>#324: a célula (local do prédio) é piso andável da planta no andar da peça.</summary>
    private static bool OnOwnFloor(Building building, int floor, CellCoord local)
    {
        var layout = BuildingLayoutCache.Of(building);
        return floor >= 0 && floor < layout.Layout.FloorLayouts.Count && layout.IsWalkable(floor, local);
    }

    /// <summary>Quem está com a peça (indo até ela ou usando) e ocupa o uso, fora <paramref name="except"/>.</summary>
    public static Npc? OccupiedBy(WorldState world, long buildingId, int piece, Npc except)
    {
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other.Id != except.Id && other.BodyTask is { Action: Action, Use: { } use } task && task.Building == buildingId && task.Piece == piece
                && Resolve(world, buildingId, piece, use) is { IsSuccess: true, Value.Use.Occupies: true })
                return other;
        return null;
    }

    /// <summary>#301: na hora de deitar, o que o dado manda atender antes da cama (<paramref name="before"/>: o vaso) está abaixo do nível e a peça da casa que o atende está com outra pessoa
    /// (o cônjuge no vaso): a pessoa espera a vez em vez de deitar com a bexiga cheia e acordar de madrugada. Chamado quando <see cref="TryCare"/> não achou peça livre.</summary>
    public static bool WaitsTurnBeforeBed(WorldState world, Npc npc, IReadOnlyDictionary<string, double>? before)
    {
        if (before is null || npc.ControllerId is not null && !CriticalNeeds.FreeBody(world, npc) || world.ObjectCatalog is not { } catalog || HomeLife.HomeOf(world, npc) is not { } home) return false; // #397: o corpo do jogador no livre-arbítrio espera a vez como o parceiro
        long now = world.CurrentDate.TotalMilliseconds;
        var pieces = HomeFurniture.Of(home, catalog);
        foreach (var (needId, level) in before)
        {
            if ((HomeLife.Value(world, npc, needId, now) ?? 100) >= level) continue;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses }) continue;
                foreach (var use in uses)
                    if (use is { Action: null, Hidden: false, Occupies: true } && use.Effects.Any(e => e.Need == needId && e.PerHour > 0) && OccupiedBy(world, home.Id.Value, i, npc) is not null) return true;
            }
        }

        return false;
    }

    /// <summary>#410: o cômodo da peça está fechado por outra pessoa num uso privado (o cônjuge no vaso do banheiro do chuveiro, <see cref="Doors.Occupied"/>): a peça está livre, mas a vez dela ainda não veio.</summary>
    internal static bool RoomTaken(WorldState world, Building home, int piece, string useId, Npc npc) =>
        Resolve(world, home.Id.Value, piece, useId) is { IsSuccess: true, Value: { } target } && target.Building.Position is { } origin
        && Doors.Occupied(world, target.Building, target.Floor, new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y), npc) is not null;

    /// <summary>A despensa da casa tem o que o uso gasta? Texto da falta, ou nulo.</summary>
    /// <param name="at">O prédio da peça: um lugar que serve (#1371) gasta o estoque dele, não a despensa de quem usa.</param>
    public static string? Shortage(WorldState world, Npc npc, ObjectUseDef use, Building? at = null)
    {
        if (PlacePantry.Of(world, at, use) is { } shop) return PlacePantry.Shortage(world, npc, use, shop);
        if (use.Consumes is not { Count: > 0 }) return null;
        var household = npc.Household is { } h ? world.FindHousehold(h) : null;
        long now = world.CurrentDate.TotalMilliseconds;
        var consumes = FoodSpoilage.Served(world, npc, use, now).Consumes!; // #362: o que vai no prato (a refeição pronta da panela no lugar da comida crua)
        foreach (var c in consumes)
        {
            if (household is null || household.Stock.GetValueOrDefault(new ResourceType(c.Resource)) < c.Quantity)
                return "falta o que gastar na despensa";
            if (FoodSpoilage.Usable(world, npc, household, c.Resource, now) < c.Quantity) // #322: o que ela viu estragado não conta; #420: nem o que enjoa a gestante
                return FoodSpoilage.Shunning(world, npc, household, c.Resource, now) ?? "a comida da despensa estragou";
        }

        return null;
    }

    /// <summary>Começa o uso: valida (alcance, andar, ocupado, despensa) e põe o corpo a caminho do lugar de uso. O NPC que não é conduzido chega na hora (a casa é
    /// pequena e o motor o põe no lugar); o corpo do jogador anda de verdade, a cada tick fino, e a ação só começa ao chegar.</summary>
    public static Result<Unit> Begin(WorldState world, TickContext ctx, Npc npc, long buildingId, int piece, string useId, long plannedMs = 0, bool leftover = false)
    {
        var resolved = Resolve(world, buildingId, piece, useId);
        if (!resolved.IsSuccess) return Result<Unit>.Fail(resolved.Error!);
        var target = resolved.Value!;
        SettleDue(world, ctx, npc);
        long now = world.CurrentDate.TotalMilliseconds;
        bool yielding = npc.BodyTask is { Action: Action, Auto: true }; // #279: o passatempo por vontade cede ao comando, mas só depois de o comando valer (um comando recusado não tira ninguém da TV)
        if (!yielding && (PlayerTasks.Of(world, npc) is not null || PlayerInteractions.LongStep(npc, now))) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: o corpo está ocupado");
        if (PlayerGround.FloorOf(npc) != target.Floor && npc.ControllerId is not null) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: está em outro andar");
        if (target.Use.Occupies && OccupiedBy(world, buildingId, piece, npc) is { } who) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {who.Name} está usando");
        if (Privacy(world, ctx, npc, target) is { } privacy) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {privacy}"); // #325: o banheiro trancado (bate e espera) ou alguém no cômodo do banho
        if (!leftover && Shortage(world, npc, target.Use, target.Building) is { } missing) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {missing}"); // #407: o resto do prato já está na mesa
        if (LivingWorld.Simulation.Careers.CareerWork.BlockedUse(world, npc, target.Use) is { } cut) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {cut}"); // #263: serviço cortado
        if (FurnitureWear.Refusal(world, buildingId, piece, useId) is { } broken) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {broken}"); // #424: o fogão quebrado não cozinha (espera o conserto ou a troca)
        if (BodySymptoms.Refusal(world, npc, target.Use, now) is { } sick) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {sick}"); // #320: a náusea tira a vontade de comer (o jogador e o NPC)
        if (yielding)
        {
            YieldAuto(world, ctx, npc);
            if (PlayerTasks.Of(world, npc) is not null || PlayerInteractions.LongStep(npc, now)) return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: o corpo está ocupado");
        }

        long start = world.FineTime ? Math.Max(now, npc.StepReadyAtMs) : now; // #604: o passo curto em curso (a porta que acabou de cruzar) acaba primeiro; a ida ao móvel conta dali, como no "ir até" (#599). No Δ de uma hora o passo cabe no tick
        var task = new BodyTask(Action, now, start + 10 * MinuteMs) { Use = useId, Building = buildingId, Piece = piece, LastMs = start, PlannedMs = Math.Max(0, plannedMs), Leftover = leftover && plannedMs > 0 };
        TripTo(world, ctx, npc, target); // #325: o caminho até a peça abre as portas fechadas e faz os passos (uma vez por trajeto; o mesmo para o corpo do jogador, que anda de verdade)
        if (npc.ControllerId is null || !world.FineTime)
        {
            if (start > now) // #604: a chegada espera o passo acabar (o evento a faz em Walk)
            {
                npc.SetBodyTask(task with { Waits = true });
                ctx.ScheduleEventAtMs(start, BodyTaskSystem.SystemName, Payload(npc, now));
                return Result<Unit>.Ok(Unit.Value);
            }

            Place(world, npc, target);
            npc.SetBodyTask(task);
            return Arrive(world, ctx, npc, target, now);
        }

        PlayerCommands.TakeTheWheel(world, npc);
        npc.SetBodyTask(task with { UntilMs = start + Math.Max(EstimateApproachMs(world, npc, target), world.TickDeltaMs + 1) }); // #301: ocupado ao menos até o primeiro passo da andada (no passo largo do admin a decisão seguinte trocava o destino antes)
        ctx.ScheduleEventAtMs(Math.Max(now + 1, start), BodyTaskSystem.SystemName, Payload(npc, now));
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#325: o que barra o uso pela privacidade, ou nulo: a peça fica num cômodo trancado por quem está num uso privado (quem quer entrar bate uma vez e espera) ou o uso é privado e há outra pessoa
    /// no cômodo da peça (espera ela sair). A mesma regra para o NPC e o corpo do jogador.</summary>
    private static string? Privacy(WorldState world, TickContext ctx, Npc npc, UseTarget target)
    {
        if (Doors.Rules(world) is not { } rules || target.Building.Position is not { } origin) return null;
        var local = new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y);
        if (Doors.Occupied(world, target.Building, target.Floor, local, npc) is { } busy)
        {
            Doors.Knock(world, ctx, npc, busy.Mark, busy.Occupant);
            return $"{busy.Occupant.Name} está lá dentro com a porta fechada";
        }

        if (!rules.PrivateUses.Contains(target.Use.Id)) return null;
        bool pressing = false; // #358: a necessidade que o uso atende está no crítico (a bexiga abaixo de `below`)
        foreach (var c in CriticalNeeds.Now(world, npc, world.CurrentDate.TotalMilliseconds))
            if (target.Use.Effects.Any(e => e.Need == c.Id && e.PerHour > 0)) { pressing = true; break; }
        for (int guard = 0; guard < 16 && Doors.Present(world, target.Building, target.Floor, local, npc) is { } other; guard++) // quem está à toa no cômodo sai; quem está usando algo, dormindo ou é conduzido fica, e o uso espera
        {
            if (pressing && other.ControllerId is null && other.BodyTask is { Action: Action, Auto: true }) YieldAuto(world, ctx, other); // #358: o passatempo por vontade (a louça na pia do banheiro) dá licença a quem está no crítico, em vez de deixá-lo esperando meia hora
            if (!Doors.StepOut(world, target.Building, target.Floor, other)) return $"{other.Name} está no cômodo";
        }
        return Doors.Present(world, target.Building, target.Floor, local, npc) is { } still ? $"{still.Name} está no cômodo" : null;
    }

    /// <summary>#325: o trajeto do corpo até o lugar de uso, de onde ele está (dentro do prédio, ou da porta de quem chega de fora).</summary>
    private static void TripTo(WorldState world, TickContext ctx, Npc npc, UseTarget target)
    {
        if (target.Building.Position is not { } origin) return;
        var to = new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y);
        if (npc.Interior is { } inside && inside.Building == target.Building.Id) Doors.Trip(world, ctx, npc, target.Building, inside.Floor.Value, inside.LocalCell, target.Floor, to);
        else if (PlayerGround.InsideBuilding(world, npc) == target.Building.Id.Value)
        {
            var at = PlayerGround.PoseOf(world, npc);
            Doors.Trip(world, ctx, npc, target.Building, 0, new CellCoord(at.X - origin.X, at.Y - origin.Y), target.Floor, to);
        }
    }

    /// <summary>Estimativa (com folga) do tempo de ir até o lugar, para a barra; a chegada real é a do motor.</summary>
    private static long EstimateApproachMs(WorldState world, Npc npc, UseTarget target)
    {
        var from = PlayerGround.PoseOf(world, npc);
        long cells = Math.Max(Math.Abs(from.X - target.Cell.X), Math.Abs(from.Y - target.Cell.Y));
        double mps = Math.Max(0.3, world.Players.WalkMps);
        long ms = (long)(cells * 1.4 * world.Players.CellM / mps * 1000);
        return Math.Max(4000, ms * 2 + 3000);
    }

    internal static string Payload(Npc npc, long startedAtMs) => $"{npc.Id.Value}|{startedAtMs}|u";

    /// <summary>Põe o corpo do NPC (não conduzido) no lugar de uso, dentro do prédio.</summary>
    internal static void Place(WorldState world, Npc npc, UseTarget target)
    {
        var local = new CellCoord(target.Cell.X - target.Building.Position!.Value.X, target.Cell.Y - target.Building.Position!.Value.Y);
        if (npc.ControllerId is not null)
        {
            npc.SetFine(new FinePose(target.FineX, target.FineY, 0, 0, world.CurrentDate.TotalMilliseconds));
            if (npc.CurrentLocation != target.Cell) npc.MoveTo(target.Cell, world.CurrentDate.TotalHours);
            if (npc.Interior is { } own && own.Building == target.Building.Id) npc.MoveWithinBuilding(local); // #600: a célula do prédio vai junto (como em cada passo): sem isto o corpo ficava onde estava e sentava no ar
        }
        else if (npc.Interior is { } inside && inside.Building == target.Building.Id) npc.ChangeFloor(new FloorLevel(target.Floor), local); // #600: a peça que o #1147 pôs no andar de cima: a pessoa sobe até ela, não usa o ar do térreo
        else npc.EnterBuilding(target.Building.Id, new FloorLevel(target.Floor), local);
    }

    /// <summary>O evento do uso (<see cref="BodyTaskSystem"/>): a caminhada a cada tick fino ou a fatia de efeito. Evento de uma tarefa que já acabou é velho e sai.</summary>
    public static void Step(WorldState world, TickContext ctx, Npc npc, long startedAtMs)
    {
        if (npc.BodyTask is not { Action: Action, Use: { } useId } task || task.StartedAtMs != startedAtMs) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var resolved = Resolve(world, task.Building, task.Piece, useId);
        if (!resolved.IsSuccess) { Finish(world, ctx, npc, now, startNext: false); return; }
        var target = resolved.Value!;
        if (!task.Doing) Walk(world, ctx, npc, task, target, now);
        else Slice(world, ctx, npc, task, target, now);
    }

    private static void Walk(WorldState world, TickContext ctx, Npc npc, BodyTask task, UseTarget target, long now)
    {
        if (!world.FineTime || npc.ControllerId is null && task.Waits) // #604: o NPC que esperou o passo acabar chega na hora, como em Begin
        {
            if (Taken(world, ctx, npc, target, now)) return;
            Place(world, npc, target);
            Arrive(world, ctx, npc, target, now);
            return;
        }

        var cell = PlayerGround.PoseOf(world, npc);
        var pose = npc.Fine is { } f && f.CellX == cell.X && f.CellY == cell.Y ? f : new FinePose(cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, 0, 0, now);
        long elapsed = Math.Clamp(now - Math.Max(task.LastMs, pose.AtMs), 0, 4L * Math.Max(1, world.TickDeltaMs));
        var moved = PlayerWalk.Approach(world, ctx, npc, pose, target.FineX, target.FineY, elapsed);
        if (moved.Arrived)
        {
            npc.SetFine(moved.Pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
            if (Taken(world, ctx, npc, target, now)) return;
            Arrive(world, ctx, npc, target, now);
            return;
        }

        npc.SetFine(moved.Pose with { AtMs = now });
        if (moved.Blocked && now - task.StartedAtMs > GiveUpMs)
        {
            npc.SetFine(moved.Pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
            Finish(world, ctx, npc, now, startNext: true);
            return;
        }

        npc.SetBodyTask(task with { LastMs = now, Waits = false, UntilMs = Math.Max(task.UntilMs, now + Math.Max(4000, world.TickDeltaMs + 1)) }); // #301: a caminho até o próximo passo da andada; no passo largo do admin (5 min) a decisão do tick seguinte trocava o destino antes de o corpo andar (a refeição e o copo se revezavam e ninguém chegava)
        ctx.ScheduleEventAtMs(now + Math.Max(1, world.TickDeltaMs), BodyTaskSystem.SystemName, Payload(npc, task.StartedAtMs));
    }

    /// <summary>#830: entre a escolha e a chegada outra pessoa pode ter fechado a porta: a privacidade se confere de novo, e quem chega depois larga o uso (tenta de novo, ou outra coisa).</summary>
    private static bool Taken(WorldState world, TickContext ctx, Npc npc, UseTarget target, long now)
    {
        if (world.NeedsRules.SelfCare is null || Privacy(world, ctx, npc, target) is null) return false;
        Finish(world, ctx, npc, now, startNext: true);
        return true;
    }

    /// <summary>O corpo chegou: gasta o que o uso gasta e começa a ação (a do catálogo, ou a do motor quando o uso delega: dormir, comer à mesa).</summary>
    private static Result<Unit> Arrive(WorldState world, TickContext ctx, Npc npc, UseTarget target, long now)
    {
        bool leftover = npc.BodyTask is { Leftover: true }; // #407: o resto do prato que ficou na mesa: já foi servido, inspecionado e tirado da despensa
        var shop = PlacePantry.Of(world, target.Building, target.Use); // #1371
        var use = leftover || shop is not null ? target.Use : FoodSpoilage.Served(world, npc, target.Use, now); // #362: quem come sem cozinhar (a cadeira ao lado da mesa) leva a refeição pronta da casa, se há, no lugar da comida crua
        if (!leftover && shop is null) FoodSpoilage.Inspect(world, npc, use, now); // #322: olha e cheira antes: o que viu estragado vai ao lixo (a não ser que coma mesmo assim)
        if (!leftover && Shortage(world, npc, use, target.Building) is { } missing) { Finish(world, ctx, npc, now, startNext: true); return Result<Unit>.Fail($"{PlayerCommands.Conflict} use: {missing}"); }
        Doors.BeginPrivate(world, npc, target); // #325: o banho e o vaso fecham (e trancam) a porta do cômodo antes de o barulho sair
        Noise.FromUse(world, ctx, npc, target, now); // #281 (17c): o uso faz barulho, que pode acordar quem dorme na casa
        if (!leftover && shop is not null) PlacePantry.Serve(world, npc, use, shop);
        else if (!leftover) Serve(world, ctx, npc, use, now);
        if (use.Toggle is { } toggle && toggle != ObjectToggles.JobSearch)
        {
            // #258: ligar ou desligar a luz do objeto: o estado é do motor, a ação é instantânea (o corpo já está ao lado da peça)
            world.SetLight(target.Building.Id.Value, target.Piece, toggle == ObjectToggles.LightOn);
            if (npc.ControllerId is not null && HomeLife.Catalog(world)?.AutoLight is { HoldMin: > 0 } auto) // #274: a escolha do jogador pelo interruptor vale um tempo (dado)
                world.HoldLight(target.Building.Id.Value, target.Piece, now + auto.HoldMin * MinuteMs);
            Finish(world, ctx, npc, now, startNext: true);
            return Result<Unit>.Ok(Unit.Value);
        }

        if (use.Action is { } action)
        {
            // dormir, comer à mesa: o corpo está no lugar; a ação do motor assume (a mesma de sempre, com a duração e o efeito dela)
            npc.SetBodyTask(null);
            npc.Step(now, 0, now);
            if (npc.ControllerId is { } player)
            {
                PlayerCommands.Act(world, npc.Id, player, (ActionType)action);
                // playtest 10: quem dorme por ordem do dado deita na peça: o sono põe a pose na âncora da casa (a porta) e a cama só viria na próxima passada horária da ocupação
                if (action == (int)ActionType.Sleep && target.Building.Position is { } origin)
                    InteriorEntry.TryEnter(world, npc, target.Building.Id, new FloorLevel(target.Floor), new CellCoord(target.Cell.X - origin.X, target.Cell.Y - origin.Y));
            }

            if (action == (int)ActionType.Sleep) Doors.LieDown(world, npc); // #325: quem deita fecha o quarto se há por quê (e o último tranca a porta da rua)

            return Result<Unit>.Ok(Unit.Value);
        }

        long duration = npc.BodyTask is { PlannedMs: > 0 } planned ? planned.PlannedMs : DurationMs(world, npc, use, now); // #295: o trecho da sessão do passatempo já diz quanto dura
        if (FurnitureWear.EffectOf(world, target.Building.Id.Value, target.Piece, use.Id) is { Slow: not 1.0 } worn) duration = Math.Max(MinuteMs, (long)Math.Round(duration * worn.Slow)); // #424: o fogão gasto cozinha mais devagar; o banho frio é rápido
        long start = world.FineTime ? now : Doors.TurnMs(world, npc, target, now); // #922: de hora em hora, a vez dela no banheiro vem quando o outro acaba, minutos depois da hora cheia
        long until = start + duration;
        npc.Step(until, 0, start);
        bool wasAuto = npc.BodyTask is { Auto: true }; // o passatempo por vontade continua por vontade ao chegar na peça (o corpo do jogador anda até ela): o comando do jogador ainda o interrompe
        npc.SetBodyTask(new BodyTask(Action, start, until) { Use = use.Id, Building = target.Building.Id.Value, Piece = target.Piece, Doing = true, LastMs = start, Auto = wasAuto });
        ScheduleSlice(ctx, npc, start, until, duration);
        Noise.Keep(world, ctx, npc, use.Id, now, until); // #283: a TV e o chuveiro seguem tocando: o sorteio volta quando o sono de quem dorme muda de faixa
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#261: alguma necessidade do catálogo está na metade do limite de urgência ou abaixo: atende-la não espera a fome nem a sede (quem tem fome mas vai à bexiga a zero).</summary>
    public static bool HasCriticalNeed(WorldState world, Npc npc, long nowMs, Func<string, bool>? holds = null)
    {
        if (npc.ExtraNeeds is null || HomeLife.Catalog(world) is not { } needs) return false;
        foreach (var d in needs.Needs)
            if (holds?.Invoke(d.Id) != false && (HomeLife.Value(world, npc, d.Id, nowMs) ?? d.Start) < d.UrgentBelow / 2.0) return true;
        return false;
    }

    /// <summary>#261: os minutos de mundo que o uso levaria para esta pessoa agora (o rótulo da roda bate com o relógio: com <c>untilFull</c> é o que falta para encher, não o teto do catálogo).</summary>
    public static int PlannedMinutes(WorldState world, Npc npc, ObjectUseDef use)
    {
        // #271: dormir recupera aos poucos e acaba descansado (não nos 480 min do catálogo): o rótulo diz o que falta para descansar, no teto do catálogo de ações
        if (use.Action == (int)ActionType.Sleep && npc.SleepRecoverPerHour > 0 && HomeLife.Value(world, npc, "sleep", world.CurrentDate.TotalMilliseconds) is { } sleep
            && ObjectUse.RestedLevel(world, npc) - sleep is > 0 and var missing)
            return (int)Math.Clamp(Math.Ceiling(ObjectUse.SleepHours(world, npc, missing) * 60.0), 1, Math.Max(use.DurationMin, 10 * 60)); // #288: as horas da curva da noite
        return (int)Math.Max(1, (DurationMs(world, npc, use, world.CurrentDate.TotalMilliseconds) + MinuteMs - 1) / MinuteMs);
    }

    /// <summary>Quanto o uso dura: o do catálogo, ou — com <c>untilFull</c> — o que a necessidade leva para encher (no máximo o do catálogo, no mínimo um minuto).</summary>
    private static long DurationMs(WorldState world, Npc npc, ObjectUseDef use, long now)
    {
        long max = use.DurationMin * MinuteMs;
        if (use.UntilFull is not { } need || HomeLife.Value(world, npc, need, now) is not { } value) return max;
        double rate = use.Effects.Where(e => e.Need == need).Sum(e => e.PerHour);
        if (need == "hunger") rate *= FoodNutrition.HungerFactor(world, npc, use); // #505: o prato que enche menos (o doce) leva mais tempo para encher, até o teto do catálogo
        if (rate <= 0) return max;
        return Math.Clamp((long)Math.Ceiling((100.0 - value) / rate * WorldMillis.PerHour), MinuteMs, max);
    }

    private static void ScheduleSlice(TickContext ctx, Npc npc, long now, long until, long duration)
    {
        long slice = Math.Clamp(duration / 12, SliceMinMs, SliceMaxMs);
        ctx.ScheduleEventAtMs(Math.Min(until, now + slice), BodyTaskSystem.SystemName, Payload(npc, now));
    }

    /// <summary>Aplica os efeitos do trecho já vivido (de <c>LastMs</c> até agora ou até o fim) e agenda a próxima fatia; no fim, libera o corpo e começa a próxima da fila.</summary>
    private static void Slice(WorldState world, TickContext ctx, Npc npc, BodyTask task, UseTarget target, long now)
    {
        long to = Math.Min(now, task.UntilMs);
        Apply(world, npc, target.Use, task.LastMs, to, FurnitureWear.EffectOf(world, task.Building, task.Piece, target.Use.Id).Rate);
        FurnitureWear.Used(world, npc, task.Building, task.Piece, target.Use.Id, task.LastMs, to); // #424: a hora de uso gasta a peça (e pode quebrá-la)
        if (now >= task.UntilMs)
        {
            if (FurnitureWear.EffectOf(world, task.Building, task.Piece, target.Use.Id).Moment is { } cold) MoodMechanic.OnWear(world, npc, cold, now); // #424: o banho frio do chuveiro queimado
            if (target.Use.Consumes is { Count: > 0 }) FoodNutrition.Finished(world, npc); // #505: a saciedade do prato acabou com ele
            Produce(world, npc, FoodSpoilage.Portioned(world, npc, target.Use)); // #258: o preparo terminou de verdade: o que o fogão fez chega à despensa; #358: as porções de quantos comem
            HomePlan.OnUseDone(world, npc, target.Use.Id); // #279 (15c): a louça é da pia da casa (marca em dado), não um humor de cada um
            Wardrobe.OnUseDone(world, ctx, npc, target.Use.Id, now); // #316: trocar de roupa veste, lavar leva o cesto ao varal, o banho pede roupa limpa
            MoodMechanic.OnUse(world, npc, target.Use.Id, now, UsedShare(task, target.Use)); // #262: o uso acabou por inteiro: momentos e desejos (#267: pela fração que durou)
            FaithMechanic.Practiced(world, npc, target.Use.Id, now, UsedShare(task, target.Use)); // #305: rezar
            if (target.Use.Toggle == ObjectToggles.JobSearch) LivingWorld.Simulation.Multiverse.LostInTime.Learn(world, npc, "no jornal"); // #1167
            if (target.Use.Toggle == ObjectToggles.JobSearch) { LivingWorld.Simulation.Careers.CareerWork.Search(world, npc, now); HomePlan.AfterSearch(world, ctx, npc, now, task.Auto); } // #263: o jornal lista as vagas ao terminar; #279: quem decide sozinho se candidata
            bool repaired = HomeRepair.RulesOf(world)?.Use.Id == target.Use.Id;
            bool chains = Chains(world, npc, now);
            Finish(world, ctx, npc, now, startNext: !repaired, readyMs: chains ? task.UntilMs : now);
            if (chains) FollowOn(world, ctx, npc, task.UntilMs, now); // #412: o próximo da fila (o pijama depois do banho)
            if (repaired) HomeRepair.OnUseDone(world, ctx, npc, task, now); // #427: o conserto acabou: deu certo ou não, quem paga e a quem (o ofício volta ao posto)
            return;
        }

        npc.SetBodyTask(task with { LastMs = to });
        ctx.ScheduleEventAtMs(Math.Min(task.UntilMs, now + Math.Clamp((task.UntilMs - task.StartedAtMs) / 12, SliceMinMs, SliceMaxMs)),
            BodyTaskSystem.SystemName, Payload(npc, task.StartedAtMs));
    }

    /// <summary>#267: a fração do tempo do catálogo que o uso durou (com <c>untilFull</c> é o quanto a necessidade estava vazia): 1 sem tempo de catálogo.</summary>
    private static double UsedShare(BodyTask task, ObjectUseDef use) =>
        use.DurationMin <= 0 ? 1 : Math.Clamp((task.UntilMs - task.StartedAtMs) / (double)(use.DurationMin * MinuteMs), 0, 1);

    /// <summary>#258: põe na despensa da casa o que o uso produz (a refeição que saiu do fogão). Só no fim natural: interromper o preparo o perde.</summary>
    private static void Produce(WorldState world, Npc npc, ObjectUseDef use)
    {
        if (use.Produces is not { Count: > 0 } produces || npc.Household is not { } h || world.FindHousehold(h) is not { } household) return;
        foreach (var p in produces)
        {
            household.Deposit(new ResourceType(p.Resource), p.Quantity);
            world.RecordResourceProduced(new ResourceType(p.Resource), p.Quantity);
            FoodSpoilage.Produced(world, npc, p.Resource, p.Quantity, world.CurrentDate.TotalMilliseconds); // #322: a refeição nova tem validade (e herda o ingrediente estragado)
        }
    }

    /// <param name="wear">#424: o fator da peça gasta ou quebrada sobre o que o uso sobe (<see cref="WearEffect.Rate"/>; 1 inteira).</param>
    private static void Apply(WorldState world, Npc npc, ObjectUseDef use, long fromMs, long toMs, double wear = 1)
    {
        if (toMs <= fromMs) return;
        double hours = (toMs - fromMs) / (double)WorldMillis.PerHour;
        double rate = MoodMechanic.UseRate(world, npc, toMs) * wear; // #262: o humor muda o rendimento (só do que sobe)
        foreach (var effect in use.Effects)
        {
            double delta = effect.PerHour * hours * (effect.PerHour > 0 ? rate : 1);
            if (effect.Need == "hunger" && delta > 0) delta = FoodNutrition.Sating(world, npc, use, delta); // #505: a saciedade do que ela come (o doce enche menos; a carne guarda a reserva)
            HomeLife.Add(world, npc, effect.Need, delta, toMs);
            if (effect.PerHour > 0 && npc.ExtraNeeds is not null) HomePlan.NoteServed(world, npc, effect.Need, toMs); // #278: o ponto onde a necessidade é de fato servida (a ordem do jogador, o cuidado do motor e o do parceiro passam por aqui)
        }

        if (use.Practice is { } practice)
            foreach (var p in practice) npc.GainSkill(new LivingWorld.Domain.Population.Skills.SkillType(p.Skill), p.PerHour * hours, 100); // #271: ler e estudar exercitam a habilidade (o dado diz qual e quanto)
        Extraordinary.Study.StudyDesks.Train(world, npc, use.Id, toMs - fromMs); // #1371: a peça em que se treina magia
        if (world.Careers is not null) LivingWorld.Simulation.Careers.CareerWork.Meter(world, npc, use, hours); // #263: o uso mede a conta de água
    }

    /// <summary>Libera o corpo e, se foi o fim natural (ou a queda do uso), começa a próxima ação da fila que ainda vale.</summary>
    /// <param name="readyMs">#412: o instante em que o corpo ficou livre (o fim do uso), se não é agora.</param>
    private static void Finish(WorldState world, TickContext ctx, Npc npc, long now, bool startNext, long? readyMs = null)
    {
        bool own = npc.ControllerId is not null && npc.BodyTask is { Auto: true }; // #1442: o que vem na fila do cuidado também é vontade do corpo
        if (npc.BodyTask is { Action: Action } ending)
        {
            Doors.EndPrivate(world, npc, ending); // #325: quem sai do banho destranca e abre a porta
            if (ending.Doing && !world.FineTime && CriticalNeeds.RulesOf(world) is { Bedtime.Chain: true }) world.HourUses.Note(npc, ending, Math.Min(now, ending.UntilMs), now); // #412: até quando a peça e o cômodo foram dela
        }

        npc.SetBodyTask(null);
        npc.Step(readyMs ?? now, 0, now);
        if (npc.ControllerId is null || CriticalNeeds.FreeWill(world, npc)) PlayerCommands.WakeNow(world, npc); // #279: o corpo conduzido com livre-arbítrio também decide ao terminar o uso (a tarde não tem buracos de meia hora)
        if (startNext) StartNext(world, ctx, npc);
        if (own && startNext) ByItself(npc);
    }

    /// <summary>#1442: o uso em curso do corpo conduzido foi ele quem quis, não o jogador: uma ordem ou o botão desligado o para na hora.</summary>
    private static void ByItself(Npc npc)
    {
        if (npc.BodyTask is { Action: Action, Auto: false } task) npc.SetBodyTask(task with { Auto = true });
    }

    /// <summary>#412 (<c>bedtime.chain</c>): de hora em hora, quem ninguém conduz e quer a cama emenda os cuidados curtos da rotina dela. O tick só olha a pessoa na hora cheia, então cada cuidado de minutos ocupava
    /// uma hora: o vaso, o banho, o pijama e a ceia levavam 4 a 5 h.</summary>
    internal static bool Chains(WorldState world, Npc npc, long now) =>
        !world.FineTime && npc.ControllerId is null && npc.ExtraNeeds is not null && CriticalNeeds.RulesOf(world) is { Bedtime.Chain: true } && Rhythm.WantsBed(world, npc, now);

    /// <summary>#1147 (<c>bedtime.chain</c>): de hora em hora, com uma necessidade crítica do corpo (o sono à parte), desde quando dentro da hora que passou a pessoa estava livre em casa para atendê-la; nulo se não há
    /// pressa ou se ela acabou de chegar. O banheiro da casa atendia uma pessoa por hora: cinco pessoas com a bexiga a zero esperavam cinco horas por um uso de cinco minutos.</summary>
    internal static long? PressingSinceMs(WorldState world, Npc npc, long now)
    {
        if (world.FineTime || npc.ControllerId is not null || npc.ExtraNeeds is null || npc.CurrentAction != ActionType.Idle || npc.ActionStartedAtMs >= now
            || CriticalNeeds.RulesOf(world) is not { Bedtime.Chain: true } || !CriticalNeeds.AtHomeNow(world, npc)) return null;
        bool pressing = CriticalNeeds.HungryNow(world, npc, now); // quem já procura comida não espera a hora do vaso, a do banho e a da roupa
        foreach (var c in CriticalNeeds.Now(world, npc, now)) pressing |= c.Id != "sleep";
        return pressing ? Math.Max(npc.StepReadyAtMs, Math.Max(npc.ActionStartedAtMs, now - WorldMillis.PerHour + 1)) : null;
    }

    /// <summary>#412: o uso que acabou de começar neste tick começou, de verdade, em <paramref name="freeMs"/> (o fim do anterior, dentro da hora que passou) ou quando a peça ou o cômodo privado ficou livre (<see cref="HourUses"/>). Se também já acabou, assenta agora, com os efeitos no
    /// instante deles. Verdadeiro se o corpo ficou livre de novo (<c>StepReadyAtMs</c> diz desde quando); falso se o uso segue além de agora.</summary>
    internal static bool FollowOn(WorldState world, TickContext ctx, Npc npc, long freeMs, long now)
    {
        if (npc.BodyTask is not { Action: Action, Doing: true } task || task.StartedAtMs != now || freeMs >= now || freeMs <= now - WorldMillis.PerHour) return npc.BodyTask is null;
        freeMs = world.HourUses.StartMs(world, npc, task, freeMs, now); // a peça ou o banheiro trancado foi de outra pessoa até aqui: a vez dela começa depois
        if (freeMs >= now) return false;
        long until = freeMs + (task.UntilMs - now);
        npc.SetBodyTask(task with { StartedAtMs = freeMs, LastMs = freeMs, UntilMs = until });
        npc.Step(until, 0, freeMs);
        if (until > now)
        {
            ctx.ScheduleEventAtMs(until, BodyTaskSystem.SystemName, Payload(npc, freeMs)); // o evento do começo em `now` ficou velho e sai sem efeito
            return false;
        }

        Step(world, ctx, npc, freeMs);
        return npc.BodyTask is null;
    }

    /// <summary>#274: a fila que sobrou sem nada em curso (o uso interrompido voltou para o fim dela, mas a tarefa que corria acabou por outro caminho, como uma conversa) começa agora; o que não dá para começar sai da fila.
    /// Verdadeiro se o corpo ficou ocupado com um uso.</summary>
    internal static bool DrainQueue(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.UseQueue is not { Count: > 0 } || PlayerTasks.Of(world, npc) is not null) return false;
        StartNext(world, ctx, npc);
        return PlayerTasks.Of(world, npc) is not null;
    }

    private static void StartNext(WorldState world, TickContext ctx, Npc npc)
    {
        if (VitalJump(world, ctx, npc)) return; // #443: a refeição passou na frente; a fila segue depois dela
        while (npc.UseQueue is { Count: > 0 } queue)
        {
            var next = queue[0];
            npc.SetUseQueue(queue.Skip(1).ToList());
            if (Begin(world, ctx, npc, next.Building, next.Piece, next.Use, next.LeftMs, leftover: next.LeftMs > 0).IsSuccess) return; // #275: o parceiro também segue a fila (o mesmo caminho do corpo livre); #407: o resto do prato
        }
    }

    /// <summary>#443 (<c>vitalFirst</c>): com a fome ou a sede abaixo da linha crítica, o próximo uso da fila que não a atende (a roupa que o banho pôs na frente, a lavagem) espera: o uso da fila que a atende
    /// vem para a frente, ou, sem ele, a pessoa come ou bebe pelo uso da casa (<see cref="TryCritical"/>) e a fila segue depois. Quem ninguém conduz e o corpo do jogador livre, pela mesma regra.</summary>
    private static bool VitalJump(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.UseQueue is not { Count: > 0 } queue || npc.ExtraNeeds is null || CriticalNeeds.RulesOf(world) is not { VitalFirst: { Count: > 0 } } || npc.ControllerId is not null && !CriticalNeeds.FreeBody(world, npc)) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        if (Resolve(world, queue[0].Building, queue[0].Piece, queue[0].Use) is not { IsSuccess: true } head || CriticalNeeds.VitalAhead(world, npc, head.Value!.Use, now) is not { } need) return false;
        for (int i = 1; i < queue.Count; i++)
            if (Resolve(world, queue[i].Building, queue[i].Piece, queue[i].Use) is { IsSuccess: true } later && CriticalNeeds.Serves(world, later.Value!.Use, need))
            {
                npc.SetUseQueue([queue[i], .. queue.Take(i), .. queue.Skip(i + 1)]); // a refeição que já estava na fila vem para a frente (sem uma segunda)
                return false;
            }

        return TryCritical(world, ctx, npc, need) is not null;
    }

    /// <summary>#407: o que a pessoa tira da despensa ao começar o uso: os lotes que come (#322, e o risco de passar mal), o que sai da despensa e a dose do remédio (#321).</summary>
    private static void Serve(WorldState world, TickContext ctx, Npc npc, ObjectUseDef use, long now)
    {
        FoodSpoilage.Take(world, ctx, npc, use, now); // #322: quais lotes ela come (o mais velho que aceita primeiro) e o risco de passar mal
        if (use.Consumes is { } consumes && npc.Household is { } h && world.FindHousehold(h) is { } household)
            foreach (var c in consumes)
            {
                household.Withdraw(new ResourceType(c.Resource), c.Quantity);
                if (use.Produces is not null) world.RecordResourceConsumed(new ResourceType(c.Resource), c.Quantity); // #258: o que o fogão transforma sai da conta da comida
            }
        if (use.Remedy) Illness.Dosed(world, npc, now); // #321: a dose do remédio começa o alívio
    }

    /// <summary>#407: o resto de <paramref name="stopped"/>, o uso que acabou de parar em <paramref name="nowMs"/>, se o que ele gasta já estava na mão (<see cref="ObjectUseDef.Resumes"/>: o prato, o copo) e ainda faltava
    /// tempo: a entrada da fila que o retoma sem servir de novo. Nulo para o resto (o sofá, o banho, o preparo do fogão, que se perde, #258).</summary>
    internal static QueuedUse? Leftover(WorldState world, BodyTask? stopped, long nowMs) =>
        stopped is { Action: Action, Doing: true, Use: { } id } && stopped.UntilMs - nowMs >= MinuteMs / 2 && Resolve(world, stopped.Building, stopped.Piece, id) is { IsSuccess: true } r && r.Value!.Use.Resumes
            ? new QueuedUse(stopped.Building, stopped.Piece, id, stopped.UntilMs - nowMs) : null;

    /// <summary>#407: para o uso por uma interrupção de fora (a campainha): como <see cref="Stop"/>, mas o prato servido fica na mesa, à frente da fila, e a pessoa volta a ele quando o corpo fica livre
    /// (ao fim da conversa, pela fila do corpo livre). A mesma regra para o NPC e o corpo do jogador.</summary>
    internal static BodyTask? Pause(WorldState world, TickContext ctx, Npc npc)
    {
        var stopped = Stop(world, ctx, npc);
        if (Leftover(world, stopped, world.CurrentDate.TotalMilliseconds) is { } rest) npc.SetUseQueue([rest]);
        return stopped;
    }

    /// <summary>#279: o corpo está num uso que a própria pessoa começou por vontade (passatempo)? O comando do jogador o interrompe: ela larga o que fazia, como quem é chamado.</summary>
    internal static void YieldAuto(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.BodyTask is { Action: Action, Auto: true }) Stop(world, ctx, npc);
    }

    /// <summary>#830: o que cede à ordem de cortar: o passatempo por vontade e a ida até um móvel que ainda não começou.</summary>
    internal static bool GivesWay(Npc npc) => npc.BodyTask is { Action: Action } task && (task.Auto || !task.Doing);

    /// <summary>Larga o que cede (<see cref="GivesWay"/>).</summary>
    internal static void GiveWay(WorldState world, TickContext ctx, Npc npc)
    {
        if (GivesWay(npc)) Stop(world, ctx, npc);
    }

    /// <summary>Para o uso agora (o jogador mexeu, apertou Espaço): o que já subiu fica, o resto não existiu, e a fila é descartada (o jogador tomou o corpo).
    /// Devolve o que estava em curso, ou nulo se não havia uso.</summary>
    public static BodyTask? Stop(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.BodyTask is not { Action: Action, Use: { } useId } task) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        if (task.Doing && Resolve(world, task.Building, task.Piece, useId) is { IsSuccess: true } resolved)
        {
            Apply(world, npc, resolved.Value!.Use, task.LastMs, Math.Min(now, task.UntilMs), FurnitureWear.EffectOf(world, task.Building, task.Piece, useId).Rate);
            FurnitureWear.Used(world, npc, task.Building, task.Piece, useId, task.LastMs, Math.Min(now, task.UntilMs)); // #424: o uso interrompido também gastou
        }

        npc.SetUseQueue(null);
        Finish(world, ctx, npc, now, startNext: false);
        if (npc.Fine is { } pose) npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, AtMs = now });
        return task;
    }

    /// <summary>Põe o uso no fim da fila (até <see cref="Npc.MaxUseQueue"/>); com o corpo livre e a fila vazia, começa já.</summary>
    public static Result<Unit> Enqueue(WorldState world, TickContext ctx, Npc npc, long buildingId, int piece, string useId)
    {
        var resolved = Resolve(world, buildingId, piece, useId);
        if (!resolved.IsSuccess) return Result<Unit>.Fail(resolved.Error!);
        long now = world.CurrentDate.TotalMilliseconds;
        bool free = PlayerTasks.Of(world, npc) is null && !PlayerInteractions.LongStep(npc, now) && npc.UseQueue is not { Count: > 0 };
        if (free) return Begin(world, ctx, npc, buildingId, piece, useId);
        var queue = npc.UseQueue?.ToList() ?? [];
        if (queue.Count >= Npc.MaxUseQueue) return Result<Unit>.Fail($"{PlayerCommands.Conflict} fila: no máximo {Npc.MaxUseQueue} ações");
        queue.Add(new QueuedUse(buildingId, piece, useId));
        npc.SetUseQueue(queue);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>Tira a ação <paramref name="index"/> (0 = a próxima) da fila.</summary>
    public static Result<Unit> Dequeue(Npc npc, int index)
    {
        var queue = npc.UseQueue?.ToList() ?? [];
        if (index < 0 || index >= queue.Count) return Result<Unit>.Fail($"{PlayerCommands.NotFound} fila: não há essa ação");
        queue.RemoveAt(index);
        npc.SetUseQueue(queue);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>A pessoa que ninguém conduz cuida de si: com a necessidade do catálogo abaixo do limite (mais <paramref name="margin"/>: quem vai dormir passa no vaso
    /// antes), em casa e à toa, escolhe a necessidade mais urgente e, para ela, o uso que mais a sobe entre os objetos livres da casa, e vai usá-lo. Mesmo catálogo e
    /// mesma regra do jogador. Verdadeiro se começou um uso.</summary>
    public static bool TryCare(WorldState world, TickContext ctx, Npc npc, double margin = 0, IReadOnlyDictionary<string, double>? before = null, IReadOnlyDictionary<string, double>? only = null, int round = 0)
    {
        if (npc.ControllerId is not null || npc.ExtraNeeds is null || HomeLife.Catalog(world) is not { } needs || world.ObjectCatalog is not { } catalog) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || world.FindHousehold(npc.Household!.Value) is not { } household
            || npc.CurrentLocation != household.Location && PlayerGround.InsideBuilding(world, npc) != home.Id.Value) return false; // #301: "em casa" é dentro do prédio, como no TryCritical: quem andou pela rua (a visita) e voltou deitava sem passar no vaso (bedtime.before) e acordava às 3 h com a bexiga no crítico
        SettleDue(world, ctx, npc);
        if (PlayerTasks.Of(world, npc) is not null) return false;
        long now = world.CurrentDate.TotalMilliseconds;
        var pieces = HomeFurniture.Of(home, catalog);
        // #261: à toa, a pessoa procura o que a atende já abaixo de SeekBelow (não só quando urgente) e, para variar a rotina, escolhe entre as duas necessidades mais
        // baixas e entre os usos que mais a sobem com o sorteio semeado do mundo (peso = o quanto falta), em vez de sempre o mesmo
        // #412: a lista e o sorteio só existem se há o que cuidar (no fim da rotina emendada a última procura não acha nada); cada volta da mesma hora tem o seu sorteio
        List<(NeedDef Def, double Key)>? order = null;
        foreach (var d in needs.Needs)
        {
            double gap = (before is not null && before.TryGetValue(d.Id, out var bedLevel) ? bedLevel : margin > 0 ? d.UrgentBelow + margin : d.SeekBelow ?? d.UrgentBelow) - (HomeLife.Value(world, npc, d.Id, now) ?? d.Start);
            if (gap > 0) (order ??= []).Add((d, gap));
        }

        if (order is null) return false;
        var rng = world.Rng.OneShot(round == 0 ? $"care-{npc.Id.Value}-{now}" : $"care-{npc.Id.Value}-{now}-{round}");
        if (order.Count > 1) // com uma só não se sorteia: o número tirado à toa mudaria o sorteio do uso, logo abaixo
        {
            for (int i = 0; i < order.Count; i++) order[i] = (order[i].Def, order[i].Key * (0.75 + 0.5 * rng.NextDouble()));
            order.Sort(static (a, b) => b.Key.CompareTo(a.Key) is not 0 and var byKey ? byKey : string.CompareOrdinal(a.Def.Id, b.Def.Id));
        }

        // #443 (vitalFirst): com um cuidado a fazer, a fome e a sede abaixo da procura e o que comer ou beber em casa vêm antes dele (Seu Joaquim via TV e tomava banho com fome 27). Sem cuidado a fazer, o
        // despertar segue para o OnWake como antes (a ida ao mercado, a procura na mesma ordem); indo deitar (margem, bedtime.before), a rotina da noite segue a dela (a ceia, o lanche que enche)
        if (margin <= 0 && before is null && CriticalNeeds.VitalFirst(world, ctx, npc, now)) return true;
        foreach (var (def, _) in order)
        {
            if (only is not null && !only.ContainsKey(def.Id) && before?.ContainsKey(def.Id) != true) continue; // #396: indo deitar na hora da cama, só o que o corpo procura (o dado de seek): a TV e a companhia esperam a manhã, como no OnWake
            // o uso que mais sobe a necessidade de uma vez (taxa × duração, limitado ao que falta para encher), não o de taxa maior mas que dura dois minutos
            double missing = 100 - (HomeLife.Value(world, npc, def.Id, now) ?? def.Start);
            bool pressing = (HomeLife.Value(world, npc, def.Id, now) ?? def.Start) < def.UrgentBelow + margin || before?.ContainsKey(def.Id) == true; // #271: o que o dado manda fazer antes de deitar vale como pedido, não como tédio (só procurando, acima do urgente, nada gasta da despensa)
            var options = new List<(double Rate, int Piece, string Use)>();
            bool topUp = before?.ContainsKey(def.Id) == true && CriticalNeeds.RulesOf(world)?.Bedtime?.TopUp == true; // #289 (AD-321): o que o dado manda antes de deitar é completar o que falta (com fome de verdade nenhum uso curto enche, e a refeição segue)
            int shortest = int.MaxValue;
            foreach (var (i, use, rate) in PieceIndex.Of(pieces, catalog).Raising(def.Id))
            {
                if (use.Action is null && (pressing || use.Consumes is not { Count: > 0 }))
                {
                    options.Add((Math.Min(rate * use.DurationMin / 60.0, missing) * FoodSpoilage.Priority(world, npc, use, now), i, use.Id)); // #322: a sobra que está passando vai antes
                    if (topUp && rate * use.DurationMin / 60.0 >= missing) shortest = Math.Min(shortest, use.DurationMin);
                }
            }

            var ordered = Drawn(options, rng);
            if (shortest < int.MaxValue) TopUpFirst(catalog, pieces, ordered, def.Id, missing, shortest, static o => (o.Piece, o.Use)); // #289 (AD-321): antes de deitar, o lanche que já enche o que falta vem antes de uma segunda janta
            foreach (var option in ordered)
                if (Begin(world, ctx, npc, home.Id.Value, option.Piece, option.Use).IsSuccess) return true;
        }

        return false;
    }

    /// <summary>#412: quanto o uso sobe a necessidade por hora (sem closure nem enumerador: a procura do cuidado passa por todos os usos da casa a cada volta).</summary>
    internal static double Raises(ObjectUseDef use, string need)
    {
        double sum = 0;
        for (int i = 0; i < use.Effects.Count; i++) if (use.Effects[i] is { PerHour: > 0 } effect && effect.Need == need) sum += effect.PerHour;
        return sum;
    }

    /// <summary>As opções na ordem do sorteio: a taxa de cada uma vezes 0,7 a 1,3 (um número por opção, na ordem em que vieram), da maior para a menor; no empate, a peça de menor índice. Ordena a própria lista.</summary>
    private static List<(double Rate, int Piece, T Use)> Drawn<T>(List<(double Rate, int Piece, T Use)> options, WorldRng rng)
    {
        if (options.Count < 2) return options; // com uma só não se sorteia: o número tirado à toa mudaria o sorteio da próxima necessidade
        for (int i = 0; i < options.Count; i++)
        {
            var (rate, piece, use) = options[i];
            rate *= 0.7 + 0.6 * rng.NextDouble();
            int at = i;
            for (; at > 0 && (options[at - 1].Rate < rate || options[at - 1].Rate == rate && options[at - 1].Piece > piece); at--) options[at] = options[at - 1];
            options[at] = (rate, piece, use);
        }

        return options;
    }

    /// <summary>#289 (AD-321): põe na frente, na ordem que já tinham, os usos mais curtos que sozinhos enchem o que falta de <paramref name="need"/> (o lanche antes de deitar de quem jantou há 3 h), e os outros depois
    /// (a peça ocupada não deixa a pessoa sem comer). Só reordena: o sorteio já foi feito.</summary>
    private static void TopUpFirst<T>(ObjectCatalog catalog, IReadOnlyList<HomePiece> pieces, List<T> ordered, string need, double missing, int shortest, Func<T, (int Piece, string Use)> key)
    {
        bool Fills(T o)
        {
            var (piece, useId) = key(o);
            return catalog.Find(pieces[piece].Id)?.Uses?.FirstOrDefault(u => u.Id == useId) is { } u && u.DurationMin <= shortest && Raises(u, need) * u.DurationMin / 60.0 >= missing;
        }

        var front = ordered.Where(Fills).ToList();
        if (front.Count == 0) return;
        ordered.RemoveAll(o => front.Contains(o));
        ordered.InsertRange(0, front);
    }

    /// <summary>#268: o livre-arbítrio do corpo conduzido: com a necessidade <paramref name="needId"/> crítica, em casa e com o corpo livre, usa o móvel da casa que mais a sobe (o mesmo catálogo e a
    /// mesma escolha de <see cref="TryCare"/>, com o sorteio semeado do mundo). <paramref name="queue"/> (#270): põe o uso no fim da fila do corpo em vez de começar já. Devolve o nome do uso que começou, ou nulo se não achou como atendê-la agora.</summary>
    public static string? TryCritical(WorldState world, TickContext ctx, Npc npc, string needId, bool queue = false, bool topUp = false, int shortMin = int.MaxValue)
    {
        if (world.ObjectCatalog is not { } catalog || HomeLife.HomeOf(world, npc) is not { } home || world.FindHousehold(npc.Household!.Value) is not { } household) return null;
        // #246 (6º teste): o corpo conduzido anda pela casa (a célula dele deixa a âncora da casa): "em casa" é dentro do prédio, não só na célula do domicílio (o livre-arbítrio nunca agia)
        if (npc.CurrentLocation != household.Location && PlayerGround.InsideBuilding(world, npc) != home.Id.Value) return null;
        SettleDue(world, ctx, npc);
        bool busy = PlayerTasks.Of(world, npc) is not null;
        if (busy && !queue) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        var pieces = HomeFurniture.Of(home, catalog);
        double missing = 100 - (HomeLife.Value(world, npc, needId, now) ?? 0);
        var options = new List<(double Rate, int Piece, ObjectUseDef Use)>();
        int maxMin = RestedWake.NightLine(world, needId) is { } night && RestedWake.NightWake(world, npc, now) ? Math.Min(shortMin, night.MaxMin) : shortMin; // #361: de madrugada só o uso curto (o lanche, o copo d'água), não a refeição
        foreach (var (i, use, rate) in PieceIndex.Of(pieces, catalog).Raising(needId)) // o uso à vista que a sobe; o que delega à ação do motor, só dormir (#273: a cama melhor pesa mais na escolha)
        {
            if (use.DurationMin > maxMin) continue;
            if (use.UntilFull is { } full && full != needId && use.Consumes is { Count: > 0 }) continue; // #300: ninguém come uma refeição (gasta a comida, dura até a fome encher) porque está com sede: bebe água
            options.Add((Math.Min(rate * use.DurationMin / 60.0, Math.Max(missing, 1)) * FoodSpoilage.Priority(world, npc, use, now), i, use)); // #322: a sobra que está passando vai antes
        }

        if (options.Count == 0) return null;
        var ordered = Drawn(options, world.Rng.OneShot($"critical-{npc.Id.Value}-{needId}-{now}"));
        if (topUp) // #289 (AD-321): antes de deitar (a ceia do NPC e o bedtime do corpo do jogador, a mesma regra do TryCare), o uso mais curto que já enche o que falta vem antes da refeição inteira
        {
            int shortest = int.MaxValue;
            foreach (var o in options)
                if (Raises(o.Use, needId) * o.Use.DurationMin / 60.0 >= missing) shortest = Math.Min(shortest, o.Use.DurationMin);
            if (shortest < int.MaxValue) TopUpFirst(catalog, pieces, ordered, needId, missing, shortest, static o => (o.Piece, o.Use.Id));
        }

        foreach (var option in ordered)
            if ((queue ? Enqueue(world, ctx, npc, home.Id.Value, option.Piece, option.Use.Id) : Begin(world, ctx, npc, home.Id.Value, option.Piece, option.Use.Id)).IsSuccess)
            {
                if (!busy && npc.ControllerId is not null) ByItself(npc);
                return option.Use.Name;
            }
        return null;
    }

    /// <summary>#368: a pessoa começa o uso <paramref name="useId"/> numa peça do prédio onde está, que não é a casa dela (a visita usa o vaso da casa visitada): a mesma validação do uso
    /// (ocupado, privacidade, o banheiro trancado). O nome do uso, ou nulo se nenhuma peça do prédio o tem livre.</summary>
    public static string? TryUseAt(WorldState world, TickContext ctx, Npc npc, long buildingId, string useId)
    {
        if (world.ObjectCatalog is not { } catalog || world.FindBuilding(new BuildingId(buildingId)) is not { } building) return null;
        var pieces = HomeFurniture.Of(building, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses }) continue;
            foreach (var use in uses)
                if (use.Id == useId && Begin(world, ctx, npc, buildingId, i, useId).IsSuccess) return use.Name;
        }

        return null;
    }

    /// <summary>#368: o uso <paramref name="useId"/> feito no lugar fora do mapa onde a pessoa está (o banheiro do posto, da loja, do médico): o efeito do uso inteiro (o tempo do dado) sobe as
    /// necessidades dela, sem peça da casa e sem a conta de água da casa. O nome do uso, ou nulo se o catálogo não o tem.</summary>
    public static string? UseElsewhere(WorldState world, Npc npc, string useId, long nowMs)
    {
        if (world.ObjectCatalog is not { } catalog) return null;
        foreach (var descriptor in catalog.Objects)
        {
            if (descriptor.Uses is not { } uses) continue;
            foreach (var use in uses)
            {
                if (use.Id != useId) continue;
                double hours = use.DurationMin / 60.0;
                foreach (var effect in use.Effects)
                {
                    HomeLife.Add(world, npc, effect.Need, effect.PerHour * hours, nowMs);
                    if (effect.PerHour > 0 && npc.ExtraNeeds is not null) HomePlan.NoteServed(world, npc, effect.Need, nowMs);
                }

                return use.Name;
            }
        }

        return null;
    }

    /// <summary>A fila do corpo como o cliente a lê: o uso, o nome dele e o do objeto.</summary>
    public static IReadOnlyList<QueueView>? QueueOf(WorldState world, Npc npc)
    {
        if (npc.UseQueue is not { Count: > 0 } queue) return null;
        var list = new List<QueueView>(queue.Count);
        foreach (var q in queue)
            if (Resolve(world, q.Building, q.Piece, q.Use) is { IsSuccess: true } r)
                list.Add(new QueueView(q.Use, r.Value!.Use.Name, r.Value.Descriptor.Name ?? r.Value.Descriptor.Id));
        return list.Count > 0 ? list : null;
    }

    /// <summary>A visão do uso em curso para o cliente: o que é, em que fase e onde o corpo fica.</summary>
    public static (string Use, string Label, string Phase, string? Pose, double Fx, double Fy, double Facing)? View(WorldState world, BodyTask task)
    {
        if (task.Use is not { } useId || !Resolve(world, task.Building, task.Piece, useId).IsSuccess) return null;
        var t = Resolve(world, task.Building, task.Piece, useId).Value!;
        return (useId, t.Use.Name, task.Doing ? "do" : "walk", t.Use.Pose ?? t.Use.PoseFallback, t.FineX / (double)FinePose.PerCell, t.FineY / (double)FinePose.PerCell, t.Facing);
    }
}
