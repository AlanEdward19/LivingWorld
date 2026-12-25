using LivingWorld.Api.Visual.Scope;
using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared.Cities;
using Xunit.Abstractions;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#615: onde o motor tem o corpo é onde a tela o desenha: a ida da entrada ao posto é a pé também no motor (antes ele punha a pessoa
/// no canteiro no instante da chegada, a dezenas de metros da porta de onde ela saía na tela), e quem fica no posto depois do turno é
/// projetado nele, não na porta.</summary>
public class BodyPoint615Tests(ITestOutputHelper output)
{
    private const int StepMs = 2_000;
    private const double CellM = 1.5;

    private static double Meters((double X, double Y) a, (double X, double Y) b) => Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y)) * CellM;

    [Fact]
    public void Who_reaches_the_workplace_walks_to_the_post_without_a_jump()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        long until = world.CurrentDate.TotalMilliseconds + 2 * 3_600_000L;
        var last = new Dictionary<long, (double X, double Y)>();
        var walked = new HashSet<long>();
        double worst = 0, longest = 0;
        while (world.CurrentDate.TotalMilliseconds < until)
        {
            clock.Tick(world, StepMs);
            foreach (var npc in world.AliveNpcIndex.Alive)
            {
                long id = npc.Id.Value;
                var at = PlayerCombat.Where(world, npc);
                if (npc.Interior?.Walk is { } walk && last.TryGetValue(id, out var before))
                {
                    if (walked.Add(id)) longest = Math.Max(longest, (walk.EndMs - walk.StartMs) / 1000.0);
                    worst = Math.Max(worst, Meters(before, at));
                }
                last[id] = at;
            }
        }
        output.WriteLine($"{walked.Count} pessoas foram a pé ao posto; o maior passo em 2 s: {worst:F2} m; a caminhada mais longa: {longest:F0} s");
        Assert.True(walked.Count > 10, $"só {walked.Count} foram a um posto longe da entrada: o caso não prova nada");
        Assert.True(longest > 15, "nenhuma caminhada longa: o caso não prova nada");
        Assert.InRange(worst, 0.5, 6.0); // antes: até 44 células de uma vez
    }

    [Fact]
    public void The_screen_is_told_the_same_place_and_the_same_hours_as_the_engine()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        var scope = new VisualScope(VisualScopeKind.City, world.ActiveCities().First().Id.Value.ToString());
        int walking = 0, standing = 0, lingering = 0;
        double worst = 0;
        long until = world.CurrentDate.TotalMilliseconds + 24 * 3_600_000L;
        for (int n = 0; world.CurrentDate.TotalMilliseconds < until; n++)
        {
            clock.Tick(world, StepMs);
            bool stays = n % 10 == 0 && world.AliveNpcIndex.Alive.Any(who => who.Interior is not null && who.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Work && PlayerGround.InsideBuilding(world, who) is null);
            if (n % 150 != 0 && !stays) continue; // de 5 em 5 minutos, e quando alguém fica no posto depois do turno
            long now = world.CurrentDate.TotalMilliseconds;
            foreach (var visual in LivingScopeProjector.Build(world, scope).Npcs)
            {
                var npc = world.FindNpc(visual.Id)!;
                if (visual.Route is not null || PlayerGround.InsideBuilding(world, npc) is not null && npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Work) continue;
                (double X, double Y) drawn = (visual.Location.X + 0.5, visual.Location.Y + 0.5);
                if (visual.PostArrivalAtMs is { } end && now < end)
                {
                    drawn = BodyPoint.Along(Cells(visual.PostRoute!), visual.PostDepartedAtMs!.Value, end, now)!.Value;
                    walking++;
                }
                else standing++;
                if (npc.Interior is not null && npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Work) lingering++;
                worst = Math.Max(worst, Meters(drawn, PlayerCombat.Where(world, npc)));
            }
        }
        output.WriteLine($"a caminho do posto {walking}, parados {standing} ({lingering} no posto fora do turno); a maior distância: {worst:F2} m");
        Assert.True(walking > 0 && standing > 100 && lingering > 0, $"o caso não prova nada: {walking}, {standing}, {lingering}");
        Assert.True(worst < 1.0, $"a tela e o motor a {worst:F2} m"); // antes: 5–7 m parados, 33 m a caminho
    }

    [Fact]
    public void The_walk_survives_a_save_and_leaves_no_trace_in_who_is_not_walking()
    {
        var (world, clock) = MenuWorlds.Load("cidade-media", 4242);
        Assert.DoesNotContain("\"Walk\"", WorldSnapshot.Serialize(world));
        for (int i = 0; i < 3600 && !world.AliveNpcIndex.Alive.Any(n => n.Interior?.Walk is { } w && w.EndMs - world.CurrentDate.TotalMilliseconds > 10_000); i++)
            clock.Tick(world, StepMs);
        var walker = world.AliveNpcIndex.Alive.First(n => n.Interior?.Walk is { } w && w.EndMs - world.CurrentDate.TotalMilliseconds > 10_000);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));

        var same = restored.FindNpc(walker.Id)!;
        Assert.Equal(walker.Interior, same.Interior);
        Assert.Equal(PlayerCombat.Where(world, walker), PlayerCombat.Where(restored, same));
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(restored));
        Assert.NotEqual(walker.Interior!.Walk!.EndMs, world.CurrentDate.TotalMilliseconds);
    }

    [Fact]
    public void The_point_goes_by_length_and_not_by_the_number_of_cells()
    {
        CellCoord[] path = [new(0, 0), new(1, 0), new(2, 0), new(3, 1), new(4, 2)]; // 2 retas e 2 diagonais: 4,83 de comprimento
        var half = BodyPoint.Along(path, 0, 1000, 500)!.Value;
        Assert.Equal(2.5 + (Math.Sqrt(2) - 1) / Math.Sqrt(2), half.X, 6);
        Assert.Equal((0.5, 0.5), BodyPoint.Along(path, 0, 1000, -5)!.Value);
        var end = BodyPoint.Along(path, 0, 1000, 5000)!.Value;
        Assert.Equal(4.5, end.X, 6);
        Assert.Equal(2.5, end.Y, 6);
    }

    private static List<CellCoord> Cells(IReadOnlyList<CellCoord> corners)
    {
        var cells = new List<CellCoord> { corners[0] };
        for (int i = 1; i < corners.Count; i++)
            while (cells[^1] != corners[i])
                cells.Add(new CellCoord(cells[^1].X + Math.Sign(corners[i].X - cells[^1].X), cells[^1].Y + Math.Sign(corners[i].Y - cells[^1].Y)));
        return cells;
    }
}
