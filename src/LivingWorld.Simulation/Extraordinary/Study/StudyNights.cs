using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Study;

/// <summary>#1371: a noite na taverna: quem sente falta de gente, e tem o que gastar, sai depois do trabalho, pelo mesmo chamado das aulas. Lá usa as peças do lugar e paga (<see cref="PlacePantry.Host"/>).</summary>
internal static class StudyNights
{
    private const string Prefix = "night:";
    private const int Friend = 20, FriendPull = 20; // de que afeto para cima alguém é companhia, e quanto ela puxa

    internal static void Hourly(WorldState world, TickContext ctx, StudyNight night, List<Npc> folk, long hour)
    {
        long day = ctx.CurrentTick / world.Calendar.HoursPerDay;
        if (hour == night.Hour - 1 && night.Days.Contains(world.Calendar.WeekdayOf(day)))
            foreach (var city in folk.Select(n => n.City).Distinct().OrderBy(c => c.Value).ToList()) Call(world, ctx, night, folk.FindAll(n => n.City == city), day);
        if (hour < night.Hour || hour >= night.Hour + night.Hours) return;
        foreach (var roster in world.PowerStudy!.Rosters)
        {
            if (roster.Class != Class(night) || roster.Day != day) continue;
            foreach (long id in roster.Students)
                if (world.FindNpc(new NpcId(id)) is { IsAlive: true, ControllerId: null } guest && StudyLessons.Building(world, night.Place, guest) is { } place && Came(world, guest, place))
                    PlacePantry.Host(world, ctx, guest, place, night.KeepCoins);
        }
    }

    /// <summary>Foi mesmo e chegou: quem desistiu, adoeceu ou só passa na porta não é servido nem paga.</summary>
    internal static bool Came(WorldState world, Npc guest, Workplace place) =>
        guest.CurrentAction is not (ActionType.Sleep or ActionType.Travel) && !CareerWork.IsAway(world, guest) && Customs.PlaceNow(world, guest) == place.Location
        && (guest.CurrentLocation == place.Location || place.Building is { } b && PlayerGround.InsideBuilding(world, guest) == b.Value);

    private static string Class(StudyNight night) => Prefix + night.Place;

    /// <summary>Uma hora antes: quem mais quer ver gente decide primeiro, e um amigo que já vai puxa o outro.</summary>
    private static void Call(WorldState world, TickContext ctx, StudyNight night, List<Npc> folk, long day)
    {
        if (folk.Count == 0 || night.Hour + night.Hours > world.Calendar.HoursPerDay || StudyLessons.Building(world, night.Place, folk[0]) is not { } place || StudyFoundations.HurtPm(world, place) >= 1000) return;
        long now = world.CurrentDate.TotalMilliseconds, until = now + (night.Hours + 1) * WorldMillis.PerHour;
        var going = new List<Npc>();
        foreach (var (npc, pull) in folk.Where(n => Free(world, night, n, place, ctx.CurrentTick, now, until)).Select(n => (Npc: n, Pull: Pull(world, n, now))).OrderByDescending(n => n.Pull).ThenBy(n => n.Npc.Id.Value))
        {
            if (going.Count == night.Seats) break;
            if (LeavesSmall(world, npc, going, now, until)) continue;
            bool company = going.Exists(g => world.Relationships.TryGetValue(new RelationshipKey(npc.Id, g.Id), out var bond) && bond.Affection >= Friend);
            if (ctx.OneShot($"study-night-{npc.Id.Value}-{day}").NextDouble() * 50_000 < night.GoPm * (pull + (company ? FriendPull : 0))) going.Add(npc);
        }

        if (going.Count == 0) return;
        string city = folk[0].City.ToString();
        var roster = world.PowerStudy!.Rosters.Find(r => r.Class == Class(night) && r.City == city);
        if (roster is null) world.PowerStudy.Rosters.Add(roster = new StudyRoster { Class = Class(night), City = city });
        (roster.Teacher, roster.Students, roster.Day) = (going[0].Id.Value, going.ConvertAll(n => n.Id.Value), day);
        world.TouchPowerStudy();
        long close = day * world.Calendar.HoursPerDay + night.Hour + night.Hours;
        foreach (var npc in going) Customs.Accept(world, npc, new Invitation(CustomKind.Lesson, place.Location.X, place.Location.Y, ctx.CurrentTick, close, 0, going[0].Id.Value));
    }

    /// <summary>De 0 a 100, com 50 no comum: metade é a falta de gente agora, metade o jeito da pessoa.</summary>
    private static double Pull(WorldState world, Npc npc, long now) =>
        ((100 - (HomeLife.Value(world, npc, "social", now) ?? 50)) + StudySocietyLife.Trait(npc, "Extroversion")) / 2;

    /// <summary>Livre hoje à noite: na idade, acordado, sem turno, sem outro chamado pela frente, que tem como ir, e com moeda além da que guarda.</summary>
    private static bool Free(WorldState world, StudyNight night, Npc npc, Workplace place, long tick, long now, long until)
    {
        if (npc.ControllerId is not null || npc.CurrentAction is ActionType.Sleep or ActionType.Work or ActionType.Travel || !Customs.CanCome(world, npc, place.Location) || Busy(world, npc, now, until) || npc.Wallet.Amount <= night.KeepCoins) return false;
        int age = npc.AgeYears(world.CurrentDate);
        if (age < night.FromAgeYears || age > night.ToAgeYears) return false;
        long midnight = tick - tick % world.Calendar.HoursPerDay + world.Calendar.HoursPerDay;
        for (var at = npc.Invitation; at is not null; at = at.Next) if (at.ToTick > tick && at.FromTick < midnight) return false;
        return !ObjectUsage.HasCriticalNeed(world, npc, now);
    }

    /// <summary>Está fora a serviço, ou o turno dela começa antes de a noite acabar.</summary>
    private static bool Busy(WorldState world, Npc npc, long now, long until) => CareerWork.IsAway(world, npc) || HomePlan.NextCommitment(world, npc, now) is { } shift && shift.Leave < until;

    /// <summary>Há em casa quem é novo demais para ficar só, e ninguém de idade fica com ele: nem quem já vai à taverna, nem quem está fora ou de saída.</summary>
    internal static bool LeavesSmall(WorldState world, Npc npc, List<Npc> going, long now, long until)
    {
        if (npc.Household is not { } h || world.FindHousehold(h) is not { } home) return false;
        int minds = (world.FamilyRules.SmallChild ?? SmallChildRules.Default).MinderFromAgeYears;
        bool small = false;
        foreach (var id in home.Members)
        {
            if (id == npc.Id || world.FindNpc(id) is not { IsAlive: true, IsAway: false } other) continue;
            if (other.AgeYears(world.CurrentDate) < minds) small = true;
            else if (!going.Contains(other) && !world.IsHeld(id) && !HouseholdCare.IsDependent(world, id) && other.CurrentAction != ActionType.Travel
                && (other.CurrentLocation == home.Location || PlayerGround.InsideBuilding(world, other) is { } inside && inside == home.Dwelling?.Value) && !Busy(world, other, now, until)) return false;
        }

        return small;
    }
}
