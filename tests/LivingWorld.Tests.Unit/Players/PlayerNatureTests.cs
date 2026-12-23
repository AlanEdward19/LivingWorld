using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Works;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#237: a água só se oferece e se aceita com o corpo ao alcance dela (uma célula, da posição fina à borda). #239: a mata ao
/// alcance oferece buscar material pela conta dos NPCs da obra (horas de cortar, carga), com o corpo ocupado esse tempo.</summary>
public class PlayerNatureTests
{
    private static bool Open(WorldState w, CellCoord c) =>
        w.Map.TryGetCell(c, out var cell) && !cell.HasWater && PlayerGround.At(w, c) is null;

    private static CellCoord NearWater(WorldState w, Npc npc, int away)
    {
        var home = w.FindHousehold(npc.Household!.Value)!.Location;
        foreach (var water in w.Map.Cells.Where(c => c.HasWater).Select(c => c.Coord)
                     .OrderBy(c => Math.Abs(c.X - home.X) + Math.Abs(c.Y - home.Y)))
            for (int dy = -away; dy <= away; dy++)
                for (int dx = -away; dx <= away; dx++)
                {
                    var cell = new CellCoord(water.X + dx, water.Y + dy);
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != away || !Open(w, cell)) continue;
                    bool clear = true; // nenhuma outra água a uma célula do corpo
                    for (int y = -1; y <= 1; y++)
                        for (int x = -1; x <= 1; x++)
                            if (w.Map.TryGetCell(new CellCoord(cell.X + x, cell.Y + y), out var near) && near.HasWater && away > 1) clear = false;
                    if (clear) return cell;
                }
        throw new InvalidOperationException("sem água");
    }

    [Fact]
    public void Water_is_offered_only_beside_it_and_the_command_refuses_from_afar()
    {
        var (arm, npc, service) = Body(3);
        var w = arm.World;
        var far = NearWater(w, npc, 2);
        Place(w, npc, far);
        Assert.DoesNotContain(PlayerService.Reach(w, "alan")!, o => o.Kind == "water");
        var someWater = w.Map.Cells.First(c => c.HasWater).Coord;
        string hash = WorldSnapshot.CanonicalHash(w);
        var refused = service.Interact(w, "alan", "water", PlayerInteractions.WaterId(someWater), "drink");
        Assert.False(refused.IsSuccess);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(w));

        var beside = NearWater(w, npc, 1);
        Place(w, npc, beside);
        var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "water");
        Assert.True(service.Interact(w, "alan", "water", offer.Id, "drink").IsSuccess);
    }

    /// <summary>#237: o alcance da água é o do corpo AGORA. A pose gravada só anda com um comando de andar; o corpo que se afasta da fonte
    /// (a leitura da oferta e o "beber" chegando uma latência depois do último passo) já saiu do alcance e a oferta some e o comando é
    /// recusado, em vez de valerem pela posição de antes.</summary>
    [Fact]
    public void Water_leaves_the_offer_as_the_body_walks_away_even_before_the_next_walk_command_arrives()
    {
        var (arm, npc, service) = Body(3);
        var w = arm.World;
        bool Dry(int x, int y) => w.Map.TryGetCell(new CellCoord(x, y), out var m) && !m.HasWater;
        var water = w.Map.Cells.Where(c => c.HasWater).Select(c => c.Coord).OrderBy(c => c.Y).ThenBy(c => c.X)
            .First(c => Enumerable.Range(1, 3).All(i => Open(w, new CellCoord(c.X + i, c.Y)) && Dry(c.X + i, c.Y - 1) && Dry(c.X + i, c.Y + 1)) && Dry(c.X + 4, c.Y));
        Place(w, npc, new CellCoord(water.X + 1, water.Y));
        long now = w.CurrentDate.TotalMilliseconds;
        // 0,95 célula da água (dentro do alcance de 1), andando para longe dela
        npc.SetFine(new FinePose((water.X + 1) * FinePose.PerCell + 950, water.Y * FinePose.PerCell + 500, 1000, 0, now));
        var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "water");
        Assert.Equal(PlayerInteractions.ReachCells, offer.ReachCells);

        Wait(arm, 300); // o próximo comando de andar ainda não chegou: o corpo seguiu o rumo
        Assert.DoesNotContain(PlayerService.Reach(w, "alan")!, o => o.Kind == "water");
        string hash = WorldSnapshot.CanonicalHash(w);
        Assert.False(service.Interact(w, "alan", "water", offer.Id, "drink").IsSuccess);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(w)); // ler a oferta e a recusa não mudam o mundo
    }

    internal static (Arm Arm, Npc Npc, PlayerService Service, CellCoord Tree) InTheWoods(ulong seed)
    {
        var (arm, npc, service) = Body(seed);
        var w = arm.World;
        var cell = w.Map.Cells.Select(c => c.Coord).Where(c => PlayerNature.TreeAt(w, c) is not null)
            .OrderBy(c => c.Y).ThenBy(c => c.X).First();
        Place(w, npc, cell);
        // #205: a casa tem o machado; sem ele o corte é 5 vezes mais lento e o corpo larga antes (WorksLabourTests cobre os dois ritmos)
        w.FindHousehold(npc.Household!.Value)!.Deposit(new ResourceType(LivingWorld.Simulation.Cities.Works.Felling.ToolOf(w)!.Value), 1);
        return (arm, npc, service, cell);
    }

    [Fact]
    public void In_the_woods_gathering_runs_until_the_tree_is_out_and_hands_the_wood_over_unit_by_unit()
    {
        var (arm, npc, service, at) = InTheWoods(3);
        var w = arm.World;
        var wood = new ResourceType(w.StreetRules.HouseMaterialResourceId);
        PlayerNature.Take(w, at, w.CurrentDate.TotalMilliseconds, PlayerNature.Capacity(w, at) - 3); // sobram três (24 h de corte): o corpo aguenta sem beber
        var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");
        Assert.Equal(["gather"], offer.Verbs);
        Assert.Equal("Árvore", offer.Label);
        Assert.NotNull(offer.Fx);

        long now = w.CurrentDate.TotalMilliseconds;
        var home = w.FindHousehold(npc.Household!.Value)!;
        long cap = WorkHaul.CapacityUnits(w, npc, wood);
        double perUnitMs = (double)WorkHaul.CutHours(w, home.Location, new CellCoord(offer.X, offer.Y), cap)
            * LivingWorld.Simulation.Cities.Works.Felling.Factor(w, npc, at, tooled: true) * WorldMillis.PerHour / cap; // #205: a árvore e o corpo contam
        var done = service.Interact(w, "alan", "nature", offer.Id, "gather");
        Assert.True(done.IsSuccess, done.Error);
        long units = done.Value!.Quantity;
        Assert.Equal(offer.Resources.Single().Quantity, units);
        Assert.Equal(3, units); // a sessão é o período todo até a árvore acabar, no limite das mãos (cap)
        Assert.InRange(units, 1, cap);
        Assert.False(npc.IsCarrying); // #243: nada entregue de antemão; a madeira sai unidade a unidade

        // #241: só o corte da carga, na taxa dos NPCs, e no máximo uma jornada (não os ~67 h do lote inteiro da obra)
        long duration = npc.StepReadyAtMs - now;
        Assert.Equal((long)Math.Ceiling(perUnitMs) * units, duration);
        var busy = PlayerTasks.Of(w, npc)!;
        Assert.Equal(("gather", now + duration, duration, duration), (busy.Action, busy.UntilMs, busy.TotalMs, busy.RemainingMs));
        Assert.Equal((units, 0L), (busy.Units, busy.Done));

        // ocupado: nem anda nem busca de novo
        Assert.DoesNotContain(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");
        var step = service.Walk(w, "alan", 1000, 0);
        Assert.False(step.IsSuccess);

        while (PlayerTasks.Of(w, npc) is not null) arm.Clock.Tick(w, 600_000); // o corte inteiro, de dez em dez minutos
        Assert.Equal(wood.Id, npc.CarriedResourceId);
        Assert.Equal(units, npc.CarriedQuantity);

        Place(w, npc, home.Location);
        long before = home.Stock.GetValueOrDefault(wood);
        Assert.True(service.Interact(w, "alan", "stock", home.Id.Value, "deposit").IsSuccess);
        Assert.Equal(before + units, home.Stock.GetValueOrDefault(wood));
    }

    [Fact]
    public void The_offer_exists_only_within_one_and_a_half_meters_of_a_tree_that_the_client_draws()
    {
        var (arm, npc, service, at) = InTheWoods(3);
        var w = arm.World;
        // a árvore do cliente: a mesma célula e o mesmo tronco (paridade com scenery.gd, também travada no teste Godot)
        Assert.Equal(0.9912, PlayerNature.CellHash(new CellCoord(3, 5)), 4);
        Assert.Equal(0.8887, PlayerNature.CellHash(new CellCoord(12, 40), 1), 4);
        Assert.Equal(0.3875, PlayerNature.CellHash(new CellCoord(-4, 7), 2), 4);

        // longe de qualquer árvore (terra seca fora da cidade, sem tronco a 1,5 m): nada para cortar, comando recusado sem mudar o mundo
        var bare = w.Map.Cells.Select(c => c.Coord).Where(c => !w.Map.CellAt(c).HasWater && PlayerGround.At(w, c) is null
            && PlayerNature.NearestWithinReach(w, c, null) is null
            && w.ActiveCities().All(city => !LivingWorld.Simulation.Cities.CityOccupancy
                .ResolveGrownBounds(w, city, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(w, city.Id)).Bounds.Contains(c)))
            .OrderBy(c => c.Y).ThenBy(c => c.X).First();
        Place(w, npc, bare);
        Assert.DoesNotContain(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");
        string hash = WorldSnapshot.CanonicalHash(w);
        Assert.False(service.Interact(w, "alan", "nature", PlayerInteractions.WaterId(bare), "gather").IsSuccess);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(w));

        // junto da árvore: oferta; um passo além do alcance: some (a distância é ao tronco, em metros)
        Place(w, npc, at);
        var tree = PlayerNature.TreeAt(w, at)!.Value;
        Assert.Contains(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature" && o.X == at.X && o.Y == at.Y);
        double reach = PlayerNature.ReachMeters / w.Players.CellM * FinePose.PerCell;
        // #637: o lado do tronco sem outra árvore mais perto no ponto de prova (a vizinha a leste pode ganhar dela; antes não havia)
        FinePose At(int sx, int sy, long d) => new(tree.FineX + sx * d, tree.FineY + sy * d, 0, 0, 0);
        bool Nearest(FinePose p) => PlayerNature.NearestWithinReach(w, new CellCoord(p.CellX, p.CellY), p)?.Cell == at;
        var (dx, dy) = new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }.First(d => Nearest(At(d.Item1, d.Item2, (long)reach - 5)));
        Assert.True(Nearest(At(dx, dy, (long)reach - 5)));
        Assert.False(Nearest(At(dx, dy, (long)reach + 5))); // outra árvore pode estar perto; esta não
    }

    [Fact]
    public void Inside_the_town_there_is_no_tree_and_the_command_is_refused()
    {
        var (arm, npc, service) = Body(3);
        var w = arm.World;
        var city = w.ActiveCities().First();
        var bounds = LivingWorld.Simulation.Cities.CityOccupancy
            .ResolveGrownBounds(w, city, LivingWorld.Simulation.Cities.Queries.CityPopulationQuery.Population(w, city.Id)).Bounds;
        var inner = w.Map.Cells.Select(c => c.Coord).Where(c => Open(w, c)
            && Enumerable.Range(-2, 5).All(y => Enumerable.Range(-2, 5).All(x => bounds.Contains(new CellCoord(c.X + x, c.Y + y))))).First();
        Place(w, npc, inner);
        Assert.DoesNotContain(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");
        string hash = WorldSnapshot.CanonicalHash(w);
        Assert.False(service.Interact(w, "alan", "nature", PlayerInteractions.WaterId(inner), "gather").IsSuccess);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(w));
    }

    [Fact]
    public void Interrupting_keeps_what_already_came_out_and_frees_the_body()
    {
        var (arm, npc, service, _) = InTheWoods(3);
        var w = arm.World;
        var wood = new ResourceType(w.StreetRules.HouseMaterialResourceId);
        Assert.False(service.Interrupt(w, "alan").IsSuccess); // nada em andamento: recusa, mundo igual
        var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");
        Assert.True(service.Interact(w, "alan", "nature", offer.Id, "gather").IsSuccess);
        var task = npc.BodyTask!;
        long produced = w.ResourceProduced.GetValueOrDefault(wood);
        arm.Clock.Run(w, 1); // uma hora de mundo de corte
        long expected = Math.Min(task.Units, (w.CurrentDate.TotalMilliseconds - task.StartedAtMs) / task.PerUnitMs);
        Assert.Equal(expected, npc.CarriedQuantity); // cada unidade já foi para as mãos no instante em que saiu
        Assert.True(service.Interrupt(w, "alan").IsSuccess);
        Assert.Null(PlayerTasks.Of(w, npc));
        Assert.Equal(expected, npc.CarriedQuantity);
        Assert.Equal(produced + expected, w.ResourceProduced.GetValueOrDefault(wood)); // só o que saiu entra na produção
        Assert.True(service.Walk(w, "alan", 1000, 0).IsSuccess); // o corpo volta a andar
        Assert.False(service.Interrupt(w, "alan").IsSuccess);
    }

    [Fact]
    public void Gathering_and_interrupting_are_deterministic()
    {
        string Run()
        {
            var (arm, _, service, _) = InTheWoods(5);
            var w = arm.World;
            var offer = Assert.Single(PlayerService.Reach(w, "alan")!, o => o.Kind == "nature");
            Assert.True(service.Interact(w, "alan", "nature", offer.Id, "gather").IsSuccess);
            arm.Clock.Run(w, 2);
            Assert.True(service.Interrupt(w, "alan").IsSuccess);
            return WorldSnapshot.CanonicalHash(w);
        }
        Assert.Equal(Run(), Run());
    }
}
