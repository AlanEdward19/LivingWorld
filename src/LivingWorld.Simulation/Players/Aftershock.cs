using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1460: depois do golpe. Quem apanha larga o que fazia e fica abalado: corre, se encolhe, discute ou não tira os olhos de quem bateu, e só volta à vida
/// dele quando passa; machucado ou assustado demais, não volta ao trabalho nesse dia. Quem está perto e vê para, olha, vai para junto de quem apanhou ou foge. Vale
/// para qualquer agressor, jogador ou morador. Só no passo fino, só para quem está na cena: a pessoa abalada acorda de segundo em segundo; ninguém mais paga.</summary>
public static class Aftershock
{
    /// <summary>Até quantos metros a agressão para quem está fazendo outra coisa, e quantos no máximo, os mais próximos.</summary>
    private const double SeeM = 15;
    private const int MostOnlookers = 12;

    /// <summary>De quem está perto demais ainda se foge; longe disto, vigia-se.</summary>
    private const double CloseM = 3;

    private const long BeatMs = 1000, OutOfSightMs = 20_000, CalmMs = 8_000, LookAgainMs = 300_000;
    private const int MostStepsBack = 24;

    /// <summary>A pessoa decide por si o que faz com o golpe: quem o jogador conduz é ele quem decide.</summary>
    internal static bool Applies(WorldState world, Npc npc) => world.FineTime && npc.IsAlive && npc.ControllerId is null;

    /// <summary>O abalo em curso, ou nulo.</summary>
    public static ShakenState? Of(WorldState world, Npc npc) =>
        npc.Combat?.Shaken is { } s && world.CurrentDate.TotalMilliseconds < s.UntilMs ? s : null;

    /// <summary>Apanhou hoje e não volta ao posto.</summary>
    public static bool KeepsFromWork(WorldState world, Npc npc) =>
        npc.Combat?.Shaken is { OffWorkUntilMs: > 0 } s && world.CurrentDate.TotalMilliseconds < s.OffWorkUntilMs;

    /// <summary>Passado o abalo, quem apanhou ou fugiu não volta ao posto enquanto quem bateu está lá ou por perto: confere de novo de tempos em tempos, e no dia seguinte
    /// vai trabalhar. O tapa de uma criança não afasta um adulto.</summary>
    private static bool DreadsThePost(WorldState world, Npc npc, ShakenState s, long now)
    {
        if (!world.FineTime || npc.ControllerId is not null || now >= EndOfDay(world, s.SinceMs) || s.Victim == s.By) return false;
        if (s.Victim is not null && s.How is not (CombatReaction.Flee or CombatReaction.Wary or CombatReaction.Cower)) return false; // viu e não fugiu
        if (npc.Employer is not { } job || world.FindWorkplace(job) is not { } post) return false;
        if (world.FindNpc(new NpcId(s.By)) is not { IsAlive: true, IsAway: false } by || by.City != npc.City || IsChild(world, by) && !IsChild(world, npc)) return false;
        if (post.Building is { } roof && PlayerGround.InsideBuilding(world, by) == roof.Value) return true;
        var (x, y) = PlayerCombat.Where(world, by);
        double dx = x - post.Location.X - 0.5, dy = y - post.Location.Y - 0.5;
        return Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM <= SeeM;
    }

    /// <summary>Largou o posto e não saiu do prédio (correu para um canto, foi acudir): antes de trabalhar, volta andando a um posto livre. Sem isto, os que fugiram para
    /// junto da porta trabalhavam todos ali, uns dentro dos outros. Nulo = já está num posto só dele, ou não há caminho.</summary>
    private static ShakenState? BackToThePost(WorldState world, TickContext ctx, Npc npc, ShakenState s, long now)
    {
        if (!world.FineTime || npc.ControllerId is not null || s.Moves == 1 || npc.Interior is not { Floor.Value: 0 } inside || npc.Employer is not { } job
            || world.FindWorkplace(job) is not { Building: { } roof } post || roof != inside.Building || world.FindBuilding(roof) is not { Position: not null } building) return null;
        if (Careers.CareerRoutine.AtMs(world, npc, world.ActionCatalog, npc.Profession == ProfessionType.None ? null : npc.Profession,
            world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)), now) != ActionType.Work) return null; // acabou o turno: não há posto a que voltar
        var here = PlayerGround.PoseOf(world, npc);
        var stands = Cities.WorkStands.StandsOf(world, building, post);
        var crowd = Cities.BuildingOccupancySystem.CrowdOnGround(world, []);
        crowd[here] = crowd.GetValueOrDefault(here) - 1;
        if (crowd[here] <= 0 && Array.IndexOf(stands, here) >= 0) return null;
        if (Cities.WorkStands.Pick(stands, crowd, 1) is not { } stand || !PassageWitnesses.StepIndoors(world, ctx, npc, stand)) return null;
        long next = now + 2 * PassageWitnesses.StrideMs(world); // anda, não corre
        var how = s.How is CombatReaction.Flee or CombatReaction.Wary or CombatReaction.Cower ? CombatReaction.Wary : CombatReaction.Watch; // quem só olhou não passa a ter medo do posto
        return s with { UntilMs = next, NextMs = next, How = how, Moves = s.Moves > 0 && s.UntilMs == s.NextMs ? s.Moves - 1 : MostStepsBack };
    }

    /// <summary>Dirige, ou vai de carona, agora.</summary>
    internal static bool AtTheWheel(WorldState world, Npc npc) => npc.BodyTask is { } task && HomeHaulTrip.InCar(task) || DailyCar.OnRoad(world, npc);

    /// <summary>O mesmo impulso (revidar, fugir, recuar) conforme quem bateu: na criança comum o adulto não revida nem foge, ralha com ela, a não ser que seja violento;
    /// e quem gosta de falar tira satisfação em vez de só recuar.</summary>
    internal static CombatReaction Suits(WorldState world, Npc victim, Npc aggressor, CombatReaction impulse, long tick)
    {
        if (IsChild(world, victim)) return impulse == CombatReaction.Recoil ? CombatReaction.Flee : impulse;
        bool brat = IsChild(world, aggressor) && world.CarrierOf(aggressor.Id) is null;
        if (brat && (impulse == CombatReaction.Flee
            || impulse == CombatReaction.Retaliate && Violence.Propensity(world, world.CrimeRules!.Violence, victim, tick) < world.Players.Possession.ViolentPropensity)) return CombatReaction.Argue;
        return impulse == CombatReaction.Recoil && victim.Personality.Extroversion >= 40 ? CombatReaction.Argue : impulse;
    }

    /// <summary>Quem apanhou fica abalado, na medida da dor e dos nervos.</summary>
    /// <param name="hurt">O dano, quando quem apanhou foi a criança que ele tem no colo.</param>
    internal static void Begin(WorldState world, TickContext ctx, Npc victim, Npc aggressor, CombatReaction how, long now, int? hurt = null)
    {
        int harm = hurt ?? HarmOf(victim, aggressor);
        double weight = Weight(world, victim, aggressor, harm);
        double stays = 0.5 * (weight - 0.6) + (victim.Health < 60 ? 0.4 : 0) + (how is CombatReaction.Flee or CombatReaction.CallHelp or CombatReaction.Cower ? 0.2 : 0);
        long off = victim.Combat?.Shaken?.OffWorkUntilMs ?? 0;
        if (off < EndOfDay(world, now)) // a espera curta com quem bateu por perto não vale por um dia: o golpe de agora tem o seu sorteio
            off = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"shaken-off-{victim.Id.Value}-{now}")).NextDouble() < Math.Min(0.95, stays) ? EndOfDay(world, now) : 0;
        Put(victim, new ShakenState(now, now + (long)(1000 * (40 + 140 * weight)), aggressor.Id.Value, how)
        {
            Moves = how is CombatReaction.Flee or CombatReaction.CallHelp ? 8 + (int)Math.Round(8 * Math.Min(2, weight)) : 0,
            NextMs = now + PassageWitnesses.StrideMs(world),
            OffWorkUntilMs = off,
        });
    }

    /// <summary>A agressão à vista: quem está acordado, perto e livre larga o que fazia e reage ao que viu.</summary>
    internal static void Seen(WorldState world, TickContext ctx, Npc aggressor, Npc victim, int harm, bool lethal)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        var near = PowerWitness.Watching(world, victim)
            .Where(n => n.Id != aggressor.Id && CanTurn(world, n))
            .Select(n => (Who: n, Meters: PlayerCombat.MetersBetween(world, n, victim)))
            .Where(n => n.Meters <= SeeM).OrderBy(n => n.Meters).ThenBy(n => n.Who.Id.Value).Take(MostOnlookers).ToList();
        foreach (var (who, meters) in near) Witness(world, ctx, who, aggressor, victim, harm, lethal, meters, now);
    }

    private static void Witness(WorldState world, TickContext ctx, Npc who, Npc aggressor, Npc victim, int harm, bool lethal, double meters, long now)
    {
        var before = Of(world, who);
        if (before is { Victim: null }) return; // ele mesmo acabou de apanhar
        bool again = before is not null && before.By == aggressor.Id.Value && before.Victim == victim.Id.Value;
        var p = who.Personality;
        double fear = world.NeedsRules.Psyche.Enabled ? PsycheMechanic.AffectOf(world, who, ctx.CurrentTick).Fear : 0;
        double courage = Math.Clamp(((100 - p.RiskAversion) * 0.6 + p.EmotionalStability * 0.4) / 100.0 - 0.3 * fear, 0, 1);
        double care = PossessionWill.CareFor(world, who, victim) / 100.0;
        double scare = lethal ? 1 : Math.Clamp(0.5 * Weight(world, victim, aggressor, harm), 0.05, 0.8);
        var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"blow-seen-{who.Id.Value}-{aggressor.Id.Value}-{now}"));
        double Noise() => (rng.NextDouble() - 0.5) * 0.1;
        double watch = 0.4 + Noise(), flee = 0.55 * (1 - courage) + 0.4 * scare - 0.4 * care + Noise();
        double aid = IsChild(world, who) ? 0 : 0.6 * care + 0.25 * courage + 0.2 * p.Altruism / 100.0 - 0.25 * scare + Noise();
        var how = aid > watch && aid >= flee ? CombatReaction.Aid : flee > watch ? CombatReaction.Flee : CombatReaction.Watch;
        if (again && before!.How == CombatReaction.Flee) how = CombatReaction.Flee; // quem já corre não volta para olhar
        Impacts.LetGo(world, ctx, who, now);
        Put(who, new ShakenState(now, now + (long)(1000 * (8 + 40 * scare + 30 * care)), aggressor.Id.Value, how)
        {
            Victim = victim.Id.Value,
            Moves = how switch
            {
                CombatReaction.Flee => 6 + (int)Math.Round(10 * scare),
                CombatReaction.Aid => 2 * (int)Math.Ceiling(meters / world.Players.CellM),
                _ => 0,
            },
            NextMs = now + 250 + (long)(rng.NextDouble() * 500), // ninguém vira a cabeça no mesmo instante
            OffWorkUntilMs = lethal ? EndOfDay(world, now) : who.Combat?.Shaken?.OffWorkUntilMs ?? 0, // viu matarem alguém: nesse dia não trabalha
        });
        PlayerCommands.WakeNow(world, who);
        if (again && !lethal) return; // já guardou o que viu
        bool fooled = DoubleLife.Fools(world, who, aggressor); // #1369: viu o mascarado, e não quem ele é
        string by = fooled ? LivingWorld.Simulation.Emergencies.Scenes.Called(world, aggressor) : aggressor.Name;
        if (world.NeedsRules.Psyche.Enabled)
            PsycheMechanic.Experience(world, who, LifeEventKind.SawViolence, fooled ? -1 : aggressor.Id.Value, ctx.CurrentTick, 1,
                new LifeEventImpact((int)Math.Round(20 + 60 * scare), Grief: 0.3 * care * scare, Fear: 0.7 * scare * (1 - 0.5 * courage), Anger: 0.6 * care));
        string saw = lethal ? $"{who.Name} viu {by} matar {victim.Name}"
            : IsChild(world, aggressor) ? $"{who.Name} viu {by} bater em {victim.Name}"
            : $"{who.Name} viu {by} agredir {victim.Name}";
        world.AddNpcMemory(who.Id, MemoryCategory.Episodic, saw, lethal ? 85 : 35 + (int)Math.Round(40 * scare), ctx.CurrentTick,
            fooled ? [victim.Id] : [aggressor.Id, victim.Id], PlayerGround.PoseOf(world, victim), LlmRules.Default.CanonicalMemoryImportanceThreshold,
            scare >= 0.3 ? KnowledgeKind.Danger : KnowledgeKind.None, fooled ? null : aggressor.Id);
        if (fooled || !lethal && care < 0.3) return; // de estranhos, fica a lembrança; por quem se gosta, muda o que se sente por quem bateu
        var bond = world.GetOrCreateRelationship(new RelationshipKey(who.Id, aggressor.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Betrayal, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
    }

    /// <summary>O despertar de quem está abalado: mais um passo, ou mais um instante de olho em quem bateu.</summary>
    /// <returns>Falso quando passou: ele decide de novo, neste mesmo despertar.</returns>
    internal static bool Holds(WorldState world, TickContext ctx, Npc npc, long now)
    {
        ShakenState? s = npc.Combat!.Shaken!;
        if (!world.FineTime || npc.ControllerId is not null || now >= s.UntilMs || !npc.IsAlive)
        {
            if (!npc.IsAlive || s.OffWorkUntilMs > now) return false;
            if (DreadsThePost(world, npc, s, now)) s = s with { OffWorkUntilMs = now + LookAgainMs };
            else if (BackToThePost(world, ctx, npc, s, now) is { } walking)
            {
                Put(npc, walking);
                world.ReplaceNpcWakeAtMs(npc.Id.Value, walking.UntilMs);
                return true;
            }
            else s = null;
            Put(npc, s);
            return false;
        }
        if (AtTheWheel(world, npc) || npc.CarriedBy is not null) return false;
        if (PowerMobility.DownAtMs(world, npc) is var down && down > now) // ainda cai: só anda quando chega ao chão
        {
            if (s.NextMs < down) Put(npc, s with { NextMs = down });
            world.ReplaceNpcWakeAtMs(npc.Id.Value, Math.Min(s.UntilMs, down));
            return true;
        }
        if (s.Victim == s.By) return BesideTheDead(world, ctx, npc, s, now);
        var by = world.FindNpc(new NpcId(s.By)) is { IsAlive: true, IsAway: false } alive ? alive : null;
        bool inView = by is not null && PowerWitness.InView(world, npc, by);
        if (now >= s.NextMs)
        {
            if (s.Moves > 0) s = Moved(world, ctx, npc, by, s) with { NextMs = now + PassageWitnesses.StrideMs(world) };
            else
            {
                if (!inView && now - s.SinceMs > OutOfSightMs) s = s with { UntilMs = Math.Min(s.UntilMs, now + CalmMs) }; // foi embora: passa logo
                if (now >= npc.Combat.ReactionUntilMs) s = Settled(world, npc, by, s, inView);
                s = s with { NextMs = now + BeatMs };
            }
            Put(npc, s);
        }
        if (!npc.IsAlive) return true;
        long next = Math.Min(s.UntilMs, Math.Max(s.NextMs, now + 1));
        if (npc.Combat.RetaliateAtMs is > 0 and var blow) next = Math.Min(next, Math.Max(blow, now + 1)); // o revide tem hora
        world.ReplaceNpcWakeAtMs(npc.Id.Value, next);
        return true;
    }

    // ------------------------------------------------------------------------------------------------ quem acha o corpo (#1461)

    /// <summary>Quem está acordado, livre e à vista do corpo, e ainda não o tinha visto: os que gostavam dele vão até lá e choram; um chama os outros; a criança e o
    /// medroso fogem; os demais param e olham. Devolve os ids.</summary>
    internal static List<long> Found(WorldState world, TickContext ctx, Npc dead, LyingBody body, long now)
    {
        var at = LyingBodies.CellOf(body);
        long? roof = LyingBodies.InsideOf(world, body)?.Building.Value;
        var near = PowerWitness.Around(world, at, (int)Math.Ceiling(SeeM / world.Players.CellM)).DistinctBy(n => n.Id.Value)
            .Where(n => n.IsAlive && body.Taker != n.Id.Value && body.Seen?.Contains(n.Id.Value) != true && PassageWitnesses.RoofOf(world, n) == roof && CanTurn(world, n))
            .Select(n => (Who: n, Meters: MetersTo(world, n, body))).Where(n => n.Meters <= SeeM)
            .OrderBy(n => n.Meters).ThenBy(n => n.Who.Id.Value).Take(MostOnlookers).ToList();
        var found = new List<long>(near.Count);
        bool called = body.Called;
        foreach (var (who, meters) in near)
        {
            double care = PossessionWill.CareFor(world, who, dead) / 100.0;
            var before = Of(world, who);
            if (before is not null && (before.Victim != dead.Id.Value || care < DearCare)) continue; // ainda abalado com outra coisa, ou viu matarem um estranho
            found.Add(who.Id.Value);
            var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"body-found-{who.Id.Value}-{dead.Id.Value}"));
            var p = who.Personality;
            bool faint = p.RiskAversion * 0.6 + (100 - p.EmotionalStability) * 0.4 + 20 * (rng.NextDouble() - 0.5) > 65;
            var how = care >= DearCare ? CombatReaction.Mourn : IsChild(world, who) || faint ? CombatReaction.Flee : !called ? CombatReaction.CallHelp : CombatReaction.Watch;
            called |= how == CombatReaction.CallHelp;
            long lasts = how switch
            {
                CombatReaction.Mourn => 180_000 + (long)(420_000 * care),
                CombatReaction.Flee => 30_000,
                _ => 25_000 + (long)(50_000 * rng.NextDouble()),
            };
            Impacts.LetGo(world, ctx, who, now);
            Put(who, new ShakenState(now, now + lasts, dead.Id.Value, how)
            {
                Victim = dead.Id.Value,
                Moves = how == CombatReaction.Mourn ? 2 * (int)Math.Ceiling(meters / world.Players.CellM) : how == CombatReaction.Flee ? 12 : 0,
                NextMs = now + 250 + (long)(rng.NextDouble() * 750),
                OffWorkUntilMs = how == CombatReaction.Mourn ? EndOfDay(world, now) : who.Combat?.Shaken?.OffWorkUntilMs ?? 0,
            });
            PlayerCommands.WakeNow(world, who);
            if (world.NeedsRules.Psyche.Enabled && how != CombatReaction.Mourn) // o luto de quem o amava vem com a notícia
                PsycheMechanic.Experience(world, who, LifeEventKind.SawDeath, dead.Id.Value, ctx.CurrentTick, 1, new LifeEventImpact(35, Grief: 0.1 + 0.2 * care, Fear: how == CombatReaction.Flee ? 0.4 : 0.15));
            DeathNews.HeardOf(world, ctx, dead.Id.Value, who, -1);
            world.AddNpcMemory(who.Id, MemoryCategory.Episodic, $"{who.Name} encontrou o corpo de {dead.Name}", care >= DearCare ? 90 : 55, ctx.CurrentTick,
                [dead.Id], at, LlmRules.Default.CanonicalMemoryImportanceThreshold);
        }
        return found;
    }

    /// <summary>A partir de quanto querer bem a pessoa ajoelha e chora.</summary>
    private const double DearCare = 0.35;

    private static double MetersTo(WorldState world, Npc npc, LyingBody body)
    {
        var (x, y) = PlayerCombat.Where(world, npc);
        double dx = x - body.X / 1000.0, dy = y - body.Y / 1000.0;
        return Math.Sqrt(dx * dx + dy * dy) * world.Players.CellM;
    }

    private static bool BesideTheDead(WorldState world, TickContext ctx, Npc npc, ShakenState s, long now)
    {
        if (now >= s.NextMs)
        {
            var body = world.LyingDead?.FirstOrDefault(b => b.NpcId == s.Victim);
            if (body is null) s = s with { Moves = 0, UntilMs = Math.Min(s.UntilMs, now + CalmMs) }; // já o levaram
            else if (s.Moves > 0)
            {
                var from = PlayerGround.PoseOf(world, npc);
                var at = LyingBodies.CellOf(body);
                if (s.How == CombatReaction.Flee) { if (world.FindNpc(new NpcId(s.By)) is { } dead) PlayerCombat.StepAway(world, ctx, npc, dead, 1); }
                else if (Math.Abs(from.X - at.X) > 1 || Math.Abs(from.Y - at.Y) > 1)
                {
                    if (PlayerGround.InsideBuilding(world, npc) is not null) PassageWitnesses.StepIndoors(world, ctx, npc, at);
                    else PassageWitnesses.StepToward(world, ctx, npc, at);
                }
                s = s with { Moves = PlayerGround.PoseOf(world, npc) == from ? 0 : s.Moves - 1 };
                if (s is { Moves: 0, How: CombatReaction.Flee }) s = s with { How = CombatReaction.Watch };
            }
            s = s with { NextMs = now + (s.Moves > 0 ? PassageWitnesses.StrideMs(world) : 5 * BeatMs) };
            Put(npc, s);
        }
        if (npc.IsAlive) world.ReplaceNpcWakeAtMs(npc.Id.Value, Math.Min(s.UntilMs, Math.Max(s.NextMs, now + 1)));
        return true;
    }

    private static ShakenState Moved(WorldState world, TickContext ctx, Npc npc, Npc? by, ShakenState s)
    {
        var from = PlayerGround.PoseOf(world, npc);
        if (s.How == CombatReaction.Aid)
        {
            if (s.Victim is not { } hurt || world.FindNpc(new NpcId(hurt)) is not { } victim || !victim.IsAlive || !PassageWitnesses.Reaches(world, victim, npc)) return s with { How = CombatReaction.Watch, Moves = 0 };
            if (PassageWitnesses.IsBeside(world, victim, npc)) return Comforted(world, ctx, npc, victim, s);
            bool walked = PlayerGround.InsideBuilding(world, npc) is not null ? PassageWitnesses.StepIndoors(world, ctx, npc, PlayerGround.PoseOf(world, victim))
                : PassageWitnesses.StepToward(world, ctx, npc, PlayerGround.PoseOf(world, victim));
            return s with { Moves = walked ? s.Moves - 1 : 0, How = walked ? s.How : CombatReaction.Watch };
        }
        if (by is null) return s with { Moves = 0, How = CombatReaction.Wary };
        // sob o mesmo teto a saída é a porta; se o caminho dela passa por quem bateu, para longe dele
        if (PlayerGround.InsideBuilding(world, npc) is { } roof && PlayerGround.FloorOf(npc) == 0 && world.FindBuilding(new BuildingId(roof)) is { } building
            && PlayerGround.DoorOf(building) is { } way && Nearer(from, PlayerGround.PoseOf(world, by), way.Door)) PassageWitnesses.StepToward(world, ctx, npc, way.Doorstep);
        else PlayerCombat.StepAway(world, ctx, npc, by, 1);
        return PlayerGround.PoseOf(world, npc) != from ? s with { Moves = s.Moves - 1 }
            : s with { Moves = 0, How = PlayerCombat.MetersBetween(world, npc, by) <= CloseM ? CombatReaction.Cower : CombatReaction.Wary };
    }

    private static bool Nearer(CellCoord mine, CellCoord his, CellCoord door)
    {
        static long Sq(CellCoord a, CellCoord b) => (long)(a.X - b.X) * (a.X - b.X) + (long)(a.Y - b.Y) * (a.Y - b.Y);
        return Sq(mine, door) <= Sq(his, door);
    }

    /// <summary>Chegou a quem apanhou: ampara, e os dois guardam isso.</summary>
    private static ShakenState Comforted(WorldState world, TickContext ctx, Npc npc, Npc victim, ShakenState s)
    {
        var bond = world.GetOrCreateRelationship(new RelationshipKey(victim.Id, npc.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
        world.AddNpcMemory(victim.Id, MemoryCategory.Episodic, $"{npc.Name} acudiu {victim.Name}", 40, ctx.CurrentTick, [npc.Id], PlayerGround.PoseOf(world, victim), LlmRules.Default.CanonicalMemoryImportanceThreshold);
        return s with { Moves = 0 };
    }

    /// <summary>Passada a primeira reação: com quem bateu ali do lado, quem se encolheu segue encolhido e quem discute segue discutindo; os outros o vigiam.</summary>
    private static ShakenState Settled(WorldState world, Npc npc, Npc? by, ShakenState s, bool inView)
    {
        if (s.How is CombatReaction.Watch or CombatReaction.Aid or CombatReaction.Wary) return s;
        bool close = inView && PlayerCombat.MetersBetween(world, npc, by!) <= CloseM;
        return close && s.How is CombatReaction.Cower or CombatReaction.Argue && close ? s : s with { How = CombatReaction.Wary };
    }

    /// <summary>O tamanho do golpe para quem o levou: 1 é o de uma briga comum em gente comum. O de uma criança assusta metade.</summary>
    private static double Weight(WorldState world, Npc victim, Npc aggressor, int harm) =>
        Math.Clamp(harm / Math.Max(1.0, world.CrimeRules!.Violence.HarmMean) * (1.5 - victim.Personality.EmotionalStability / 100.0)
            * (IsChild(world, aggressor) && !IsChild(world, victim) ? 0.5 : 1), 0.1, 3);

    /// <summary>Pode largar o que faz para olhar: acordado, neste mapa, sem ninguém a segurá-lo nem compromisso que o prenda.</summary>
    private static bool CanTurn(WorldState world, Npc npc) =>
        npc.ControllerId is null && npc.ControlledAction is null && npc.CurrentAction != ActionType.Sleep && Impacts.CanBeMoved(world, npc)
        && npc.BodyTask is null or { Auto: true } or { Action: SocialInteractions.Action } && !Impacts.Down(world, npc) && npc.Combat is not { RetaliateAtMs: > 0 }
        && PowerMobility.AirOf(world, npc) is null && !PowerCombat.IsHeld(world, npc) && npc.CarriedBy is null && !Visits.Holds(world, npc) && !HomeHaulTrip.Holds(world, npc)
        && !Fire.Fires.Holds(npc) && !(world.Crime is { AnyHeld: true } crime && crime.Holds(npc.Id.Value)) && !(world.Multiverse?.Ongoing is not null && Passages.Holds(world, npc.Id))
        && !Burials.Serves(world, npc.Id.Value) && !CannotRun(world, npc);

    /// <summary>Não sai dali por si: está no colo de alguém, ainda não anda, está de cama, ou preso (na cela ou num cativeiro; o fogo o solta).</summary>
    internal static bool CannotRun(WorldState world, Npc npc) =>
        npc.CarriedBy is not null || world.IsHeld(npc.Id) && !Fire.FireRescue.Opened(world, npc.Id) || npc.AgeYears(world.CurrentDate) < (Population.Family.ChildCare.RulesOf(world)?.WalksFromAgeYears ?? 1) || Health.SickBehavior.IsBedridden(world, npc.Id);

    /// <summary>Apanhou e não pode correr: encolhe-se onde está; quem o tem no colo reage por ele e foge com ele.</summary>
    internal static CombatReaction Endure(WorldState world, TickContext ctx, Npc victim, Npc aggressor, long now)
    {
        victim.SetCombat((victim.Combat ?? new CombatState()) with { Reaction = CombatReaction.Cower, ReactionUntilMs = now + 3000 });
        if (victim.CarriedBy is { } id && id != aggressor.Id.Value && world.FindNpc(new NpcId(id)) is { } holder && Applies(world, holder))
            PlayerCombat.React(world, ctx, holder, aggressor, now, answers: false, hurt: HarmOf(victim, aggressor));
        return CombatReaction.Cower;
    }

    private static int HarmOf(Npc victim, Npc aggressor) =>
        victim.Combat is { LastIncoming: CombatOutcome.Hit or CombatOutcome.Blocked } c && c.LastIncomingBy == aggressor.Id.Value ? c.LastIncomingDamage : 0;

    /// <summary>Pode cuidar deste morto: não está abalado com outra coisa. Quem chora ou olha por ele pode; quem fugiu dele, não.</summary>
    internal static bool MayServe(WorldState world, Npc npc, long dead) =>
        Of(world, npc) is not { } s || s.By == dead && s.Victim == dead && s.How != CombatReaction.Flee;

    /// <summary>Levanta-se para cuidar do morto: o abalo acabou, mas não volta ao trabalho hoje se não voltaria.</summary>
    internal static void Calm(WorldState world, Npc npc)
    {
        if (Of(world, npc) is { } s) Put(npc, s with { UntilMs = world.CurrentDate.TotalMilliseconds });
    }

    // ------------------------------------------------------------------------------------------------ quem matou (#1461)

    /// <summary>Quem já sabe do corpo desde que ele caiu, em ordem de id: o morador que o matou e os estranhos que viram. Quem gostava dele ainda vai até lá.</summary>
    internal static List<long> Saw(WorldState world, Npc dead, Npc? killer)
    {
        var saw = new List<long>();
        if (killer is { ControllerId: null, IsAlive: true }) saw.Add(killer.Id.Value);
        if (killer is null) return saw;
        foreach (var n in PowerWitness.Around(world, PlayerGround.PoseOf(world, dead), (int)Math.Ceiling(SeeM / world.Players.CellM)))
            if (Of(world, n) is { } s && s.Victim == dead.Id.Value && s.By == killer.Id.Value && PossessionWill.CareFor(world, n, dead) / 100.0 < DearCare && !saw.Contains(n.Id.Value)) saw.Add(n.Id.Value);
        saw.Sort();
        return saw;
    }

    /// <summary>O morador que matou: cai em si e chama alguém, se lhe pesa; senão foge dali e some da vista. Nesse dia não volta ao trabalho.</summary>
    internal static void Killed(WorldState world, TickContext ctx, Npc dead, Npc killer)
    {
        if (!Applies(world, killer) || killer.Id == dead.Id || !CanTurn(world, killer)) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var p = killer.Personality;
        var rng = ctx.OneShot(string.Create(CultureInfo.InvariantCulture, $"killed-{killer.Id.Value}-{dead.Id.Value}"));
        double regret = 0.5 * PossessionWill.CareFor(world, killer, dead) / 100.0 + 0.5 * p.Altruism / 100.0 + 0.2 * p.EmotionalStability / 100.0 + 0.1 * (rng.NextDouble() - 0.5);
        var how = regret > 0.6 ? CombatReaction.CallHelp : CombatReaction.Flee;
        Impacts.LetGo(world, ctx, killer, now);
        Put(killer, new ShakenState(now, now + 40_000 + (long)(30_000 * rng.NextDouble()), dead.Id.Value, how)
        {
            Victim = dead.Id.Value,
            Moves = how == CombatReaction.Flee ? 16 : 0,
            NextMs = now + PassageWitnesses.StrideMs(world),
            OffWorkUntilMs = EndOfDay(world, now),
        });
        PlayerCommands.WakeNow(world, killer);
    }

    private static bool IsChild(WorldState world, Npc npc) => world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child;

    private static long EndOfDay(WorldState world, long now)
    {
        long day = world.Calendar.HoursPerDay * WorldMillis.PerHour;
        return (now / day + 1) * day;
    }

    private static void Put(Npc npc, ShakenState? state) => npc.SetCombat((npc.Combat ?? new CombatState()) with { Shaken = state });
}
