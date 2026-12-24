using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Unit.Cities;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#324 (achado na #286): nas casas geminadas do sandbox (7 e 8), o corpo de quem está em casa aparecia do outro lado da divisa, dentro da casa do vizinho
/// (Marcos em (17,20), semente 11). O ponto de uso das peças já ficava na pegada da casa dona; quem levava o corpo era o passeio à toa, que andava a célula guardada
/// do mundo através da parede geminada enquanto a pessoa estava dentro (usando a TV), e a passada horária, que tira do prédio quem não dorme nem trabalha, largava o corpo nessa célula.</summary>
public class HouseBoundary324Tests
{
    private static (WorldState World, WorldClock Clock) Load(ulong seed, bool partyWalls = false)
    {
        var root = SandboxFixtures.Parse();
        if (partyWalls) SmallMaps.OldNeighborhood(root); // #468: o bairro novo não tem casa geminada; a divisa se mede no mapa em que ela existe
        root["Seed"] = seed;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        return (world, clock);
    }

    /// <summary>Quem não está em visita e cujo corpo está no chão da casa de outra família (o detector do #286, sem a tolerância de 1 célula). O ofício chamado para consertar a casa
    /// (#431) entra como a visita: a casa o deixou entrar, e ele sai dela depois do conserto (<paramref name="calledInto"/>: a casa do chamado de cada um, até ele sair do prédio).</summary>
    private static bool InNeighbours(WorldState w, Npc n, Dictionary<long, long>? calledInto = null)
    {
        if (!n.IsAlive || Visits.Of(w, n.Id.Value) is not null || PlayerGround.InsideBuilding(w, n) is not { } b) { calledInto?.Remove(n.Id.Value); return false; }
        if (w.Households.FirstOrDefault(h => h.Dwelling?.Value == b) is not { } home || home.Id == n.Household) return false;
        if (calledInto is null) return true;
        if (HomeRepair.CallDestinationOf(w, n) == home.Location) calledInto[n.Id.Value] = b;
        return !(calledInto.TryGetValue(n.Id.Value, out var called) && called == b);
    }

    [Theory]
    [InlineData(11UL)]
    [InlineData(23UL)]
    public void Every_use_point_of_every_piece_lies_on_the_floor_of_the_house_that_owns_it(ulong seed)
    {
        var (world, _) = Load(seed);
        int checkedUses = 0;
        foreach (var building in world.Buildings.Where(b => b.Position is not null))
        {
            var pieces = HomeFurniture.Of(building, world.ObjectCatalog!);
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].Spot is null || world.ObjectCatalog!.Find(pieces[i].Id) is not { Uses: { } uses }) continue;
                foreach (var use in uses)
                {
                    var target = ObjectUsage.Resolve(world, building.Id.Value, i, use.Id);
                    Assert.True(target.IsSuccess, $"prédio {building.Id.Value}, {pieces[i].Id}/{use.Id}: {target.Error}");
                    Assert.Equal(building.Id.Value, PlayerGround.BuildingIdAt(world, target.Value!.Cell));
                    checkedUses++;
                }
            }
        }

        Assert.True(checkedUses >= 40, $"só {checkedUses} usos varridos: a varredura não pegou as casas mobiliadas");
    }

    /// <summary>A regressão do teste de jogo: uma semana do casal e dos vizinhos sem ninguém no chão da casa do outro sem visita. Na base: 8, 23 e 31 tinham Marcos
    /// em x = 17 (a casa 8) com a TV ou a mesa da casa 7 (3, 38 e 5 leituras); de 40 sementes, 15 tinham alguém do outro lado da divisa.</summary>
    [Theory]
    [InlineData(8UL)]
    [InlineData(23UL)]
    [InlineData(31UL)]
    public void Nobody_crosses_the_party_wall_into_the_neighbours_house(ulong seed)
    {
        var run = Playtest13Tests.Couple(body: false, 7, seed, r => SmallMaps.OldNeighborhood(r)); // #468: as casas 7 e 8 só são geminadas no mapa antigo
        int seen = 0;
        string first = "";
        var calledInto = new Dictionary<long, long>();
        Playtest13Tests.Live(run, 7, w =>
        {
            foreach (var n in w.Npcs)
                if (InNeighbours(w, n, calledInto) && seen++ == 0) first = $"{n.Name} em {PlayerGround.PoseOf(w, n)} (uso {n.BodyTask?.Use} do prédio {n.BodyTask?.Building})";
        });

        Assert.True(seen == 0, $"{seen} leituras de gente na casa do vizinho sem visita; a primeira: {first}");
    }

    /// <summary>Controle do detector: o corpo posto à mão na célula de divisa do vizinho (17,20), sem visita e fora do prédio, é visto (o teste acima não passa no vazio).</summary>
    [Fact]
    public void Control_a_body_put_on_the_neighbours_side_of_the_wall_is_seen()
    {
        var (world, _) = Load(11, partyWalls: true);
        var marcos = world.Npcs.Single(n => n.Name == "Marcos");
        Assert.Equal(7L, world.FindHousehold(marcos.Household!.Value)!.Dwelling!.Value.Value);
        if (marcos.Interior is not null) marcos.ExitBuilding();
        marcos.MoveTo(new CellCoord(17, 20), world.CurrentDate.TotalHours);
        Assert.Equal(8L, PlayerGround.BuildingIdAt(world, new CellCoord(17, 20)));
        Assert.True(InNeighbours(world, marcos));
    }
}
