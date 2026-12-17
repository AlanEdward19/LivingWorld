using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Players;

// Parte de PlayerService — a criança pequena crescer com o tempo acelerado (#220, AD-369).
public sealed partial class PlayerService
{
    /// <summary>#220 (AD-369): a criança pequena (menos de <see cref="CharacterRoles.PlayableAge"/> anos) cresce com o tempo acelerado até
    /// <paramref name="untilMs"/> (o próximo aniversário ou a idade jogável, <see cref="PlayerBody.TargetMs"/>). É o pulo de tempo de quem
    /// joga sozinho (ADR-0050, decisão 3), com o corpo levado pela própria vontade, como qualquer criança: come, dorme, chora e é cuidada
    /// pela casa. Acaba na hora pedida, por golpe, fogo, fome ou sede críticas, outro jogador chegando ou o jogador agindo; quem cuida
    /// a chamar não acaba (é a vida dela). Com outro jogador no mundo não há pulo: a criança vive no ritmo de todos, com as ações que os
    /// marcos dela permitem (<see cref="PlayerBody"/>).</summary>
    public Result<Unit> Grow(WorldState world, string playerId, long? untilMs)
    {
        if (Refusal(world, playerId) is { } refused) return refused;
        var npc = PlayerCommands.ControlledBy(world, playerId)!;
        if (!PlayerBody.IsSmallChild(world, npc))
            return Result<Unit>.Fail($"{PlayerCommands.Conflict} crescer acelerado é da criança pequena: com {CharacterRoles.PlayableAge} anos o dia já é seu");
        long now = world.CurrentDate.TotalMilliseconds, playable = PlayerBody.PlayableAtMs(npc);
        if (untilMs is not { } until || until <= now || until > playable)
            return Result<Unit>.Fail($"grow: até um instante entre agora e os {CharacterRoles.PlayableAge} anos");
        var acted = PlayerCommands.Act(world, npc.Id, playerId, null); // a vontade da própria criança conduz o corpo enquanto ela cresce
        if (!acted.IsSuccess) return acted;
        Skip = new TimeSkip(playerId, npc.Id.Value, false, until, world.CurrentDate.TotalHours, npc.Health, Grow: true);
        LastWakeReason = null;
        Record(world, playerId, PlayerCommandKind.Grow, npc.Id.Value,
            new PlayerCommandRecord(0, 0, playerId, PlayerCommandKind.Grow, UntilMs: until));
        return Result<Unit>.Ok(Unit.Value);
    }
}
