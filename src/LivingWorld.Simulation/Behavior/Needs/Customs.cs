using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Behavior.Needs;

/// <summary>#149: o casamento, o velório e o batizado chamam gente (<see cref="SocialCustom"/>): os da casa e os parentes de primeiro grau, quem gosta deles e os
/// vizinhos. Cada chamado guarda o convite (<see cref="Npc.Invitation"/>); na hora marcada a rotina dele é estar lá e conversar (a do turno espera), sempre abaixo
/// do corpo. Só o fato que convoca paga a busca; a decisão lê uma referência da pessoa.</summary>
internal static class Customs
{
    /// <param name="newborn">Quem se batiza: a festa é dele, e não dos pais que chamam.</param>
    public static void Call(WorldState world, TickContext ctx, CustomKind kind, Npc host, Npc? other, Household? home, long factId, Npc? newborn = null)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Customs.Count: > 0 } calendar) return;
        SocialCustom? custom = null;
        for (int i = 0; i < calendar.Customs.Count; i++) if (calendar.Customs[i].Kind == kind) custom = calendar.Customs[i];
        if (custom is null || world.FindCity(host.City) is not { } city) return;
        CellCoord place = custom.Place == CustomPlace.Home && home is { IsHomeless: false } ? home.Location : city.Location;

        int hpd = world.Calendar.HoursPerDay;
        long day = world.CurrentDate.TotalHours / hpd + custom.AfterDays;
        long from = day * hpd + (long)Math.Floor(custom.FromHour * hpd / 24.0);
        var guests = new List<(int Rank, double Order, Npc Npc)>();
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.City != host.City) continue;
            // já chamado nesse dia; o velório de um dos seus vem antes da festa de outro
            if (OnDay(npc, day, hpd) is { } had && !(kind == CustomKind.Funeral && had.Kind != CustomKind.Funeral && (Kin(npc, host) || home is not null && npc.Household == home.Id))) continue;
            if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child || !CanCome(world, npc, place)) continue;
            if (Kin(npc, host) || other is not null && Kin(npc, other) || home is not null && npc.Household == home.Id) { guests.Add((0, npc.Id.Value, npc)); continue; }
            double affection = Math.Max(AffectionOf(world, npc, host), other is null ? 0 : AffectionOf(world, npc, other));
            if (affection > 0 && affection >= custom.MinAffection) { guests.Add((1, -affection, npc)); continue; }
            if (npc.Household is not { } hh || world.FindHousehold(hh) is not { IsHomeless: false } house) continue;
            int cells = home is null ? int.MaxValue : Math.Max(Math.Abs(house.Location.X - home.Location.X), Math.Abs(house.Location.Y - home.Location.Y));
            if (cells <= custom.NeighborCells) guests.Add((2, cells, npc));
        }
        if (guests.Count < 2) return;
        guests.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.Npc.Id.Value.CompareTo(b.Npc.Id.Value));
        int count = Math.Min(guests.Count, custom.MaxGuests);
        long id = ctx.LogEvent(WorldEventKind.CustomCalled, $"{guests[0].Npc.Id.Value}|{kind}|{count}|{from}|{place.X}|{place.Y}", sourceSystem: "Customs", causeEventId: factId);
        var invitation = new Invitation(kind, place.X, place.Y, from, from + custom.Hours, id, (newborn ?? host).Id.Value, newborn is null ? other?.Id.Value ?? 0 : 0);
        for (int i = 0; i < count; i++)
            if (guests[i].Npc is { ControllerId: not null } driven) LivingWorld.Simulation.Players.LifeOfferActs.AskCustom(world, driven, invitation, host, home); // quem conduz decide se vai
            else Accept(world, guests[i].Npc, invitation);
    }

    private static Invitation? OnDay(Npc npc, long day, int hoursPerDay)
    {
        for (var at = npc.Invitation; at is not null; at = at.Next) if (at.FromTick / hoursPerDay == day) return at;
        return null;
    }

    /// <summary>A pessoa vai: um costume por dia (o novo toma o lugar do que ela tinha nesse dia), do mais próximo ao mais distante.</summary>
    internal static void Accept(WorldState world, Npc npc, Invitation invitation)
    {
        int hpd = world.Calendar.HoursPerDay;
        npc.Invite(With(npc.Invitation));

        Invitation With(Invitation? at) =>
            at is null || invitation.FromTick / hpd < at.FromTick / hpd ? invitation with { Next = at }
            : invitation.FromTick / hpd == at.FromTick / hpd ? invitation with { Next = at.Next }
            : at with { Next = With(at.Next) };
    }

    /// <summary>Quem morreu ou partiu não é mais celebrado: a festa que era por causa dele cai, para os convidados e para a proposta que alguém conduzido ainda não
    /// respondeu. O velório fica.</summary>
    public static void CallOff(WorldState world, Npc gone)
    {
        if (gone.Invitation is not null) gone.Invite(null);
        if (world.ActionCatalog.Rhythm?.Calendar is not { Customs.Count: > 0 }) return;
        long id = gone.Id.Value;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            bool celebrated = false;
            for (var at = npc.Invitation; at is not null; at = at.Next) celebrated |= at.Needs(id);
            if (celebrated) npc.Invite(Without(npc.Invitation, id));
        }
        LivingWorld.Simulation.Players.LifeOfferActs.WithdrawCustom(world, id);

        static Invitation? Without(Invitation? at, long gone) => at is null ? null : at.Needs(gone) ? Without(at.Next, gone) : at with { Next = Without(at.Next, gone) };
    }

    /// <summary>#1338: a casa do costume queimou: a festa cai; o velório vai para o largo.</summary>
    internal static void LostPlace(WorldState world, CellCoord place, CityId cityId)
    {
        if (world.ActionCatalog.Rhythm?.Calendar is not { Customs.Count: > 0 } || world.FindCity(cityId) is not { } city || city.Location == place) return;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            bool there = false;
            for (var at = npc.Invitation; at is not null; at = at.Next) there |= at.X == place.X && at.Y == place.Y;
            if (there) npc.Invite(Moved(npc.Invitation));
        }
        LivingWorld.Simulation.Players.LifeOfferActs.WithdrawCustom(world, at => at.Kind != CustomKind.Funeral && at.X == place.X && at.Y == place.Y);

        Invitation? Moved(Invitation? at) =>
            at is null ? null
            : at.X != place.X || at.Y != place.Y ? at with { Next = Moved(at.Next) }
            : at.Kind == CustomKind.Funeral ? at with { X = city.Location.X, Y = city.Location.Y, Next = Moved(at.Next) }
            : Moved(at.Next);
    }

    /// <summary>A pessoa foi chamada a um costume neste dia.</summary>
    internal static bool Called(WorldState world, Npc npc, long day) => npc.Invitation is not null && OnDay(npc, day, world.Calendar.HoursPerDay) is not null;

    /// <summary>No dia seguinte ao costume o convite some: não segue guardado com a pessoa.</summary>
    public static void Expire(WorldState world, Npc npc, long now)
    {
        int hpd = world.Calendar.HoursPerDay;
        var next = npc.Invitation;
        while (next is not null && now / hpd > next.ToTick / hpd) next = next.Next;
        if (!ReferenceEquals(next, npc.Invitation)) npc.Invite(next);
    }

    /// <summary>Tem como estar em <paramref name="place"/>: solto, de pé e sem depender de cuidado nem estar de resguardo. O que é na casa dele não pede sair dela.</summary>
    internal static bool CanCome(WorldState world, Npc npc, CellCoord place) =>
        !npc.IsAway && !world.IsHeld(npc.Id) && (npc.CurrentLocation == place
            || !LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id) && !LivingWorld.Simulation.Population.Family.HouseholdCare.StaysHome(world, npc, world.CurrentDate.TotalHours));

    /// <summary>O lugar do costume a que a pessoa foi chamada, na hora dele; nulo fora disso.</summary>
    public static CellCoord? PlaceNow(WorldState world, Npc npc)
    {
        if (npc.Invitation is not { } invitation) return null;
        long now = world.CurrentDate.TotalHours;
        if (now < invitation.FromTick || now >= invitation.ToTick) return null;
        var place = new CellCoord(invitation.X, invitation.Y);
        return CanCome(world, npc, place) ? place : null; // preso, acamado ou dependente desde o convite: não vai
    }

    private static double AffectionOf(WorldState world, Npc npc, Npc toward) =>
        world.Relationships.TryGetValue(new RelationshipKey(npc.Id, toward.Id), out var feeling) ? feeling.Affection : 0;

    private static bool Kin(Npc a, Npc b) =>
        a.Id == b.Id || a.Spouse == b.Id || a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id
        || a.MotherId is { } m && m == b.MotherId || a.FatherId is { } f && f == b.FatherId;
}
