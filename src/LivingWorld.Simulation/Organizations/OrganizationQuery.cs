using LivingWorld.Domain.Organizations;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Organizations;

public sealed record OrganizationMemberView(long NpcId, string Name, string Role, long JoinedAtTick);

/// <summary>Um líder da linha; <see cref="UntilTick"/> nulo = é o atual.</summary>
public sealed record OrganizationLeaderView(long NpcId, string? Name, long FromTick, long? UntilTick);

/// <summary>Uma organização: quem está nela, quem lidera e liderou, a caixa e o nome na cidade (0 a 100). <see cref="EndedAtTick"/>
/// preenchido: acabou, e isto é a lápide.</summary>
public sealed record OrganizationView(long Id, string Type, string CityId, int? Profession, long FoundedAtTick, long? EndedAtTick,
    long? LeaderId, long Treasury, double Reputation, IReadOnlyList<long> Founders, IReadOnlyList<OrganizationMemberView> Members,
    IReadOnlyList<OrganizationLeaderView> Leaders);

/// <summary>Leitura pública das organizações (#116): só olha.</summary>
public static class OrganizationQuery
{
    public const string Disabled = "Organizations: o mundo não tem o bloco de organizações";
    public const string Unknown = "Organization: não existe";

    public static Result<IReadOnlyList<OrganizationView>> All(WorldState world, bool ended = false) =>
        world.Organizations is not { } ledger ? Result<IReadOnlyList<OrganizationView>>.Fail(Disabled)
            : Result<IReadOnlyList<OrganizationView>>.Ok([.. ledger.All.Where(o => ended || o.IsActive).Select(o => ViewOf(world, o))]);

    public static Result<OrganizationView> Of(WorldState world, long id) =>
        world.Organizations?.Find(id) is { } organization ? Result<OrganizationView>.Ok(ViewOf(world, organization))
            : Result<OrganizationView>.Fail(world.Organizations is null ? Disabled : Unknown);

    private static OrganizationView ViewOf(WorldState world, Organization o) => new(
        o.Id, o.Type, o.City.ToString(), o.Profession, o.FoundedAtTick, o.EndedAtTick, o.CurrentLeader, o.Treasury.Amount,
        Math.Round(o.Reputation, 1), o.Founders,
        [.. o.Members.Select(m => new OrganizationMemberView(m.Npc, NameOf(world, m.Npc) ?? "", m.Role, m.JoinedAtTick))],
        [.. o.Leaders.Select(l => new OrganizationLeaderView(l.Npc, NameOf(world, l.Npc), l.FromTick, l.UntilTick))]);

    private static string? NameOf(WorldState world, long npc) => world.FindNpc(new NpcId(npc))?.Name;
}
