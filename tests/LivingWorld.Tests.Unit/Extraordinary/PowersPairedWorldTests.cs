using System.Text.Json.Nodes;
using LivingWorld.Api.Packs;
using LivingWorld.Api.Periods;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population.Skills;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Extraordinary.Engine;

namespace LivingWorld.Tests.Unit.Extraordinary;

/// <summary>#64, o cenário pareado da Fase 16: a vila do menu com um poder para <b>cada</b> primitiva do catálogo público, montado a partir da resposta da rota,
/// e a mesma vila com o extraordinário desligado. Uma mecânica nova entra aqui sozinha.</summary>
public class PowersPairedWorldTests
{
    private static IReadOnlyList<PowerPrimitiveResponse> Catalog { get; } = PowerPrimitivesEndpoints.Build(ExtraordinaryMechanicRegistry.Default).Primitives;

    /// <summary>Um token válido de cada primitiva que a rota publica; a tabela dos casos já reprova quando falta um.</summary>
    private static IReadOnlyList<(string Id, string Token, bool Cost)> Tokens { get; } =
        [.. Catalog.Select((p, i) => ($"p{i}", ExtraordinaryPrimitiveCatalogTests.CaseFor(p.Prefix).Valid, p.Kind == "cost"))];

    private static string Scenario(ulong seed, bool? enabled)
    {
        var root = JsonNode.Parse(DefaultPeriodSeeder.PayloadFor("vila-pequena"))!.AsObject();
        root["Seed"] = seed;
        if (enabled is { } on)
            root["Extraordinary"] = new JsonObject
            {
                ["Enabled"] = on,
                ["Prevalence"] = 0.5,
                ["Descriptors"] = new JsonArray([.. Tokens.Select(t => new JsonObject
                {
                    ["Id"] = t.Id,
                    ["Source"] = "teste",
                    ["Effects"] = new JsonArray(t.Cost ? "npc.social:1" : t.Token),
                    ["Costs"] = new JsonArray(t.Cost ? t.Token : "carrier.sleep:1"),
                    ["Mode"] = "Active",
                    ["Reliability"] = "Guaranteed",
                    ["Energy"] = new JsonObject { ["Max"] = 100, ["Start"] = 1 }, // as primitivas de energia só valem num poder que a tem
                })]),
            };
        return root.ToJsonString();
    }

    private sealed class Heard : IWorldEventSink
    {
        public List<WorldEvent> Events { get; } = [];
        public void Record(WorldEvent evt) { if (evt.SourceSystem.StartsWith("Extraordinary") || evt.Kind.ToString().StartsWith("Extraordinary")) Events.Add(evt); }
    }

    private static (WorldState World, WorldClock Clock, Heard Heard) Load(ulong seed, bool? enabled)
    {
        var loaded = ScenarioLoaderV2.LoadWorld(Scenario(seed, enabled));
        Assert.True(loaded.IsSuccess, loaded.Error);
        var heard = new Heard();
        return (loaded.Value.World, new WorldClock(loaded.Value.Clock.Systems, sink: heard), heard);
    }

    private static long Money(WorldState world) =>
        world.Npcs.Sum(n => n.Wallet.Amount) + world.Workplaces.Sum(w => w.Treasury.Amount) + world.Cities.Sum(c => c.Treasury.Amount) - world.MoneyMinted.Amount + world.MoneyDestroyed.Amount;

    /// <summary>Casas, locais de trabalho e o bolso dimensional: guardar ali é mudar de lugar, não sumir.</summary>
    private static long Stock(WorldState world) =>
        world.Households.Sum(h => h.Stock.Values.Sum()) + world.Workplaces.Sum(w => w.Stock.Values.Sum())
        + world.ExtraordinaryCarriers.Sum(c => c.DimensionalPocket?.Sum(p => p.Quantity) ?? 0);

    /// <summary>O que cada morador é, para ver quem mudou.</summary>
    private static Dictionary<NpcId, string> People(WorldState world, long tick) => world.Npcs.ToDictionary(n => n.Id, n =>
        $"{n.IsAlive}|{n.Health}|{n.HungerAt(tick)}|{n.ThirstAt(tick)}|{n.SleepAt(tick)}|{n.SocialAt(tick)}|{n.CurrentLocation}|{n.Wallet.Amount}|{n.Personality}");

    /// <summary>A vila sem a configuração do extraordinário: o que sobra é só o que as pessoas viveram.</summary>
    private static string Life(WorldState world)
    {
        var root = JsonNode.Parse(WorldSnapshot.Serialize(world))!.AsObject();
        foreach (string key in root.Select(p => p.Key).Where(k => k.Contains("Extraordinary")).ToList()) root.Remove(key);
        return root.ToJsonString();
    }

    [Fact]
    public void Every_primitive_of_the_catalog_can_be_used_in_a_living_village_and_touches_only_whom_it_declares()
    {
        var (world, clock, _) = Load(1, true);
        var wrong = new List<string>();
        world.AddFact(new Fact(new FactId(5), 0, WorldEventKind.Birth, [world.Npcs[0].Id], null, 0.9, "1"));

        for (int i = 0; i < Tokens.Count; i++)
        {
            clock.Run(world, 1);
            var (id, token, cost) = Tokens[i];
            long tick = world.CurrentDate.TotalHours;
            var alive = world.Npcs.Where(n => n.IsAlive && n.Household is not null).ToList();
            var (carrier, target) = (alive[i % alive.Count], alive[(i + alive.Count / 2) % alive.Count]);
            // o que a primitiva pede do mundo: necessidade para pagar, habilidade para copiar, fantasma para comungar, chão livre
            foreach (var stat in NpcStatAccessors.All) stat.AddClamped(carrier, 50, tick);
            world.FindHousehold(carrier.Household!.Value)!.Deposit(new ResourceType(9), 5);
            target.GainSkill(new SkillType(1), 10, 100);
            if (token == "mind.commune") target.BecomeGhost();
            var ctx = new TickContext(world, world.Rng, world.Scheduler);
            var field = OpenField(world);
            carrier.ExitBuilding();
            TeleportMechanic.Move(carrier, field, tick);
            TeleportMechanic.Move(target, new CellCoord(field.X + 1, field.Y), tick);
            Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, ctx, carrier.Id, id).IsSuccess, token);
            var (people, money, stock) = (People(world, tick), Money(world), Stock(world));

            string? error = null;
            bool used = false;
            foreach (var cell in CellsAround(target.CurrentLocation))
            {
                var result = ExtraordinaryInvocationEngine.Invoke(world, ctx, new ExtraordinaryInvocation(1000 + i, carrier.Id, id, target.Id, TargetCell: cell));
                (used, error) = (result.IsSuccess, result.Error);
                if (used) break;
            }
            if (!used) { wrong.Add($"{token}: {error}"); continue; }

            if (money != Money(world)) wrong.Add($"{token} mudou o dinheiro da vila");
            if (Catalog[i].Target != "household" && stock != Stock(world)) wrong.Add($"{token} mudou o estoque da vila");
            if (Catalog[i].Target is not ("area" or "world"))
                wrong.AddRange(People(world, tick).Where(p => people.TryGetValue(p.Key, out var was) && was != p.Value && p.Key != carrier.Id && p.Key != target.Id).Select(p => $"{token} mudou {p.Key}"));
            Assert.NotEmpty(WorldSnapshot.CanonicalHash(world));
        }
        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>O chão livre mais longe de todo mundo: quem não é da dupla não está perto por acaso.</summary>
    private static CellCoord OpenField(WorldState world) =>
        (from x in Enumerable.Range(1, world.Map.Width - 3) from y in Enumerable.Range(1, world.Map.Height - 2) select new CellCoord(x, y))
        .OrderByDescending(c => world.Npcs.Min(n => Math.Max(Math.Abs(n.CurrentLocation.X - c.X), Math.Abs(n.CurrentLocation.Y - c.Y))))
        .First(c => Enumerable.Range(0, 2).All(d => TeleportMechanic.DestinationError(world, new CellCoord(c.X + d, c.Y), world.Npcs[0]) is null));

    private static IEnumerable<CellCoord> CellsAround(CellCoord at) =>
        from r in Enumerable.Range(0, 5)
        from dx in Enumerable.Range(-r, 2 * r + 1)
        from dy in Enumerable.Range(-r, 2 * r + 1)
        where Math.Max(Math.Abs(dx), Math.Abs(dy)) == r
        select new CellCoord(at.X + dx, at.Y + dy);

    [Fact]
    public void Turned_off_the_village_lives_exactly_as_if_the_powers_were_never_written_and_turned_on_it_does_not()
    {
        for (ulong seed = 1; seed <= 3; seed++)
        {
            var (off, offClock, offHeard) = Load(seed, false);
            var (none, noneClock, _) = Load(seed, null);
            var (on, onClock, onHeard) = Load(seed, true);

            offClock.Run(off, 20 * 24);
            noneClock.Run(none, 20 * 24);
            onClock.Run(on, 20 * 24);

            Assert.Empty(off.ExtraordinaryCarriers);
            Assert.Empty(offHeard.Events);
            Assert.True(Life(none) == Life(off), $"seed {seed}: o bloco desligado mexeu na vila");
            Assert.NotEmpty(on.ExtraordinaryCarriers);
            Assert.NotEmpty(onHeard.Events);
            Assert.True(Life(none) != Life(on), $"seed {seed}: os poderes ligados não mudaram a vida de ninguém");
        }
    }

    /// <summary>A vila inteira, com todos os sistemas e gente de poder, por 10 anos: nenhuma moeda aparece nem some fora da cunhagem e da destruição registradas.</summary>
    [Fact]
    [Trait("Category", "Scenario")]
    public void Ten_years_of_a_village_with_powers_create_and_lose_no_money()
    {
        var (world, clock, heard) = Load(1, true);
        long money = Money(world), days = 10L * world.Calendar.HoursPerYear / 24;
        for (long day = 1; day <= days; day++)
        {
            clock.Run(world, 24);
            Assert.True(money == Money(world), $"dia {day}: {Money(world) - money} a mais");
        }
        Assert.NotEmpty(heard.Events);
        Assert.NotEmpty(world.ExtraordinaryCarriers);
    }
}
