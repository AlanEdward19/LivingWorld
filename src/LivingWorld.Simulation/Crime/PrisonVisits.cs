using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Population.Presence;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Crime;

/// <summary>#1022: a visita a quem está preso ou em asilo. Uma vez por dia cada parente ou amigo pesa se vai (o afeto dele, a distância, a saudade, a mágoa);
/// a ida é um encontro (<see cref="Encounters"/>): no tempo livre, a pé, com comida tirada da despensa dele. Na cela o laço dos dois se renova, a solidão
/// cai e a comida fica na cesta do preso, que come dela antes de qualquer outra (<see cref="CourtCustody.Feed"/>). Enquanto a regra vale, o preso não convive
/// com a casa à distância (<see cref="Apart"/>): quem ninguém visita perde o laço e sai mais só. Tudo em ordem de prisão e de id.</summary>
internal static class PrisonVisits
{
    private const int PatienceHours = 4;

    internal static VisitRules? Rules(WorldState world) => world.CrimeRules?.CourtOn?.JailVisits;

    /// <summary>Dois da mesma casa que não se veem: um deles está preso, e o outro não está ali com ele.</summary>
    internal static bool Apart(WorldState world, Npc a, Npc b) =>
        world.Crime?.Court is { Custody.Count: > 0 } court && Rules(world) is not null && a.CurrentLocation != b.CurrentLocation
        && (court.AwayFromHome(a.Id.Value) || court.AwayFromHome(b.Id.Value));

    private static Custody? Visitable(WorldState world, long npc) =>
        Rules(world) is not null && world.Crime?.Court?.CustodyOf(npc) is { Kind: not CustodyKind.Hidden } held ? held : null;

    // --- a decisão do dia ---

    internal static void Daily(WorldState world, TickContext ctx, CourtLedger court, long day)
    {
        if (Rules(world) is not { } rules) return;
        long now = ctx.CurrentTick;
        if (!WaterErrand.On(world)) Encounters.Prune(world, now); // com a água a pé, quem limpa é a ajuda mútua
        int hpd = world.Calendar.HoursPerDay;
        foreach (var held in court.Custody.ToList())
        {
            if (held.Kind == CustodyKind.Hidden || world.FindNpc(new NpcId(held.Npc)) is not { IsAlive: true } prisoner) continue;
            long alone = now - (held.LastVisitTick ?? held.StartTick);
            if (alone >= hpd) PsycheMechanic.Feel(world, prisoner, now, default, loneliness: rules.LonelinessPerDay);
            if (rules.MaxPerDay > 0) Call(world, ctx, rules, held, prisoner, now - now % hpd, day, alone);
        }
    }

    private static void Call(WorldState world, TickContext ctx, VisitRules rules, Custody held, Npc prisoner, long midnight, long day, long alone)
    {
        int going = 0;
        if (world.Encounters is { } pending)
            foreach (var e in pending.Items) if (e.Kind == EncounterKind.PrisonVisit && e.Person == held.Npc) going++;
        double missed = 0.5 + 0.5 * Math.Min(1, alone / (double)(rules.MissDays * world.Calendar.HoursPerDay));
        foreach (var visitor in Close(world, rules, prisoner))
        {
            if (going >= rules.MaxPerDay) return;
            double will = Will(world, rules, held, visitor, prisoner) * missed;
            if (will <= 0 || ctx.OneShot($"prison-visit-{held.Npc}-{visitor.Id.Value}-{day}").NextDouble() >= will) continue;
            world.EncounterBook.Add(new Encounter
            {
                Kind = EncounterKind.PrisonVisit,
                Actor = visitor.Id.Value,
                House = prisoner.Household?.Value ?? -1,
                Person = held.Npc,
                CreatedTick = ctx.CurrentTick,
                NotBeforeTick = midnight + rules.FromHour,
                DueTick = midnight + rules.UntilHour,
            });
            going++;
        }
    }

    [ThreadStatic] private static List<Npc>? t_close; // rascunho por fio: só vive dentro da escolha de um preso

    /// <summary>Quem poderia ir: os parentes próximos, os da casa e os amigos do preso, em ordem de id, cada um uma vez.</summary>
    private static List<Npc> Close(WorldState world, VisitRules rules, Npc prisoner)
    {
        var close = t_close ??= [];
        close.Clear();
        close.AddRange(Violence.KinOf(world, prisoner));
        if (prisoner.Household is { } h && world.FindHousehold(h) is { } home)
            foreach (var id in home.Members) if (id != prisoner.Id && world.FindNpc(id) is { IsAlive: true } member) close.Add(member);
        if (world.RelationshipsFrom(prisoner.Id) is { } bonds)
            foreach (var bond in bonds) if (bond.Affection >= rules.FriendAffection && world.FindNpc(bond.To) is { IsAlive: true } friend) close.Add(friend);
        close.Sort(static (a, b) => a.Id.Value.CompareTo(b.Id.Value));
        int kept = 0;
        for (int i = 0; i < close.Count; i++) if (kept == 0 || close[i].Id != close[kept - 1].Id) close[kept++] = close[i];
        close.RemoveRange(kept, close.Count - kept);
        return close;
    }

    /// <summary>A vontade de ir hoje, sem contar a saudade: o afeto de quem visita (ou o dever de parente), menos a mágoa, vezes a distância. A vítima do caso e quem o denunciou não vão.</summary>
    internal static double Will(WorldState world, VisitRules rules, Custody held, Npc visitor, Npc prisoner)
    {
        if (!Able(world, visitor) || visitor.City != prisoner.City || Encounters.Current(world, visitor.Id.Value) is not null) return 0;
        long id = visitor.Id.Value;
        if (held.Victim == id || held.Accuser == id) return 0;
        if (world.Crime!.Cases.Find(c => c.Id == held.CaseId) is { } crime && (crime.Victim == id || crime.ReportedBy == id)) return 0;
        double affection = world.FindRelationship(visitor.Id, prisoner.Id)?.Affection ?? 0;
        if (visitor.Household is { } home && home == prisoner.Household || RelationshipSystem.IsKin(visitor, prisoner)) affection = Math.Max(affection, rules.KinDuty);
        if (world.Crime.GrudgeOf(visitor.Id.Value, prisoner.Id.Value) is { } grudge)
            affection -= Violence.Intensity(world.CrimeRules!.Violence, grudge, world.CurrentDate.TotalHours, world.Calendar.HoursPerDay);
        if (affection <= 0) return 0;
        var from = HomeOf(world, visitor)?.Location ?? visitor.CurrentLocation;
        long hours = WaterErrand.Hours(world, from, new CellCoord(held.X, held.Y));
        return hours > rules.MaxWalkHours ? 0 : rules.WillPerDay * affection / 100.0 * rules.MaxWalkHours / (rules.MaxWalkHours + hours);
    }

    /// <summary>Pode ir: adulto, livre, de pé e sem ordem do jogador.</summary>
    internal static bool Able(WorldState world, Npc npc) =>
        npc.IsAlive && npc.ControlledAction is null && !world.IsHeld(npc.Id)
        && world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) is LifeStage.Adult or LifeStage.Elder
        && !LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id);

    // --- a ida (Encounters chama) ---

    /// <summary>A pessoa segue presa e, para quem não saiu ainda, a cela segue aberta hoje.</summary>
    internal static bool StillNeeded(WorldState world, Encounter e) =>
        Visitable(world, e.Person) is not null && (e.Stage != EncounterStage.Waiting || world.CurrentDate.TotalHours < e.DueTick);

    /// <summary>Sai: de casa, com a comida que sobra na despensa; de outro lugar, de mãos vazias.</summary>
    internal static void SetOut(WorldState world, Npc npc, Encounter e, long now)
    {
        var rules = Rules(world)!;
        e.Units = Spare(world, rules, npc);
        if (e.Units > 0)
        {
            var food = Food(world);
            if (HomeOf(world, npc)!.Withdraw(food, e.Units).IsSuccess) world.Invention!.Carry(npc.Id.Value, food.Id, (int)e.Units);
            else e.Units = 0;
        }
        e.Stage = EncounterStage.Carrying;
        e.DueTick = now + rules.MaxWalkHours + PatienceHours;
    }

    private static long Spare(WorldState world, VisitRules rules, Npc npc)
    {
        if (world.Invention is null || world.InventionRules is not { } inv || HomeOf(world, npc) is not { } home
            || !LivingWorld.Simulation.Economy.Supply.WaterFetch.NearHome(world, npc, home)) return 0;
        var food = Food(world);
        long spare = home.Stock.GetValueOrDefault(food) - (long)home.Members.Count * rules.ReserveDays;
        long room = LivingWorld.Simulation.Invention.PersonalCarry.RoomOf(world, npc).WeightG / Math.Max(1, inv.UnitGramsOf(food.Id));
        return Math.Max(0, Math.Min(rules.FoodUnits, Math.Min(spare, room)));
    }

    /// <summary>Na cela: a comida passa das mãos de quem trouxe para a cesta do preso, e os dois se veem.</summary>
    internal static void Deliver(WorldState world, TickContext ctx, Npc visitor, Encounter e)
    {
        if (Visitable(world, e.Person) is not { } held || world.FindNpc(new NpcId(e.Person)) is not { IsAlive: true } prisoner) return;
        var food = Food(world);
        long units = e.Units <= 0 || world.Invention is null ? 0 : Math.Min(e.Units, world.Invention.CarriedQuantity(visitor.Id.Value, food.Id));
        if (units > 0)
        {
            world.Invention!.Carry(visitor.Id.Value, food.Id, -(int)units);
            held.FoodLeft += units;
        }
        Meet(world, visitor, prisoner, ctx.CurrentTick);
        ctx.LogEvent(WorldEventKind.PrisonVisited, $"{visitor.Id.Value}|{prisoner.Id.Value}|{units}|{held.CaseId}", Theft.SourceName);
    }

    /// <summary>Os dois se viram: o laço de cada lado se renova como o de quem convive, a falta de gente e a solidão caem.</summary>
    private static void Meet(WorldState world, Npc visitor, Npc prisoner, long now)
    {
        var rules = world.FamilyRules;
        foreach (var (from, to) in new[] { (visitor, prisoner), (prisoner, visitor) })
        {
            if (rules.Bonds is { } bonds) RelationshipSystem.Bond(world, rules, bonds, now, from, to, from.Household is { } h && h == to.Household);
            else
            {
                var bond = world.GetOrCreateRelationship(new RelationshipKey(from.Id, to.Id), now);
                bond.ApplyEvent(RelationshipEventType.Cohabitation, rules);
                bond.MarkContact(now);
            }
            from.SetSocial(100, now);
        }
        Seen(world, visitor, prisoner, now);
    }

    /// <summary>A visita aconteceu: conta o dia e alivia os dois. A conversa do jogador com quem está preso também conta (o laço é o da conversa).</summary>
    internal static void Seen(WorldState world, Npc visitor, Npc prisoner, long now)
    {
        if (Rules(world) is not { } rules || Visitable(world, prisoner.Id.Value) is not { } held || world.IsHeld(visitor.Id)) return;
        held.LastVisitTick = now;
        PsycheMechanic.Feel(world, visitor, now, default, loneliness: -rules.Relief);
        PsycheMechanic.Feel(world, prisoner, now, new LifeEventImpact(0, Joy: 0.1), loneliness: -rules.Relief);
    }

    // --- a cesta ---

    /// <summary>A prisão acabou: o que sobrou na cesta vai para a casa do preso; sem casa, para as mãos dele.</summary>
    internal static void GiveBackFood(WorldState world, Custody held)
    {
        if (held.FoodLeft <= 0) return;
        var food = Food(world);
        var home = world.FindNpc(new NpcId(held.Npc)) is { } npc ? HomeOf(world, npc) : null;
        if (home is not null) home.Deposit(food, held.FoodLeft);
        else world.Invention!.Carry(held.Npc, food.Id, (int)held.FoodLeft);
        held.FoodLeft = 0;
    }

    private static ResourceType Food(WorldState world) => new(world.EconomyRules.FoodResourceId);

    private static Household? HomeOf(WorldState world, Npc npc) => npc.Household is { } h && world.FindHousehold(h) is { IsHomeless: false } home ? home : null;
}
