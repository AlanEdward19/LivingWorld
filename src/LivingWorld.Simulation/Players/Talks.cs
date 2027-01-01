using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Players;

/// <summary>#1450: a conversa do corpo como o cliente a lê: com quem, se os dois estão longe demais (acaba já), e, quando acaba, como acabou.</summary>
public sealed record TalkView(long With, bool Ended,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Words = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] bool? Apart = null);

/// <summary>#1450: quem conversa com quem, no estado do mundo. Afastar-se encerra: a distância e o tempo são um dado só (<see cref="LeaveRules"/>), o mesmo para
/// morador e jogador. Porta, veículo, voo e velocidade são só distância; desmaio, sono e morte encerram na hora. Quem o jogador deixa falando sozinho reage
/// conforme o temperamento e a relação; quem ninguém conduz se despede ao ir. Sem conversa em curso, custo zero: o evento só existe durante ela.</summary>
public static class Talks
{
    public const string EventKind = "tk", GoodbyeVerb = "bye";

    private const long CheckMs = 1000, NoticeMs = 60_000;
    private const double FarTimes = 3; // três vezes a distância já é ter ido, sem esperar

    public static LeaveRules RulesOf(WorldState world) => SocialInteractions.CatalogOf(world)?.Rules.Leave ?? LeaveRules.Default;

    /// <summary>Com quem <paramref name="npc"/> conversa agora; nulo se com ninguém. Só vale enquanto os dois a têm.</summary>
    public static Npc? PartnerOf(WorldState world, Npc npc) =>
        npc.Talk is { EndedMs: null } talk && world.FindNpc(new NpcId(talk.With)) is { IsAlive: true } other
        && other.Talk is { EndedMs: null } back && back.With == npc.Id.Value && back.SinceMs == talk.SinceMs ? other : null;

    /// <summary>Os dois estão perto o bastante para conversar: mesma cidade, andar e prédio (ou os dois fora, ou um na soleira ao lado do outro), na mesma altura, até
    /// a distância da regra. Quem está na barraca da feira está nela (#868).</summary>
    public static bool Together(WorldState world, Npc a, Npc b) =>
        a.City == b.City && PlayerGround.SameLevel(a, b) && HandReach.Level(world, a, b)
        && Meters(world, a, b) <= RulesOf(world).DistanceM
        && (Inside(world, a) == Inside(world, b) || Beside(world, a, b));

    /// <summary>Ao alcance da mão, como na oferta de conversar: a porta entre os dois não os separa.</summary>
    private static bool Beside(WorldState world, Npc a, Npc b)
    {
        CellCoord p = PlayerGround.PoseOf(world, a), q = PlayerGround.PoseOf(world, b);
        return Math.Max(Math.Abs(p.X - q.X), Math.Abs(p.Y - q.Y)) <= 1 && HandReach.Touches(world, a, b);
    }

    private static long? Inside(WorldState world, Npc npc) => FairGround.StallOf(world, npc) is null ? PlayerGround.InsideBuilding(world, npc) : null;

    /// <summary>A distância entre os dois; com alguém na barraca, pela célula dela: o corpo de quem foi à feira segue guardado onde a ida começou.</summary>
    private static double Meters(WorldState world, Npc a, Npc b)
    {
        if (FairGround.StallOf(world, a) is null && FairGround.StallOf(world, b) is null) return PlayerCombat.MetersBetween(world, a, b);
        var (ax, ay) = Spot(world, a);
        var (bx, by) = Spot(world, b);
        double dx = ax - bx, dy = ay - by;
        return Math.Sqrt(dx * dx + dy * dy) / FinePose.PerCell * world.Players.CellM;
    }

    /// <summary>Até quando quem conversa fica ali (ms); nulo se a conversa não o segura: já não conversa, a paciência acabou, uma necessidade é urgente, vai no colo, ou
    /// o jogador deu outra ordem ao corpo.</summary>
    internal static long? StaysUntil(WorldState world, Npc npc, long nowMs)
    {
        if (npc.Talk is not { EndedMs: null } talk || !world.FineTime || npc.CarriedBy is not null || PartnerOf(world, npc) is null || npc.CurrentAction == ActionType.Sleep) return null;
        if (npc.ControllerId is not null && npc.ControlledAction is not (null or ActionType.Idle)) return null;
        long until = talk.SinceMs + RulesOf(world).StayMin * 60_000L;
        return until <= nowMs || npc.HasUrgentNeed(world.NeedsRules, world.CurrentDate.TotalHours) ? null : until;
    }

    /// <summary>A ação que se vê de fora: «Conversando» só com alguém ali. A decisão de conversar dura a hora; o outro pode ter ido embora antes.</summary>
    public static ActionType? ShownAction(WorldState world, Npc npc)
    {
        if (npc.CurrentAction is not (null or ActionType.Idle or ActionType.Socialize)) return npc.CurrentAction;
        if (npc.Talk is not null && PartnerOf(world, npc) is not null) return ActionType.Socialize;
        if (npc.CurrentAction != ActionType.Socialize || npc.BodyTask is { Action: SocialInteractions.Action }) return npc.CurrentAction;
        return LivingWorld.Simulation.Cities.Queries.NpcInspectionQuery.TalkPartnerOf(npc) is { } id && world.FindNpc(id) is { IsAlive: true } other
            && other.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && Together(world, npc, other) ? ActionType.Socialize : ActionType.Idle;
    }

    /// <summary>A conversa como a tela a mostra; a que acabou fica à vista por um instante, com as palavras do fim.</summary>
    public static TalkView? ViewOf(WorldState world, Npc npc) => npc.Talk switch
    {
        null => null,
        { EndedMs: { } end } over => world.CurrentDate.TotalMilliseconds - end <= NoticeMs ? new TalkView(over.With, true, over.Words) : null,
        { } on when PartnerOf(world, npc) is { } other => new TalkView(on.With, false, null, Together(world, npc, other) ? null : true),
        { } gone => new TalkView(gone.With, true),
    };

    /// <summary>Começa a conversa. <paramref name="fresh"/>: os dois ainda não tinham se falado nesta hora, e uma fala gentil ainda rende apreço.</summary>
    internal static void Begin(WorldState world, TickContext ctx, Npc npc, Npc other, bool fresh = false)
    {
        Drop(world, npc);
        Drop(world, other);
        long now = world.CurrentDate.TotalMilliseconds;
        var (x, y) = Spot(world, npc);
        npc.SetTalk(new TalkState(other.Id.Value, now, x, y) { Fresh = fresh });
        (x, y) = Spot(world, other);
        other.SetTalk(new TalkState(npc.Id.Value, now, x, y));
        Next(world, ctx, npc, now, now);
    }

    /// <summary>A despedida (a fala do fim ou a janela fechada): acaba sem mágoa.</summary>
    internal static bool Goodbye(WorldState world, Npc npc, long with)
    {
        if (npc.Talk is not { EndedMs: null } talk || talk.With != with) return false;
        End(world, npc, null);
        return true;
    }

    /// <summary>Acaba sem despedida nem mágoa (outra conversa começou, o corpo trocou de mãos, o jogo foi reaberto).</summary>
    internal static void Drop(WorldState world, Npc npc)
    {
        if (npc.Talk is { EndedMs: null }) End(world, npc, null);
    }

    /// <summary>O evento da conversa, no corpo de quem a puxou.</summary>
    internal static void Step(WorldState world, TickContext ctx, Npc npc, long sinceMs)
    {
        if (npc.Talk is not { EndedMs: null } talk || talk.SinceMs != sinceMs) return;
        long now = world.CurrentDate.TotalMilliseconds;
        if (npc.ControllerId is null || PartnerOf(world, npc) is not { } other || Unable(world, npc)) { End(world, npc, null); return; }
        if (FairGround.OutOfSight(world, other)) { End(world, npc, $"{PossessorLore.NameFor(world, npc, other)} teve de ir"); return; } // o turno, a loja, o médico
        if (Unable(world, other)) { End(world, npc, $"{PossessorLore.NameFor(world, npc, other)} não pode mais conversar"); return; }
        if (Together(world, npc, other))
        {
            if (talk.ApartMs is not null) npc.SetTalk(talk with { ApartMs = null });
            Next(world, ctx, npc, sinceMs, now);
            return;
        }

        var rules = RulesOf(world);
        long since = talk.ApartMs ?? now;
        if (now - since < rules.Seconds * 1000L && npc.City == other.City && Meters(world, npc, other) < rules.DistanceM * FarTimes)
        {
            if (talk.ApartMs is null) npc.SetTalk(talk with { ApartMs = now });
            Next(world, ctx, npc, sinceMs, now);
            return;
        }

        bool mine = Moved(world, npc, talk) >= Moved(world, other, other.Talk!);
        var (leaver, left) = mine ? (npc, other) : (other, npc);
        string? felt = leaver.ControllerId is null ? null : SocialInteractions.LeftAlone(world, leaver, left, 1.0);
        End(world, npc, mine ? felt ?? "Você se afastou" : $"{PossessorLore.NameFor(world, npc, other)} teve de ir");
    }

    private static void Next(WorldState world, TickContext ctx, Npc npc, long sinceMs, long now) =>
        ctx.ScheduleEventAtMs(now + Math.Max(CheckMs, world.TickDeltaMs), BodyTaskSystem.SystemName, $"{npc.Id.Value}|{sinceMs}|{EventKind}");

    private static bool Unable(WorldState world, Npc npc) =>
        Fainting.Down(npc) || npc.CurrentAction == ActionType.Sleep || world.Careers is not null && FairGround.OutOfSight(world, npc);

    private static void End(WorldState world, Npc npc, string? words)
    {
        var talk = npc.Talk!;
        long now = world.CurrentDate.TotalMilliseconds;
        npc.SetTalk(talk with { ApartMs = null, EndedMs = now, Words = words });
        Free(world, npc);
        if (world.FindNpc(new NpcId(talk.With)) is not { Talk: { EndedMs: null } back } other || back.With != npc.Id.Value) return;
        other.SetTalk(null);
        Free(world, other);
    }

    /// <summary>Quem só conversava escolhe já o que fazer, em vez de ficar «Conversando» até a próxima hora.</summary>
    private static void Free(WorldState world, Npc npc)
    {
        if (npc.IsAlive && npc.ControllerId is null && npc.CurrentAction == ActionType.Socialize) PlayerCommands.WakeNow(world, npc);
    }

    private static double Moved(WorldState world, Npc npc, TalkState from)
    {
        var (x, y) = Spot(world, npc);
        double dx = x - from.X, dy = y - from.Y;
        return dx * dx + dy * dy;
    }

    private static (long X, long Y) Spot(WorldState world, Npc npc)
    {
        var cell = FairGround.StallOf(world, npc)?.Cell ?? PlayerGround.PoseOf(world, npc);
        return npc.Fine is { } f && npc.ControllerId is not null && f.X / FinePose.PerCell == cell.X && f.Y / FinePose.PerCell == cell.Y
            ? (f.X, f.Y) : (cell.X * FinePose.PerCell + 500L, cell.Y * FinePose.PerCell + 500L);
    }
}
