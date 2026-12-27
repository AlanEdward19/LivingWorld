using System.Text.Json;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition.Aspirations;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Cities.Migration;
using LivingWorld.Simulation.Cognition.Aspirations;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Behavior;
using LivingWorld.Tests.Shared.Cities;

namespace LivingWorld.Tests.Unit.Cognition;

/// <summary>A mente e a rotina (#146, #147, #148, #149, #150, #163) encontrando a família, o noivado, o corpo conduzido, a economia e quem não pode sair.</summary>
public class MindEncountersTests
{
    private const string Village = "vila-pequena";

    private sealed class Log : IWorldEventSink
    {
        public readonly List<WorldEvent> All = [];
        public void Record(WorldEvent evt) => All.Add(evt);
        public int Count(WorldEventKind kind) => All.Count(e => e.Kind == kind);
    }

    private static (WorldState World, WorldClock Clock, Log Log) Load(ulong seed = 5, Action<JsonObject>? edit = null, string period = Village)
    {
        var (world, loaded) = MenuWorlds.Load(period, seed, edit);
        var log = new Log();
        return (world, new WorldClock(loaded.Systems, sink: log), log);
    }

    private static TickContext Ctx(WorldState world, IWorldEventSink? sink = null) => new(world, world.Rng, world.Scheduler, sink);

    private static Household HomeOf(WorldState world, Npc npc) => world.FindHousehold(npc.Household!.Value)!;

    private static IEnumerable<Npc> Living(WorldState world) => world.AliveNpcIndex.Alive.OrderBy(n => n.Id.Value);

    /// <summary>Festa todo dia, sem turno: a rua chama das 8 às 20 h com um peso que vence a casa.</summary>
    private static void FeastEveryDay(JsonObject root) => root["Rhythm"]!["Calendar"] = JsonSerializer.SerializeToNode(new SocialCalendar
    {
        Days = [new SocialDay("feast", "Festa") { Weekdays = [0, 1, 2, 3, 4, 5, 6], Works = false, FromHour = 8, ToHour = 20, Square = 400 }],
    });

    // ---------------------------------------------------------------- família

    /// <summary>Com festa todo dia ninguém sai por gosto deixando só a criança que não anda: leva, ou fica. E a rua segue cheia: a regra não prende os pais em casa.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Nobody_goes_to_the_feast_leaving_a_small_child_alone()
    {
        var (world, clock, _) = Load(5, FeastEveryDay);
        var rules = ChildCare.RulesOf(world)!;
        int carried = 0, outside = 0;
        var left = new List<string>();
        var alone = new HashSet<(long Child, long Out)>();
        for (int h = 0; h < 30 * 24; h++)
        {
            clock.Run(world, 1);
            foreach (var n in world.AliveNpcIndex.Alive)
            {
                if (n.Household is null || n.CurrentAction is not (ActionType.Idle or ActionType.Socialize) || n.AgeYears(world.CurrentDate) < rules.MinderFromAgeYears) continue;
                var home = HomeOf(world, n);
                if (home.IsHomeless || n.CurrentLocation == home.Location) continue;
                outside++;
                foreach (var id in home.Members)
                {
                    if (world.FindNpc(id) is not { IsAlive: true } child || child.AgeYears(world.CurrentDate) >= rules.UntilAgeYears) continue;
                    if (child.CarriedBy == n.Id.Value) { carried++; continue; }
                    bool abandoned = child.CarriedBy is null && child.CurrentLocation == home.Location && !home.Members.Any(m => m != n.Id && world.FindNpc(m) is { IsAlive: true } other
                            && other.AgeYears(world.CurrentDate) >= rules.MinderFromAgeYears && other.CurrentLocation == home.Location);
                    if (!abandoned) alone.Remove((id.Value, n.Id.Value));
                    else if (!alone.Add((id.Value, n.Id.Value))) left.Add($"{h}: {n.Id} {n.CurrentAction} e {id} só"); // duas horas seguidas: não foi quem estava com ela que acabou de sair
                }
            }
        }
        Assert.True(left.Count == 0, $"{left.Count}: {string.Join("; ", left.Take(8))}");
        Assert.True(carried > 0, "ninguém levou criança nenhuma: a cena não prova nada");
        Assert.True(outside > 2000, $"{outside} horas de gente na rua");
    }

    /// <summary>Quem não tem como levar a pequena (acamada) fica; quem tem, leva mesmo na ida curta, que antes a deixava só.</summary>
    [Fact]
    public void Who_cannot_take_the_child_stays_and_who_can_takes_it_even_on_a_short_outing()
    {
        var (world, _, _) = Load();
        var rules = ChildCare.RulesOf(world)!;
        var child = Living(world).First(n => n.AgeYears(world.CurrentDate) < rules.UntilAgeYears && n.Household is not null);
        var home = HomeOf(world, child);
        var carer = home.Members.Select(id => world.FindNpc(id)!).First(n => n.AgeYears(world.CurrentDate) >= rules.CarrierFromAgeYears);
        foreach (var id in home.Members.ToList())
            if (id != child.Id && id != carer.Id) { world.FindNpc(id)!.LeaveHousehold(world.CurrentDate); home.RemoveMember(id); }
        child.MoveTo(home.Location, 0);
        carer.MoveTo(home.Location, 0);
        var square = world.FindCity(carer.City)!.Location;
        Assert.True(ChildCare.WouldBeAlone(world, carer));
        Assert.False(ChildCare.KeepsHome(world, carer));

        long now = world.CurrentDate.TotalHours;
        ChildCare.OnDeparture(world, Ctx(world), carer, square, stayHours: 1, now, byChoice: true);
        Assert.Equal(carer.Id.Value, child.CarriedBy);
        ChildCare.Release(world, carer);

        world.AddInfection(new Infection(child.Id, 1, now + 240) { InfectedTick = now, OnsetTick = now, Symptomatic = true, Bedridden = true });
        Assert.True(ChildCare.KeepsHome(world, carer));
    }

    /// <summary>A vontade de partir não passa por cima da criança da casa: o filho segura, e um parente dependente ou preso não conta como quem fica com ela.</summary>
    [Fact]
    public void The_wish_to_leave_does_not_leave_a_child_with_nobody_to_look_after_it()
    {
        var (world, _, _) = Load();
        var rules = new EmigrationRules();
        var child = Living(world).First(n => n.AgeYears(world.CurrentDate) < 5 && n.Household is not null);
        var home = HomeOf(world, child);
        bool Free(Npc n) => n.Spouse is null && n.CourtingWith is null && n.Service is null && n.PregnantUntil is null && n.AgeYears(world.CurrentDate) >= rules.MinAgeYears
            && n.AgeYears(world.CurrentDate) <= rules.MaxAgeYears && world.LifeStageRules.LifeStageOf(n.AgeYears(world.CurrentDate)) == LifeStage.Adult && n.Id != child.MotherId && n.Id != child.FatherId;
        var uncle = Living(world).First(Free);
        var elder = Living(world).First(n => n != uncle && n.AgeYears(world.CurrentDate) >= 40 && n.Id != child.MotherId && n.Id != child.FatherId);
        foreach (var id in home.Members.ToList())
            if (id != child.Id) { world.FindNpc(id)!.LeaveHousehold(world.CurrentDate); home.RemoveMember(id); }
        foreach (var n in new[] { uncle, elder })
        {
            if (n.Household is { } old) { world.FindHousehold(old)!.RemoveMember(n.Id); n.LeaveHousehold(world.CurrentDate); }
            home.AddMember(n.Id);
            n.JoinHousehold(home.Id);
        }
        bool May() => EmigrationSystem.MayLeave(world, rules, uncle, world.CurrentDate, leavesJob: true);
        Assert.True(May()); // o outro adulto fica com a criança
        world.HouseholdCareBook.EnsureElder(elder.Id.Value, 0).Dependent = true;
        Assert.False(May());
        world.HouseholdCareBook.EnsureElder(elder.Id.Value, 0).Dependent = false;
        Assert.True(May());
        long now = world.CurrentDate.TotalHours;
        CourtCustody.Put(world, elder, CustodyKind.Sentence, 0, elder.CurrentLocation, now + 1000, now);
        Assert.False(May());
    }

    // ---------------------------------------------------------------- noivado

    /// <summary>Quem já está de compromisso não o larga pela vontade que veio depois, de partir ou de adiar o casamento: casa tanto quanto os casais sem ela.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Who_is_engaged_marries_whatever_they_came_to_want()
    {
        void Leaving(JsonObject root)
        {
            var type = root[DefaultAspirations.Block]!["Types"]!.AsArray().First(t => t!["Id"]!.ToString() == "leave-town")!;
            (type["MarryLater"], type["Push"]) = (1, 10);
            root["Marriage"] = JsonNode.Parse("""{ "Common": { "UsualAgeWomen": 20, "UsualAgeMen": 21 } }"""); // noivos juntam para a casa antes de casar (#192)
        }
        (int Couples, int Married, int Apart) After(bool wish)
        {
            var runs = LivingWorld.Tests.Shared.ParallelSeeds.Map(1, 8, seed =>
            {
                var (world, clock, _) = Load(seed, Leaving, "cidade-media");
                var couples = new Dictionary<long, long>();
                int apart = 0;
                for (int day = 0; day < 700; day++)
                {
                    clock.Run(world, 24);
                    foreach (var n in Living(world))
                    {
                        if (n.CourtingWith is not { } to || world.FindNpc(to) is not { IsAlive: true } other) continue;
                        if (day < 360 && n.Id.Value < to.Value) couples[n.Id.Value] = to.Value;
                        if (other.City != n.City) apart++;
                        if (!wish) continue;
                        n.SetAspiration(new AspirationState(world.CurrentDate.TotalHours + 100_000) { Id = "leave-town", SinceTick = world.CurrentDate.TotalHours, City = n.City.Value });
                        Assert.True(Aspirations.PutsOffMarriage(world, n) && Aspirations.Push(world, n, AspirationGoal.Move) > 1); // solto, a vontade pesaria nas duas coisas
                    }
                }
                return (Couples: couples.Count, Married: couples.Count(c => world.FindNpc(new NpcId(c.Key))?.Spouse?.Value == c.Value), Apart: apart);
            });
            return (runs.Sum(r => r.Couples), runs.Sum(r => r.Married), runs.Sum(r => r.Apart));
        }

        var (wanting, plain) = (After(true), After(false));
        Assert.True(wanting.Couples >= 15 && plain.Married > 0, $"{wanting} {plain}: a cena não prova nada");
        Assert.Equal(0, wanting.Apart);
        Assert.True(wanting.Married / (double)wanting.Couples >= plain.Married / (double)plain.Couples - 0.1, $"com a vontade {wanting}, sem {plain}");
    }

    // ---------------------------------------------------------------- o corpo conduzido

    /// <summary>O costume que chama quem um jogador conduz vira proposta: sem o sim ele não tem convite nem sai do lugar; com o sim, o convite fica e quem anda é o jogador;
    /// largado o corpo, a vida responde por ele.</summary>
    [Theory]
    [InlineData("nada")]
    [InlineData("sim")]
    [InlineData("largou")]
    public void A_custom_calls_a_driven_body_as_a_proposal(string answer)
    {
        var (world, clock, log) = Load();
        clock.Run(world, 8 * 24 + 12);
        var dead = Living(world).First(n => n.AgeYears(world.CurrentDate) >= 40 && n.Household is not null && HomeOf(world, n).Members.Count >= 3);
        var driven = HomeOf(world, dead).Members.Select(id => world.FindNpc(id)!).First(n => n != dead && n.AgeYears(world.CurrentDate) >= 16);
        Drive(driven);
        NpcDeath(world, log, dead);

        Assert.Null(driven.Invitation);
        var offer = Assert.Single(LifeOffers.For(world, driven), o => o.Kind == "custom");
        Assert.Contains("velório", offer.Text, StringComparison.Ordinal);
        Assert.Contains(Living(world), n => n != driven && n.Invitation is not null);
        if (answer == "sim")
        {
            Assert.True(LifeOffers.Answer(world, Ctx(world, log), driven, offer.Id, LifeOffers.AcceptVerb).IsSuccess);
            Assert.Equal(CustomKind.Funeral, driven.Invitation!.Kind);
        }
        if (answer == "largou") driven.ReleaseController();
        var at = driven.CurrentLocation;
        clock.Run(world, 1);
        if (answer == "largou") Assert.Equal(CustomKind.Funeral, driven.Invitation!.Kind);
        else for (int h = 0; h < 48; h++, clock.Run(world, 1)) Assert.Equal(at, driven.CurrentLocation);
        if (answer == "nada") Assert.Null(driven.Invitation);
    }

    /// <summary>Um mês com tudo ligado e nenhuma ordem: o personagem conduzido não sai do lugar, não gasta em compra, não abre negócio, não casa nem parte.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void A_driven_character_does_nothing_and_spends_nothing_without_an_order()
    {
        var (world, clock, log) = Load(5, FeastEveryDay);
        clock.Run(world, 35 * 24);
        var driven = Living(world).Where(n => n.Aspiration?.Id is not null && n.Household is not null).Take(6).ToList();
        foreach (var n in driven)
        {
            Drive(n);
        }
        var at = driven.ToDictionary(n => n.Id.Value, n => n.CurrentLocation);
        var wants = driven.ToDictionary(n => n.Id.Value, n => n.Aspiration!.Id);
        int from = log.All.Count;
        for (int h = 0; h < 20 * 24; h++)
        {
            foreach (var n in driven) if (n.IsAlive) n.SetThirst(100, world.CurrentDate.TotalHours); // quem conduz cuida do corpo
            foreach (var n in driven) if (n.IsAlive) n.SetHunger(100, world.CurrentDate.TotalHours);
            clock.Run(world, 1);
            foreach (var n in driven.Where(n => n.IsAlive && n.CurrentAction != ActionType.Travel)) Assert.Equal(at[n.Id.Value], n.CurrentLocation);
        }
        var ids = driven.Select(n => n.Id.Value.ToString()).ToHashSet();
        Assert.DoesNotContain(log.All.Skip(from), e => e.Kind is WorldEventKind.VentureFounded or WorldEventKind.Marriage or WorldEventKind.Emigrated or WorldEventKind.CourtshipStarted
            or WorldEventKind.LoanGranted or WorldEventKind.DayJobTaken or WorldEventKind.AspirationEnded or WorldEventKind.AspirationFormed && ids.Contains(e.Payload.Split('|')[0]));
        Assert.All(driven, n => Assert.Equal(wants[n.Id.Value], n.Aspiration!.Id));
    }

    // ---------------------------------------------------------------- quem não pode sair

    /// <summary>O preso, o acamado e quem depende de cuidado não são chamados a outra casa; o convite de quem o ficou depois não o tira de onde está.</summary>
    [Theory]
    [InlineData("preso")]
    [InlineData("acamado")]
    [InlineData("dependente")]
    public void Who_cannot_go_out_is_not_called_and_an_older_invitation_does_not_move_them(string how)
    {
        var (world, clock, log) = Load();
        clock.Run(world, 8 * 24 + 12);
        var dead = Living(world).First(n => n.AgeYears(world.CurrentDate) >= 40 && n.Household is not null && HomeOf(world, n).Members.Count >= 3);
        var others = Living(world).Where(n => n.Household is not null && n.Household != dead.Household && n.AgeYears(world.CurrentDate) >= 16).ToList();
        var held = others.Where((_, i) => i % 2 == 0).ToList();
        foreach (var n in held) Hold(world, n, how);
        NpcDeath(world, log, dead);
        Assert.All(held, n => Assert.Null(n.Invitation));
        Assert.Contains(others, n => n.Invitation is not null); // controle: os outros são chamados

        var later = others.First(n => n.Invitation is not null);
        clock.Run(world, (int)(later.Invitation!.FromTick - world.CurrentDate.TotalHours));
        Assert.Equal(new(later.Invitation.X, later.Invitation.Y), Customs.PlaceNow(world, later));
        later.MoveTo(HomeOf(world, later).Location, world.CurrentDate.TotalHours);
        Hold(world, later, how);
        Assert.Null(Customs.PlaceNow(world, later));
    }

    /// <summary>O personagem próprio de um jogador, sem ordem: como a encarnação o deixa.</summary>
    private static void Drive(Npc npc)
    {
        string player = "jogador" + npc.Id.Value;
        npc.MarkPlayerCharacter(player);
        Assert.True(npc.Incarnate(player).IsSuccess);
        npc.SetControlledAction(ActionType.Idle);
    }

    private static void Hold(WorldState world, Npc npc, string how)
    {
        long now = world.CurrentDate.TotalHours;
        if (how == "preso") CourtCustody.Put(world, npc, CustodyKind.Sentence, 0, npc.CurrentLocation, now + 2000, now);
        else if (how == "acamado") world.AddInfection(new Infection(npc.Id, 1, now + 2000) { InfectedTick = now, OnsetTick = now, Symptomatic = true, Bedridden = true });
        else world.HouseholdCareBook.EnsureElder(npc.Id.Value, 0).Dependent = true;
    }

    /// <summary>Preso ou dependente não parte, não abre negócio nem começa namoro por vontade; a vontade dele segue sendo dele.</summary>
    [Theory]
    [InlineData("preso")]
    [InlineData("dependente")]
    public void Who_is_held_or_dependent_does_not_act_on_what_they_want(string how)
    {
        var (world, clock, log) = Load(5, root =>
        {
            foreach (var type in root[DefaultAspirations.Block]!["Types"]!.AsArray()) { type!["Push"] = 10; type["GiveUpYears"] = 100; }
        });
        clock.Run(world, 35 * 24);
        var held = Living(world).Where(n => n.Aspiration?.Id is not null && n.CourtingWith is null).Take(12).ToList();
        foreach (var n in held) Hold(world, n, how);
        int from = log.All.Count;
        clock.Run(world, 80 * 24);
        var ids = held.Select(n => n.Id.Value.ToString()).ToHashSet();
        Assert.DoesNotContain(log.All.Skip(from), e => (e.Kind is WorldEventKind.VentureFounded or WorldEventKind.Emigrated or WorldEventKind.CourtshipStarted) && ids.Contains(e.Payload.Split('|')[0]));
    }

    // ---------------------------------------------------------------- economia

    /// <summary>A folga, a feira e a jornada da estação não tiram o salário do mês nem fazem faltar o aluguel e a prestação: o contrato é por mês, e o que se ganha por hora é a diária.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Days_of_rest_and_short_shifts_do_not_break_the_wage_the_rent_nor_the_instalment()
    {
        (int Missed, int Evicted, int Hunger, long Coin) Year(ulong seed, bool calendar)
        {
            var (world, clock, log) = Load(seed, calendar ? null : root => { RoutineProbe.WithoutCalendar(root); RoutineProbe.WithoutSeason(root); }, "cidade-media");
            for (int m = 0; m < 12; m++) clock.Run(world, world.Calendar.HoursPerMonth);
            return (log.Count(WorldEventKind.RentUnpaid) + log.Count(WorldEventKind.WageUnpaid) + log.Count(WorldEventKind.LoanDefaulted), log.Count(WorldEventKind.Evicted),
                log.Count(WorldEventKind.Starvation), world.AliveNpcIndex.Alive.Sum(n => n.Wallet.Amount));
        }
        var runs = LivingWorld.Tests.Shared.ParallelSeeds.Map(1, 6, seed => (On: Year(seed, true), Off: Year(seed, false)));
        string table = string.Join("; ", runs.Select(r => $"{r.On} x {r.Off}"));
        Assert.True(runs.Sum(r => r.On.Missed) <= runs.Sum(r => r.Off.Missed) * 1.1 + 2, table);
        Assert.True(runs.Sum(r => r.On.Evicted) <= runs.Sum(r => r.Off.Evicted) + 1, table);
        Assert.True(runs.Sum(r => r.On.Hunger) <= runs.Sum(r => r.Off.Hunger), table);
        Assert.True(runs.Sum(r => r.On.Coin) >= runs.Sum(r => r.Off.Coin) * 0.95, table);
    }

    private static void NpcDeath(WorldState world, Log log, Npc dead) =>
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world, log), dead, WorldEventKind.Accident);
}
