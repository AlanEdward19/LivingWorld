using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Tests.Unit.Packs;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: o que tem de valer desde a abertura do mundo, a pena do conselho ao lado da da cidade e o livro que não guarda os mortos.</summary>
public partial class PowerStudyTests
{
    [Fact]
    public void The_secret_holds_before_the_first_hour_runs()
    {
        var (w, clock) = PackFixtures.World(Period(), Pack());
        Assert.Empty(w.PowerStudy?.Rosters ?? []);
        Assert.True(StudyVeil.Any(w));
        var before = w.Npcs.ToDictionary(n => n.Id, n => StudyVeil.HiddenFrom(w, n).Count);
        Assert.Contains(before.Values, c => c > 0);
        Assert.Equal(0, before[new NpcId(0)]);
        Assert.True(StudySecrets.Hidden(w, w.Npcs.First(n => before[n.Id] > 0), Inside(w)));
        clock.Run(w, 1);
        foreach (var npc in w.Npcs.Where(n => n.IsAlive)) Assert.Equal(before[npc.Id] > 0, StudyVeil.HiddenFrom(w, npc).Count > 0);

        static CellCoord Inside(WorldState w) => w.Extraordinary.Study!.Hidden[0] is var place ? new CellCoord(place.X + 1, place.Y + 1) : default;
    }

    [Theory]
    [InlineData(400, 400)] // a da cidade é maior: o conselho não a encurta
    [InlineData(2, 0)] // a do conselho é maior: vale ela
    public void The_council_never_shortens_a_city_sentence(int cityDays, int expectedDays)
    {
        var s = new Scene();
        var (w, council) = (s.World, Society(s.World).Council!);
        var dark = Charged(s);
        long day = w.Calendar.HoursPerDay, now = s.Ctx.CurrentTick;
        CourtCustody.Put(w, dark, CustodyKind.Sentence, 7, dark.CurrentLocation, now + cityDays * day, now);
        StudyCouncils.Judge(w, s.Ctx, council);
        var held = Assert.Single(w.Crime!.Court!.Custody, c => c.Npc == dark.Id.Value);
        Assert.Equal((7L, now + (expectedDays > 0 ? expectedDays : council.JailDays * StudyPeople.Of(w, dark.Id)!.Taint) * day), (held.CaseId, held.UntilTick));
    }

    [Fact]
    public void A_charge_waits_for_who_is_not_there_and_ends_with_the_dead()
    {
        var s = new Scene();
        var (w, council) = (s.World, Society(s.World).Council!);
        var dark = Charged(s);
        CourtCustody.Put(w, dark, CustodyKind.Awaiting, 7, dark.CurrentLocation, null, s.Ctx.CurrentTick);
        StudyCouncils.Judge(w, s.Ctx, council);
        Assert.Single(w.PowerStudy!.Commons!.Charges);
        w.Crime!.Court!.Custody.Clear();
        StudyCouncils.Judge(w, s.Ctx, council);
        Assert.Empty(w.PowerStudy.Commons.Charges);
        Assert.True(w.IsHeld(dark.Id));

        StudyCouncils.Accuse(w, s.Ctx, council, s.Folk, "espinho-fundo", 8);
        s.Folk.Die(w.CurrentDate);
        StudyCouncils.Judge(w, s.Ctx, council);
        Assert.Empty(w.PowerStudy.Commons.Charges);
    }

    [Fact]
    public void The_book_forgets_the_dead_but_not_whose_children_they_left()
    {
        var s = new Scene();
        var w = s.World;
        var book = w.PowerStudy!;
        var child = w.Npcs.First(n => n.IsAlive && n.MotherId is { } m && w.FindNpc(m) is { IsAlive: true } && StudyPeople.Of(w, m) is { Kin: > 0 });
        var mother = w.FindNpc(child.MotherId!.Value)!;
        for (long id = 1_000_000; id < 1_000_500; id++) book.People[id] = new StudyPerson { Id = id, Kin = StudyFamilies.Old }; // cem anos de mortos que já saíram do mundo
        mother.Die(w.CurrentDate);
        StudyHeirs.Prune(w);
        Assert.Null(StudyPeople.Of(w, mother.Id));
        Assert.All(book.People.Keys, id => Assert.True(w.FindNpc(new NpcId(id)) is { IsAlive: true }));
        Assert.Equal(1, book.Heirs![child.Id.Value] & 1);
        Assert.True(book.Heirs.Count <= w.Npcs.Count(n => n.IsAlive));

        w.RemoveExtraordinaryCarrier(mother.Id);
        StudyPeople.Edit(w, child.Id).Kin = 0;
        StudyFamilies.Settle(w, s.Ctx, w.Extraordinary.Study!, Society(w), child);
        Assert.NotEqual(StudyFamilies.First, StudyPeople.Of(w, child.Id)!.Kin);
    }

    private static LivingWorld.Domain.Population.Npc Charged(Scene s)
    {
        var dark = Named(s.World, "Bento");
        StudyPeople.Edit(s.World, dark.Id).Taint = 1;
        StudyCouncils.Accuse(s.World, s.Ctx, Society(s.World).Council!, dark, "espinho-fundo", 8);
        return dark;
    }
}
