using LivingWorld.Domain.Cities;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Construction;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Population.Naming;
using LivingWorld.Simulation.Population;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Cities.Background;

/// <summary>#257: quem é cada morador de fundo, e o que acontece quando alguém fala com ele: vira uma pessoa inteira no lugar em que foi visto, com o mesmo nome, corpo e casa, e não volta à conta.
/// Só adultos: nenhum menor de idade vive nesta conta.</summary>
public static class BackgroundPromotion
{
    private const int Youngest = 18, Span = 54;

    public static City? CityOf(WorldState world, NpcId id)
    {
        foreach (var city in world.ActiveCities())
            if (city.Background?.Has(id) == true) return city;
        return null;
    }

    /// <summary>A pessoa que o id é, sem entrar no mundo: a mesma de qualquer dia (a idade anda com o calendário; de 72 em diante, outra da mesma casa ocupa o lugar).</summary>
    public static Npc Person(WorldState world, City city, NpcId id, CellCoord at, long coins)
    {
        ulong draw = world.Rng.StreamStateFor("background-body", id.Value);
        var sex = WorldRng.NextDouble(ref draw) < 0.5 ? Sex.Female : Sex.Male;
        var born = WorldDate.FromHours(world.Calendar, 0).AddYears(-Youngest - (int)(WorldRng.NextDouble(ref draw) * Span)).AddHours(-(long)(WorldRng.NextDouble(ref draw) * world.Calendar.HoursPerYear));
        while ((world.CurrentDate.TotalHours - born.TotalHours) / world.Calendar.HoursPerYear >= Youngest + Span) born = born.AddYears(Span);
        int health = 70 + (int)(WorldRng.NextDouble(ref draw) * 30);
        var culture = world.PopulationCatalog.CultureIds.Count > 0 ? new CultureId(world.PopulationCatalog.CultureIds.Min()) : default;
        var trade = world.PopulationCatalog.RollProfession(world.Rng.OneShot($"background-trade-{id.Value}"), world.TradeBook is { } book ? p => book.Find(p) is null : null);
        var npc = new Npc(id, PersonNaming.NameStranger(world, culture, sex, id), sex, born, culture, city.Location,
            motherId: null, fatherId: null, household: null, health: health,
            personality: Personality.RollFrom(world.Rng.OneShot($"background-personality-{id.Value}"), world.NeedsRules.Psyche.PersonalityOrDefault.BirthSpread),
            profession: trade, currentLocation: at, wallet: new Money(coins), city: city.Id,
            appearance: world.AppearanceRules is null ? null : Appearance.RollFrom(world.Rng.OneShot($"background-look-{id.Value}")));
        Cognition.PersonalityMechanic.Settle(world, npc);
        return npc;
    }

    /// <summary>Entra no mundo onde está agora: na rua, se anda por ela; senão em casa. A parte dele da bolsa vai junto.</summary>
    public static Result<Npc> Bring(WorldState world, TickContext ctx, NpcId id)
    {
        if (CityOf(world, id) is not { } city) return Result<Npc>.Fail("Npc: não é morador de fundo de nenhuma cidade");
        long now = world.CurrentDate.TotalMilliseconds;
        var home = BackgroundCrowd.HomeOf(world, city, id) ?? city.Location;
        var at = BackgroundCrowd.WalkOf(world, city, id, now)?.At(now) ?? home;
        var npc = Person(world, city, id, at, city.Background!.Share);
        city.Background.Leave(id);

        var household = new Household(world.NextHouseholdIdAndAdvance(), home, id, [id], city: city.Id);
        if (world.Buildings.FirstOrDefault(b => b.City == city.Id && b.Position == home) is { } building) household.LiveIn(building.Id);
        world.AddHousehold(household);
        npc.JoinHousehold(household.Id);
        npc.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        Objects.HomeLife.Seed(world, npc);
        Population.Body.BodyGrowth.InitializeFounder(world, npc);
        world.AddNpc(npc);
        Ontogeny.OntogenyMechanic.Initialize(world, npc);
        PopulationSeeder.SeedPracticedSkill(world, npc);
        Objects.SocialInteractions.SeedBond(world, npc);
        MortalitySystem.CoverUntilNextSweep(world, ctx, npc);
        NpcWakeScheduler.ScheduleWake(world, ctx, id.Value, world.CurrentDate.TotalHours + 1);
        return Result<Npc>.Ok(npc);
    }

    /// <summary>O comando do jogador mira alguém de fundo: entra no mundo antes de o comando valer.</summary>
    internal static void Meet(WorldState world, TickContext ctx, NpcId id)
    {
        if (world.FindNpc(id) is null && CityOf(world, id) is not null) Bring(world, ctx, id);
    }
}
