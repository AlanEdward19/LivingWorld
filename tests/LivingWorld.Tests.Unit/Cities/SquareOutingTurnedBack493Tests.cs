using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Shared;
using static LivingWorld.Tests.Unit.Cities.Playtest13Tests;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>Achado do PR #494 (#487) medido na #493: a ida ao largo do passatempo (#297) que, chegando lá, virou outra (voltar para deitar) seguia "a caminho" no livro, e cada volta
/// para casa era de novo a saída (<c>PastimeOuting.HeadsOut</c> troca o cuidado pela ida): o Seu Tomás (saúde 0, #423) ia e voltava entre a casa e o largo (12,12) a cada 10 min por horas.
/// O resto do vaivém (a ida à toa ao largo sem o passatempo, dormir lá e à toa em casa) é a #495 (<c>IdleSquare495Tests</c>).</summary>
public class SquareOutingTurnedBack493Tests
{
    /// <summary>O pior dia do Seu Tomás em <paramref name="days"/> dias do sandbox: as chegadas e saídas do largo (<c>Moves</c>) e as voltas dele para casa sem nada a fazer lá (<c>Empty</c>: a saída do
    /// largo que chega em casa sem começar um uso, o vaivém da #493). #503: a volta que começa um uso da casa (o vaso, a refeição) tem motivo e não é o vaivém (a ida ao largo logo antes da
    /// necessidade é a #508).</summary>
    internal static (int Moves, int Empty) WorstDay(ulong seed, int days)
    {
        var run = Couple(body: false, 7, seed);
        var tomas = run.World.Npcs.Single(n => n.Name == "Seu Tomás");
        var square = new CellCoord(12, 12);
        var home = run.World.FindHousehold(tomas.Household!.Value)!.Location;
        var moves = new Dictionary<long, int>();
        var empty = new Dictionary<long, int>();
        var prev = tomas.CurrentLocation;
        Live(run, days, world =>
        {
            var at = tomas.CurrentLocation;
            if (at != prev && (at == square || prev == square))
            {
                long day = world.CurrentDate.TotalMilliseconds / WorldMillis.PerHour / 24;
                moves[day] = moves.GetValueOrDefault(day) + 1;
                if (prev == square && at == home && tomas.BodyTask is not { Use: not null }) empty[day] = empty.GetValueOrDefault(day) + 1;
            }
            prev = at;
        });
        return (moves.Count == 0 ? 0 : moves.Values.Max(), empty.Count == 0 ? 0 : empty.Values.Max());
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_square_outing_ends_when_the_way_turns_into_going_back_to_bed()
    {
        var (moves, empty) = WorstDay(99, 56);
        Assert.True(empty <= 2, $"pior dia: {empty} voltas do largo para casa sem nada a fazer lá"); // o vaivém da #493 (antes 34 movimentos no dia 48: de 10 em 10 min por mais de 2 h, cada volta sem nada a fazer em casa)
        Assert.True(moves <= 8, $"pior dia: {moves} idas e voltas ao largo"); // #503: o teto de tudo (2 antes da #503; 6 no dia 38 da trajetória nova: o vaso e o desjejum, cada volta com motivo)
    }
}

