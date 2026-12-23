using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Labor;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Economy.Tenure;

/// <summary>A terra arável em parcelas (#171): cada uma com hectares, um pedaço de chão só dela e um dono; quem a lavra é a fazenda, que
/// paga a renda do ano ao dono particular, em moeda ou, sem caixa, em grão.</summary>
internal static class Fields
{
    /// <summary>Demarca a terra de cada fazenda que ainda não tem parcelas e ajusta os hectares quando a terra arável muda.</summary>
    public static void Survey(WorldState world)
    {
        var rules = world.EconomyRules.Tenure!;
        var ag = world.AgricultureRules;
        if (!ag.Enabled || ag.SeedPerHectare <= 0) return;
        var book = world.TitleBook;
        foreach (var farm in world.Workplaces)
        {
            if (farm.LocationType.Id != Production.CropSystem.DefaultFarmLocationTypeId || world.FindCropAt(farm.Location) is not { ArableSeed: > 0 } field) continue;
            double hectares = field.ArableSeed / ag.SeedPerHectare;
            int count = 0;
            foreach (var p in book.Parcels) if (p.Farm == farm.Id.Value) count++;
            if (count == 0)
            {
                count = Math.Max(1, (int)Math.Round(hectares / rules.ParcelHectares));
                for (int i = 0; i < count; i++)
                    book.Parcels.Add(new Parcel { Id = book.NextParcelId++, City = farm.City.Value, Farm = farm.Id.Value });
            }
            foreach (var p in book.Parcels)
                if (p.Farm == farm.Id.Value) { p.Hectares = hectares / count; p.City = farm.City.Value; }
        }
    }

    /// <summary>Cada parcela com células próprias: a que perdeu chão para prédio ou rua é demarcada de novo no lugar livre mais perto.</summary>
    public static void Mark(WorldState world)
    {
        var parcels = world.TitleBook.Parcels;
        if (parcels.Count == 0) return;
        int width = world.Map.Width;
        var taken = new HashSet<int>();
        List<Parcel>? homeless = null;
        foreach (var p in parcels)
        {
            bool good = p.Cells.Count > 0;
            foreach (int c in p.Cells) good &= Free(world, c % width, c / width);
            if (good) foreach (int c in p.Cells) taken.Add(c);
            else { p.Cells.Clear(); (homeless ??= []).Add(p); }
        }
        if (homeless is null) return;
        foreach (var p in homeless)
        {
            var at = world.FindWorkplace(new WorkplaceId(p.Farm))?.Location ?? new CellCoord(0, 0);
            for (int size = world.EconomyRules.Tenure!.ParcelCells; size >= 1 && p.Cells.Count == 0; size /= 2)
                p.Cells = Strip(world, taken, at, size);
            foreach (int c in p.Cells) taken.Add(c);
        }
    }

    public static bool Free(WorldState world, int x, int y)
    {
        var cell = new CellCoord(x, y);
        if (!world.Map.TryGetCell(cell, out var ground) || ground.HasWater || BuildingGroundIndex.Covered(world, cell)) return false;
        return world.Ground is not { } streets || streets.PavingAt(y * world.Map.Width + x) == GroundSurface.None;
    }

    /// <summary>A leira livre mais perto da fazenda, com ~<paramref name="size"/> células; fora dos lotes da cidade antes de dentro.</summary>
    private static List<int> Strip(WorldState world, HashSet<int> taken, CellCoord from, int size)
    {
        int w = Math.Max(1, (int)Math.Sqrt(size / 2.0)), h = size / w;
        int width = world.Map.Width, height = world.Map.Height;
        var lots = new HashSet<int>();
        (int X, int Y)? best = null;
        long bestCost = long.MaxValue;
        for (int y = 0; y + h <= height; y++)
            for (int x = 0; x + w <= width; x++)
            {
                long dx = x + w / 2 - from.X, dy = y + h / 2 - from.Y;
                long cost = dx * dx + dy * dy;
                if (cost >= bestCost) continue;
                bool free = true;
                for (int j = 0; free && j < h; j++)
                    for (int i = 0; free && i < w; i++)
                        free = !taken.Contains((y + j) * width + x + i) && Free(world, x + i, y + j);
                if (!free) continue;
                best = (x, y);
                bestCost = cost;
            }
        var cells = new List<int>();
        if (best is not { } at) return cells;
        for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) cells.Add((at.Y + j) * width + at.X + i);
        return cells;
    }

    /// <summary>Uma vez por ano: a renda de cada parcela particular sai do caixa da fazenda acima de duas folhas; sem caixa, em grão do
    /// estoque dela para a casa do dono; sem nenhum dos dois, o ano é perdoado.</summary>
    public static void PayRent(WorldState world, TickContext ctx)
    {
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        foreach (var p in world.TitleBook.Parcels)
        {
            if (!Deeds.Alive(world, p.Owner) || world.FindWorkplace(new WorkplaceId(p.Farm)) is not { } farm) continue;
            var owner = world.FindNpc(new NpcId(p.Owner))!;
            long rent = HousePricing.YearRent(world, p);
            if (rent <= 0) continue;
            long spare = farm.Treasury.Amount - 2 * Payroll.Due(world, farm).Sum(d => d.Wage.Amount);
            string how = "moeda";
            long units = 0;
            if (spare >= rent && farm.TryDebitTreasury(new Money(rent)).IsSuccess) owner.CreditWallet(new Money(rent));
            else
            {
                units = rent / Math.Max(1, farm.Prices.GetValueOrDefault(food, 1));
                var home = owner.Household is { } id ? world.FindHousehold(id) : null;
                if (units <= 0 || home is null || farm.Stock.GetValueOrDefault(food) < 4 * units || !farm.Withdraw(food, units).IsSuccess) continue;
                home.Deposit(food, units);
                how = "grao";
                rent = 0;
            }
            ctx.LogEvent(LivingWorld.Domain.History.WorldEventKind.LandRentPaid, $"{p.Id}|{owner.Id.Value}|{farm.Id.Value}|{rent}|{units}|{how}",
                sourceSystem: TenureSystem.SystemName);
        }
    }
}
