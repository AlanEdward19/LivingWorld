using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Works;

/// <summary>#754: o prédio danificado que já não se pode usar (<see cref="UnsafeBuildingRules"/>). Interditado, a família vai para onde vai quem o fogo desaloja
/// (<see cref="FireHomes"/>) e a oficina para; o reparo pago (<see cref="RepairWorks"/>) devolve os dois. Com 1000 milésimos ele desaba: a casa vira obra no mesmo lote, o que não
/// é casa fica em ruína até o reparo. A causa do dano não importa. Sem prédio interditado não há conta nenhuma.</summary>
internal static class UnsafeBuildings
{
    private const string CloseEvent = "unsafe", FallEvent = "fall";

    internal static UnsafeBuildingRules? RulesOf(WorldState world) => world.StreetsOn ? world.StreetRules.Unsafe : null;

    /// <summary>Interditado agora: até o reparo acabar.</summary>
    internal static bool Closed(WorldState world, long building) => world.Ground?.Closed is { Count: > 0 } closed && closed.Contains(building);

    /// <summary>O lugar em que ele trabalha está interditado (quem ajuda numa obra vai à obra).</summary>
    internal static bool ShutOut(WorldState world, Npc npc) =>
        world.Ground?.Closed is { Count: > 0 } closed && npc.Employer is { } post && world.FindWorkplace(post)?.Building is { } building && closed.Contains(building.Value)
        && !Streets.SiteWork.HelpingNow(world, npc);

    /// <summary>O prédio levou um dano: passou do limite, ou caiu? As consequências vêm no milésimo seguinte, depois que o golpe inteiro (a explosão, a tempestade) se resolveu.</summary>
    internal static void Struck(WorldState world, TickContext ctx, Building building, int before, long hurt)
    {
        if (RulesOf(world) is not { } rules || building.UnderWork is not null || building.Position is null) return;
        string? what = before < 1000 && building.DamagePm >= 1000 ? FallEvent : before < rules.ClosedPm && building.DamagePm >= rules.ClosedPm ? CloseEvent : null;
        if (what is not null) ctx.ScheduleEventAtMs(ctx.CurrentMs + 1, BuildWorksSystem.SystemName, $"{what}|{building.Id.Value}|{hurt}");
    }

    internal static void Handle(WorldState world, TickContext ctx, string payload)
    {
        var p = payload.Split('|');
        if (p.Length != 3 || RulesOf(world) is not { } rules || !long.TryParse(p[1], out long id) || !long.TryParse(p[2], out long hurt)
            || world.FindBuilding(new BuildingId(id)) is not { UnderWork: null } building) return;
        if (p[0] == FallEvent && building.DamagePm >= 1000) Fall(world, ctx, rules, building, hurt);
        else if (p[0] == CloseEvent && building.DamagePm >= rules.ClosedPm && !Closed(world, id)) Close(world, ctx, building, hurt);
    }

    private static void Close(WorldState world, TickContext ctx, Building building, long hurt)
    {
        Shut(world, building.Id.Value);
        var homes = FireLosses.HomesOf(world, building);
        ctx.LogEvent(WorldEventKind.BuildingClosed, $"{building.Id.Value}|{building.City.Value}|{building.Position!.Value.X}|{building.Position.Value.Y}|{(homes.Count > 0 ? homes[0].Id.Value : -1)}|{building.DamagePm}",
            BuildWorksSystem.SystemName, hurt);
        FireLosses.Empty(world, ctx, building, homes, "dano");
        foreach (var home in homes) FireLosses.Tell(world, ctx, home, "house-closed", "A casa ficou perigosa e foi interditada. Vocês voltam quando o conserto acabar.");
    }

    private static void Fall(WorldState world, TickContext ctx, UnsafeBuildingRules rules, Building building, long hurt)
    {
        if (world.Players.Impact is null) Crush(world, ctx, rules, building); // com as regras de impacto o entulho já caiu no instante do golpe
        var homes = FireLosses.HomesOf(world, building);
        List<Household> told = homes.Count == 0 && Closed(world, building.Id.Value) && FireHomes.AwaitingOf(world, building) is { } away ? [away] : homes; // interditada, a família já estava fora
        FireLosses.LoseStock(world, ctx, building, units => units * rules.LostPm / 1000, BuildWorksSystem.SystemName, hurt);
        var (goods, value) = FireBelongings.Take(world, $"{hurt}", building, homes, rules.LostPm, 1000);
        long fell = ctx.LogEvent(WorldEventKind.HouseDestroyed, $"collapse|{building.Id.Value}|{building.City.Value}", BuildWorksSystem.SystemName, hurt);
        if (world.Fire?.OfBuilding(building.Id.Value) is { } fire) fire.HeatPm = 0; // o que ardia fica debaixo do entulho e apaga no próximo passo
        long work = FireLosses.Raze(world, ctx, building, homes, 0, fell, "desabou");
        if (world.FindBuilding(building.Id) is { UnderWork: null }) Shut(world, building.Id.Value); // o que não é casa: ruína até o reparo
        else Reopen(world, building.Id.Value);
        foreach (var home in told)
            FireLosses.Tell(world, ctx, home, "house-fell", "A casa desabou. " + (work >= 0 ? "Ela vai ser erguida de novo no mesmo lote." : "Vai levar muito tempo para consertar.")
                + (goods == 0 ? "" : $" Do que havia dentro, {goods} {(goods == 1 ? "peça se perdeu" : "peças se perderam")}" + (value > 0 ? $", no valor de {value}." : ".")));
    }

    /// <summary>Quem está dentro se fere pelos andares que caem sobre ele e pelos que ele cai.</summary>
    private static void Crush(WorldState world, TickContext ctx, UnsafeBuildingRules rules, Building building)
    {
        if (rules.HurtPerFloor == 0) return;
        foreach (var npc in world.AliveNpcIndex.Alive.Where(n => Players.PlayerGround.InsideBuilding(world, n) == building.Id.Value).OrderBy(n => n.Id.Value).ToList())
        {
            double luck = 0.5 + ctx.OneShot($"rubble-{building.Id.Value}-{npc.Id.Value}-{ctx.CurrentMs}").NextDouble();
            int harm = (int)(rules.HurtPerFloor * FloorsOn(building, npc) * luck);
            if (npc.Health > harm) npc.SetHealth(npc.Health - harm);
            else NpcDeath.Apply(world, ctx, npc, WorldEventKind.Accident, "desabamento");
        }
    }

    /// <summary>Quantos andares o desabamento joga sobre a pessoa ou a derruba: no térreo, todos os de cima e o telhado; no alto, a queda e o telhado.</summary>
    internal static int FloorsOn(Building building, Npc npc)
    {
        int floors = Math.Max(1, BuildingLayoutCache.Of(building).Layout.Floors), at = Math.Clamp(Players.PlayerGround.FloorOf(npc), 0, floors - 1);
        return Math.Max(floors - at, at + 1);
    }

    /// <summary>O reparo acabou: se já não é perigoso, volta a ser usado e quem morava ali volta.</summary>
    internal static void Repaired(WorldState world, TickContext ctx, Building building)
    {
        if (!Closed(world, building.Id.Value) || building.DamagePm >= (RulesOf(world)?.ClosedPm ?? 1)) return;
        Reopen(world, building.Id.Value);
        if (!Fires.Uninhabitable(world, building.Id.Value)) FireHomes.Rehouse(world, ctx, building);
    }

    /// <summary>Uma vez por dia, só com prédio interditado: o que deixou de existir ou já é outra obra sai da lista.</summary>
    internal static void Daily(WorldState world)
    {
        if (world.Ground?.Closed is not { Count: > 0 } closed) return;
        foreach (long id in closed.ToList())
            if (world.FindBuilding(new BuildingId(id)) is not { UnderWork: null }) Reopen(world, id);
        if (world.FireRules is null && world.Fire is { Displaced.Count: > 0 }) FireHomes.Daily(world);
    }

    private static void Shut(WorldState world, long building)
    {
        var closed = world.Ground!.Closed ??= [];
        int at = closed.BinarySearch(building);
        if (at < 0) closed.Insert(~at, building);
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }

    private static void Reopen(WorldState world, long building)
    {
        if (world.Ground?.Closed is not { } closed || !closed.Remove(building)) return;
        if (closed.Count == 0) world.Ground.Closed = null;
        world.CanonicalHashCache.MarkPropertyDirty(nameof(WorldState.Ground));
    }
}
