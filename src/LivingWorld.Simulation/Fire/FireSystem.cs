using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Fire;

/// <summary>#210: o incêndio do mundo. Uma vez por dia sorteia as causas do cenário (um sorteio por causa: o prédio só é escolhido no dia em
/// que o fogo pega) e conserta o que o fogo estragou; com foco aceso, um evento só leva todos os focos de passo em passo
/// (<see cref="FireRules.StepMinutes"/>) até o último apagar. Sem fogo e sem estrago não há evento, varredura nem escrita.</summary>
[LivingCapability("FIRE", Events = [WorldEventKind.FireStarted, WorldEventKind.FireSpread, WorldEventKind.FireOut, WorldEventKind.BuildingBurned],
    Consumers = ["economy.stock", "nature.trees", "player.skip", "population.housing", "timeline.crime"])]
public sealed class FireSystem : ISimulationSystem
{
    public const string SystemName = "fire";
    internal const string StepPayload = "step", LandPayload = "land", TorchPayload = "torch";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Daily;

    public void Tick(WorldState world, TickContext ctx)
    {
        if (world.FireRules is not { } rules) return;
        foreach (var cause in rules.Causes)
            if (cause.Rate > 0) Draw(world, ctx, rules, cause);
        if (world.Fire!.Damage.Count > 0) FireLosses.Repair(world, ctx, rules);
        if (world.Fire.Displaced.Count > 0) FireHomes.Daily(world);
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (world.FireRules is not { } rules || evt.Payload is not { } payload) return;
        if (payload == StepPayload)
        {
            world.Fire!.StepDue = false;
            FireSpread.Step(world, ctx, rules, evt.TargetMs); // o instante do passo: no tick de uma hora o relógio do mundo já está no fim dela
            if (world.Fire!.Burning) ctx.ScheduleEventAtMs(evt.TargetMs + rules.StepMinutes * 60_000L, SystemName, StepPayload);
            return;
        }

        var p = payload.Split('|');
        if (p.Length < 3) return;
        if (p[0] == LandPayload)
        {
            FireCrew.Land(world, ctx, long.Parse(p[1]), long.Parse(p[2]), evt.TargetMs);
            return;
        }

        if (p[0] == TorchPayload && p.Length == 5)
        {
            Arson.Commit(world, ctx, p[1], long.Parse(p[2]), long.Parse(p[3]), int.Parse(p[4]));
            return;
        }

        if (p[0] == "hearth" && rules.Cause(p[1]) is { } lit)
        {
            if (TendedHome(world, ctx, rules, lit, evt.Id) is not { } home) return; // ninguém em casa àquela hora, ou a casa sem lenha nem luz: não há fogo aceso
            payload = $"home|{lit.Id}|{home}";
            p = payload.Split('|');
        }

        // o tamanho com que o fogo é percebido varia: quase sempre um susto perto do valor da causa, às vezes já várias vezes maior
        double u = ctx.OneShot($"fire-lit:{evt.Id}").NextDouble();
        int heat = Math.Clamp((int)((rules.Cause(p[1])?.HeatPm ?? 80) * (0.5 + 4.5 * u * u * u)), 1, 1000);
        if (p.Length == 4 && p[0] == "lit" && int.TryParse(p[2], out int x) && int.TryParse(p[3], out int y)) Fires.Ignite(world, ctx, p[1], new CellCoord(x, y), heat);
        else if (p.Length == 3 && p[0] == "home" && long.TryParse(p[2], out long id) && world.FindBuilding(new BuildingId(id)) is { } building)
            Fires.IgniteBuilding(world, ctx, p[1], building, heat);
        else if (p.Length == 4 && p[0] == "arson" && long.TryParse(p[2], out long by) && long.TryParse(p[3], out long whom)) Arson.Set(world, ctx, rules, p[1], by, whom, heat);
    }

    /// <summary>O sorteio do dia de uma causa. A conta barata vem antes: só no dia em que ela pode pegar (o teto com todos os prédios) é que
    /// as casas, oficinas ou mágoas são percorridas.</summary>
    private static void Draw(WorldState world, TickContext ctx, FireRules rules, FireCause cause)
    {
        double perDay = cause.Rate * world.Calendar.HoursPerDay / world.Calendar.HoursPerYear;
        if (cause.Kind == FireCause.Lamp && world.Hearth is null) return; // sem a regra da luz não se sabe quem tem candeia
        switch (cause.Kind)
        {
            case FireCause.Hearth or FireCause.Heating or FireCause.Lamp or FireCause.Workshop:
                {
                    if (world.Buildings.Count == 0) return;
                    var rng = ctx.OneShot($"fire:{cause.Id}:{ctx.CurrentTick}");
                    double u = rng.NextDouble();
                    if (u >= perDay * world.Buildings.Count) return;
                    bool shop = cause.Kind == FireCause.Workshop;
                    var homes = shop ? Workshops(world) : Hearths(world);
                    if (homes.Count == 0 || u >= perDay * homes.Count) return;
                    if (!shop)
                    {
                        // a hora sai do dado; a casa, de quem estiver em casa quando ela chegar
                        int hour = cause.LitHours[Index(rng, cause.LitHours.Count)] * world.Calendar.HoursPerDay / 24;
                        int ahead = (hour - (int)(ctx.CurrentTick % world.Calendar.HoursPerDay) + world.Calendar.HoursPerDay) % world.Calendar.HoursPerDay;
                        ctx.ScheduleEventAtMs(ctx.CurrentMs + ahead * (long)WorldMillis.PerHour + 1 + (long)(rng.NextDouble() * (WorldMillis.PerHour - 2)), SystemName, $"hearth|{cause.Id}|{homes.Count}");
                        return;
                    }

                    Schedule(world, ctx, rng, $"home|{cause.Id}|{homes[Index(rng, homes.Count)]}");
                    return;
                }
            case FireCause.Lightning when world.Weather is { } weather:
                {
                    bool storm = false;
                    foreach (var row in weather.Regions) storm |= row.Storm;
                    if (!storm) return;
                    var rng = ctx.OneShot($"fire:{cause.Id}:{ctx.CurrentTick}");
                    double side = WorldScale.CellMeters / 1000.0;
                    if (rng.NextDouble() >= cause.Rate * world.Map.Width * side * world.Map.Height * side) return;
                    var cell = new CellCoord(Index(rng, world.Map.Width), Index(rng, world.Map.Height));
                    if (WeatherNow.RowAt(world, cell) is { Storm: true }) Schedule(world, ctx, rng, $"lit|{cause.Id}|{cell.X}|{cell.Y}");
                    return;
                }
            case FireCause.Arson when world.CrimeOn && world.Crime!.Grudges.Count > 0:
                Arson.Draw(world, ctx, rules, cause, perDay);
                return;
        }
    }

    internal static int Index(WorldRng rng, int count) => Math.Min(count - 1, (int)(rng.NextDouble() * count));

    internal static void Schedule(WorldState world, TickContext ctx, WorldRng rng, string payload, int hours = 0)
    {
        long day = (hours > 0 ? hours : world.Calendar.HoursPerDay) * (long)WorldMillis.PerHour;
        ctx.ScheduleEventAtMs(ctx.CurrentMs + 1 + (long)(rng.NextDouble() * (day - 1)), SystemName, payload);
    }

    private static List<long> Hearths(WorldState world)
    {
        var homes = new SortedSet<long>();
        foreach (var household in world.Households)
            if (!household.IsEmpty && household.Dwelling is { } dwelling) homes.Add(dwelling.Value);
        return [.. homes];
    }

    /// <summary>A casa em que o fogo pode pegar agora: na de cozinhar e na da candeia há alguém acordado que já cozinha; na de aquecer, gente em casa e frio lá fora.
    /// #1338: no mundo da lenha (#189) a sorteada sem com que acender não pega fogo, e o risco dela não passa para a vizinha.</summary>
    internal static long? TendedHome(WorldState world, TickContext ctx, FireRules rules, FireCause cause, long key)
    {
        var tended = new SortedSet<long>();
        bool heating = cause.Kind == FireCause.Heating;
        foreach (var npc in world.AliveNpcIndex.Alive)
        {
            if (npc.Household is not { } h || npc.CurrentAction == Domain.Behavior.ActionType.Travel || !heating && (npc.CurrentAction == Domain.Behavior.ActionType.Sleep || npc.AgeYears(world.CurrentDate) < rules.HelperMinAge)) continue;
            if (world.FindHousehold(h)?.Dwelling is { } dwelling && Players.PlayerGround.InsideBuilding(world, npc) == dwelling.Value) tended.Add(dwelling.Value);
        }

        if (heating)
            tended.RemoveWhere(id => world.FindBuilding(new BuildingId(id))?.Position is not { } at || WeatherNow.TemperatureAt(world, at, ctx.CurrentTick) >= cause.BelowC);
        if (tended.Count == 0) return null;
        long home = tended.ElementAt(Index(ctx.OneShot($"fire-home:{key}"), tended.Count));
        return Lit(world, cause, new BuildingId(home)) ? home : null;
    }

    /// <summary>Alguma casa do prédio tem aceso o fogo desta causa: a lareira queima lenha hoje, a cozinha tem lenha para queimar, a candeia arde.</summary>
    private static bool Lit(WorldState world, FireCause cause, BuildingId dwelling)
    {
        if (world.Hearth is null) return true;
        foreach (var household in world.Households)
        {
            if (household.IsEmpty || household.Dwelling != dwelling) continue;
            if (cause.Kind == FireCause.Lamp ? Hearth.HearthNow.LampBurns(world, household)
                : Hearth.HearthNow.Heated(world, household.Id) || cause.Kind == FireCause.Hearth && Hearth.HearthNow.StockOf(world, household).Firewood > 0) return true;
        }

        return false;
    }

    private static List<long> Workshops(WorldState world)
    {
        var shops = new SortedSet<long>();
        foreach (var workplace in world.Workplaces)
            if (!workplace.Closed && workplace.Building is { } building && workplace.Employees.Count > 0) shops.Add(building.Value);
        return [.. shops];
    }
}
