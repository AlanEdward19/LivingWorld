using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

// #272: o que as visitas de vizinhos (Visits) pedem emprestado da vida social: a mesma aceitação por termos, o mesmo laço e a mesma conversa.
public static partial class SocialInteractions
{
    /// <summary>A chance (0–100) de <paramref name="target"/> aceitar <paramref name="accept"/> vinda de <paramref name="actor"/> (os termos do catálogo) e o motivo do que mais pesa contra.</summary>
    internal static (double Chance, string? Reason) EvaluateAccept(WorldState world, SocialCatalog catalog, SocialAccept accept, Npc actor, Npc target, long nowMs) =>
        Evaluate(world, catalog, accept, null, actor, target, nowMs);

    /// <summary>Os dois já se conhecem (há laço registrado em algum sentido)? Casados contam: o laço deles nasce com o mundo.</summary>
    internal static bool Acquainted(WorldState world, Npc a, Npc b) =>
        world.Relationships.ContainsKey(new RelationshipKey(a.Id, b.Id)) || world.Relationships.ContainsKey(new RelationshipKey(b.Id, a.Id));

    /// <summary>Há quantos ms foi a última interação do par (qualquer uma); <see cref="long.MaxValue"/> se nunca houve.</summary>
    internal static long SinceLastMs(WorldState world, Npc a, Npc b, long nowMs)
    {
        long since = long.MaxValue;
        foreach (var (from, to) in new[] { (a, b), (b, a) })
            if (world.Relationships.TryGetValue(new RelationshipKey(from.Id, to.Id), out var rel) && rel.LastSocial is not null)
                since = Math.Min(since, Math.Max(0, nowMs - rel.LastSocialMs));
        return since;
    }

    /// <summary>Registra no par a última interação (a da visita, <paramref name="id"/>) e o contato, como qualquer interação social.</summary>
    internal static void NotePair(WorldState world, string id, Npc actor, Npc target, long nowMs, bool accepted)
    {
        long hours = nowMs / LivingWorld.Domain.Shared.WorldMillis.PerHour;
        var a = Ensure(world, actor, target, hours);
        var b = Ensure(world, target, actor, hours);
        a.NoteSocial(id, nowMs, accepted, actor: true);
        b.NoteSocial(id, nowMs, accepted, actor: false);
        if (!accepted) return;
        a.MarkContact(hours);
        b.MarkContact(hours);
    }

    /// <summary>Põe <paramref name="npc"/> ao lado de <paramref name="partner"/> (quem entrou em casa vai até quem o recebeu).</summary>
    internal static void StandBeside(WorldState world, Npc npc, Npc partner) => PlaceBeside(world, npc, partner);
}
