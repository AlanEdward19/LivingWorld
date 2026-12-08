using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;

namespace LivingWorld.Simulation.Objects;

// #272: o que as visitas de vizinhos (Visits) pedem emprestado da vida social: a mesma aceitação por termos, o mesmo laço e a mesma conversa.
public static partial class SocialInteractions
{
    /// <summary>A chance (0–100) de <paramref name="target"/> aceitar <paramref name="accept"/> vinda de <paramref name="actor"/> (os termos do catálogo) e o motivo do que mais pesa contra.</summary>
    internal static (double Chance, string? Reason) EvaluateAccept(WorldState world, SocialCatalog catalog, SocialAccept accept, Npc actor, Npc target, long nowMs) =>
        Evaluate(world, catalog, accept, null, actor, target, nowMs);

    /// <summary>#278: a aceitação da visita e o código do motivo da recusa (o <c>of</c> do termo que mais pesa contra; vazio = o motivo geral).</summary>
    internal static (double Chance, string? Reason, string Cause) EvaluateAcceptWithCause(WorldState world, SocialCatalog catalog, SocialAccept accept, Npc actor, Npc target, long nowMs) =>
        EvaluateWithCause(world, catalog, accept, null, actor, target, nowMs);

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

    /// <summary>#357: o contato de uma conversa curta (a do balcão, a do colega na pausa): o laço do par existe e marca o contato, sem virar a última interação do par (não é ter "visto" o vizinho, a régua da visita).</summary>
    internal static void NoteContact(WorldState world, Npc a, Npc b, long nowMs)
    {
        long hours = nowMs / LivingWorld.Domain.Shared.WorldMillis.PerHour;
        Ensure(world, a, b, hours).MarkContact(hours);
        Ensure(world, b, a, hours).MarkContact(hours);
    }

    /// <summary>#357: há quantas horas o par teve contato (qualquer um), ou <see cref="long.MaxValue"/> sem laço registrado.</summary>
    internal static long HoursSinceContact(WorldState world, Npc a, Npc b, long nowMs) =>
        world.Relationships.TryGetValue(new RelationshipKey(a.Id, b.Id), out var rel) ? nowMs / LivingWorld.Domain.Shared.WorldMillis.PerHour - rel.LastContactTick : long.MaxValue;

    /// <summary>Playtest 11: a célula local livre mais perto de <paramref name="partner"/> (que usa um móvel) para quem chega conversar: dentro da planta, piso de andar, sem a pegada de nenhuma peça, sem ninguém e
    /// (a vizinha) com passo válido pelas paredes; vizinhas em ordem fixa, primeiro o anel 1, depois o 2. Nulo se não há lugar.</summary>
    private static CellCoord? SideCell(WorldState world, Npc npc, Npc partner, InteriorOccupancy inside)
    {
        if (world.FindBuilding(inside.Building) is not { Position: { } origin } building || world.ObjectCatalog is not { } catalog) return null;
        int floor = inside.Floor.Value;
        var taken = HomeFurniture.CellsOf(HomeFurniture.Of(building, catalog), catalog, floor);
        var from = new CellCoord(origin.X + inside.LocalCell.X, origin.Y + inside.LocalCell.Y);
        for (int ring = 1; ring <= 2; ring++)
            for (int dy = -ring; dy <= ring; dy++)
                for (int dx = -ring; dx <= ring; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != ring) continue;
                    var local = new CellCoord(inside.LocalCell.X + dx, inside.LocalCell.Y + dy);
                    var cell = new CellCoord(from.X + dx, from.Y + dy);
                    if (taken.Contains(local) || PlayerGround.At(world, cell, floor) is not { } spot || spot.Building.Id != building.Id || !LivingWorld.Domain.Cities.Buildings.InteriorWalkability.IsWalkable(spot.Material)) continue;
                    if (ring == 1 && PlayerGround.Step(world, partner, from, cell) is { IsSuccess: false }) continue;
                    if (PlayerGround.CrowdAt(world, npc, cell, floor, building.Id, out _) > 0) continue;
                    return local;
                }

        return null;
    }

    /// <summary>Põe <paramref name="npc"/> ao lado de <paramref name="partner"/> (quem entrou em casa vai até quem o recebeu).</summary>
    internal static void StandBeside(WorldState world, Npc npc, Npc partner) => PlaceBeside(world, npc, partner);
}
