using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: a porta do incêndio para o resto do motor. Qualquer causa (cozinha, raio, mão de alguém, desastre, poder, impacto) acende
/// por <see cref="Ignite"/>; quem precisa saber do fogo (sono acelerado, decisão, produção, leitura visual) pergunta aqui. Sem o bloco
/// <c>Fire</c> no cenário, ou sem foco aceso, toda pergunta sai na primeira comparação.</summary>
public static class Fires
{
    /// <summary>Lado, em células, do quadro de mata que queima como um foco só.</summary>
    public const int WoodsBlock = 8;

    /// <summary>A lavoura é uma célula no motor e um campo no mundo: o alcance do campo em volta dela.</summary>
    internal const int CropRadius = 6;

    public static bool Burning(WorldState world) => world.Fire is { Active.Count: > 0 };

    /// <summary>Acende o que houver em <paramref name="cell"/>: o prédio que a cobre, a lavoura, a mata. Regra única para toda causa:
    /// <paramref name="cause"/> é o id declarado em <c>Fire.Causes</c> (dá o calor inicial) ou um nome livre com
    /// <paramref name="heatPm"/>. Devolve o foco, ou nulo se nada ali queima, já queima ou o incêndio está desligado.</summary>
    public static ActiveFire? Ignite(WorldState world, TickContext ctx, string cause, CellCoord cell, int? heatPm = null, long? causeEventId = null)
    {
        if (world.FireRules is null) return null;
        if (BuildingGroundIndex.Covering(world, cell) is { } building) return IgniteBuilding(world, ctx, cause, building, heatPm, causeEventId);
        if (world.FindCropAt(cell) is { } crop && FuelOf(world, crop) > 0)
            return Start(world, ctx, FireTarget.Crop, crop.Id.Value, cell, cause, heatPm, null, causeEventId);
        var corner = BlockOf(cell);
        return WoodsFuel(world, corner) > 0 ? Start(world, ctx, FireTarget.Woods, 0, corner, cause, heatPm, null, causeEventId) : null;
    }

    /// <summary>Acende um prédio pelo que ele é (a mesma regra de <see cref="Ignite"/>).</summary>
    public static ActiveFire? IgniteBuilding(WorldState world, TickContext ctx, string cause, Building building, int? heatPm = null, long? causeEventId = null) =>
        world.FireRules is null || building.Position is not { } at || building.UnderWork is not null || world.Fire!.DamageOf(building.Id.Value) >= world.FireRules.RuinPm
            ? null
            : Start(world, ctx, FireTarget.Building, building.Id.Value, at, cause, heatPm, null, causeEventId);

    /// <summary>O calor de um dano que atingiu <paramref name="cell"/>: se o dado diz que esse tipo de dano acende (<c>Fire.Igniting</c>), o prédio, a lavoura
    /// ou a mata dali pega fogo com o calor do golpe pelo material, ou arde mais se já queimava. Vale para qualquer origem; quem a causou responde.</summary>
    internal static void Spark(WorldState world, TickContext ctx, Npc? author, string type, double damage, CellCoord cell, Building? building, long? causeEventId = null)
    {
        if (world.FireRules is not { } rules || damage <= 0) return;
        FireSpark? spark = null;
        foreach (var known in rules.Igniting)
            if (known.Type == type) { spark = known; break; }
        if (spark is null) return;
        if (building is null && world.FindCropAt(cell) is not { } && WoodsFuel(world, BlockOf(cell)) <= 0) return;
        double fuel = building is not null ? FuelOf(world, building) : world.FindCropAt(cell) is { } crop ? FuelOf(world, crop) : rules.Fuels.WoodsPm;
        int heat = (int)Math.Min(1000, damage * spark.HeatPmPerDamage * fuel / 1000);
        if (heat < rules.OutBelowPm) return; // só chamuscou
        if (building is not null && world.Fire!.OfBuilding(building.Id.Value) is { } burning)
        {
            burning.HeatPm = Math.Min(1000, burning.HeatPm + heat);
            world.TouchFire();
            return;
        }

        var fire = building is not null ? IgniteBuilding(world, ctx, spark.Cause, building, heat, causeEventId) : Ignite(world, ctx, spark.Cause, cell, heat, causeEventId);
        if (fire is null || author is null) return;
        fire.Author = author.Id.Value;
        if (building is not null) fire.Case = LivingWorld.Simulation.Crime.Justice.OpenCaseOf(world, author, building.City, ctx.CurrentTick);
    }

    /// <summary>#1369: um frio que passou por aqui: tira calor de cada foco ao alcance (até <paramref name="radiusM"/> metros do ponto); o que cai abaixo do que se sustenta apaga na
    /// hora, com as contas de sempre.</summary>
    internal static void Quench(WorldState world, TickContext ctx, double x, double y, double radiusM, int pm)
    {
        if (world.Fire is not { Active.Count: > 0 } ledger || pm <= 0) return;
        var cell = new CellCoord((int)Math.Floor(x), (int)Math.Floor(y));
        bool cooled = false;
        foreach (var fire in ledger.Active.ToArray())
        {
            if (Gap(world, fire, cell) * world.Players.CellM > radiusM) continue;
            fire.HeatPm = Math.Max(0, fire.HeatPm - pm);
            cooled = true;
            if (fire.HeatPm < world.FireRules!.OutBelowPm) FireSpread.Extinguish(world, ctx, fire, "frio", new FireCrowd(world), ctx.CurrentMs);
        }

        if (!ledger.Burning && cooled) ledger.StepDue = true;
        if (cooled) world.TouchFire();
    }

    internal static ActiveFire? Start(WorldState world, TickContext ctx, FireTarget kind, long target, CellCoord at, string cause, int? heatPm,
        ActiveFire? parent, long? causeEventId, long? startMs = null)
    {
        var rules = world.FireRules!;
        var ledger = world.Fire!;
        if (ledger.Active.Count >= rules.MaxActive) return null;
        foreach (var other in ledger.Active)
            if (other.Kind == kind && other.Target == target && (kind != FireTarget.Woods || other.X == at.X && other.Y == at.Y)) return null;

        if (parent is not null)
            foreach (var scar in ledger.Scars)
                if (scar.Kind == kind && scar.Target == target && (kind != FireTarget.Woods || scar.X == at.X && scar.Y == at.Y)) return null;

        long now = startMs ?? ctx.CurrentMs;
        var fire = new ActiveFire
        {
            Id = ledger.NextId++,
            Kind = kind,
            Target = target,
            X = at.X,
            Y = at.Y,
            Cause = cause,
            Parent = parent?.Id ?? 0,
            StartMs = now,
            HeatPm = Math.Clamp(heatPm ?? rules.Cause(cause)?.HeatPm ?? 80, 1, 1000),
            // a casa já chamuscada tem menos o que queimar
            BurntPm = kind == FireTarget.Building ? ledger.DamageOf(target) : 0,
        };
        fire.Outbreak = parent?.Outbreak ?? fire.Id;
        fire.Author = parent?.Author;
        fire.Case = parent?.Case;
        fire.EventId = ctx.LogEvent(parent is null ? WorldEventKind.FireStarted : WorldEventKind.FireSpread,
            $"{fire.Id}|{fire.X}|{fire.Y}|{NameOf(kind)}|{target}|{cause}|{fire.Parent}", FireSystem.SystemName, parent?.EventId ?? causeEventId);
        bool first = ledger.Active.Count == 0;
        ledger.Active.Add(fire);
        ledger.Total++;
        if (first && !ledger.StepDue) ctx.ScheduleEventAtMs(now + rules.StepMinutes * 60_000L, FireSystem.SystemName, FireSystem.StepPayload);
        world.TouchFire();
        return fire;
    }

    public static string NameOf(FireTarget kind) => kind switch { FireTarget.Building => "building", FireTarget.Crop => "crop", _ => "woods" };

    // ---------------------------------------------------------------- perguntas

    /// <summary>O fogo ameaça este corpo: o prédio em que está queima, ou há fogo aberto a poucos passos dele.</summary>
    public static bool Threatens(WorldState world, Npc npc)
    {
        if (!Burning(world)) return false;
        long? inside = PlayerGround.InsideBuilding(world, npc);
        var at = PlayerGround.PoseOf(world, npc);
        foreach (var fire in world.Fire!.Active)
        {
            if (fire.Kind == FireTarget.Building) { if (inside == fire.Target) return true; continue; }
            if (inside is null && Gap(world, fire, at) <= 4) return true;
        }
        return false;
    }

    /// <summary>Alguém já viu um fogo a poucos passos deste corpo (um quarto do alcance em que ele se vê).</summary>
    internal static bool IsNear(WorldState world, Npc npc)
    {
        var at = PlayerGround.PoseOf(world, npc);
        foreach (var fire in world.Fire!.Active)
            if (fire.NoticedMs > 0 && Gap(world, fire, at) <= world.FireRules!.NoticeCells / 4.0) return true;
        return false;
    }

    /// <summary>Ninguém se muda para lá: queima agora, o fogo o deixou em ruína ou o dano o interditou (#754).</summary>
    public static bool Uninhabitable(WorldState world, long building) =>
        Cities.Works.UnsafeBuildings.Closed(world, building) || world.Fire is { } ledger && (ledger.Active.Count > 0 && ledger.OfBuilding(building) is not null || ledger.Damage.Count > 0 && ledger.DamageOf(building) >= world.FireRules!.RuinPm);

    /// <summary>#1434: por que ninguém pode morar nesta casa agora, para a recusa; nulo se pode.</summary>
    internal static string? WhyUninhabitable(WorldState world, Building house) =>
        !Uninhabitable(world, house.Id.Value) ? null
        : world.Fire?.OfBuilding(house.Id.Value) is not null ? "a casa está pegando fogo"
        : house.DamagePm >= 1000 || world.FireRules is { } rules && world.Fire?.DamageOf(house.Id.Value) >= rules.RuinPm ? "a casa está em ruína"
        : "a casa está interditada até o conserto acabar";

    /// <summary>Quem apaga ou foge de um incêndio está fora da rotina até ele acabar.</summary>
    public static bool Holds(Npc npc) => npc.BodyTask is { Action: FireCrew.Action };

    /// <summary>Quanto a oficina rende com o estrago do fogo (1 = inteira, 0 = queimando ou em ruína).</summary>
    public static double OutputFactor(WorldState world, Workplace workplace)
    {
        if (workplace.Building is { } shut && Cities.Works.UnsafeBuildings.Closed(world, shut.Value)) return 0; // #754
        if (world.Fire is not { } ledger || workplace.Building is not { } building || ledger.Active.Count == 0 && ledger.Damage.Count == 0) return 1;
        if (ledger.Active.Count > 0 && ledger.OfBuilding(building.Value) is not null) return 0;
        int damage = ledger.DamageOf(building.Value);
        return damage == 0 ? 1 : damage >= world.FireRules!.RuinPm ? 0 : 1 - damage / 1000.0;
    }

    // ---------------------------------------------------------------- combustível e distância

    internal static CellCoord BlockOf(CellCoord cell) => new(FloorTo(cell.X), FloorTo(cell.Y));

    private static int FloorTo(int v) => (v >= 0 ? v / WoodsBlock : (v - WoodsBlock + 1) / WoodsBlock) * WoodsBlock;

    /// <summary>As árvores com madeira do quadro, em ordem de célula.</summary>
    internal static List<CellCoord> TreesOf(WorldState world, CellCoord corner, long nowMs)
    {
        var trees = new List<CellCoord>();
        for (int y = corner.Y; y < corner.Y + WoodsBlock; y++)
            for (int x = corner.X; x < corner.X + WoodsBlock; x++)
                if (new CellCoord(x, y) is var cell && PlayerNature.TreeAt(world, cell) is not null && PlayerNature.Left(world, cell, nowMs) > 0) trees.Add(cell);
        return trees;
    }

    /// <summary>Quanto a mata do quadro pega fogo (milésimos): a do dado pela densidade de árvores (oito por quadro = mata fechada).</summary>
    internal static int WoodsFuel(WorldState world, CellCoord corner) =>
        world.FireRules!.Fuels.WoodsPm * Math.Min(8, TreesOf(world, corner, world.CurrentDate.TotalMilliseconds).Count) / 8;

    internal static int FuelOf(WorldState world, CropBatch crop) => crop.Status switch
    {
        CropStatus.Mature when crop.Standing > 0 => world.FireRules!.Fuels.RipeCropPm,
        _ => 0,
    };

    internal static int FuelOf(WorldState world, Building building) =>
        BuildingFootprintGenerator.WallMaterialOf(building.BuildingTypeId) == BuildingMaterial.WoodWall
            ? world.FireRules!.Fuels.WoodWallPm : world.FireRules!.Fuels.StoneWallPm;

    /// <summary>#1338: o que a lenha guardada no prédio (na casa ou no depósito) soma ao que queima nele, em milésimos; 0 no mundo sem a regra da lenha (#189).</summary>
    internal static double FirewoodFuel(WorldState world, Building building, List<Household> homes)
    {
        if (world.HearthRules is not { } hearth) return 0;
        var wood = new ResourceType(hearth.FuelResourceId);
        long units = 0;
        foreach (var household in homes) units += household.Stock.GetValueOrDefault(wood);
        foreach (var workplace in world.Workplaces)
            if (workplace.Building == building.Id) units += workplace.Stock.GetValueOrDefault(wood);
        var fuels = world.FireRules!.Fuels;
        return Math.Min(fuels.FirewoodMaxPm, units * fuels.FirewoodPmPerUnit);
    }

    /// <summary>O retângulo de um prédio no mundo (cantos inclusivos).</summary>
    internal static (int X0, int Y0, int X1, int Y1) BoxOf(Building building)
    {
        var at = building.Position!.Value;
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = int.MinValue, y1 = int.MinValue;
        foreach (var cell in BuildingLayoutCache.Of(building).GroundCells)
        {
            x0 = Math.Min(x0, cell.X); y0 = Math.Min(y0, cell.Y);
            x1 = Math.Max(x1, cell.X); y1 = Math.Max(y1, cell.Y);
        }
        return x0 == int.MaxValue ? (at.X, at.Y, at.X, at.Y) : (at.X + x0, at.Y + y0, at.X + x1, at.Y + y1);
    }

    internal static (int X0, int Y0, int X1, int Y1) BoxOf(WorldState world, ActiveFire fire) => fire.Kind switch
    {
        FireTarget.Building when world.FindBuilding(new BuildingId(fire.Target)) is { Position: not null } b => BoxOf(b),
        FireTarget.Woods => (fire.X, fire.Y, fire.X + WoodsBlock - 1, fire.Y + WoodsBlock - 1),
        FireTarget.Crop => (fire.X - CropRadius, fire.Y - CropRadius, fire.X + CropRadius, fire.Y + CropRadius),
        _ => (fire.X, fire.Y, fire.X, fire.Y),
    };

    internal static double Gap((int X0, int Y0, int X1, int Y1) a, (int X0, int Y0, int X1, int Y1) b)
    {
        double dx = Math.Max(0, Math.Max(b.X0 - a.X1, a.X0 - b.X1)), dy = Math.Max(0, Math.Max(b.Y0 - a.Y1, a.Y0 - b.Y1));
        return Math.Sqrt(dx * dx + dy * dy);
    }

    internal static double Gap(WorldState world, ActiveFire fire, CellCoord cell) => Gap(BoxOf(world, fire), (cell.X, cell.Y, cell.X, cell.Y));
}
