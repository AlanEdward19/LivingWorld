using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

public static partial class SocialInteractions
{
    /// <summary>Quem está ao alcance de uma conversa de <paramref name="npc"/>: na mesma cidade, no mesmo andar e, dentro de um prédio, no mesmo prédio; a até 3 células.</summary>
    [ThreadStatic] private static List<Npc>? aroundBuffer;

    /// <remarks>#279 (15c): a lista é o buffer da thread, reaproveitado a cada chamada (o ranking do plano a pede a cada despertar de quem está à toa): quem chama a lê e não a guarda.</remarks>
    private static List<Npc> Around(WorldState world, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        var near = aroundBuffer ??= [];
        near.Clear();
        bool insideKnown = false;
        long? inside = null;
        foreach (var o in world.AliveNpcIndex.Alive)
        {
            if (o.Id == npc.Id || o.City != npc.City || !PlayerGround.SameLevel(npc, o)) continue;
            if (npc.Interior is { } mine && o.Interior is { } theirs && theirs.Building != mine.Building) continue;
            var there = PlayerGround.PoseOf(world, o);
            if (Math.Max(Math.Abs(there.X - at.X), Math.Abs(there.Y - at.Y)) > 3) continue;
            // #259/#336: um anda pela casa por célula (sem Interior no térreo: o corpo do jogador, quem acabou de chegar, quem come ou lava a louça no térreo) e o outro está num cômodo (com
            // Interior): "dentro" é o prédio de cada um (a regra do InSight), para jogador e NPC. Antes, entre dois NPCs valia o campo Interior e o casal na mesma sala não se falava
            if ((o.Interior is null) != (npc.Interior is null))
            {
                if (!insideKnown) (inside, insideKnown) = (PlayerGround.InsideBuilding(world, npc), true);
                if (PlayerGround.InsideBuilding(world, o) != inside) continue;
            }

            near.Add(o);
        }

        near.Sort((a, b) => a.Id.Value.CompareTo(b.Id.Value));
        return near;
    }

    /// <summary>#378: há alguém ao alcance de uma conversa (a mesma janela de <see cref="Around"/>: mesmo andar, mesmo prédio ou os dois fora, a até 3 células). É o que a pessoa vê de onde está.</summary>
    internal static bool AnyoneInReach(WorldState world, Npc npc) => Around(world, npc).Count > 0;

    /// <summary>#259: quem ninguém conduz procura companhia: com a necessidade do catálogo (<see cref="SocialRules.InitiateNeed"/>) abaixo do limite, à toa, escolhe entre as
    /// pessoas ao alcance e as interações com <see cref="SocialInteractionDef.Initiative"/> a de maior utilidade (peso × afeto que sente × falta de companhia + um
    /// desempate do RNG do mundo) e a pede pelo mesmo <see cref="Start"/> do jogador. Pausa entre uma e outra no par (<see cref="SocialRules.CooldownMin"/>).
    /// Verdadeiro se começou uma (aceita ou recusada).</summary>
    public static bool TryInitiate(WorldState world, TickContext ctx, Npc npc, bool freeWillBody = false)
    {
        if (CatalogOf(world) is not { } catalog || npc.ControllerId is not null && !freeWillBody || !npc.IsAlive) return false; // #279: o corpo do jogador com livre-arbítrio ligado também puxa conversa (o plano do dia o chama)
        long now = world.CurrentDate.TotalMilliseconds;
        SettleDue(world, ctx, npc);
        if (Busy(world, npc, now) || npc.CurrentAction == ActionType.Sleep || !Adult(world, catalog, npc)) return false;
        return Pick(world, ctx, npc, catalog, now) is { } pick && Start(world, ctx, npc, pick.With, pick.Def.Id).IsSuccess;
    }

    /// <summary>#279 (P1-e): com quem e o quê a pessoa puxaria conversa agora (a de maior utilidade ao alcance), sem começar. O mesmo cálculo de <see cref="TryInitiate"/>: o ranking do passatempo e a iniciativa social não divergem.</summary>
    internal static (SocialInteractionDef Def, Npc With)? Pick(WorldState world, TickContext ctx, Npc npc, SocialCatalog catalog, long now)
    {
        var rules = catalog.Rules;
        bool lonely = (HomeLife.Value(world, npc, rules.InitiateNeed, now) ?? 100) < rules.InitiateBelow;
        if (!lonely && !MoodMechanic.HasSocialWish(world, npc, now)) return null; // #279 (15c): todos agem pelo que querem (um desejo aberto de abraçar, elogiar, conversar), não só por solidão: o ranking do plano e a iniciativa leem o mesmo
        var candidates = Around(world, npc);
        if (candidates.Count == 0) return null;

        var rng = ctx.OneShot($"social-pick-{npc.Id.Value}-{now}");
        Dictionary<string, double>? biases = null; // #262: o peso do humor por categoria, uma conta por categoria e não por par
        SocialInteractionDef? best = null;
        Npc? bestWith = null;
        double bestScore = 0;
        foreach (var other in candidates)
        {
            var mine = Rel(world, npc, other);
            if (mine?.LastSocial is not null && now - mine.LastSocialMs < rules.CooldownMin * 60_000L) continue;
            double affection = mine?.Affection ?? 0;
            foreach (var def in catalog.Interactions)
            {
                if (def.Initiative is not { } init || (other.ControllerId is not null && !init.ToPlayer) || affection < init.AffectionMin) continue;
                double below = init.Below ?? rules.InitiateBelow, level = HomeLife.Value(world, npc, init.Need ?? rules.InitiateNeed, now) ?? below;
                bool wished = MoodMechanic.WishesInteraction(world, npc, def.Id, other.Id.Value, now);
                if (level >= below && !wished || Unavailable(world, catalog, def, npc, other, now) is not null) continue;
                double score = init.Weight * (1 + affection / 100.0) * (1 + Math.Max(0, below - level) / Math.Max(1, below)) * Bias(world, npc, def.Category, now, ref biases) * (wished ? 3 : 1) + rng.NextDouble() * 0.25; // #262: o humor muda o que ele puxa
                if (score > bestScore) (bestScore, best, bestWith) = (score, def, other);
            }
        }

        return best is not null && bestWith is not null ? (best, bestWith) : null;
    }

    private static double Bias(WorldState world, Npc npc, string category, long now, ref Dictionary<string, double>? cache)
    {
        if (MoodMechanic.CatalogOf(world) is null) return 1;
        cache ??= [];
        if (!cache.TryGetValue(category, out var bias)) cache[category] = bias = MoodMechanic.SocialBias(world, npc, category, now);
        return bias;
    }

    /// <summary>A pausa até a próxima sondagem de iniciativa (ms), para o despertar de quem ninguém conduz; <see cref="long.MaxValue"/> sem catálogo social.</summary>
    public static long NextCheckMs(WorldState world, Npc npc, long nowMs) =>
        CatalogOf(world) is { } catalog && npc.ControllerId is null ? nowMs + catalog.Rules.CheckEveryMin * 60_000L : long.MaxValue;

    /// <summary>O que aconteceu por último a <paramref name="npc"/> que ele deva ver: a interação mais recente de um par com ele dentro de <paramref name="withinMs"/>, em texto
    /// do catálogo e o instante, para o aviso curto do jogador (a que ele mesmo pediu inclusive: o efeito só chega ao fim).</summary>
    public static SocialEvent? LastFor(WorldState world, Npc npc, long withinMs)
    {
        if (CatalogOf(world) is not { } catalog) return null;
        long now = world.CurrentDate.TotalMilliseconds;
        SocialEvent? best = null;
        var targets = world.RelationshipTargetsOf(npc.Id);
        for (int i = 0; i < targets.Count; i++)
        {
            if (world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(npc.Id, targets[i]), out var mine) is false || mine.LastSocial is null
                || now - mine.LastSocialMs > withinMs || world.FindNpc(targets[i]) is not { IsAlive: true } other) continue;
            if (best is { } b && b.AtMs >= mine.LastSocialMs) continue;
            if (catalog.Find(mine.LastSocial) is not { } def || LastText(world, catalog, npc, other, mine) is not { } text) continue;
            best = new SocialEvent(text, mine.LastSocialMs, other.Id.Value, Delta(def, mine.LastSocialAccepted), mine.LastSocialAccepted);
        }

        return best;
    }
}

/// <summary>#259: a última interação social de um corpo, para o aviso do jogador: o texto do catálogo, quando (ms de mundo), com quem, o ganho de afeto e se foi aceita.</summary>
public sealed record SocialEvent(string Text, long AtMs, long With, int Delta, bool Accepted);
