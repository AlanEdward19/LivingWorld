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
using LivingWorld.Simulation.Scenarios;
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
            var runs = LivingWorld.Tests.Shared.ParallelSeeds.Map(1, 12, seed => // #189: com o inverno o namoro rende menos casais (14 em 8 sementes), e a cena pede 15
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
        var paid = WorkshopsUnderWay(world);
        for (int h = 0; h < 20 * 24; h++)
        {
            foreach (var n in driven) if (n.IsAlive) n.SetThirst(100, world.CurrentDate.TotalHours); // quem conduz cuida do corpo
            foreach (var n in driven) if (n.IsAlive) n.SetHunger(100, world.CurrentDate.TotalHours);
            clock.Run(world, 1);
            foreach (var n in driven.Where(n => n.IsAlive && n.CurrentAction != ActionType.Travel)) Assert.Equal(at[n.Id.Value], n.CurrentLocation);
        }
        var ids = driven.Select(n => n.Id.Value.ToString()).ToHashSet();
        Assert.DoesNotContain(log.All.Skip(from), e => e.Kind is WorldEventKind.Marriage or WorldEventKind.Emigrated or WorldEventKind.CourtshipStarted
            or WorldEventKind.DayJobTaken or WorldEventKind.AspirationEnded or WorldEventKind.AspirationFormed && ids.Contains(e.Payload.Split('|')[0]));
        AssertNoNewVenture(log.All.Skip(from), ids, paid);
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
        else if (how == "cativo")
        {
            var captor = Living(world).First(n => n.Id != npc.Id && n.Household is not null && n.Household != npc.Household && !world.IsHeld(n.Id));
            var room = CaptiveRoom.CellIn(world, world.FindHousehold(captor.Household!.Value)!); // #1123: num cômodo da casa de quem o levou
            npc.MoveTo(room, now);
            world.Crime!.AddCaptivity(new Captivity { Victim = npc.Id.Value, Offender = captor.Id.Value, Motive = "resgate", StartTick = now, HoldX = room.X, HoldY = room.Y });
        }
        else if (how == "acamado") world.AddInfection(new Infection(npc.Id, 1, now + 2000) { InfectedTick = now, OnsetTick = now, Symptomatic = true, Bedridden = true });
        else world.HouseholdCareBook.EnsureElder(npc.Id.Value, 0).Dependent = true;
    }

    /// <summary>Com festa todo dia, vontade forte e luto, quem está preso, cativo, de cama ou depende de cuidado não trabalha, não vai ao largo, não parte, não abre negócio, não
    /// corteja nem pega diária: a cabeça dele segue viva (o luto pesa, a vontade fica) e o corpo não sai.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData("preso")]
    [InlineData("cativo")]
    [InlineData("acamado")]
    [InlineData("dependente")]
    public void Whoever_cannot_go_out_keeps_a_mind_and_does_not_act_on_it(string how)
    {
        var (world, clock, log) = Load(5, root =>
        {
            FeastEveryDay(root);
            if (how == "acamado") root["Disease"] = JsonSerializer.SerializeToNode(new DiseaseRules(true, [new DiseaseProfile(1, 0, 0, 1, 2400)], int.MaxValue, 0));
            foreach (var type in root[DefaultAspirations.Block]!["Types"]!.AsArray()) { type!["Push"] = 10; type["GiveUpYears"] = 100; }
        });
        clock.Run(world, 35 * 24);
        var square = world.FindCity(Living(world).First().City)!.Location;
        var held = Living(world).Where(n => n.Aspiration?.Id is not null && n.CourtingWith is null && n.Household is not null && n.ExtraNeeds is null).Take(8).ToList();
        Assert.True(held.Count >= 5, $"{held.Count}");
        long heldAt = world.CurrentDate.TotalHours;
        foreach (var n in held)
        {
            if (how is "acamado" or "dependente") n.MoveTo(HomeOf(world, n).Location, world.CurrentDate.TotalHours);
            Hold(world, n, how);
        }
        var where = held.ToDictionary(n => n.Id.Value, n => n.CurrentLocation);
        var wants = held.ToDictionary(n => n.Id.Value, n => n.Aspiration!.Id);
        var (mourner, lost) = held.SelectMany(n => Living(world).Where(k => !held.Contains(k) && (k.Id == n.Spouse || k.Id == n.MotherId || k.Id == n.FatherId || k.MotherId == n.Id || k.FatherId == n.Id)).Select(k => (n, k))).First();
        int griefBefore = Grief(mourner);
        NpcDeath(world, log, lost);
        clock.Run(world, 1);
        int from = log.All.Count;
        var paid = WorkshopsUnderWay(world);
        var bound = held.Where(n => n.IsAlive).ToHashSet();
        int hours = 0;
        for (int h = 0; h < 30 * 24; h++)
        {
            clock.Run(world, 1);
            bound.RemoveWhere(n => !n.IsAlive || !StillHeld(world, n, how)); // o cativo que fugiu e quem sarou voltam à vida deles
            foreach (var n in bound)
            {
                hours++;
                if (h < 12) continue; // a jornada ou a ida em que a coisa o pegou acaba
                Assert.True(n.CurrentAction != ActionType.Work, $"{h}: {n.Id} trabalha");
                if (how is "preso" or "cativo") Assert.Equal(where[n.Id.Value], n.CurrentLocation);
                else Assert.False(n.CurrentLocation == square && HomeOf(world, n).Location != square && (n.CurrentAction is ActionType.Socialize or ActionType.Idle), $"{h}: {n.Id} no largo");
            }
            if (h == 24 && mourner.IsAlive) Assert.True(Grief(mourner) > griefBefore, "o luto não chegou a quem não pôde ir ao velório");
        }
        var ids = bound.Select(n => n.Id.Value.ToString()).ToHashSet();
        Assert.True(hours >= 200, $"{hours} horas de gente presa: a cena não prova nada"); // o cativo foge em dias
        Assert.DoesNotContain(log.All.Skip(from), e => (e.Kind is WorldEventKind.Emigrated or WorldEventKind.CourtshipStarted or WorldEventKind.DayJobTaken) && ids.Contains(e.Payload.Split('|')[0]));
        AssertNoNewVenture(log.All.Skip(from), ids, paid, takesOver: how == "acamado"); // a doença passa: quem está de cama fica com a oficina que já tinha pago
        Assert.DoesNotContain(world.Ground!.Builds, w => w.Kind == LivingWorld.Simulation.Cities.Works.BuildKind.Refit && w.StartTick >= heldAt && ids.Contains(w.Owner.ToString()));
        Assert.All(bound, n => Assert.NotNull(n.Aspiration));
        if (bound.Count > 0) Assert.Contains(bound, n => wants[n.Id.Value] == n.Aspiration!.Id);

        int Grief(Npc n) => n.Psyche?.Memories.Count(m => m.Other == lost.Id.Value && m.Tick >= world.CurrentDate.TotalHours - 48) ?? 0;
    }

    /// <summary>Quem já tinha pago uma oficina que ainda está em obra.</summary>
    private static HashSet<string> WorkshopsUnderWay(WorldState world) =>
        [.. (world.Ground?.Builds ?? []).Where(w => w.Kind == LivingWorld.Simulation.Cities.Works.BuildKind.Workshop).Select(w => w.Owner.ToString())];

    /// <summary>Nenhum deles começa obra, toma empréstimo, é posto na oficina nova nem abre negócio. A oficina paga antes abre no nome do dono quando a obra acaba, e ele segue como está.
    /// O dono é o segundo campo do <c>VentureFounded</c>, quem toma o empréstimo é o quarto do <c>LoanGranted</c> e quem encomenda é o sexto do <c>BuildWorkStarted</c>.</summary>
    private static void AssertNoNewVenture(IEnumerable<WorldEvent> events, HashSet<string> ids, HashSet<string> paid, bool takesOver = false)
    {
        foreach (var e in events)
        {
            int who = e.Kind switch { WorldEventKind.VentureFounded => 1, WorldEventKind.LoanGranted => 3, WorldEventKind.BuildWorkStarted when !OfHouse(e) => 5, WorldEventKind.Hired when e.SourceSystem == LivingWorld.Simulation.Economy.Venture.VentureSystem.SystemName => 0, _ => -1 };
            if (who < 0 || !ids.Contains(e.Payload.Split('|')[who])) continue;
            Assert.True((e.Kind == WorldEventKind.VentureFounded || takesOver && e.Kind == WorldEventKind.Hired) && paid.Contains(e.Payload.Split('|')[who]), $"{e.Tick}: {e.Kind} {e.Payload}");
        }
    }

    /// <summary>Na reforma (#186, #218) o sexto campo é o prédio, e não quem encomenda: dela responde a própria obra.</summary>
    private static bool OfHouse(WorldEvent e) => e.Payload.Split('|')[2] == "reforma";

    private static bool StillHeld(WorldState world, Npc npc, string how) => how switch
    {
        "preso" or "cativo" => world.IsHeld(npc.Id),
        "acamado" => LivingWorld.Simulation.Health.SickBehavior.IsBedridden(world, npc.Id),
        _ => HouseholdCare.IsDependent(world, npc.Id),
    };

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

    // ---------------------------------------------------------------- fé

    /// <summary>A roda de oração e a folga caem no mesmo domingo: quem crê vai à roda e a cidade continua indo à praça; o calendário não apaga um nem outro.</summary>
    [Theory]
    [Trait("Speed", "Slow")]
    [InlineData(275)]
    [InlineData(11)]
    public void The_prayer_circle_and_the_day_of_rest_share_the_same_day(int seed)
    {
        long After(bool calendar)
        {
            var run = Cities.Playtest13Tests.Couple(body: false, seed: (ulong)seed, edit: root =>
            {
                root.AsObject().Remove("RoutineSlots"); // o sandbox entregue não tem o ritmo de cada um; quem o declara tem os dois
                root["Rhythm"] = JsonSerializer.SerializeToNode(calendar ? ScenarioRunner.OfTheYear(ScenarioRunner.DefaultLivingRhythm) : ScenarioRunner.DefaultLivingRhythm);
            });
            Cities.Playtest13Tests.Live(run, 35);
            Assert.All(run.World.Npcs, n => Assert.True(n.IsAlive));
            Assert.True(run.World.Faith!.Tally.GetValueOrDefault("pray") > 0);
            return run.World.Faith!.Tally.GetValueOrDefault("service");
        }
        long with = After(true), without = After(false);
        Assert.True(with >= 2 && with >= without / 2, $"à roda: {with} com a folga, {without} sem");
    }

    // ---------------------------------------------------------------- o corpo no chão

    /// <summary>Quem morre fica no chão até alguém levá-lo; o velório é no dia seguinte, em casa. Quem buscou o corpo segue chamado e vai, e o convite não o segura no lugar enquanto o corpo espera.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void The_body_is_taken_before_the_wake_and_who_took_it_still_goes()
    {
        var (world, clock, log) = Load();
        clock.Run(world, 8 * 24 + 14);
        const int Minute = 60_000;
        Assert.True(new PlayerService(log).SetTickDelta(world, "admin", Minute).IsSuccess);
        Assert.True(world.FineTime);
        for (int m = 0; m < 5; m++) clock.Tick(world, Minute);
        var dead = Living(world).First(n => n.AgeYears(world.CurrentDate) >= 40 && n.Household is not null && HomeOf(world, n).Members.Count >= 3 && n.CurrentAction != ActionType.Travel);
        NpcDeath(world, log, dead);
        Assert.Single(world.LyingDead!);
        var guests = Living(world).Where(n => n.Invitation is { Kind: CustomKind.Funeral }).ToList();
        long from = guests[0].Invitation!.FromTick, to = guests[0].Invitation!.ToTick;
        long? taker = null;
        long takenAt = 0;
        var came = new HashSet<long>();
        while (world.CurrentDate.TotalHours < to)
        {
            clock.Tick(world, Minute);
            if (taker is null && log.All.FirstOrDefault(e => e.Kind == WorldEventKind.BodyTaken) is { } taken) (taker, takenAt) = (long.Parse(taken.Payload.Split('|')[1]), world.CurrentDate.TotalHours);
            if (world.CurrentDate.TotalHours >= from)
                foreach (var g in guests) if (g.CurrentLocation == new Domain.Geography.CellCoord(g.Invitation?.X ?? -1, g.Invitation?.Y ?? -1)) came.Add(g.Id.Value);
        }
        Assert.Null(world.LyingDead);
        Assert.True(taker is not null && takenAt < from, $"levado por {taker} em {takenAt}, velório em {from}");
        Assert.True(came.Count >= guests.Count / 2, $"{came.Count} de {guests.Count} foram");
        if (guests.Any(g => g.Id.Value == taker)) Assert.Contains(taker!.Value, came);
    }

    private static void NpcDeath(WorldState world, Log log, Npc dead) =>
        LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(world, Ctx(world, log), dead, WorldEventKind.Accident);
}
