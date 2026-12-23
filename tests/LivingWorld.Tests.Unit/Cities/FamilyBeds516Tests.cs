using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Cities.Layout;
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
                world.MoveHousehold(guest, home.Id, host.Location);
                FamilyBeds.Furnish(world, guest);

                var people = host.Members.Concat(guest.Members).ToList();
                AssertOwnPlaces(world, people, home, $"{period} {seed}");
                Assert.All(host.Members, m => Assert.Equal(hostBeds[m], FamilyBeds.SpotOf(world, world.FindNpc(m)!, home))); // quem já morava ali não troca de cama
                if (people.Count > 4) crowded++;
            }
        }

        Assert.True(crowded > 0, "nenhuma casa com duas famílias e mais de quatro pessoas");
    }

    /// <summary>#894: o chefe viúvo que recebe um casal de favor continua na cama dele, e os filhos nas deles; o casal fica com o que sobra. Vale também quando o hóspede é a família mais antiga (o id menor):
    /// conta a data da mudança, e ela volta do mundo gravado.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_host_keeps_the_bed_when_a_couple_moves_in_whoever_is_older(bool guestIsOlder)
    {
        int widowed = 0;
        foreach (ulong seed in Seeds)
        {
            var (world, _) = MenuWorlds.Load("vila-pequena", seed);
            var homes = Homes(world).Where(h => h.Household.Members.Count > 2 && world.FindNpc(h.Household.Head)!.Spouse is { } s && h.Household.Members.Contains(s)).ToList();
            if (homes.Count < 2) continue;
            var (hostHome, guestHome) = guestIsOlder ? (homes[^1], homes[0]) : (homes[0], homes[^1]);
            var (host, home) = hostHome;
            var guest = guestHome.Household;
            host.RemoveMember(world.FindNpc(host.Head)!.Spouse!.Value); // o chefe ficou só com os filhos
            FamilyBeds.Furnish(world, host);
            var before = host.Members.ToDictionary(m => m, m => FamilyBeds.SpotOf(world, world.FindNpc(m)!, home));

            world.MoveHousehold(guest, home.Id, host.Location);
            FamilyBeds.Furnish(world, guest);

            Assert.Null(host.JoinedHomeAtTick);
            Assert.Equal(world.CurrentDate.TotalHours, guest.JoinedHomeAtTick);
            foreach (var (id, bed) in before) Assert.Equal(bed, FamilyBeds.SpotOf(world, world.FindNpc(id)!, home));
            var couple = (guest.Head, world.FindNpc(guest.Head)!.Spouse!.Value);
            Assert.NotEqual(FamilyBeds.SpotOf(world, world.FindNpc(couple.Head)!, home), FamilyBeds.SpotOf(world, world.FindNpc(couple.Value)!, home)); // a de casal é do dono: uma enxerga para cada um
            widowed++;

            var reopened = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(world));
            var again = reopened.FindBuilding(home.Id)!;
            foreach (var (id, bed) in before) Assert.Equal(bed, FamilyBeds.SpotOf(reopened, reopened.FindNpc(id)!, again));

            world.MoveHousehold(guest, guestHome.Home.Id, host.Location); // voltou para a casa que ficou vazia: é dela
            Assert.Null(guest.JoinedHomeAtTick);
        }

        Assert.True(widowed >= 4, $"{widowed} casas");
    }

    /// <summary>#894: a conta mudou com gente já deitada: um irmão mais velho volta para a família com o mais novo dormindo no lugar que passa a ser dele. Sem <c>Needs</c> ninguém é tirado da cama, então quem
    /// chega se deita noutro lugar vazio, e na noite seguinte cada um está no seu. Com cama para todos (<c>max</c> 8) e no chão (<c>max</c> 1).</summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(1, false)]
    [InlineData(8, true)]
    [InlineData(1, true)]
    public void Who_arrives_never_lies_on_someone_already_asleep(int max, bool parentsLast)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["FamilyBeds"]!["-1"]!["max"] = max;
        int conflicts = 0;
        foreach (ulong seed in Seeds)
        {
            root["Seed"] = seed;
            var world = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value.World;
            var homes = Homes(world);
            var (family, home) = homes.Where(h => HasCouple(world, h.Household)).MinBy(h => h.Household.Members.Count);
            var kids = homes.Where(h => h.Household.Id != family.Id).SelectMany(h => h.Household.Members.Where(m => m != h.Household.Head).Select(m => (h.Household, Id: m)))
                .Where(k => world.FindNpc(k.Id)!.Spouse is null).OrderBy(k => k.Id.Value).Take(3).ToList();
            foreach (var (old, id) in kids)
            {
                old.RemoveMember(id);
                world.FindNpc(id)!.JoinHousehold(family.Id);
            }

            var late = kids[1].Id; // o do meio chega depois
            family.AddMember(kids[0].Id);
            family.AddMember(kids[2].Id);
            var occupancy = new LivingWorld.Simulation.Cities.BuildingOccupancySystem();
            var ctx = new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler);
            foreach (var npc in world.Npcs) if (npc.Interior is not null) npc.ExitBuilding();
            var parents = family.Members.Where(m => world.FindNpc(m)!.Spouse is { } s && family.Members.Contains(s)).Take(2).ToArray(); // com os pais ainda de pé, a cama deles está vazia: quem chega não a toma, e eles não se deitam com ele
            Sleep(parentsLast ? [.. family.Members.Except(parents)] : family.Members);
            var before = world.FindNpc(kids[2].Id)!.Interior;
            family.AddMember(late);
            Sleep([late]);
            if (parentsLast) Sleep(parents);
            Assert.Equal(world.FindNpc(parents[0])!.Interior, world.FindNpc(parents[1])!.Interior); // o casal dorme junto, na cama dele
            Assert.Equal(FamilyBeds.SpotOf(world, world.FindNpc(parents[0])!, home)!.Value.Cell, world.FindNpc(parents[0])!.Interior!.LocalCell);

            Assert.Equal(before, world.FindNpc(kids[2].Id)!.Interior); // ninguém foi tirado de onde dorme
            foreach (var place in family.Members.Select(m => world.FindNpc(m)!).GroupBy(n => n.Interior!).Where(g => g.Count() > 1))
                Assert.True(place.Count() == 2 && place.First().Spouse == place.Last().Id, $"semente {seed}: {place.Count()} corpos em {place.Key.LocalCell}");
            conflicts++;

            foreach (var id in family.Members) world.FindNpc(id)!.ExitBuilding(); // a noite seguinte
            Sleep(family.Members);
            Assert.Equal(family.Members.Count - 1, family.Members.Select(m => world.FindNpc(m)!.Interior!).Distinct().Count());
            foreach (var id in family.Members)
                if (FamilyBeds.SpotOf(world, world.FindNpc(id)!, home) is { } own) Assert.Equal(own.Cell, world.FindNpc(id)!.Interior!.LocalCell);

            void Sleep(IReadOnlyList<NpcId> who)
            {
                foreach (var id in who)
                {
                    var npc = world.FindNpc(id)!;
                    npc.MoveTo(family.Location, world.CurrentDate.TotalHours);
                    npc.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
                }

                occupancy.Tick(world, ctx);
            }
        }

        Assert.Equal(Seeds.Length, conflicts);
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
            world.MoveHousehold(guest, home.Id, host.Location);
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

        world.MoveHousehold(world.Households.Single(h => h.Members.Contains(guest.Id)), home.Id, family.Location);
        Assert.Null(FamilyBeds.SpotOf(world, guest, home)); // as duas camas têm dono
        Assert.True(Lie(guest)); // a cama do pai está vazia, e o hóspede não a toma
        Assert.False(SleepPlace.Of(world, home, guest)!.Value.IsBed); // o sofá
        Assert.True(Lie(father));

        var stranger = Named("Dona Lúcia");
        world.MoveHousehold(world.Households.Single(h => h.Members.Contains(stranger.Id)), home.Id, family.Location);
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

    /// <summary>#894: o mesmo num mundo com <c>Needs</c>: o filho volta com outro dormindo na cama que é dele e os pais ainda de pé. Ele não se deita na cama do casal, nem com quem está na sua, e os pais dormem juntos.</summary>
    [Theory]
    [InlineData(4)]
    [InlineData(1)]
    public void In_a_world_with_needs_only_a_couple_shares_a_bed(int max)
    {
        var root = SandboxFixtures.Parse();
        root["FamilyBeds"] = JsonNode.Parse($$$"""{"-1":{"object":"bed","max":{{{max}}}}}""");
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(loaded.IsSuccess, loaded.Error);
        var world = loaded.Value.World;
        LivingWorld.Domain.Population.Npc Named(string name) => world.Npcs.Single(n => n.Name.StartsWith(name, StringComparison.Ordinal));
        var father = Named("Seu Joaquim");
        var family = world.Households.Single(h => h.Members.Contains(father.Id));
        var home = world.FindBuilding(family.Dwelling!.Value)!;
        var mother = world.Npcs.First(n => n.IsAlive && n.Spouse is null && n.Id != father.Id && !family.Members.Contains(n.Id));
        var others = world.Npcs.Where(n => n.IsAlive && n.Id != father.Id && n.Id != mother.Id && n.Spouse is null).OrderBy(n => n.Id.Value).Take(2).ToList();
        foreach (var npc in others.Append(mother))
        {
            if (npc.Household is { } old) world.FindHousehold(old)!.RemoveMember(npc.Id);
            npc.JoinHousehold(family.Id);
        }

        foreach (var id in family.Members.Where(m => m != father.Id).ToList()) family.RemoveMember(id);
        father.Marry(mother.Id);
        mother.Marry(father.Id);
        family.AddMember(mother.Id);
        family.AddMember(others[1].Id);
        foreach (var npc in others.Append(father).Append(mother)) npc.ExitBuilding();

        Lie(others[1]); // o mais novo na única cama de solteiro
        family.AddMember(others[0].Id); // o mais velho volta: aquela cama passa a ser dele
        Lie(others[0]);
        Lie(father);
        Lie(mother);

        var seen = LivingWorld.Api.Visual.Projection.InteriorProjector.BuildOccupants(world, home.Id)!;
        Assert.Equal(father.Interior, mother.Interior);
        Assert.True(SleepPlace.Of(world, home, father)!.Value.Use.SleepPlaces > 1);
        Assert.Equal(3, family.Members.Select(m => world.FindNpc(m)!.Interior!).Distinct().Count()); // o casal, e cada filho no seu lugar
        Assert.Equal(4, seen.Count(o => family.Members.Contains(o.Npc)));

        void Lie(LivingWorld.Domain.Population.Npc npc)
        {
            npc.MoveTo(family.Location, world.CurrentDate.TotalHours);
            npc.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
            if (!SleepPlace.Settle(world, npc)) Assert.Null(SleepPlace.Of(world, home, npc));
        }
    }

    /// <summary>#894: a data da mudança no mundo salvo: com duas famílias na mesma casa o mundo volta com o mesmo hash, pelo JSON e pela forma posicional, com a mesma ordem; e o mundo gravado antes do campo reabre com o
    /// hash que tinha, sem o campo aparecer.</summary>
    [Fact]
    public void The_date_of_the_move_survives_the_save_and_an_old_world_reopens_without_it()
    {
        var (world, _) = MenuWorlds.Load("vila-pequena", 7);
        var homes = Homes(world);
        var (guest, (host, home)) = (homes[0].Household, homes[^1]); // o hóspede é a família mais antiga: só a data o põe depois
        world.MoveHousehold(guest, home.Id, host.Location);
        FamilyBeds.Furnish(world, guest);
        Assert.NotNull(guest.JoinedHomeAtTick);
        Assert.Equal([host.Id, guest.Id], world.HouseholdsIn(home.Id).Select(h => h.Id));

        foreach (var reopened in Reopen(world))
        {
            Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
            Assert.Equal(guest.JoinedHomeAtTick, reopened.FindHousehold(guest.Id)!.JoinedHomeAtTick);
            Assert.Equal([host.Id, guest.Id], reopened.HouseholdsIn(home.Id).Select(h => h.Id));
        }

        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        Assert.Equal(1, saved["Households"]!.AsArray().Count(h => h!.AsObject().Remove("JoinedHomeAtTick"))); // só a família que chegou depois o tem
        var old = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(old))));
        Assert.NotEqual(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(old));
        foreach (var reopened in Reopen(old))
        {
            Assert.Equal(WorldSnapshot.CanonicalHash(old), WorldSnapshot.CanonicalHash(reopened));
            Assert.Equal([guest.Id, host.Id], reopened.HouseholdsIn(home.Id).Select(h => h.Id)); // sem a data vale o id, como antes
        }

        static WorldState[] Reopen(WorldState from) =>
        [
            WorldSnapshot.Deserialize(WorldSnapshot.Serialize(from)),
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(from, out _)),
        ];
    }

    /// <summary>#894: num mundo do menu (sem <c>Needs</c>) o jogador chega perto da cama nova e deita nela pelo uso <c>sleep</c>, como na do sandbox.</summary>
    [Fact]
    public void The_player_lies_down_on_the_new_bed_of_a_menu_world()
    {
        var (world, clock) = MenuWorlds.Load("vila-pequena", 7);
        var catalog = world.ObjectCatalog!;
        var (family, home) = Homes(world).First(h => HomeFurniture.Of(h.Home, catalog).Any(p => p.Id == "straw-bed" && p.Spot is { Floor: 0 }));
        var body = family.Members.Select(id => world.FindNpc(id)!).Where(n => n.AgeYears(world.CurrentDate) >= 12).OrderBy(n => n.Id.Value).First();
        var pieces = HomeFurniture.Of(home, catalog);
        int bed = Enumerable.Range(0, pieces.Count).First(i => pieces[i].Id == "straw-bed" && pieces[i].Spot is { Floor: 0 });
        var use = SleepPlace.SpotOf(catalog, pieces, bed)!.Value.Use;
        var service = new LivingWorld.Simulation.Players.PlayerService(new LivingWorld.Tests.Unit.Players.PlayerAbsenceTests.AllEvents());
        Assert.True(service.Incarnate(world, body.Id, "alan").IsSuccess);
        var target = ObjectUsage.Resolve(world, home.Id.Value, bed, use.Id).Value!;
        var origin = home.Position!.Value;
        Assert.True(LivingWorld.Simulation.Cities.InteriorEntry.TryEnter(world, body, home.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(0), new(target.Cell.X - origin.X, target.Cell.Y - origin.Y)).IsSuccess);

        var said = service.Interact(world, "alan", "object", home.Id.Value * 1000 + bed, "use:" + use.Id);
        Assert.True(said.IsSuccess, said.Error);
        for (int i = 0; i < 3000 && body.CurrentAction != ActionType.Sleep; i++) clock.Tick(world, 200);

        Assert.Equal(ActionType.Sleep, body.CurrentAction);
        Assert.Equal(bed, SleepPlace.Of(world, home, body)!.Value.Piece);
        Assert.Equal("straw-bed", LivingWorld.Api.Visual.Projection.InteriorProjector.BuildOccupants(world, home.Id)!.Single(o => o.Npc == body.Id).UsingObject);
    }

    /// <summary>#894 com a planta da #659: em todo mundo do menu cada um tem leito, a soleira livre chega à rua e o quintal não passa por cima dela.</summary>
    [Theory]
    [InlineData("vila-pequena", 1UL)]
    [InlineData("vila-pequena", 7UL)]
    [InlineData("cidade-media", 7UL)]
    [InlineData("cidade-media", 4242UL)]
    [InlineData("grande-metropole", 3UL)]
    [InlineData("grande-metropole", 99UL)]
    public void Every_menu_family_has_a_bed_a_free_door_and_a_yard_off_the_street(string period, ulong seed)
    {
        var (world, _) = MenuWorlds.Load(period, seed);
        int homes = 0, people = 0, bedless = 0;
        foreach (var family in world.Households.Where(h => h.Members.Count > 0))
        {
            var home = world.FindBuilding(Assert.NotNull(family.Dwelling))!;
            foreach (var id in family.Members)
            {
                people++;
                if (FamilyBeds.SpotOf(world, world.FindNpc(id)!, home) is null) bedless++;
            }
        }

        foreach (var city in world.ActiveCities())
        {
            var network = CityStreets.Of(world, city);
            var placed = CityStreets.Placed(world, city).Select(p =>
            {
                var footprint = BuildingFootprintGenerator.Generate(p.Item1);
                var (door, facing) = LotGeometry.DoorOf(footprint);
                var cells = footprint.Select(c => new CellCoord(c.Cell.X + p.Item2.X, c.Cell.Y + p.Item2.Y)).ToArray();
                return (Building: p.Item1, Cells: cells, Facing: facing, Step: new CellCoord(door.X + p.Item2.X + facing.X, door.Y + p.Item2.Y + facing.Y), Croft: p.Item3);
            }).ToList();
            var built = placed.SelectMany(p => p.Cells).ToHashSet();
            foreach (var p in placed.Where(p => LivingWorld.Simulation.Cities.CityOccupancy.IsDwelling(world, p.Building.BuildingTypeId)))
            {
                homes++;
                // a pé da soleira até a rua, por fora de todo prédio, no caminho mais longo que o dado aceita (casa de fundo sai por um beco)
                Assert.False(built.Contains(p.Step), $"casa {p.Building.Id.Value}: prédio na soleira");
                var reach = new HashSet<CellCoord> { p.Step };
                for (int step = 0; step < world.CityRules.EffectiveLayout().PathCells && !reach.Any(network.Contains); step++)
                    foreach (var c in reach.ToList())
                        foreach (var next in new CellCoord[] { new(c.X + 1, c.Y), new(c.X - 1, c.Y), new(c.X, c.Y + 1), new(c.X, c.Y - 1) })
                            if (!built.Contains(next)) reach.Add(next);
                Assert.True(reach.Any(network.Contains), $"casa {p.Building.Id.Value}: a porta não chega à rua");
                var croft = LotGeometry.CroftOf(p.Cells, p.Cells.ToHashSet(), p.Facing, p.Croft);
                Assert.True(!croft.Any(c => network.Contains(c) || built.Contains(c)), $"casa {p.Building.Id.Value}: o quintal passa por cima da rua ou de um vizinho");
            }
        }

        Assert.True(homes > 5 && people > 20);
        Assert.True(bedless == 0, $"{bedless} de {people} sem leito");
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
