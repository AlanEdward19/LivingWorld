using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Extraordinary.Realtime;

/// <summary>ADR-0073: o disparo que pega em prédio ou calçamento. O prédio guarda o dano em milésimos da estrutura, que cresce com a planta e os
/// andares; o reparo é a obra de sempre (<see cref="LivingWorld.Simulation.Cities.Works.BuildWorks"/>), paga por quem é dono. A rua calçada perde condição e entra
/// no conserto mensal dela.</summary>
internal static class StructureDamage
{
    /// <summary>Dano que derruba uma célula de um andar.</summary>
    private const int PointsPerCell = 10;

    /// <summary>O dano que derruba um prédio deste tamanho.</summary>
    internal static int PointsOf(int cells, int floors) => Math.Max(1, cells * floors * PointsPerCell);

    /// <summary>Até esta altura (m) o disparo que não achou parede alcança a lavoura e a mata do chão.</summary>
    internal const double GroundM = 2;

    internal static void Strike(WorldState world, TickContext ctx, Npc? author, Building building, double damage, string? type = null)
    {
        long? hit = Break(world, ctx, author, building, damage);
        if (type is not null) LivingWorld.Simulation.Fire.Fires.Spark(world, ctx, author, type, damage, building.Position ?? default, building, hit); // #210: o tipo de dano que o dado diz que acende
    }

    private static long? Break(WorldState world, TickContext ctx, Npc? author, Building building, double damage)
    {
        var layout = BuildingLayoutCache.Of(building);
        int points = PointsOf(layout.GroundCells.Count, layout.Layout.Floors);
        int pm = (int)Math.Round(damage * 1000 / points);
        if (pm <= 0 || building.DamagePm >= 1000) return null;
        long hit = Hurt(world, ctx, building, pm, author?.Id.Value ?? NoAuthor, PowerRealtimeSystem.SystemName);
        if (author is not null) Blame(world, ctx, author, building, pm);
        return hit;
    }

    /// <summary>#1361: os vidros que alguém quebrou sem tocar no prédio: quem é dono paga o conserto, e quem viu quem foi pode apontar.</summary>
    internal static void Shatter(WorldState world, TickContext ctx, Npc author, Building building, int pm, long? cause)
    {
        Hurt(world, ctx, building, pm, author.Id.Value, ImpactSystem.SystemName, cause);
        Blame(world, ctx, author, building, pm);
    }

    /// <summary>O dano que ninguém fez (#317: o vento).</summary>
    internal const long NoAuthor = 0;

    /// <summary>O dano no prédio e o registro dele, seja qual for a causa. Devolve o evento.</summary>
    internal static long Hurt(WorldState world, TickContext ctx, Building building, int pm, long author, string source, long? cause = null)
    {
        int before = building.DamagePm;
        building.TakeDamage(pm);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Buildings));
        long hurt = ctx.LogEvent(WorldEventKind.StructureDamaged,
            $"{building.Id.Value}|{building.City.Value}|{building.DamagePm}|{author}|{building.Position?.X}|{building.Position?.Y}", source, cause);
        UnsafeBuildings.Struck(world, ctx, building, before, hurt); // #754
        if (before < 1000 && building.DamagePm >= 1000 && world.Players.Impact is not null)
            Impacts.Collapse(world, ctx, building, author == NoAuthor ? null : world.FindNpc(new NpcId(author))); // #1191: veio abaixo com gente dentro
        return hurt;
    }

    /// <summary>Danificar o que é dos outros é crime contra a propriedade: quem vê aponta, o dono sabe se estava dentro acordado ou viu quem foi, e a
    /// condenação restitui a quem paga o reparo (o dono ou a cidade). O valor é o do reparo. O que o autor faz à própria casa é com ele, e o
    /// estrago do mesmo dia nos bens do mesmo dono é um caso só.</summary>
    private static void Blame(WorldState world, TickContext ctx, Npc author, Building building, int pm)
    {
        if (!world.CrimeOn || !world.CrimeRules!.Justice.Enabled || building.Position is not { } where) return;
        var (household, ownerId) = RepairWorks.OwnerOf(world, building);
        if (author.Household?.Value == household) return;
        var owner = world.FindNpc(new NpcId(ownerId)) is { IsAlive: true } living ? living : null;
        long value = RepairWorks.CostOf(world, pm), now = ctx.CurrentTick, day = now / world.Calendar.HoursPerDay;
        foreach (var open in world.Crime!.Cases)
        {
            if (open.Closed || open.Kind != CrimeKind.Damage || open.Offender != author.Id.Value || open.Victim != (owner?.Id.Value ?? -1)
                || open.City != building.City.Value || open.Tick / world.Calendar.HoursPerDay != day) continue;
            open.Value += value;
            foreach (var knower in open.Knowers) knower.Value += value;
            return;
        }
        bool knows = owner is not null && owner.CurrentAction != ActionType.Sleep
            && (PlayerGround.InsideBuilding(world, owner) == building.Id.Value || PowerWitness.Sees(world, owner, author));
        var outcome = Justice.OnCrime(world, ctx, CrimeKind.Damage, author, owner, owner?.Id.Value ?? -1, where, value, "predio", PowerCombat.Motive, caught: false,
            ctx.OneShot($"power-damage-{author.Id.Value}-{building.Id.Value}-{world.CurrentDate.TotalMilliseconds}"), knows);
        if (owner is not null && outcome.Accused >= 0 && outcome.Accused != owner.Id.Value)
            Violence.AddGrudge(world, owner.Id.Value, outcome.Accused, "dano", world.CrimeRules.Violence.AssaultGrudge / 2, now);
    }

    /// <summary>A explosão: cada prédio com parede no raio sofre pelo ponto dele mais perto, e a rua calçada no raio perde condição.</summary>
    internal static void Blast(WorldState world, TickContext ctx, Npc author, ShotPoint center, PowerShot shot)
    {
        double cellM = world.Players.CellM;
        int reach = (int)Math.Ceiling(shot.RadiusM / cellM) + 1;
        int cx = (int)Math.Floor(center.X), cy = (int)Math.Floor(center.Y);
        var hit = new SortedDictionary<long, (Building Building, double Meters)>();
        var scorched = new Dictionary<CellCoord, (CellCoord Cell, double Meters)>(); // #210: uma vez por lavoura e por quadro de mata
        for (int y = cy - reach; y <= cy + reach; y++)
            for (int x = cx - reach; x <= cx + reach; x++)
            {
                var cell = new CellCoord(x, y);
                if (!world.Map.TryGetCell(cell, out _)) continue;
                double dx = (x + 0.5 - center.X) * cellM, dy = (y + 0.5 - center.Y) * cellM;
                var building = BuildingGroundIndex.Covering(world, cell);
                double dh = building is null ? center.H : Math.Max(0, center.H - PowerMobility.HeightM(building));
                double meters = Math.Sqrt(dx * dx + dy * dy + dh * dh);
                if (meters > shot.RadiusM) continue;
                if (building is not null && hit.TryGetValue(building.Id.Value, out var had) && meters >= had.Meters) continue;
                // o que está entre o centro e ali barra a explosão: só sofre quem está de frente para ela
                if (PowerShots.Trace(world, center, new ShotPoint(x + 0.5, y + 0.5, center.H)).Wall is { } wall && wall.Id != building?.Id) continue;
                if (building is null)
                {
                    Crack(world, cell, shot.Damage * Falloff(meters, shot.RadiusM));
                    if (center.H <= GroundM && world.FireRules is not null) scorched.TryAdd(world.FindCropAt(cell) is null ? LivingWorld.Simulation.Fire.Fires.BlockOf(cell) : cell, (cell, meters));
                }
                else hit[building.Id.Value] = (building, meters);
            }
        foreach (var (building, meters) in hit.Values) Strike(world, ctx, author, building, shot.Damage * Falloff(meters, shot.RadiusM), shot.Type);
        foreach (var (cell, meters) in scorched.Values) LivingWorld.Simulation.Fire.Fires.Spark(world, ctx, author, shot.Type, shot.Damage * Falloff(meters, shot.RadiusM), cell, null);
    }

    private static double Falloff(double meters, double radius) => 1 - 0.5 * Math.Clamp(meters / radius, 0, 1);

    private static void Crack(WorldState world, CellCoord cell, double damage)
    {
        if (!world.StreetsOn || world.Ground is not { } ground || ground.IndexOf(cell) is not (>= 0 and var i)
            || ground.PavingAt(i) is not (not Cities.Streets.GroundSurface.None and var paving)) return;
        ground.SetPaving(i, paving, ground.ConditionAt(i) - (int)Math.Round(damage * 1000 / (PointsPerCell * 10)));
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }
}
