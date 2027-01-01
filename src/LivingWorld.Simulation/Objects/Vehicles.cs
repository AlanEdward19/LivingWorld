using System.Text.Json;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Cities.Spatial;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Objects;

/// <summary>#1426: qual veículo cada casa tem. A casa habitada que ainda não tem um escolhe pelo dado (<see cref="HomeVehiclePick"/>): o bolso, o tamanho da família, o ofício e o gosto dela, que é função da semente do
/// mundo, da casa e do modelo. O escolhido fica na casa (<see cref="Building.Vehicle"/>), com cor e idade; não muda sozinho quando nasce alguém. Antes da escolha, e sem o bloco no dado, vale o primeiro da frota.</summary>
public static class Vehicles
{
    private const double YearMs = 365.0 * 24 * WorldMillis.PerHour;
    private const int Smaller = 3; // quantas vezes, no máximo, a casa de cuja vaga o veículo não sai troca o escolhido por um mais curto
    private const int MonthHours = 8 * 22; // o mês de um turno comum

    /// <summary>O veículo da casa, no catálogo; nulo sem nenhum no dado.</summary>
    public static HomeVehicle? Of(HomeHaul haul, Building? home) =>
        home?.Vehicle is { } own && haul.Vehicle(own.Model) is { } model ? model : HomeFreight.VehicleOf(haul);

    /// <summary>O que se vê dele: o modelo, a cor e o desgaste pela idade (0 a 100).</summary>
    public static (HomeVehicle Model, string Color, int Wear) Look(WorldState world, HomeHaul haul, Building? home)
    {
        var model = Of(haul, home)!;
        if (home?.Vehicle is not { } own) return (model, model.Color, 0);
        double years = Math.Max(0, world.CurrentDate.TotalMilliseconds - own.MadeMs) / YearMs;
        return (model, own.Color, (int)Math.Clamp(100 * years / (model.LifeYears ?? 20), 0, 100));
    }

    /// <summary>O serviço que a conta de combustível mede (em litros) e corta, no dado das contas (<c>meterUses</c>, <c>blocks</c>).</summary>
    public const string Fuel = "vehicle:fuel";

    /// <summary>O veículo de <paramref name="home"/> andou <paramref name="meters"/> por conta desta casa: os litros do modelo vão ao medidor dela.</summary>
    internal static void Burn(WorldState world, Building home, long household, double meters)
    {
        if (HomeFreight.HaulOf(world) is { } haul && Of(haul, home)?.LitersPer100 is > 0 and var per) Careers.CareerWork.Meter(world, household, Fuel, meters / 100_000 * per);
    }

    /// <summary>O motivo de o veículo não sair: a conta do combustível cortada, num modelo que o gasta; nulo se ele anda. #1433: ou quebrado, ou no conserto.</summary>
    internal static string? Dry(WorldState world, Building home, long household) =>
        CarCrash.Stuck(world, home) is { } stuck ? stuck : HomeFreight.HaulOf(world) is { } haul && Of(haul, home)?.LitersPer100 is > 0 && Careers.CareerWork.ServiceCut(world, household, Fuel) ? "sem combustível: conta em atraso (pague nas Contas)" : null;

    /// <summary>O veículo da casa desta pessoa é aberto (moto, bicicleta, carroça): quem vai nele toma chuva.</summary>
    internal static bool IsOpen(WorldState world, Npc npc) =>
        HomeFreight.HaulOf(world) is { } haul && Of(haul, HomeLife.HomeOf(world, npc)) is { Open: true };

    /// <summary>As casas habitadas sem veículo escolhem o seu; ninguém compra um que não sai da vaga, e a casa da rua estreita fica com um mais curto. De hora em hora; com todas já servidas, só confere.</summary>
    internal static void Hourly(WorldState world, long nowMs)
    {
        if (HomeFreight.HaulOf(world) is not { Pick: { } rule, Fleet.Count: > 0 } haul) return;
        List<Building>? picked = null;
        foreach (var house in world.Households)
        {
            if (house.Dwelling is not { } id || house.Members.Count == 0 || world.FindBuilding(id) is not { Vehicle: null, Edit: not { Trip: not null } } home) continue;
            home.Vehicle = Pick(world, haul, rule, house, home, nowMs);
            (picked ??= []).Add(home);
        }

        if (picked is null) return;
        for (int turn = 0; turn < Smaller; turn++)
        {
            List<(Building Home, HomeVehicle Model)> shut = [];
            foreach (var home in picked)
                if (!CarBays.Leaves(world, home) && NextDown(haul, Of(haul, home)) is { } model) shut.Add((home, model));
            if (shut.Count == 0) break;
            foreach (var (home, model) in shut) home.Vehicle = Used(world, rule, model, home, nowMs);
        }
        world.TouchBuildings();
    }

    /// <summary>O maior modelo mais curto que <paramref name="now"/>, que não custa mais nem é só de quem trabalha com ele: o que compra quem não tira o de antes da rua estreita.</summary>
    private static HomeVehicle? NextDown(HomeHaul haul, HomeVehicle? now) =>
        now?.SizeM is not { Count: >= 2 } size ? null : haul.Fleet.Select(name => haul.Vehicle(name)!)
            .Where(v => v.SizeM is { Count: >= 2 } own && own[0] < size[0] && v.TradeOnly != true && (v.Price ?? 0) <= (now.Price ?? 0)).OrderByDescending(v => v.SizeM![0]).FirstOrDefault();

    internal static OwnedVehicle Pick(WorldState world, HomeHaul haul, HomeVehiclePick rule, Household house, Building home, long nowMs)
    {
        double purse = 0;
        int people = 0;
        var trades = new HashSet<string>();
        foreach (var member in house.Members)
        {
            if (world.FindNpc(member) is not { IsAlive: true } who) continue;
            people++;
            purse += who.Wallet.Amount + rule.IncomeMonths * MonthHours * (Careers.CareerWork.WagePerHourOf(world, who) ?? 0);
            if (world.Careers?.JobOf(who.Id.Value) is { } job) trades.Add(job.Career);
        }

        HomeVehicle? best = null, cheapest = null;
        double top = double.NegativeInfinity;
        foreach (var name in haul.Fleet)
        {
            var v = haul.Vehicle(name)!;
            bool trade = v.Trades?.Any(trades.Contains) == true;
            if (v.TradeOnly == true && !trade) continue;
            long price = v.Price ?? 0;
            if (cheapest is null || price < (cheapest.Price ?? 0)) cheapest = v;
            if (price > purse) continue;
            int seats = v.Seats ?? 5;
            double score = (v.Weight ?? 1) + rule.Taste * Roll(world, home, name) + (trade ? rule.Trade : 0) + rule.Price * price / Math.Max(1, purse)
                - rule.Seat * Math.Max(0, people - seats) - (trade ? 0 : rule.Spare * Math.Max(0, seats - people));
            if (score > top) (best, top) = (v, score);
        }

        return Used(world, rule, best ?? cheapest ?? HomeFreight.VehicleOf(haul)!, home, nowMs);
    }

    /// <summary>O nome do carro único de antes da frota: num mundo que não o tem, vale o primeiro da frota dele.</summary>
    private const string Plain = "car";

    /// <summary>O motivo de o autor não poder dar o modelo <paramref name="id"/> a uma casa; nulo se pode, se não pediu nenhum ou se o mundo não tem veículo (o pedido fica sem efeito).</summary>
    internal static string? Unknown(WorldState world, string? id) =>
        id is null or Plain || HomeFreight.HaulOf(world) is not { Fleet.Count: > 0 } haul || haul.Fleet.Contains(id) ? null : $"'{id}' não está na frota deste mundo (Home.haul.fleet)";

    /// <summary>A casa de <paramref name="who"/> começa com o modelo que o autor deu a ela; devolve a recusa, se há.</summary>
    internal static string? Give(WorldState world, NpcId who, string? id)
    {
        if (id is null) return null;
        if (Unknown(world, id) is { } no) return no;
        if (world.FindNpc(who)?.Household is { } family && world.FindHousehold(family)?.Dwelling is { } dwelling && world.FindBuilding(dwelling) is { } home && HomeFreight.HaulOf(world) is { Pick: { } rule } haul && haul.Fleet.Contains(id))
            home.Vehicle = Used(world, rule, haul.Vehicle(id)!, home, world.CurrentDate.TotalMilliseconds);
        return null;
    }

    private static OwnedVehicle Used(WorldState world, HomeVehiclePick rule, HomeVehicle chosen, Building home, long nowMs)
    {
        var colors = chosen.Colors ?? [chosen.Color];
        double used = Math.Min(rule.UsedYears, (chosen.LifeYears ?? 20) * 0.9) * Roll(world, home, "age");
        return new OwnedVehicle(chosen.Id, colors[(int)(Roll(world, home, "color") * colors.Count)], nowMs - (long)(used * YearMs));
    }

    /// <summary>De 0 a 1 (exclusivo), sempre o mesmo para o mundo, a casa e o assunto: não gasta sorteio de ninguém.</summary>
    private static double Roll(WorldState world, Building home, string about)
    {
        ulong hash = StableHash.Mix(unchecked((long)world.OriginSeed() * 0x2545F4914F6CDD1DL) ^ home.Id.Value);
        foreach (char c in about) hash = StableHash.Mix(unchecked((long)hash) ^ c);
        return (hash >> 11) * (1.0 / (1UL << 53));
    }

    /// <summary>Um mundo salvo quando só havia um carro abre com a frota de hoje: o carro dele, com os números que tinha, ganha a forma, e os outros modelos entram. O cenário que traz a frota dele fica como está.</summary>
    internal static ObjectCatalog? Modern(ObjectCatalog? catalog)
    {
        if (catalog?.Home is not { Haul: { Pick: null, Daily: not null, Fleet: ["car"] } haul } home || haul.Vehicle("car") is not { Shape: null, Color: "5b7fa6" } old || Fleet.Value is not { } fleet) return catalog;
        var now = fleet.Vehicle("car")! with { TrunkKg = old.TrunkKg, TrunkLiters = old.TrunkLiters, Mps = old.Mps, SizeM = old.SizeM };
        return catalog with { Home = home with { Haul = haul with { Pick = fleet.Pick, Crash = fleet.Crash, Fleet = fleet.Fleet, Vehicles = [.. haul.Vehicles.Select(v => v.Id == "car" ? now : v), .. fleet.Vehicles.Where(v => haul.Vehicle(v.Id) is null)] } } };
    }

    private static readonly Lazy<HomeHaul?> Fleet = new(() => HomeLifeLoader.Embedded("home-build")?["Home"]?.Deserialize<HomeCatalog>(new JsonSerializerOptions(JsonSerializerDefaults.Web)) is { } home ? VehicleLoader.WithReadyModels(home).Haul : null);
}
