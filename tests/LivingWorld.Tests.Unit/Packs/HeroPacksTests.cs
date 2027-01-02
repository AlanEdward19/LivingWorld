using LivingWorld.Api.Periods;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Extraordinary.Realtime;
using LivingWorld.Simulation.Extraordinary.Study;
using LivingWorld.Simulation.Extraordinary.Systems;
using LivingWorld.Simulation.Objects;
using LivingWorld.Simulation.Packs;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;
using LivingWorld.Tests.Shared.Cities;
using LivingWorld.Tests.Unit.Cities;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Packs;

/// <summary>#694: os quatro mundos de teste são só dado. Cada um carrega sobre os cenários do jogo, entrega o poder a um morador, e cada poder e
/// cada forma age pela regra do motor.</summary>
public class HeroPacksTests
{
    private const int Fine = 50;

    private static readonly string[] Ids = ["brasa-interior", "doze-vidas", "fio-e-telhado", "filho-do-poente", "noite-do-raio", "noite-de-goteira"];

    public static TheoryData<string> Packs => new(Ids);

    /// <summary>O período próprio de cada pacote (<c>scenarios/periods</c>): o mapa, os lugares e a gente pensados para ele.</summary>
    public static TheoryData<string, string> Worlds => new()
    {
        { "vale-da-brasa", "brasa-interior" }, { "bairro-das-horas", "doze-vidas" }, { "altos-do-varal", "fio-e-telhado" }, { "campina-do-poente", "filho-do-poente" },
    };

    /// <summary>O período como arquivo, sem a lista de pacotes que ele já traz ligada: aqui o pacote entra pela mão do teste.</summary>
    private static string Period(string id) => PackFixtures.Edit(PackFixtures.Read("periods", $"{id}.json"), root => root.Remove(PeriodPacks.Key));

    internal static WorldPack Read(string id)
    {
        var pack = WorldPack.Parse(PackFixtures.Read("packs", id, "pack.json"));
        Assert.True(pack.IsSuccess, pack.Error);
        return pack.Value!;
    }

    /// <summary>#1361: a pessoa que o cartão apresenta é a de menor id: ela já corre muito no primeiro instante, sem acelerar o tempo nem comando.</summary>
    [Fact]
    public void The_runner_world_opens_with_the_first_person_already_able_to_run()
    {
        var world = PackFixtures.World(Period("campina-do-poente"), Read("filho-do-poente")).World;
        var first = world.Npcs.MinBy(n => n.Id.Value)!;

        Assert.True(PowerMobility.SprintOf(world, first) is { Mps: >= 20 }, first.Name);
        Assert.Equal("risca-do-poente", TrailMechanic.Of(world, first));

        // e já tem braço para o avião da ponte aérea daquele mundo
        var plane = world.EmergencyRules!.Flights!.Single(f => f.Id == "ponte-aerea");
        Assert.True(CarLift.MostKg(world, first) >= plane.MassKg * 0.15, $"ergue {CarLift.MostKg(world, first):0} kg, o avião pesa {plane.MassKg}");
    }

    private static HashSet<string> PowersOf(WorldPack pack) => pack.Blocks["Extraordinary"]!["Descriptors"]!.AsArray().Select(d => d!["Id"]!.GetValue<string>()).ToHashSet();

    /// <summary>A cena de um pacote: a vila do menu depois de <paramref name="hours"/> horas, quem recebeu o objeto e um estranho ao lado, em chão aberto.</summary>
    private sealed class Scene
    {
        public WorldState World { get; }
        public WorldClock Clock { get; }
        public AllEvents Sink { get; } = new();
        public TickContext Ctx { get; }
        public Npc Hero { get; }
        public Npc Other { get; }
        public CellCoord Start { get; }

        public Scene(string id, int hours = 5) : this(Read(id), hours) { }

        public Scene(WorldPack pack, int hours = 5, string? scenario = null)
        {
            var (world, clock) = PackFixtures.World(scenario ?? DefaultPeriodSeeder.PayloadFor("vila-pequena"), pack);
            World = world;
            world.UsePlayers(NoPace);
            Clock = new WorldClock(clock.Systems, clock.MaxIterationsPerTick, Sink);
            Clock.Run(world, hours);
            Ctx = new TickContext(world, world.Rng, world.Scheduler, Sink);
            Hero = world.FindNpc(new NpcId(Assert.Single(world.PowerOrigins!.Artifacts.Where(a => a.BearerId >= 0).Select(a => a.BearerId).Distinct())))!;
            Other = world.Npcs.First(n => n.IsAlive && n.City == Hero.City && n.Household != Hero.Household && n.AgeYears(world.CurrentDate) >= 18
                && world.CarrierOf(n.Id) is null);
            Start = OpenRun(world, Hero, 7);
        }

        public ExtraordinaryCarrierState State => World.CarrierOf(Hero.Id)!;

        /// <summary>De volta ao começo: os dois inteiros, frente a frente a <paramref name="apart"/> células, reserva cheia, sem recarga e sabendo toda forma.</summary>
        public void Reset(int apart, string? form = null)
        {
            Place(World, Hero, Start);
            Place(World, Other, new CellCoord(Start.X + apart, Start.Y));
            Hero.SetHealth(100);
            Other.SetHealth(100);
            Hero.SetCombat(null);
            Other.SetCombat(null);
            World.UpsertExtraordinaryCarrier(State with
            {
                Runtime = new PowerRuntime
                {
                    EnergyMilli = 100_000_000,
                    EnergyAtMs = World.CurrentDate.TotalMilliseconds,
                    LearnedForms = PowerForms.All(World, State).Select(f => f.Form.Id).Order(StringComparer.Ordinal).ToList(),
                },
            });
            if (form is null) return;
            var worn = PowerCommands.Form(World, Ctx, Hero, form);
            Assert.True(worn.IsSuccess, worn.Error);
        }

        public void Fast(int ms)
        {
            if (World.TickDeltaMs != Fine) Assert.True(new PlayerService(Sink).SetTickDelta(World, "admin", Fine).IsSuccess);
            for (int i = 0; i < ms / Fine; i++) Clock.Tick(World, Fine);
        }
    }

    [Theory]
    [MemberData(nameof(Packs))]
    public void It_loads_over_every_world_of_the_menu(string id)
    {
        var pack = Read(id);
        foreach (string scenario in (string[])[PackFixtures.Village, PackFixtures.Sandbox, .. DefaultPeriodSeeder.PresetIds.Select(DefaultPeriodSeeder.PayloadFor)])
        {
            var (world, _) = PackFixtures.World(scenario, pack);
            int own = PackFixtures.World(scenario).World.Extraordinary.Descriptors.Count; // o cenário já pode ter os dele, também pelo catálogo do período (#305, #697)
            Assert.Equal(own + PowersOf(pack).Count, world.Extraordinary.Descriptors.Count);
        }
    }

    /// <summary>O período pede o pacote dele e o cartão cabe na tela, cada família tem a casa dela, há vaga para todo adulto, o largo está livre, nenhum prédio fica na
    /// água ou de porta presa, e o poder vai para a primeira pessoa (a que o cartão apresenta), longe do que o enfraquece.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Its_own_period_is_ready_to_play(string period, string id)
    {
        string text = Period(period);
        var card = PeriodCards.From(period, "", text);
        Assert.NotEmpty(card.Name);
        Assert.False(card.QuickStart); // cada um tomaria uma linha do título: estes ficam em Novo mundo
        Assert.Equal(period == "campina-do-poente" ? [id, "noite-do-raio", "noite-de-goteira"] : [id], PeriodPacks.Split(PackFixtures.Read("periods", $"{period}.json")).Value!.Ids);
        Assert.InRange(card.Description.Length, 1, 300);
        bool big = period == "campina-do-poente"; // #1369, #1505, #1504: este mundo tem seis cidades e a parada da estrada, toda a gente delas declarada
        Assert.InRange(card.InitialPopulation, 60, big ? 330 : 80);
        var scene = new Scene(Read(id), hours: 2, scenario: text);
        var world = scene.World;
        Assert.Equal(0, scene.Hero.Id.Value); // `player:0` dos passos de cena
        Assert.Null(scene.State.Runtime?.WeakenedBy);
        var families = world.Households.Where(h => !h.IsEmpty).ToList();
        int homes = world.Buildings.Count(b => b.BuildingTypeId == LivingWorld.Simulation.Population.PopulationSeeder.InitialHouseBuildingTypeId);
        int toLet = System.Text.Json.Nodes.JsonNode.Parse(text)!["Rentals"]?.AsArray().Count ?? 0; // #1366: as casas vazias que o mundo oferece para alugar
        Assert.Equal(families.Count, families.Select(h => h.Dwelling).Distinct().Count());
        Assert.True(families.Count + toLet == homes, $"{homes} casas para {families.Count} famílias e {toLet} para alugar: " // ninguém divide a casa por falta de lote
            + string.Join("; ", world.Buildings.Select(b => $"{b.Id.Value} tipo {b.BuildingTypeId} em {b.Position}")));
        var staffed = world.Workplaces.Where(w => w.MaxVacancies > 0).ToList();
        Assert.Equal(big ? 64 : 5, staffed.Count); // os quatro ofícios do bairro e o quartel dos bombeiros (#748); no mundo do Elias, cada cidade tem o seu, mais os cinco lugares da #1426 os sete de Pedra-Chave (#1505) e os 27 de Goteira e Blefaven (#1504)
        Assert.Equal(big ? 5 : 1, staffed.Count(w => w.LocationType.Id == world.FireRules!.Brigade!.Station));
        Assert.All(staffed, w => Assert.NotNull(w.Building));
        int grown = world.AliveNpcIndex.Alive.Count(n => n.AgeYears(world.CurrentDate) is >= 18 and <= 64);
        Assert.True(staffed.Sum(w => w.MaxVacancies) >= grown, $"{staffed.Sum(w => w.MaxVacancies)} vagas para {grown} adultos"); // há trabalho para todos
        var square = world.ActiveCities().First().Location; // o largo de 11 × 11 células fica livre: nenhum prédio dentro dele
        Assert.Equal(5, world.CityRules.EffectiveLayout().SquareRadiusOn(world.Map.Width, world.Map.Height));
        Assert.All(world.Buildings, b => Assert.DoesNotContain(BuildingFootprintGenerator.Generate(b), c =>
            Math.Max(Math.Abs(b.Position!.Value.X + c.Cell.X - square.X), Math.Abs(b.Position.Value.Y + c.Cell.Y - square.Y)) <= 5));
        var layout = CityLayoutStats.Measure(world); // prédio em cima de prédio, na água ou com a porta presa
        Assert.True(layout is { Overlapping: 0, OnWater: 0, DoorsBlocked: 0 }, layout.Line(period));
        string steps = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "scripts", "hero-packs-steps.sh")); // a cena acha o mercado pelo nome dele, não pelo número
        string market = System.Text.RegularExpressions.Regex.Match(steps, $"{period}\\) market=\"([^\"]+)\"").Groups[1].Value;
        var descriptors = System.Text.Json.Nodes.JsonNode.Parse(text)!["Descriptors"]!;
        Assert.Equal(market, (string)Assert.Single(descriptors["LocationType"]!.AsArray(), n => ((string)n!["Name"]!).Contains(market, StringComparison.OrdinalIgnoreCase))!["Name"]!);
        Assert.Equal(5, (int)Assert.Single(descriptors["LocationType"]!.AsArray(), n => (string)n!["Name"]! == market)!["Id"]!);
        Assert.Contains(world.Npcs, n => n.AgeYears(world.CurrentDate) < 16);
    }

    /// <summary>#210: o dado do mundo diz que dano de calor acende. O feixe de um herói na parede de uma casa de madeira a põe em chamas, com o autor
    /// anotado; o golpe de impacto do mesmo mundo na mesma parede só a danifica. Nenhum poder é citado pelo nome no motor.</summary>
    [Theory]
    [MemberData(nameof(Worlds))]
    public void Heat_sets_a_wooden_house_on_fire_and_a_blow_does_not(string period, string id)
    {
        var seen = new HashSet<bool>();
        foreach (bool hot in new[] { true, false })
        {
            var scene = new Scene(Read(id), hours: 2, scenario: Period(period));
            var world = scene.World;
            var shots = world.Extraordinary.Descriptors.Where(d => d.Mode == "Active" && d.Effects.Any(e => e.Split(':') is ["combat.beam" or "combat.projectile" or "combat.burst", var type, ..]
                && type == "calor" == hot)).ToList();
            if (shots.Count == 0) continue;
            Building? house = null;
            var why = new List<string>();
            foreach (var home in world.Buildings.Where(b => b.Position is not null && b.BuildingTypeId % 2 != 0 && PlayerGround.DoorOf(b) is not null
                && world.Households.Any(h => h.Dwelling == b.Id && h.Id != scene.Hero.Household)).ToList())
            {
                var (door, step) = PlayerGround.DoorOf(home)!.Value;
                scene.Reset(3);
                Place(world, scene.Hero, new CellCoord(step.X + (step.X - door.X), step.Y + (step.Y - door.Y)));
                // um pedaço de parede ao lado da porta, na mesma face
                var wall = ((int[])[1, -1, 2, -2]).Select(k => new CellCoord(door.X + k * (step.Y - door.Y), door.Y + k * (step.X - door.X))).First(c => BuildingGroundIndex.Covering(world, c) == home);
                foreach (var shot in shots)
                    foreach (string? form in (string?[])[null, .. PowerForms.All(world, scene.State).Select(f => f.Form.Id)])
                    {
                        if (home.DamagePm > 0 || form is not null && !PowerCommands.Form(world, scene.Ctx, scene.Hero, form).IsSuccess) continue;
                        var used = PowerCommands.Use(world, scene.Ctx, scene.Hero, shot.Id, null, wall);
                        why.Add($"{shot.Id} em {form}: {used.Error ?? used.Value!.Reason}");
                        if (used is { IsSuccess: true, Value.Applied: true }) scene.Fast((int)(shot.Cast!.WindupMs + 1500));
                    }
                if (home.DamagePm == 0) continue; // havia alguém na frente
                house = home;
                break;
            }

            Assert.True(house is not null || !hot, $"nada pegou na parede: {string.Join("; ", why)}");
            if (house is null) continue; // o golpe é de outro objeto do mundo, que ele não carrega
            seen.Add(hot);
            Assert.Equal(hot, world.Fire!.Burning);
            if (!hot) continue;
            // o tiro de antes, que não pegou na parede mirada, pode ter acendido a casa que estava na frente: também é dele
            Assert.All(world.Fire!.Active, f => Assert.Equal(("poder", scene.Hero.Id.Value), (f.Cause, f.Author ?? -1)));
            var fire = Assert.Single(world.Fire!.Active, f => f.Kind == LivingWorld.Simulation.Fire.FireTarget.Building && f.Target == house.Id.Value);
            Assert.True(fire.HeatPm > 100, $"{fire.HeatPm}");
        }

        Assert.NotEmpty(seen);
    }

    /// <summary>O bairro dos sobrados serve ao fio: da rua, o balanço sai em mais de um lugar, sem parede que se escale.</summary>
    [Fact]
    public void The_tall_houses_hold_the_thread()
    {
        var scene = new Scene(Read("fio-e-telhado"), scenario: Period("altos-do-varal"));
        var world = scene.World;
        scene.Reset(3);
        int swings = 0;
        foreach (var building in world.Buildings.Where(b => b.Position is not null))
        {
            var from = PlayerGround.DoorOf(building)!.Value.Doorstep;
            foreach (int dx in (int[])[-6, 6])
            {
                Place(world, scene.Hero, from);
                var state = scene.State;
                world.UpsertExtraordinaryCarrier(state with { Runtime = null });
                if (PowerCommands.Use(world, scene.Ctx, scene.Hero, "balanco-no-fio", null, new CellCoord(from.X + dx, from.Y)) is { IsSuccess: true, Value.Applied: true }) swings++;
            }
        }
        Assert.True(swings >= 6, $"só {swings} balanços saem das portas");
    }

    /// <summary>1º aceite: o pacote é só dado (um arquivo) e nada do código do motor, da API ou do cliente conhece um poder, forma ou pacote destes.</summary>
    [Fact]
    public void No_code_knows_any_of_these_packs()
    {
        string root = SandboxFixtures.RepoRoot();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in Ids)
        {
            Assert.Equal(["pack.json"], Directory.GetFileSystemEntries(Path.Combine(root, "scenarios", "packs", id)).Select(Path.GetFileName));
            var descriptors = Read(id).Blocks["Extraordinary"]!["Descriptors"]!.AsArray();
            names.Add(id);
            foreach (var power in descriptors)
            {
                names.Add((string)power!["Id"]!);
                foreach (var form in power["Forms"]?.AsArray() ?? []) names.Add((string)form!["Id"]!);
            }
        }
        var spelled = names.Where(n => n.Contains('-')).ToList();
        Assert.True(spelled.Count > 40);
        var sources = Directory.EnumerateFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Concat(Directory.EnumerateFiles(Path.Combine(root, "client", "godot", "Scenes"), "*.gd", SearchOption.AllDirectories))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"));
        foreach (string file in sources)
        {
            string text = File.ReadAllText(file);
            Assert.All(spelled, name => Assert.False(text.Contains(name, StringComparison.Ordinal), $"{file} cita '{name}'"));
        }
    }

    /// <summary>O que o motor manda o cliente mostrar existe no pacote: efeito do uso, efeito da troca e a aparência de cada forma, do mesmo tamanho.</summary>
    [Theory]
    [MemberData(nameof(Packs))]
    public void Every_power_and_form_has_its_look(string id)
    {
        var world = PackFixtures.World(PackFixtures.Village, Read(id)).World;
        var looks = world.Presentation!;
        var effects = looks.Effects.Select(e => e.Id).ToHashSet();
        var used = new HashSet<string>(looks.Forms.Select(f => f.AuraId).OfType<string>());
        foreach (var power in world.Extraordinary.Descriptors)
        {
            if (power.Mode == "Active") Assert.NotNull(power.Cast?.EffectId);
            if (power.Cast?.EffectId is { } cast) { Assert.Contains(cast, effects); used.Add(cast); }
            foreach (var form in power.Forms ?? [])
            {
                Assert.Contains(form.EffectId!, effects);
                used.Add(form.EffectId!);
                Assert.Equal(form.Scale, Assert.Single(looks.Forms, f => f.Id == form.Id).Scale);
            }
        }
        foreach (var rule in world.Extraordinary.CulturalResponses) Assert.Contains(world.Extraordinary.Descriptors, d => d.Manifestations.Contains(rule.Manifestation));
        Assert.Empty(effects.Except(used)); // nenhum efeito sobra sem uso
    }

    /// <summary>O jogador ganha o poder: um morador da casa mais antiga, na primeira hora cheia do mundo.</summary>
    [Theory]
    [MemberData(nameof(Packs))]
    public void The_first_house_gets_the_power_in_the_first_hours(string id)
    {
        var scene = new Scene(id, hours: 2);
        var oldest = scene.World.Households.Where(h => !h.IsEmpty).OrderBy(h => h.Id.Value).First();
        Assert.Equal(oldest.Id, scene.Hero.Household);
        var worn = scene.World.PowerOrigins!.Artifacts.Where(a => a.BearerId >= 0).Select(a => a.ArtifactId).ToHashSet();
        Assert.Equal(scene.World.Extraordinary.Origins!.Artifacts.Where(a => worn.Contains(a.Id)).SelectMany(a => a.Powers).Distinct().Order(StringComparer.Ordinal), scene.State.PowerIds);
        Assert.True(scene.State.IsManifested);
        Assert.Null(scene.State.Runtime?.WeakenedBy);
    }

    /// <summary>Cada poder de cada pacote, usado pela entrada do jogo, muda o mundo como o efeito dele diz.</summary>
    [Theory]
    [MemberData(nameof(Packs))]
    public void Every_power_acts_through_the_engine(string id)
    {
        var scene = new Scene(id);
        var world = scene.World;
        // conduzido, como no jogo: sozinho ele pode resolver viajar no meio do voo e parar em cima de um prédio, de onde não se desce
        Assert.True(new PlayerService(scene.Sink).Incarnate(world, scene.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        var own = PowersOf(Read(id));
        foreach (var power in world.Extraordinary.Descriptors.Where(d => own.Contains(d.Id)))
        {
            string? form = PowerForms.All(world, scene.State).Select(f => f.Form).FirstOrDefault(f => f.Powers.Contains(power.Id))?.Id;
            if (form is null && !scene.State.PowerIds.Contains(power.Id)) // de outra origem (linhagem, exposição): aqui emprestado a quem se testa
                Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, scene.Ctx, scene.Hero.Id, power.Id).IsSuccess);
            foreach (string effect in power.Effects)
            {
                if (power.Mode == "Passive") { scene.Reset(3); Lasting(scene, effect); }
                else Use(scene, power, form, effect);
            }
        }
    }

    /// <summary>Cada forma se assume pela entrada do jogo, muda o corpo como o dado diz e, se tem prazo, acaba sozinha.</summary>
    [Theory]
    [MemberData(nameof(Packs))]
    public void Every_form_changes_the_body(string id)
    {
        var scene = new Scene(id);
        var world = scene.World;
        foreach (var power in world.Extraordinary.Descriptors.Where(d => d.Forms is not null))
        {
            if (!scene.State.PowerIds.Contains(power.Id)) Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, scene.Ctx, scene.Hero.Id, power.Id).IsSuccess);
            foreach (var form in power.Forms!)
            {
                scene.Reset(3, form.Id);
                Assert.Equal(form.Id, scene.State.Runtime!.FormId);
                Assert.Equal(form.Scale, scene.State.Appearance!.ScaleMultiplier, 6);
                foreach (string effect in form.Effects) Lasting(scene, effect);
                Assert.All(form.Powers, given => Assert.True(PowerEffects.Has(world, scene.State, given)));
                if (form.DurationMs > 0) Assert.InRange(scene.State.Runtime!.FormUntilMs, 1, world.CurrentDate.TotalMilliseconds + form.DurationMs);
                Assert.True(PowerCommands.Form(world, scene.Ctx, scene.Hero, null).IsSuccess);
                Assert.Equal(1, scene.State.Appearance!.ScaleMultiplier, 6);
            }
        }
    }

    /// <summary>#1361: quanto dura a corrida de quem joga, a toda, saciado, em chão firme, até o fôlego faltar: medida no relógio da tela (o do mundo sobre a escala).</summary>
    [Theory]
    [InlineData("filho-do-poente", "campina-do-poente", null, true, 12, 20)]
    [InlineData("filho-do-poente", "campina-do-poente", null, false, 12, 20)] // a energia dos outros poderes não entra na conta
    [InlineData("doze-vidas", "bairro-das-horas", "vento-fino", true, 45, 90)]
    public void The_run_lasts_as_long_as_the_pack_says(string id, string period, string? form, bool charged, double least, double most)
    {
        var scene = Runner(id, period);
        var world = scene.World;
        double Lasts(int mastery)
        {
            scene.Reset(3, form);
            world.UpsertExtraordinaryCarrier(scene.State with { Runtime = scene.State.Runtime! with { MasteryMilli = mastery * 1000 } });
            if (!charged) PowerEnergy.Add(world, null, scene.Hero, -100_000);
            var hero = scene.Hero;
            long now = world.CurrentDate.TotalMilliseconds;
            Rest(scene);
            double Runs() // a toda, já passada a arrancada
            {
                var pose = PlayerWalk.FineOf(world, hero, now) with { HeadingX = 1000, HeadingY = 0, Run = true, AtMs = now, Cmps = null };
                hero.SetFine(pose);
                hero.SetFine(pose with { Cmps = (int)Math.Round((PowerMobility.SprintOf(world, hero)?.Mps ?? 0) * 100) });
                return HighSpeed.MpsOf(world, hero);
            }
            Runs();
            double said = HighSpeed.LeftSeconds(world, hero, felt: true)!.Value;
            double seconds = 0, floor = world.Players.Fast!.FaintHunger;
            for (int i = 0; i < 20_000 && hero.HungerNeed.ValueAtMs(now) > floor; i++)
            {
                double mps = Runs(), scale = HighSpeed.ScalePercent(world) / 100;
                PowerMobility.PaySprint(world, scene.Ctx, hero, Math.Max(1, (long)Math.Round(50 * scale)), mps); // um passo de 50 ms de quem joga
                HighSpeed.Exert(world, null, hero, mps, mps * 0.05 * scale);
                seconds += 0.05;
                if (PowerBreath.Share(world, hero) < PowerBreath.Winded) break;
            }
            Assert.InRange(said / seconds, 0.75, 1.35); // o que a tela diz é o que ele tem
            return seconds;
        }
        double fresh = Lasts(0), master = Lasts(100);
        string all = $"DURA {id} {form ?? "sem forma"} {(charged ? "" : "sem energia")}: {fresh:0.0} s; dominado {master:0.0} s";
        Assert.True(fresh >= least && fresh <= most, all);
        Assert.True(master / fresh is >= 2 and <= 4, all);
    }

    /// <summary>#1361: alimentado, quem limita a corrida é o fôlego, em qualquer passo que o acabe: ele falta antes do aviso de fome, e a fome cobra a sua parte. Com fome ele corre
    /// menos, é avisado desde o primeiro passo e, no passo em que o fôlego não é o limite, é a comida que acaba, muito antes. (A toda, mesmo com fome, o fôlego ainda acaba primeiro: ele é curto.)</summary>
    [Theory]
    [InlineData("filho-do-poente", "campina-do-poente", null)]
    [InlineData("doze-vidas", "bairro-das-horas", "vento-fino")]
    public void Fed_the_breath_ends_the_run_and_hungry_the_food_does(string id, string period, string? form)
    {
        var scene = Runner(id, period);
        var (world, hero) = (scene.World, scene.Hero);
        var fast = world.Players.Fast!;
        (bool Winded, double Hunger, double Top, bool Warned, double Seconds) Run(double hunger, double share, double most = double.MaxValue)
        {
            scene.Reset(3, form);
            Rest(scene);
            long now = world.CurrentDate.TotalMilliseconds;
            hero.SetBuiltinNeedAtMs("hunger", hunger, now);
            double top = 0, ask = 0, seconds = 0;
            bool warned = false;
            for (int i = 0; i < 200_000 && hero.HungerNeed.ValueAtMs(now) > fast.FaintHunger; i++)
            {
                var pose = PlayerWalk.FineOf(world, hero, now) with { HeadingX = 1000, HeadingY = 0, Run = true, AtMs = now, Cmps = null };
                hero.SetFine(pose);
                double can = PowerMobility.SprintOf(world, hero)?.Mps ?? 0;
                ask = Math.Min(most, Math.Max(ask, can * share));
                double mps = Math.Min(ask, can), scale;
                hero.SetFine(pose with { Cmps = (int)Math.Round(mps * 100) });
                scale = HighSpeed.ScalePercent(world) / 100;
                top = Math.Max(top, mps);
                if (i == 0) warned = HighSpeed.HoldOf(world, hero)?.Why == "hunger";
                seconds += 0.05 * scale;
                PowerMobility.PaySprint(world, scene.Ctx, hero, Math.Max(1, (long)Math.Round(50 * scale)), mps);
                HighSpeed.Exert(world, null, hero, mps, mps * 0.05 * scale);
                if (PowerBreath.Share(world, hero) < PowerBreath.Winded) return (true, hero.HungerNeed.ValueAtMs(now), top, warned, seconds);
            }
            return (false, hero.HungerNeed.ValueAtMs(now), top, warned, seconds);
        }
        double fastest = 0;
        foreach (double share in new[] { 1, 0.7, 0.4 })
        {
            var fed = Run(90, share);
            fastest = Math.Max(fastest, fed.Top);
            Assert.True(fed.Winded && !fed.Warned && fed.Hunger > fast.WeakHunger, $"{id} a {share:0%}: fôlego acabou={fed.Winded}, fome {fed.Hunger:0}");
            Assert.True(fed.Hunger < 80, $"{id} a {share:0%}: a corrida saiu barata, fome {fed.Hunger:0}");
        }
        var hungry = Run(fast.WeakHunger * 0.6, 1);
        Assert.True(hungry.Top < fastest * 0.8 && hungry.Warned, $"{id} com fome: {hungry.Top:0} de {fastest:0} m/s, avisado={hungry.Warned}, fome {hungry.Hunger:0}");
        double easy = world.Players.RunMaxMps * 1.5;
        var (full, starved) = (Run(90, 1, easy), Run(fast.WeakHunger * 0.6, 1, easy));
        Assert.True(!starved.Winded && starved.Warned && starved.Hunger <= fast.FaintHunger + 1 && starved.Seconds < full.Seconds * 0.6,
            $"{id} a {easy:0} m/s: com fome {starved.Seconds:0} s (fôlego acabou={starved.Winded}, fome {starved.Hunger:0}); alimentado {full.Seconds:0} s");
    }

    /// <summary>#1369 e #1456 juntos: o mundo anda no ritmo do pedido mais lento (a corrida segurada ou a câmera lenta), e largar um devolve o outro.
    /// Na supervelocidade o mundo fica sempre no mais lento: o esforço muda só o quanto o corpo anda.</summary>
    [Fact]
    public void With_the_run_held_and_slow_motion_on_the_world_follows_the_slowest_of_the_two()
    {
        var scene = Runner("filho-do-poente", "campina-do-poente");
        var (world, hero) = (scene.World, scene.Hero);
        var service = new PlayerService(scene.Sink);
        scene.Reset(3);
        Place(world, scene.Other, new CellCoord(1, 1));
        Rest(scene);
        double Now(bool run, int? pace)
        {
            Assert.True(service.Walk(world, "alan", 0, 0, run, 0, pace).IsSuccess);
            scene.Clock.Tick(world, 1);
            return HighSpeed.ScalePercent(world);
        }
        Assert.True(service.SetTickDelta(world, "admin", 1).IsSuccess);
        Assert.True(service.Walk(world, "alan", 1000, 0).IsSuccess); // usava um móvel da casa: um passo o larga
        Assert.Equal(100, Now(false, null));
        double full = Now(true, 100), light = Now(true, 5);
        PowerCommands.Focus(world, scene.Ctx, hero, true);
        double focus = PowerCommands.FocusOf(world, hero)!.Value.Percent;
        Assert.Equal(full, light);
        Assert.True(full < focus && focus < 100, $"corrida {full}% e {light}%, câmera lenta {focus}%: nada a comparar; {hero.Fine} {hero.BodyTask?.Action}");
        Assert.Equal(focus, Now(false, null));
        Assert.Equal(full, Now(true, 100));
        Assert.Equal(full, Now(true, 5));
        PowerCommands.Focus(world, scene.Ctx, hero, false);
        Assert.Equal(full, Now(true, 5));
        Assert.Equal(100, Now(false, null));
    }

    /// <summary>#1361: a mesma conta pelo caminho do jogo (o comando de andar e o relógio do mundo), sem forma: a velocidade na tela sobe sem parar até o teto; o fôlego acaba no tempo
    /// que o pacote diz e ele desce aos poucos, sem cair; a energia dos outros poderes não é tocada; a fome fica para a corrida seguinte.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_real_walk_spends_the_breath_and_the_hunger_of_the_body(bool hungry)
    {
        var scene = Runner("filho-do-poente", "campina-do-poente");
        var world = scene.World;
        var service = new PlayerService(scene.Sink);
        scene.Reset(3);
        Place(world, scene.Other, new CellCoord(1, 1));
        Rest(scene);
        Assert.True(service.SetTickDelta(world, "admin", 1).IsSuccess);
        double felt = 0, atSpent = 0, ran = 0, top = 0, last = 0, shown = 0, energy = PowerEnergy.NowMilli(world, scene.State) / 1000.0;
        bool slows = false;
        int ms = 0, spent = 0;
        for (; ms < 12000 && scene.Hero.Combat?.Thrown is null; ms++)
        {
            if (ms % 15 == 0) LivingWorld.Tests.Unit.Players.HighSpeedLimitsTests.Back(world, scene.Hero, scene.Start); // a pista tem poucos metros: volta ao começo, com o corpo como está
            if (!hungry) Rest(scene);
            Assert.True(service.Walk(world, "alan", 1000, 0, run: true).IsSuccess);
            if (scene.Hero.Combat?.Thrown is not null) break;
            double scale = HighSpeed.ScalePercent(world), mps = HighSpeed.MpsOf(world, scene.Hero);
            felt += 0.1 / scale;
            ran += mps / 1000;
            slows |= mps < last - 0.02;
            if (!slows) Assert.True(mps * scale / 100 >= shown - 0.01, $"{ms} ms: na tela, de {shown} a {mps * scale / 100} m/s");
            else if (spent == 0) (spent, atSpent) = (ms, felt);
            (top, last, shown) = (Math.Max(top, mps), mps, mps * scale / 100);
            scene.Clock.Tick(world, 1);
        }
        string all = $"REAL fome={hungry}: {felt:0.0} s de quem joga, {ms} ms de mundo, {ran:0} m, teto {top:0}, desce aos {spent} ms ({atSpent:0.0} s de quem joga), no fim {last:0} m/s, energia {energy:0} -> {PowerEnergy.NowMilli(world, scene.State) / 1000.0:0}, {scene.Hero.Combat?.Thrown?.Cause}, fome {scene.Hero.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds):0}";
        Assert.True(top > 200, all);
        Assert.True(atSpent is >= 12 and <= 28 && last < 40 && scene.Hero.Combat?.Thrown is null, all);
        Assert.True(PowerEnergy.NowMilli(world, scene.State) / 1000.0 >= energy - 0.001, all);
        Assert.True(!hungry || scene.Hero.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds) is > 10 and < 90, all);
    }

    /// <summary>#1361: a origem do poder diz se é preciso virar outra coisa para correr: quem tem a corrida no corpo só corre; quem a tem num objeto precisa da forma. Vale para quem
    /// joga e para quem viaja sozinho.</summary>
    [Theory]
    [InlineData("filho-do-poente", "campina-do-poente", null, 200)]
    [InlineData("doze-vidas", "bairro-das-horas", "vento-fino", 15)]
    public void The_origin_of_the_power_says_if_running_needs_a_form(string id, string period, string? form, double fast)
    {
        var scene = Runner(id, period);
        var world = scene.World;
        double top = world.Players.RunMaxMps;
        double Mps(string? worn)
        {
            scene.Reset(3, worn);
            Rest(scene);
            return PowerMobility.SprintOf(world, scene.Hero)?.Mps ?? top;
        }
        long Trip(string? worn)
        {
            Mps(worn);
            return PowerMobility.TripMs(world, scene.Hero, scene.Start, new CellCoord(scene.Start.X + 8, scene.Start.Y));
        }
        Assert.True(Mps(form) > fast, $"{Mps(form)}");
        if (form is null)
        {
            long usual = (long)(8 * world.Players.CellM * 1000 / top); // o que leva quem só corre
            Assert.True(Trip(null) < usual, $"{Trip(null)} e {usual}");
            return;
        }
        Assert.Equal(top, Mps(null));
        Assert.True(Trip(null) > Trip(form) * 2, $"{Trip(null)} e {Trip(form)}");
    }

    /// <summary>#1361: o que o pacote põe num lugar do mapa está dentro do mapa, e em terra.</summary>
    [Fact]
    public void What_a_pack_places_on_the_map_is_on_the_map()
    {
        var world = Running("filho-do-poente", Period("campina-do-poente")).World;
        var placed = world.Extraordinary.Origins!.Emitters.Where(e => e.Source.StartsWith("place:", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(placed);
        foreach (var emitter in placed)
        {
            var at = emitter.Source.Split(':');
            Assert.True(world.Map.TryGetCell(new CellCoord(int.Parse(at[1]), int.Parse(at[2])), out var cell) && cell.Terrain.Id != 6, emitter.Id);
        }
    }

    /// <summary>#1361: quem corre por poder e vai de carro anda na velocidade do carro: não freia, não gasta a fome da corrida, não segura o mundo e, se apaga, não voa dele.</summary>
    [Fact]
    public void The_runner_behind_the_wheel_is_a_driver()
    {
        var root = SandboxFixtures.Parse();
        SandboxFixtures.Daily296(root); // traz o catálogo da casa para editar
        root["Home"]!["haul"]!["vehicles"]![0]!["mps"] = 16;
        var scene = Running("filho-do-poente", root.ToJsonString());
        var (world, hero) = (scene.World, scene.Hero);
        var service = new PlayerService(scene.Sink);
        Assert.True(service.Incarnate(world, hero.Id, "alan", PossessionMode.Full).IsSuccess);
        Assert.True(service.SetTickDelta(world, "admin", Fine).IsSuccess);
        scene.Reset(6);
        Place(world, scene.Other, new CellCoord(1, 1));
        Rest(scene);
        long now = world.CurrentDate.TotalMilliseconds;
        hero.SetBodyTask(new BodyTask(LivingWorld.Simulation.Objects.HomeFreight.DriveAction, now, now + 3_600_000) { Building = world.Buildings[0].Id.Value, CellX = scene.Start.X + 6, CellY = scene.Start.Y, LastMs = now });
        scene.Ctx.ScheduleEventAtMs(now + 1, LivingWorld.Simulation.Players.BodyTaskSystem.SystemName, $"{hero.Id.Value}|{now}|f"); // a direção é do motor
        Assert.Equal(16, LivingWorld.Simulation.Objects.HomeFreight.DrivingMps(world, hero));
        var from = PlayerCombat.Where(world, hero);
        for (int i = 0; i < 10; i++)
        {
            Assert.True(service.Walk(world, "alan", 0, 0).IsSuccess); // a tela de quem joga segue mandando o comando de parado
            scene.Clock.Tick(world, Fine);
            Assert.Null(hero.Combat?.Thrown);
            Assert.Equal(100, HighSpeed.ScalePercent(world));
        }
        var at = PlayerCombat.Where(world, hero);
        Assert.InRange(Math.Sqrt((at.X - from.X) * (at.X - from.X) + (at.Y - from.Y) * (at.Y - from.Y)) * world.Players.CellM, 4.6, 8.1); // meio segundo: acima de 9 m/s, onde a freada o pegava, e nunca mais que o carro
        Assert.InRange(hero.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds), 99.9, 100);
        Assert.Null(HighSpeed.LeftSeconds(world, hero));
        hero.SetBuiltinNeedAtMs("hunger", 0, world.CurrentDate.TotalMilliseconds);
        LivingWorld.Simulation.Objects.Fainting.Starved(world, scene.Ctx, hero);
        Assert.True(LivingWorld.Simulation.Objects.Fainting.Down(hero));
        Assert.Null(hero.Combat?.Thrown);
        Assert.Equal(100, hero.Health);
    }

    private static Scene Runner(string id, string period)
    {
        var scene = Running(id, Period(period));
        scene.Fast(Fine);
        Sky(scene, 20, 0);
        Assert.True(new PlayerService(scene.Sink).Incarnate(scene.World, scene.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        return scene;
    }

    /// <summary>#1361: o corredor solto vive alguns dias no mundo dele, com fome e no frio: sai correndo (a viagem, a visita, a compra), e a hora da chegada decidida na saída não muda no caminho.</summary>
    [Theory]
    [InlineData("filho-do-poente", "campina-do-poente", null)]
    [InlineData("doze-vidas", "bairro-das-horas", "vento-fino")]
    public void The_runner_left_alone_lives_for_days(string id, string period, string? form)
    {
        var scene = Runner(id, period);
        var (world, hero) = (scene.World, scene.Hero);
        scene.Reset(3, form);
        if (LivingWorld.Simulation.Objects.HomeLife.HomeOf(world, hero)?.Edit is { } garage) garage.Car = null; // de carro com a família ele não corre: aqui a ida é com as pernas
        Assert.True(new PlayerService(scene.Sink).SetTickDelta(world, "admin", 2000).IsSuccess); // correndo, uma ida dura segundos
        Assert.True(world.FineTime);
        Sky(scene, -5, 0);
        hero.SetBuiltinNeedAtMs("hunger", world.Players.Fast!.WeakHunger * 0.7, world.CurrentDate.TotalMilliseconds);
        var house = hero.CurrentLocation; // quem joga o deixou longe de casa: a primeira ida é a volta, e não depende de ele ter vontade de sair
        Place(world, hero, world.Buildings.Where(b => b.City == hero.City).Select(b => PlayerGround.DoorOf(b)?.Doorstep).OfType<CellCoord>()
            .First(c => Math.Abs(c.X - house.X) + Math.Abs(c.Y - house.Y) is > 25 and < 90 && PlayerGround.Walkable(world, c)));
        Assert.True(new PlayerService(scene.Sink).Logout(world, "alan").IsSuccess); // daqui em diante ele vive sozinho
        int trips = 0, runs = 0;
        (long Started, CellCoord To, long End)? leg = null;
        var was = hero.CurrentLocation;
        var moves = new List<string>(); // para a mensagem: onde ele esteve, visto ou não em viagem
        long nextForm = 0;
        bool errand = false;
        for (long end = world.CurrentDate.TotalMilliseconds + 2 * 24 * 3_600_000L; world.CurrentDate.TotalMilliseconds < end && hero.IsAlive;)
        {
            long at0 = world.CurrentDate.TotalMilliseconds;
            if (form is not null && scene.State.Runtime?.FormId is null && at0 >= nextForm)
            {
                PowerCommands.Form(world, scene.Ctx, hero, form);
                nextForm = at0 + 60_000;
            }
            // uma ida dentro da vila dura menos de meio segundo: num passo de 2 s ele sai e chega sem que ninguém veja. Perto da hora de decidir, e no caminho, o passo é curto
            bool close = hero.CurrentAction == ActionType.Travel || hero.BodyTask is { Action: LivingWorld.Simulation.Objects.HomeHaulTrip.WalkAction } || LivingWorld.Simulation.Objects.Visits.Holds(world, hero) || world.PendingWakeMsOf(hero.Id.Value) is { } wake && wake <= at0 + 2000;
            scene.Clock.Tick(world, close || at0 % 2000 != 0 ? Fine : 2000);
            var at = hero.CurrentLocation;
            if (at != was) moves.Add($"{world.CurrentDate.TotalMilliseconds / 3600000.0:0.00}h {was.X},{was.Y}>{at.X},{at.Y} {hero.CurrentAction}");
            was = at;
            if (hero.BodyTask is { Cmps: { } made }) // #1397: a visita e a busca andam por conta própria
            {
                if (!errand) { trips++; runs++; }
                Assert.True(made > world.Players.RunMaxMps * 100);
            }
            errand = hero.BodyTask?.Cmps is not null;
            if (hero.CurrentAction != ActionType.Travel || hero.TravelLegTo is not { } to) { leg = null; continue; }
            var now = (hero.ActionStartedAtMs, to, hero.TravelLegEndMs);
            if (leg is { } had && had.Started == now.Item1 && had.To == to) Assert.Equal(had.End, now.Item3);
            else
            {
                trips++;
                if (HighSpeed.MpsOf(world, hero) > world.Players.RunMaxMps) runs++;
            }
            leg = now;
        }
        Assert.True(trips > 0 && runs > 0, $"DIAS {id}: {trips} idas, {runs} correndo, vivo {hero.IsAlive}, {hero.CurrentAction} desde {hero.ActionStartedAtMs / 3600000.0:0.0} de {world.CurrentDate.TotalMilliseconds / 3600000.0:0.0} h, acorda {world.PendingWakeMsOf(hero.Id.Value) / 3600000.0:0.0}, fome {hero.HungerNeed.ValueAtMs(world.CurrentDate.TotalMilliseconds):0}, caído {LivingWorld.Simulation.Objects.Fainting.Down(hero)}, teto {HighSpeed.CeilingOf(world, hero):0}, {moves.Count} mudanças: {string.Join(" | ", moves.Take(25))}");
    }

    /// <summary>#1361: soltar o corpo no meio da corrida (sair para o menu): o motor segue, e a pessoa vai cuidar da vida com a fome que ficou.</summary>
    [Fact]
    public void Letting_the_body_go_in_the_middle_of_the_run_keeps_the_world_going()
    {
        var scene = Runner("filho-do-poente", "campina-do-poente");
        var world = scene.World;
        var service = new PlayerService(scene.Sink);
        scene.Reset(3);
        Sky(scene, -5, 0);
        var way = new[] { (X: 1, Y: 0), (X: -1, Y: 0), (X: 0, Y: 1), (X: 0, Y: -1) }.First(w => Enumerable.Range(1, 25).All(n => // corre para onde não há parede nem carro
            new CellCoord(scene.Start.X + w.X * n, scene.Start.Y + w.Y * n) is var cell && PlayerGround.Walkable(world, cell) && PlayerGround.At(world, cell) is null
            && !LivingWorld.Simulation.Objects.ParkedCars.Of(world, scene.Hero).At(cell)));
        for (int i = 0; i < 10; i++)
        {
            Assert.True(service.Walk(world, "alan", way.X * 1000, way.Y * 1000, run: true).IsSuccess);
            scene.Fast(Fine);
        }
        scene.Hero.SetBuiltinNeedAtMs("hunger", 12, world.CurrentDate.TotalMilliseconds);
        Assert.True(service.Logout(world, "alan").IsSuccess);
        Assert.True(service.SetTickDelta(world, "admin", 1000).IsSuccess);
        bool left = false;
        for (int second = 0; second < 6 * 3600; second++)
        {
            scene.Clock.Tick(world, 1000);
            left |= scene.Hero.CurrentAction == ActionType.Travel;
        }
        Assert.True(left, "ele sai sozinho para algum lugar");
    }

    private static void Rest(Scene scene)
    {
        long now = scene.World.CurrentDate.TotalMilliseconds;
        scene.Hero.SetBuiltinNeedAtMs("sleep", 100, now);
        scene.Hero.SetBuiltinNeedAtMs("hunger", 100, now);
    }

    /// <summary>3º aceite: quem usa fica melhor e a cidade que vê reage. O domínio só vem do que o personagem faz (usar e concentrar), e quem ensina a
    /// forma é a passada de hora em hora do relógio do mundo.</summary>
    [Theory]
    [InlineData("brasa-interior", "disparo-de-brasa", "brasa-rubra", 15)]
    [InlineData("fio-e-telhado", "novelo-de-impacto", "fio-dourado", 25)]
    [InlineData("filho-do-poente", "sopro-de-inverno", "sol-inteiro", 30)]
    public void Use_teaches_and_the_town_reacts(string id, string used, string learned, int level)
    {
        var scene = new Scene(id);
        var world = scene.World;
        Assert.True(new PlayerService(scene.Sink).Incarnate(world, scene.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        int Mastery() => scene.State.Runtime?.MasteryMilli ?? 0;
        Assert.Equal(0, Mastery()); // cinco horas com o poder, sem usar: ninguém aprende parado
        Assert.False(Knows(scene, learned));
        Assert.False(PowerCommands.Form(world, scene.Ctx, scene.Hero, learned).IsSuccess);
        int uses = 0;
        for (int turn = 0; turn < 200 && Mastery() < level * 1000; turn++)
        {
            Place(world, scene.Hero, scene.Start);
            Place(world, scene.Other, new CellCoord(scene.Start.X + 3, scene.Start.Y));
            scene.Other.SetHealth(100); // o parceiro de treino aguenta; nada do estado de quem treina é escrito aqui
            var done = PowerCommands.Use(world, scene.Ctx, scene.Hero, used, scene.Other.Id, null);
            if (done is { IsSuccess: true, Value.Applied: true })
            {
                uses++;
                scene.Fast((int)done.Value.ReadyInMs + Fine);
                continue;
            }
            double had = PowerEnergy.NowMilli(world, scene.State);
            PowerCommands.Charge(world, scene.Ctx, scene.Hero, true); // a reserva acabou: quem sabe concentrar concentra; a dos outros volta sozinha com a pausa
            scene.Fast(20_000);
            Assert.True(PowerEnergy.NowMilli(world, scene.State) > had, $"nem usa ({done.Error ?? done.Value!.Reason}) nem recupera");
        }
        Assert.True(uses >= 5 && Mastery() >= level * 1000, $"{uses} usos deram domínio {Mastery()}");
        scene.Clock.Run(world, 1);
        Assert.True(Knows(scene, learned));
        Assert.Contains(scene.Sink.Events, e => e.Kind == WorldEventKind.PowerFormLearned && e.Payload.StartsWith($"{scene.Hero.Id.Value}|", StringComparison.Ordinal)
            && e.Payload.EndsWith($"|{learned}|training:{level}", StringComparison.Ordinal));
        AssertTownReacted(scene);
        Assert.True(PowerCommands.Form(world, scene.Ctx, scene.Hero, learned).IsSuccess); // e o que aprendeu serve
    }

    /// <summary>O relógio aprende por contato: só depois de ver de perto a forma de outro portador.</summary>
    [Fact]
    public void The_watch_learns_the_form_it_meets_and_the_town_reacts()
    {
        const string learned = "vidro-lido";
        var scene = new Scene("doze-vidas");
        var world = scene.World;
        Assert.True(new PlayerService(scene.Sink).Incarnate(world, scene.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        Place(world, scene.Hero, scene.Start);
        Assert.True(PowerCommands.Form(world, scene.Ctx, scene.Hero, "barro-antigo").IsSuccess);
        Assert.True(ExtraordinaryStateSystem.GrantAuthored(world, scene.Ctx, scene.Other.Id, "caca-de-vidro").IsSuccess);
        scene.Clock.Run(world, 1);
        Assert.False(Knows(scene, learned)); // o caçador ainda não mostrou a forma
        Place(world, scene.Hero, scene.Start);
        Place(world, scene.Other, new CellCoord(scene.Start.X + 1, scene.Start.Y));
        Assert.True(PowerCommands.Form(world, scene.Ctx, scene.Other, "cacador-de-vidro").IsSuccess);
        new PowerRealtimeSystem().Tick(world, scene.Ctx); // a passada da hora, com os dois ainda frente a frente
        Assert.True(Knows(scene, learned));
        Assert.Contains(scene.Sink.Events, e => e.Kind == WorldEventKind.PowerFormLearned && e.Payload.EndsWith($"|{learned}|contact:cacador-de-vidro", StringComparison.Ordinal));
        AssertTownReacted(scene);
    }

    private static bool Knows(Scene scene, string form) => scene.State.Runtime?.LearnedForms?.Contains(form) == true;

    private static void AssertTownReacted(Scene scene) =>
        Assert.Contains(scene.Sink.Events, e => e.Kind == WorldEventKind.ExtraordinaryCulturalReaction && e.Payload.StartsWith($"{scene.Hero.Id.Value}|", StringComparison.Ordinal));

    private static CellCoord Shard(WorldState world) =>
        world.Extraordinary.Origins!.Emitters.First(e => e.Type == "caco-do-poente").Source.Split(':') is var at ? new(int.Parse(at[1]), int.Parse(at[2])) : default;

    /// <summary>A pedra que veio com ele o enfraquece: perto do caco nenhum poder sai; longe, volta.</summary>
    [Fact]
    public void The_shard_weakens_the_sunset_child()
    {
        var scene = new Scene("filho-do-poente");
        var world = scene.World;
        Place(world, scene.Hero, Shard(scene.World));
        PowerEmissions.Refresh(world, scene.Ctx, scene.Hero);
        Assert.Equal(("caco-do-poente", 1000), Assert.Single(scene.State.Runtime!.Weakened!) is var felt ? (felt.Type, felt.StrengthPm) : default);
        Assert.Contains("enfraquece", PowerCommands.UseRefusal(world, scene.Ctx, scene.Hero, "voo-do-poente"));
        Assert.Null(PowersView.Of(world, scene.Ctx, scene.Hero).SeesThroughM);
        Place(world, scene.Hero, scene.Start);
        PowerEmissions.Refresh(world, scene.Ctx, scene.Hero);
        Assert.Null(PowerCommands.UseRefusal(world, scene.Ctx, scene.Hero, "voo-do-poente"));
    }

    /// <summary>#1369: os cacos de cinza e de aurora não calam: o de cinza tira um décimo da força, e o de aurora não tira nada, só o gênio.</summary>
    [Theory]
    [InlineData("caco-de-cinza", 10)]
    [InlineData("caco-de-aurora", 0)]
    public void The_other_shards_do_not_silence_the_sunset_child(string type, int cut)
    {
        var scene = new Scene(Read("filho-do-poente"), hours: 5, scenario: Period("campina-do-poente"));
        var world = scene.World;
        double through = PowersView.Of(world, scene.Ctx, scene.Hero).SeesThroughM!.Value;
        var at = world.Extraordinary.Origins!.Emitters.First(e => e.Type == type).Source.Split(':');
        Place(world, scene.Hero, new CellCoord(int.Parse(at[1]), int.Parse(at[2])));
        PowerEmissions.Refresh(world, scene.Ctx, scene.Hero);
        scene.Fast(35_000);

        Assert.Null(scene.State.Runtime!.WeakenedBy);
        Assert.Equal(type, Assert.Single(scene.State.Runtime.Weakened!).Type);
        Assert.Equal(cut * 10, PowerWeakness.CutPm(world, scene.State.Runtime.Weakened!, "corpo-de-outro-sol"));
        Assert.True(AttributeMechanic.StrengthMultiplier(world, scene.Hero) > 1);
        Assert.Equal(through * (100 - cut) / 100, PowersView.Of(world, scene.Ctx, scene.Hero).SeesThroughM!.Value, 1); // a tela mostra o alcance já cortado
    }

    /// <summary>#1370: o corpo certo na hora errada. Cada forma do relógio sofre mais com algo que o mundo dela causa (a pancada, a luz dos caçadores ou o frio), que vem e vai com
    /// ela; e nenhuma repete a outra no que faz.</summary>
    [Fact]
    public void Every_body_of_the_watch_has_its_own_powers_and_its_own_weak_spot()
    {
        string[] real = [ResistMechanic.Impact, "luz", "frio"];
        var scene = new Scene("doze-vidas");
        var world = scene.World;
        double Hurts(string kind) => PowerCombat.Passes(world, scene.Hero, kind);
        var watch = PowerForms.All(world, scene.State).Select(f => f.Form).ToList();
        Assert.Equal(10, watch.Count);
        Assert.Equal(watch.Count, watch.Select(f => string.Join(' ', f.Effects) + string.Join(' ', f.Powers)).Distinct().Count());
        scene.Reset(3);
        Assert.All(real, kind => Assert.Equal(1, Hurts(kind)));

        foreach (var form in watch)
        {
            scene.Reset(3, form.Id);
            Assert.Equal(form.Id, scene.State.Runtime!.FormId);
            Assert.True(real.Any(kind => Hurts(kind) >= 1.25), form.Id); // e dá para sentir
        }

        scene.Reset(3);
        Assert.All(real, kind => Assert.Equal(1, Hurts(kind)));
    }

    /// <summary>#1370: o mesmo soco fere mais o miúdo e menos o gigante.</summary>
    [Fact]
    public void The_same_punch_hurts_the_small_body_more_and_the_giant_less()
    {
        var scene = new Scene("doze-vidas");
        int Lost(string? form)
        {
            scene.Reset(1, form);
            int before = scene.Hero.Health;
            PowerCombat.Wounds(scene.World, scene.Ctx, scene.Other, scene.Hero, ResistMechanic.Impact, 10);
            return before - scene.Hero.Health;
        }

        int plain = Lost(null);
        Assert.True(plain > 0);
        Assert.True(Lost("sussurro") > plain);
        Assert.True(Lost("barro-antigo") < plain);
    }

    /// <summary>#1361: cada corredor tem o seu ponto fraco. O caco cala a corrida enquanto está perto; o vidro corta parte dela, e segue depois do contato.</summary>
    [Fact]
    public void Each_runner_is_stopped_by_a_different_thing()
    {
        var sunset = Running("filho-do-poente");
        sunset.Reset(3);
        Sky(sunset, 20, 0);
        Assert.Null(HighSpeed.HoldOf(sunset.World, sunset.Hero));
        Place(sunset.World, sunset.Hero, Shard(sunset.World));
        PowerEmissions.Refresh(sunset.World, sunset.Ctx, sunset.Hero);
        Assert.Equal(new HighSpeed.Hold(0, "weakness"), HighSpeed.HoldOf(sunset.World, sunset.Hero));

        var watch = Running("doze-vidas");
        watch.Reset(3, "vento-fino");
        Sky(watch, 20, 0);
        double whole = PowerMobility.SprintOf(watch.World, watch.Hero)!.Value.Mps;
        PowerWeakness.Struck(watch.World, watch.Ctx, watch.Hero, "luz", "estilhaco");
        var held = HighSpeed.HoldOf(watch.World, watch.Hero)!.Value;
        Assert.Equal("weakness", held.Why);
        Assert.InRange(held.Share, 0.01, 0.6);
        Assert.InRange(PowerMobility.SprintOf(watch.World, watch.Hero)!.Value.Mps, watch.World.Players.RunMaxMps * 0.5, whole * 0.7);
        watch.Fast(9000);
        Assert.Null(HighSpeed.HoldOf(watch.World, watch.Hero)); // passou
    }

    /// <summary>#1361: o tempo do mundo pesa na corrida: o frio enrijece quem não resiste a ele, e a neve tira o pé do chão.</summary>
    [Fact]
    public void Cold_and_snow_hold_the_runner_by_the_weather_of_the_world()
    {
        var scene = Running("doze-vidas", Period("bairro-das-horas"));
        scene.Reset(3, "vento-fino");
        Sky(scene, 20, 0);
        double warm = PowerMobility.SprintOf(scene.World, scene.Hero)!.Value.Mps, firm = HighSpeed.Grip(scene.World, scene.Hero);
        Sky(scene, -15, 20);
        Assert.True(PowerMobility.SprintOf(scene.World, scene.Hero)!.Value.Mps < warm * 0.8);
        Assert.Equal("cold", HighSpeed.HoldOf(scene.World, scene.Hero)!.Value.Why);
        Assert.True(HighSpeed.Grip(scene.World, scene.Hero) < firm / 2);
    }

    /// <summary>#1370: o corpo fraco ao frio trava de vez no frio extremo; nunca fica com menos que nada de corrida.</summary>
    [Fact]
    public void Who_is_weak_to_the_cold_stops_at_nothing_left()
    {
        var scene = Running("doze-vidas", Period("bairro-das-horas"));
        scene.World.UsePlayers(scene.World.Players with { Fast = scene.World.Players.Fast! with { ColdDamage = "impact" } });
        scene.Reset(3, "vento-fino");
        Assert.True(PowerCombat.Passes(scene.World, scene.Hero, "impact") > 1);
        Sky(scene, -60, 0);
        Assert.Equal(0, HighSpeed.Vigor(scene.World, scene.Hero));
    }

    [Fact]
    public void Each_ground_of_the_day_has_its_own_grip_and_who_resists_the_cold_stiffens_less()
    {
        var scene = Running("doze-vidas", Period("bairro-das-horas"));
        scene.Reset(3, "vento-fino");
        Sky(scene, 20, 0);
        var row = LivingWorld.Simulation.Climate.WeatherNow.RowAt(scene.World, scene.Start)!;
        double Of(int soilPm, int meanCenti = 2000)
        {
            (row.SoilPm, row.MeanCenti, row.SnowMm) = (soilPm, meanCenti, 0);
            return HighSpeed.Grip(scene.World, scene.Hero);
        }
        Assert.Equal((Of(200), Of(200)), (Of(500), Of(800))); // na rua calçada, a lama é só água
        var soft = Enumerable.Range(0, 400).Select(i => new CellCoord(scene.Start.X - 10 + i % 20, scene.Start.Y - 10 + i / 20)).First(c =>
        {
            Place(scene.World, scene.Hero, c);
            return PlayerGround.InsideBuilding(scene.World, scene.Hero) is null && Of(500) < Of(200);
        });
        Place(scene.World, scene.Hero, soft);
        double[] grips = [Of(0), Of(200), Of(500), Of(800), Of(200, -2000)]; // seco, molhado, lama, lama pesada e gelo
        Assert.Equal(1, grips[0]);
        for (int i = 1; i < grips.Length; i++) Assert.True(grips[i] < grips[i - 1], string.Join(" ", grips));

        double Kept(string? resists)
        {
            var fast = scene.World.Players.Fast!;
            var cold = Running("filho-do-poente");
            cold.World.UsePlayers(cold.World.Players with { Fast = fast with { ColdDamage = resists } });
            cold.Reset(3);
            Sky(cold, 20, 0);
            double warm = PowerMobility.SprintOf(cold.World, cold.Hero)!.Value.Mps;
            Sky(cold, -15, 0);
            return PowerMobility.SprintOf(cold.World, cold.Hero)!.Value.Mps / warm;
        }
        Assert.True(Kept("frio") > Kept(null) + 0.05, $"{Kept("frio")} e {Kept(null)}"); // o corpo que resiste àquele dano sente menos
    }

    /// <summary>#1361: a forma do pacote acaba no meio da corrida: ele vem no embalo e freia, não para no lugar.</summary>
    [Fact]
    public void The_real_form_ending_at_full_speed_carries_the_body_on()
    {
        var scene = Running("doze-vidas", Period("bairro-das-horas"));
        scene.Fast(Fine);
        var service = new PlayerService(scene.Sink);
        scene.Reset(3, "vento-fino");
        Sky(scene, 20, 0);
        Assert.True(service.Incarnate(scene.World, scene.Hero.Id, "alan", PossessionMode.Full).IsSuccess);
        long now = scene.World.CurrentDate.TotalMilliseconds;
        scene.Hero.SetBuiltinNeedAtMs("hunger", 100, now);
        scene.Hero.SetBuiltinNeedAtMs("sleep", 100, now);
        Assert.True(service.SetTickDelta(scene.World, "admin", 1).IsSuccess);
        Assert.True(service.Walk(scene.World, "alan", 1000, 0, run: true).IsSuccess);
        for (int i = 0; i < 100 && scene.Hero.Fine!.Cmps is null or < 1_900; i++)
        {
            if (i % 40 == 0) LivingWorld.Tests.Unit.Players.HighSpeedLimitsTests.Back(scene.World, scene.Hero, scene.Start);
            scene.Clock.Tick(scene.World, 3);
            Assert.True(service.Walk(scene.World, "alan", 1000, 0, run: true).IsSuccess);
        }
        Assert.True(scene.Hero.Fine!.Cmps is >= 1_800 and <= 2_300, $"{scene.Hero.Fine} {scene.State.Runtime} {PowerMobility.SprintOf(scene.World, scene.Hero)} {scene.Hero.Combat?.Thrown} {PlayerGround.PoseOf(scene.World, scene.Hero)} {scene.Start}");
        PowerForms.Leave(scene.World, scene.Ctx, scene.Hero, "energia");
        service.Walk(scene.World, "alan", 1000, 0, run: true);
        Assert.Equal("freada", scene.Hero.Combat?.Thrown?.Cause);
    }

    /// <summary>O dia da cena: tantos graus agora, sem vento nem chuva, com tanta neve no chão seco.</summary>
    private static void Sky(Scene scene, double celsius, int snowMm)
    {
        var world = scene.World;
        var row = LivingWorld.Simulation.Climate.WeatherNow.RowAt(world, scene.Start)!;
        (row.WindDecims, row.Kind, row.SnowMm, row.SoilPm) = (0, LivingWorld.Simulation.Climate.Precipitation.None, snowMm, 0);
        double now = LivingWorld.Simulation.Climate.WeatherNow.TemperatureAt(world, scene.Start, world.CurrentDate.TotalHours);
        world.AddEnvironmentTemperatureAdjustment(new(new RegionId(row.Region), (float)(celsius - now), long.MaxValue));
        Assert.Equal(celsius, LivingWorld.Simulation.Climate.WeatherNow.TemperatureAt(world, scene.Start, world.CurrentDate.TotalHours), 2);
    }

    /// <summary>A cena com as regras de corrida que o pacote declara.</summary>
    private static Scene Running(string id, string? scenario = null)
    {
        var pack = Read(id);
        var scene = new Scene(pack, scenario: scenario);
        var fast = System.Text.Json.JsonSerializer.Deserialize<LivingWorld.Domain.Population.FastBodyRules>(pack.Blocks["Players"]!["Fast"]!.ToJsonString())!;
        scene.World.UsePlayers(scene.World.Players with { Impact = new(), Fast = fast });
        return scene;
    }

    /// <summary>4º aceite: o quinto mundo do guia (<c>docs/domain/hero-packs.md</c>) funciona como está escrito.</summary>
    [Fact]
    public void The_fifth_world_of_the_guide_works_as_written()
    {
        string guide = File.ReadAllText(Path.Combine(SandboxFixtures.RepoRoot(), "docs", "domain", "hero-packs.md")).ReplaceLineEndings("\n");
        const string open = "```json\n";
        int from = guide.IndexOf(open, StringComparison.Ordinal) + open.Length;
        var pack = WorldPack.Parse(guide[from..guide.IndexOf("```", from, StringComparison.Ordinal)]);
        Assert.True(pack.IsSuccess, pack.Error);
        var scene = new Scene(pack.Value!);
        var spear = scene.World.Extraordinary.Descriptors.Single(d => d.Id == "lanca-de-agua");
        Use(scene, spear, "mare-alta", spear.Effects[0]);
    }

    /// <summary>O efeito contínuo vale agora no corpo, lido por quem o consome.</summary>
    private static void Lasting(Scene s, string effect)
    {
        var world = s.World;
        var hero = s.Hero;
        string[] parts = effect.Split(':');
        double number = parts[0] == "movement.trail" ? 0 : double.Parse(parts[^1], System.Globalization.CultureInfo.InvariantCulture); // #1361: a aparência não é número; o resto tem de ser
        bool acts = parts[0] switch
        {
            "attribute.lift" => AttributeMechanic.LiftMultiplier(world, hero) >= number - 1e-6 && CarLift.MostKg(world, hero) > hero.MuscleMass * number,
            "attribute.strength" => AttributeMechanic.StrengthMultiplier(world, hero) >= number - 1e-6,
            "attribute.reaction-speed" => AttributeMechanic.ReactionSpeedMultiplier(world, hero) >= number - 1e-6,
            "attribute.perception" => AttributeMechanic.PerceptionRadius(world, hero) >= number,
            "combat.resist" => PowerCombat.Passes(world, hero, parts[1] == "all" ? "qualquer" : parts[1]) <= 1 - number / 100 + 1e-6,
            "skill.learn-rate" => SkillMechanic.ManifestedLearnRate(world, hero) >= number - 1e-6,
            "combat.weak" => PowerCombat.Passes(world, hero, parts[1]) > PowerCombat.Passes(world, hero, "qualquer"),
            "combat.danger-sense" => PowerCombat.Senses(world, hero, s.Other),
            "movement.sprint" => PowerMobility.SprintOf(world, hero) is { Mps: > 5 },
            "movement.trail" => TrailMechanic.Of(world, hero) is { } run && world.Presentation!.Runs!.Any(r => r.Id == run && run == parts[1]),
            "time.focus" => PowerCommands.FocusOf(world, hero) is null && TimeFocusMechanic.Of(world, s.State) is { Percent: < 50 }, // só quando quer: PowerFocusTests
            "time.scale" => PowerMobility.SprintOf(world, hero) is { } run && run.Mps >= double.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture), // a escala em si: HighSpeedTests
            "movement.speed-multiplier" => ExtraordinaryLocomotion.Resolve(world, hero).SpeedMultiplier >= number - 1e-6,
            "perception.see-through" => SeeThroughMechanic.Reaches(world, hero, hero.CurrentLocation, new CellCoord(hero.CurrentLocation.X + (int)(number / world.Players.CellM), hero.CurrentLocation.Y)),
            "body.native" => AttributeMechanic.StrengthMultiplier(world, hero) > 1.5 && PowerBody.StarFactor(world, s.State) > 1.5,
            _ => throw new InvalidOperationException($"efeito sem prova: {effect}"),
        };
        Assert.True(acts, $"'{effect}' não age (forma {s.State.Runtime?.FormId ?? "nenhuma"})");
    }

    private static void Use(Scene s, PowerDescriptor power, string? form, string effect)
    {
        var world = s.World;
        string key = effect[..effect.IndexOf(':')];
        s.Reset(key is "combat.burst" ? 2 : 3, form); // a onda sai do corpo: o golpe curto (4 m) pede chegar perto
        var hero = s.Hero;
        void Go(NpcId? target, CellCoord? cell, double? height = null)
        {
            var done = PowerCommands.Use(world, s.Ctx, hero, power.Id, target, cell, height);
            Assert.True(done.IsSuccess, $"{power.Id}: {done.Error}");
            Assert.True(done.Value!.Applied, $"{power.Id}: {done.Value.Reason}");
        }
        switch (key)
        {
            case "combat.projectile" or "combat.beam" or "combat.burst":
                Go(s.Other.Id, null);
                s.Fast((int)(power.Cast!.WindupMs + 1500));
                Assert.True(s.Other.Health < 100, $"{power.Id} não feriu");
                break;
            case "combat.grab":
                Go(s.Other.Id, null);
                Assert.True(PowerCombat.IsHeld(world, s.Other), power.Id);
                break;
            case "movement.ascend":
                Go(null, null, 20);
                s.Fast(4000);
                Assert.Equal(20, PowerMobility.HeightM(world, hero), 1);
                var down = PowerCommands.Use(world, s.Ctx, hero, power.Id, null, null, 0);
                Assert.True(down.IsSuccess, $"{power.Id}: {down.Error} (saiu de {s.Start}, está em {PlayerGround.PoseOf(world, hero)}, fazendo {hero.CurrentAction})");
                s.Fast(4000);
                Assert.Null(PowerMobility.AirOf(world, hero));
                break;
            case "movement.leap":
                Go(null, new CellCoord(s.Start.X + 6, s.Start.Y));
                Assert.Equal(PowerAir.Leap, PowerMobility.AirOf(world, hero)!.Kind);
                s.Fast(4000);
                Assert.NotEqual(s.Start, hero.CurrentLocation);
                break;
            case "movement.tether":
                Swing(s, power);
                break;
            case "movement.climb": // #1505: encostado numa casa, sobe por fora
                var (wall, street) = world.Buildings.Where(b => b.Position is not null).SelectMany(b => BuildingFootprintGenerator.Generate(b).Select(c => (b, At: new CellCoord(b.Position!.Value.X + c.Cell.X, b.Position.Value.Y + c.Cell.Y))))
                    .Select(c => (c.At, Street: new CellCoord(c.At.X - 1, c.At.Y))).First(c => PlayerGround.Walkable(world, c.Street) && PlayerGround.BuildingIdAt(world, c.Street) is null && PlayerGround.BuildingIdAt(world, c.At) is not null);
                Place(world, hero, street);
                Go(null, wall, 2);
                s.Fast(3000);
                Assert.True(PowerMobility.HeightM(world, hero) > 1, $"{power.Id}: {PowerMobility.HeightM(world, hero)} m");
                break;
            case "movement.glide": // #1504: do telhado de uma casa até o chão
                var (roof, below) = world.Buildings.Where(b => b.Position is not null && PowerMobility.HeightM(b) > 3)
                    .Select(b => (b, Street: PlayerGround.DoorOf(b)!.Value.Doorstep)).First(b => world.Map.TryGetCell(b.Street, out _) && PowerMobility.ObstacleM(world, b.Street) <= 0);
                Place(world, hero, below);
                var wall_ = BuildingFootprintGenerator.Generate(roof).Select(c => new CellCoord(roof.Position!.Value.X + c.Cell.X, roof.Position.Value.Y + c.Cell.Y)).MinBy(c => Math.Abs(c.X - below.X) + Math.Abs(c.Y - below.Y));
                Assert.True(PowerCommands.Use(world, s.Ctx, hero, "subir-pelo-cabo", null, wall_) is { IsSuccess: true, Value.Applied: true });
                s.Fast(5000);
                Assert.True(PowerMobility.OnRoof(world, hero), power.Id);
                int far = Math.Min(8, (int)(PowerMobility.HeightM(world, hero) * 2 / world.Players.CellM)); // quem plana pousa adiante, não ao pé da parede
                var (ax, ay) = (Math.Sign(below.X - wall_.X), Math.Sign(below.Y - wall_.Y));
                Go(null, new CellCoord(below.X + ax * far, below.Y + ay * far));
                s.Fast(6000);
                Assert.Null(PowerMobility.AirOf(world, hero));
                Assert.Equal(0, PowerMobility.HeightM(world, hero));
                break;
            case "stealth.shadow" or "stealth.smoke":
                SpellDark.Veil(world, hero, 0);
                if (key == "stealth.shadow" && !HomeTending.IsDark(world)) world.Weather!.DaylightMinutes = 0;
                Assert.True(PowerWitness.InView(world, s.Other, hero));
                Go(null, null);
                s.Fast((int)power.Cast!.WindupMs + 100);
                Assert.False(PowerWitness.InView(world, s.Other, hero), power.Id);
                SpellDark.Veil(world, hero, 0);
                break;
            case "spell.torment":
                Go(s.Other.Id, null);
                s.Fast((int)power.Cast!.WindupMs + 100);
                Assert.True(s.Other.Health < 100, $"{power.Id} não assusta");
                break;
            case "npc.teleport":
                var there = new CellCoord(s.Start.X + 4, s.Start.Y);
                Go(null, there);
                s.Fast((int)((power.Cast?.WindupMs ?? 0) + 500));
                Assert.Equal(there, hero.CurrentLocation);
                break;
            case "npc.health":
                hero.SetHealth(40);
                Go(hero.Id, null);
                Assert.True(hero.Health > 40, power.Id);
                break;
            default: throw new InvalidOperationException($"efeito sem prova: {effect}");
        }
    }

    /// <summary>O balanço pede um prédio alto à mão: procura na vila um chão aberto de onde o fio alcança um.</summary>
    private static void Swing(Scene s, PowerDescriptor power)
    {
        var world = s.World;
        foreach (var building in world.Buildings.Where(b => b.Position is not null))
        {
            var from = PlayerGround.DoorOf(building)!.Value.Doorstep;
            for (int dx = -6; dx <= 6; dx += 12)
            {
                var to = new CellCoord(from.X + dx, from.Y);
                if (!world.Map.TryGetCell(to, out _) || PowerMobility.ObstacleM(world, from) > 0) continue;
                Place(world, s.Hero, from);
                if (PowerCommands.Use(world, s.Ctx, s.Hero, power.Id, null, to) is not { IsSuccess: true, Value.Applied: true }) continue;
                Assert.Equal(PowerAir.Tether, PowerMobility.AirOf(world, s.Hero)!.Kind);
                s.Fast(3000);
                Assert.Null(PowerMobility.AirOf(world, s.Hero));
                Assert.NotEqual(from, s.Hero.CurrentLocation);
                return;
            }
        }
        Assert.Fail($"{power.Id}: nenhum balanço sai na vila do menu");
    }
}
