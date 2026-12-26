using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cognition;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Simulation.Multiverse.Incursions;

/// <summary>Aonde vai, na folga, quem vive perto da fenda: o medroso sai da região e fica fora dela, o curioso vai olhar. Coragem é abertura contra
/// aversão ao risco, menos o medo que a pessoa sente agora; fora da região e do bloco, ninguém passa por aqui.
/// A criança não vai sozinha, e quem cuida de alguém não o larga: a folga deles é a de sempre.</summary>
public static class IncursionReaction
{
    private const double FearWeight = 0.4;
    /// <summary>O mesmo medo segura menos quem é curioso: a novidade puxa.</summary>
    private const double CuriousFearWeight = 0.15;
    /// <summary>Até onde do ponto de contato alguém ainda o vê de perto.</summary>
    private const int CloseCells = 8;
    /// <summary>Parte dos dias em que um curioso vai de fato, e a janela do dia.</summary>
    private const double LookShare = 0.35;
    private const int LookFrom = 8, LookUntil = 18;
    /// <summary>Até onde do lugar sorteado se procura chão firme para o ponto de contato.</summary>
    private const int SpotCells = 24;

    public static double Courage(WorldState world, Npc npc, long tick) =>
        Nerve(world, npc, tick, FearWeight);

    private static double Nerve(WorldState world, Npc npc, long tick, double fearWeight) =>
        (npc.Personality.Openness + 100 - npc.Personality.RiskAversion) / 200.0
        - (world.NeedsRules.Psyche.Enabled ? fearWeight * PsycheMechanic.EmotionOf(world, npc, Emotion.Fear, tick) : 0);

    public static bool Investigates(WorldState world, IncursionRules rules, Npc npc, long tick) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Adult && Nerve(world, npc, tick, CuriousFearWeight) >= rules.Harm.InvestigateFrom;

    /// <summary>Está agora olhando de perto, por curiosidade?</summary>
    internal static bool Looks(WorldState world, IncursionRules rules, WorldIncursion rift, Npc npc, int radius, long tick) =>
        rift.Covers(npc.CurrentLocation, Math.Min(radius, CloseCells)) && Investigates(world, rules, npc, tick);

    /// <summary>Verdadeiro se a fenda decide a folga desta hora; <paramref name="to"/> nulo = fica onde está.</summary>
    internal static bool Decides(WorldState world, Npc npc, out CellCoord? to)
    {
        to = null;
        if (IncursionActs.RulesOf(world) is not { } rules || world.Multiverse!.Incursions is not { } all) return false;
        long now = world.CurrentDate.TotalMilliseconds, tick = world.CurrentDate.TotalHours, dayMs = world.Calendar.HoursPerDay * (long)Domain.Shared.WorldMillis.PerHour;
        for (int i = all.Count - 1; i >= 0; i--)
        {
            int radius = all[i].RadiusAt(now, dayMs);
            if (radius <= 0) continue;
            var rift = all[i];
            bool inside = rift.Covers(npc.CurrentLocation, radius);
            if (Tied(world, npc, tick)) return false;
            bool lives = npc.Household is { } hh && world.FindHousehold(hh) is { IsHomeless: false } home && rift.Covers(home.Location, radius);
            if (Investigates(world, rules, npc, tick) && !Mourns(world, npc, tick))
            {
                int hour = world.CurrentDate.Hour;
                long day = tick / world.Calendar.HoursPerDay;
                if (rift.Over || hour is < LookFrom or > LookUntil || world.Rng.DrawFor("multiverse-rift-look", unchecked(npc.Id.Value * 1_000_003L + day)) >= LookShare || IncursionSystem.AloneWithChild(world, npc)) return false;
                if (Walkable(world, npc, rift.Spot, Math.Min(radius, 6)) is not { } edge) return false;
                to = edge == npc.CurrentLocation ? null : edge;
                return true;
            }
            if (!inside && !lives || Courage(world, npc, tick) >= rules.Harm.FleeBelow || IncursionSystem.AloneWithChild(world, npc)) return false;
            if (!inside) return true; // já saiu: não volta para dentro na folga
            to = Refuge(world, npc, rift, radius);
            return to is not null;
        }
        return false;
    }

    /// <summary>Não sai por medo nem por curiosidade: a criança, quem ainda não anda, quem tem um doente ou um idoso a seu cargo e quem o cuidado da casa prende nela.</summary>
    private static bool Tied(WorldState world, Npc npc, long tick) =>
        world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Child || !world.OntogenyRules.IsEligible(npc.Development, ActionType.Travel)
        || world.IsCaregiver(npc.Id) || world.HouseholdCare?.IsCaregiver(npc.Id.Value) == true || HouseholdCare.StaysHome(world, npc, tick);

    /// <summary>Recolhido pelo luto, não passeia para ver a fenda; do perigo ele foge como qualquer um.</summary>
    private static bool Mourns(WorldState world, Npc npc, long tick) =>
        npc.Psyche is { } psyche && tick < psyche.CalmFromTick && PsycheMechanic.SocialWithdrawal(world, npc, tick) > 0;

    /// <summary>A rua logo fora da região, do lado em que a pessoa está.</summary>
    private static CellCoord? Refuge(WorldState world, Npc npc, WorldIncursion rift, int radius)
    {
        double dx = npc.CurrentLocation.X - rift.Spot.X, dy = npc.CurrentLocation.Y - rift.Spot.Y, length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1) (dx, dy, length) = (npc.Id.Value % 2 == 0 ? 1 : -1, 0, 1);
        double reach = radius + 4;
        for (int turn = 0; turn < 4; turn++) // em frente, depois os lados, depois para trás
        {
            var aim = new CellCoord(rift.Spot.X + (int)Math.Round(dx / length * reach), rift.Spot.Y + (int)Math.Round(dy / length * reach));
            if (Walkable(world, npc, aim, 3) is { } cell && !rift.Covers(cell, radius)) return cell;
            (dx, dy) = turn == 1 ? (-dx, -dy) : (-dy, dx);
        }
        return null;
    }

    /// <summary>A célula de rua mais perto de <paramref name="center"/>, em anéis, a que se chega a pé.</summary>
    private static CellCoord? Walkable(WorldState world, Npc npc, CellCoord center, int rings)
    {
        for (int ring = 0; ring <= rings; ring++)
            for (int y = -ring; y <= ring; y++)
                for (int x = -ring; x <= ring; x++)
                {
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) != ring) continue;
                    var cell = new CellCoord(center.X + x, center.Y + y);
                    if (!Ground(world, cell) || BuildingGroundIndex.Covered(world, cell) || world.IsExtraordinaryConstructCell(cell)) continue;
                    if (RestPlaceResolver.IsReachable(world.Map, npc.CurrentLocation, cell)) return cell;
                }
        return null;
    }

    /// <summary>Onde os dois mundos se tocam, quando a causa não tem lugar: perto do centro da maior cidade, por número estável da incursão.</summary>
    public static CellCoord SpotFor(WorldState world, string incursionId)
    {
        long key = 0;
        foreach (char c in incursionId) key = unchecked(key * 31 + c);
        ulong hash = StableHash.Mix(key);
        var center = world.Cities.OrderByDescending(c => world.Npcs.Count(n => n.IsAlive && n.City == c.Id)).ThenBy(c => c.Id.Value).FirstOrDefault()?.Location
            ?? new CellCoord(world.Map.Width / 2, world.Map.Height / 2);
        var spot = OnMap(world, new CellCoord(center.X + (int)(hash % 13) - 6, center.Y + (int)((hash >> 8) % 13) - 6));
        for (int ring = 0; ring <= SpotCells; ring++) // no chão firme mais perto dali, fora de encosta e de mina (#308); se não há, ali mesmo
            for (int y = -ring; y <= ring; y++)
                for (int x = -ring; x <= ring; x++)
                    if (Math.Max(Math.Abs(x), Math.Abs(y)) == ring && Level(world, new CellCoord(spot.X + x, spot.Y + y))) return new CellCoord(spot.X + x, spot.Y + y);
        return spot;
    }

    /// <summary>Chão em que se fica de pé: é onde os mundos se tocam e aonde se vai olhar ou se refugiar.</summary>
    private static bool Ground(WorldState world, CellCoord cell) => world.Map.TryGetCell(cell, out var ground) && !ground.HasWater && world.Mines?.Keeps(cell) != true;

    /// <summary>Chão em que se vive: também não é encosta.</summary>
    private static bool Level(WorldState world, CellCoord cell) => Ground(world, cell) && world.Map.IsBuildable(world.Map.CellAt(cell));

    public static CellCoord OnMap(WorldState world, CellCoord cell) => new(Math.Clamp(cell.X, 0, world.Map.Width - 1), Math.Clamp(cell.Y, 0, world.Map.Height - 1));
}
