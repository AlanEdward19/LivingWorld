using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>Achado do PR #494 (#487) medido na #493: a ida ao largo do passatempo (#297) que, chegando lá, virou outra (voltar para deitar) seguia "a caminho" no livro, e cada volta
/// para casa era de novo a saída (<c>PastimeOuting.HeadsOut</c> troca o cuidado pela ida): o Seu Tomás (saúde 0, #423) ia e voltava entre a casa e o largo (12,12) a cada 10 min por horas.
/// O resto do vaivém (a ida à toa ao largo sem o passatempo, dormir lá e à toa em casa) é a #495 (<c>IdleSquare495Tests</c>).</summary>
public class SquareOutingTurnedBack493Tests
{
    /// <summary>O pior dia (chegadas e saídas do largo) do Seu Tomás em <paramref name="days"/> dias do sandbox.</summary>
    internal static int WorstDay(ulong seed, int days, Action<System.Text.Json.Nodes.JsonObject>? edit = null)
    {
        var run = Couple(body: false, 7, seed, edit);
        var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
        var square = new CellCoord(12, 12);
        var perDay = new Dictionary<long, int>();
        var prev = tomas.CurrentLocation;
        Live(run, days, world =>
        {
            var at = tomas.CurrentLocation;
            if (at != prev && (at == square || prev == square))
            {
                long day = world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour / 24;
                perDay[day] = perDay.GetValueOrDefault(day) + 1;
            }
            prev = at;
        });
        return perDay.Count == 0 ? 0 : perDay.Values.Max();
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_square_outing_ends_when_the_way_turns_into_going_back_to_bed()
    {
        int worst = WorstDay(99, 56);
        Assert.True(worst <= 4, $"pior dia: {worst} idas e voltas ao largo"); // antes 34 (dia 48: o passatempo do domingo, de 10 em 10 min por mais de 2 h); 12 sem a #495 (dia 55, a água cortada); agora 2
    }
}
