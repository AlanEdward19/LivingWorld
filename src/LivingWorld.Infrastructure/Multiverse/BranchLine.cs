using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.Repositories;

namespace LivingWorld.Infrastructure.Multiverse;

/// <summary>Um ramo dentro do arquivo do universo raiz e o caminho até ela (ADR-0009, ADR-0068). A filha guarda só o que divergiu: a
/// base dos primeiros diffs é a da mãe, achada subindo por <paramref name="parent"/>. A mãe segue livre: se ela regravar por cima a
/// base de uma filha (só possível no instante exato da divergência), a base antiga vai antes para a <b>prateleira</b> da filha, uma
/// linha sob o ramo negativo dela.</summary>
public sealed class BranchLine(IBranchRepository repository, BranchId branch, BranchLine? parent = null, long? divergeTick = null)
{
    private readonly List<BranchLine> _children = [];

    public IBranchRepository Repository => repository;
    public BranchId Branch => branch;
    public BranchLine? Parent => parent;
    public long? DivergeTick => divergeTick;

    private BranchId Shelf => new(-branch.Value);

    /// <summary>A base gravada em <paramref name="tick"/> como este ramo a vê: prateleira, bloco completo próprio, ou a da mãe.</summary>
    public byte[]? LoadBase(long tick)
    {
        if (parent is null) return repository.LoadSnapshotAt(branch, tick)?.Binary;
        if (repository.LoadSnapshotAt(Shelf, tick)?.Binary is { } kept) return kept;
        if (repository.LoadSnapshotAt(branch, tick) is { BaseTick: null, Binary: { } own }) return own;
        return tick <= divergeTick ? parent.LoadBase(tick) : null;
    }

    public BranchLine Child(BranchId child, long tick)
    {
        var line = new BranchLine(repository, child, this, tick);
        _children.Add(line);
        return line;
    }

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

    public long OwnBytes() => repository.SnapshotBytes(branch) + (parent is null ? 0 : repository.SnapshotBytes(Shelf));

    public void Delete()
    {
        repository.DeleteBranch(branch);
        if (parent is null) return;
        repository.DeleteBranch(Shelf);
        parent.Forget(this);
    }
}
