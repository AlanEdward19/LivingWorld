using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Llm;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Railways;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergencies;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Railways;

/// <summary>#1505: a viagem de cada um. Quem joga marca o lugar na beira, sobe quando o trem sai, paga e vai com ele; o morador em dia livre vai a pé à parada, viaja, vê o parente ou compra na
/// loja e volta. Quem perde a hora, o dinheiro ou a liberdade no caminho perde o trem.</summary>
internal static class RailTrips
{
    internal const string Verb = "rail", Action = "railway";
    private const long PlayerStepMs = 500, FolkStepMs = 1000;
    private const int KinNearCells = 3;

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<RailLine, RailTimes> Tables = new();

    internal static RailTimes TimesOf(RailLine line) => Tables.GetValue(line, static l => new RailTimes(l, WorldScale.CellMeters));

    internal static bool Holds(Npc npc) => npc.BodyTask is { Action: Action };

    private static CellCoord At(RailLine line, int stop) => new(line.Stops[stop].At[0], line.Stops[stop].At[1]);

    private static bool Near(CellCoord a, CellCoord b, int cells) => Math.Abs(a.X - b.X) <= cells && Math.Abs(a.Y - b.Y) <= cells;

    /// <summary>A linha e o lugar de quem está a bordo agora; nulo para todos os outros.</summary>
    internal static (RailLine Line, RailSeat Seat)? Aboard(WorldState world, NpcId id) =>
        world.Railways is { Seats.Count: > 0 } book && book.Of(id.Value) is { Phase: RailSeat.Ride } seat && world.RailRules!.Lines.FirstOrDefault(l => l.Id == seat.Line) is { } line ? (line, seat) : null;

    /// <summary>Embaixo e ao lado do trilho não há árvore: a copa entraria no viaduto e na plataforma.</summary>
    internal static void AddClearings(WorldState world, List<PlayerNature.ClearZone> zones)
    {
        const int Side = 6;
        foreach (var line in world.RailRules?.Lines ?? [])
            for (int i = 1; i < line.Path.Count; i++)
            {
                double ax = line.Path[i - 1][0], ay = line.Path[i - 1][1], dx = line.Path[i][0] - ax, dy = line.Path[i][1] - ay;
                int steps = dx == 0 || dy == 0 ? 1 : (int)Math.Ceiling(Math.Max(Math.Abs(dx), Math.Abs(dy)) / 8); // na diagonal, aos pedaços: a caixa de um trecho longo limparia o mapa
                for (int k = 0; k < steps; k++)
                {
                    double x0 = ax + dx * k / steps, x1 = ax + dx * (k + 1) / steps, y0 = ay + dy * k / steps, y1 = ay + dy * (k + 1) / steps;
                    int left = (int)Math.Floor(Math.Min(x0, x1)) - Side, top = (int)Math.Floor(Math.Min(y0, y1)) - Side;
                    zones.Add(new PlayerNature.ClearZone(left, top, (int)Math.Ceiling(Math.Max(x0, x1)) + Side - left, (int)Math.Ceiling(Math.Max(y0, y1)) + Side - top));
                }
            }
    }

    // --- quem joga ---

    internal static void ForSelf(WorldState world, Npc npc, List<OfferUse> uses)
    {
        if (world.RailRules is not { } rules || world.Railways!.Of(npc.Id.Value) is { Phase: RailSeat.Ride }) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var here = PlayerGround.PoseOf(world, npc);
        foreach (var line in rules.Lines)
            for (int i = 0; i < line.Stops.Count; i++)
                if (Near(here, At(line, i), line.ReachCells))
                    for (int to = 0; to < line.Stops.Count; to++)
                        if (to != i && !(world.Railways!.Of(npc.Id.Value) is { } had && had.Line == line.Id && had.To == to))
                            uses.Add(new OfferUse($"{Verb}:{line.Id}:{to}", $"{line.Name} até {line.Stops[to].Name} (sai em {(TimesOf(line).WaitMs(i, to, now) + 999) / 1000} s{(line.Price > 0 ? $", {line.Price} moedas" : "")})", 0, null, false));
    }

    internal static Result<string> Board(WorldState world, TickContext ctx, Npc npc, string arg)
    {
        string[] parts = arg.Split(':');
        var here = PlayerGround.PoseOf(world, npc);
        if (parts.Length != 2 || !int.TryParse(parts[1], out int to) || world.RailRules?.Lines.FirstOrDefault(l => l.Id == parts[0]) is not { } line || to < 0 || to >= line.Stops.Count) return No("este trem não existe");
        int from = Enumerable.Range(0, line.Stops.Count).FirstOrDefault(i => i != to && Near(here, At(line, i), line.ReachCells), -1);
        if (from < 0) return No("não há parada por perto");
        if (world.IsHeld(npc.Id)) return No("você não pode sair daqui");
        if (npc.Wallet.Amount < line.Price) return No($"falta dinheiro para {line.Name}");
        long now = world.CurrentDate.TotalMilliseconds;
        Put(world, ctx, new RailSeat(npc.Id.Value, line.Id, from, to, RailSeat.Wait, now + TimesOf(line).WaitMs(from, to, now)));
        return Result<string>.Ok($"done|Espere na entrada da estação, embaixo do trilho: {line.Name} já vem.");
    }

    private static Result<string> No(string why) => Result<string>.Fail($"{PlayerCommands.Conflict} {why}");

    private static void Put(WorldState world, TickContext ctx, RailSeat seat)
    {
        world.SetRailways(world.Railways!.Put(seat));
        ctx.ScheduleEventAtMs(seat.DueMs, RailSystem.SystemName, $"{RailSystem.Step}|{seat.Who}|{seat.DueMs}");
    }

    private static void Drop(WorldState world, Npc npc)
    {
        world.SetRailways(world.Railways!.Drop(npc.Id.Value));
        if (npc.IsAlive && Holds(npc)) FireCrew.Free(world, npc);
    }

    // --- o passeio do morador ---

    /// <summary>Chegou a hora de sair: se o dia está livre, há dinheiro e a parada é perto, escolhe aonde ir. O parente vem antes da loja.</summary>
    internal static void Plan(WorldState world, TickContext ctx, RailRules rules, Npc npc)
    {
        if (world.Railways!.Of(npc.Id.Value) is not null || !Scenes.Free(world, npc) || npc.CurrentAction == ActionType.Travel || npc.Household is not { } hid || world.FindHousehold(hid) is not { IsHomeless: false } home) return;
        long now = world.CurrentDate.TotalMilliseconds, until = now + (rules.StayHours + 3L) * WorldMillis.PerHour;
        if (HomePlan.NextCommitment(world, npc, now) is { } next && next.Leave < until || PastimeOuting.Expected(world, npc, now, until) || PastimeOuting.LeavesSmall(world, npc, now, until)
            || LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id) || LivingWorld.Simulation.Population.Family.HouseholdCare.StaysHome(world, npc, world.CurrentDate.TotalHours)) return;
        foreach (var line in rules.Lines)
        {
            if (npc.Wallet.Amount < 2L * (2 * line.Price + rules.Spend)) continue; // o passeio não leva mais que a metade do que tem
            int from = Closest(line, home.Location, rules.WorthCells);
            if (from < 0) continue;
            var rng = ctx.OneShot($"railways-trip-{npc.Id.Value}-{now}");
            if ((Kin(world, rules, line, npc, from) ?? Shop(world, rules, line, from, rng.NextDouble())) is not { } goal) continue;
            long there = Scenes.Send(world, ctx, npc, RailSeat.Go, 0, At(line, from), now, action: Action);
            Put(world, ctx, new RailSeat(npc.Id.Value, line.Id, from, goal.Stop, RailSeat.Go, there) { KinPlus = goal.Kin, ShopPlus = goal.Shop });
            return;
        }
    }

    private static int Closest(RailLine line, CellCoord to, int within)
    {
        int best = -1;
        double least = within;
        for (int i = 0; i < line.Stops.Count; i++) if (Scenes.Cells(At(line, i), to) is var far && far <= least) (best, least) = (i, far);
        return best;
    }

    private static (int Stop, long Kin, long Shop)? Kin(WorldState world, RailRules rules, RailLine line, Npc npc, int from)
    {
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == npc.Id || other.Household is not { } h || h == npc.Household || !(other.MotherId == npc.Id || other.FatherId == npc.Id || npc.MotherId == other.Id || npc.FatherId == other.Id
                || npc.MotherId is { } m && m == other.MotherId || npc.FatherId is { } f && f == other.FatherId) || world.FindHousehold(h) is not { IsHomeless: false } house) continue;
            if (Closest(line, house.Location, rules.WorthCells) is >= 0 and var stop && stop != from) return (stop, other.Id.Value + 1, 0);
        }

        return null;
    }

    /// <summary>Uma loja aberta perto de outra parada, sorteada entre as que há.</summary>
    private static (int Stop, long Kin, long Shop)? Shop(WorldState world, RailRules rules, RailLine line, int from, double luck)
    {
        var open = new List<(int Stop, long Kin, long Shop)>();
        foreach (var shop in world.Workplaces)
            if (!shop.Closed && shop.Building is not null && shop.Prices.Count > 0 && shop.Employees.Count > 0 && Closest(line, shop.Location, rules.WorthCells) is >= 0 and var stop && stop != from) open.Add((stop, 0, shop.Id.Value + 1));
        return open.Count == 0 ? null : open[Math.Min(open.Count - 1, (int)(luck * open.Count))];
    }

    // --- o passo ---

    internal static void Step(WorldState world, TickContext ctx, RailRules rules, Npc npc, RailSeat seat)
    {
        bool own = Holds(npc) && npc.ControllerId is null, aboard = seat.Phase == RailSeat.Ride; // do passeio do morador, só enquanto o corpo é dele e da viagem
        if (!npc.IsAlive || rules.Lines.FirstOrDefault(l => l.Id == seat.Line) is not { } line) { Drop(world, npc); return; }
        if (aboard && world.IsHeld(npc.Id) && PlayerGround.InsideBuilding(world, npc) is null) Scenes.Stand(world, ctx, npc, At(line, seat.To)); // ninguém é solto entre duas paradas
        if (world.IsHeld(npc.Id) || !aboard && (seat.Outing ? !own : npc.ControllerId is null || Impacts.Down(world, npc))) { Drop(world, npc); return; }
        if (aboard && seat.Outing && !own) // assumido no vagão: o passeio acaba, e a pessoa segue até a parada, como quem joga
        {
            if (Holds(npc)) FireCrew.Free(world, npc);
            seat = seat with { KinPlus = 0, ShopPlus = 0 };
        }

        bool folk = seat.Outing;
        long now = seat.DueMs;
        switch (seat.Phase)
        {
            case RailSeat.Go:
                Scenes.Stand(world, ctx, npc, At(line, seat.From));
                Put(world, ctx, seat with { Phase = RailSeat.Wait, DueMs = now + TimesOf(line).WaitMs(seat.From, seat.To, now) });
                break;
            case RailSeat.Wait: // as portas se fecham: sobe quem está na beira e paga
                if (!Near(PlayerGround.PoseOf(world, npc), At(line, seat.From), line.ReachCells) || !npc.TryDebitWallet(new Money(line.Price)).IsSuccess) { Drop(world, npc); break; }
                (City(world, At(line, seat.From)) ?? world.FindActiveCity(npc.City))?.CreditTreasury(new Money(line.Price));
                Put(world, ctx, seat with { Phase = RailSeat.Ride, LeftMs = now, DueMs = world.FineTime ? now + 1 : now + TimesOf(line).RideMs(seat.From, seat.To) });
                break;
            case RailSeat.Ride:
                long arrives = seat.LeftMs + TimesOf(line).RideMs(seat.From, seat.To);
                if (now < arrives)
                {
                    var (x, y) = TimesOf(line).On(seat.From, seat.To, now - seat.LeftMs);
                    Carry(world, ctx, npc, (long)(x * FinePose.PerCell), (long)(y * FinePose.PerCell));
                    Put(world, ctx, seat with { DueMs = Math.Min(arrives, now + (folk ? FolkStepMs : PlayerStepMs)) });
                    break;
                }

                if (!folk) { Drop(world, npc); TeleportMechanic.Move(world, ctx, npc, At(line, seat.To)); break; }
                Scenes.Stand(world, ctx, npc, At(line, seat.To));
                if (seat.Back) { Drop(world, npc); break; } // em casa: daqui em diante o dia é dele
                if (Goal(world, seat) is not { } goal) { GoBack(world, ctx, npc, line, seat, now); break; }
                Put(world, ctx, seat with { Phase = RailSeat.Call, DueMs = Scenes.Send(world, ctx, npc, RailSeat.Call, 0, goal, now, action: Action) });
                break;
            case RailSeat.Call:
                long leaves = now + (long)rules.StayHours * WorldMillis.PerHour;
                if (Goal(world, seat) is { } reached)
                {
                    Scenes.Stand(world, ctx, npc, reached);
                    Scenes.Keep(npc, RailSeat.Stay, 0, reached, ctx.CurrentMs, leaves + WorldMillis.PerHour, Action); // a visita dura o que durar
                }

                HomeLife.Add(world, npc, "bladder", 100, now); // usa o banheiro de lá
                Put(world, ctx, seat with { Phase = RailSeat.Stay, DueMs = leaves });
                break;
            default:
                Enjoy(world, ctx, rules, npc, line, seat, now);
                GoBack(world, ctx, npc, line, seat, now);
                break;
        }
    }

    private static LivingWorld.Domain.Cities.City? City(WorldState world, CellCoord at) => world.ActiveCities().OrderBy(c => Scenes.Cells(c.Location, at)).ThenBy(c => c.Id.Value).FirstOrDefault();

    private static void GoBack(WorldState world, TickContext ctx, Npc npc, RailLine line, RailSeat seat, long now) =>
        Put(world, ctx, seat with { From = seat.To, To = seat.From, Back = true, Phase = RailSeat.Go, LeftMs = 0, DueMs = Scenes.Send(world, ctx, npc, RailSeat.Go, 0, At(line, seat.To), now, action: Action) });

    /// <summary>A porta do parente ou da loja; nulo se já não há a quem ir.</summary>
    private static CellCoord? Goal(WorldState world, RailSeat seat)
    {
        var building = seat.KinPlus > 0
            ? world.FindNpc(new NpcId(seat.KinPlus - 1)) is { IsAlive: true, Household: { } h } && world.FindHousehold(h) is { Dwelling: { } d } ? world.FindBuilding(d) : null
            : world.FindWorkplace(new WorkplaceId(seat.ShopPlus - 1)) is { Closed: false, Building: { } b } ? world.FindBuilding(b) : null;
        return building is not null && PlayerGround.DoorOf(building) is { } door ? door.Doorstep : null;
    }

    /// <summary>O que o passeio deu: o laço com o parente, se ele estava em casa, ou o dinheiro na loja; a distração, a refeição e a lembrança.</summary>
    private static void Enjoy(WorldState world, TickContext ctx, RailRules rules, Npc npc, RailLine line, RailSeat seat, long now)
    {
        string text = $"Fui de {line.Name} até {line.Stops[seat.To].Name}";
        var others = new List<NpcId>();
        if (seat.KinPlus > 0 && world.FindNpc(new NpcId(seat.KinPlus - 1)) is { IsAlive: true } kin)
        {
            var at = PlayerGround.PoseOf(world, kin);
            if (!Near(at, PlayerGround.PoseOf(world, npc), KinNearCells) && PlayerGround.InsideBuilding(world, kin) != (kin.Household is { } h ? world.FindHousehold(h)?.Dwelling?.Value : null)) text += $", mas {kin.Name} não estava em casa.";
            else
            {
                text += $" ver {kin.Name}.";
                others.Add(kin.Id);
                foreach (var (a, b) in new[] { (npc, kin), (kin, npc) })
                {
                    var tie = world.GetOrCreateRelationship(new RelationshipKey(a.Id, b.Id), ctx.CurrentTick);
                    tie.ApplyEvent(RelationshipEventType.Conversation, world.FamilyRules);
                    tie.MarkContact(ctx.CurrentTick);
                }
            }
        }
        else if (world.FindWorkplace(new WorkplaceId(seat.ShopPlus - 1)) is { Closed: false } shop && npc.TryDebitWallet(new Money(rules.Spend)).IsSuccess)
        {
            shop.CreditTreasury(new Money(rules.Spend));
            text += " passear e comer fora.";
            HomeLife.Add(world, npc, "hunger", 45, now);
        }

        HomeLife.Add(world, npc, "bladder", 100, now);
        HomeLife.Add(world, npc, "fun", 12.0 * rules.StayHours, now);
        world.AddNpcMemory(npc.Id, MemoryCategory.Episodic, text, 45, ctx.CurrentTick, others, PlayerGround.PoseOf(world, npc), LlmRules.Default.CanonicalMemoryImportanceThreshold, KnowledgeKind.None, null);
    }

    private static void Carry(WorldState world, TickContext ctx, Npc npc, long x, long y)
    {
        var before = npc.CurrentLocation;
        if (npc.Interior is not null) npc.ExitBuilding();
        if (npc.CurrentAction == ActionType.Travel) npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
        npc.MoveTo(new CellCoord((int)(x / FinePose.PerCell), (int)(y / FinePose.PerCell)), ctx.CurrentTick);
        LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, before, ctx.CurrentTick); // o que está no colo vai junto
        if (npc.Fine is { } pose) npc.SetFine(pose with { X = x, Y = y, AtMs = world.CurrentDate.TotalMilliseconds });
    }
}
