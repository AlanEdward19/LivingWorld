using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Emergence;

/// <summary>Quanto dura ir de um lugar a outro: o caminho, o corpo, a carga e o chão do dia, com o que a pessoa tem de fato para levar e
/// atravessar (embarcação, veículo, peça de ar). #175: o bônus de passo por cidade saiu com a tecnologia antiga; quem anda mais depressa é
/// quem tem com que.</summary>
public static class Mobility
{
    /// <summary>Ponto único da duração de um deslocamento de NPC (trabalho, cama, mercado, visita, migração): custo do mapa
    /// escalado pelo corpo/poder. Local distinto custa ao menos 1 tick.
    /// #353: as horas de cima do caminho real (a conta de <see cref="TravelMs"/>), um arredondamento só: o chão do dia alonga as horas
    /// fracionárias, não a hora já arredondada (a ida de segundos na lama era 1 h × 1,1 → 2 h). É a pergunta "quantas horas, no
    /// máximo?" (é longe?, o lanche da viagem); quanto a viagem ocupa no passo de hora cheia é <see cref="HourlyTicks"/>.</summary>
    public static long TravelTicks(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier) =>
        TravelTicks(world, npc, origin, destination, bodyMultiplier, weather: true);

    /// <summary><paramref name="weather"/> = false: a distância de caminhada sem o chão do dia (lama, neve), para quem só pergunta
    /// "é perto?" (AD-180).</summary>
    public static long TravelTicks(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier, bool weather) =>
        origin == destination ? 0 : WholeHours(TravelHours(world, npc, origin, destination, bodyMultiplier, sheltered: !weather));

    /// <summary>#353: quantas horas cheias a viagem ocupa no passo de hora em hora: o caminho real (<see cref="TravelMs"/>) mais o que as
    /// idas de antes deixaram de cobrar (<see cref="Npc.TravelCarryMs"/>), na hora mais perto. A ida de segundos ocupa 0 h: chega e começa
    /// o motivo no mesmo tick. As sobras somam, e a ida que passa da meia hora acumulada ocupa uma hora: o tempo de caminho do mundo é o
    /// real, sem ninguém parado uma ou duas horas "em viagem" por um trajeto de segundos. No passo fino a viagem é em ms.</summary>
    public static long HourlyTicks(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier) =>
        origin == destination ? 0 : HourlyTicks(world, npc, TravelMs(world, npc, origin, destination, bodyMultiplier));

    /// <summary>#353: <see cref="HourlyTicks(WorldState, Npc, CellCoord, CellCoord, double)"/> com o caminho já medido (<paramref name="walkMs"/>). Quem
    /// corre do vendaval não paga agora a sobra das idas de antes: a corrida de dois minutos não vira uma hora na rua (ela fica para a próxima ida).</summary>
    public static long HourlyTicks(WorldState world, Npc npc, long walkMs)
    {
        if (walkMs <= 0) return 0;
        long due = walkMs + npc.TravelCarryMs;
        if (npc.TravelCarryMs > 0 && walkMs < WorldMillis.PerHour / 2 && due >= WorldMillis.PerHour / 2 && LivingWorld.Simulation.Climate.Gales.RefugeFor(world, npc) is not null) return 0;
        return due <= 0 ? 0 : (due + WorldMillis.PerHour / 2) / WorldMillis.PerHour;
    }

    /// <summary>#353: a chegada de hora em hora acerta a sobra: o caminho real (<paramref name="walkMs"/>) e a sobra de antes, menos o
    /// tempo que a viagem ocupou (<paramref name="elapsedMs"/>), dentro de meia hora para cada lado (a viagem atrasada por outra coisa não
    /// vira dívida; a sobra nunca passa a ida da hora de cima, o teto de <see cref="TravelTicksCeiling"/>).</summary>
    public static void SettleHourlyTrip(Npc npc, long walkMs, long elapsedMs)
    {
        if (walkMs <= 0) return;
        long left = walkMs + npc.TravelCarryMs - elapsedMs;
        npc.SetTravelCarryMs((int)Math.Clamp(left, -WorldMillis.PerHour / 2, WorldMillis.PerHour / 2 - 1));
    }

    /// <summary>AD-197h: a mesma duração de <see cref="TravelTicks"/> no passo fino, em milissegundos e sem arredondar para a hora: o custo
    /// do caminho (rota real, água, mapa) × corpo × carga, alongado pelo chão do dia. Um trajeto
    /// curto leva minutos. Ao menos um segundo entre lugares distintos; 0 no mesmo lugar.</summary>
    public static long TravelMs(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier, bool sheltered = false, bool step = false)
    {
        if (origin == destination) return 0;
        return Math.Max(WorldMillis.PerSecond, (long)Math.Ceiling(TravelHours(world, npc, origin, destination, bodyMultiplier, sheltered, step) * WorldMillis.PerHour));
    }

    /// <summary>#353: as horas do caminho sem arredondar, a conta única de <see cref="TravelMs"/>, <see cref="TravelTicks"/> e
    /// <see cref="HourlyTicks"/>: o custo do caminho (rota real, água, mapa) × corpo × carga e o chão do dia.
    /// <paramref name="sheltered"/>: sem o chão do dia (debaixo de teto, #255; ou a pergunta "é perto?", AD-180). <paramref name="step"/>:
    /// sem o chão de dentro do lote no passo fino (#660): o passo do jogador para a célula ao lado, que não passa pela soleira, e a ida que foi
    /// cobrada de hora em hora.</summary>
    private static double TravelHours(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier, bool sheltered, bool step = false)
    {
        // #179: com a regra da carga puxada, o meio, o piso e a subida dizem o passo
        double body = Math.Max(0.1, bodyMultiplier * (world.InventionRules?.Haul is null ? LoadFactor(world, npc)
            : LivingWorld.Simulation.Invention.Transport.PaceFactor(world, npc, origin, destination))); // AD-179 (item 175): andar carregado é mais lento
        LivingWorld.Simulation.Cities.Streets.StreetRoute? route = null;
        double cost;
        int water;
        if (step && Math.Abs(origin.X - destination.X) <= 1 && Math.Abs(origin.Y - destination.Y) <= 1 && LivingWorld.Simulation.Cities.Streets.StreetRoutes.FenceBetween(world, origin, destination))
        {
            // #674: o passo que pula a cerca custa o pulo, não a volta pelo portão (quem pode pular: Escape.Hops)
            cost = LivingWorld.Domain.Geography.Spatial.MovementCost.Between(world.Map, origin, destination) * (1 + LivingWorld.Simulation.Cities.Streets.Escape.HopCells(world));
            water = 0;
        }
        else if (world.StreetsOn)
        {
            route = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Get(world, origin, destination);
            cost = route.Cost;
            water = route.Water;
            // #660 (AD-418): no passo fino, o chão de dentro do lote nas pontas (o que a ida desenha); de hora em hora a ida já é o resumo da hora
            if (world.FineTime && !step) cost += LivingWorld.Simulation.Cities.Streets.StreetRoutes.InsideCost(world, origin, destination);
        }
        else
        {
            cost = LivingWorld.Domain.Geography.Spatial.MovementCost.Between(world.Map, origin, destination);
            water = world.InventionOn ? LivingWorld.Simulation.Invention.WaterCrossing.CellsBetween(world.Map, origin, destination) : 0;
        }
        if (water > 0 && world.InventionOn)
        {
            int craft = npc.Household is { } h ? LivingWorld.Simulation.Invention.Gear.CraftOf(world, npc, h.Value).SpeedMmS : 0;
            double extra = LivingWorld.Simulation.Invention.WaterCrossing.ExtraCost(world.Map, world.InventionRules!, water, craft);
            if (!sheltered && world.Invention!.AirDesigns is not null && npc.Household is { } house) // #178: ou pelo ar, com o vento do dia
                extra = LivingWorld.Simulation.Invention.AirCrossing.Cheaper(world, npc, house.Value, water, origin, destination, extra);
            cost += extra;
        }
        double hours = Math.Max(0, cost) * body;
        // #255: o passo debaixo de teto (o piso da casa, a porta) não pega neve nem lama: só o corpo que anda de verdade pede isto
        if (!sheltered) hours = WeatheredHours(world, origin, destination, hours, route);
        return hours;
    }

    /// <summary>A hora de cima, ao menos uma (lugares distintos).</summary>
    private static long WholeHours(double hours) => Math.Max(1, (long)Math.Ceiling(hours));

    /// <summary>AD-187: <c>TravelTicks(..., weather: false) &gt; threshold</c> (a pergunta "é longe?"), sem buscar a rota quando o piso
    /// do custo já passa do limite: o tempo só cresce com o custo, e a água a pé só soma. Com embarcação da casa (remar pode poupar
    /// tempo) ou o piso abaixo do limite, a conta inteira de sempre.</summary>
    public static bool FartherThan(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier, long threshold)
    {
        if (world.StreetsOn && origin != destination && !LivingWorld.Simulation.Invention.Transport.Laden(world, npc.Id.Value) // #179: o passo do meio depende da rota
            && LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostFloor(world, origin, destination) is { } floor
            && !(world.InventionOn && npc.Household is { } h && LivingWorld.Simulation.Invention.Gear.CraftOf(world, npc, h.Value).SpeedMmS > 0))
        {
            double least = Math.Max(0, floor) * Math.Max(0.1, bodyMultiplier * LoadFactor(world, npc));
            if (WholeHours(least) > threshold) return true;
        }
        // #214: nem a rota quando o teto já cabe (o tempo real nunca passa dele): com a vila em metros, o passeio pergunta "é longe de
        // casa?" de muito mais células, e quase todas ficam a minutos; a resposta é a mesma da conta inteira
        if (TravelTicksCeiling(world, npc, origin, destination, bodyMultiplier) is { } ceiling && ceiling <= threshold) return false;
        return TravelTicks(world, npc, origin, destination, bodyMultiplier, weather: false) > threshold;
    }

    /// <summary>AD-287 (#245): um teto de <see cref="TravelTicks(WorldState, Npc, CellCoord, CellCoord, double)"/> e de
    /// <see cref="HourlyTicks"/> (com o tempo do dia) sem buscar a rota: o teto do custo (<c>StreetRoutes.CostCeiling</c>, que já cobre a
    /// água) pela mesma conta, com o chão do dia no pior caso (a rota toda sem calçamento ou toda calçada, o que alongar mais). Cada passo
    /// da conta só cresce com o custo, então o tempo real nunca passa do teto (#353: e a hora mais perto, com a sobra de até meia hora, não
    /// passa da hora de cima). Nulo sem a rua de verdade, no mesmo lugar ou quando não há teto barato. <paramref name="toWork"/>: a ida da pessoa
    /// ao posto (verdadeiro) ou à cama, que a hora pergunta de novo (#525): o teto do caminho fica guardado por pessoa.</summary>
    public static long? TravelTicksCeiling(WorldState world, Npc npc, CellCoord origin, CellCoord destination, double bodyMultiplier, bool? toWork = null)
    {
        if (!world.StreetsOn || origin == destination || LivingWorld.Simulation.Invention.Transport.Laden(world, npc.Id.Value)
            || (toWork is { } work ? LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostCeiling(world, origin, destination, npc.Id.Value, work, inside: world.FineTime)
                : LivingWorld.Simulation.Cities.Streets.StreetRoutes.CostCeiling(world, origin, destination)) is not { } ceiling) return null;
        if (world.FineTime && toWork is null) ceiling += LivingWorld.Simulation.Cities.Streets.StreetRoutes.InsideCost(world, origin, destination); // #660: a mesma parcela de TravelHours
        double hours = Math.Max(0, ceiling) * Math.Max(0.1, bodyMultiplier * LoadFactor(world, npc));
        if (LivingWorld.Simulation.Climate.WeatherNow.SlowsTravel(world, origin, out var row))
            hours *= Math.Max(LivingWorld.Simulation.Climate.WeatherNow.TravelFactor(world, row, 0),
                LivingWorld.Simulation.Climate.WeatherNow.TravelFactor(world, row, 1000));
        return Math.Max(1, (long)Math.Ceiling(hours + 1e-9));
    }

    /// <summary>AD-180: lama na parte sem calçamento da rota e neve na rota toda alongam a viagem (o tempo do lugar de saída), sobre as
    /// horas fracionárias (#353: um arredondamento só, depois).</summary>
    /// AD-187: <paramref name="route"/> é a rota já buscada para o tempo da viagem (a mesma do cache): não se procura de novo.
    private static double WeatheredHours(WorldState world, CellCoord origin, CellCoord destination, double hours,
        LivingWorld.Simulation.Cities.Streets.StreetRoute? route = null)
    {
        if (hours <= 0 || !LivingWorld.Simulation.Climate.WeatherNow.SlowsTravel(world, origin, out var row)) return hours;
        int soft = route is null ? LivingWorld.Simulation.Cities.Streets.StreetRoutes.SoftPm(world, origin, destination)
            : LivingWorld.Simulation.Cities.Streets.StreetRoutes.SoftPmOf(world, route, origin, destination);
        return hours * LivingWorld.Simulation.Climate.WeatherNow.TravelFactor(world, row, soft);
    }

    /// <summary>AD-179 (item 175): quanto a carga a pé alonga o passo, com a rua de verdade ligada: 1 + quilos levados ×
    /// <see cref="LivingWorld.Domain.Cities.StreetRules.CarryPmPerKg"/> milésimos, até <see cref="LivingWorld.Domain.Cities.StreetRules.CarryMaxKg"/>
    /// quilos. A carga é a que a pessoa leva (<c>InventionLedger.Carried</c>: comida e água da viagem, espólio) mais o recurso nas
    /// mãos (<see cref="Npc.CarriedQuantity"/>). Sem carga, 1 (o caminho comum, sem custo).</summary>
    public static double LoadFactor(WorldState world, Npc npc)
    {
        if (!world.StreetsOn || world.InventionRules is not { } rules) return 1.0;
        long grams = world.Invention?.CarriedGrams(npc.Id.Value, rules) ?? 0;
        if (npc.Arms is { } arms) grams += arms.Grams; // #201: a criança no colo pesa no passo
        if (npc.CarriedQuantity > 0) grams += npc.CarriedQuantity * rules.UnitGramsOf(npc.CarriedResourceId);
        if (grams <= 0) return 1.0;
        return LoadFactorOfKg(world.StreetRules, grams / 1000.0);
    }

    /// <summary>O fator de passo de uma carga em quilos (o material de obra usa o mesmo).</summary>
    public static double LoadFactorOfKg(LivingWorld.Domain.Cities.StreetRules rules, double kg) =>
        1.0 + Math.Min(Math.Max(0, kg), rules.CarryMaxKg) * rules.CarryPmPerKg / 1000.0;

    /// <summary>Trajeto de compra do domicílio (casa ↔ mercado): o mesmo custo de mapa da memória de trajetos, com a água do
    /// caminho e a embarcação da casa quando a invenção está ligada (AD-141).</summary>
    public static long HouseholdTicks(WorldState world, LivingWorld.Domain.Population.Family.Household household, CellCoord origin, CellCoord destination)
    {
        if (origin == destination) return 0;
        LivingWorld.Simulation.Cities.Streets.StreetRoute? route = null;
        double hours;
        if (world.StreetsOn)
        {
            route = LivingWorld.Simulation.Cities.Streets.StreetRoutes.Get(world, origin, destination);
            hours = WithWater(world, household.Id, route.Cost, route.Water, origin, destination);
        }
        else
        {
            int water = world.InventionOn ? LivingWorld.Simulation.Invention.WaterCrossing.CellsBetween(world.Map, origin, destination) : 0;
            // sem água e sem o chão do dia, a hora de cima guardada por par (a mesma conta); com ele, o custo cru
            hours = water > 0
                ? WithWater(world, household.Id, LivingWorld.Domain.Geography.Spatial.MovementCost.Between(world.Map, origin, destination), water, origin, destination)
                : LivingWorld.Simulation.Climate.WeatherNow.SlowsTravel(world, origin, out _)
                    ? LivingWorld.Domain.Geography.Spatial.MovementCost.Between(world.Map, origin, destination)
                    : LivingWorld.Simulation.Economy.Market.TravelTicksCache.Between(world.Map, origin, destination);
        }
        // #353: o chão do dia sobre as horas do caminho e um arredondamento só (era a hora de cima vezes o fator, de novo para cima)
        return WholeHours(WeatheredHours(world, origin, destination, hours, route));
    }

    /// <summary>AD-176/AD-141: o custo do caminho com a água dele (o vau a pé ou a embarcação da casa), quando a invenção está ligada.</summary>
    private static double WithWater(WorldState world, HouseholdId household, double cost, int water, CellCoord origin, CellCoord destination)
    {
        if (water > 0 && world.InventionOn)
        {
            var rules = world.InventionRules!;
            double extra = LivingWorld.Simulation.Invention.WaterCrossing.ExtraCost(world.Map, rules, water, world.Invention!.BestCraftSpeed(household.Value, rules));
            cost += world.Invention.AirDesigns is null ? extra // #178: ou pelo ar, com o vento do dia
                : LivingWorld.Simulation.Invention.AirCrossing.Cheaper(world, null, household.Value, water, origin, destination, extra);
        }
        return Math.Max(0, cost);
    }
}
