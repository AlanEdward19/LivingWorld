using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Decision;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Cosmos;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1191: o impacto que move o corpo. Tudo o que empurra chega aqui como impulso (N·s) numa direção: golpe, disparo, explosão, corpo rápido, veículo,
/// vento e desabamento. A massa, a força, a postura e o apoio dizem se a pessoa balança, dá passos, cai ou é lançada; o choque no caminho fere
/// pela mesma regra. O trajeto sai pronto na hora; o que falta (parar, levantar, acudir) é evento em ms. Sem <c>Players.Impact</c> nada aqui roda.</summary>
public static class Impacts
{
    /// <summary>De onde vem o impulso, como vai no evento e na projeção.</summary>
    public const string Blow = "golpe", Shot = "disparo", Blast = "estouro", Body = "corpo", Vehicle = "veiculo", Wind = "vento", Rubble = "desabamento", Dropped = "solto";

    private const long StaggerMs = 400;
    private const double HeldShare = 0.5; // quanto da massa de quem segura também resiste

    /// <summary>Está em movimento por um impacto, ou ainda no chão por causa dele (quem só balança não conta).</summary>
    public static bool Down(WorldState world, Npc npc) =>
        npc.Combat?.Thrown is { How: not ThrownHow.Stagger } t && t.UpMs > world.CurrentDate.TotalMilliseconds;

    /// <summary>Por que o corpo não atende agora, ou nulo.</summary>
    internal static string? Refusal(WorldState world, Npc npc) => !Down(world, npc) ? null
        : npc.Combat!.Thrown is { Landed: false, Cause: HighSpeed.Climbed } ? $"{PlayerCommands.Conflict} {npc.Name} sobe a parede no embalo: espere chegar"
        : npc.Combat.Thrown is { How: ThrownHow.Step, Cause: HighSpeed.Brake } ? $"{PlayerCommands.Conflict} {npc.Name} está freando: espere parar" // #1456: não caiu
        : $"{PlayerCommands.Conflict} {npc.Name} está {LivingWorld.Domain.Objects.Gendered.Pick("caído", "caída", npc.Sex)}: espere levantar";

    internal static bool CanBeMoved(WorldState world, Npc npc) =>
        npc.IsAlive && !npc.IsAway && !CareerWork.IsAway(world, npc);

    /// <summary>A massa do corpo, com o tamanho que a forma dá.</summary>
    internal static double MassKg(WorldState world, Npc npc)
    {
        double scale = world.Extraordinary.Enabled ? Math.Max(0.1, world.CarrierOf(npc.Id)?.Appearance?.ScaleMultiplier ?? 1) : 1;
        double own = Math.Max(2, npc.Weight) * scale * scale * scale;
        if (npc.Arms is { } arms) own += arms.Grams / 1000.0; // #201: a pequena no colo
        return Landings.CarriedBy(world, npc) is { } carried ? own + Math.Max(2, carried.Weight) : own;
    }

    /// <summary>Quem tem esta pessoa nos braços (a tirada do que caiu do céu, a criança pequena da #201), ou nulo: quem a leva sente, e os dois vão juntos.</summary>
    internal static Npc? BearerOf(WorldState world, Npc npc) =>
        npc.CarriedBy is not null && Population.Family.ChildCare.BearerOf(world, npc) is { } carer ? carer
        : Landings.CarrierOf(world, npc) is { IsAlive: true } carrier ? carrier : null;

    /// <summary>Quem está nos braços desta pessoa agora, por id.</summary>
    internal static List<Npc> BorneBy(WorldState world, Npc npc)
    {
        var borne = new List<Npc>();
        if (Landings.CarriedBy(world, npc) is { IsAlive: true } carried) borne.Add(carried);
        if (npc.Arms is { } arms)
            foreach (long id in arms.Children)
                if (world.FindNpc(new NpcId(id)) is { IsAlive: true } child && Population.Family.ChildCare.BearerOf(world, child)?.Id == npc.Id) borne.Add(child);
        borne.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return borne;
    }

    /// <summary>O quanto o corpo se firma: 1 é um adulto comum de pé e parado. Força e músculo firmam; correr, subir, a gravidez avançada, a doença e o
    /// corpo pequeno ou velho atrapalham.</summary>
    private static double Footing(WorldState world, Npc npc, double heightM)
    {
        double firm = Math.Clamp(0.6 + npc.MuscleMass / Math.Max(1, npc.Weight), 0.7, 1.3);
        if (world.Extraordinary.Enabled) firm *= Math.Clamp(AttributeMechanic.StrengthMultiplier(world, npc), 0.5, 4);
        if (npc.Fine is { Run: true } || npc.CurrentAction == ActionType.Travel) firm *= 0.85;
        if (npc.Reproduction?.Pregnancy is not null) firm *= 0.85;
        if (npc.Health < 40) firm *= 0.85;
        if (world.Players.Impact?.ElderFooting is { } old && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Elder) firm *= old; // #1383
        if (npc.Combat is { Guard: not CombatGuard.None } c && c.GuardUntilMs >= world.CurrentDate.TotalMilliseconds) firm *= 1.25;
        return heightM > 0 ? firm * 0.7 : firm;
    }

    // --- quem empurra ---

    /// <summary>O golpe de perto, ou o projétil que acertou: do agressor (ou de <paramref name="from"/>) para a vítima, pelo dano que passou.</summary>
    /// <param name="bare">A briga de mãos: empurra no limite do corpo de quem bate, e só a força de um poder tira alguém do chão.</param>
    internal static void Struck(WorldState world, TickContext ctx, Npc by, Npc victim, double harm, string cause, bool defended, (double X, double Y)? from = null,
        bool bare = false, string? element = null)
    {
        if (world.Players.Impact is not { } rules || harm <= 0 || !victim.IsAlive) return;
        var (ax, ay) = from ?? PlayerCombat.Where(world, by);
        var (bx, by_) = PlayerCombat.Where(world, victim);
        double force = harm * rules.MomentumPerHarm, strong = bare ? AttributeMechanic.StrengthMultiplier(world, by) : 1;
        if (bare && rules.BlowMps is { } most) force = Math.Min(force, most * Math.Max(1, strong) * MassKg(world, BearerOf(world, victim) ?? victim)); // #1383: ninguém voa com um soco comum
        Push(world, ctx, victim, bx - ax, by_ - ay, force, cause, by, defended, lifts: !bare || strong > 1 || rules.BlowMps is null, element: element);
    }

    /// <summary>A explosão empurra para fora do centro quem ela alcança, até <see cref="BodyImpactRules.BlastReach"/> raios; o que está de pé entre os dois abriga.
    /// O que está solto no chão também anda.</summary>
    internal static void Burst(WorldState world, TickContext ctx, Npc? by, ShotPoint center, double radiusM, double damage, IReadOnlyCollection<long> dodged)
    {
        if (world.Players.Impact is not { } rules || radiusM <= 0) return;
        double reach = radiusM * rules.BlastReach;
        double Share(double meters) => meters >= reach ? 0 : (1 - meters / reach) * (1 - meters / reach);
        var caught = new List<(Npc Npc, double Meters, double X, double Y)>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Id == by?.Id || dodged.Contains(npc.Id.Value) || !CanBeMoved(world, npc) || BearerOf(world, npc) is not null) continue; // nos braços: vai com quem o leva
            var at = PowerShots.Muzzle(world, npc);
            double meters = PowerShots.Meters(world, center, at);
            if (meters < reach && PowerShots.Clear(world, center, at)) caught.Add((npc, meters, at.X, at.Y));
        }
        foreach (var (npc, meters, x, y) in caught.OrderBy(c => c.Meters).ThenBy(c => c.Npc.Id.Value))
            Push(world, ctx, npc, x - center.X, y - center.Y, damage * rules.BlastMomentumPerHarm * Share(meters), Blast, by, defended: false);
        if (world.Invention?.Leavings is not { Count: > 0 } left) return;
        foreach (var thing in left.ToArray())
        {
            if (Landings.Awaits(world, thing.Id)) continue; // o que caiu do céu e alguém vai buscar fica onde se viu
            double dx = thing.X + 0.5 - center.X, dy = thing.Y + 0.5 - center.Y, meters = Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM;
            int cells = (int)Math.Round(damage * rules.BlastMomentumPerHarm * Share(meters) / 100 / world.Players.CellM); // um embrulho de uns 10 kg: 1 m por 100 N·s
            var cell = new CellCoord(thing.X, thing.Y);
            for (int i = 0; i < Math.Min(cells, 6); i++)
            {
                double far = Math.Max(0.01, Math.Sqrt(dx * dx + dy * dy));
                var next = new CellCoord((int)Math.Floor(cell.X + 0.5 + dx / far), (int)Math.Floor(cell.Y + 0.5 + dy / far));
                if (next == cell || !world.Map.TryGetCell(next, out var ground) || ground.HasWater || PowerMobility.ObstacleM(world, next) > 0 || PowerMobility.ObstacleM(world, cell) > 0) break;
                cell = next;
            }
            if (cell.X != thing.X || cell.Y != thing.Y) world.Invention.PutLeaving(thing with { X = cell.X, Y = cell.Y });
        }
    }

    /// <summary>Algo de <paramref name="massKg"/> a <paramref name="mps"/> bate na pessoa (um corpo correndo, um veículo): ela sai na velocidade comum aos
    /// dois, e o choque é a diferença.</summary>
    /// <returns>A velocidade (m/s) que quem bateu perdeu.</returns>
    internal static double Rammed(WorldState world, TickContext ctx, Npc victim, double ux, double uy, double massKg, double mps, string cause, Npc? by, bool defended = false)
    {
        if (world.Players.Impact is not { } rules || mps <= 0 || !CanBeMoved(world, victim)) return 0;
        victim = BearerOf(world, victim) ?? victim;
        double mass = MassKg(world, victim), common = mps * massKg / (massKg + mass);
        Push(world, ctx, victim, ux, uy, common * mass, cause, by, defended, shockMps: common);
        return mps - common;
    }

    /// <summary>A rajada do vendaval em quem está na rua: a força do vento no corpo, pelo tempo da rajada.</summary>
    internal static void Gust(WorldState world, TickContext ctx, Npc npc, double windMps)
    {
        if (world.Players.Impact is not { } rules) return;
        const double airKgM3 = 1.2, drag = 1.1;
        double area = 0.23 * Math.Max(0.5, npc.Height); // o corpo de frente para o vento
        double newtons = 0.5 * airKgM3 * drag * area * windMps * windMps;
        double turns = (Climate.WeatherNow.RowAt(world, PlayerGround.PoseOf(world, npc))?.WindFromDeg ?? 0) / 360.0;
        Push(world, ctx, npc, -DeterministicMath.SinTurns(turns), DeterministicMath.CosTurns(turns), newtons * rules.GustSeconds, Wind, null, defended: false,
            lifts: rules.BlowMps is null || newtons > MassKg(world, npc) * 9.81); // #1383: o vento derruba, e só tira do chão quando empurra mais que o peso do corpo; mundo salvo antes fica como era
    }

    /// <summary>O prédio veio abaixo: o que cai derruba e fere quem está nele.</summary>
    internal static void Collapse(WorldState world, TickContext ctx, Building building, Npc? by)
    {
        if (world.Players.Impact is not { } rules) return;
        double fall = Math.Sqrt(2 * 9.81 * WorldScale.FloorMeters);
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => PlayerGround.InsideBuilding(world, n) == building.Id.Value && BearerOf(world, n) is null).OrderBy(n => n.Id.Value).ToList())
        {
            double turns = ctx.OneShot($"rubble-{building.Id.Value}-{npc.Id.Value}-{ctx.CurrentMs}").NextDouble();
            Rammed(world, ctx, npc, DeterministicMath.CosTurns(turns), DeterministicMath.SinTurns(turns), rules.RubbleKg, fall, Rubble, by);
        }
    }

    // --- a resposta do corpo ---

    /// <summary>A regra única: o impulso no corpo, no rumo dado (de qualquer tamanho).</summary>
    /// <param name="beside">Quem ele acabou de atropelar: já saiu na frente dele, e não é um segundo choque.</param>
    /// <param name="passed">#1464: de quem ele desvia enquanto freia.</param>
    /// <param name="lifts">O impulso pode tirar o corpo do chão; falso = no máximo o derruba.</param>
    /// <param name="riseMps">#1361: o corpo sobe a esta velocidade em vez de ir para a frente.</param>
    /// <param name="shockMps">O choque de quem é atingido por um corpo sólido, além do que ele encontra no caminho.</param>
    internal static void Push(WorldState world, TickContext ctx, Npc npc, double dx, double dy, double newtonSeconds, string cause, Npc? by, bool defended, double shockMps = 0, double? brake = null, long? beside = null, bool lifts = true,
        double riseMps = 0, (double X, double Y, double H)? from = null, bool unseen = false, long? news = null, HashSet<long>? passed = null, double? eases = null, string? element = null, ThrownHow? falls = null)
    {
        if (world.Players.Impact is not { } rules || !(newtonSeconds > 0) || !CanBeMoved(world, npc)) return;
        npc = BearerOf(world, npc) ?? npc;
        long now = world.CurrentDate.TotalMilliseconds;
        var was = npc.Combat?.Thrown;
        if (was is { Landed: false } && was.How != ThrownHow.Stagger && now >= was.LandMs) Land(world, ctx, npc, was.StartMs);
        if (!npc.IsAlive) return;
        double length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1e-6) // bem em cima dele: para um lado qualquer
        {
            double turns = ctx.OneShot($"impact-way-{npc.Id.Value}-{now}").NextDouble();
            (dx, dy, length) = (DeterministicMath.CosTurns(turns), DeterministicMath.SinTurns(turns), 1);
        }
        double height = from?.H ?? PowerMobility.HeightM(world, npc), mass = MassKg(world, npc);
        bool held = PowerCombat.IsHeld(world, npc) && npc.Combat!.HeldBy != npc.Id.Value;
        double mps = Math.Min(brake is null ? rules.MaxMps : double.MaxValue, newtonSeconds / (held ? mass + HeldShare * MassKg(world, world.FindNpc(new NpcId(npc.Combat!.HeldBy))!) : mass));
        double felt = mps / Footing(world, npc, height);
        bool lies = Down(world, npc) || Fainting.Down(npc) || npc.CurrentAction == ActionType.Sleep || SickBehavior.IsBedridden(world, npc.Id);
        var how = felt >= rules.ThrowMps ? ThrownHow.Throw : felt >= rules.FallMps ? ThrownHow.Fall : felt >= rules.StepMps ? ThrownHow.Step : ThrownHow.Stagger;
        if (felt < rules.StaggerMps || lies && how < ThrownHow.Fall) return;
        if (how == ThrownHow.Step && (held || height > 0)) how = height > 0 && !PowerMobility.OnRoof(world, npc) ? ThrownHow.Fall : ThrownHow.Stagger; // quem é seguro não sai do lugar; na parede ou no ar não há onde pisar
        if (how == ThrownHow.Throw && !lifts) how = ThrownHow.Fall;
        if (how == ThrownHow.Throw && cause == HighSpeed.Slipped) how = ThrownHow.Fall; // #1361: quem tropeça correndo vai ao chão e desliza; nada o joga para cima
        if (brake is not null) how = ThrownHow.Step; // #1163: não foi empurrado: é o próprio corpo que não para de uma vez
        if (riseMps > 0) how = riseMps <= rules.SafeMps ? ThrownHow.Step : ThrownHow.Throw; // #1361: cai da altura a que o embalo o levou na parede; de baixa, cai em pé
        if (falls is { } chosen) how = chosen; // #1361: desligou o voo: cai de pé ou se estatela, conforme a altura e o corpo
        var (wayX, wayY) = ((int)Math.Round(dx / length * 1000), (int)Math.Round(dy / length * 1000));
        if (how == ThrownHow.Stagger)
        {
            if (world.FineTime && was is null) Keep(world, ctx, npc, new ThrownBody(how, cause, now, now, now + StaggerMs, 0, 0, []) { By = by?.Id.Value, Cmps = Cm(mps), WayX = wayX, WayY = wayY, Element = element });
            return;
        }
        var start = from is { } let ? (let.X, let.Y) : PlayerCombat.Where(world, npc);
        long senseless = Math.Max(npc.BodyTask is { Action: Fainting.FaintAction } faint ? faint.UntilMs : 0, was is { Out: true } ? was.UpMs : 0);
        long lying = was is { Landed: true, How: not ThrownHow.Stagger } ? was.UpMs : 0;
        LetGo(world, ctx, npc, now, snatched: true);
        var course = PowerMobility.Course(world, npc, start, height, dx / length, dy / length, mps, how, mass, rules, now, beside ?? by?.Id.Value, brake, riseMps, passed, eases);
        double worst = shockMps, harm = 0;
        long? building = null;
        foreach (var shock in course.Shocks)
        {
            harm += Harm(rules, shock.Mps);
            if (shock.Mps > worst) worst = shock.Mps;
            if (shock.Building is { } struck && shock.Mps > rules.SafeMps) building ??= struck.Id.Value;
        }
        if (brake is not null && worst >= rules.FallMps) how = ThrownHow.Fall; // freou contra a parede
        if (cause == Wind) harm = 0; // o vendaval já feriu (GaleInjury): a queda é como foi
        double passes = PowerCombat.Passes(world, npc, ResistMechanic.Impact), first = cause == Wind ? 0 : Harm(rules, shockMps) * passes; // o choque de agora fere já; os do trajeto, ao parar
        harm *= passes;
        long land = course.Legs.Count == 0 ? now : course.Legs[^1].EndMs;
        bool faints = falls != ThrownHow.Step && worst > rules.FaintMps && ctx.OneShot($"impact-out-{npc.Id.Value}-{now}").NextDouble() < worst / rules.FaintMps - 1;
        long rest = how == ThrownHow.Step ? 0 : faints ? (long)(rules.FaintSeconds * 1000) : rules.DownMs + (long)(rules.DownMsPerMps * worst);
        if (how != ThrownHow.Step) rest = Math.Max(rest, Math.Max(senseless, lying) - land); // quem já estava no chão não se levanta antes por ter apanhado de novo
        var body = new ThrownBody(how, cause, now, land, land + rest, (long)Math.Round(start.X * FinePose.PerCell), (long)Math.Round(start.Y * FinePose.PerCell), course.Legs)
        {
            FromCm = Cm(height),
            WayX = wayX,
            WayY = wayY,
            By = by?.Id.Value,
            Unseen = unseen,
            News = news,
            Element = element,
            Cmps = Cm(mps),
            Harm = (int)Math.Round(harm),
            ShockCmps = Cm(worst),
            Building = building,
            Defended = defended,
            Out = faints || senseless > land,
        };
        Keep(world, ctx, npc, body);
        if (Math.Round(first) >= 1)
        {
            foreach (var borne in BorneBy(world, npc)) Wound(world, ctx, borne, by, body with { Harm = (int)Math.Round(first) });
            Wound(world, ctx, npc, by, body with { Harm = (int)Math.Round(first) });
        }
        if (!npc.IsAlive) return;
        foreach (var shock in course.Shocks)
        {
            if (shock.Body is not { } other) continue;
            double given = mps <= 0 ? 0 : shock.Mps * mass; // o que um perde o outro ganha
            if (!world.FineTime) Push(world, ctx, other, dx, dy, given, Body, by, defended, shock.Mps);
            else ctx.ScheduleEventAtMs(shock.AtMs, ImpactSystem.SystemName, string.Create(CultureInfo.InvariantCulture,
                $"bump|{other.Id.Value}|{now}|{npc.Id.Value}|{wayX}|{wayY}|{(long)Math.Round(given)}|{Cm(shock.Mps)}"));
        }
        if (!world.FineTime)
        {
            Land(world, ctx, npc, now);
            if (npc.IsAlive) GetUp(world, ctx, npc, now);
        }
    }

    private static int Cm(double value) => (int)Math.Round(value * 100);

    private static double Harm(BodyImpactRules rules, double mps) => mps <= rules.SafeMps ? 0 : rules.HarmPerEnergy * (mps * mps - rules.SafeMps * rules.SafeMps);

    private const int HeldCells = 12;

    /// <summary>Larga o que fazia, seja o que for: o sono, a conversa, a mão que segurava, o uso, a tarefa, a viagem, a parede.</summary>
    /// <param name="snatched">Um impacto o arranca do ar: o trajeto dele começa dali. Falso: só se assustou; quem viajava voando cai de onde está e quem já
    /// estava no ar continua nele (ADR-0073), nunca aparece no chão.</param>
    internal static void LetGo(WorldState world, TickContext ctx, Npc npc, long now, bool snatched = false)
    {
        var road = BehaviorDecisionSystem.RoadOf(world, npc);
        var here = PlayerGround.PoseOf(world, npc);
        bool falls = !snatched && PowerMobility.StopFlight(world, ctx, npc), travels = npc.CurrentAction == ActionType.Travel;
        Fainting.Drop(world, ctx, npc, now);
        if (snatched) PowerMobility.Snatch(world, ctx, npc);
        else if (world.Extraordinary.Enabled) PowerCommands.StopCharge(world, ctx, npc);
        if (npc.Interior is not null && PlayerGround.InsideBuilding(world, npc) is null) npc.ExitBuilding(); // no canteiro, a pessoa está onde o corpo está
        var left = npc.CurrentLocation;
        if (!falls && npc.Interior is null && (travels || here != left)) npc.MoveTo(here, ctx.CurrentTick);
        Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201
        BehaviorDecisionSystem.PayRoad(world, ctx, npc, road);
        // quem não tem poder só segura quem está ao lado; com poder, a presa pode estar longe
        foreach (var other in world.CarrierOf(npc.Id) is not null ? world.AliveNpcIndex.Alive : LivingWorld.Simulation.Extraordinary.Realtime.PowerWitness.Around(world, here, HeldCells))
            if (other.Combat is { } c && c.HeldBy == npc.Id.Value && c.HeldUntilMs > now && other.Id != npc.Id)
                other.SetCombat(c with { HeldUntilMs = 0, HeldBy = 0 }); // quem ele segurava se solta
    }

    /// <summary>Guarda o estado e marca o que vem depois. Enquanto dura, o corpo está preso a si mesmo: a decisão, a ordem e o poder já esperam quem está preso.</summary>
    private static void Keep(WorldState world, TickContext ctx, Npc npc, ThrownBody body)
    {
        var combat = (npc.Combat ?? new CombatState()) with { Thrown = body };
        if (body.How != ThrownHow.Stagger) combat = combat with { HeldUntilMs = body.UpMs, HeldBy = npc.Id.Value, RetaliateAtMs = 0, RetaliateTarget = 0, Guard = CombatGuard.None };
        npc.SetCombat(combat);
        if (!world.FineTime) return;
        if (body.How != ThrownHow.Stagger)
        {
            ctx.ScheduleEventAtMs(Math.Max(body.LandMs, body.StartMs + 1), ImpactSystem.SystemName, $"land|{npc.Id.Value}|{body.StartMs}");
            if (npc.ControllerId is null) world.ReplaceNpcWakeAtMs(npc.Id.Value, body.UpMs);
            Passages.OnHeld(world, ctx, npc);
        }
        ctx.ScheduleEventAtMs(Math.Max(body.UpMs, body.LandMs + 1), ImpactSystem.SystemName, $"up|{npc.Id.Value}|{body.StartMs}");
    }

    // --- onde o corpo está ---

    /// <summary>O ponto (células) e a altura (m) do corpo que um impacto está movendo, ou de quem está no colo dele; nulo parado.</summary>
    internal static (double X, double Y, double H)? Moving(WorldState world, Npc npc) =>
        ThrownOf(world, npc) is { Landed: false, How: not ThrownHow.Stagger } t ? At(t, world.CurrentDate.TotalMilliseconds) : null;

    /// <summary>O impacto que move esta pessoa: o dela ou, no colo (#201), o de quem a leva.</summary>
    public static ThrownBody? ThrownOf(WorldState world, Npc npc) =>
        npc.Combat?.Thrown ?? (npc.CarriedBy is null ? null : Population.Family.ChildCare.BearerOf(world, npc)?.Combat?.Thrown);

    internal static (double X, double Y, double H) At(ThrownBody t, long now)
    {
        double x = t.FromX, y = t.FromY, h = t.FromCm;
        long start = t.StartMs;
        foreach (var leg in t.Legs)
        {
            if (now >= leg.EndMs)
            {
                (x, y, h, start) = (leg.X, leg.Y, leg.Cm, leg.EndMs);
                continue;
            }
            double k = Math.Clamp((now - start) / (double)Math.Max(1, leg.EndMs - start), 0, 1), s = leg is { Kind: ThrownLegKind.Slide, Wall: false } ? k * (2 - k) : k;
            return ((x + (leg.X - x) * s) / FinePose.PerCell, (y + (leg.Y - y) * s) / FinePose.PerCell, (h + (leg.Cm - h) * k + 4.0 * leg.ApexCm * k * (1 - k)) / 100);
        }
        return (x / FinePose.PerCell, y / FinePose.PerCell, h / 100);
    }

    // --- parar, levantar, acudir ---

    /// <summary>O corpo parou: está onde o trajeto acaba, e o que os choques fizeram vale agora.</summary>
    /// <param name="leaves">Ele sai do mundo neste instante: não há a quem acudir.</param>
    internal static void Land(WorldState world, TickContext ctx, Npc npc, long started, bool leaves = false)
    {
        if (npc.Combat?.Thrown is not { Landed: false, How: not ThrownHow.Stagger } t || t.StartMs != started) return;
        var borne = t is { Harm: > 0, How: >= ThrownHow.Fall } ? BorneBy(world, npc) : []; // antes de parar: em casa a pequena desce do colo
        var left = npc.CurrentLocation;
        if (t.Legs.Count > 0) Put(world, ctx, npc, t.Legs[^1]);
        Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201: a do colo vai junto
        npc.SetCombat(npc.Combat! with { Thrown = t with { Landed = true } });
        Landings.WalkedBy(world, ctx, npc); // quem ele leva nos braços vai junto
        var by = t.By is { } id ? world.FindNpc(new NpcId(id)) : null;
        if (t.How >= ThrownHow.Fall)
        {
            var at = PlayerGround.PoseOf(world, npc);
            ctx.LogEvent(WorldEventKind.BodyThrown, string.Create(CultureInfo.InvariantCulture,
                $"{npc.Id.Value}|{(t.Unseen ? -1 : t.By ?? -1)}|{(t.How == ThrownHow.Throw ? "lancado" : "caido")}|{t.Cause}|{t.Cmps}|{t.Harm}|{at.X}|{at.Y}|{t.Building ?? -1}|{(t.Out ? 1 : 0)}"), ImpactSystem.SystemName);
        }
        if (t.Building is { } wall && world.FindBuilding(new BuildingId(wall)) is { } building)
        {
            double damage = t.Harm * MassKg(world, npc) / 70;
            StructureDamage.Strike(world, ctx, t.Defended ? null : by, building, damage);
        }
        if (t.How >= ThrownHow.Fall)
        {
            LiftedPeople.PutDown(world, npc, ctx); // #1361: quem ele levava nos braços cai deles
            CarLift.Drop(world, ctx, npc); // #1369
        }
        foreach (var other in borne) Wound(world, ctx, other, by, t);
        if (t.Harm > 0 && npc.IsAlive) Wound(world, ctx, npc, by, t);
        if (t is { Harm: > 0, Unseen: true, By: { } hidden, News: { } fact }) SnareNews.Fell(world, ctx, npc, hidden, fact, t.Harm); // #1361: se um dia lhe contarem quem foi
        if (npc.IsAlive && t.Out && !leaves) CallHelp(world, ctx, npc, by, t);
    }

    /// <summary>Quem o joga sai do jogo, ou ele deixa este mundo, com o corpo ainda movido por um impacto: o desfecho que o trajeto já tinha vale agora, inteiro (o lugar, o
    /// dano, a morte e quem responde por ela). Sair não salva ninguém de uma queda, e quem volta não se acha parado no ar. Quem chama confere se ele está vivo.</summary>
    internal static void CutShort(WorldState world, TickContext ctx, Npc npc)
    {
        if (npc.Combat?.Thrown is not { } t) return;
        Land(world, ctx, npc, t.StartMs, leaves: true);
        if (!npc.IsAlive) return;
        var combat = npc.Combat! with { Thrown = null };
        npc.SetCombat(combat.HeldBy == npc.Id.Value ? combat with { HeldUntilMs = 0, HeldBy = 0 } : combat);
    }

    private static void Put(WorldState world, TickContext ctx, Npc npc, ThrownLeg end)
    {
        var cell = new CellCoord((int)Math.Floor(end.X / (double)FinePose.PerCell), (int)Math.Floor(end.Y / (double)FinePose.PerCell));
        if (npc.Interior is { } inside && world.FindBuilding(inside.Building) is { Position: { } origin })
        {
            if (npc.ControllerId is not null) npc.MoveTo(cell, ctx.CurrentTick);
            npc.MoveWithinBuilding(new CellCoord(cell.X - origin.X, cell.Y - origin.Y));
        }
        else npc.MoveTo(cell, ctx.CurrentTick);
        if (npc.Fine is { } pose) npc.SetFine(pose with { X = end.X, Y = end.Y, HeadingX = 0, HeadingY = 0, Run = false, AtMs = world.CurrentDate.TotalMilliseconds });
    }

    /// <summary>O choque tira saúde como qualquer ferimento. O golpe que lançou já é o crime; se o choque mata, ou pega quem só estava no caminho, quem
    /// empurrou responde por isso.</summary>
    private static void Wound(WorldState world, TickContext ctx, Npc npc, Npc? by, ThrownBody t)
    {
        bool lethal = npc.Health - t.Harm <= AliveNpcIndex.EndangeredHealth;
        if (by is not null && !t.Unseen && world.CrimeOn && (lethal || t.Cause is Body or Dropped or HighSpeed.Snared or HighSpeed.Slipped))
        {
            bool snare = t.Cause is HighSpeed.Snared or HighSpeed.Slipped; // #1361: a armadilha é o golpe, e ele sabe de quem
            Violence.Wound(world, ctx, by, npc, snare ? SnareNews.Motive : t.Cause == Vehicle ? Objects.CarCrash.Motive : PowerCombat.Motive, t.Harm, lethal, ctx.OneShot($"impact-wound-{npc.Id.Value}-{t.StartMs}"), t.Defended, victimKnows: snare);
            return;
        }
        if (lethal) NpcDeath.Apply(world, ctx, npc, by is null ? WorldEventKind.Death : WorldEventKind.Homicide, by is null ? DeathOf(t) : "", killer: by?.Id);
        else
        {
            npc.SetHealth(npc.Health - t.Harm);
            PowerCombat.Wounded(world, ctx, npc);
        }
    }

    /// <summary>O nome da morte de quem o próprio impacto matou: bater correndo não é cair.</summary>
    internal static string DeathOf(ThrownBody t) => t.Cause == HighSpeed.Crash ? HighSpeed.Crash : "queda";

    /// <summary>#1361: o vento da corrida em quem vai nos braços de quem corre: fere, e quem o leva responde por isso.</summary>
    internal static void WindBurn(WorldState world, TickContext ctx, Npc npc, Npc by, int harm)
    {
        if (harm <= 0 || !npc.IsAlive) return;
        if (npc.Health - harm <= AliveNpcIndex.EndangeredHealth) NpcDeath.Apply(world, ctx, npc, WorldEventKind.Homicide, "", killer: by.Id);
        else
        {
            npc.SetHealth(npc.Health - harm);
            PowerCombat.Wounded(world, ctx, npc);
        }
    }

    /// <summary>Levantou: decide de novo e, se alguém o derrubou por mal, reage a ele agora.</summary>
    internal static void GetUp(WorldState world, TickContext ctx, Npc npc, long started)
    {
        if (npc.Combat?.Thrown is not { } t || t.StartMs != started) return;
        if (!t.Landed) Land(world, ctx, npc, started);
        if (!npc.IsAlive) return;
        var combat = npc.Combat! with { Thrown = null };
        npc.SetCombat(combat.HeldBy == npc.Id.Value && t.How != ThrownHow.Stagger && combat.HeldUntilMs <= t.UpMs ? combat with { HeldUntilMs = 0, HeldBy = 0 } : combat);
        if (t.How == ThrownHow.Stagger) return;
        PlayerWalk.Steadied(world, ctx, npc);
        if (t.By is not { } id || t.Defended || t.Unseen || world.FindNpc(new NpcId(id)) is not { IsAlive: true } by || !Faces(world, ctx, npc, by)) PlayerCommands.WakeNow(world, npc);
    }

    /// <summary>Quem lhe fez mal está à vista: reage a ele agora, do jeito dele.</summary>
    /// <returns>Se reagiu.</returns>
    internal static bool Faces(WorldState world, TickContext ctx, Npc npc, Npc by)
    {
        if (!world.Players.CombatOn || !world.CrimeOn || !world.FineTime || world.IsHeld(npc.Id) || (npc.ControllerId is not null && !CriticalNeeds.FreeWillOn(world, npc))
            || PlayerCombat.MetersBetween(world, npc, by) > world.Players.SightCells * world.Players.CellM) return false;
        PlayerCombat.React(world, ctx, npc, by, world.CurrentDate.TotalMilliseconds);
        return true;
    }

    /// <summary>Quem está perto, livre e não foi quem fez corre até o desacordado.</summary>
    private static void CallHelp(WorldState world, TickContext ctx, Npc npc, Npc? by, ThrownBody t)
    {
        double most = world.Players.Impact?.HelpMeters ?? 0;
        if (!world.FineTime || most <= 0) return;
        Npc? helper = null;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == npc.Id || other.Id == by?.Id || !PassageWitnesses.Reaches(world, npc, other) || !PassageWitnesses.Unbound(world, other)
                || world.LifeStageRules.LifeStageOf(other.AgeYears(world.CurrentDate)) == LifeStage.Child) continue;
            double meters = PlayerCombat.MetersBetween(world, other, npc);
            if (meters < most || meters == most && helper is not null && other.Id.Value < helper.Id.Value) (helper, most) = (other, meters);
        }
        if (helper is null) return;
        world.ReplaceNpcWakeAtMs(helper.Id.Value, t.UpMs); // vai acudir: não decide outra coisa até ele se levantar
        ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + PassageWitnesses.StrideMs(world), ImpactSystem.SystemName, $"help|{npc.Id.Value}|{t.StartMs}|{helper.Id.Value}");
    }

    /// <summary>Um passo de quem corre para acudir. Chegou: fica ao lado, e o caído volta a si na metade do tempo que faltava.</summary>
    /// <param name="now">O instante do passo: num tick grande cabem vários.</param>
    internal static void Help(WorldState world, TickContext ctx, Npc npc, long started, Npc helper, long now)
    {
        if (npc.Combat?.Thrown is not { } t || t.StartMs != started || !PassageWitnesses.Reaches(world, npc, helper) || !PassageWitnesses.Unbound(world, helper)) return;
        if (!PassageWitnesses.IsBeside(world, npc, helper))
        {
            var run = world.Players.Fast is null ? null : HighSpeed.Rescue(world, helper, npc); // #1361
            if (PassageWitnesses.StepToward(world, ctx, helper, PlayerGround.PoseOf(world, npc)))
            {
                if (run is { } fast) HighSpeed.PayRescue(world, ctx, helper, fast);
                ctx.ScheduleEventAtMs(now + (run?.EachMs ?? PassageWitnesses.StrideMs(world)), ImpactSystem.SystemName, $"help|{npc.Id.Value}|{started}|{helper.Id.Value}");
            }
            else PlayerCommands.WakeNow(world, helper);
            return;
        }
        long up = now + Math.Max(1, (t.UpMs - now) / 2);
        helper.SetBodyTask(new BodyTask(Fainting.AidAction, now, up) { Partner = npc.Id.Value });
        helper.Step(up, 0, now);
        ctx.ScheduleEventAtMs(up, BodyTaskSystem.SystemName, $"{helper.Id.Value}|{now}|fh");
        npc.SetCombat(npc.Combat! with { Thrown = t with { UpMs = up }, HeldUntilMs = up });
        if (npc.ControllerId is null) world.ReplaceNpcWakeAtMs(npc.Id.Value, up);
        ctx.ScheduleEventAtMs(up, ImpactSystem.SystemName, $"up|{npc.Id.Value}|{started}");
        world.AddNpcMemory(npc.Id, Domain.Llm.MemoryCategory.Episodic, $"{helper.Name} acudiu {npc.Name}", 40, ctx.CurrentTick, [helper.Id], PlayerGround.PoseOf(world, npc), Domain.Llm.LlmRules.Default.CanonicalMemoryImportanceThreshold);
    }

    /// <summary>O corpo lançado chegou aonde havia alguém: se ainda está ali, o choque o pega.</summary>
    internal static void Bump(WorldState world, TickContext ctx, Npc other, long started, Npc thrown, double dx, double dy, double newtonSeconds, double shockMps)
    {
        if (thrown.Combat?.Thrown is not { } t || t.StartMs != started || PlayerCombat.MetersBetween(world, other, thrown) > world.Players.StrikeReachM) return;
        Push(world, ctx, other, dx, dy, newtonSeconds, Body, t.By is { } id ? world.FindNpc(new NpcId(id)) : null, t.Defended, shockMps);
    }
}

/// <summary>#1191: o que falta de um impacto (o choque em quem está no caminho, parar, acudir, levantar). Só eventos agendados.</summary>
[LivingCapability("BODY_IMPACT", Events = [WorldEventKind.BodyThrown, WorldEventKind.StreakSeen, WorldEventKind.RunnerSeen, WorldEventKind.SonicBoom, WorldEventKind.SnareSet], Consumers = ["movement.pose", "crime.violence", "works.repair", "player.pose"])]
public sealed class ImpactSystem : ISimulationSystem
{
    public const string SystemName = "Impact";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Yearly;

    public void Tick(WorldState world, TickContext ctx)
    {
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload?.StartsWith(CarLift.BeatEvent, StringComparison.Ordinal) == true) { CarLift.Beat(world, ctx, evt.Payload); return; } // #1369
        if (evt.Payload?.Split('|') is not [var kind, var who, var since, .. var rest] || !long.TryParse(who, out long id) || !long.TryParse(since, out long started)
            || world.FindNpc(new NpcId(id)) is not { IsAlive: true } npc) return;
        if (kind == HighSpeed.TripEvent && rest is [var what]) HighSpeed.OnTrip(world, ctx, npc, started, what); // #1361
        else if (kind == LiftedPeople.BeatEvent) LiftedPeople.Beat(world, ctx, npc, started); // #1361
        else if (kind == LiftedPeople.LapseEvent) LiftedPeople.Lapse(world); // #1361
        else if (kind == HighSpeed.ArmEvent) HighSpeed.ArmStep(world, ctx, npc, started, rest, evt.TargetMs); // #1361
        else if (kind == "land") Impacts.Land(world, ctx, npc, started);
        else if (kind == "up" && npc.Combat?.Thrown is { } t && t.UpMs <= world.CurrentDate.TotalMilliseconds) Impacts.GetUp(world, ctx, npc, started);
        else if (kind == "help" && rest is [var aid] && long.TryParse(aid, out long helperId) && world.FindNpc(new NpcId(helperId)) is { IsAlive: true } helper)
            Impacts.Help(world, ctx, npc, started, helper, evt.TargetMs);
        else if (kind == "bump" && rest is [var by, var dx, var dy, var given, var shock] && long.TryParse(by, out long thrownId) && world.FindNpc(new NpcId(thrownId)) is { } thrown
            && long.TryParse(dx, out long x) && long.TryParse(dy, out long y) && long.TryParse(given, out long force) && long.TryParse(shock, out long cmps))
            Impacts.Bump(world, ctx, npc, started, thrown, x, y, force, cmps / 100.0);
    }
}
