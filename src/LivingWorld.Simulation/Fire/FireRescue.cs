using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: quem não sai sozinho do prédio em chamas (criança pequena, caído, acamado, quem ainda dorme) sai com alguém. Um adulto acordado lá
/// dentro vai até onde a pessoa está e a traz; se não há, um dos que já estão na rua entra, a família primeiro, e pode se queimar. Um por viagem:
/// quem tem três filhos volta duas vezes, se o fogo deixar.</summary>
internal static class FireRescue
{
    internal const string Fetch = "fetch", Carry = "carry", Carried = "carried";

    /// <summary>Manda alguém a cada um de <paramref name="left"/> que ainda não tem quem o busque. Quem foi mandado sai de <paramref name="movers"/>.</summary>
    internal static void Assign(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, List<FireCrowd.Body> left, List<FireCrowd.Body> movers, FireCrowd crowd, long now)
    {
        if (fire.HeatPm >= rules.RescueBelowPm) return;
        var sought = new HashSet<long>();
        List<Npc>? outside = null;
        foreach (var npc in crowd.Held)
        {
            if (!npc.IsAlive || npc.BodyTask is not { Action: FireCrew.Action } task || task.Units != fire.Id) continue;
            if (task.Partner != 0) sought.Add(task.Partner);
            else if (npc.CurrentAction != ActionType.Travel && task.Use is FireCrew.Fight or FireCrew.Flee && npc.ControllerId is null && FireCrew.CanFight(world, rules, npc)) (outside ??= []).Add(npc);
        }

        var today = world.CurrentDate;
        left.Sort((a, b) => a.Npc.AgeYears(today) != b.Npc.AgeYears(today) ? a.Npc.AgeYears(today).CompareTo(b.Npc.AgeYears(today)) : a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        foreach (var body in left)
        {
            if (sought.Contains(body.Npc.Id.Value)) continue;
            bool Kin(Npc n) => n.Household is { } h && h == body.Npc.Household;
            int best = -1;
            for (int i = 0; i < movers.Count; i++)
                if (!FireCrew.Bound(world, movers[i].Npc) && FireCrew.CanFight(world, rules, movers[i].Npc) && (best < 0 || Rank(movers[i]).CompareTo(Rank(movers[best])) < 0)) best = i;
            (bool, int, long) Rank(FireCrowd.Body b) => (!Kin(b.Npc), Math.Max(Math.Abs(b.At.X - body.At.X), Math.Abs(b.At.Y - body.At.Y)), b.Npc.Id.Value);
            if (best >= 0)
            {
                var from = FireCrew.IndoorCell(world, movers[best].Npc, fire);
                FireCrew.Shaken(world, rules, movers[best].Npc, fire, ctx.CurrentTick);
                Go(world, ctx, rules, fire, movers[best].Npc, body.Npc, from, crowd, now);
                movers.RemoveAt(best);
                continue;
            }

            if (outside is null) continue;
            // quem é de casa entra; o vizinho entra se tem coragem, e menos quanto maior o fogo (uma vontade por pessoa e foco)
            int who = outside.FindIndex(Kin);
            if (who < 0)
                who = outside.FindIndex(n => ctx.OneShot($"fire-enter:{fire.Id}:{n.Id.Value}").NextDouble()
                    < (rules.HelpWill + rules.HelpWillAltruism * n.Personality.Altruism / 100.0) * (1 - fire.HeatPm / 1000.0));
            if (who < 0) continue;
            Go(world, ctx, rules, fire, outside[who], body.Npc, outside[who].CurrentLocation, crowd, now);
            outside.RemoveAt(who);
        }
    }

    private static void Go(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, Npc target, CellCoord from, FireCrowd crowd, long now)
    {
        if (!Fires.Holds(npc)) Fainting.Drop(world, ctx, npc, ctx.CurrentMs);
        npc.ExitBuilding();
        npc.SetFine(null);
        npc.MoveTo(from, ctx.CurrentTick);
        foreach (var hand in fire.Crew)
            if (hand.Npc == npc.Id.Value) hand.ArrivesMs = now + rules.StepMinutes * 60_000L; // lá dentro não joga água
        FireCrew.Send(world, ctx, rules, fire, npc, Fetch, from, FireCrew.IndoorCell(world, target, fire), now, 0, target.Id.Value);
        crowd.Left(npc);
    }

    /// <summary>Chegou ao cômodo de quem foi buscar. O fogo pode tê-lo pego no caminho; quem só dormia acorda e sai com as próprias pernas, os outros vão com ele.</summary>
    internal static void Reached(WorldState world, TickContext ctx, Npc npc, BodyTask task, long now)
    {
        if (world.FireRules is not { } rules || world.Fire?.Active.Find(f => f.Id == task.Units) is not { } fire || world.FindBuilding(new BuildingId(fire.Target)) is not { } building)
        {
            FireCrew.Free(world, npc);
            return;
        }

        var rng = ctx.OneShot($"fire-in:{fire.Id}:{npc.Id.Value}:{now}");
        if (fire.HeatPm >= rules.DangerPm / 2 && rng.NextDouble() < fire.HeatPm / 1000.0)
        {
            FireCrew.Hurt(world, ctx, fire, npc, npc.Health - (int)(FireCrew.Harm(rules, rng) * fire.HeatPm / 1000.0));
            if (!npc.IsAlive) return;
        }

        var around = FireCrew.SpotsAround(world, fire, building);
        var to = around.Count > 0 ? around[(int)(npc.Id.Value % Math.Min(around.Count, 12))] : npc.CurrentLocation;
        var from = npc.CurrentLocation;
        bool there = world.FindNpc(new NpcId(task.Partner)) is { IsAlive: true } p && PlayerGround.InsideBuilding(world, p) == building.Id.Value
            && p.CurrentAction != ActionType.Travel && !FireCrew.Pinned(world, p);
        if (!there || world.FindNpc(new NpcId(task.Partner)) is not { } who)
        {
            FireCrew.Send(world, ctx, rules, fire, npc, FireCrew.Flee, from, to, now, 0);
            return;
        }

        FireCrew.Shaken(world, rules, who, fire, ctx.CurrentTick);
        if (FireCrew.Able(world, who))
        {
            Fainting.Drop(world, ctx, who, ctx.CurrentMs);
            FireCrew.Out(world, ctx, rules, fire, who, null, () => around, now);
            FireCrew.Send(world, ctx, rules, fire, npc, FireCrew.Flee, from, to, now, 0);
            return;
        }

        HeldBody.Release(world, ctx, who);
        long arrives = FireCrew.Send(world, ctx, rules, fire, npc, Carry, from, to, now, 0, who.Id.Value, rules.CarryMps);
        Grateful(world, ctx, npc, who);
        if (FireCrew.Bound(world, who)) return; // caído: a cena dele segue, e ele aparece lá fora com quem o trouxe (Outside)
        Fainting.Drop(world, ctx, who, ctx.CurrentMs);
        who.ExitBuilding();
        who.SetFine(null);
        who.MoveTo(from, ctx.CurrentTick);
        FireCrew.Escort(world, ctx, rules, fire, who, Carried, to, arrives, npc.Id.Value); // no colo: o mesmo caminho, na mesma hora
    }

    /// <summary>Na rua com quem trouxe: volta a apagar o fogo ou espera ao lado.</summary>
    internal static void Outside(WorldState world, TickContext ctx, Npc npc, BodyTask task, long now)
    {
        if (task.Use == Carry && world.FindNpc(new NpcId(task.Partner)) is { IsAlive: true } who && PlayerGround.InsideBuilding(world, who) == task.Building && Fainting.Holds(who))
        {
            who.ExitBuilding();
            who.SetFine(null);
            who.MoveTo(npc.CurrentLocation, ctx.CurrentTick);
        }

        string use = FireCrew.Flee;
        if (task.Use == Carry && world.FireRules is { } rules && world.Fire?.Active.Find(f => f.Id == task.Units) is { } fire)
        {
            var hand = fire.Crew.Find(h => h.Npc == npc.Id.Value);
            if (hand is null && fire.Crew.Count < rules.MaxCrew && FireCrew.CanFight(world, rules, npc) && !world.Fire.Spent.Contains(npc.Id.Value))
                fire.Crew.Add(hand = new FireHand { Npc = npc.Id.Value });
            if (hand is not null) { hand.ArrivesMs = now; use = FireCrew.Fight; }
        }

        npc.SetBodyTask(task with { Use = use, Partner = 0 });
    }

    /// <summary>Quem foi tirado do fogo por gente de fora (ou o chefe da casa dele, se é criança) não esquece.</summary>
    private static void Grateful(WorldState world, TickContext ctx, Npc saver, Npc saved)
    {
        if (saver.Household == saved.Household || saved.Household is not { } home) return;
        var owes = saved.AgeYears(world.CurrentDate) >= 10 ? saved : world.FindHousehold(home) is { } h ? world.FindNpc(h.Head) : null;
        if (owes is not { IsAlive: true } || owes.Id == saver.Id) return;
        var bond = world.GetOrCreateRelationship(new RelationshipKey(owes.Id, saver.Id), ctx.CurrentTick);
        bond.ApplyEvent(RelationshipEventType.Help, world.FamilyRules);
        bond.MarkContact(ctx.CurrentTick);
    }
}
