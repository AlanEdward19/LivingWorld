using System.Globalization;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Emergence;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#164: a ida a pé do crime. O corpo anda no mapa (a perna da viagem, que a percepção e as testemunhas já enxergam), fica fora da
/// rotina até o evento da chegada e volta a ela de onde está. Um evento por trecho; nenhuma varredura.</summary>
internal static class Errands
{
    /// <summary>Prefixo do evento do trecho: <c>A|npcId|instante da saída</c>.</summary>
    public const string Prefix = "A";

    /// <summary>Quantas horas seguidas quem não pode sair agora adia antes de desistir.</summary>
    public const int MaxDelays = 6;

    /// <summary>Está numa ida (a rotina o deixa em paz). A ida de quem foi assumido por um jogador, preso, agarrado ou tirado do caminho (caiu, desmaiou,
    /// foi lançado) acaba aqui: nada mais leva o corpo ao destino.</summary>
    public static bool Holds(WorldState world, Npc npc)
    {
        if (world.Crime?.ErrandOf(npc.Id.Value) is not { } errand) return false;
        if (npc.ControllerId is null && npc.BodyTask is null && !Seizure.Holds(world, npc) && (errand.There || npc.CurrentAction == ActionType.Travel)) return true;
        world.Crime.EndErrand(errand);
        return false;
    }

    /// <summary>Pode sair agora: ninguém conduz o corpo, não está preso, em visita, buscando um móvel, no turno fora do mapa, em viagem nem noutra ida; e o corpo
    /// deixa: não está de cama nem fica em casa hoje (o idoso dependente, a parida no resguardo, quem está no dia de cuidar).</summary>
    public static bool Free(WorldState world, Npc npc) =>
        npc.IsAlive && npc.ControllerId is null && npc.BodyTask is null && npc.CurrentAction != ActionType.Travel && npc.CarriedBy is null
        && world.Crime is { } ledger && !Seizure.Holds(world, npc) && ledger.ErrandOf(npc.Id.Value) is null
        && !LivingWorld.Simulation.Objects.Visits.Holds(world, npc) && !LivingWorld.Simulation.Objects.HomeHaulTrip.Holds(world, npc)
        && LivingWorld.Simulation.Cities.Visits.CityVisits.Of(world, npc.Id.Value) is null && !LivingWorld.Simulation.Cosmos.Landings.Holds(world, npc)
        && !(world.Multiverse?.Ongoing is not null && LivingWorld.Simulation.Multiverse.Passages.Holds(world, npc.Id))
        && npc.Combat?.Shaken is null && !LivingWorld.Simulation.Players.Burials.Serves(world, npc.Id.Value) // #1461: abalado com o que viu, ou a caminho de um corpo
        && !LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id) && !LivingWorld.Simulation.Population.Family.HouseholdCare.StaysHome(world, npc, world.CurrentDate.TotalHours)
        && !(world.Careers is not null && LivingWorld.Simulation.Careers.CareerWork.IsAway(world, npc));

    /// <summary>Quanto a ida a pé leva, com a volta nos carros parados, como a de qualquer pessoa (#1417).</summary>
    public static long WalkMs(WorldState world, Npc npc, CellCoord to)
    {
        long walk = Mobility.TravelMs(world, npc, npc.CurrentLocation, to, BodyMechanic.MovementCostMultiplier(world, npc));
        return npc.CurrentLocation == to || LivingWorld.Simulation.Objects.CarBays.Of(world) is null ? walk
            : (long)Math.Ceiling(walk * LivingWorld.Simulation.Objects.CarWalk.Longer(world, LivingWorld.Simulation.Behavior.Decision.TravelPose.PathOf(world, npc.CurrentLocation, to)));
    }

    /// <summary>Sai (ou segue) para <paramref name="to"/>: o corpo em viagem, a perna gravada e o evento da chegada.</summary>
    public static void Walk(WorldState world, TickContext ctx, Npc npc, Errand errand, CellCoord to)
    {
        long now = ctx.CurrentMs;
        long stay = errand.Kind == ErrandKind.Search ? (errand.BudgetEndMs - now) / WorldMillis.PerHour : 0;
        LivingWorld.Simulation.Population.Family.ChildCare.OnDeparture(world, ctx, npc, to, Math.Max(0, stay), ctx.CurrentTick); // #201: a pequena que ficaria só
        errand.DepartMs = now;
        errand.UntilMs = now + WalkMs(world, npc, to);
        (errand.ToX, errand.ToY, errand.There) = (to.X, to.Y, false);
        if (npc.Interior is not null) npc.ExitBuilding(); // a pé pela rua: não segue no cômodo de onde saiu (#1050)
        npc.SetCurrentActionAtMs(ActionType.Travel, now);
        npc.SetTravelLeg(to, errand.UntilMs);
        world.Crime!.PutErrand(errand);
        Schedule(ctx, errand);
    }

    /// <summary>Já no lugar, fica até <paramref name="untilMs"/> no que foi fazer.</summary>
    public static void Stay(WorldState world, TickContext ctx, Npc npc, Errand errand, ActionType action, long untilMs)
    {
        npc.SetCurrentActionAtMs(action, ctx.CurrentMs);
        (errand.DepartMs, errand.UntilMs, errand.There) = (ctx.CurrentMs, untilMs, true);
        Schedule(ctx, errand);
    }

    private static void Schedule(TickContext ctx, Errand errand) =>
        ctx.ScheduleEventAtMs(errand.UntilMs, CrimeSystem.SystemName, $"{Prefix}|{errand.Npc}|{errand.DepartMs}");

    /// <summary>Acabou: o corpo fica onde está, à toa, e a rotina o retoma no próximo despertar.</summary>
    public static void Finish(WorldState world, TickContext ctx, Npc npc, Errand errand)
    {
        world.Crime!.EndErrand(errand);
        if (!npc.IsAlive || world.Crime.Holds(npc.Id.Value)) return;
        npc.SetCurrentActionAtMs(ActionType.Idle, ctx.CurrentMs);
        NpcWakeScheduler.ScheduleWake(world, ctx, npc.Id.Value, ctx.CurrentTick + 1);
    }

    /// <summary>O evento do trecho venceu: chegou ao lugar (ou acabou de ficar nele).</summary>
    public static void OnEvent(WorldState world, TickContext ctx, Npc npc, string departed, WorldRng rng)
    {
        if (world.Crime?.ErrandOf(npc.Id.Value) is not { } errand
            || errand.DepartMs != long.Parse(departed, CultureInfo.InvariantCulture)) return; // ida que já acabou ou foi trocada
        if (!npc.IsAlive || !Holds(world, npc)) { world.Crime.EndErrand(errand); return; }
        if (!errand.There)
        {
            var left = npc.CurrentLocation;
            npc.MoveTo(new CellCoord(errand.ToX, errand.ToY), ctx.CurrentTick);
            LivingWorld.Simulation.Population.Family.ChildCare.Follow(world, npc, left, ctx.CurrentTick); // #201: a que vai no colo
        }
        switch (errand.Kind)
        {
            case ErrandKind.Theft: TheftTrip.Arrive(world, ctx, npc, errand, rng); return;
            case ErrandKind.Search: SearchTrip.Step(world, ctx, npc, errand, rng); return;
            case ErrandKind.Drink: Tavern.Step(world, ctx, npc, errand, rng); return;
            default: Finish(world, ctx, npc, errand); return;
        }
    }
}

/// <summary>#164: o furto com caminho. Quem planejou anda até o alvo; quem está acordado perto do caminho pode notá-lo e, sem testemunha do ato,
/// ligar a passagem ao furto. Ao chegar olha o que há: o alvo pode ter sumido, ou haver gente demais.</summary>
internal static class TheftTrip
{
    /// <summary>Furta já (o alvo está aqui, ou o mundo é o de antes) ou sai a caminho. Falso = não pode sair agora.</summary>
    public static bool Go(WorldState world, TickContext ctx, Npc thief, TheftMotive motive, in TheftTarget target, WorldRng rng)
    {
        if (world.CrimeRules?.JourneyOn is not { } rules || target.Where == thief.CurrentLocation || world.Crime is null)
        {
            if (motive == TheftMotive.Hunger || !CrimeSystem.Watched(world, thief, target, rng)) Take(world, ctx, thief, motive, target, null, 0, rng);
            return true;
        }
        if (!Errands.Free(world, thief)) return false;
        if (TooFar(world, rules, thief, target)) return true; // desiste
        var errand = new Errand
        {
            Npc = thief.Id.Value,
            Kind = ErrandKind.Theft,
            Motive = (byte)motive,
            TargetKind = (byte)target.Kind,
            TargetId = target.Kind switch
            {
                TheftTargetKind.House => target.House!.Id.Value,
                TheftTargetKind.Ground => target.LeavingId,
                TheftTargetKind.Item or TheftTargetKind.Artifact or TheftTargetKind.Animal => target.ItemId,
                _ => target.Shop!.Id.Value,
            },
            ResourceId = target.ResourceId,
            SeenBy = Passers(world, rules, thief, target.Where, rng),
        };
        Errands.Walk(world, ctx, thief, errand, target.Where);
        return true;
    }

    private static bool TooFar(WorldState world, JourneyRules rules, Npc thief, in TheftTarget target) =>
        Errands.WalkMs(world, thief, target.Where) > rules.MaxTheftHours * WorldMillis.PerHour;

    /// <summary>Pode ir até o alvo agora: quem não pode sair, ou o tem longe demais, não escolhe furtar no lugar de comer ou comprar.</summary>
    public static bool CanReach(WorldState world, Npc thief, in TheftTarget target) =>
        world.CrimeRules?.JourneyOn is not { } rules || world.Crime is null || target.Where == thief.CurrentLocation
        || (Errands.Free(world, thief) && !TooFar(world, rules, thief, target));

    public static void Arrive(WorldState world, TickContext ctx, Npc thief, Errand errand, WorldRng rng)
    {
        var motive = (TheftMotive)errand.Motive;
        long walked = errand.UntilMs - errand.DepartMs;
        if (Theft.Planned(world, thief, errand) is { } target && (motive == TheftMotive.Hunger || !CrimeSystem.Watched(world, thief, target, rng)))
            Take(world, ctx, thief, motive, target, errand.SeenBy, walked, rng);
        Errands.Finish(world, ctx, thief, errand);
    }

    /// <summary>O espólio que não tem mais dono vivo (ou é da casa dele) não é furto: recolhe.</summary>
    private static void Take(WorldState world, TickContext ctx, Npc thief, TheftMotive motive, in TheftTarget target, List<long>? seenBy, long walkedMs, WorldRng rng)
    {
        if (target.Kind == TheftTargetKind.Ground && world.Invention!.LeavingIndex(target.LeavingId) is var i and >= 0
            && LivingWorld.Simulation.Invention.Leavings.ClaimKind(world, world.Invention.Leavings![i], thief) is { } how)
        {
            LivingWorld.Simulation.Invention.Leavings.Collect(world, ctx, thief, target.LeavingId, how);
            return;
        }
        Theft.Commit(world, ctx, thief, motive, target, rng, seenBy, walkedMs);
    }

    /// <summary>Quem está acordado a até <see cref="JourneyRules.SightCells"/> do caminho e nota a passagem, em ordem de id (quem mora com o ladrão não conta).</summary>
    internal static List<long>? Passers(WorldState world, JourneyRules rules, Npc thief, CellCoord to, WorldRng rng)
    {
        if (rules.NoticeChance <= 0) return null;
        var path = Path(world, thief.CurrentLocation, to);
        int step = Math.Max(1, rules.SightCells);
        List<long>? seen = null;
        foreach (var other in world.AliveNpcIndex.Alive)
        {
            if (other.Id == thief.Id || other.City != thief.City || other.CurrentAction == ActionType.Sleep) continue;
            if (Violence.Domestic(thief, other)) continue;
            var at = other.CurrentLocation;
            bool near = false;
            for (int i = 0; i < path.Count && !near; i += step)
                near = Math.Max(Math.Abs(path[i].X - at.X), Math.Abs(path[i].Y - at.Y)) <= rules.SightCells;
            if (near && rng.NextDouble() < rules.NoticeChance) (seen ??= []).Add(other.Id.Value);
        }
        seen?.Sort();
        return seen;
    }

    /// <summary>O caminho real pela rua, com a volta nos carros parados; sem rua de verdade, a reta entre os dois lugares.</summary>
    private static IReadOnlyList<CellCoord> Path(WorldState world, CellCoord from, CellCoord to)
    {
        if (world.StreetsOn) return LivingWorld.Simulation.Objects.CarWalk.Round(world, LivingWorld.Simulation.Cities.Streets.StreetRoutes.PathOf(world, from, to));
        int n = Math.Max(1, Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y)));
        var line = new List<CellCoord>(n + 1);
        for (int i = 0; i <= n; i++)
            line.Add(new CellCoord(from.X + (to.X - from.X) * i / n, from.Y + (to.Y - from.Y) * i / n));
        return line;
    }
}
