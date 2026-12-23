using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#516: a casa de família do menu tem a cama de cada um: o casal na de casal, cada filho na enxerga dele, no quarto de cima quando o de baixo enche, e o andar de cima
/// mobiliado pelo plano <c>-1@up</c>. Tudo pelo dado: sem <c>FamilyBeds</c>, a casa de antes (uma cama para todos).</summary>
public class FamilyBeds516Tests
{
    private static readonly ulong[] Seeds = [7, 42, 11, 99, 1, 2, 3, 275];

    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    [InlineData("grande-metropole")]
    public void Everyone_in_a_menu_house_has_a_place_to_sleep_of_their_own(string period)
    {
        foreach (ulong seed in Seeds)
        {
            var (world, _) = MenuWorlds.Load(period, seed);
            foreach (var (household, home) in Homes(world))
                AssertEveryoneHasABed(world, household, home, $"{period} {seed}");
        }
    }

    [Fact]
    public void Without_the_rule_in_the_data_the_whole_family_shares_the_only_bed_of_before()
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Seed"] = 7;
        root.Remove("FamilyBeds");
        var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
        var (household, home) = Homes(world).First(h => h.Household.Members.Count > 2);
        Assert.Equal(0, home.FamilyBeds);
        Assert.Single(HomeFurniture.BedSpots(home, world.ObjectCatalog!)); // 1 cama para 3 ou mais
        Assert.All(household.Members, id => Assert.Null(FamilyBeds.SpotOf(world, world.FindNpc(id)!, home)));
    }

    [Fact]
    public void The_upper_floor_has_its_own_furniture_and_the_beds_the_lower_bedroom_cannot_hold()
    {
        int downstairs = 0;
        foreach (ulong seed in Seeds)
        {
            var (world, _) = MenuWorlds.Load("vila-pequena", seed);
            foreach (var (_, home) in Homes(world))
            {
                home.FamilyBeds = 4; // a família que cresceu (o casal e mais quatro; a maior dos mundos do menu tem quatro pessoas): o quarto de baixo não leva quatro enxergas de corpo inteiro
                var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
                int start = world.ObjectCatalog!.FurnishingFor(home.BuildingTypeId).Count;
                var upper = world.ObjectCatalog.UpperFurnishingFor(home.BuildingTypeId);
                for (int i = 0; i < upper.Count; i++)
                {
                    Assert.Equal(upper[i], pieces[start + i].Id);
                    Assert.True(pieces[start + i].Spot is { Floor: 1 }, $"semente {seed}, casa {home.Id.Value}: {upper[i]} fora do andar de cima");
                }

                Assert.Equal(4, pieces.Count(p => p.Id == "straw-bed" && p.Spot is not null));
                Assert.Contains(pieces, p => p.Id == "straw-bed" && p.Spot is { Floor: 1 });
                downstairs += pieces.Count(p => p.Id == "straw-bed" && p.Spot is { Floor: 0 });
            }
        }

        Assert.True(downstairs > 0, "nenhuma enxerga no quarto dos pais: o de baixo enche primeiro");
    }

    /// <summary>A mobília de cima vem antes das enxergas no plano: reservar primeiro as enxergas até o máximo do dado deixava um terço das casas da cidade sem o banco, mesmo com três moradores.</summary>
    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    [InlineData("grande-metropole")]
    public void The_reserved_beds_never_take_the_place_of_the_chest_and_the_bench(string period)
    {
        foreach (ulong seed in new ulong[] { 7, 42 })
        {
            var (world, _) = MenuWorlds.Load(period, seed);
            foreach (var (_, home) in Homes(world))
            {
                var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
                Assert.All(world.ObjectCatalog!.UpperFurnishingFor(home.BuildingTypeId), id => Assert.True(pieces.Any(p => p.Id == id && p.Spot is not null), $"{period}, semente {seed}, casa {home.Id.Value}: {id} sem lugar"));
            }
        }
    }

    [Fact]
    public void At_night_each_one_lies_in_their_own_bed_and_only_the_couple_shares()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 7);
        int nights = 0, inBed = 0;
        for (int hour = 0; hour < 48; hour++)
        {
            clock.Tick(world);
            foreach (var (household, home) in Homes(world))
            {
                var sleepers = household.Members.Select(id => world.FindNpc(id)!).Where(n => n.CurrentAction == ActionType.Sleep && n.Interior?.Building == home.Id).ToList();
                var beds = sleepers.Select(n => (Npc: n, Bed: SleepPlace.Of(world, home, n))).ToList();
                foreach (var (npc, bed) in beds)
                {
                    nights++;
                    Assert.True(bed is { IsBed: true }, $"hora {hour}: {npc.Id.Value} dorme fora da cama na casa {home.Id.Value}");
                    inBed++;
                }

                foreach (var group in beds.GroupBy(b => b.Bed!.Value.Piece).Where(g => g.Count() > 1))
                {
                    Assert.Equal(2, group.Count());
                    var pair = group.Select(g => g.Npc).ToList();
                    Assert.Equal(pair[1].Id, pair[0].Spouse);
                }
            }
        }

        Assert.True(nights > 100 && inBed == nights, $"{inBed} de {nights}");
    }

    /// <summary>A família que cresce: o morador novo ganha a enxerga na hora em que precisa dela; nenhuma peça muda de lugar nem de índice, e a cama fica no mundo gravado.</summary>
    [Fact]
    public void A_new_member_gets_a_new_bed_and_nothing_else_moves()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 7);
        var (household, home) = Homes(world).OrderBy(h => h.Household.Members.Count).First();
        bool Child(NpcId id) => world.FindNpc(id)!.Spouse is null;
        var guest = Homes(world).Select(h => h.Household).First(h => h.Id != household.Id && h.Members.Any(m => m != h.Head && Child(m)));
        var before = HomeFurniture.Of(home, world.ObjectCatalog!).ToList();
        int beds = home.FamilyBeds;
        var newcomer = world.FindNpc(guest.Members.First(m => m != guest.Head && Child(m)))!;
        guest.RemoveMember(newcomer.Id);
        household.AddMember(newcomer.Id);
        newcomer.JoinHousehold(household.Id);

        FamilyBeds.Furnish(world, household);

        Assert.Equal(beds + 1, home.FamilyBeds);
        var after = HomeFurniture.Of(home, world.ObjectCatalog!);
        Assert.Equal(before.Count, after.Count);
        int changed = Enumerable.Range(0, before.Count).Single(i => before[i] != after[i]);
        Assert.Null(before[changed].Spot);
        Assert.Equal("straw-bed", after[changed].Id);
        AssertEveryoneHasABed(world, household, home, "depois do morador novo");

        var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
        Assert.Equal(after, HomeFurniture.Of(reopened.FindBuilding(home.Id)!, reopened.ObjectCatalog!));
    }

    /// <summary>Os recém-casados que vão morar com os pais (<c>MarriageSystem</c>, de favor) ganhavam a mesma cama de casal dos donos, e os filhos das duas famílias a mesma enxerga: a conta é do prédio.</summary>
    [Theory]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    public void Two_families_in_the_same_house_never_get_the_same_bed(string period)
    {
        int crowded = 0;
        foreach (ulong seed in Seeds)
        {
            var (world, _) = MenuWorlds.Load(period, seed);
            var homes = Homes(world).Where(h => HasCouple(world, h.Household)).ToList();
            for (int i = 0; i + 1 < homes.Count && i < 20; i += 2)
            {
                var ((host, home), (guest, _)) = (homes[i], homes[i + 1]);
                var hostBeds = host.Members.ToDictionary(m => m, m => FamilyBeds.SpotOf(world, world.FindNpc(m)!, home));
                guest.MoveIn(home.Id, host.Location);
                FamilyBeds.Furnish(world, guest);

                var people = host.Members.Concat(guest.Members).ToList();
                AssertOwnPlaces(world, people, home, $"{period} {seed}");
                Assert.All(host.Members, m => Assert.Equal(hostBeds[m], FamilyBeds.SpotOf(world, world.FindNpc(m)!, home))); // quem já morava ali não troca de cama
                if (people.Count > 4) crowded++;
            }
        }

        Assert.True(crowded > 0, "nenhuma casa com duas famílias e mais de quatro pessoas");
    }

    /// <summary>Casa cheia, com mais gente que cama: cada um que sobra tem um pedaço de chão só dele, fora de qualquer cama, também entre as duas famílias.</summary>
    [Fact]
    public void With_more_people_than_beds_each_one_left_over_has_a_floor_place_of_their_own()
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["FamilyBeds"]!["-1"]!["max"] = 1;
        foreach (ulong seed in Seeds)
        {
            root["Seed"] = seed;
            var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
            var homes = Homes(world).Where(h => HasCouple(world, h.Household)).ToList();
            var ((host, home), (guest, _)) = (homes[0], homes[1]);
            guest.MoveIn(home.Id, host.Location);
            FamilyBeds.Furnish(world, guest);
            var people = host.Members.Concat(guest.Members).ToList();
            var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
            var covered = pieces.SelectMany((p, i) => p.Spot is { } at && SleepPlace.SpotOf(world.ObjectCatalog!, pieces, i) is not null
                ? FurnitureBody.Of(world.ObjectCatalog!.Find(p.Id), at.Cell, at.Facing).Cells.Select(c => (at.Floor, c)) : []).ToHashSet();
            var onFloor = new HashSet<(int, LivingWorld.Domain.Geography.CellCoord)>();
            foreach (var npc in people.Select(id => world.FindNpc(id)!).Where(n => FamilyBeds.SpotOf(world, n, home) is null))
            {
                var (_, floor, cell) = LivingWorld.Simulation.Cities.BuildingOccupancySystem.Place(npc.Id, home, false, world.ObjectCatalog,
                    LivingWorld.Simulation.Cities.BuildingOccupancySystem.SleeperRank(world, npc, home, false));
                Assert.True(onFloor.Add((floor.Value, cell)), $"semente {seed}: {npc.Id.Value} no mesmo lugar de outro");
                Assert.DoesNotContain((floor.Value, cell), covered);
            }

            Assert.Equal(people.Count - 3, onFloor.Count); // a cama de casal e uma enxerga
        }
    }

    /// <summary>Num mundo com necessidades (<c>Needs</c>) quem se deitava pegava a primeira cama com lugar; agora vai para a sua, e quem não tem cama vai para o sofá ou para o chão, nunca para a cama vazia de
    /// outro. O cliente recebe a peça em que o corpo está, ou nenhuma.</summary>
    [Fact]
    public void In_a_world_with_needs_each_one_settles_in_their_own_bed()
    {
        var root = SandboxFixtures.Parse();
        root["FamilyBeds"] = JsonNode.Parse("""{"-1":{"object":"bed","max":1}}""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        LivingWorld.Domain.Population.Npc Named(string name) => world.Npcs.Single(n => n.Name.StartsWith(name, StringComparison.Ordinal));
        var (father, son, guest) = (Named("Seu Joaquim"), Named("Paulo"), Named("Seu Tomás"));
        var family = world.Households.Single(h => h.Members.Contains(father.Id));
        var home = world.FindBuilding(family.Dwelling!.Value)!;

        Assert.True(Lie(son)); // o filho se deita primeiro: a cama do pai está vazia, e ele não a toma
        Assert.NotEqual(FamilyBeds.SpotOf(world, father, home)!.Value.Cell, son.Interior!.LocalCell);
        Assert.Equal(FamilyBeds.SpotOf(world, son, home)!.Value.Cell, son.Interior.LocalCell);

        world.Households.Single(h => h.Members.Contains(guest.Id)).MoveIn(home.Id, family.Location);
        Assert.True(Lie(guest)); // o hóspede é chefe sozinho: a segunda cama de casal é dele
        Assert.Null(FamilyBeds.SpotOf(world, son, home));
        Assert.True(Lie(son));
        Assert.False(SleepPlace.Of(world, home, son)!.Value.IsBed); // o sofá
        Assert.True(Lie(father));

        var stranger = Named("Dona Lúcia");
        world.Households.Single(h => h.Members.Contains(stranger.Id)).MoveIn(home.Id, family.Location);
        Assert.False(Lie(stranger)); // sem cama e com o sofá ocupado: o chão dela
        Assert.Null(SleepPlace.Of(world, home, stranger));
        var seen = LivingWorld.Api.Visual.Projection.InteriorProjector.BuildOccupants(world, home.Id)!;
        Assert.Null(seen.Single(o => o.Npc == stranger.Id).UsingObject);
        Assert.NotNull(seen.Single(o => o.Npc == father.Id).UsingObject);

        bool Lie(LivingWorld.Domain.Population.Npc npc)
        {
            npc.MoveTo(family.Location, world.CurrentDate.TotalHours);
            npc.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
            return SleepPlace.Settle(world, npc);
        }
    }

    /// <summary>O mundo gravado antes das camas da família (sem <c>FamilyBeds</c> no catálogo nem no prédio) reabre com o hash que tinha, pelo JSON e pela forma posicional, e nenhum campo novo aparece nele.</summary>
    [Fact]
    public void A_world_saved_before_the_family_beds_reopens_with_the_same_hash()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 7);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.True(Strip(saved) > 1); // a regra do catálogo e as camas dos prédios
        var old = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(old))));

        string hash = WorldSnapshot.CanonicalHash(old);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(world), hash); // o campo conta no estado de quem o tem
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(old))));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(old, out _))));
        Assert.All(old.Buildings, b => Assert.Equal(0, b.FamilyBeds));

        var reopened = LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(world, out _)); // e o mundo novo volta com as camas
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.Equal(world.Buildings.Sum(b => b.FamilyBeds), reopened.Buildings.Sum(b => b.FamilyBeds));
    }

    private static int Strip(JsonNode? node)
    {
        int removed = 0;
        if (node is JsonObject o)
        {
            if (o.Remove("FamilyBeds")) removed++;
            foreach (var (_, child) in o.ToList()) removed += Strip(child);
        }
        else if (node is JsonArray a)
            foreach (var child in a) removed += Strip(child);
        return removed;
    }

    private static bool HasCouple(WorldState world, Household household) =>
        household.Members.Any(m => world.FindNpc(m)!.Spouse is { } spouse && household.Members.Contains(spouse));

    [Theory]
    [InlineData("""{"-1":{"object":"nada","max":4}}""", "FamilyBeds.-1.object")]
    [InlineData("""{"-1":{"object":"table","max":4}}""", "FamilyBeds.-1.object")]
    [InlineData("""{"-1":{"object":"straw-bed","max":0}}""", "FamilyBeds.-1.max")]
    [InlineData("""{"-1":{"object":"straw-bed","max":4,"floorRest":1.2}}""", "FamilyBeds.-1.floorRest")]
    [InlineData("""{"-1":{"object":"straw-bed","max":4,"floorRest":"meio"}}""", "FamilyBeds.-1.floorRest")]
    [InlineData("""{"casa":{"object":"straw-bed","max":4}}""", "FamilyBeds.casa")]
    public void A_wrong_rule_is_refused_with_the_name_of_the_field(string block, string field)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["FamilyBeds"] = JsonNode.Parse(block);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    private static List<(Household Household, Building Home)> Homes(WorldState world) =>
        world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).Select(h => (h, world.FindBuilding(h.Dwelling!.Value)!)).ToList();

    private static void AssertEveryoneHasABed(WorldState world, Household household, Building home, string where) => AssertOwnPlaces(world, household.Members, home, where);

    private static void AssertOwnPlaces(WorldState world, IReadOnlyList<NpcId> people, Building home, string where)
    {
        var pieces = HomeFurniture.Of(home, world.ObjectCatalog!);
        var used = new Dictionary<int, List<NpcId>>();
        foreach (var id in people)
        {
            var at = FamilyBeds.SpotOf(world, world.FindNpc(id)!, home);
            Assert.True(at is not null, $"{where}, casa {home.Id.Value} ({people.Count} moradores): {id.Value} sem cama");
            int piece = Enumerable.Range(0, pieces.Count).Single(i => pieces[i].Spot is { } s && s.Floor == at.Value.Floor
                && FurnitureBody.Of(world.ObjectCatalog!.Find(pieces[i].Id), s.Cell, s.Facing).Cells.Contains(at.Value.Cell));
            (used.TryGetValue(piece, out var lying) ? lying : used[piece] = []).Add(id);
        }

        Assert.All(used, u => Assert.True(u.Value.Count <= SleepPlace.SpotOf(world.ObjectCatalog!, pieces, u.Key)!.Value.Use.SleepPlaces, $"{where}: cama {u.Key} com {u.Value.Count}"));
        Assert.All(used.Values.Where(u => u.Count > 1), u => Assert.Equal(u[1], world.FindNpc(u[0])!.Spouse)); // só o casal divide
    }
}
