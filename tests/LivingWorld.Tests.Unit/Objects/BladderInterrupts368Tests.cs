using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Objects;

/// <summary>#368 (achado na #358): a bexiga cheia não interrompia a TV a dois, a visita nem a estadia fora de casa, e caía abaixo de 12 acordada (4 de 40 sementes × 14 dias). Agora a linha de
/// interromper da bexiga é a da vontade que aperta (<c>interrupt.below.bladder</c> 25, o <c>urgentBelow</c> dela), quem está fora usa o banheiro do lugar (<c>interrupt.away</c>: na casa visitada, o vaso dela;
/// fora do mapa, o efeito do mesmo uso), a interrupção tenta cada necessidade que cruzou a linha (a sede que a pia não atende não prende a bexiga) e a diarreia apressa a bexiga aos poucos (a taxa, não o bloco da hora).
/// A mesma regra para o NPC e para o corpo do jogador com livre-arbítrio; o controle é a bexiga acima da linha, que não interrompe nada.</summary>
public class BladderInterrupts368Tests
{
    private const int Step = 500;

    private static TickContext Ctx(WorldState world) => new(world, world.Rng, world.Scheduler, new AllEvents());

    private static (WorldState World, WorldClock Clock, PlayerService Service) Load(ulong seed, int startHour = 7)
    {
        var root = SandboxFixtures.Parse();
        root["Seed"] = seed;
        root["StartHour"] = startHour;
        var result = ScenarioLoaderV2.LoadWorld(root.ToJsonString());
        Assert.True(result.IsSuccess, result.Error);
        var (world, clock) = result.Value;
        world.UsePlayers(null);
        world.ClearOpeningPass();
        return (world, clock, new PlayerService(new AllEvents()));
    }

    private static Npc Who(WorldState world, string name) => world.Npcs.Single(n => n.Name == name);

    private static long Now(WorldState world) => world.CurrentDate.TotalMilliseconds;

    private static double Bladder(WorldState world, Npc npc) => HomeLife.Value(world, npc, "bladder", Now(world))!.Value;

    private static void SetBladder(WorldState world, Npc npc, double level) => HomeLife.Add(world, npc, "bladder", level - Bladder(world, npc), Now(world));

    private static void RunUntil(WorldState world, WorldClock clock, Func<bool> done, long maxMs)
    {
        long until = Now(world) + maxMs;
        while (!done() && Now(world) < until) clock.Tick(world, Step);
    }

    private static void Player(WorldState world, Npc npc) => Assert.True(PlayerCommands.Incarnate(world, Ctx(world), npc.Id, "alan").IsSuccess);

    /// <summary>A TV a dois (Marcos e Helena, semente 11, 20 h): Marcos com a bexiga abaixo da linha de interromper larga o sofá e vai ao vaso; acima dela, segue vendo.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_couches_tv_together_yields_to_the_bladder_below_the_interrupt_line_and_not_above(bool player)
    {
        foreach (var (level, interrupts) in new[] { (20.0, true), (30.0, false) })
        {
            var (world, _, _) = Load(11, 20);
            var marcos = Who(world, "Marcos");
            var helena = Who(world, "Helena");
            if (player) Player(world, marcos);
            ObjectUsage.Stop(world, Ctx(world), marcos);
            ObjectUsage.Stop(world, Ctx(world), helena);
            var joint = SocialInteractions.Continue(world, Ctx(world), helena, marcos, "tv-together");
            Assert.True(joint.IsSuccess, joint.Error);
            Assert.Equal("together-right", marcos.BodyTask?.Use);
            SetBladder(world, marcos, level);

            Assert.Equal(interrupts, CriticalNeeds.InterruptLong(world, Ctx(world), marcos, Now(world)));
            Assert.Equal(interrupts ? "toilet" : "together-right", marcos.BodyTask?.Use);
        }
    }

    /// <summary>A visita (Dona Lúcia na casa de Marina, recebida): com a bexiga abaixo da linha ela pede licença, larga a conversa e usa o vaso da casa visitada; acima, segue conversando.
    /// Antes ela seguia presa na conversa e voltava para casa com a bexiga a 12.</summary>
    [Fact]
    public void A_visitor_inside_excuses_herself_and_uses_the_toilet_of_the_house_she_visits()
    {
        foreach (var (level, interrupts) in new[] { (20.0, true), (30.0, false) })
        {
            var (world, clock, service) = Load(272);
            var marina = Who(world, "Marina");
            var lucia = Who(world, "Dona Lúcia");
            while (Now(world) / WorldMillis.PerHour % 24 != 11) clock.Tick(world, 1000);
            Assert.True(service.SetTickDelta(world, "alan", Step).IsSuccess);
            Assert.True(service.Incarnate(world, marina.Id, "alan", PossessionMode.Full).IsSuccess);
            for (int i = 0; i < 6000 && Visits.Of(world, lucia.Id.Value) is null; i++)
            {
                lucia.SetSocial(45, world.CurrentDate.TotalHours);
                var own = world.FindHousehold(lucia.Household!.Value)!;
                if (lucia.CurrentLocation != own.Location) lucia.MoveTo(own.Location, 0);
                clock.Tick(world, Step);
                Visits.TryDecide(world, Ctx(world), lucia);
            }

            RunUntil(world, clock, () => Visits.Of(world, lucia.Id.Value) is { Stage: "ring" }, 180_000);
            Assert.True(service.Interact(world, "alan", "visit", lucia.Id.Value, "receive").IsSuccess);
            long house = world.FindHousehold(marina.Household!.Value)!.Dwelling!.Value.Value;
            Assert.True(SocialInteractions.Active(lucia));
            SetBladder(world, lucia, level);

            Assert.Equal(interrupts, CriticalNeeds.InterruptLong(world, Ctx(world), lucia, Now(world)));
            if (interrupts)
            {
                Assert.Equal((ObjectUsage.Action, "toilet", house), (lucia.BodyTask?.Action, lucia.BodyTask?.Use, lucia.BodyTask?.Building));
                Assert.Equal("inside", Visits.Of(world, lucia.Id.Value)?.Stage); // segue na visita
                RunUntil(world, clock, () => lucia.BodyTask is not { Action: ObjectUsage.Action }, 600_000);
                Assert.True(Bladder(world, lucia) > 80, $"bexiga {Bladder(world, lucia):F1}");
            }
            else Assert.True(SocialInteractions.Active(lucia));
        }
    }

    /// <summary>Fora do mapa (Rafael na loja de roupa): abaixo da linha ele usa o banheiro do lugar (o efeito do vaso do catálogo); acima, nada muda. O jogador com livre-arbítrio e o NPC pelo mesmo caminho.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Who_is_out_of_the_map_uses_the_toilet_of_the_place_when_the_bladder_crosses_the_line(bool player)
    {
        foreach (var (level, interrupts) in new[] { (20.0, true), (30.0, false) })
        {
            var (world, _, _) = Load(11, 10);
            var rafael = Who(world, "Rafael");
            if (player) Player(world, rafael);
            long now = Now(world);
            rafael.SetWardrobe(rafael.Wardrobe! with { Trip = new ClothesTrip(1, now, now + 2 * WorldMillis.PerHour, true) });
            Assert.True(CareerWork.IsAway(world, rafael));
            SetBladder(world, rafael, level);

            Assert.Equal(interrupts, CriticalNeeds.InterruptLong(world, Ctx(world), rafael, now));
            Assert.Equal(interrupts ? 95.0 : 30.0, Bladder(world, rafael), 1);
            Assert.True(CareerWork.IsAway(world, rafael)); // a ida segue: só passou no banheiro de lá
            if (interrupts) Assert.True(CriticalNeeds.InterruptWakeMs(world, rafael, now) > now + WorldMillis.PerHour); // a próxima olhada é a próxima vontade, não a cada minuto
        }
    }

    /// <summary>A interrupção tenta cada necessidade que cruzou a linha: Rafael na louça com a fome mais abaixo da linha dela do que a bexiga, mas a náusea da intoxicação recusa a comida: vai ao vaso.
    /// Antes só a pior contava: a louça recomeçava a cada olhada e a bexiga descia a 4 (semente 15, a diarreia). Controle: sem a bexiga abaixo da linha, a fome que nada atende não interrompe a louça.</summary>
    [Fact]
    public void A_need_nothing_serves_does_not_hold_the_bladder_behind_it()
    {
        foreach (var (level, interrupts) in new[] { (22.0, true), (30.0, false) })
        {
            var (world, _, _) = Load(11, 10);
            var rafael = Who(world, "Rafael");
            var home = HomeLife.HomeOf(world, rafael)!;
            long now = Now(world);
            Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", now - 120 * 60_000L)); // a náusea no pico recusa a comida
            int sink = HomeFurniture.Of(home, world.ObjectCatalog!).ToList().FindIndex(p => world.ObjectCatalog!.Find(p.Id)?.Uses?.Any(u => u.Id == "dishes") == true);
            Assert.True(ObjectUsage.Begin(world, Ctx(world), rafael, home.Id.Value, sink, "dishes").IsSuccess);
            HomeLife.Add(world, rafael, "hunger", 2 - HomeLife.Value(world, rafael, "hunger", now)!.Value, now); // a fome a 2, abaixo da linha de 10: falta 8
            SetBladder(world, rafael, level); // a bexiga a 22, abaixo de 25: falta 3

            Assert.Equal(interrupts, CriticalNeeds.InterruptLong(world, Ctx(world), rafael, Now(world)));
            Assert.Equal(interrupts ? "toilet" : "dishes", rafael.BodyTask?.Use);
        }
    }

    /// <summary>A diarreia apressa a bexiga aos poucos: a taxa sobe com o dreno do dado (30/h vezes a intensidade) e a passada da hora não tira o bloco de uma vez. Controle: sem o episódio, a taxa é a da água.</summary>
    [Fact]
    public void Diarrhea_speeds_the_bladder_up_as_a_rate_instead_of_a_block_on_the_hour()
    {
        var (world, _, _) = Load(11, 10);
        var rafael = Who(world, "Rafael");
        var helena = Who(world, "Helena");
        long now = Now(world);
        SetBladder(world, rafael, 80);
        SetBladder(world, helena, 80);
        HomeLife.Kidney(world, helena, now);
        double calm = helena.ExtraNeeds!["bladder"].DecayRatePerHour;
        Assert.True(BodySymptoms.Start(world, rafael, "food-poisoning", now - 120 * 60_000L)); // já no pico
        double diarrhea = BodySymptoms.Intensity(world, rafael, "diarrhea", now);
        Assert.True(diarrhea > 50, $"diarreia {diarrhea}");

        double before = Bladder(world, rafael);
        BodySymptoms.Hourly(world, Ctx(world), rafael, now);

        Assert.Equal(before, Bladder(world, rafael), 6); // nada de bloco de 20 pontos na virada da hora
        Assert.True(rafael.ExtraNeeds!["bladder"].DecayRatePerHour > calm + 0.25 * diarrhea, $"taxa {rafael.ExtraNeeds["bladder"].DecayRatePerHour:F1} contra {calm:F1} sem diarreia");
    }
}
