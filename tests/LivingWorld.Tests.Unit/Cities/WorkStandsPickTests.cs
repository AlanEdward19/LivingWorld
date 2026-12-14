using LivingWorld.Domain.Geography;
using LivingWorld.Simulation.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#469 (AD-345): a turma que chega ao posto na mesma hora escolhe com a marca de "até aqui todos têm gente"; a escolha é a
/// mesma da conta inteira, um por posto (a lavoura) ou com lotação.</summary>
public class WorkStandsPickTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    public void Picking_many_in_a_row_with_the_mark_chooses_like_the_plain_pick(int limit)
    {
        var stands = Enumerable.Range(0, 12).Select(i => new CellCoord(i % 4, i / 4)).ToArray();
        var crowd = new Dictionary<CellCoord, int> { [stands[2]] = 1, [stands[5]] = 2 };
        var plain = new List<CellCoord?>();
        var marked = new List<CellCoord?>();
        int from = 0;
        for (int k = 0; k < 40; k++)
        {
            plain.Add(WorkStands.Pick(stands, crowd, limit));
            marked.Add(WorkStands.Pick(stands, crowd, limit, ref from));
            if (plain[^1] is { } stand) crowd[stand] = crowd.GetValueOrDefault(stand) + 1;
        }

        Assert.Equal(plain, marked);
    }
}
