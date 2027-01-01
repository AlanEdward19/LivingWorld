using LivingWorld.Domain.Behavior;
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
/// quem tem três filhos volta duas vezes, se o fogo deixar. #1338: o preso e o sequestrado só saem se alguém abrir: os seus sempre abrem, os outros se quiserem
/// (<see cref="Opens"/>), e quem ninguém abre morre ali.</summary>
public static class FireRescue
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
            if (task.Use is Fetch or Carry or Carried) sought.Add(task.Partner);
            else if (npc.CurrentAction != ActionType.Travel && task.Use is FireCrew.Fight or FireCrew.Flee && npc.ControllerId is null && FireCrew.CanFight(world, rules, npc)) (outside ??= []).Add(npc);
        }

        var today = world.CurrentDate;
        // o lactente que está na cela com a mãe trancada sai com ela, se alguém a soltar: primeiro ela
        bool Nurses(Npc mother) => FireCrew.Locked(world, mother) && left.Exists(b => InCellWith(world, b.Npc, mother));
        foreach (var body in left)
            if (body.Npc.MotherId is { } mother && sought.Contains(mother.Value) && world.FindNpc(mother) is { } held && InCellWith(world, body.Npc, held)) sought.Add(body.Npc.Id.Value);
        left.Sort((a, b) => Nurses(a.Npc) != Nurses(b.Npc) ? Nurses(a.Npc) ? -1 : 1 : a.Npc.AgeYears(today) != b.Npc.AgeYears(today) ? a.Npc.AgeYears(today).CompareTo(b.Npc.AgeYears(today)) : a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        foreach (var body in left)
        {
            if (sought.Contains(body.Npc.Id.Value)) continue;
            bool locked = FireCrew.Locked(world, body.Npc);
            bool Kin(Npc n) => n.Household is { } h && h == body.Npc.Household || locked && Violence.KinOf(world, body.Npc).Any(k => k.Id == n.Id);
            bool Will(Npc n) => !locked || Kin(n) || Opens(world, ctx, rules, fire, n, body.Npc);
            int best = -1;
            for (int i = 0; i < movers.Count; i++)
                if (!FireCrew.Bound(world, movers[i].Npc) && FireCrew.CanFight(world, rules, movers[i].Npc) && Will(movers[i].Npc) && (best < 0 || Rank(movers[i]).CompareTo(Rank(movers[best])) < 0)) best = i;
            (bool, int, long) Rank(FireCrowd.Body b) => (!Kin(b.Npc), Math.Max(Math.Abs(b.At.X - body.At.X), Math.Abs(b.At.Y - body.At.Y)), b.Npc.Id.Value);
            if (best >= 0)
            {
                var from = FireCrew.IndoorCell(world, movers[best].Npc, fire);
                FireCrew.Shaken(world, rules, movers[best].Npc, fire, ctx.CurrentTick);
                Go(world, ctx, rules, fire, movers[best].Npc, body.Npc, from, crowd, now);
                movers.RemoveAt(best);
                WithHer(body.Npc);
                continue;
            }

            if (outside is null) continue;
            // quem é de casa entra; o vizinho entra se tem coragem, e menos quanto maior o fogo (uma vontade por pessoa e foco)
            int who = outside.FindIndex(Kin);
            if (who < 0)
                who = outside.FindIndex(n => Will(n) && ctx.OneShot($"fire-enter:{fire.Id}:{n.Id.Value}").NextDouble()
                    < (rules.HelpWill + rules.HelpWillAltruism * n.Personality.Altruism / 100.0) * (1 - fire.HeatPm / 1000.0));
            if (who < 0) continue;
            Go(world, ctx, rules, fire, outside[who], body.Npc, outside[who].CurrentLocation, crowd, now);
            outside.RemoveAt(who);
            WithHer(body.Npc);
        }

        void WithHer(Npc mother)
        {
            foreach (var body in left)
                if (InCellWith(world, body.Npc, mother)) sought.Add(body.Npc.Id.Value);
        }
    }

    /// <summary>A pequena que está presa junto com a mãe (<see cref="CellNursling"/>).</summary>
    private static bool InCellWith(WorldState world, Npc child, Npc mother) =>
        child.MotherId == mother.Id && CellNursling.CellOf(world, child, world.CurrentDate.TotalHours) is not null;

    /// <summary>Quem não é parente abre a porta de quem está trancado? Uma vontade por pessoa, preso e incêndio, a mesma de acudir um vizinho; a de quem o
    /// sequestrou, e da casa dele, é só a que vem do altruísmo.</summary>
    private static bool Opens(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, Npc locked)
    {
        bool captor = world.Crime!.CaptivityOf(locked.Id.Value) is { } held
            && (held.Offender == npc.Id.Value || npc.Household is { } h && world.FindNpc(new NpcId(held.Offender))?.Household == h);
        return ctx.OneShot($"fire-open:{fire.Outbreak}:{npc.Id.Value}:{locked.Id.Value}").NextDouble()
            < (captor ? 0 : rules.HelpWill) + rules.HelpWillAltruism * npc.Personality.Altruism / 100.0;
    }

    /// <summary>#1018: quem está tirando este caído do fogo agora: ele faz o mesmo caminho, na mesma hora, embora a cena do desmaio dele siga. Nulo para todos os outros.</summary>
    public static Npc? BearerOf(WorldState world, Npc npc)
    {
        if (world.Fire is not { Burning: true } || !Fainting.Holds(npc)) return null;
        foreach (var other in world.AliveNpcIndex.Alive)
            if (other is { CurrentAction: ActionType.Travel, BodyTask: { Action: FireCrew.Action, Use: Carry } task } && task.Partner == npc.Id.Value) return other;
        return null;
    }

    /// <summary>#1018: o corpo do caído enquanto o tiram dali: nos braços de quem o leva. Nulo para todos os outros.</summary>
    public static BodyView? HeldView(WorldState world, Npc npc) => BearerOf(world, npc) is { } bearer ? new BodyView("carried", "No colo", "carried", bearer.Id.Value) : null;

    /// <summary>A cela deste preso foi aberta por causa do fogo: até o último foco apagar ele não está trancado; depois volta para ela.</summary>
    internal static bool Opened(WorldState world, NpcId npc) => world.Fire is { Opened: { } list } && list.Contains(npc.Value);

    private static void Go(WorldState world, TickContext ctx, FireRules rules, ActiveFire fire, Npc npc, Npc target, CellCoord from, FireCrowd? crowd, long now)
    {
        if (!Fires.Holds(npc)) Fainting.Drop(world, ctx, npc, ctx.CurrentMs);
        npc.ExitBuilding();
        npc.SetFine(null);
        FireCrew.Shift(world, npc, from, ctx.CurrentTick);
        foreach (var hand in fire.Crew)
            if (hand.Npc == npc.Id.Value) hand.ArrivesMs = now + rules.StepMinutes * 60_000L; // lá dentro não joga água
        FireCrew.Send(world, ctx, rules, fire, npc, Fetch, from, FireCrew.IndoorCell(world, target, fire), now, 0, target.Id.Value);
        crowd?.Left(npc);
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
        if (FireCrew.Locked(world, who) && world.Crime?.CaptivityOf(who.Id.Value) is null) (world.Fire.Opened ??= []).Add(who.Id.Value);
        if (FireCrew.Able(world, who))
        {
            if (who.ControllerId is not null)
            {
                HeldBody.Release(world, ctx, who); // a porta está aberta: sair é com o jogador
                FireCrew.Send(world, ctx, rules, fire, npc, FireCrew.Flee, from, to, now, 0);
                return;
            }

            if (Nursling(world, fire, building, who) is { } baby) // solta, ela pega o filho que está na cela e sai com ele
            {
                Go(world, ctx, rules, fire, who, baby, FireCrew.IndoorCell(world, who, fire), null, now);
                FireCrew.Send(world, ctx, rules, fire, npc, FireCrew.Flee, from, to, now, 0);
                return;
            }

            Fainting.Drop(world, ctx, who, ctx.CurrentMs);
            FireCrew.Out(world, ctx, rules, fire, who, null, () => around, now);
            FireCrew.Send(world, ctx, rules, fire, npc, FireCrew.Flee, from, to, now, 0);
            return;
        }

        HeldBody.Release(world, ctx, who);
        long arrives = FireCrew.Send(world, ctx, rules, fire, npc, Carry, from, to, now, 0, who.Id.Value, rules.CarryMps);
        Grateful(world, ctx, npc, who);
        if (FireCrew.Occupied(world, who)) return; // caído: a cena dele segue, e ele aparece lá fora com quem o trouxe (Outside)
        Fainting.Drop(world, ctx, who, ctx.CurrentMs);
        who.ExitBuilding();
        who.SetFine(null);
        FireCrew.Shift(world, who, from, ctx.CurrentTick);
        FireCrew.Escort(world, ctx, rules, fire, who, Carried, to, arrives, npc.Id.Value); // no colo: o mesmo caminho, na mesma hora
    }

    /// <summary>#746: esta pessoa, no prédio em chamas, precisa que <paramref name="npc"/> a tire de lá: dorme, está caída, é pequena, está presa. Quem já corre, está no colo de alguém
    /// ou pode sair por si não precisa.</summary>
    internal static bool NeedsHand(WorldState world, Npc npc, Npc who, long building) =>
        who.IsAlive && who.Id != npc.Id && who.CarriedBy is null && who.CurrentAction != ActionType.Travel && !Fires.Holds(who) && !FireCrew.Pinned(world, who)
        && PlayerGround.InsideBuilding(world, who) == building && BearerOf(world, who) is null
        && (who.ControllerId is null ? who.CurrentAction == ActionType.Sleep || FireCrew.Locked(world, who) || !FireCrew.Able(world, who) : !FireCrew.Able(world, who));

    /// <summary>#746: o jogador, ao lado da pessoa, a tira do fogo. Quem só dormia acorda e sai com as próprias pernas, e ele fica livre para buscar outro; quem não anda vai nos braços
    /// dele, porta afora, pelo mesmo caminho e no mesmo tempo dos moradores.</summary>
    internal static bool ByHand(WorldState world, TickContext ctx, Npc npc, Npc who)
    {
        if (world.FireRules is not { } rules || PlayerGround.InsideBuilding(world, npc) is not { } house || world.Fire?.OfBuilding(house) is not { } fire
            || world.FindBuilding(new BuildingId(house)) is not { } building || !NeedsHand(world, npc, who, house)) return false;
        FireCrew.Helped(world, fire, npc, ctx.CurrentMs);
        if (who.ControllerId is null && FireCrew.Able(world, who) && !FireCrew.Locked(world, who))
        {
            FireCrew.Shaken(world, rules, who, fire, ctx.CurrentTick);
            FireCrew.Out(world, ctx, rules, fire, who, null, () => FireCrew.SpotsAround(world, fire, building), ctx.CurrentMs);
            Grateful(world, ctx, npc, who);
            return true;
        }

        var from = FireCrew.IndoorCell(world, npc, fire);
        npc.ExitBuilding();
        npc.SetFine(null);
        FireCrew.Shift(world, npc, from, ctx.CurrentTick);
        Reached(world, ctx, npc, new BodyTask(FireCrew.Action, ctx.CurrentMs, ctx.CurrentMs + 1) { Use = Fetch, Units = fire.Id, Building = house, Partner = who.Id.Value }, ctx.CurrentMs);
        return true;
    }

    internal static Npc? Nursling(WorldState world, ActiveFire fire, Domain.Cities.Buildings.Building building, Npc mother)
    {
        if (world.Crime is not { AnyHeld: true } || mother.Household is not { } h || world.FindHousehold(h) is not { } home) return null;
        foreach (var id in home.Members)
            if (world.FindNpc(id) is { IsAlive: true } child && InCellWith(world, child, mother) && !Fires.Holds(child) && PlayerGround.InsideBuilding(world, child) == building.Id.Value
                && !world.AliveNpcIndex.Alive.Any(n => n.BodyTask is { Action: FireCrew.Action } task && task.Units == fire.Id && task.Use is Fetch or Carry && task.Partner == child.Id.Value)) return child;
        return null;
    }

    /// <summary>Na rua com quem trouxe: volta a apagar o fogo ou espera ao lado.</summary>
    internal static void Outside(WorldState world, TickContext ctx, Npc npc, BodyTask task, long now)
    {
        if (task.Use == Carry && world.FindNpc(new NpcId(task.Partner)) is { IsAlive: true } who && PlayerGround.InsideBuilding(world, who) == task.Building && (Fainting.Holds(who) || who.ControllerId is not null))
        {
            who.ExitBuilding();
            who.SetFine(null);
            FireCrew.Shift(world, who, npc.CurrentLocation, ctx.CurrentTick);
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
