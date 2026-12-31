using LivingWorld.Domain.Ecology;
using LivingWorld.Domain.Fauna;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Ecology;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Wildlife;

/// <summary>Caça e carne (#167), um passe por casa e por dia. A panela gasta primeiro a carne mais velha, que vira comida da despensa; o que passa
/// da validade se perde. A casa com a despensa curta manda à caça quem não tem emprego e, com fome, quem tem: custa o dia, fome e risco. O
/// que pega sai da fauna. Com a caça do senhor, o medo da corte segura parte e o couteiro às vezes pega (AD-150).</summary>
[LivingCapability("GAME_HUNTING", Events = [WorldEventKind.AnimalHunted, WorldEventKind.HuntingAccident], Consumers = ["household.food", "map.fauna"])]
[RunsAfter(typeof(LivingWorld.Simulation.Hearth.HearthSystem))] // #1338: quem a casa mandou à lenha hoje não caça
public sealed class HuntingSystem : ISimulationSystem
{
    public const string SystemName = "wildlife-hunting";
    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    /// <summary>A causa registrada de quem não volta da mata.</summary>
    internal const string DeathCause = "caca";

    /// <summary>Hora em que a caçada do dia começa.</summary>
    private const int StartHour = 8;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.WildlifeRules is not { Hunting.Enabled: true } rules || !world.EconomyRules.Enabled) return;
        var ledger = world.Wildlife!;
        Cook(world, ctx, rules.Hunting, ledger);

        ledger.Out.Clear();
        ledger.OutDay = ctx.CurrentTick / world.Calendar.HoursPerDay;
        List<Animal>? game = null;
        List<Npc>? lost = null;
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        foreach (var household in world.Households)
        {
            if (household.Members.Count == 0) continue;
            double days = (household.Stock.GetValueOrDefault(food) + household.Stock.GetValueOrDefault(new ResourceType(rules.Hunting.MeatResourceId)))
                / (double)household.Members.Count;
            if (days >= rules.Hunting.IdleBelowDays) continue;
            game ??= Game(world, rules);
            if (game.Count == 0) break;
            if (Hunter(world, rules.Hunting, household, days < rules.Hunting.HungryBelowDays) is not { } hunter) continue;
            if (!Climate.WeatherNow.OutdoorWorkable(world, household.Location)) continue;
            double will = (1 - days / rules.Hunting.IdleBelowDays) * Math.Min(1, game.Count / (double)rules.Hunting.ReferenceAnimals); // mata rala desanima
            if (rules.Hunting.Right == HuntRight.Lord && world.CrimeOn)
                will *= 1 - rules.Hunting.FearOfCourt * Justice.CityDeterrence(world, household.City, ctx.CurrentTick);
            if (ctx.DrawFor("hunt-will", Key(hunter, ctx.CurrentTick)) >= will) continue;
            if (!Hunt(world, ctx, rules, ledger, household, hunter, game)) (lost ??= []).Add(hunter);
        }
        if (lost is not null)
            foreach (var hunter in lost) NpcDeath.Apply(world, ctx, hunter, WorldEventKind.Accident, DeathCause); // depois da volta pelas casas: a morte mexe nelas
    }

    private static long Key(Npc npc, long tick) => unchecked(npc.Id.Value * 1_000_003L + tick);

    // ---------- a caçada

    private static List<Animal> Game(WorldState world, WildlifeRules rules)
    {
        var bodies = AnimalBody.Bodies(rules);
        var game = new List<Animal>();
        foreach (var animal in world.Fauna)
            if (animal.IsAlive && bodies.TryGetValue(animal.Species, out var body) && body.Game) game.Add(animal);
        return game;
    }

    private static readonly string HuntingKey = LivingWorld.Domain.Population.Trades.EmergentTrade.ActivityKey(LivingWorld.Domain.Population.Trades.TradeActivity.Hunting);

    /// <summary>Quem da casa vai: o adulto são sem emprego de mais saúde; com a despensa no fim, também quem tem emprego. O corpo do jogador não vai sozinho, nem quem está preso.</summary>
    internal static Npc? Hunter(WorldState world, HuntingRules rules, Household household, bool hungry)
    {
        Npc? best = null;
        long day = world.CurrentDate.TotalHours / world.Calendar.HoursPerDay;
        foreach (var id in household.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true, ControllerId: null, ControlledAction: null } npc || world.IsHeld(id) || npc.AgeYears(world.CurrentDate) < rules.MinAgeYears) continue;
            if (LivingWorld.Simulation.Cities.Visits.CityVisits.Of(world, id.Value) is not null) continue; // #204: está em outra cidade
            if (npc.Health < 50 || LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, id) || LivingWorld.Simulation.Behavior.Needs.Customs.Called(world, npc, day)) continue; // #149: hoje tem casamento ou velório
            if (world.HearthOn && LivingWorld.Simulation.Hearth.HearthNow.GathersToday(world, npc, day)) continue; // #1338: hoje cata lenha, e o dia é um só
            // no dia de folga quem trabalha também caça: a lei inglesa de 1390 (13 Ric. II) queixa-se dos lavradores que caçam nos dias santos
            if (!hungry && LivingWorld.Simulation.Economy.Labor.Daily.DayWork.HasWork(world, npc) && !LivingWorld.Simulation.Behavior.Needs.SocialDays.FreeToday(world, npc, day)) continue;
            if (world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)) == LifeStage.Elder) continue;
            if (best is null || Rank(npc) > Rank(best) || (Rank(npc) == Rank(best) && npc.Id.Value < best.Id.Value)) best = npc;
        }
        return best;

        int Rank(Npc npc) => (LivingWorld.Simulation.Economy.Labor.Daily.DayWork.HasWork(world, npc) ? 0 : 1_000_000) + 1000 * Math.Min(900, Practice(npc)) + npc.Health;

        // #96: entre dois com o mesmo tempo livre, vai quem já vive da caça; 0 sem ofícios emergentes
        int Practice(Npc npc) => world.TradeBook?.FindPractice(npc.Id.Value, HuntingKey)?.Months ?? 0;
    }

    /// <summary>Um dia de caça; falso se o caçador não volta dela.</summary>
    private static bool Hunt(WorldState world, TickContext ctx, WildlifeRules rules, WildLedger ledger, Household household, Npc hunter, List<Animal> game)
    {
        var hunting = rules.Hunting;
        long tick = ctx.CurrentTick;
        ledger.Hunts++;
        ledger.Out.Add(hunter.Id.Value);
        hunter.SetHunger((int)Math.Max(0, hunter.HungerAt(tick) - hunting.HungerPerHunt), tick);

        // o que há ao alcance: mais bicho, mais encontro; o filhote é mais fácil de achar e de pegar
        var bodies = AnimalBody.Bodies(rules);
        double total = 0;
        var weights = new double[game.Count];
        var near = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < game.Count; i++)
        {
            if (FaunaLifecycleSystem.Chebyshev(game[i].Position, household.Location) > hunting.RangeCells) continue;
            weights[i] = Ease(world, rules, bodies[game[i].Species], game[i], tick);
            near[game[i].Species] = near.GetValueOrDefault(game[i].Species) + 1;
        }
        // os poucos que restam estão nas tocas: a mata quase vazia não paga a caçada, e por isso a caça não acaba com ela
        for (int i = 0; i < game.Count; i++)
            if (weights[i] > 0) total += weights[i] *= FaunaLifecycleSystem.InTheOpen(near[game[i].Species], bodies[game[i].Species].Shelter);

        var rng = ctx.OneShot($"hunt-{hunter.Id.Value}-{tick}");
        if (!Danger(world, ctx, rules, ledger, household, hunter, rng)) return false;
        LivingWorld.Simulation.Population.Trades.TradeWork.Note(world, hunter, LivingWorld.Domain.Population.Trades.TradeActivity.Hunting, hunting.HoursPerHunt);
        if (total <= 0) return true;
        double skilled = LivingWorld.Simulation.Population.Trades.TradeWork.Output(world, hunter, LivingWorld.Domain.Population.Trades.TradeActivity.Hunting); // #96: quem sabe acha mais
        double perHour = Math.Min(0.5, hunting.CatchPerHour * skilled * total / hunting.ReferenceAnimals);
        double miss = 1;
        for (int hour = 0; hour < hunting.HoursPerHunt; hour++) miss *= 1 - perHour;
        long units = 0;
        if (rng.NextDouble() >= miss)
        {
            double pick = rng.NextDouble() * total;
            int at = -1;
            for (int i = 0; i < weights.Length; i++)
            {
                if (weights[i] <= 0) continue;
                at = i;
                if ((pick -= weights[i]) < 0) break;
            }
            var prey = game[at];
            var body = bodies[prey.Species];
            units = RoundByChance(AnimalBody.Grams(world, body, prey, tick) * body.DressedShare / hunting.MeatUnitGrams, rng);
            game.RemoveAt(at);
            FaunaLifecycleSystem.Kill(world, ctx, world.FindAnimal(prey.Id) ?? prey, WorldEventKind.AnimalHunted, $"{prey.Id.Value}|{hunter.Id.Value}|{prey.Species}|{units}", SystemName); // a caça é de gente, não da mata: o fato fica com o caçador
            ledger.Kills++;
            if (units > 0) Store(world, hunting, ledger, household, units);
        }

        if (hunting.Right != HuntRight.Lord || !world.CrimeOn || rng.NextDouble() >= hunting.WardenPerHunt) return true;
        long price = Math.Max(1, world.EconomyRules.PriceFloor.GetValueOrDefault(world.EconomyRules.FoodResourceId, 1)); // AD-191: preço de costume
        if (Justice.CaughtPoaching(world, ctx, hunter, Math.Max(1, units) * price)) ledger.Poachings++;
        return true;
    }

    /// <summary>Quanto um animal conta para o encontro: 1 o adulto que não percebe; mais o filhote; menos o que está acordado (percebe e foge) ou
    /// já fugindo de um predador.</summary>
    internal static double Ease(WorldState world, WildlifeRules rules, SpeciesBody body, Animal animal, long tick)
    {
        double young = 1 + (rules.YoungCatchFactor - 1) * (1 - AnimalBody.SizeShare(world, body, animal, tick));
        int awake = 0;
        for (int hour = 0; hour < rules.Hunting.HoursPerHunt; hour++)
            if (AnimalBody.AwakeAt(body, (StartHour + hour) % world.Calendar.HoursPerDay)) awake++;
        double alert = AnimalBody.PredatorNear(world, animal, body.AlertCells) is not null ? 1 : awake / (double)rules.Hunting.HoursPerHunt;
        return young * (1 - rules.Hunting.FlightShare * alert);
    }

    private static long RoundByChance(double value, Domain.Shared.WorldRng rng) => (long)value + (rng.NextDouble() < value - Math.Floor(value) ? 1 : 0);

    /// <summary>O mato fere: queda, machado, corda, e o bicho que ataca se há um perto. Uma parte dos acidentes mata (#1338); falso se foi este.</summary>
    private static bool Danger(WorldState world, TickContext ctx, WildlifeRules rules, WildLedger ledger, Household household, Npc hunter, Domain.Shared.WorldRng rng)
    {
        double risk = rules.Hunting.AccidentPerHunt;
        var bodies = AnimalBody.Bodies(rules);
        foreach (var animal in world.Fauna)
            if (animal.IsAlive && bodies.TryGetValue(animal.Species, out var body) && body.DangerPerHunt > 0
                && FaunaLifecycleSystem.Chebyshev(animal.Position, household.Location) <= rules.Hunting.RangeCells) risk += body.DangerPerHunt;
        if (rng.NextDouble() >= risk) return true;
        ledger.Accidents++;
        if (rng.NextDouble() < rules.Hunting.AccidentFatalShare || hunter.Health <= rules.Hunting.AccidentHarm) return false;
        hunter.SetHealth(hunter.Health - rules.Hunting.AccidentHarm);
        ctx.LogEvent(WorldEventKind.HuntingAccident, $"{hunter.Id.Value}|{rules.Hunting.AccidentHarm}", sourceSystem: SystemName);
        return true;
    }

    // ---------- a carne

    internal static void Store(WorldState world, HuntingRules rules, WildLedger ledger, Household household, long units)
    {
        var meat = new ResourceType(rules.MeatResourceId);
        household.Deposit(meat, units);
        world.RecordResourceProduced(meat, units);
        ledger.MeatUnits += units;
        int at = ledger.Meat.Count;
        while (at > 0 && ledger.Meat[at - 1].Household > household.Id.Value) at--;
        ledger.Meat.Insert(at, new MeatLot { Household = household.Id.Value, Units = units });
    }

    /// <summary>Dias que a carne dura ao tempo de hoje.</summary>
    internal static double LifeDays(HuntingRules rules, double celsius) =>
        Math.Clamp(rules.MeatLifeDaysAt10C * DeterministicMath.Exp((10 - celsius) / rules.MeatLifeHalvesPerC * 0.6931471805599453), 0.5, rules.MeatMaxDays);

    /// <summary>A panela do dia: uma unidade por morador, da carne mais velha; o lote que passou da validade vai fora.</summary>
    private static void Cook(WorldState world, TickContext ctx, HuntingRules rules, WildLedger ledger)
    {
        if (ledger.Meat.Count == 0) return;
        var meat = new ResourceType(rules.MeatResourceId);
        var food = new ResourceType(world.EconomyRules.FoodResourceId);
        long current = long.MinValue, room = 0;
        Household? household = null;
        foreach (var lot in ledger.Meat)
        {
            if (lot.Household != current)
            {
                current = lot.Household;
                household = world.FindHousehold(new HouseholdId(current));
                room = household?.Members.Count ?? 0;
            }
            // a casa acabou, ou a carne saiu de outro jeito (herança, furto): o lote segue o estoque
            lot.Units = Math.Min(lot.Units, household?.Stock.GetValueOrDefault(meat) ?? 0);
            if (household is null || lot.Units <= 0) { lot.Units = 0; continue; }

            long eaten = Math.Min(room, lot.Units);
            if (eaten > 0 && household.Withdraw(meat, eaten).IsSuccess)
            {
                household.Deposit(food, eaten);
                world.RecordResourceConsumed(meat, eaten);
                world.RecordResourceProduced(food, eaten);
                ledger.EatenUnits += eaten;
                lot.Units -= eaten;
                room -= eaten;
            }
            if (lot.Units <= 0) continue;
            double celsius = Climate.WeatherNow.RowAt(world, household.Location)?.MeanCenti / 100.0 ?? 10;
            lot.WearMilli += (int)Math.Ceiling(1000 / LifeDays(rules, celsius));
            if (lot.WearMilli < 1000) continue;
            household.Withdraw(meat, lot.Units);
            world.RecordResourceConsumed(meat, lot.Units);
            ledger.SpoiledUnits += lot.Units;
            ctx.LogEvent(WorldEventKind.ResourceLost, $"{household.Id.Value}|{meat.Id}|{lot.Units}", sourceSystem: SystemName);
            lot.Units = 0;
        }
        ledger.Meat.RemoveAll(l => l.Units <= 0);
    }
}
