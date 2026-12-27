using System.Buffers;
using LivingWorld.Domain.Geography;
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
    /// <returns>Se nasceu parcela (falta o chão dela).</returns>
    public static bool Survey(WorldState world)
    {
        var rules = world.EconomyRules.Tenure!;
        var ag = world.AgricultureRules;
        if (!ag.Enabled || ag.SeedPerHectare <= 0) return false;
        bool born = false;
        var book = world.TitleBook;
        foreach (var farm in world.Workplaces)
        {
            if (farm.LocationType.Id != Production.CropSystem.DefaultFarmLocationTypeId || world.FindCropAt(farm.Location) is not { ArableSeed: > 0 } field) continue;
            double hectares = field.ArableSeed / ag.SeedPerHectare;
            int count = 0;
            foreach (var p in book.Parcels) if (p.Farm == farm.Id.Value) count++;
            if (count == 0)
            {
                born = true;
                count = Math.Max(1, (int)Math.Round(hectares / rules.ParcelHectares));
                for (int i = 0; i < count; i++)
                    book.Parcels.Add(new Parcel { Id = book.NextParcelId++, City = farm.City.Value, Farm = farm.Id.Value });
            }
            foreach (var p in book.Parcels)
                if (p.Farm == farm.Id.Value) { p.Hectares = hectares / count; p.City = farm.City.Value; }
        }
        return born;
    }

    /// <summary>Cada parcela com células próprias: a que perdeu chão para prédio ou rua é demarcada de novo no lugar livre mais perto.</summary>
    public static void Mark(WorldState world)
    {
        var parcels = world.TitleBook.Parcels;
        if (parcels.Count == 0) return;
        int width = world.Map.Width;
        List<Parcel>? homeless = null;
        var wells = world.Ground?.Wells; // #194: o poço aberto na leira toma a célula dela
        foreach (var p in parcels)
        {
            bool good = p.Cells.Count > 0;
            foreach (int c in p.Cells) good &= !HasWell(c) && Free(world, c % width, c / width);
            if (good) continue;
            p.Cells.Clear();
            (homeless ??= []).Add(p);
        }
        if (homeless is null) return;
        // o chão livre lido uma vez, e as células na ordem de distância de cada fazenda: a busca de uma leira continua de onde a anterior
        // parou (o que não servia continua não servindo), em vez de varrer o mapa a cada parcela. A leira costuma estar perto: ordena só o
        // que cabe num raio, que dobra enquanto não acha; o raio maior só acrescenta no fim, então a ordem é a do mapa inteiro
        int height = world.Map.Height;
        int count = width * height;
        var open = ArrayPool<bool>.Shared.Rent(count);
        long[] near = []; // distância × células + célula: a ordem e a célula no mesmo número
        int filled = 0, radius = 0;
        var from = new CellCoord(0, 0);
        for (int y = 0; y < height; y++) for (int x = 0; x < width; x++) open[y * width + x] = Free(world, x, y);
        foreach (var p in parcels) foreach (int c in p.Cells) open[c] = false;
        for (int i = 0; i < (wells?.Count ?? 0); i++) open[wells![i].Y * width + wells[i].X] = false;
        long farm = -1;
        var next = new Dictionary<int, int>(); // tamanho → posição em near
        foreach (var p in homeless)
        {
            if (p.Farm != farm)
            {
                farm = p.Farm;
                next.Clear();
                from = world.FindWorkplace(new WorkplaceId(farm))?.Location ?? new CellCoord(0, 0);
                radius = FirstRadius / 2;
                Widen();
            }
            for (int size = world.EconomyRules.Tenure!.ParcelCells; size >= 1 && p.Cells.Count == 0; size /= 2)
            {
                int at = next.GetValueOrDefault(size);
                while ((p.Cells = Strip(open, near, filled, ref at, size, width, height)).Count == 0 && filled < count) Widen();
                next[size] = at;
            }
        }
        ArrayPool<bool>.Shared.Return(open);
        if (near.Length > 0) ArrayPool<long>.Shared.Return(near);

        bool HasWell(int cell)
        {
            for (int i = 0; i < (wells?.Count ?? 0); i++) if (wells![i].Y * width + wells[i].X == cell) return true;
            return false;
        }

        void Widen()
        {
            radius *= 2;
            int left = Math.Max(0, from.X - radius), right = Math.Min(width - 1, from.X + radius);
            int top = Math.Max(0, from.Y - radius), bottom = Math.Min(height - 1, from.Y + radius);
            int room = Math.Max(0, right - left + 1) * Math.Max(0, bottom - top + 1);
            if (near.Length < room)
            {
                if (near.Length > 0) ArrayPool<long>.Shared.Return(near);
                near = ArrayPool<long>.Shared.Rent(room);
            }
            filled = 0;
            for (int y = top; y <= bottom; y++)
                for (int x = left; x <= right; x++)
                {
                    long dx = x - from.X, dy = y - from.Y, away = dx * dx + dy * dy;
                    if (away <= (long)radius * radius) near[filled++] = away * count + y * width + x;
                }
            near.AsSpan(0, filled).Sort();
        }
    }

    /// <summary>O primeiro raio, em células, em que se procura a leira.</summary>
    private const int FirstRadius = 16;

    public static bool Free(WorldState world, int x, int y)
    {
        var cell = new CellCoord(x, y);
        if (!world.Map.TryGetCell(cell, out var ground) || ground.HasWater || BuildingGroundIndex.Covered(world, cell)) return false;
        return world.Ground is not { } streets || streets.PavingAt(y * world.Map.Width + x) == GroundSurface.None;
    }

    /// <summary>A leira livre com o meio mais perto da fazenda, com ~<paramref name="size"/> células, já tirada do chão livre.</summary>
    private static List<int> Strip(bool[] open, long[] near, int filled, ref int at, int size, int width, int height)
    {
        int w = Math.Max(1, (int)Math.Sqrt(size / 2.0)), h = size / w;
        for (int count = width * height; at < filled; at++)
        {
            int cell = (int)(near[at] % count), left = cell % width - w / 2, top = cell / width - h / 2;
            if (left < 0 || top < 0 || left + w > width || top + h > height) continue;
            bool free = true;
            for (int j = 0; free && j < h; j++) for (int i = 0; free && i < w; i++) free = open[(top + j) * width + left + i];
            if (!free) continue;
            var cells = new List<int>(w * h);
            for (int j = 0; j < h; j++) for (int i = 0; i < w; i++) cells.Add((top + j) * width + left + i);
            foreach (int c in cells) open[c] = false;
            return cells;
        }
        return [];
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
            long spare = farm.Treasury.Amount - 2 * Payroll.Total(world, farm);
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
