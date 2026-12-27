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
    public static void Call(WorldState world, TickContext ctx, CustomKind kind, Npc host, Npc? other, Household? home, long factId)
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
            if (npc.City != host.City || npc.Invitation is { } busy && busy.ToTick > from && busy.FromTick < from + custom.Hours) continue;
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
        var invitation = new Invitation(kind, place.X, place.Y, from, from + custom.Hours, id);
        for (int i = 0; i < count; i++)
            if (guests[i].Npc is { ControllerId: not null } driven) LivingWorld.Simulation.Players.LifeOfferActs.AskCustom(world, driven, invitation, host, home); // quem conduz decide se vai
            else guests[i].Npc.Invite(invitation);
    }

    /// <summary>Tem como estar em <paramref name="place"/>: solto, de pé e sem depender de cuidado nem estar de resguardo. O que é na casa dele não pede sair dela.</summary>
    private static bool CanCome(WorldState world, Npc npc, CellCoord place) =>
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
        world.RelationshipTargetsOf(npc.Id) is var targets && world.RelationshipsFrom(npc.Id) is { } rows && IndexOf(targets, toward.Id) is >= 0 and var at ? rows[at].Affection : 0;

    private static int IndexOf(IReadOnlyList<NpcId> targets, NpcId id)
    {
        for (int i = 0; i < targets.Count; i++) if (targets[i] == id) return i;
        return -1;
    }

    private static bool Kin(Npc a, Npc b) =>
        a.Id == b.Id || a.Spouse == b.Id || a.MotherId == b.Id || a.FatherId == b.Id || b.MotherId == a.Id || b.FatherId == a.Id
        || a.MotherId is { } m && m == b.MotherId || a.FatherId is { } f && f == b.FatherId;
}
