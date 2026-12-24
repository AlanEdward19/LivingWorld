using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Invention;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Invention;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>#1155: o que barra o que emana (<see cref="PowerWeaknessRule.BlockedBy"/>): a parede de um prédio no caminho, ou uma caixa fechada em que o objeto
/// está guardado.</summary>
internal static class PowerBarriers
{
    internal static bool Boxes(PowerWeaknessRule rule)
    {
        for (int i = 0; i < rule.BlockedBy.Count; i++)
            if (PowerFormTokens.Barrier(rule.BlockedBy[i]) is { IsSuccess: true, Value.Wall: null }) return true;
        return false;
    }

    /// <summary>A regra fala de alguma parede?</summary>
    internal static bool Walls(PowerWeaknessRule rule)
    {
        for (int i = 0; i < rule.BlockedBy.Count; i++)
            if (PowerFormTokens.Barrier(rule.BlockedBy[i]) is { IsSuccess: true, Value.Wall: not null }) return true;
        return false;
    }

    /// <summary>Onde estão os objetos deste id que ninguém guardou numa caixa que barra.</summary>
    internal static List<CellCoord> Unboxed(WorldState world, string artifactId, PowerWeaknessRule rule)
    {
        var open = new List<CellCoord>();
        PowerArtifacts.Places(world, artifactId, open, itemId => Boxed(world, itemId, rule));
        return open;
    }

    /// <summary>Uma peça oca e fechada de um dos materiais da regra, em que o objeto cabe, está com ele: na mesma casa, ou no chão da mesma célula.</summary>
    private static bool Boxed(WorldState world, long itemId, PowerWeaknessRule rule)
    {
        if (world.Invention is not { } ledger || ledger.Items.Find(i => i.Id == itemId) is not { Id: > 0 } item || ledger.FindDesign(item.DesignId) is not { } inside) return false;
        var fallen = Ground(ledger, itemId);
        long[] size = Sorted(Span(inside.Parts, 0), Span(inside.Parts, 1), Span(inside.Parts, 2));
        foreach (var box in ledger.Items)
        {
            if (box.Id == itemId || box.ForSale) continue;
            var ground = Ground(ledger, box.Id);
            bool together = fallen is null ? ground is null && box.HouseholdId == item.HouseholdId : ground == fallen;
            if (together && ledger.FindDesign(box.DesignId) is { } outside && Holds(outside.Parts, size, rule)) return true;
        }
        return false;
    }

    /// <summary>A célula em que a peça está caída, ou nulo.</summary>
    private static CellCoord? Ground(InventionLedger ledger, long itemId)
    {
        foreach (var left in ledger.Leavings ?? [])
            if (left.ItemId == itemId) return new CellCoord(left.X, left.Y);
        return null;
    }

    private static bool Holds(IReadOnlyList<DesignPart> box, long[] size, PowerWeaknessRule rule)
    {
        for (int i = 0; i < box.Count; i++)
        {
            var part = box[i];
            if (!PhysicsEvaluator.Closes(box, i) || !Stops(rule, part)) continue;
            int wall = 2 * part.WallMm;
            long[] room = Sorted(part.LengthMm - wall, part.SpanY - wall, part.SpanZ - wall);
            if (size[0] <= room[0] && size[1] <= room[1] && size[2] <= room[2]) return true;
        }
        return false;
    }

    private static bool Stops(PowerWeaknessRule rule, DesignPart part)
    {
        foreach (string token in rule.BlockedBy)
            if (PowerFormTokens.Barrier(token) is { IsSuccess: true, Value: { Wall: null } box } && box.Material == part.Material && part.WallMm >= box.WallMm) return true;
        return false;
    }

    /// <summary>O tamanho da peça inteira num eixo (0 = X, 1 = Y, 2 = Z).</summary>
    private static long Span(IReadOnlyList<DesignPart> parts, int axis)
    {
        long low = long.MaxValue, high = long.MinValue;
        foreach (var p in parts)
        {
            long size = axis == 0 ? p.LengthMm : axis == 1 ? p.SpanY : p.SpanZ;
            long from = axis == 0 ? p.OffsetXMm - size / 2 : axis == 1 ? p.OffsetYMm - size / 2 : p.OffsetZMm;
            (low, high) = (Math.Min(low, from), Math.Max(high, from + size));
        }
        return high - low;
    }

    private static long[] Sorted(long a, long b, long c)
    {
        long[] sides = [a, b, c];
        Array.Sort(sides);
        return sides;
    }

    /// <summary>As linhas já conferidas com os prédios como estão: quem mora por perto passa pelas mesmas células. Refeito quando um prédio muda.</summary>
    private static readonly ConditionalWeakTable<BuildingGroundIndex.Snapshot, ConcurrentDictionary<(CellCoord From, CellCoord To, bool Stone, bool Wood), bool>> Lines = [];

    /// <summary>A linha de uma célula à outra atravessa a parede de um prédio de um dos materiais da regra?</summary>
    internal static bool Walled(WorldState world, CellCoord from, CellCoord to, PowerWeaknessRule rule)
    {
        bool stone = false, wood = false;
        for (int i = 0; i < rule.BlockedBy.Count; i++)
            if (PowerFormTokens.Barrier(rule.BlockedBy[i]) is { IsSuccess: true, Value.Wall: { } wall }) (stone, wood) = (stone || wall == BuildingMaterial.StoneWall, wood || wall == BuildingMaterial.WoodWall);
        if (!stone && !wood) return false;
        var at = BuildingGroundIndex.Covering(world, from);
        if (world.GroundCover is not { } ground) return false; // nenhum prédio
        var known = Lines.GetOrCreateValue(ground);
        var line = (from, to, stone, wood);
        return known.TryGetValue(line, out bool stopped) ? stopped : known[line] = Crosses();

        bool Crosses()
        {
            int dx = to.X - from.X, dy = to.Y - from.Y, steps = Math.Max(Math.Abs(dx), Math.Abs(dy));
            for (int i = 1; i <= steps; i++)
            {
                var next = BuildingGroundIndex.Covering(world, new CellCoord(from.X + (int)Math.Round(dx * i / (double)steps), from.Y + (int)Math.Round(dy * i / (double)steps)));
                if (next?.Id != at?.Id && (Stops(at) || Stops(next))) return true;
                at = next;
            }
            return false;
        }

        bool Stops(Building? building) => building is not null
            && (BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId) == BuildingMaterial.StoneWall ? stone : wood);
    }
}
