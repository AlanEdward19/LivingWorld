using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Behavior.Needs;
using LivingWorld.Domain.Crime;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Queries;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Behavior.Needs;

/// <summary>#147: as necessidades de dentro de quem não leva a vida de todo dia: o preso, quem parou de trabalhar e quem o jogador conduz.</summary>
public class InnerNeedsLivesTests
{
    private const string Village = "vila-pequena";

    private static int IndexOf(WorldState world, string id) => Array.FindIndex(world.NeedsRules.Catalog!.Tables.Inner, n => n.Id == id);

    private static int Level(WorldState world, Npc npc, string id) => npc.InnerNeeds!.Levels()[IndexOf(world, id)];

    private static void SetAll(WorldState world, Npc npc, int points)
    {
        var state = npc.InnerNeeds!;
        state.Levels().Fill(points * 1000);
        int low = 0;
        for (int i = 0; i < state.Count; i++)
            if (points * 1000 < world.NeedsRules.Catalog!.Tables.Low[i]) low |= 1 << i;
        state.Low = low;
    }

    private static Npc Adult(WorldState world, Func<Npc, bool>? also = null) => world.AliveNpcIndex.Alive
        .First(n => n.InnerNeeds is not null && n.AgeYears(world.CurrentDate) is > 20 and < 45 && n.Household is not null && also?.Invoke(n) != false);

    /// <summary>O preso espera no largo da vila e a cela não é o largo: a segurança e o pertencer dele caem dia a dia, e nem no zero ele sai para atendê-las.</summary>
    [Fact]
    public void The_jailed_lose_safety_and_belonging_and_never_leave_the_cell_for_them()
    {
        var (world, clock) = MenuWorlds.Load(Village, 3);
        clock.Run(world, 5 * world.Calendar.HoursPerDay);
        var npc = Adult(world);
        SetAll(world, npc, 60);
        long now = world.CurrentDate.TotalHours;
        var cell = world.FindActiveCity(npc.City)!.Location;
        CourtCustody.Put(world, npc, CustodyKind.Sentence, 0, cell, now + 400L * world.Calendar.HoursPerDay, now);
        for (int hour = 0; hour < 8 * world.Calendar.HoursPerDay; hour++)
        {
            clock.Run(world, 1);
            if (hour > 0) Assert.Equal(cell, npc.CurrentLocation);
        }
        Assert.True(npc.IsAlive);
        Assert.Equal(NeedPlace.Held, InnerNeeds.PlaceOf(world, npc, ActionType.Idle));
        Assert.True(Level(world, npc, "safety") < 10_000, $"segurança {Level(world, npc, "safety")}");
        Assert.True(Level(world, npc, "belonging") < 30_000, $"pertencer {Level(world, npc, "belonging")}");
    }

    /// <summary>Parar de trabalhar porque o corpo não dá mais não leva propósito e estima ao zero; o neto em casa, o que ele ensina e a visita os enchem.</summary>
    [Fact]
    public void Who_stopped_working_keeps_purpose_and_a_grandchild_or_a_visit_raises_it()
    {
        double idle = After(retired: false, grandchild: false), stopped = After(retired: true, grandchild: false), grandparent = After(retired: true, grandchild: true);
        Assert.True(idle < 5_000, $"sem trabalho nem velhice: {idle}");
        Assert.True(stopped > 40_000, $"parou de trabalhar: {stopped}");
        Assert.True(grandparent > stopped + 10_000, $"com o neto em casa: {grandparent}, sem: {stopped}");

        double After(bool retired, bool grandchild)
        {
            var (world, elder, _) = Elder(grandchild);
            if (retired) world.HouseholdCareBook.EnsureElder(elder.Id.Value, 0).Dependent = true;
            SetAll(world, elder, 50);
            elder.SetCurrentAction(ActionType.Idle, 0);
            InnerNeeds.Lived(elder);
            for (int day = 0; day <= 30; day++)
                InnerNeeds.Settle(world, world.NeedsRules.Catalog!.Tables, elder, (long)day * world.Calendar.HoursPerDay * WorldMillis.PerHour);
            return Level(world, elder, "purpose");
        }
    }

    [Fact]
    public void A_visit_at_home_feeds_purpose_and_esteem_and_the_same_talk_in_the_street_does_not()
    {
        var (world, elder, home) = Elder(grandchild: false);
        var visitor = Adult(world, n => n.Household != elder.Household && !RelationshipSystem.IsKin(n, elder));
        double Gain(string need)
        {
            SetAll(world, elder, 20);
            InnerNeeds.OnCompany(world, elder, visitor, 0);
            return Level(world, elder, need) - 20_000;
        }
        elder.MoveTo(new(home.Location.X + 40, home.Location.Y), 0);
        Assert.Equal((0, 0), (Gain("purpose"), Gain("esteem")));
        elder.MoveTo(home.Location, 0);
        Assert.True(Gain("purpose") > 0 && Gain("esteem") > 0);
    }

    /// <summary>Uma pessoa sem emprego e sem filho em casa, que mora com o filho de um filho (ou só).</summary>
    private static (WorldState World, Npc Elder, Household Home) Elder(bool grandchild)
    {
        var (world, _) = MenuWorlds.Load(Village, 3);
        for (int i = 0; i < world.AliveNpcIndex.Alive.Count; i++) // a primeira leitura cria os níveis
            InnerNeeds.Settle(world, world.NeedsRules.Catalog!.Tables, world.AliveNpcIndex.Alive[i], 0);
        var child = world.AliveNpcIndex.Alive.First(n => n.AgeYears(world.CurrentDate) is > 1 and < 10 && n.Household is not null);
        var elder = Adult(world, n => n.Household != child.Household);
        var parent = child.MotherId is { } mother ? world.FindNpc(mother)! : Adult(world, n => n.Id != elder.Id && n.MotherId is null && n.FatherId is null);
        world.FindHousehold(elder.Household!.Value)!.RemoveMember(elder.Id);
        var home = new Household(new HouseholdId(world.Households.Max(h => h.Id.Value) + 1), elder.CurrentLocation, elder.Id, [elder.Id], city: elder.City);
        world.AddHousehold(home);
        elder.JoinHousehold(home.Id);
        if (elder.Employer is not null) elder.Fire();
        if (grandchild)
        {
            if (child.MotherId is null) child.RecordParent(LivingWorld.Domain.Population.Sex.Female, parent.Id);
            parent.RecordParents(elder.Id, null);
            world.FindHousehold(child.Household!.Value)!.RemoveMember(child.Id);
            home.AddMember(child.Id);
            child.JoinHousehold(home.Id);
        }
        return (world, elder, home);
    }

    /// <summary>A pessoa que o jogador conduz mostra na ficha o que lhe falta, e a falta não anda nem age por ele: com tudo no zero ou tudo cheio, o corpo faz
    /// hora a hora o mesmo.</summary>
    [Fact]
    public void A_driven_body_shows_what_is_missing_and_no_need_moves_it()
    {
        var starved = Driven(0);
        var content = Driven(100);
        Assert.Equal(content.Hours, starved.Hours);

        var sheet = NpcInspectionQuery.Inspect(starved.World, starved.Npc.Id).Value!;
        Assert.Equal(starved.World.NeedsRules.Catalog!.Tables.Inner.Select(n => n.Id), sheet.CatalogNeeds!.Select(n => n.Id));
        Assert.All(sheet.CatalogNeeds!, n => Assert.False(string.IsNullOrWhiteSpace(n.Name)));
        Assert.Contains(sheet.CatalogNeeds!, n => n.Urgent);
        Assert.False(string.IsNullOrWhiteSpace(sheet.NeedHint?.Alert));
        long settled = starved.Npc.InnerNeeds!.SettledMs;
        NpcInspectionQuery.Inspect(starved.World, starved.Npc.Id);
        Assert.Equal(settled, starved.Npc.InnerNeeds!.SettledMs); // olhar não mexe

        static (WorldState World, Npc Npc, List<string> Hours) Driven(int points)
        {
            var (world, clock) = MenuWorlds.Load(Village, 3);
            clock.Run(world, 5 * world.Calendar.HoursPerDay);
            var npc = Adult(world);
            Assert.True(npc.Incarnate("jogador").IsSuccess);
            var hours = new List<string>();
            for (int hour = 0; hour < 3 * world.Calendar.HoursPerDay; hour++)
            {
                SetAll(world, npc, points);
                clock.Run(world, 1);
                hours.Add($"{npc.CurrentAction} {npc.CurrentLocation} {npc.TravelLegTo}");
            }
            return (world, npc, hours);
        }
    }

    /// <summary>Sem as de dentro no cenário, a ficha é a de sempre.</summary>
    [Fact]
    public void Without_inner_needs_the_sheet_has_none()
    {
        var (world, clock) = MenuWorlds.Load(Village, 3, NeedsProbe.Without());
        clock.Run(world, 24);
        var sheet = NpcInspectionQuery.Inspect(world, world.AliveNpcIndex.Alive[0].Id).Value!;
        Assert.Null(sheet.CatalogNeeds);
        Assert.Null(sheet.NeedHint);
    }
}
