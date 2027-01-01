using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Players;
using StudyFigures = LivingWorld.Simulation.Extraordinary.Study.StudyFigures;
using Who = LivingWorld.Simulation.Extraordinary.Culture.PowerLegendsLoader.Who;

namespace LivingWorld.Tests.Unit.Extraordinary.Study;

/// <summary>#1371: as fotos que se mexem: quem sai no jornal, no cartaz e na moldura, e para quem.</summary>
public partial class PowerStudyTests
{
    [Fact]
    public void The_paper_shows_who_the_news_is_about_and_the_nameless_one_has_no_face()
    {
        var s = new Scene();
        var w = s.World;
        s.Clock.Run(w, 2);
        var seen = StudyPictures.Of(w, [])!;
        var head = StudyFigures.Of(w, Who.Head)!;
        var lord = StudyFigures.Of(w, Who.Lord)!;
        Assert.Equal(Society(w).Paper!.Name, seen.Paper);
        Assert.Contains(seen.Stories, p => p.Who == head.Id.Value && p.Text.Contains(head.Name) && p.DaysAgo == 0);
        Assert.Equal(head.Id.Value, seen.Portraits[0]);
        var mask = Assert.Single(seen.Wanted);
        Assert.True(mask is { Masked: true, Who: null } && !mask.Text.Contains(lord.Name));
        Assert.DoesNotContain(seen.Stories, p => p.Who == lord.Id.Value);
        Assert.Null(StudyPictures.Of(w, StudyVeil.HiddenFrom(w, s.Outsider))); // quem é de fora não acha nada disso
    }

    [Fact]
    public void Who_is_accused_is_on_the_wall_until_the_council_judges_them()
    {
        var s = new Scene();
        var w = s.World;
        s.Clock.Run(w, 2);
        var council = Society(w).Council!;
        StudyCouncils.Accuse(w, s.Ctx, council, s.Hero, council.Forbidden[0], 3);
        var poster = Assert.Single(StudyPictures.Of(w, [])!.Wanted, p => p.Who == s.Hero.Id.Value);
        Assert.Equal(Society(w).Gallery!.Wanted, poster.Title);
        Assert.Contains(s.Hero.Name, poster.Text);
        StudyCouncils.Judge(w, s.Ctx, council);
        var after = StudyPictures.Of(w, [])!;
        Assert.DoesNotContain(after.Wanted, p => p.Who == s.Hero.Id.Value);
    }

    [Fact]
    public void The_boards_hang_on_free_street_by_the_doors_the_data_names()
    {
        var w = new Scene().World;
        var gallery = Society(w).Gallery!;
        var walls = StudyPictures.Of(w, [])!.Walls;
        Assert.NotEmpty(walls);
        Assert.Equal(walls.Count, walls.Distinct().Count());
        Assert.All(walls, wall =>
        {
            Assert.Null(PlayerGround.At(w, new CellCoord(wall.X, wall.Y)));
            var behind = PlayerGround.At(w, new CellCoord(wall.X - wall.TurnX, wall.Y - wall.TurnY))!.Value.Building;
            Assert.Contains(w.Workplaces, p => p.Building == behind.Id && gallery.Walls.Contains(p.LocationType.Id));
        });
    }

    [Fact]
    public void Every_key_lies_at_both_ends_and_each_piece_of_news_survives_a_save()
    {
        var s = new Scene();
        s.Clock.Run(s.World, 2);
        var before = StudyPictures.Of(s.World, [])!;
        Assert.Equal(Society(s.World).Portkeys!.Keys.Count * 2, before.Keys.Count);
        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(s.World));
        Assert.Equal(before.Stories, StudyPictures.Of(reopened, [])!.Stories);
    }
}
