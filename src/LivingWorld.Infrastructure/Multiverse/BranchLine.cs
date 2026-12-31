using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Infrastructure.Repositories;
using LivingWorld.Simulation.Multiverse;

namespace LivingWorld.Infrastructure.Multiverse;

/// <summary>Um ramo dentro do arquivo do universo raiz e o caminho até ela (ADR-0009, ADR-0068). A filha guarda só o que divergiu: a
/// base dos primeiros diffs é a da mãe, achada subindo por <paramref name="parent"/>. A mãe segue livre: se ela regravar por cima a
/// base de uma filha (só possível no instante exato da divergência), a base antiga vai antes para a <b>prateleira</b> da filha, uma
/// linha sob o ramo negativo dela. O arquivo frio (<paramref name="cold"/>) segue a mesma ideia: os mortos de antes da divergência são lidos
/// do da mãe.</summary>
public sealed class BranchLine(IBranchRepository repository, BranchId branch, BranchLine? parent = null, long? divergeTick = null,
    ColdTierPersistence? cold = null)
{
    private readonly List<BranchLine> _children = [];

    public IBranchRepository Repository => repository;
    public BranchId Branch => branch;
    public BranchLine? Parent => parent;
    public long? DivergeTick => divergeTick;

    /// <summary>#1466: instantes que a poda nunca apaga, porque alguém pediu para poder voltar a eles.</summary>
    public IReadOnlyList<long> Kept { get; set; } = [];

    private BranchId Shelf => new(-branch.Value);

    /// <summary>A base gravada em <paramref name="tick"/> como este ramo a vê: prateleira, bloco completo próprio, ou a da mãe.</summary>
    public byte[]? LoadBase(long tick) => FindBase(tick).Block;

    /// <summary>A base e se ela é deste ramo (falso: da mãe, ou da prateleira que a guarda por ela).</summary>
    internal (byte[]? Block, bool Own) FindBase(long tick)
    {
        if (parent is null) return (repository.LoadSnapshotAt(branch, tick)?.Binary, true);
        if (repository.LoadSnapshotAt(Shelf, tick)?.Binary is { } kept) return (kept, false);
        if (repository.LoadSnapshotAt(branch, tick) is { BaseTick: null, Binary: { } own }) return (own, true);
        return (tick <= divergeTick ? parent.LoadBase(tick) : null, false);
    }

    /// <summary>Os arquivos frios que este ramo lê: o dele e os das linhas de cima, cada um até a divergência.</summary>
    internal IReadOnlyList<ColdBlock> ReadCold()
    {
        var blocks = new List<ColdBlock>();
        if (cold is null) return blocks;
        blocks.Add(new ColdBlock(cold.ReadBytes(), long.MaxValue));
        if (parent is not null)
            blocks.AddRange(parent.ReadCold().Select(b => b with { UpToTick = Math.Min(b.UpToTick, divergeTick ?? long.MaxValue) }));
        return blocks;
    }

    public BranchLine Child(BranchId child, long tick, ColdTierPersistence? childCold = null)
    {
        var line = new BranchLine(repository, child, this, tick, childCold);
        Attach(line);
        return line;
    }

    /// <summary>A linha <paramref name="child"/>, montada à parte, passa a existir para a mãe (que guarda e não poda o que ela usa).</summary>
    public void Attach(BranchLine child) => _children.Add(child);

    public void Forget(BranchLine child) => _children.Remove(child);

    /// <summary>Chamado antes de este ramo gravar um bloco completo em <paramref name="tick"/>: guarda a base de quem divergiu aí.</summary>
    internal void KeepBaseForForksAt(long tick)
    {
        foreach (var child in _children)
        {
            if (child.DivergeTick != tick || repository.LoadSnapshotAt(child.Shelf, tick) is not null) continue;
            if (repository.LoadSnapshotAt(child.Branch, tick) is not { BaseTick: { } baseTick } || baseTick != tick) continue;
            if (child.LoadBase(tick) is { } block)
                repository.SaveSnapshotWithEvents(child.Shelf, tick, string.Empty, string.Empty, string.Empty, [], block);
        }
    }

    /// <summary>Todos os instantes a que dá para voltar a partir deste ramo: os próprios e, antes da divergência, os da mãe; cada um
    /// com o ramo que o guarda.</summary>
    public IReadOnlyList<(long Tick, BranchLine Owner)> Instants()
    {
        var own = repository.SnapshotTicks(branch).Select(t => (t, this));
        return parent is null ? own.ToList() : [.. parent.Instants().Where(i => i.Tick < divergeTick), .. own];
    }

    /// <summary>Apaga os instantes que <see cref="InstantGrid.Keeps"/> dispensa. Ficam sempre o primeiro, o último, os de onde saiu uma linha e
    /// toda base de que um instante guardado (daqui ou de uma linha de baixo) ainda depende.</summary>
    internal void Prune(WorldCalendar calendar, InstantRules rules, long now, long? baseInUse)
    {
        var rows = repository.SnapshotIndex(branch);
        var needed = new HashSet<long> { rows[0].Tick, rows[^1].Tick };
        needed.UnionWith(Kept);
        if (baseInUse is { } inUse) needed.Add(inUse);
        AddNeeds(needed);
        foreach (var (tick, baseTick) in rows.Where(r => needed.Contains(r.Tick) || InstantGrid.Keeps(calendar, rules, r.Tick, now)).ToArray())
        {
            needed.Add(tick);
            if (baseTick is { } from) needed.Add(from);
        }
        var gone = rows.Where(r => !needed.Contains(r.Tick)).Select(r => r.Tick).ToArray();
        if (gone.Length > 0) repository.DeleteSnapshots(branch, gone);
    }

    private void AddNeeds(HashSet<long> needed)
    {
        foreach (var child in _children)
        {
            needed.Add(child.DivergeTick!.Value);
            foreach (var (_, baseTick) in repository.SnapshotIndex(child.Branch))
                if (baseTick is { } from) needed.Add(from);
            child.AddNeeds(needed);
        }
    }

    public long OwnBytes() => repository.SnapshotBytes(branch) + (parent is null ? 0 : repository.SnapshotBytes(Shelf));

    public void Delete()
    {
        repository.DeleteBranch(branch);
        if (parent is null) return;
        repository.DeleteBranch(Shelf);
        parent.Forget(this);
    }
}
