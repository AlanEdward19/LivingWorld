using System.Text.Json.Nodes;
using LivingWorld.Api.Periods;
using LivingWorld.Api.Visual.Projection;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Resolvers;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Tests.Shared;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#182: o leito como lugar de verdade. Com a cama de cada um no dado (<c>FamilyBeds</c>, #516), quem mora numa casa com mais gente que leitos e fica sem o seu dorme no chão da casa, com o
/// descanso que o dado declara (<c>floorRest</c>), e a casa conta como apinhada para o contágio. Sem o campo, todos descansam como antes.</summary>
public class BedlessRest182Tests
{
    private static readonly double FloorRest = (double)JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!["FamilyBeds"]!["-1"]!["floorRest"]!;

    /// <summary>A vila do menu com no máximo uma enxerga por casa e, na primeira casa com um casal, moradores solteiros de outras até somar cinco: três leitos (o casal e um) para cinco pessoas.</summary>
    private static (WorldState World, WorldClock Clock, Household Family, Building Home) Crowded(ulong seed, bool rule = true)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Seed"] = seed;
        root["FamilyBeds"]!["-1"]!["max"] = 1;
        if (!rule) root["FamilyBeds"]!["-1"]!.AsObject().Remove("floorRest");
        var (world, clock) = ScenarioLoaderV2.LoadWorld(root.ToJsonString()).Value;
        var homes = world.Households.Where(h => !h.IsEmpty && h.Dwelling is not null).OrderBy(h => h.Id.Value).ToList();
        bool Couple(Household h) => world.FindNpc(h.Head)!.Spouse is { } s && h.Members.Contains(s);
        var family = homes.FirstOrDefault(h => h.Members.Count <= 5 && Couple(h)) ?? homes.First(h => h.Members.Count <= 5); // sem casal, o chefe tem a cama de casal só para si
        foreach (var other in homes.Where(h => h.Id != family.Id).ToList())
        {
            foreach (var id in other.Members.Where(m => m != other.Head && world.FindNpc(m)!.Spouse is null).ToList())
            {
                if (family.Members.Count >= 5) break;
                other.RemoveMember(id);
                family.AddMember(id);
                world.FindNpc(id)!.JoinHousehold(family.Id);
            }
        }

        Assert.Equal(5, family.Members.Count);
        FamilyBeds.Furnish(world, family);
        return (world, clock, family, world.FindBuilding(family.Dwelling!.Value)!);
    }

    private static List<Npc> Bedless(WorldState world, Household family) => family.Members.Select(id => world.FindNpc(id)!).Where(n => world.FindBuilding(family.Dwelling!.Value) is { } at && FamilyBeds.SpotOf(world, n, at) is null).ToList();

    [Fact]
    public void Who_has_no_bed_rests_on_the_floor_of_the_house_and_who_has_one_rests_as_before()
    {
        var (world, _, family, home) = Crowded(7);
        var bedless = Bedless(world, family);
        Assert.Equal(2, bedless.Count);
        foreach (var npc in family.Members.Select(id => world.FindNpc(id)!))
        {
            var rest = RestPlaceResolver.Resolve(world, npc);
            Assert.Equal(family.Location, rest.Location); // ninguém é mandado para fora de casa
            bool floor = bedless.Contains(npc);
            Assert.Equal(floor ? RestPlaceKind.Ground : RestPlaceKind.Dwelling, rest.Kind);
            Assert.Equal(floor ? FloorRest : world.RestPlaceCatalog.DwellingEfficiency, rest.RecoveryEfficiency);
        }

        Assert.Equal(1, home.FamilyBeds); // perguntar não põe cama
    }

    [Fact]
    public void Without_the_rule_in_the_data_everyone_in_the_same_crowded_house_rests_as_before()
    {
        var (world, _, family, home) = Crowded(7, rule: false);
        Assert.Equal(2, Bedless(world, family).Count);
        Assert.All(family.Members, id => Assert.Equal(RestPlaceKind.Dwelling, RestPlaceResolver.Resolve(world, world.FindNpc(id)!).Kind));
        Assert.Equal(0, FamilyBeds.FloorShare(world, home));
    }

    /// <summary>O que o cliente recebe: cada um na peça sob o corpo, e quem dorme no chão sem peça nenhuma (antes, aparecia deitado na cama do casal).</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_client_never_draws_who_sleeps_on_the_floor_on_the_bed_of_another()
    {
        var (world, clock, family, home) = Crowded(7);
        var bedless = Bedless(world, family).Select(n => n.Id).ToHashSet();
        int floor = 0, bed = 0;
        for (int hour = 0; hour < 5 * 24; hour++)
        {
            clock.Tick(world);
            foreach (var occupant in InteriorProjector.Build(world, home.Id).Value!.Occupants.Where(o => o.Action == ActionType.Sleep && family.Members.Contains(o.Npc)))
            {
                if (bedless.Contains(occupant.Npc)) { floor++; Assert.Null(occupant.UsingObject); }
                else if (occupant.UsingObject is not null) bed++;
            }
        }

        Assert.True(floor > 20 && bed > 20, $"no chão {floor}, na cama {bed}: o teste não pode passar vazio");
    }

    /// <summary>O mundo gravado com as camas da família e antes do <c>floorRest</c>: tirado só esse campo, ele reabre com o hash que tinha, pelo JSON e pela forma posicional, sem o campo aparecer.</summary>
    [Fact]
    public void A_world_saved_with_the_beds_and_without_the_floor_rest_reopens_with_the_same_hash()
    {
        var (world, _, _, _) = Crowded(7);
        var saved = JsonNode.Parse(WorldSnapshot.Serialize(world))!;
        var rules = saved["ObjectCatalog"]!["FamilyBeds"]!.AsObject();
        Assert.True(rules.Count > 0);
        foreach (var (_, rule) in rules) Assert.True(rule!.AsObject().Remove("FloorRest"));

        var old = WorldSnapshot.Deserialize(saved.ToJsonString());
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(WorldSnapshot.Serialize(old)))); // o campo não reaparece
        Assert.All(old.ObjectCatalog!.FamilyBeds!.Values, rule => Assert.Null(rule.FloorRest));
        string hash = WorldSnapshot.CanonicalHash(old);
        Assert.NotEqual(WorldSnapshot.CanonicalHash(world), hash); // e conta no estado de quem o tem
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(WorldSnapshot.Deserialize(WorldSnapshot.Serialize(old))));
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(Positional(old)));

        var reopened = Positional(world); // o mundo novo volta com o campo
        Assert.Equal(WorldSnapshot.CanonicalHash(world), WorldSnapshot.CanonicalHash(reopened));
        Assert.All(reopened.ObjectCatalog!.FamilyBeds!.Values, rule => Assert.Equal(FloorRest, rule.FloorRest));

        static WorldState Positional(WorldState from) =>
            LivingWorld.Simulation.Snapshot.PositionalSnapshot.DecodeFull(LivingWorld.Simulation.Snapshot.PositionalSnapshot.EncodeFull(from, out _));
    }

    /// <summary>Quem está no chão fica guardado por casa: cada mudança da gente dela (sai um morador, chega uma família, ele volta, o chefe se vai) refaz a conta na pergunta seguinte.</summary>
    [Fact]
    public void Who_is_on_the_floor_follows_every_change_of_the_people_in_the_house()
    {
        foreach (ulong seed in new ulong[] { 7, 8, 11, 42 })
        {
            var (world, _, family, home) = Crowded(seed);
            var shares = new HashSet<double>();
            Check();
            var son = world.FindNpc(family.Members.Where(m => m != family.Head && m != world.FindNpc(family.Head)!.Spouse).MinBy(m => m.Value))!;
            family.RemoveMember(son.Id); // sai o que tinha a cama
            Check();
            var guest = world.Households.Where(h => !h.IsEmpty && h.Id != family.Id).OrderBy(h => h.Members.Count).ThenBy(h => h.Id.Value).First();
            world.MoveHousehold(guest, home.Id, family.Location); // chega uma família de favor
            Check();
            family.AddMember(son.Id); // e ele volta
            Check();
            family.RemoveMember(family.Head); // o chefe se vai: outro toma o lugar dele
            Check();

            Assert.True(shares.Count >= 3, $"semente {seed}: {string.Join(", ", shares)}"); // as mudanças mudaram a conta: o teste não pode passar vazio

            void Check()
            {
                var people = world.HouseholdsIn(home.Id).SelectMany(h => h.Members).Select(id => world.FindNpc(id)!).ToList();
                double share = people.Count(npc => FamilyBeds.SpotOf(world, npc, home) is null) / (double)people.Count; // a conta de verdade, sem o que ficou guardado
                shares.Add(share);
                Assert.Equal(share, FamilyBeds.FloorShare(world, home), 9);
                foreach (var household in world.HouseholdsIn(home.Id))
                    foreach (var npc in household.Members.Select(id => world.FindNpc(id)!))
                        Assert.Equal(FamilyBeds.SpotOf(world, npc, home) is null, FamilyBeds.FloorRestOf(world, npc, household) is not null);
            }
        }
    }

    /// <summary>#894: quem tem leito, mas o achou ocupado e se deitou no chão, descansa naquela noite como quem não tem; levantou-se, ou voltou ao leito, descansa como antes.</summary>
    [Fact]
    public void Who_found_the_bed_taken_and_lies_on_the_floor_rests_on_the_floor_that_night()
    {
        var (world, _, family, home) = Crowded(7);
        var son = family.Members.Select(id => world.FindNpc(id)!).First(n => n.Spouse is null && FamilyBeds.SpotOf(world, n, home) is not null);
        var brother = Bedless(world, family)[0];
        foreach (var id in family.Members) world.FindNpc(id)!.ExitBuilding();
        var bed = FamilyBeds.SpotOf(world, son, home)!.Value;
        brother.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours); // o irmão já dorme na cama que é dele
        Assert.True(InteriorEntry.TryEnter(world, brother, home.Id, new LivingWorld.Domain.Geography.Spatial.FloorLevel(bed.Floor), bed.Cell).IsSuccess);

        son.MoveTo(family.Location, world.CurrentDate.TotalHours);
        son.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
        new BuildingOccupancySystem().Tick(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler));
        Assert.NotNull(FamilyBeds.SpotOf(world, son, home)); // o leito continua dele
        Assert.Null(SleepPlace.Of(world, home, son)); // mas hoje dorme no chão
        Assert.Equal(FloorRest, RestPlaceResolver.Resolve(world, son).RecoveryEfficiency);

        son.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
        Assert.Equal(world.RestPlaceCatalog.DwellingEfficiency, RestPlaceResolver.Resolve(world, son).RecoveryEfficiency);
        brother.ExitBuilding();
        son.ExitBuilding();
        son.SetCurrentAction(ActionType.Sleep, world.CurrentDate.TotalHours);
        new BuildingOccupancySystem().Tick(world, new LivingWorld.Simulation.Scheduling.TickContext(world, world.Rng, world.Scheduler));
        Assert.Equal(bed.Cell, son.Interior!.LocalCell);
        Assert.Equal(world.RestPlaceCatalog.DwellingEfficiency, RestPlaceResolver.Resolve(world, son).RecoveryEfficiency);
    }

    /// <summary>O índice de famílias por prédio aproveita as listas que não mudaram: depois de cada mudança ele é igual à conta feita do zero, e a lista que alguém já tinha na mão não muda.</summary>
    [Fact]
    public void The_index_of_families_by_house_is_the_count_from_scratch_after_every_move()
    {
        var (world, _, _, _) = Crowded(7);
        var homes = world.Households.Where(h => h.Dwelling is not null).Select(h => h.Dwelling!.Value).Distinct().ToList();
        for (int step = 0; step < 60; step++)
        {
            var held = homes.Select(b => (List: world.HouseholdsIn(b), Copy: world.HouseholdsIn(b).ToList())).ToList();
            var moving = world.Households[step * 7 % world.Households.Count];
            if (step % 9 == 8) moving.Evict(world.CurrentDate.TotalHours);
            else world.MoveHousehold(moving, homes[step * 5 % homes.Count], moving.Location);

            foreach (var building in homes)
                Assert.Equal(world.Households.Where(h => h.Dwelling == building).OrderBy(h => h.JoinedHomeAtTick ?? long.MinValue).ThenBy(h => h.Id.Value), world.HouseholdsIn(building));
            Assert.All(held, h => Assert.Equal(h.Copy, h.List));
        }
    }

    /// <summary>Consumidor causal fora do sono: a casa em que se dorme no chão conta como apinhada na higiene que pesa no contágio (<c>OutbreakSystem</c>) e na aversão ao bairro.</summary>
    [Fact]
    public void A_house_with_people_on_the_floor_is_a_crowded_house_for_the_contagion()
    {
        var (world, _, family, home) = Crowded(7);
        var (plain, _, same, _) = Crowded(7, rule: false);
        Assert.Equal(2 / 5.0, FamilyBeds.FloorShare(world, home), 6);
        Assert.True(Quarter.HomeSqualor(world, family) > Quarter.HomeSqualor(plain, same), $"{Quarter.HomeSqualor(world, family)} contra {Quarter.HomeSqualor(plain, same)}");
    }

    /// <summary>O aceite: na mesma casa e na mesma seed, o descanso médio de quem ficou sem leito é menor que o de quem tem leito, em pelo menos 18 de 20 sementes. O controle, sem a regra, compara as
    /// mesmas pessoas: ali o leito não decide nada.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void In_a_house_with_more_people_than_beds_the_bedless_are_less_rested()
    {
        var gaps = Enumerable.Range(1, 20).AsParallel().AsOrdered().WithDegreeOfParallelism(4).Select(seed => (On: Gap((ulong)seed, rule: true), Off: Gap((ulong)seed, rule: false))).ToList();
        string table = string.Join("; ", gaps.Select(g => FormattableString.Invariant($"{g.On:F1}/{g.Off:F1}")));
        Assert.True(gaps.Count(g => g.On > 0) >= 18, $"com leito menos sem leito, com a regra/sem a regra: {table}");
        Assert.True(gaps.Average(g => g.On) > gaps.Average(g => Math.Abs(g.Off)) + 5, table);

        static double Gap(ulong seed, bool rule)
        {
            var ids = WithoutBed(seed);
            var (world, clock, family, _) = Crowded(seed, rule);
            double with = 0, without = 0;
            int nWith = 0, nWithout = 0;
            for (int hour = 0; hour < 20 * 24; hour++)
            {
                clock.Tick(world);
                foreach (var id in family.Members)
                {
                    if (world.FindNpc(id) is not { IsAlive: true } npc) continue;
                    double level = npc.SleepAt(world.CurrentDate.TotalHours);
                    if (ids.Contains(id)) { without += level; nWithout++; }
                    else { with += level; nWith++; }
                }
            }

            return with / nWith - without / nWithout;
        }

        static HashSet<NpcId> WithoutBed(ulong seed)
        {
            var (world, _, family, _) = Crowded(seed);
            return [.. Bedless(world, family).Select(n => n.Id)];
        }
    }

    /// <summary>Mesma seed, planta e catálogo: o mesmo lugar para cada peça de cada prédio, em dois processos de verdade (a ordem de um dicionário de string muda por processo).</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("vila-pequena")]
    [InlineData("cidade-media")]
    public void The_furniture_of_every_building_is_in_the_same_place_in_two_processes(string period)
    {
        string path = Path.Combine(Path.GetTempPath(), $"lw-furniture-{Guid.NewGuid():N}.json");
        try
        {
            var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor(period))!.AsObject();
            root["Seed"] = 7;
            File.WriteAllText(path, root.ToJsonString());
            string first = WorkersProcess.RunDigest($"furniture-digest \"{path}\""), second = WorkersProcess.RunDigest($"furniture-digest \"{path}\"");
            Assert.Equal(first, second);
            Assert.True(int.Parse(first.Split(';')[0]) > 100, first);
            root["Seed"] = 8;
            File.WriteAllText(path, root.ToJsonString());
            Assert.NotEqual(first, WorkersProcess.RunDigest($"furniture-digest \"{path}\"")); // controle: outro mundo, outra mobília
        }
        finally
        {
            File.Delete(path);
        }
    }
}
