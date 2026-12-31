using System.Text.Json.Nodes;
using LivingWorld.Api.Realtime;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.Visual.Scope;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Visual;

/// <summary>AD-172: o que o cliente recebe de um mundo RODANDO — snapshot HTTP dos escopos Mundo e Cidade a cada tick e cada delta
/// empurrado (como o fio serializa), com assinante nos dois escopos. Base das formas gravadas e do teste que confere cada uma.
/// #993: só a forma fica. Guardar as respostas inteiras até o fim da suíte segurava gigabytes de árvore JSON.</summary>
internal sealed record RunningWorldSamples(JsonNode WorldShape, JsonNode CityShape, JsonNode DeltaShape)
{
    public enum Kind { World, City, Delta }

    /// <summary>Ticks usados para gravar as formas; o teste de conformidade roda mais que isso.</summary>
    public const int RecordedTicks = 240;
    public const int Population = 40;

    private static readonly Lazy<RunningWorldSamples> Recorded = new(() =>
    {
        var shapes = new JsonNode?[3];
        Collect(RecordedTicks, (kind, sample) =>
        {
            var shape = ContractShapes.Of(sample);
            shapes[(int)kind] = shapes[(int)kind] is { } known ? ContractShapes.Merge(known, shape) : shape;
        });
        return new(shapes[0]!, shapes[1]!, shapes[2]!);
    });

    public static RunningWorldSamples ForRecording => Recorded.Value;

    /// <summary>Roda o mundo e entrega cada resposta a <paramref name="see"/>, uma por vez, na ordem em que chega.</summary>
    public static void Collect(int ticks, Action<Kind, JsonNode> see)
    {
        using var factory = new LivingWorldApiFactory();
        factory.ResetCanonicalWorld(seed: 1, initialPopulation: Population);
        var services = factory.Services;
        var gateway = services.GetRequiredService<RealtimeGateway>();
        var loop = services.GetRequiredService<TickLoopService>();
        var world = services.GetRequiredService<WorldHost>().Current;
        string cityId = world.ActiveCities().First().Id.ToString();
        AddHouseWithoutStreet(world);
        AddTrodGround(world);
        var client = factory.CreateClient();
        var (worldReader, leaveWorld) = gateway.SubscribeChannel(new VisualScope(VisualScopeKind.World, ""));
        var (cityReader, leaveCity) = gateway.SubscribeChannel(new VisualScope(VisualScopeKind.City, cityId));
        services.GetRequiredService<SimulationHost>().Resume();
        for (int t = 0; t <= ticks; t++)
        {
            if (t > 0) loop.RunOneCycle();
            ForceWeather(world, t);
            see(Kind.World, JsonNode.Parse(client.GetStringAsync("/visual/subscribe?scope=World&mode=Spectator").Result)!);
            see(Kind.City, JsonNode.Parse(client.GetStringAsync($"/visual/subscribe?scope=City&refId={cityId}&mode=Spectator").Result)!);
            while (worldReader.TryRead(out var envelope)) see(Kind.Delta, JsonNode.Parse(VisualWire.Serialize(envelope))!);
            while (cityReader.TryRead(out var envelope)) see(Kind.Delta, JsonNode.Parse(VisualWire.Serialize(envelope))!);
        }

        leaveWorld();
        leaveCity();
    }

    /// <summary>AD-173: uma casa gravada fora da frente de rua, sem quintal e sem caminho até a rua (como a de um degrau sem rua),
    /// dentro do limite da cidade: o escopo Cidade passa a mandar lote com <c>street</c> nulo e listas vazias.</summary>
    private static void AddHouseWithoutStreet(LivingWorld.Simulation.Core.WorldState world)
    {
        var city = world.ActiveCities().First();
        long population = LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(world, city.Id);
        var bounds = LivingWorld.Simulation.Cities.CityOccupancy.ResolveGrownBounds(world, city, population).Bounds;
        var streets = LivingWorld.Simulation.Cities.CityStreets.AllStreetCells(world);
        var taken = new HashSet<LivingWorld.Domain.Geography.CellCoord>();
        foreach (var (b, origin, _) in LivingWorld.Simulation.Cities.CityStreets.Placed(world, city))
            foreach (var c in LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(b))
                taken.Add(new(c.Cell.X + origin.X, c.Cell.Y + origin.Y));
        for (int y = bounds.Origin.Y; y < bounds.Origin.Y + bounds.Height; y++)
            for (int x = bounds.Origin.X; x < bounds.Origin.X + bounds.Width; x++)
            {
                var house = new LivingWorld.Domain.Cities.Buildings.Building(
                    new LivingWorld.Domain.Shared.BuildingId(world.NextBuildingId), city.Id, -1, 0, new(x, y), 0, croftCells: 0);
                var cells = LivingWorld.Domain.Cities.Buildings.BuildingFootprintGenerator.Generate(house)
                    .Select(c => new LivingWorld.Domain.Geography.CellCoord(c.Cell.X + x, c.Cell.Y + y)).ToList();
                if (!cells.All(bounds.Contains) || cells.Any(c => taken.Contains(c) || streets.Contains(c))) continue;
                if (LivingWorld.Simulation.Cities.CityStreets.LotOf(world, city, house, new(x, y), 0).Street is not null) continue;
                world.NextBuildingIdAndAdvance();
                world.AddBuilding(house);
                return;
            }
        throw new InvalidOperationException("sem lugar para a casa sem rua na amostra");
    }

    /// <summary>AD-176: o mundo da amostra nasce sem trilha (a rua vem do uso, mês a mês); aqui ganha o chão de um vilarejo já
    /// pisado — terra batida no traçado reservado, um trecho calçado e uma obra em curso — para o contrato da rua ter exemplos.</summary>
    private static void AddTrodGround(LivingWorld.Simulation.Core.WorldState world)
    {
        var ground = world.Ground!;
        var city = world.ActiveCities().First();
        var planned = LivingWorld.Simulation.Cities.CityStreets.AllStreetCells(world).OrderBy(c => c.Y).ThenBy(c => c.X).Take(12).ToList();
        foreach (var cell in planned)
        {
            int i = ground.IndexOf(cell);
            ground.AddPasses(i, 400);
            ground.SetSurface(i, LivingWorld.Simulation.Cities.Streets.GroundSurface.Dirt);
        }
        int paved = ground.IndexOf(planned[0]);
        ground.SetPaving(paved, LivingWorld.Simulation.Cities.Streets.GroundSurface.Gravel, 900);
        ground.SetSurface(paved, LivingWorld.Simulation.Cities.Streets.GroundSurface.Gravel);
        ground.Works.Add(new LivingWorld.Simulation.Cities.Streets.PavingWork
        {
            Id = ground.NextWorkId++,
            City = city.Id.Value,
            Surface = LivingWorld.Simulation.Cities.Streets.GroundSurface.Gravel,
            Cells = [ground.IndexOf(planned[1])],
            HoursTotal = 100_000,
            HoursLeft = 100_000,
        });
        ground.SurfaceVersion++;
    }

    /// <summary>AD-180: um dia de neve (com neve no chão e geada) e um de temporal (chuva forte, lamaçal, granizo) na amostra, para o
    /// contrato do tempo ter os dois casos; o resto dos dias é o tempo que o motor gerou.</summary>
    private static void ForceWeather(LivingWorld.Simulation.Core.WorldState world, int tick)
    {
        if (world.Weather is not { } weather || tick % 24 != 1) return;
        int day = tick / 24;
        foreach (var row in weather.Regions)
        {
            if (day == 2)
            {
                row.Kind = LivingWorld.Simulation.Climate.Precipitation.Snow;
                row.Wet = true; row.PrecipTenths = 60; row.SnowMm = 40; row.Frost = true;
                row.MeanCenti = -300; row.MinCenti = -800; row.MaxCenti = 100;
                row.LeafPm = 0; row.LeafPhase = LivingWorld.Simulation.Climate.LeafPhase.Bare; // AD-189
            }
            else if (day == 5)
            {
                row.Kind = LivingWorld.Simulation.Climate.Precipitation.Rain;
                row.Wet = true; row.PrecipTenths = 220; row.Storm = true; row.Hail = true; row.SoilPm = 900; row.SnowMm = 0;
                row.WindDecims = 160; row.MeanCenti = 1300;
                row.WindFromDeg = 250; row.LeafPm = 400; row.LeafPhase = LivingWorld.Simulation.Climate.LeafPhase.Falling; // AD-189
            }
        }
    }
}
