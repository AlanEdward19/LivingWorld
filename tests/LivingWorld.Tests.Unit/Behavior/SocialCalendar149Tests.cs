using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Behavior;

/// <summary>#149: a folga, a festa, a feira, o turno que segue a luz e os costumes que reúnem gente, em dado. Cada teste nomeia o controle que o faria falhar.</summary>
public class SocialCalendar149Tests
{
    private const string Village = "vila-pequena";

    private sealed class Log : IWorldEventSink
    {
        public readonly List<WorldEvent> All = [];
        public void Record(WorldEvent evt) => All.Add(evt);
    }

    private static readonly SocialDay Sunday = new("rest", "Descanso") { Weekdays = [6], Works = false, FromHour = 10, ToHour = 20, Square = 40 };

    private static (WorldState World, Npc Farmer) Farm(LivingRhythmRules rules, int age = 30)
    {
        var world = ScenarioRunner.Create(1, initialPopulation: 0, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = rules }).World;
        world.CurrentDate = world.CurrentDate.AddHours((24 - world.CurrentDate.Hour) % 24);
        var city = world.ActiveCities().First();
        var npc = new Npc(new NpcId(1001), "Ana Galmor", Sex.Female, world.CurrentDate.AddYears(-age), ScenarioRunner.DefaultCulture, city.Location, motherId: null, fatherId: null,
            household: null, health: 100, personality: Personality.Create(50, 50, 50, 50, 50, 50, 50, 50, 50, 50).Value!, profession: new ProfessionType(1), currentLocation: city.Location, city: city.Id);
        world.AddNpc(npc);
        return (world, npc);
    }

    private static ActionType At(WorldState world, Npc npc, long absHour) =>
        CareerRoutine.At(world, npc, world.ActionCatalog, npc.Profession, world.LifeStageRules.LifeStageOf(npc.AgeYears(world.CurrentDate)), absHour);

    private static int Hours(WorldState world, Npc npc, ActionType action, long day) => Enumerable.Range(0, 24).Count(h => At(world, npc, day * 24 + h) == action);

    private static string Hash(Action<JsonObject>? edit, int days)
    {
        var (world, clock) = MenuWorlds.Load(Village, 5, edit);
        clock.Run(world, days * world.Calendar.HoursPerDay);
        return WorldSnapshot.CanonicalHash(world);
    }

    [Fact]
    public void An_empty_calendar_is_no_calendar_and_each_part_changes_the_world()
    {
        string off = Hash(root => { RoutineProbe.WithoutCalendar(root); RoutineProbe.WithoutSeason(root); }, 20);
        Assert.Equal(off, Hash(root => { root["Rhythm"]!["Calendar"] = new JsonObject { ["Days"] = new JsonArray(), ["Customs"] = new JsonArray() }; RoutineProbe.WithoutSeason(root); }, 20));
        Assert.NotEqual(off, Hash(RoutineProbe.WithoutCalendar, 20)); // só o turno pela luz
        Assert.NotEqual(off, Hash(RoutineProbe.WithoutSeason, 20)); // só o calendário
    }

    [Fact]
    public void On_the_day_of_rest_the_farmer_has_no_shift_and_the_day_before_has()
    {
        var (world, farmer) = Farm(ScenarioRunner.DefaultLivingRhythm with { Calendar = new SocialCalendar { Days = [Sunday] } });
        long rest = Enumerable.Range(1, 7).Select(d => world.CurrentDate.TotalHours / 24 + d).First(d => world.Calendar.WeekdayOf(d) == 6);
        world.CurrentDate = world.CurrentDate.AddHours((int)(rest * 24 - world.CurrentDate.TotalHours));
        Assert.Equal(0, Hours(world, farmer, ActionType.Work, rest));
        Assert.True(Hours(world, farmer, ActionType.Work, rest - 1) >= 7);
        Assert.Equal(ActionType.Socialize, At(world, farmer, rest * 24 + 11));

        var (plain, same) = Farm(ScenarioRunner.DefaultLivingRhythm);
        Assert.True(Hours(plain, same, ActionType.Work, rest) >= 7);
    }

    /// <summary>A roça madura não espera a folga da semana: quem trabalha nela ceifa, também no dia de descanso; na mesma vila, quem trabalha na forja folga. Falha sem
    /// <c>SocialDays.Reaping</c>, e então um verão de chuva acabava com a vila (cidade-media, semente 437, no décimo ano).</summary>
    [Fact]
    public void The_ripe_field_does_not_wait_for_the_day_of_rest_and_the_forge_does()
    {
        var (world, clock) = MenuWorlds.Load(Village, 5);
        int field = 0, fieldAtWork = 0, forge = 0, forgeAtWork = 0, unripe = 0, unripeAtWork = 0;
        while (world.CurrentDate.Hour != 10) clock.Run(world, 1);
        for (int day = 0; day < 270; day++)
        {
            if (world.Calendar.WeekdayOf(world.CurrentDate.TotalHours / 24) == 6)
                foreach (var npc in world.AliveNpcIndex.Alive)
                {
                    if (npc.Employer is not { } id || world.FindWorkplace(id) is not { } place) continue;
                    int works = npc.CurrentAction == ActionType.Work ? 1 : 0;
                    var crop = world.CropBatches.FirstOrDefault(c => c.Plot == place.Location);
                    if (crop is null) { forge++; forgeAtWork += works; }
                    else if (crop.Status == LivingWorld.Domain.Economy.CropStatus.Mature) { field++; fieldAtWork += works; }
                    else { unripe++; unripeAtWork += works; }
                }
            clock.Run(world, 24);
        }
        Assert.True(field > 20 && forge > 5 && unripe > 100, $"{field} dias na roça madura, {unripe} na verde, {forge} na forja");
        Assert.True(fieldAtWork > field * 0.5, $"{fieldAtWork} de {field} na ceifa");
        Assert.True(unripeAtWork < unripe * 0.15, $"{unripeAtWork} de {unripe} na roça verde");
        Assert.True(forgeAtWork < forge * 0.3, $"{forgeAtWork} de {forge} na forja");
    }

    [Fact]
    public void A_day_is_only_for_the_cultures_that_keep_it()
    {
        int mine = ScenarioRunner.DefaultCulture.Id;
        var (world, farmer) = Farm(ScenarioRunner.DefaultLivingRhythm with { Calendar = new SocialCalendar { Days = [Sunday with { CultureIds = [mine + 1] }] } });
        long rest = Enumerable.Range(1, 7).Select(d => world.CurrentDate.TotalHours / 24 + d).First(d => world.Calendar.WeekdayOf(d) == 6);
        world.CurrentDate = world.CurrentDate.AddHours((int)(rest * 24 - world.CurrentDate.TotalHours));
        Assert.True(Hours(world, farmer, ActionType.Work, rest) >= 7);
    }

    [Theory]
    [InlineData(8, 6)]
    [InlineData(12, 8)]
    [InlineData(17, 11)]
    public void The_shift_in_the_field_follows_the_daylight(double daylight, int hours) =>
        Assert.Equal(hours, Math.Round(ScenarioRunner.DefaultLivingRhythm.Shifts[0] is var shift ? (shift with { Season = ScenarioRunner.DefaultFieldSeason }).HoursIn(daylight) : 0));

    /// <summary>O turno curto do inverno acaba uma vez: no posto, e dali para onde a pessoa vai. Antes ela dava um passo para fora do posto, escolhia "ficar mais no trabalho", voltava a
    /// ele e, por ter viajado, já não ficava: ia para casa (duas decisões e uma rota nova por lavrador por dia). Falha sem a regra do passo em <c>TryCompleteAction</c>.</summary>
    [Fact]
    public void The_shift_of_the_light_ends_at_the_post_and_nobody_goes_back_to_it()
    {
        var (world, clock) = ScenarioRunner.Create(42, initialPopulation: 300, actionCatalog: ScenarioRunner.DefaultActionCatalog with { Rhythm = ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm) });
        world.WakeCounters.TrackTransitions();
        clock.Run(world, 20 * 24);
        long ended = Wakes(ActionType.Work, null), turnedBack = Wakes(ActionType.Travel, ActionType.Travel);
        Assert.True(ended > 300, $"{ended} fins de turno");
        Assert.True(turnedBack < ended / 20, $"{turnedBack} chegadas que saíram de novo na mesma hora, em {ended} fins de turno");

        long Wakes(ActionType before, ActionType? after) => world.WakeCounters.Transitions
            .Where(t => t.Key.Before == before && (after is { } a ? t.Key.After == a : t.Key.After != before)).Sum(t => t.Value);
    }

    [Fact]
    public void Dates_fall_on_their_month_and_year()
    {
        var calendar = new WorldCalendar(24, 30, 12);
        var feast = new SocialDay("f", "Festa") { DaysOfMonth = [24], Month = 6 };
        Assert.Equal([5 * 30 + 23, 360 + 5 * 30 + 23], Enumerable.Range(0, 720).Where(d => feast.FallsOn(calendar, d)));
        Assert.Equal(24, Enumerable.Range(0, 720).Count(d => (feast with { Month = null }).FallsOn(calendar, d)));
    }

    [Theory]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\"}]}", "Days[0]")]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\",\"Weekdays\":[9]}]}", "Days[0].Weekdays")]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\",\"DaysOfMonth\":[40]}]}", "Days[0].DaysOfMonth")]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\",\"DaysOfMonth\":[4],\"Month\":13}]}", "Days[0].Month")]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\",\"DaysOfMonth\":[4],\"Square\":5000}]}", "Days[0].Square")]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\",\"DaysOfMonth\":[4],\"FromHour\":20,\"ToHour\":9}]}", "Days[0].FromHour")]
    [InlineData("{\"Customs\":[{\"Kind\":\"Wedding\",\"AfterDays\":0,\"FromHour\":14,\"Hours\":5,\"Place\":\"Square\",\"MinAffection\":15,\"NeighborCells\":40,\"MaxGuests\":60}]}", "Customs[0].AfterDays")]
    [InlineData("{\"Days\":[{\"Id\":\"a\",\"Name\":\"A\",\"Weekdays\":[6],\"Builders\":99}]}", "Days[0].Builders")]
    [InlineData("{\"Dayz\":[]}", "Dayz")]
    public void A_bad_calendar_is_refused_by_the_name_of_the_field(string calendar, string field)
    {
        var root = JsonNode.Parse(LivingWorld.Api.Periods.DefaultPeriodSeeder.PayloadFor(Village))!.AsObject();
        root["Rhythm"]!["Calendar"] = JsonNode.Parse(calendar);
        var loaded = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.False(loaded.IsSuccess);
        Assert.Contains(field, loaded.Error);
    }

    /// <summary>A morte chama a casa, os parentes e os vizinhos; na hora do velório eles estão lá, e o turno deles espera.</summary>
    [Fact]
    public void A_death_gathers_the_family_and_the_neighbours_at_the_house()
    {
        var (world, loaded) = MenuWorlds.Load(Village, 5);
        var log = new Log();
        var clock = new WorldClock(loaded.Systems, sink: log);
        clock.Run(world, 8 * 24 + 12);
        var dead = world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value).First(n => n.AgeYears(world.CurrentDate) >= 40 && n.Household is { } h && world.FindHousehold(h)!.Members.Count >= 3
            && !world.FindHousehold(h)!.IsHomeless);
        var kin = world.AliveNpcIndex.Alive.Where(n => n != dead && n.Household == dead.Household && n.AgeYears(world.CurrentDate) >= 16).ToList();
        var house = world.FindHousehold(dead.Household!.Value)!.Location;
        NpcDeath.Apply(world, new TickContext(world, world.Rng, world.Scheduler, log), dead, WorldEventKind.Accident);

        var called = Assert.Single(log.All, e => e.Kind == WorldEventKind.CustomCalled);
        Assert.Equal(log.All.Single(e => e.Kind == WorldEventKind.Accident && e.Payload.StartsWith(dead.Id.Value + "", StringComparison.Ordinal)).EventId, called.CauseEventId);
        Assert.All(kin, n => Assert.Equal(CustomKind.Funeral, n.Invitation!.Kind));
        var guests = world.AliveNpcIndex.Alive.Where(n => n.Invitation is not null).ToList();
        Assert.True(guests.Count > kin.Count, "só a família foi chamada");

        var invitation = guests[0].Invitation!;
        clock.Run(world, (int)(invitation.FromTick - world.CurrentDate.TotalHours));
        Assert.All(guests, n => Assert.Equal(ActionType.Socialize, At(world, n, invitation.FromTick)));
        var came = new HashSet<long>();
        for (int h = 0; h < 3; h++)
        {
            clock.Run(world, 1);
            foreach (var n in guests) if (Math.Abs(n.CurrentLocation.X - house.X) <= 2 && Math.Abs(n.CurrentLocation.Y - house.Y) <= 2) came.Add(n.Id.Value);
        }
        Assert.True(came.Count >= guests.Count * 0.6, $"{came.Count} de {guests.Count} vieram");
    }

    [Fact]
    public void An_invitation_survives_a_save()
    {
        var (a, clock) = MenuWorlds.Load(Village, 5);
        clock.Run(a, 5 * 24);
        a.AliveNpcIndex.Alive[3].Invite(new Invitation(CustomKind.Wedding, 10, 12, 500, 505, 7));
        var b = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(a));
        Assert.Equal(a.AliveNpcIndex.Alive[3].Invitation, b.FindNpc(a.AliveNpcIndex.Alive[3].Id)!.Invitation);
        Assert.Equal(WorldSnapshot.CanonicalHash(a), WorldSnapshot.CanonicalHash(b));
    }

    /// <summary>Com a folga no calendário o mutirão é nela, todos no mesmo dia; sem ela, o dia de cada um sai do id.</summary>
    [Fact]
    public void Neighbours_raise_houses_together_on_the_day_of_rest()
    {
        var (world, clock) = MenuWorlds.Load(Village, 5, root => root["Rhythm"]!["Calendar"] = JsonSerializer.SerializeToNode(new SocialCalendar { Days = [Sunday] }));
        for (int d = 0; d < 7; d++)
        {
            bool rest = world.Calendar.WeekdayOf(world.CurrentDate.TotalHours / 24) == 6;
            var idle = world.AliveNpcIndex.Alive.Where(n => n.Employer is null).Take(20).ToList(); // quem foi contratado para a roça tem um dia a mais na entressafra
            Assert.NotEmpty(idle);
            Assert.All(idle, n => Assert.Equal(rest, SiteWork.MutiraoToday(world, n)));
            // a família da casa em obra vai na folga e guarda também o dia de semana dela
            Assert.All(idle, n => Assert.Equal(rest || world.Calendar.WeekdayOf(n.Id.Value + world.CurrentDate.TotalHours / 24) == 0, SiteWork.MutiraoToday(world, n, ownHouse: true)));
            clock.Run(world, 24);
        }
        // #206: sem folga no calendário vale o dia em que os ofícios param; sem essa regra, cada um tem o seu
        var (plain, _) = MenuWorlds.Load(Village, 5, RoutineProbe.WithoutCalendar, streets: r => r with { Favors = null });
        Assert.InRange(plain.AliveNpcIndex.Alive.Where(n => n.Employer is null).Take(20).Count(n => SiteWork.MutiraoToday(plain, n)), 1, 19);
    }

    /// <summary>O trabalho em curso dura o turno do dia, curto ou longo; com o turno fixo (o controle) dura o que o catálogo diz.</summary>
    [Fact]
    public void Work_in_the_field_lasts_until_the_end_of_the_shift_of_the_day()
    {
        var fixedHours = ScenarioRunner.DefaultLivingRhythm;
        int Lasts(LivingRhythmRules rules)
        {
            var (world, farmer) = Farm(rules);
            long day = world.CurrentDate.TotalHours / 24;
            int start = Enumerable.Range(0, 24).First(h => At(world, farmer, day * 24 + h) == ActionType.Work);
            int end = Enumerable.Range(0, 24).Last(h => At(world, farmer, day * 24 + h) == ActionType.Work) + 1;
            world.CurrentDate = world.CurrentDate.AddHours(start);
            farmer.SetCurrentAction(ActionType.Work, world.CurrentDate.TotalHours);
            int lasts = ObjectUse.DurationHours(world, farmer, ActionType.Work, world.ActionCatalog);
            if (rules != fixedHours) Assert.InRange(start + lasts, end - 1, end + 1);
            return lasts;
        }
        int catalog = ScenarioRunner.DefaultActionCatalog.DurationOf(ActionType.Work);
        Assert.Equal(catalog, Lasts(fixedHours));
        Assert.InRange(Lasts(fixedHours with { Shifts = [fixedHours.Shifts[0] with { Season = new RhythmSeason(0.01, 5, 5) }, .. fixedHours.Shifts.Skip(1)] }), 4, 6);
        Assert.InRange(Lasts(fixedHours with { Shifts = [fixedHours.Shifts[0] with { Season = new RhythmSeason(1, 11, 11) }, .. fixedHours.Shifts.Skip(1)] }), 10, 12);
    }

    /// <summary>Quem está à toa e em até <c>IdleJoinHours</c> entra no turno segue à toa até lá; sem o dado (o controle), decide outra coisa no fim da duração do catálogo.</summary>
    [Fact]
    public void Idling_joins_the_shift_that_is_about_to_begin()
    {
        int Lasts(int join, int before)
        {
            var (world, farmer) = Farm(ScenarioRunner.DefaultLivingRhythm with { IdleJoinHours = join });
            long day = world.CurrentDate.TotalHours / 24;
            int start = Enumerable.Range(0, 24).First(h => At(world, farmer, day * 24 + h) == ActionType.Work);
            world.CurrentDate = world.CurrentDate.AddHours(start - before);
            farmer.SetCurrentAction(ActionType.Idle, world.CurrentDate.TotalHours);
            return ObjectUse.DurationHours(world, farmer, ActionType.Idle, world.ActionCatalog);
        }
        int catalog = ScenarioRunner.DefaultActionCatalog.DurationOf(ActionType.Idle);
        Assert.Equal(catalog, Lasts(0, catalog + 1));
        Assert.InRange(Lasts(2, catalog + 1), catalog + 1, catalog + 2);
        Assert.False((ScenarioRunner.DefaultLivingRhythm with { IdleJoinHours = 7 }).Validate().IsSuccess);
        Assert.DoesNotContain("IdleJoinHours", JsonSerializer.Serialize(ScenarioRunner.DefaultLivingRhythm));
    }

    /// <summary>No dia que chama ao mutirão vai mais gente à casa em obra, e na véspera e no dia seguinte só os de sempre. Sem <c>Builders</c> (o controle) a folga não traz ninguém a mais.
    /// Quatro vilas, e não uma: em uma de cada dezesseis nenhuma obra junta mais de seis dispostos nos oito meses olhados.</summary>
    [Fact]
    public void More_neighbours_come_to_the_house_on_the_day_that_calls_them()
    {
        (int Off, int Common) MostHands(ulong town, int builders)
        {
            var (world, clock) = MenuWorlds.Load("cidade-media", town, root => root["Rhythm"]!["Calendar"]!["Days"]![0]!["Builders"] = builders);
            int rest = 0, common = 0, works = 0;
            var ownPeople = new HashSet<(long House, long Person)>(); // #1428: quem é da casa ajuda como dela, também depois de casar e se mudar no meio da semana: não é vizinho
            clock.Run(world, 12 + 440 * 24); // as primeiras casas novas começam no segundo ano
            for (int d = 0; d < 240; d++, clock.Run(world, 24))
            {
                foreach (var work in world.Ground!.Builds)
                {
                    works++;
                    int guests = work.Helpers.Count(h => !ownPeople.Contains((work.Household, h)) && world.FindNpc(new NpcId(h))?.Household?.Value != work.Household);
                    if (world.Calendar.WeekdayOf(world.CurrentDate.TotalHours / 24) == 6) rest = Math.Max(rest, guests); else common = Math.Max(common, guests);
                }
                ownPeople.RemoveWhere(own => !world.Ground!.Builds.Any(b => b.Household == own.House)); // enquanto a obra dura, e a véspera dela: quem se mudou no dia em que ela começou ainda ajuda como da casa
                foreach (var house in world.Households) foreach (var member in house.Members) ownPeople.Add((house.Id.Value, member.Value));
            }
            Assert.True(works > 0, "a cena não tem obra");
            return (rest, common);
        }

        int usual = LivingWorld.Domain.Cities.StreetRules.Default.HelpersMax;
        var called = ParallelSeeds.Map(21, 24, town => MostHands(town, ScenarioRunner.DefaultSocialCalendar.Days[0].Builders));
        string seen = string.Join(" ", called.Select(c => $"folga {c.Off}, dia comum {c.Common};"));
        Assert.True(called.Count(c => c.Off > usual) >= 3, seen);
        Assert.True(called.All(c => c.Common <= usual), seen);
        Assert.True(MostHands(22, 0).Off <= usual);
    }
}
