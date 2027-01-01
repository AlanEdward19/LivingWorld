using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: o trem da escola. Onde ele está sai só do relógio do mundo; quem embarca espera a partida na beira, paga ao subir, vai com ele célula a célula e desce na outra ponta. Os
/// alunos o tomam sozinhos para chegar à aula.</summary>
internal static class StudyTrains
{
    private const long StepMs = 500;
    private const string Wait = "train", Aboard = "ride"; // espera na beira; já subiu e pagou

    /// <summary>Daqui a quantos ms sai o próximo trem deste sentido. Metade do ciclo é a ida (parado e depois andando), metade a volta.</summary>
    internal static long WaitMs(StudyLine line, long nowMs, bool toSchool)
    {
        long cycle = line.EveryMinutes * 60_000L, leaves = (toSchool ? cycle / 2 : cycle) - line.RideSeconds * 1000L;
        return ((leaves - nowMs) % cycle + cycle) % cycle;
    }

    internal static long WaitS(StudyLine line, long nowMs, bool toSchool) => (WaitMs(line, nowMs, toSchool) + 999) / 1000;

    /// <summary>Está numa das paradas? Verdadeiro na plataforma (vai para a escola), falso na parada da escola, nulo longe das duas.</summary>
    internal static bool? Stop(WorldState world, StudyLine line, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        return StudySecrets.Near(at, line.From, line.ReachCells) ? true : StudySecrets.Near(at, line.To, line.ReachCells) ? false : null;
    }

    /// <summary>Já tem lugar marcado neste sentido, ou está no trem?</summary>
    internal static bool Taken(WorldState world, StudyLine line, Npc npc, bool toSchool)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        return StudyPeople.Of(world, npc.Id) is { } page && (page.RidingUntilMs > now || page.BoardsAtMs >= now && page.BoardsAtMs == now + WaitMs(line, now, toSchool));
    }

    /// <summary>Marca o lugar no próximo trem. O motivo, se não dá.</summary>
    internal static string? Board(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc)
    {
        if (rules.Society?.Line is not { } line || Stop(world, line, npc) is not { } toSchool) return "não há trem por perto";
        if (world.IsHeld(npc.Id)) return "você não pode sair daqui";
        if (Taken(world, line, npc, toSchool)) return $"você já tem lugar: {line.Name}";
        if (line.Price > 0 && !CanPay(world, rules.Society, npc, line.Price)) return $"falta dinheiro para {line.Name}";
        long now = world.CurrentDate.TotalMilliseconds, leaves = now + WaitMs(line, now, toSchool);
        if (!world.FineTime) return StudyChimneys.Paid(world, rules.Society, npc, line.Price) ? Arrive(world, ctx, line, npc, toSchool) : "falta dinheiro para a passagem"; // sem passo fino a viagem cabe na hora
        StudyPeople.Edit(world, npc.Id).BoardsAtMs = leaves; // um lugar só: marcar no outro sentido larga este
        ctx.ScheduleEventAtMs(leaves, StudySystem.SystemName, string.Create(CultureInfo.InvariantCulture, $"{Wait}|{npc.Id.Value}|{leaves}|{(toSchool ? 1 : 0)}"));
        return null;
    }

    private static bool CanPay(WorldState world, StudySociety society, Npc npc, int price) =>
        society.Coin is { } coin ? (StudyPeople.Of(world, npc.Id)?.Purse ?? 0) + npc.Wallet.Amount * coin.PerCoin >= price : npc.Wallet.Amount >= price;

    internal static void OnDue(WorldState world, TickContext ctx, string? payload)
    {
        if (payload?.Split('|') is not [Wait or Aboard, var who, var when, var way] || StudyPeople.Rules(world)?.Society is not { Line: { } line } society
            || world.FindNpc(new NpcId(long.Parse(who, CultureInfo.InvariantCulture))) is not { IsAlive: true } npc || world.IsHeld(npc.Id)) return;
        long left = long.Parse(when, CultureInfo.InvariantCulture), now = world.CurrentDate.TotalMilliseconds, ride = line.RideSeconds * 1000L;
        bool toSchool = way == "1";
        if (payload.StartsWith(Wait, StringComparison.Ordinal))
        {
            // sobe quem ainda está na beira e paga, chegue a hora no segundo certo ou num pulo do tempo
            if (StudyPeople.Of(world, npc.Id)?.BoardsAtMs != left) return;
            var page = StudyPeople.Edit(world, npc.Id);
            page.BoardsAtMs = 0;
            if (npc.Invitation is { Kind: CustomKind.Lesson } call && new CellCoord(call.X, call.Y) == line.From && StudyLessons.PlaceOf(world, line.School, npc) is { } school)
                npc.Invite(call with { X = school.X, Y = school.Y }); // o trem saiu: daqui em diante a aula é na escola
            if (Stop(world, line, npc) != toSchool || !StudyChimneys.Paid(world, society, npc, line.Price)) return; // o trem vai sem ele
            page.RidingUntilMs = left + ride;
            payload = Aboard + payload[Wait.Length..];
        }

        if (now >= left + ride)
        {
            Arrive(world, ctx, line, npc, toSchool);
            return;
        }

        var (from, to) = toSchool ? (line.From, line.To) : (line.To, line.From);
        double done = (now - left) / (double)ride;
        // no vagão: sobre o trilho, à altura de onde embarcou
        var (start, end) = toSchool ? (line.Start, line.End) : (line.End, line.Start);
        double x = from.X + (to.X - from.X) * done, y = start.Y + (end.Y - start.Y) * done;
        Carry(world, ctx, npc, (long)(x * FinePose.PerCell) + 500, (long)(y * FinePose.PerCell) + 500);
        ctx.ScheduleEventAtMs(Math.Min(now + StepMs, left + ride), StudySystem.SystemName, payload);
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

    private static string? Arrive(WorldState world, TickContext ctx, StudyLine line, Npc npc, bool toSchool)
    {
        TeleportMechanic.Move(world, ctx, npc, toSchool ? line.To : line.From);
        return null;
    }

    /// <summary>A plataforma, se é por ela que esta pessoa chega à aula: a turma é na escola a que o trem serve, ela está longe de lá e mais perto da plataforma.</summary>
    internal static CellCoord? ByRail(WorldState world, PowerStudyRules rules, Npc npc, int place, CellCoord school)
    {
        if (rules.Society is not { Line: { } line } society || line.School != place || !CanPay(world, society, npc, line.Price)) return null;
        var home = npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } house ? house.Location : npc.CurrentLocation;
        int walk = Far(home, school);
        return walk > line.WorthCells && Far(home, line.From) < walk ? line.From : null;
    }

    /// <summary>A aula vai começar e ele está na plataforma: toma o trem. O convite passa a ser o da escola quando o trem sai (ou já, se ele não tem lugar).</summary>
    internal static bool ToClass(WorldState world, TickContext ctx, PowerStudyRules rules, Npc npc, int place)
    {
        if (npc.ControllerId is not null || rules.Society?.Line is not { } line || line.School != place || npc.Invitation is not { Kind: CustomKind.Lesson } call
            || new CellCoord(call.X, call.Y) != line.From || StudyLessons.PlaceOf(world, place, npc) is not { } school) return false;
        bool boards = Stop(world, line, npc) == true && npc.CurrentAction is not ActionType.Sleep && Board(world, ctx, rules, npc) is null;
        if (!boards || StudyPeople.Of(world, npc.Id)?.BoardsAtMs is null or 0) npc.Invite(call with { X = school.X, Y = school.Y }); // com lugar marcado, espera na beira até a partida
        return boards;
    }

    private static int Far(CellCoord a, CellCoord b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y);
}
