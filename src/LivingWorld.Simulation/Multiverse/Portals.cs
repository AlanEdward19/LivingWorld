using System.Globalization;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Multiverse;

/// <summary>#1453: o portal que se atravessa. Usar o poder abre-o num ponto livre à frente; só viaja quem entra nele com o corpo. Ninguém entrou: ele se
/// fecha sozinho, no prazo que vem da passagem e do domínio do poder, e o que custou está pago. Depois de uma passagem fica só mais um pouco, dos dois
/// lados, e por ele ainda se volta.</summary>
public static class Portals
{
    private const string CloseEvent = "portal", StepEvent = "enter";

    /// <summary>A que distância do corpo ele se abre, em células: perto o bastante para um passo, longe o bastante para não o engolir.</summary>
    private const int Ahead = 3;

    /// <summary>Até 35 graus para cada lado de quem olha, ele está à frente; até 125, ao lado (cossenos).</summary>
    private const double InSight = 0.819, Beside = -0.574;

    /// <summary>De mais longe que isto do corpo (em células) olha-se por cima das casas, e nenhuma tapa o portal.</summary>
    private const double EyeReach = 6;

    /// <summary>Até que altura do chão ele leva: quem passa voando mais alto não o toca.</summary>
    private const double TallM = 2.5;

    /// <summary>A regra do portal de <paramref name="npc"/>; nulo = ele vai sem portal. Para quem joga sempre há um: a passagem que não o declara (um mundo salvo antes de haver portais guarda a regra de então) usa o comum.</summary>
    public static PassagePortal? RuleFor(Npc npc, PassageRules passage) => npc.ControllerId is null ? null : passage.Portal ?? PassageRules.Plain.Portal;

    /// <summary>Há onde abri-lo? Sem uma célula livre em volta, ninguém conseguiria atravessá-lo.</summary>
    internal static bool Fits(WorldState world, Npc npc) => SpotFor(world, npc) != PlayerGround.PoseOf(world, npc);

    internal static PassageRules RulesOf(WorldState world, WorldPortal portal) =>
        portal.Rules ?? Passages.RulesOf(world, portal.Passage) ?? new PassageRules { Id = portal.Passage };

    /// <summary>O portal que <paramref name="npc"/> abriu e ainda não usou.</summary>
    internal static WorldPortal? Waiting(WorldState world, NpcId npc)
    {
        foreach (var portal in world.Multiverse!.Portals ?? [])
            if (portal.Owner == npc && !portal.Used) return portal;
        return null;
    }

    /// <summary>Quanto fica aberto o portal de <paramref name="npc"/>: o que o dado diz, e mais com o domínio do poder que o abre.</summary>
    public static long StaysMs(WorldState world, NpcId npc, PassagePortal portal) =>
        portal.StaysMs + (long)Math.Round(portal.MasteryMs * PowerEnergy.MasteryShare(world.CarrierOf(npc)));

    /// <summary>A história cedeu: o portal está aberto, e o corpo de quem o abriu fica livre para andar até ele. O prazo conta do fim do passo do relógio: no de uma hora, o portal se fecharia antes de alguém o ver.</summary>
    internal static void Open(WorldState world, TickContext ctx, Npc npc, OngoingCrossing crossing, PassagePortal rule)
    {
        var state = world.TouchMultiverse();
        long now = world.CurrentDate.TotalMilliseconds, number = state.TakeCrossingNumber();
        Put(world, ctx, new WorldPortal(number, string.Create(CultureInfo.InvariantCulture, $"{world.Seed:x}-{number}"), npc.Id, crossing.Passage, crossing.Source, SpotFor(world, npc, crossing.Look),
            PlayerGround.FloorOf(npc), now, now + StaysMs(world, npc.Id, rule), crossing.Rolled!.Value, PlayerGround.InsideBuilding(world, npc), crossing.ToMs, crossing.ToSeed,
            crossing.LineName, crossing.Costs, crossing.Spent));
        world.OwnPaceRequested = true;
    }

    /// <summary>#1463: a marca de quem não tem com que voltar se abre para a casa dele. Não custa nada nem falha: é o mesmo caminho por onde veio.</summary>
    internal static void OpenHome(WorldState world, TickContext ctx, Npc npc, ulong home, PassageRules rules)
    {
        long now = world.CurrentDate.TotalMilliseconds, number = world.TouchMultiverse().TakeCrossingNumber();
        Put(world, ctx, new WorldPortal(number, string.Create(CultureInfo.InvariantCulture, $"{world.Seed:x}-{number}"), npc.Id, rules.Id, "", SpotFor(world, npc), PlayerGround.FloorOf(npc),
            now, now + rules.Portal!.StaysMs, new CrossingAttempt(ResolutionResult.Success, null, 0), PlayerGround.InsideBuilding(world, npc), ToSeed: home, Rules: rules));
    }

    private static void Put(WorldState world, TickContext ctx, WorldPortal portal)
    {
        world.TouchMultiverse().Put(portal);
        Log(ctx, WorldEventKind.PortalOpened, portal, portal.ClosesMs.ToString(CultureInfo.InvariantCulture));
        ScheduleClose(ctx, portal);
    }

    /// <summary>Um milésimo depois, como em <see cref="Stepped"/>: numa hora cheia, o que se marca para o próprio instante cai no balde que o relógio já esvaziou, e não acontece nunca.</summary>
    private static void ScheduleClose(TickContext ctx, WorldPortal portal) =>
        ctx.ScheduleEventAtMs(portal.ClosesMs + 1, PassageSystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{CloseEvent}|{portal.Number}"));

    private static void Log(TickContext ctx, WorldEventKind kind, WorldPortal portal, string last) =>
        ctx.LogEvent(kind, string.Create(CultureInfo.InvariantCulture, $"{portal.Owner.Value}|{portal.Passage}|{portal.Cell.X}|{portal.Cell.Y}|{last}"), sourceSystem: Crossing.SourceSystem);

    /// <summary>Um corpo acabou de pôr o pé em <paramref name="cell"/>. Se há um portal ali, ele entra no instante seguinte: o passo em curso acaba antes.</summary>
    internal static void Stepped(WorldState world, TickContext ctx, Npc npc, CellCoord cell)
    {
        if (world.Multiverse is null || npc.ControllerId is null || PowerMobility.HeightM(world, npc) > TallM) return;
        WayHome.Stepped(world, ctx, npc, cell);
        if (world.Multiverse.Portals is not { } portals) return;
        foreach (var portal in portals)
            if (portal.Cell == cell && SamePlace(world, npc, portal))
            {
                ctx.ScheduleEventAtMs(world.CurrentDate.TotalMilliseconds + 1, PassageSystem.SystemName,
                    string.Create(CultureInfo.InvariantCulture, $"{StepEvent}|{portal.Number}|{npc.Id.Value}"));
                return;
            }
    }

    private static bool SamePlace(WorldState world, Npc npc, WorldPortal portal) =>
        PlayerGround.FloorOf(npc) == portal.Floor && PlayerGround.InsideBuilding(world, npc) == portal.Building;

    /// <summary>Verdadeiro se o evento era de um portal.</summary>
    internal static bool Handle(WorldState world, TickContext ctx, string[] parts)
    {
        if (parts[0] is not (CloseEvent or StepEvent)) return false;
        long number = long.Parse(parts[1], CultureInfo.InvariantCulture), now = world.CurrentDate.TotalMilliseconds;
        if (world.Multiverse!.PortalOf(number) is not { } portal) return true;
        if (parts[0] == StepEvent) Enter(world, ctx, portal, new NpcId(long.Parse(parts[2], CultureInfo.InvariantCulture)));
        else if (portal.ClosesMs <= now) Close(world, ctx, portal);
        return true;
    }

    /// <summary>O corpo cruza o portal: daqui em diante é a etapa de passar, como em qualquer passagem.</summary>
    private static void Enter(WorldState world, TickContext ctx, WorldPortal portal, NpcId id)
    {
        var state = world.Multiverse!;
        if (portal.ClosesMs < world.CurrentDate.TotalMilliseconds || state.OngoingOf(id) is not null || state.Requests.Any(r => r.Npc == id)
            || world.FindNpc(id) is not { IsAlive: true, IsAway: false } npc) return;
        Passages.EnterPortal(world, ctx, npc, portal);
        world.TouchMultiverse().Put(portal with { Costs = null, Spent = null, Used = true }); // o preço foi com quem passou primeiro
    }

    private static void Close(WorldState world, TickContext ctx, WorldPortal portal)
    {
        world.TouchMultiverse().Closed(portal.Number);
        Log(ctx, WorldEventKind.PortalClosed, portal, portal.Used ? "used" : "unused");
    }

    /// <summary>Quem entrou nele não pôde partir: ele já não leva a lugar nenhum e se fecha. O preço, quem o devolve é quem recusou.</summary>
    public static void Refuse(WorldState world, TickContext ctx, long? number)
    {
        if (number is { } known && world.Multiverse?.PortalOf(known) is { } portal) Close(world, ctx, portal);
    }

    /// <summary>O lugar aonde ele levava acabou: fecha-se, e quem o abriu sem o usar recebe de volta o que pagou.</summary>
    public static void Unmake(WorldState world, TickContext ctx, WorldPortal portal)
    {
        Close(world, ctx, portal);
        if (!portal.Used && world.FindNpc(portal.Owner) is { IsAlive: true, IsAway: false } npc)
            CrossingRoll.CallOff(world, ctx, npc, new CrossingPrice(portal.Costs ?? [], portal.Spent is { } spent ? new ResourceType(spent) : null), CrossingRefusal.Gone);
    }

    /// <summary>Alguém acabou de sair por ele para o universo <paramref name="toSeed"/>: dá para lá, e só para lá, no pouco que lhe resta. Devolve o outro lado; nulo = já se fechou.</summary>
    internal static PortalEnd? Left(WorldState world, TickContext ctx, long number, ulong toSeed)
    {
        if (world.Multiverse!.PortalOf(number) is not { } portal) return null;
        long now = world.CurrentDate.TotalMilliseconds, closes = Math.Min(portal.ClosesMs, now + (RulesOf(world, portal).Portal ?? PassageRules.Plain.Portal!).AfterMs);
        portal = portal with { ToMs = null, LineName = null, Rolled = portal.Rolled with { ToMs = null }, ToSeed = toSeed == 0 ? portal.ToSeed : toSeed, ClosesMs = closes };
        world.TouchMultiverse().Put(portal);
        ScheduleClose(ctx, portal);
        return new PortalEnd(portal.Link, Math.Max(0, closes - now), world.Seed);
    }

    /// <summary>O outro lado, ao pé de quem acabou de chegar. O prazo conta de quando ele volta a si; quem voltou pelo mesmo reencontra o que deixou.</summary>
    internal static void Land(WorldState world, TickContext ctx, Npc body, CapsulePassage passage)
    {
        if (passage.Portal is not { LeftMs: > 0 } end) return;
        long now = world.CurrentDate.TotalMilliseconds, closes = now + passage.Rules.Arrive.Ms + end.LeftMs;
        foreach (var here in world.Multiverse!.Portals ?? [])
            if (here.Link == end.Link)
            {
                if (closes >= here.ClosesMs) return;
                world.TouchMultiverse().Put(here with { ClosesMs = closes });
                ScheduleClose(ctx, here with { ClosesMs = closes });
                return;
            }
        Put(world, ctx, new WorldPortal(world.TouchMultiverse().TakeCrossingNumber(), end.Link, body.Id, passage.Rules.Id, "", SpotFor(world, body), PlayerGround.FloorOf(body), now, closes,
            new CrossingAttempt(ResolutionResult.Success, null, 0), PlayerGround.InsideBuilding(world, body), ToSeed: end.BackSeed, Used: true, Rules: passage.Rules));
    }

    /// <summary>A célula livre, sem gente nela, a que se chega andando de onde ele está, sem sair do prédio (ou da rua): à frente de quem olha para <paramref name="look"/>; sem lugar ali,
    /// ao lado; só então às costas. O que uma casa tapa a quem olha só serve se nada à frente nem ao lado estiver livre. No mesmo lado, a mais longe até <see cref="Ahead"/> passos. Quem está emparedado o tem em cima de si.</summary>
    internal static CellCoord SpotFor(WorldState world, Npc npc, CellCoord? look = null)
    {
        var from = PlayerGround.PoseOf(world, npc);
        var place = PlayerGround.BuildingIdAt(world, from);
        int floor = PlayerGround.FloorOf(npc);
        var seen = new HashSet<CellCoord> { from };
        var ring = new List<CellCoord> { from };
        var best = from;
        var known = (Side: int.MinValue, Step: 0, Straight: 0d);
        for (int step = 1; step <= Ahead && ring.Count > 0; step++)
        {
            var next = new List<CellCoord>();
            foreach (var cell in ring)
                for (int side = 0; side < 4; side++)
                {
                    var to = new CellCoord(cell.X + (side == 0 ? 1 : side == 1 ? -1 : 0), cell.Y + (side == 2 ? 1 : side == 3 ? -1 : 0));
                    if (!seen.Add(to) || PlayerGround.BuildingIdAt(world, to) != place || PlayerGround.StepRefusal(world, npc, cell, to) is not null) continue;
                    next.Add(to);
                    if (PlayerGround.CrowdAt(world, npc, to, floor, npc.Interior?.Building, out _) != 0) continue;
                    var worth = Worth(to, step);
                    if (worth.CompareTo(known) > 0) (best, known) = (to, worth);
                }
            ring = next;
        }
        return best;

        (int Side, int Step, double Straight) Worth(CellCoord cell, int step)
        {
            double dx = cell.X - from.X, dy = cell.Y - from.Y;
            if (look is not { } way || way is { X: 0, Y: 0 }) return (0, step, Math.Max(Math.Abs(dx), Math.Abs(dy))); // em linha reta antes de em diagonal
            double cos = (dx * way.X + dy * way.Y) / Math.Sqrt((dx * dx + dy * dy) * ((double)way.X * way.X + (double)way.Y * way.Y));
            return ((cos >= InSight ? 2 : cos >= Beside ? 1 : 0) + (cos >= Beside && place is null ? 2 * Shows(way, cell) : 0), step, cos);
        }

        int Shows(CellCoord way, CellCoord cell) // 2 = inteiro, 1 = pelo menos o meio dele, 0 = tapado
        {
            double back = Math.Sqrt((double)way.X * way.X + (double)way.Y * way.Y) / 100;
            if (back > EyeReach) return 2;
            double eyeX = from.X + 0.5 - way.X / 100d, eyeY = from.Y + 0.5 - way.Y / 100d, dx = cell.X + 0.5 - eyeX, dy = cell.Y + 0.5 - eyeY, far = Math.Sqrt(dx * dx + dy * dy);
            var own = PlayerGround.BuildingIdAt(world, CellAt(eyeX, eyeY)); // a câmera encostada numa parede já não é tapada por ela
            return !Free(0) ? 0 : Free(-0.4) && Free(0.4) ? 2 : 1;

            bool Free(double edge)
            {
                for (double at = 0.1; at < far; at += 0.1)
                    if (PlayerGround.BuildingIdAt(world, CellAt(eyeX + (dx * at - dy * edge * at / far) / far, eyeY + (dy * at + dx * edge * at / far) / far)) is { } wall && wall != own) return false;
                return true;
            }
        }

        static CellCoord CellAt(double x, double y) => new((int)Math.Floor(x), (int)Math.Floor(y));
    }
}
