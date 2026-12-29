using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Invention;

/// <summary>#61: decide, quando um design nasce, se é outra invenção ou variação de uma viva da mesma função (<see cref="NoveltyRules"/>).
/// Quem lê: o nome (a variação leva o da invenção) e o ensino (quem sabe uma aprende a outra sem estranhar).</summary>
internal static class DesignNovelty
{
    /// <summary>Chamado com a função do design já marcada.</summary>
    public static void Register(WorldState world, Design design)
    {
        if (world.NoveltyRules is not { } rules || world.Invention is not { } ledger || ledger.IsVariation(design.Id)) return;
        byte function = ledger.FunctionOf(design.Id);
        int best = int.MaxValue, root = 0;
        var seen = new HashSet<int>();
        foreach (var known in ledger.Designs) // em ordem de nascimento: no empate vale a mais antiga
        {
            if (known.Id == design.Id || ledger.FunctionOf(known.Id) != function) continue;
            if (!seen.Add(ledger.RootOf(known.Id))) continue; // só a mais antiga viva da linhagem: senão variação de variação iria longe com o mesmo nome
            int difference = rules.Between(known.Parts, design.Parts);
            if (difference < best) (best, root) = (difference, ledger.RootOf(known.Id));
        }
        if (best < rules.Threshold && root != design.Id) ledger.MarkVariation(new DesignVariation(design.Id, root, best));
    }
}
