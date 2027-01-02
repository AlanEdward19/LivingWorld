using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>AD-197k (ADR-0049, posição contínua): o jogador anda solto, em frações de célula, à velocidade real do corpo. O cliente
/// manda o rumo (<c>walk {dx, dy}</c>, milésimos) a cada ~100 ms; o motor anda o corpo pelo rumo anterior durante o tempo de mundo
/// decorrido desde o último comando (no máximo <see cref="PlayerRules.WalkHold"/>: sem comando o corpo para) e grava o rumo novo. A
/// velocidade sai da mesma conta da viagem de qualquer NPC (<see cref="PlayerCommands.PaceMs"/>: caminho, terreno, corpo e saúde,
/// carga, chão do dia, cansaço) relativa ao passo de referência, em m/s (<see cref="SpeedMps"/>). Ao cruzar a borda de uma célula o
/// chão é o da grade (<see cref="PlayerGround.Step"/>: parede, porta, gente, canto); barrado, desliza no eixo livre ou para na borda.
/// Andar gasta sono na medida do tempo andado. Determinístico: tudo é inteiro em milésimos e o tempo é o do mundo.</summary>
public static partial class PlayerWalk
{
    /// <summary>Velocidade do corpo agora indo de <paramref name="from"/> para <paramref name="to"/> (vizinha), em m/s; correndo
    /// (<paramref name="running"/>, AD-197u), <see cref="PlayerRules.RunFactor"/> vezes, até o teto de <see cref="PlayerRules.RunMaxMps"/>.</summary>
    public static double SpeedMps(WorldState world, Npc npc, CellCoord from, CellCoord to, bool running = false, int? pace = null)
    {
        if (LivingWorld.Simulation.Objects.HomeFreight.DrivingMps(world, npc) is { } driving) return driving; // #265: quem dirige o carro da casa anda à velocidade do veículo (dado)
        if (!world.Map.TryGetCell(from, out _) || !world.Map.TryGetCell(to, out _)) return world.Players.WalkMps;
        // AD-197u: a referência é a passada NESTE par de células (terreno e subida do mapa, a conta de MovementCost.Between), não a do
        // terreno mais fácil do mapa: o peso de terreno e a altitude do mapa são a escala de 30 min por célula do mundo, e contá-los de
        // novo num passo de 1,5 m fazia um adulto descansado andar a 0,47 m/s em mata (3× a referência da planície) e a 0,19 em morro.
        // Ficam como freios o corpo e a saúde, a carga, o cansaço, a água, o tempo (lama, neve: WeatherNow) e o chão do dia.
        double reference = Math.Max(1.0, LivingWorld.Domain.Geography.Spatial.MovementCost.Between(world.Map, from, to) * WorldMillis.PerHour);
        // a rua calçada encurta a viagem longa (menos desvio, chão firme), mas ninguém anda mais que um passo largo: piso de 0,8
        // (1,4 m/s → no máximo 1,75 m/s)
        double factor = Math.Max(0.8, StepMs(world, npc, from, to) / reference);
        var ahead = to;
        if (factor > 1.5 && PlayerGround.StepRefusal(world, npc, from, to) is not null)
        {
            // #255: o par está do outro lado de uma parede (o rumo aponta para a parede, no canto da casa): a rota contorna o prédio até a porta e o passo parecia
            // 80% mais lento ("Chão firme −78%"). O corpo não anda ali: o atraso vale para a vizinha aberta mais perto desse rumo (ou nenhum, sem saída)
            if (PlayerGround.OpenNeighbour(world, npc, from, to) is not { } open) return running ? Math.Min(world.Players.WalkMps * world.Players.RunFactor, world.Players.RunMaxMps) : world.Players.WalkMps;
            to = open;
            reference = Math.Max(1.0, LivingWorld.Domain.Geography.Spatial.MovementCost.Between(world.Map, from, to) * WorldMillis.PerHour);
            factor = Math.Max(0.8, StepMs(world, npc, from, to) / reference);
        }
        double walk = PowerMobility.PacedMps(world, npc, world.Players.WalkMps, running: false) / factor / LivingWorld.Simulation.Objects.HomeFreight.LoadFactor(world, npc); // #265: o móvel nas mãos atrasa o passo
        if (!running) return walk;
        double run = Math.Max(walk, Math.Min(walk * world.Players.RunFactor, world.Players.RunMaxMps));
        if (pace == 0 || PowerMobility.SprintOf(world, npc, pushes: HighSpeed.Beyond(world, pace)) is not { } sprint) return run;
        double wanted = Math.Min(PowerMobility.Wanted(world, sprint.Mps, pace), HighSpeed.Nearing(world, npc) ?? double.MaxValue); // #1441
        if (world.Players.Fast is { RampS: > 0 } && (PowerMobility.Wet(world, ahead) || PowerMobility.Wet(world, from))) // #1361: por cima da água, só quem já vem depressa o bastante e aguenta manter
            return PowerMobility.Sinks(world, npc, from, ahead, Math.Min(wanted, (npc.Fine?.Cmps ?? 0) / 100.0)) ? run : Math.Max(run, wanted);
        return Math.Max(run, wanted / (world.Players.Fast is null ? factor : Math.Max(1, factor))); // ADR-0073: a corrida longa também sente o chão; #1361: a rua calçada não o leva acima do próprio teto
    }

    /// <summary>O tempo do passo de uma célula à vizinha. #1441: quem está pulando por cima da cerca não paga o tempo de trepar nela (#674).</summary>
    private static double StepMs(WorldState world, Npc npc, CellCoord from, CellCoord to) =>
        PlayerCommands.PaceMs(world, npc, from, to) / (PlayerJump.Clears(world, npc) && StreetRoutes.FenceBetween(world, from, to) ? 1 + Escape.HopCells(world) : 1);

    /// <summary>A velocidade do passo agora: no ar é a do voo (sem chão); no chão, <see cref="SpeedMps"/>.</summary>
    private static double PaceOf(WorldState world, Npc npc, CellCoord from, CellCoord to, bool running, bool flying, int? pace) =>
        (flying ? PowerMobility.FlyingMps(world, npc, running, pace) : SpeedMps(world, npc, from, to, running, pace)) * LiftedPeople.Share(world, npc);

    /// <summary>AD-197u: o corpo aguenta esforço (correr, pular): descansado (sono não abaixo de <see cref="PlayerRules.Tired"/>) e com
    /// saúde (não abaixo de <see cref="PlayerRules.ExertionMinHealth"/>).</summary>
    /// <param name="pace">#1361: 0 = só a corrida de uma pessoa, e aí o cansaço vale como para qualquer uma.</param>
    public static bool CanExert(WorldState world, Npc npc, int? pace = null) =>
        (npc.Health >= world.Players.ExertionMinHealth || HighSpeed.Beyond(world, pace) && PowerMobility.SprintOf(world, npc) is not null) // #1361: forçando o corpo, corre até ferido
        && (npc.SleepNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) >= world.Players.Tired || pace != 0 && PowerMobility.SprintOf(world, npc) is not null); // ADR-0073: quem corre por poder não cansa

    /// <summary>#630: a posição fina de onde o próximo passo parte: a gravada, se está na célula em que o corpo está; senão o centro dessa
    /// célula (começou solto, ou a grade o moveu: a porta pela roda do E é um passo de célula). A pose que a API responde usa a mesma.</summary>
    public static FinePose FineOf(WorldState world, Npc npc, long now)
    {
        var cell = PlayerGround.PoseOf(world, npc);
        return npc.Fine is { } f && f.CellX == cell.X && f.CellY == cell.Y ? f : new FinePose(cell.X * FinePose.PerCell + 500, cell.Y * FinePose.PerCell + 500, 0, 0, now);
    }

    /// <summary>#248: o sistema que dá o passo do corpo a cada tick fino (<see cref="PlayerWalkSystem"/>).</summary>
    public const string PumpSystem = "player-walk";

    /// <summary><paramref name="seq"/> (#248, 0 = sem número) é o número do comando: o motor o devolve na pose e o cliente reaplica o que o motor ainda não viu.</summary>
    public static Result<Unit> Walk(WorldState world, TickContext ctx, Npc npc, int dx, int dy, bool run = false, int seq = 0, int? pace = null)
    {
        if (pace is < 0 or > HighSpeed.MostPace) return Result<Unit>.Fail($"pace: de 0 (corrida comum) a 100 (tudo o que o poder dá) e, forçando o corpo, até {HighSpeed.MostPace}");
        if (dx is < -1000 or > 1000 || dy is < -1000 or > 1000) return Result<Unit>.Fail("walk: rumo fora de −1000..1000");
        long now = world.CurrentDate.TotalMilliseconds;
        if ((dx != 0 || dy != 0) && PowerMobility.ArcPoint(world, npc) is not null)
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} walk: {npc.Name} está no meio do salto"); // ADR-0073
        // #261: em velocidade alta (Δ grande) o comando chega a cada ~0,1 s reais = minutos de mundo: o corpo só anda por ordem ou rota do motor
        if ((dx != 0 || dy != 0) && world.FineTime && world.TickDeltaMs > world.Players.Time.WalkMaxStepMs)
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} walk: em velocidade alta o corpo só anda por ordem (use um móvel, interaja, ou volte a 1×)");
        if (LiftedPeople.Walks(world, ctx, npc, dx != 0 || dy != 0)) return Result<Unit>.Ok(Unit.Value); // #1361: nos braços de alguém, andar é pedir para descer
        // #267: andar (WASD) interrompe o "ir até" (o jogador tomou o corpo de volta); soltar a tecla não o para
        if (npc.BodyTask is { Action: PlayerGo.Action })
        {
            if (dx == 0 && dy == 0) return Result<Unit>.Ok(Unit.Value);
            PlayerGo.Stop(world, npc);
        }

        if ((dx != 0 || dy != 0) && LivingWorld.Simulation.Fire.Fires.Holds(npc)) LivingWorld.Simulation.Fire.FireCrew.Free(world, npc); // #1338: fugia do fogo por conta própria
        // #255: andar interrompe o uso de objeto (e a fila): o jogador tomou o corpo de volta
        if ((dx != 0 || dy != 0) && LivingWorld.Simulation.Objects.ObjectUsage.Active(npc)) LivingWorld.Simulation.Objects.ObjectUsage.Stop(world, ctx, npc);
        if (dx == 0 && dy == 0 && LivingWorld.Simulation.Objects.ObjectUsage.Active(npc)) return Result<Unit>.Ok(Unit.Value); // soltar a tecla não para o uso: quem leva o corpo é o motor
        // #239: quem corta na mata está ocupado (o passo dura segundos; a tarefa, horas): não sai andando antes de acabar
        if ((dx != 0 || dy != 0) && (PlayerTasks.Of(world, npc) is not null || PlayerInteractions.LongStep(npc, now)))
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} walk: o corpo está ocupado (faltam {npc.StepReadyAtMs - now} ms)");
        // #1504: soltar a tecla (ou só perguntar a pose) nunca levanta quem foi dormir, nem tira do caminho da cama: só um passo de verdade
        if (dx == 0 && dy == 0 && npc.ControlledAction == ActionType.Sleep)
        {
            npc.SetFine(FineOf(world, npc, now) with { HeadingX = 0, HeadingY = 0, AtMs = now, Run = false, Pace = null, Hold = null, Seq = seq > 0 ? seq : npc.Fine?.Seq ?? 0, CmdMs = now });
            return Result<Unit>.Ok(Unit.Value);
        }
        var pose = FineOf(world, npc, now);
        if ((dx != 0 || dy != 0) && NewSecond(now, pose.CmdMs) && PlayerGround.Barrier(world, npc) is not null && Frees(world, ctx, npc)) pose = FineOf(world, npc, now);
        if (dx != 0 || dy != 0 || pose.HeadingX != 0 || pose.HeadingY != 0) PlayerCommands.TakeTheWheel(world, npc);
        if (PowerMobility.ArcPoint(world, npc) is not null) return Result<Unit>.Ok(Unit.Value); // ADR-0073: tomou o corpo em pleno voo, por cima de um prédio: cai até a rua
        if (PowerMobility.AirOf(world, npc) is not null) pose = FineOf(world, npc, now);
        if (HighSpeed.Loses(world, ctx, npc) && Tumbled(world, npc, npc.Fine ?? pose, now)) return Result<Unit>.Ok(Unit.Value); // #1361
        long elapsed = Math.Clamp(now - pose.AtMs, 0, world.Players.WalkHold);
        if (pose.HeadingX == 0 && pose.HeadingY == 0 && HighSpeed.Keeps(world, npc)) HighSpeed.PayKept(world, ctx, npc, elapsed); // #1456
        else if (pose.HeadingX == 0 && pose.HeadingY == 0 && (dx != 0 || dy != 0 || run && pace > 0)) PowerBreath.Settle(world, npc);
        if (elapsed > 0 && (pose.HeadingX != 0 || pose.HeadingY != 0))
            pose = Advance(world, ctx, npc, pose, elapsed);
        var (hx, hy) = Normalized(dx, dy);
        var (held, holds) = (pose.Hold ?? HighSpeed.HoldFor(world, npc, pose.Run, pose.Pace ?? 100), HighSpeed.HoldFor(world, npc, run, pace)); // #1456: só soltar a tecla a desliga
        pose = pose with { Hold = holds };
        if (Tumbled(world, npc, pose, now)) return Result<Unit>.Ok(Unit.Value);
        if (pose.Run && world.Players.Fast is { } fast && !HighSpeed.Drives(world, npc) && (pose.HeadingX != 0 || pose.HeadingY != 0) && PowerMobility.AirOf(world, npc) is null
            && HighSpeed.Going(world, npc, pose) is var mps && HighSpeed.Fast(world, mps))
        {
            bool walks = (!run || pace == 0) && LegsNow(world, npc, pose with { Run = run, Pace = pace }) is var able && (able <= world.Players.RunMaxMps || HighSpeed.TooFast(world, mps, able)); // quem anda quase tão depressa sem correr não freia por soltar a tecla de correr
            var end = walks || hx == 0 && hy == 0 ? HighSpeed.TurnEnd.Stops : HighSpeed.TurnEnd.Holds; // #1163: soltou a corrida (ou só a tecla de correr): desliza até parar
            if (end == HighSpeed.TurnEnd.Holds && fast.TurnM > 0) (pose, end) = HighSpeed.Turn(world, npc, pose, hx, hy, mps); // #1361
            else if ((long)hx * pose.HeadingX + (long)hy * pose.HeadingY <= 0) end = HighSpeed.TurnEnd.Stops;
            if (end != HighSpeed.TurnEnd.Holds)
            {
                npc.SetFine(pose with { AtMs = now, Seq = seq > 0 ? seq : pose.Seq, CmdMs = now, Hold = held }); // a freada ainda é no tempo de quem a segurava
                if (end == HighSpeed.TurnEnd.Falls) HighSpeed.Slip(world, ctx, npc, pose.HeadingX, pose.HeadingY, mps);
                else HighSpeed.Stop(world, ctx, npc, pose.HeadingX, pose.HeadingY, mps);
                if (npc.Fine is { } braked && braked.Hold != holds) npc.SetFine(braked with { Hold = holds });
                if (Tumbled(world, npc, npc.Fine!, now)) return Result<Unit>.Ok(Unit.Value);
            }
        }
        // AD-197u: cansado ou ferido demais, o corpo anda em vez de correr (a resposta diz running: false)
        bool running = run && (hx != 0 || hy != 0) && CanExert(world, npc, pace);
        if (!running && !(HighSpeed.Soars(world, npc) && (hx != 0 || hy != 0)) || pose.HeadingX == 0 && pose.HeadingY == 0) pose = pose with { Cmps = null, Lean = 0, Boom = null }; // #1361: a corrida começa (ou acaba) aqui
        pose = pose with { HeadingX = hx, HeadingY = hy, AtMs = now, Run = running, Seq = seq > 0 ? seq : pose.Seq, CmdMs = now, Pace = running && pace != 100 ? pace : null };
        npc.SetFine(hx != 0 || hy != 0 || pose.Hold is not null ? Pumped(world, ctx, npc, pose) : pose);
        if (held is null != holds is null) PowerMobility.Repace(world, ctx, npc);
        return Result<Unit>.Ok(Unit.Value);
    }

    /// <summary>#248: com o rumo mantido, o motor anda o corpo a CADA tick fino, sem esperar comando (antes só andava quando um chegava, e
    /// o relógio atrasado dava ao corpo menos chão que ao cliente). Agenda o próximo passo (um só pendente por corpo) quando o tempo é fino;
    /// de hora em hora (salto de tempo, sono acelerado) o corpo não anda sozinho.</summary>
    private static FinePose Pumped(WorldState world, TickContext ctx, Npc npc, FinePose pose)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (!world.FineTime || pose.PumpMs > now) return pose;
        long at = now + Math.Max(1, world.TickDeltaMs);
        ctx.ScheduleEventAtMs(at, PumpSystem, $"{npc.Id.Value}|{at}");
        return pose with { PumpMs = at };
    }

    /// <summary>#1456: acabou a freada de quem segurava a supervelocidade: ela volta a depender de quem joga, que no meio não era ouvido. Sem notícia dele, o mundo volta ao normal.</summary>
    internal static void Steadied(WorldState world, TickContext ctx, Npc npc)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.Fine is { Hold: not null } pose) npc.SetFine(HighSpeed.Keeps(world, npc) && world.FineTime ? Pumped(world, ctx, npc, pose with { AtMs = now, CmdMs = now }) : pose with { Hold = null });
    }

    /// <summary>#248: o passo agendado (<see cref="PlayerWalkSystem"/>): anda o corpo pelo rumo mantido até agora e agenda o seguinte; para
    /// se o cliente sumiu (<see cref="PlayerRules.WalkIdleStop"/>), o corpo ficou ocupado, perdeu o jogador ou o tempo deixou de ser fino.</summary>
    public static void Pump(WorldState world, TickContext ctx, long npcId, long at)
    {
        if (world.FindNpc(new NpcId(npcId)) is not { IsAlive: true } npc || npc.Fine is not { } pose || pose.PumpMs != at) return; // pendente é um só: o resto é velho
        long now = world.CurrentDate.TotalMilliseconds;
        bool kept = pose is { HeadingX: 0, HeadingY: 0, Hold: not null } && HighSpeed.Keeps(world, npc); // #1456: parado, com o mundo devagar
        bool stop = npc.ControllerId is null || !world.FineTime || (pose.HeadingX == 0 && pose.HeadingY == 0 && !kept)
            || now - pose.CmdMs > (pose.Hold is null ? world.Players.WalkIdleStop : HighSpeed.KeptIdleMs(world, npc))
            || PlayerTasks.Of(world, npc) is not null || PlayerInteractions.LongStep(npc, now);
        if (!stop && PlayerGround.PoseOf(world, npc) is var cell && (pose.CellX != cell.X || pose.CellY != cell.Y))
            stop = true; // a grade moveu o corpo (porta, escada, outro mando): a pose fina não vale mais
        if (stop)
        {
            npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, AtMs = now, PumpMs = 0, Run = false, Cmps = null, Lean = 0, Hold = null });
            return;
        }
        if (HighSpeed.Loses(world, ctx, npc) && Tumbled(world, npc, npc.Fine ?? pose, now)) return; // #1361
        long elapsed = Math.Clamp(now - pose.AtMs, 0, Math.Max(world.Players.WalkHold, 4L * world.TickDeltaMs));
        if (kept) HighSpeed.PayKept(world, ctx, npc, elapsed);
        else if (elapsed > 0) pose = Advance(world, ctx, npc, pose, elapsed);
        if (Tumbled(world, npc, pose, now)) return;
        pose = pose with { AtMs = now, PumpMs = 0 };
        npc.SetFine(Pumped(world, ctx, npc, pose));
    }

    /// <summary>#1163: bateu, ou freia deslizando: quem o leva agora é o trajeto do impacto, e o rumo acaba aqui.</summary>
    private static bool Tumbled(WorldState world, Npc npc, FinePose pose, long now)
    {
        if (world.Players.Fast is null || npc.IsAlive && !Impacts.Down(world, npc)) return false;
        npc.SetFine(pose with { HeadingX = 0, HeadingY = 0, AtMs = now, PumpMs = 0, Run = false, Cmps = null, Lean = 0, Hold = npc.Combat?.Thrown is { How: ThrownHow.Step } ? pose.Hold : null }); // #1456: freando ainda a segura; caído, não
        return true;
    }

    /// <summary>#1163: a velocidade (m/s) do corpo no rumo da pose.</summary>
    internal static double PaceNow(WorldState world, Npc npc, FinePose pose, long elapsedMs = 0)
    {
        double mps = HeldNow(world, npc, pose, elapsedMs);
        return pose.Run && PowerMobility.AirOf(world, npc) is null && CanExert(world, npc, pose.Pace) ? HighSpeed.Skidding(world, npc, pose, mps) : mps;
    }

    /// <summary>AD-197k: a velocidade (m/s) que o corpo solto tenta no rumo em que anda (parado: para o lado de +x), para o cliente prever o passo. No ar e na parede é a que o motor
    /// usa ali, e não a do chão: quem vira o embalo para cima não anda para lado nenhum.</summary>
    public static double TriesMps(WorldState world, Npc npc)
    {
        if (npc.Fine is { } aloft && PowerMobility.AirOf(world, npc) is { } air) return PowerMobility.RisesByMomentum(world, npc, air) ? 0 : aloft is { HeadingX: 0, HeadingY: 0 } && HighSpeed.Keeps(world, npc) ? HighSpeed.KeptMps(world, npc) : PaceNow(world, npc, aloft);
        bool running = npc.Fine is { Run: true } and not { HeadingX: 0, HeadingY: 0 };
        if (!running && HighSpeed.Keeps(world, npc)) return HighSpeed.KeptMps(world, npc); // #1456: a do próximo passo
        var at = npc.CurrentLocation;
        int hx = Math.Sign(npc.Fine?.HeadingX ?? 0), hy = Math.Sign(npc.Fine?.HeadingY ?? 0);
        var ahead = hx == 0 && hy == 0 ? new CellCoord(at.X + 1, at.Y) : new CellCoord(at.X + hx, at.Y + hy);
        if (!world.Map.TryGetCell(ahead, out _)) return world.Players.WalkMps;
        return running && npc.Fine is { } pose ? HighSpeed.Skidding(world, npc, pose, HighSpeed.Ramped(world, npc, pose, SpeedMps(world, npc, at, ahead, running, pose.Pace), 0)) : SpeedMps(world, npc, at, ahead, running);
    }

    /// <summary>#1361: a velocidade a que a arrancada já chegou, antes do que a derrapagem tira.</summary>
    private static double HeldNow(WorldState world, Npc npc, FinePose pose, long elapsedMs) => LegsNow(world, npc, pose) is var legs && (pose.Run && CanExert(world, npc, pose.Pace) || HighSpeed.Soars(world, npc))
        ? HighSpeed.Ramped(world, npc, pose, legs, elapsedMs) : legs;

    /// <summary>#1456: a corrida deste corpo sem poder nenhum (m/s), no rumo em que está.</summary>
    internal static double PersonMps(WorldState world, Npc npc)
    {
        var pose = npc.Fine!;
        var cell = new CellCoord(pose.CellX, pose.CellY);
        int hx = Math.Sign(pose.HeadingX), hy = Math.Sign(pose.HeadingY);
        return SpeedMps(world, npc, cell, new CellCoord(cell.X + (hx == 0 && hy == 0 ? 1 : hx), cell.Y + hy), running: true, pace: 0);
    }

    /// <summary>#1361: o que as pernas (ou as asas) dão agora no rumo da pose, por qualquer meio, sem contar a derrapagem.</summary>
    internal static double LegsNow(WorldState world, Npc npc, FinePose pose)
    {
        var cell = new CellCoord(pose.CellX, pose.CellY);
        return PaceOf(world, npc, cell, new CellCoord(cell.X + Math.Sign(pose.HeadingX), cell.Y + Math.Sign(pose.HeadingY)), pose.Run && CanExert(world, npc, pose.Pace), PowerMobility.AirOf(world, npc) is not null, pose.Pace);
    }

    /// <summary>Anda <paramref name="elapsed"/> ms pelo rumo da pose, em trechos de no máximo um quarto de célula.</summary>
    private static FinePose Advance(WorldState world, TickContext ctx, Npc npc, FinePose pose, long elapsed)
    {
        var cell = new CellCoord(pose.CellX, pose.CellY);
        bool running = pose.Run && CanExert(world, npc, pose.Pace); // o fôlego pode acabar no meio do trecho: segue andando
        bool flying = PowerMobility.AirOf(world, npc) is not null; // ADR-0073
        double mps = PaceNow(world, npc, pose, elapsed), held = world.Players.Fast is null ? mps : HeldNow(world, npc, pose, elapsed);
        double cellsPerMs = mps / world.Players.CellM / 1000.0;
        long distance = (long)Math.Round(cellsPerMs * elapsed * FinePose.PerCell); // milésimos de célula
        long x = pose.X, y = pose.Y, walked = 0, moved = 0; // #1361: raspando numa parede só anda o eixo livre
        bool came = pose.Cmps > world.Players.RunMaxMps * 100; // #1361: encostado na parede (barrado, ou ainda parado) ele empurra, não bate
        bool fast = running && !flying && HighSpeed.Fast(world, mps), crashed = false, scrapes = false; // #1163
        var others = fast ? HighSpeed.InTheWay(world, npc, cell, distance * world.Players.CellM / FinePose.PerCell) : null;
        Npc? struck = null;
        while (walked < distance)
        {
            long chunk = Math.Min(250, distance - walked);
            long nx = x + chunk * pose.HeadingX / 1000, ny = y + chunk * pose.HeadingY / 1000;
            if (nx == x && ny == y) { moved += chunk; walked += chunk; continue; } // #1441: a sobra do trecho é menor que um milésimo de célula: não andou, e não bateu em nada
            if (!TryEnter(world, ctx, npc, ref x, ref y, nx, ny))
            {
                bool alongX = TryEnter(world, ctx, npc, ref x, ref y, nx, y), alongY = !alongX && TryEnter(world, ctx, npc, ref x, ref y, x, ny);
                bool headOn = fast && OnMap(world, nx, ny) && !DeepSea(world, nx, ny) && HighSpeed.HeadOn(alongX ? pose.HeadingX : alongY ? pose.HeadingY : 0);
                crashed = headOn && !scrapes && (came || moved >= FinePose.PerCell);
                scrapes |= headOn && !crashed; // #1456: já encostado, de viés, ele raspa: isso não é embalo
                if (flying && !alongX && !alongY && PowerMobility.StepOff(world, ctx, npc, pose.HeadingX, pose.HeadingY, mps)) return npc.Fine!; // #1361
                if (crashed || !alongX && !alongY) break; // barrado nos dois eixos: para onde está
                moved += chunk * Math.Abs(alongX ? pose.HeadingX : pose.HeadingY) / 1000;
            }
            else moved += chunk;
            walked += chunk;
            for (int i = 0; others is not null && i < others.Count && struck is null; i++)
                if (HighSpeed.Touches(world, x / (double)FinePose.PerCell, y / (double)FinePose.PerCell, others[i].X, others[i].Y))
                {
                    if (HighSpeed.SeesInTime(world, npc, (x, y), pose.HeadingX, pose.HeadingY, mps) && Sidesteps(world, ctx, npc, pose, ref x, ref y, others[i].X, others[i].Y)) others.RemoveAt(i--); // #1441
                    else struck = others[i].Npc;
                }
            if (struck is not null) break;
        }
        if (fast && world.Snares is not null) // #1361: uma corda no caminho
        {
            npc.SetFine(pose with { X = x, Y = y, AtMs = world.CurrentDate.TotalMilliseconds });
            if (HighSpeed.Trips(world, ctx, npc, pose.X, pose.Y, x, y, mps))
            {
                HighSpeed.Exert(world, ctx, npc, mps, moved * world.Players.CellM / FinePose.PerCell); // o passo que acabou na corda custou o que qualquer passo custa
                if (pose.Pace != 0) PowerMobility.PaySprint(world, ctx, npc, elapsed, mps, (double)moved / Math.Max(1, distance));
                return npc.Fine ?? pose with { X = x, Y = y };
            }
        }
        double meters = moved * world.Players.CellM / FinePose.PerCell, real = distance > 0 ? mps * moved / distance : mps;
        if (moved > 0 && HighSpeed.BoomStep(world, ctx, npc, pose, x, y, real) is { } boom) pose = pose with { Boom = boom }; // #1361
        LiftedPeople.Rode(world, ctx, npc, real, elapsed);
        if (HighSpeed.Soars(world, npc)) pose = distance > 0 ? pose with { Cmps = (int)Math.Round(held * moved / distance * 100), Lean = 0 } : pose with { Lean = 0 }; // #1361: no ar guarda a velocidade, e não há chão em que derrapar
        else if (world.Players.Fast is not null && (!running || flying)) pose = pose with { Cmps = null, Lean = 0 }; // #1361: acabou o fôlego: a velocidade não é mais a desta corrida
        else if (world.Players.Fast is not null && distance > 0) pose = HighSpeed.Settled(world, npc, pose with { Cmps = crashed ? 0 : (int)Math.Round(Math.Min(held * moved / distance, scrapes ? world.Players.RunMaxMps : double.MaxValue) * 100) }, meters);
        if (fast)
        {
            HighSpeed.Exert(world, ctx, npc, real, meters);
            long now = world.CurrentDate.TotalMilliseconds;
            if (now / WorldMillis.PerSecond != (now - elapsed) / WorldMillis.PerSecond) HighSpeed.Passed(world, ctx, npc, [new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell))], real);
        }
        if (walked > 0 && running && pose.Pace != 0) PowerMobility.PaySprint(world, ctx, npc, elapsed, mps, (double)moved / Math.Max(1, distance));
        else PowerBreath.Moved(world, npc, elapsed, 0);
        if (moved > 0 && running && HighSpeed.Beyond(world, pose.Pace)) HighSpeed.Overexert(world, ctx, npc, real, elapsed); // #1361
        if (walked > 0)
            npc.Step(npc.StepReadyAtMs,
                world.Players.StepSleep * (running && (pose.Pace == 0 || PowerMobility.SprintOf(world, npc) is null) ? world.Players.RunSleepFactor : 1.0) * elapsed * walked / Math.Max(1, distance) / (double)WorldMillis.PerHour,
                world.CurrentDate.TotalMilliseconds);
        if (crashed || struck is not null)
        {
            npc.SetFine(pose with { X = x, Y = y, AtMs = world.CurrentDate.TotalMilliseconds });
            if (crashed && PowerMobility.RunUp(world, ctx, npc, pose.HeadingX, pose.HeadingY, mps)) return npc.Fine!; // #1361
            if (struck is not null) HighSpeed.Ram(world, ctx, npc, struck, pose.HeadingX, pose.HeadingY, mps, pose.Pace);
            else if (!HighSpeed.Rests(world, npc, mps)) HighSpeed.Hit(world, ctx, npc, pose.HeadingX, pose.HeadingY, mps, pose.Pace);
        }
        return pose with { X = x, Y = y };
    }

    /// <summary>#1441: passa ao lado de quem está no caminho: o corpo sai do rumo só o bastante, para o lado em que já vinha mais livre ou, sem chão ali, para o outro.</summary>
    /// <returns>Falso se não há chão de nenhum lado.</returns>
    private static bool Sidesteps(WorldState world, TickContext ctx, Npc npc, FinePose pose, ref long x, ref long y, double otherX, double otherY)
    {
        double ux = pose.HeadingX / 1000.0, uy = pose.HeadingY / 1000.0, clear = HighSpeed.ClearCells(world);
        var from = (X: x, Y: y);
        double off = (otherX - x / (double)FinePose.PerCell) * -uy + (otherY - y / (double)FinePose.PerCell) * ux; // de que lado do rumo a pessoa está, em células
        double near = off > 0 ? off - clear : off + clear, far = off > 0 ? off + clear : off - clear, sight = 6; // m: não troca a pessoa por uma parede logo adiante
        if (Ahead(near) < sight && Ahead(far) > Ahead(near)) (near, far) = (far, near);
        foreach (double shift in (ReadOnlySpan<double>)[near, far])
            if (TryEnter(world, ctx, npc, ref x, ref y, x + (long)Math.Round(-uy * shift * FinePose.PerCell), y + (long)Math.Round(ux * shift * FinePose.PerCell))) return true;
        return false;

        double Ahead(double shift) => HighSpeed.OpenM(world, npc, from.X / (double)FinePose.PerCell - uy * shift, from.Y / (double)FinePose.PerCell + ux * shift, ux, uy, sight);
    }

    /// <summary>#237: onde o corpo está AGORA, sem mudar nada: a pose gravada avançada pelo rumo desde o último comando (no máximo
    /// <see cref="PlayerRules.WalkHold"/>, como o próximo comando faria), parando onde a grade barra. A pose gravada só anda quando chega
    /// um comando de andar; ler a oferta (ou validar a interação) nela dava ao corpo que se afasta o alcance de onde ele estava há
    /// uma latência, e o jogador via "Beber" longe da água. Pura: o mundo e o registro de comandos não mudam por ler.</summary>
    internal static FinePose Projected(WorldState world, Npc npc, FinePose pose)
    {
        long elapsed = Math.Clamp(world.CurrentDate.TotalMilliseconds - pose.AtMs, 0, world.Players.WalkHold);
        if (elapsed <= 0 || (pose.HeadingX == 0 && pose.HeadingY == 0)) return pose;
        long distance = (long)Math.Round(PaceNow(world, npc, pose, elapsed) / world.Players.CellM / 1000.0 * elapsed * FinePose.PerCell);
        long x = pose.X, y = pose.Y, walked = 0;
        while (walked < distance)
        {
            long chunk = Math.Min(250, distance - walked);
            long nx = x + chunk * pose.HeadingX / 1000, ny = y + chunk * pose.HeadingY / 1000;
            if (!CanReach(world, npc, ref x, ref y, nx, ny) && !CanReach(world, npc, ref x, ref y, nx, y) && !CanReach(world, npc, ref x, ref y, x, ny))
                break;
            walked += chunk;
        }
        return pose with { X = x, Y = y };
    }

    private static bool NewSecond(long nowMs, long lastMs) => nowMs / WorldMillis.PerSecond != lastMs / WorldMillis.PerSecond;

    /// <summary>#1448: a pessoa empurra para lá e o desenho já a segura: o corpo não anda, mas quem está preso num vão sem saída se solta.</summary>
    /// <param name="lastMs">O instante do comando anterior: a saída se procura uma vez por segundo do mundo, com ou sem passo.</param>
    internal static void Push(WorldState world, TickContext ctx, Npc npc, int dx, int dy, long lastMs)
    {
        if (NewSecond(world.CurrentDate.TotalMilliseconds, lastMs) && npc.Fine is { HeadingX: 0, HeadingY: 0 } && PlayerGround.Barrier(world, npc, Normalized(dx, dy)) is not null) Frees(world, ctx, npc);
    }

    /// <summary>#1448: num vão sem saída o corpo não fica preso: vai ao ponto livre mais perto, com quem leva nos braços.</summary>
    private static bool Frees(WorldState world, TickContext ctx, Npc npc)
    {
        if (PlayerGround.WayOut(world, npc) is not { } free) return false;
        var from = npc.CurrentLocation;
        PlayerCommands.TakeTheWheel(world, npc);
        npc.MoveTo(free, ctx.CurrentTick);
        LivingWorld.Simulation.Cosmos.Landings.WalkedBy(world, ctx, npc);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, from, ctx.CurrentTick);
        npc.SetFine(FineOf(world, npc, world.CurrentDate.TotalMilliseconds));
        return true;
    }

    /// <summary>Como <see cref="TryEnter"/>, sem mover o corpo na grade.</summary>
    private static bool CanReach(WorldState world, Npc npc, ref long x, ref long y, long nx, long ny)
    {
        if (nx == x && ny == y) return false;
        var from = new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell));
        var to = new CellCoord((int)Math.Floor(nx / (double)FinePose.PerCell), (int)Math.Floor(ny / (double)FinePose.PerCell));
        var drifts = Airborne(world, npc, x, y, nx, ny);
        if (drifts == false || drifts is null && to != from && !PlayerGround.Step(world, npc, from, to).IsSuccess) return false;
        x = nx;
        y = ny;
        return true;
    }

    /// <summary>Vai a (<paramref name="nx"/>, <paramref name="ny"/>) se a célula de lá é a mesma ou se a grade deixa passar a ela.</summary>
    private static bool TryEnter(WorldState world, TickContext ctx, Npc npc, ref long x, ref long y, long nx, long ny)
    {
        if (nx == x && ny == y) return false;
        var from = new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell));
        var to = new CellCoord((int)Math.Floor(nx / (double)FinePose.PerCell), (int)Math.Floor(ny / (double)FinePose.PerCell));
        var drifts = Airborne(world, npc, x, y, nx, ny);
        if (drifts == false) return false;
        if (to != from && drifts == true) // ADR-0073: no ar, nem porta nem gente: só o que é mais alto que o corpo barra
        {
            PlayerCommands.TakeTheWheel(world, npc);
            npc.MoveTo(to, ctx.CurrentTick);
        }
        else if (to != from)
        {
            if (!PlayerGround.Step(world, npc, from, to).IsSuccess || LivingWorld.Simulation.Objects.Doors.Barred(world, ctx, npc, from, to) is not null) return false; // #325: o banheiro trancado: bate e não entra
            PlayerCommands.TakeTheWheel(world, npc);
            npc.MoveTo(to, ctx.CurrentTick);
            if (npc.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: { } origin })
                npc.MoveWithinBuilding(new CellCoord(to.X - origin.X, to.Y - origin.Y));
            LivingWorld.Simulation.Objects.Doors.Step(world, ctx, npc, from, to); // #325: cruzou uma porta: a abre (ou fecha atrás de si) e os passos soam
        }
        if (to != from) LivingWorld.Simulation.Cosmos.Landings.WalkedBy(world, ctx, npc); // #697: quem ele leva nos braços vai junto
        if (to != from) LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, from, ctx.CurrentTick); // #201: e a pequena da casa que já estava no colo
        x = nx;
        y = ny;
        return true;
    }

    /// <summary>#1361: o mapa acaba ali? Na borda não há em que bater: o corpo para.</summary>
    private static bool OnMap(WorldState world, long x, long y) =>
        world.Map.TryGetCell(new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell)), out _);

    /// <summary>#1427: ali é mar fundo? O mar barra quem anda, mas não é parede: ninguém bate nele.</summary>
    private static bool DeepSea(WorldState world, long x, long y) =>
        world.Map.Geology?.IsDeepSea(new CellCoord((int)Math.Floor(x / (double)FinePose.PerCell), (int)Math.Floor(y / (double)FinePose.PerCell))) == true;

    /// <summary>ADR-0073: o corpo no ar cabe neste trecho? Nulo para quem está no chão (vale a regra do chão).</summary>
    private static bool? Airborne(WorldState world, Npc npc, long x, long y, long nx, long ny) =>
        PowerMobility.Drifts(world, npc, (x / (double)FinePose.PerCell, y / (double)FinePose.PerCell), (nx / (double)FinePose.PerCell, ny / (double)FinePose.PerCell));

    private static (int X, int Y) Normalized(int dx, int dy)
    {
        if (dx == 0 && dy == 0) return (0, 0);
        double length = Math.Sqrt((double)dx * dx + (double)dy * dy);
        return ((int)Math.Round(dx * 1000 / length), (int)Math.Round(dy * 1000 / length));
    }
}
