using LivingWorld.Api.Multiverse;
using LivingWorld.Api.Players;
using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Extraordinary;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Multiverse.Incursions;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Engine;
using LivingWorld.Simulation.Multiverse;
using LivingWorld.Simulation.Multiverse.Incursions;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Lifecycle;
using LivingWorld.Simulation.Scheduling;
using Microsoft.Data.Sqlite;

namespace LivingWorld.Tests.Integration.Multiverse.Incursions;

/// <summary>#691: a colisão pelo hospedeiro de verdade: dois universos, um registro, um desfecho.</summary>
public class IncursionHostTests
{
    private const long DayMs = MultiverseHost.DayMs;
    private const string Player = "guardiao", Power = "power.fenda";

    /// <summary>Etapas de três dias cada, sem queda de casa nem deriva: o que o teste mede é o desfecho.</summary>
    internal static IncursionRules Short => IncursionRules.Default with
    {
        Causes = [.. IncursionRules.Default.Causes.Select(c => c.Kind == IncursionCauseKind.Being ? c with { UsePerYear = 0 } : c)],
        Stages = [.. IncursionRules.Default.Stages.Select(s => s with { Days = 3, Fall = 0, Burn = 0, CrossPerDay = 0 })],
        Relief = new() { StudyPerPersonDay = 0 },
        Debt = new() { LeadDays = 1 }, // o fim pedido vem na véspera; a reta final tem os testes dela
    };

    internal static MultiverseRules With(IncursionRules rules) => new()
    {
        Travel = new TravelRules { BaseDifficulty = 0, PerDecade = 0, FactWeight = 0, DriftDays = 0, Injury = 0 },
        Incursions = rules,
    };

    private static ExtraordinaryScenarioData Powers(params string[] effects) => new(true, [new PowerDescriptor(Power, "test", [.. effects], "Active", [], "Guaranteed", [], [], [], [])]);

    private static void Give(WorldState world, Npc npc) => world.UpsertExtraordinaryCarrier(new ExtraordinaryCarrierState(
        npc.Id, [Power], true, "active", new ExtraordinaryAppearanceState(1, "", ""), null, 1));

    private static Npc Embodied(MultiverseHost host)
    {
        var npc = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is > 20 and < 45);
        npc.MarkPlayerCharacter(Player);
        Assert.True(host.Gateway.Embody(Player, npc.Id, PossessionMode.Common));
        return npc;
    }

    private static Npc Body(MultiverseHost host) => PlayerCommands.ControlledBy(host.World, Player)!;

    /// <summary>Uma linha irmã, aberta e vivida até agora: nada fica devendo.</summary>
    private static Guid Sibling(MultiverseHost host)
    {
        var jump = host.Service.Jump(DayMs, enter: false, null, "admin");
        Assert.True(jump.Ok, jump.Error);
        var (home, line) = (host.Library.CurrentId, jump.Value!.Universe!.Id);
        host.Enter(line);
        host.Enter(home);
        return line;
    }

    private static IncursionView Ordered(MultiverseHost host, double? force = null, Guid? with = null)
    {
        var started = host.Service.StartIncursion(new StartIncursionRequest(with, Force: force));
        Assert.True(started.Ok, started.Error);
        return started.Value!;
    }

    /// <summary>O disco como uma queda neste instante o deixaria.</summary>
    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (string file in Directory.GetFiles(from).Where(f => !f.EndsWith("-shm", StringComparison.Ordinal))) // memória do SQLite, refeita ao abrir
        {
            using var source = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var copy = File.Create(Path.Combine(to, Path.GetFileName(file)));
            source.CopyTo(copy);
        }
    }

    private static IncursionView Only(MultiverseHost host) => Assert.Single(host.Service.Incursions());

    private static long Supply(WorldState world) => WorldEnding.Coin(world);

    /// <summary>O que o livro da moeda diz que entrou menos o que saiu: a queda dele é a perda registrada.</summary>
    private static long Ledger(WorldState world) => world.MoneyMinted.Amount - world.MoneyDestroyed.Amount;

    private static int Living(WorldState world) => world.AliveNpcIndex.Alive.Count;

    // --- gatilhos ---

    [Fact]
    public void Order_starts_one_with_the_cause_the_dates_and_both_sides_written()
    {
        using var host = new MultiverseHost(rules: With(Short));
        host.Live(3);
        Assert.Equal(409, host.Service.StartIncursion(new StartIncursionRequest()).Status); // sozinho, não há com quem
        var line = Sibling(host);
        Assert.Equal(404, host.Service.StartIncursion(new StartIncursionRequest(CauseId: "nada")).Status);
        Assert.Equal(400, host.Service.StartIncursion(new StartIncursionRequest(Force: 9)).Status);
        var view = Ordered(host);
        Assert.Equal([host.Library.CurrentId, line], view.Universes);
        Assert.Equal(("ordem", "order"), (view.CauseId, view.Cause.Kind));
        Assert.Equal((3 * DayMs, 12 * DayMs, "approach", 0.0), (view.StartMs, view.DeadlineMs, view.Stage, view.Progress));
        Assert.Equal("fusao", view.Outcomes.Single(o => o.Likely).Id);
        Assert.Contains(host.View(line).AnchorKinds, a => a == "incursion"); // a coleta não apaga quem colide
        Assert.Equal(409, host.Service.StartIncursion(new StartIncursionRequest()).Status); // uma por universo
        host.LiveWaiting(4);
        view = Only(host);
        Assert.Equal(("contact", 16), (view.Stage, view.Contact.Single(c => c.UniverseId == host.Library.CurrentId).Radius));
        Assert.Equal(["incursion.started", "incursion.stage", "incursion.stage"], host.Service.Timeline(null, 50)!.Events.Select(e => e.Kind).Where(k => k.StartsWith("incursion", StringComparison.Ordinal)));
    }

    /// <summary>Mandada às 10h, a colisão vem na virada do dia, e é essa a hora que o contrato promete: a tela acende a luz por ela. Nada diz antes que ela já veio.</summary>
    [Fact]
    public void One_ordered_in_the_middle_of_the_day_comes_at_the_hour_it_promised()
    {
        using var host = new MultiverseHost(rules: With(Short));
        host.Live(3);
        Sibling(host);
        host.LiveWaiting(0, hours: 10);
        var ordered = Ordered(host);
        Assert.Equal((3 * DayMs + 10 * (long)WorldMillis.PerHour, 13 * DayMs, false), (ordered.StartMs, ordered.DeadlineMs, ordered.Waiting));

        host.LiveWaiting(9, hours: 13); // os nove dias das etapas acabaram às 10h; falta uma hora para a virada
        var eve = Only(host);
        Assert.Equal((ordered.DeadlineMs, (long?)null, 1L, false), (eve.DeadlineMs, eve.EndedMs, eve.DaysLeft, eve.Waiting));
        Assert.True(eve.Progress < 1, $"{eve.Progress}");

        host.LiveWaiting(0, hours: 1);
        var end = Only(host);
        Assert.Equal((ordered.DeadlineMs, ordered.DeadlineMs), (end.DeadlineMs, end.EndedMs));
    }

    [Fact]
    public void Too_many_crossings_wear_the_boundary_until_it_yields_alone()
    {
        var rules = Short with { Threshold = 0.25 };
        using var host = new MultiverseHost(rules: With(rules) with { MaxUniverses = 40 });
        host.Live(2);
        for (int i = 0; i < 12 && host.Service.Incursions().Count == 0; i++)
        {
            Assert.True(host.Service.Jump(DayMs, enter: false, null, "admin").Ok);
            host.LiveWaiting(1);
        }
        var view = Only(host);
        Assert.Equal(("travessias", "wear"), (view.CauseId, view.Cause.Kind));
        Assert.True(view.Grip >= 0.25, $"{view.Grip}");
    }

    [Fact]
    public void Player_with_the_power_tears_it_and_without_it_nothing_happens()
    {
        using var host = new MultiverseHost(rules: With(Short), powers: Powers("multiverse.tear:60"));
        host.Live(3);
        Sibling(host);
        var me = Embodied(host);
        var by = host.Service.VoyagerOf(Player);
        Assert.Equal(403, host.Service.StartIncursion(new StartIncursionRequest(PlayerId: Player), by).Status);
        Assert.Empty(host.Service.Incursions());
        Give(host.World, me);
        var started = host.Service.StartIncursion(new StartIncursionRequest(PlayerId: Player), by);
        Assert.True(started.Ok, started.Error);
        Assert.Equal(("rasgador", me.Id.Value, me.Name, host.Library.CurrentId), (started.Value!.CauseId, started.Value.Cause.NpcId!.Value, started.Value.Cause.NpcName, started.Value.Cause.UniverseId!.Value));
        Assert.Equal((me.CurrentLocation.X, me.CurrentLocation.Y), (started.Value.Contact[0].X, started.Value.Contact[0].Y));
    }

    // --- desfechos ---

    [Fact]
    public void Merge_moves_everyone_and_the_accounts_of_people_and_coin_close()
    {
        using var host = new MultiverseHost(rules: With(Short), population: 20);
        host.Live(3);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        var view = Ordered(host);
        var there = host.Library.LoadDormant(line);
        var (people, coin) = (Living(host.World) + Living(there), Supply(host.World) + Supply(there));
        var couples = host.World.Npcs.Count(n => n.IsAlive && n.Spouse is { } s && host.World.FindNpc(s) is { IsAlive: true }) + there.Npcs.Count(n => n.IsAlive && n.Spouse is { } s && there.FindNpc(s) is { IsAlive: true });
        var families = host.World.Npcs.Where(n => n.IsAlive).Select(n => n.Household).Distinct().Count() + there.Npcs.Where(n => n.IsAlive).Select(n => n.Household).Distinct().Count();

        Assert.True(host.Service.EndIncursion(view.Id, "fusao").Ok);
        host.LiveFlight();

        view = Only(host);
        Assert.Equal(("ended", "merged"), (view.Stage, view.OutcomeKind));
        var lost = view.LostUniverseId!.Value;
        var kept = lost == home ? line : home;
        Assert.Equal(kept, host.Library.CurrentId); // o aberto é sempre um que existe
        var end = host.View(lost).Ended!;
        Assert.Equal((end.Population, 0), (end.Refugees, end.Dead));
        var gone = host.Library.LoadDormant(lost);
        Assert.Equal(0, Living(gone));
        Assert.Equal(people, Living(host.World));
        Assert.Equal(coin, Supply(host.World) + Supply(gone));
        Assert.Equal((Supply(gone), WorldEnding.Goods(gone)), (end.Coin, end.Goods));
        Assert.All(gone.Multiverse!.Absent, a => Assert.Null(a.InTransit)); // ninguém ficou no meio do caminho
        Assert.Equal(couples, host.World.Npcs.Count(n => n.IsAlive && n.Spouse is { } s && host.World.FindNpc(s) is { IsAlive: true }));
        Assert.Equal(families, host.World.Npcs.Where(n => n.IsAlive).Select(n => n.Household).Distinct().Count());
        Assert.Equal(409, host.Service.Enter(lost).Status); // ninguém entra onde nada mais existe
        var band = host.World.Multiverse!.Travelers.Select(t => t.Body).ToList();
        host.LiveWaiting(5); // e o mundo que ficou, com o dobro de gente, vive
        var fallen = band.Where(b => host.World.FindNpc(b)!.DeathDate is not null).Select(host.StoryOf).ToList(); // quem chega sem nada acha água, comida e teto
        Assert.True(!fallen.Any(l => l.Contains("Starvation", StringComparison.Ordinal) || l.Contains("Dehydration", StringComparison.Ordinal) || l.Contains("frio", StringComparison.Ordinal)), string.Join("\n", fallen));
        Assert.All(host.World.Npcs.Where(n => n.IsAlive), n => Assert.NotNull(n.Household));
    }

    [Fact]
    public void Destruction_kills_who_stays_with_a_cause_and_the_player_leaves_with_who_escapes()
    {
        var rules = Short with { Outcomes = [.. Short.Outcomes.Select(o => o.Kind == IncursionOutcomeKind.Destroyed ? o with { Escape = 0.4 } : o)] };
        using var host = new MultiverseHost(rules: With(rules), population: 24);
        host.Live(3);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        var me = Embodied(host);
        var (name, thirst) = (me.Name, 0);
        var view = Ordered(host);
        // o aberto é o menos estável: é ele que acaba
        host.Service.MendIncursion(view.Id, 0.01);
        Wear(host, home);
        var there = host.Library.LoadDormant(line);
        var (people, money, ledger) = (Living(host.World) + Living(there), Supply(host.World) + Supply(there), Ledger(host.World) + Ledger(there));

        Assert.True(host.Service.EndIncursion(view.Id, "destruicao").Ok);
        host.LiveWaiting(0, hours: MultiverseHost.Day - 1);
        Assert.Equal(home, host.Library.CurrentId);
        var doomed = host.World;
        host.LiveWaiting(0, hours: 1); // na virada quem joga já está do outro lado, antes de todos

        Assert.Equal((home, line), (Only(host).LostUniverseId!.Value, host.Library.CurrentId));
        var mine = Body(host);
        thirst = me.ThirstAt(doomed.CurrentDate.TotalHours);
        Assert.Equal((name, thirst, Player), (mine.Name, mine.ThirstAt(host.World.CurrentDate.TotalHours), mine.PlayerCharacterOf)); // a sede atravessa com o corpo
        host.LiveFlight();
        var end = host.View(home).Ended!;
        Assert.True(end is { Refugees: > 0, Dead: > 0 } && end.Population == end.Refugees + end.Dead, end.ToString());
        var gone = host.Library.LoadDormant(home);
        Assert.Equal(people, Living(host.World) + end.Dead);
        long lost = ledger - Ledger(host.World) - Ledger(gone);
        Assert.True(lost >= 0 && end.Coin >= 0, $"{lost} {end}");
        Assert.Equal(money, Supply(host.World) + Supply(gone) + lost);
        Assert.Equal(end.Dead, gone.Npcs.Count(n => n.DeathDate is { } d && d.TotalMilliseconds == end.AtMs));
        Assert.Equal(end.Refugees, host.World.Multiverse!.Travelers.Count);
        long arrived = host.World.CurrentDate.TotalHours;
        var order = host.Gateway.Execute(Player, new PlayerCommandRequest(PlayerCommandKind.Act, Action: ActionType.Eat)); // sem o catálogo de necessidades, um corpo conduzido só come e bebe quando mandam, com ou sem incursão (#908)
        Assert.True(order.Status == 200, order.Error);
        host.LiveWaiting(3);
        var after = host.World.FindNpc(mine.Id)!;
        Assert.True(Body(host) is not null, $"o corpo do jogador, chegado às {arrived}h: morte {after.DeathDate}, saúde {after.Health}, conduzido por {after.ControllerId}, sede ao sair {thirst}, sede {after.ThirstAt(host.World.CurrentDate.TotalHours)}, fome {after.HungerAt(host.World.CurrentDate.TotalHours)}; {host.StoryOf(mine.Id)}");
    }

    /// <summary>Marca o universo como o mais gasto, pelo ato de um viajante que convive com quem ele é ali.</summary>
    internal static void Wear(MultiverseHost host, Guid universe)
    {
        Assert.Equal(universe, host.Library.CurrentId);
        IncursionActs.Record(host.World, IncursionDeedKind.Wear, 0.3, "travessias");
        Assert.True(host.Service.MendIncursion(Only(host).Id, 0.01).Ok); // qualquer pedido leva os atos ao registro
    }

    /// <summary>#217 dentro da #691: morreu com a colisão em curso e um poder o trouxe de volta antes do fim. Ele foge como os outros, uma vez só, e a conta dos que acabaram ali fecha.</summary>
    [Fact]
    public void Who_dies_and_is_brought_back_during_the_collision_leaves_once_with_the_others()
    {
        using var host = new MultiverseHost(rules: With(Short), population: 20, powers: Powers("soul.restore:40", "soul.restore-within:720"));
        host.Live(3);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        var view = Ordered(host);
        Wear(host, home); // é o de cá que acaba
        host.LiveWaiting(2);
        TickContext Now() => new(host.World, host.World.Rng, host.World.Scheduler);
        var adults = host.World.Npcs.Where(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20).Take(2).ToList();
        var (dead, healer) = (adults[0].Id, adults[1].Id);
        NpcDeath.Apply(host.World, Now(), adults[0], WorldEventKind.Death, "incursao");
        host.LiveWaiting(1);
        Assert.False(host.World.FindNpc(dead)!.IsAlive);
        Give(host.World, host.World.FindNpc(healer)!);
        var cast = ExtraordinaryInvocationEngine.Invoke(host.World, Now(), new ExtraordinaryInvocation(host.World.NextEventId, healer, Power, dead));
        Assert.True(cast.IsSuccess, cast.Error);
        int living = Living(host.World);

        Assert.True(host.Service.EndIncursion(view.Id, "fusao").Ok);
        host.LiveFlight();

        Assert.Equal((home, line, "merged"), (Only(host).LostUniverseId!.Value, host.Library.CurrentId, Only(host).OutcomeKind));
        var end = host.View(home).Ended!;
        Assert.Equal((living, living, 0), (end.Population, end.Refugees, end.Dead));
        ulong seed = host.Library.Info(home)!.Seed;
        var here = Assert.Single(host.World.Multiverse!.Travelers, t => t.HomeSeed == seed && t.Home == dead);
        Assert.True(host.World.FindNpc(here.Body)!.IsAlive);
        var gone = host.Library.LoadDormant(home);
        Assert.Equal(0, Living(gone));
        Assert.Null(gone.FindNpc(dead)!.DeathDate); // partiu, não morreu de novo
        Assert.Empty(host.Service.Registry()!.Lost);
    }

    [Fact]
    public void Annihilation_ends_both_and_the_player_wakes_in_a_line_from_before()
    {
        using var host = new MultiverseHost(rules: With(Short), population: 16);
        host.Live(4);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        var name = Embodied(host).Name;
        var view = Ordered(host, force: 2);
        Assert.Equal("aniquilacao", view.Outcomes.Single(o => o.Likely).Id);
        Assert.True(host.Service.EndIncursion(view.Id, "aniquilacao").Ok);
        host.LiveFlight();

        Assert.NotNull(host.View(home).Ended);
        Assert.NotNull(host.View(line).Ended);
        var refuge = host.View(host.Library.CurrentId);
        Assert.True(refuge.Ended is null && refuge.ParentId == home, refuge.ToString());
        Assert.Equal(name, Body(host).Name);
        host.LiveWaiting(2);
        Assert.Contains(host.Service.Timeline(home, 50)!.Events, e => e.Kind == "incursion.ended"); // o que houve continua legível
    }

    /// <summary>Sem ninguém agir, o mundo parado vive o que deve e o prazo decide sozinho, com as etapas sentidas dos dois lados.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Deadline_settles_alone_and_the_waiting_universe_lived_the_same_stages()
    {
        using var host = new MultiverseHost(rules: With(Short));
        host.Live(3);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        Ordered(host, force: 0.25);
        host.LiveWaiting(8);
        Assert.Equal("overlap", Only(host).Stage);
        host.LiveWaiting(2);
        var view = Only(host);
        Assert.Equal(("scarred", (Guid?)null, home), (view.OutcomeKind, view.LostUniverseId, host.Library.CurrentId));
        Assert.True(host.World.Multiverse!.Incursions!.Single() is { Over: true, ScarUntilMs: not null, Told: 3 });
        host.Enter(line);
        Assert.True(host.World.Multiverse!.Incursions!.Single() is { Over: true, ScarUntilMs: not null, Told: 3 });
        Assert.Contains(host.World.CanonicalMemories, m => m.Content.Contains("cicatriz", StringComparison.Ordinal));
    }

    /// <summary>Aceite da #691: tirar a causa a tempo evita a colisão, 10 de 10 sementes, contra o par em que ninguém age.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Removing_the_cause_in_time_averts_it_in_ten_of_ten_seeds_against_the_pair_where_nobody_acts()
    {
        for (ulong seed = 1; seed <= 10; seed++)
        {
            foreach (bool acts in new[] { true, false })
            {
                using var host = new MultiverseHost(rules: With(Short), powers: Powers("multiverse.tear:60"), seed: seed);
                host.Live(3);
                Sibling(host);
                var tearer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is >= 16 and < 70);
                Give(host.World, tearer);
                Assert.True(IncursionActs.Tear(host.World, new(host.World, host.World.Rng, host.World.Scheduler), tearer).Value);
                host.LiveWaiting(2);
                Assert.Equal("rasgador", Only(host).CauseId);
                if (acts) LivingWorld.Simulation.Population.Lifecycle.NpcDeath.Apply(host.World, new(host.World, host.World.Rng, host.World.Scheduler), tearer, WorldEventKind.Death, "teste");
                host.LiveWaiting(10);
                var view = Only(host);
                Assert.True((view.OutcomeKind == "averted") == acts && (view.LostUniverseId is null) == acts, $"semente {seed}, agiu {acts}: {view.OutcomeKind}");
            }
        }
    }

    /// <summary>#695: quem rasga a fronteira no mundo vê o outro universo na hora cheia seguinte, sem esperar a virada do dia.</summary>
    [Fact]
    public void A_tear_made_in_the_world_starts_the_collision_within_the_hour()
    {
        using var host = new MultiverseHost(rules: With(Short), powers: Powers("multiverse.tear:60"));
        host.Live(3);
        Sibling(host);
        host.LiveHours(5, wait: true);
        Assert.Empty(host.Service.Incursions());
        var tearer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is >= 16 and < 70);
        Give(host.World, tearer);
        Assert.True(IncursionActs.Tear(host.World, new(host.World, host.World.Rng, host.World.Scheduler), tearer).Value);
        host.LiveHours(1, wait: true);
        Assert.Equal("rasgador", Only(host).CauseId);
        Assert.NotNull(IncursionActs.Ongoing(host.World));
    }

    /// <summary>O mesmo rasgo no laço do mundo: ele se grava ao lado do relógio, e uma queda antes de o save entrar no banco reabre sem o rasgo e sem a colisão, os dois juntos.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_tear_in_the_loop_is_saved_beside_the_clock_with_the_registry_behind_it(bool saved)
    {
        string directory = Directory.CreateTempSubdirectory("lw-rasgo-").FullName, crashed = directory + "-queda";
        var host = new MultiverseHost(directory, With(Short), powers: Powers("multiverse.tear:60"));
        try
        {
            host.Live(3);
            Sibling(host);
            host.LiveHours(5, wait: true);
            var tearer = host.World.Npcs.First(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) is >= 16 and < 70);
            Give(host.World, tearer);
            host.Library.Save(host.World);
            Assert.True(IncursionActs.Tear(host.World, new(host.World, host.World.Rng, host.World.Scheduler), tearer).Value);
            host.LiveWaiting(0, hours: 1, loop: true);
            Assert.Equal("rasgador", Only(host).CauseId);
            if (saved) host.Library.FinishDailySave(wait: true);
            Copy(directory, crashed);
            using var reopened = new MultiverseHost(crashed, With(Short), powers: Powers("multiverse.tear:60"));
            Assert.Equal(saved ? 1 : 0, reopened.Service.Incursions().Count);
            Assert.Equal(saved, IncursionActs.Ongoing(reopened.World) is not null);
        }
        finally
        {
            host.Dispose();
            Directory.Delete(directory, recursive: true);
            if (Directory.Exists(crashed)) Directory.Delete(crashed, recursive: true);
        }
    }

    /// <summary>Com o laço no ar, quem rasga a fronteira ouve que valeu antes de o save entrar no banco. Se o banco o recusa, o laço segue, o mundo se grava de novo, e a colisão está lá depois
    /// de uma queda: no mundo e no registro, ou em nenhum dos dois.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_started_incursion_survives_a_save_the_disk_refuses(bool midnight)
    {
        string directory = Directory.CreateTempSubdirectory("lw-recusa-").FullName, crashed = directory + "-queda", later = directory + "-depois";
        var host = new MultiverseHost(directory, With(Short));
        var heard = new MultiverseHost.Heard<LivingWorld.Api.Simulation.TickLoopService>();
        var loop = host.Loop(heard);
        try
        {
            host.Live(3, wait: true);
            var line = Sibling(host);
            host.LiveHours(midnight ? MultiverseHost.Day : 5, wait: true);
            host.Library.Save(host.World);
            var root = host.Service.Registry()!.RootId;
            host.Refuse(directory, root);
            host.Library.RefusedWait = TimeSpan.FromMilliseconds(50);
            host.Simulation.Pause();
            await loop.StartAsync(default);

            Assert.True(host.Service.StartIncursion(new StartIncursionRequest(line)).Ok);
            await Until(() => heard.Errors.Count > 1, "o banco não recusou");
            lock (host.Library.Gate) Copy(directory, crashed);
            host.Simulation.SetSpeed(100);
            host.Simulation.Resume();
            long before = host.World.CurrentDate.TotalHours;
            await Until(() => host.World.CurrentDate.TotalHours > before + 5, "o laço parou com a recusa");
            host.Simulation.Pause();
            MultiverseHost.Accept(directory, root);
            await Until(() =>
            {
                lock (host.Library.Gate) return host.Library.Info(host.Library.CurrentId)!.CurrentDate > before; // um save tirado com o mundo ainda andando também serve: é depois do pedido
            }, "o mundo não se gravou de novo");
            await loop.StopAsync(default);
            host.Library.Settling!();
            lock (host.Library.Gate) Copy(directory, later);

            foreach (var (where, kept) in new[] { (crashed, false), (later, true) })
            {
                MultiverseHost.Accept(where, root);
                using var reopened = new MultiverseHost(where, With(Short));
                Assert.Equal((kept ? 1 : 0, kept), (reopened.Service.Incursions().Count, IncursionActs.Ongoing(reopened.World) is not null));
            }
        }
        finally
        {
            await loop.StopAsync(default);
            host.Dispose();
            foreach (string where in new[] { directory, crashed, later })
                if (Directory.Exists(where)) Directory.Delete(where, recursive: true);
        }

        async Task Until(Func<bool> done, string why)
        {
            for (int left = 1000; !done(); left--)
            {
                Assert.True(left > 0, $"{why}; gravado na hora {host.Library.Info(host.Library.CurrentId)!.CurrentDate}, mundo na {host.World.CurrentDate.TotalHours}; {heard.Errors.Count} recusas, a última: {heard.Errors.LastOrDefault()}");
                await Task.Delay(10);
            }
        }
    }

    /// <summary>O banco recusa uma vez o save do universo parado, no dia em que alguém de lá remendou a fenda: o dia se refaz do disco, e o remendo conta uma vez, como se nada tivesse falhado.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void An_act_of_a_day_lived_again_after_a_refused_save_counts_once()
    {
        var rules = Short with
        {
            Stages = [.. Short.Stages.Select(s => s with { Days = 6 })],
            Relief = new() { StudyPerPersonDay = 0, MendPerDay = 1 },
            Debt = new() { WaitDays = 1, LeadDays = 1 },
        };
        var (sound, failed) = (Tell(refused: false), Tell(refused: true));
        Assert.True(sound.Mended > 0);
        Assert.Equal(sound, failed);

        (double Mended, int Told, long LivedToMs, string Hash) Tell(bool refused)
        {
            string directory = Directory.CreateTempSubdirectory("lw-ato-").FullName;
            var host = new MultiverseHost(directory, With(rules), powers: Powers("multiverse.mend:1"));
            try
            {
                foreach (var npc in host.World.Npcs.Where(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20)) Give(host.World, npc);
                host.Live(3, wait: true);
                var line = Sibling(host);
                Ordered(host, force: 5, with: line);
                Calm(4);
                long lived = host.View(line).SimulatedToMs;
                if (refused) host.Refuse(directory, line);
                Calm(1);
                Assert.Equal(refused, host.View(line).SimulatedToMs == lived); // o dia recusado ficou por viver
                if (refused)
                {
                    Assert.Contains(host.Service.Registry()!.Incursions!.Unsaved!, u => u.Universe == line && u.Acts.Count > 0);
                    host.Accept(directory);
                }
                Calm(6);
                var record = host.Service.Registry()!.Incursions!.Records.Single();
                host.Enter(line);
                return (Math.Round(record.Mended, 6), host.Service.Registry()!.Journal.Count(e => e.Kind == "incursion.mended"), host.World.CurrentDate.TotalMilliseconds, WorldSnapshot.CanonicalHash(host.World));
            }
            finally
            {
                host.Dispose();
                Directory.Delete(directory, recursive: true);
            }

            void Calm(int days) => host.LiveWaiting(days, () => host.Service.Remove(Guid.NewGuid())); // cada fatia acaba antes do dia seguinte
        }
    }

    /// <summary>O mesmo universo, aberto pelo menu antes de a fatia seguinte o refazer. Se o save falhou, o remendo do dia revivido já estava na conta; se alguém voltou de propósito a um save anterior, o dia
    /// é outra história, e o remendo dela conta.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Speed", "Slow")]
    public void An_act_lived_again_by_who_loads_the_universe_counts_again_only_from_an_older_save(bool refused)
    {
        var rules = Short with
        {
            Stages = [.. Short.Stages.Select(s => s with { Days = 6 })],
            Relief = new() { StudyPerPersonDay = 0, MendPerDay = 1 },
            Debt = new() { WaitDays = 1, LeadDays = 1 },
        };
        string directory = Directory.CreateTempSubdirectory("lw-abre-").FullName;
        var host = new MultiverseHost(directory, With(rules), powers: Powers("multiverse.mend:1"));
        try
        {
            foreach (var npc in host.World.Npcs.Where(n => n.IsAlive && n.AgeYears(host.World.CurrentDate) > 20)) Give(host.World, npc);
            host.Live(3, wait: true);
            var line = Sibling(host);
            Ordered(host, force: 5, with: line);
            Calm(4);
            long lived = host.View(line).SimulatedToMs / WorldMillis.PerHour;
            var before = Mends();
            if (refused) host.Refuse(directory, line);
            Calm(1);
            var once = Mends();
            Assert.True(once.Told > before.Told, "ninguém remendou no dia");
            int counted = host.Service.Registry()!.Incursions!.Unsaved?.Single(u => u.Universe == line).Acts.Count ?? 0; // do dia que não se gravou
            Assert.Equal(refused, counted > 0);
            if (refused) host.Accept(directory);
            else host.GoBack(directory, line, lived);

            Assert.True(host.Library.Load(line, host.Host, host.Simulation, host.ClockFor));
            host.Library.Opened!();
            Assert.Equal((line, lived), (host.Library.CurrentId, host.World.CurrentDate.TotalHours));
            Assert.Equal(once, Mends()); // abrir não conta nada
            long acts = host.World.Multiverse!.Acts;
            host.LiveWaiting(0, hours: MultiverseHost.Day - 1);
            host.Library.Settling!();
            lock (host.Library.Gate) // #1395: a virada põe a fatia do outro universo a correr, e lá também se remenda: com o portão preso, a conta é só do dia vivido aqui
            {
                host.LiveWaiting(0, hours: 1);
                int mended = (int)(host.World.Multiverse!.Acts - acts);
                Assert.True(mended > counted, $"{mended} {counted}");
                Assert.Equal(once.Told + mended - counted, Mends().Told);
            }
        }
        finally
        {
            host.Dispose();
            Directory.Delete(directory, recursive: true);
        }

        void Calm(int days) => host.LiveWaiting(days, () => host.Service.Remove(Guid.NewGuid()));
        (double Mended, int Told) Mends() => (Math.Round(host.Service.Registry()!.Incursions!.Records.Single().Mended, 6), host.Service.Registry()!.Journal.Count(e => e.Kind == "incursion.mended"));
    }

    [Fact]
    public void Mending_before_the_overlap_averts_it_and_the_strain_is_spent()
    {
        using var host = new MultiverseHost(rules: With(Short));
        host.Live(3);
        var line = Sibling(host);
        var view = Ordered(host);
        host.LiveWaiting(1);
        Assert.Equal(404, host.Service.MendIncursion("incursion-99", null).Status);
        var mended = host.Service.MendIncursion(view.Id, null).Value!;
        Assert.Equal(("averted", 0.0), (mended.OutcomeKind, mended.Grip));
        Assert.Null(IncursionActs.Ongoing(host.World));
        Assert.Equal(409, host.Service.MendIncursion(view.Id, null).Status);
        host.Enter(line); // o outro lado fica sabendo quando a data dele chega lá
        Assert.Null(IncursionActs.Ongoing(host.World));
    }

    // --- a queda no fim e a dívida ---

    /// <summary>O processo cai com o fim já gravado e o universo aberto ainda sendo o que acabou: reaberto, quem joga está no refúgio, dono do corpo com que chegou.</summary>
    [Theory]
    [InlineData("fusao", 1.0)]
    [InlineData("aniquilacao", 2.0)]
    public void Crash_after_the_end_and_before_the_move_reopens_where_the_people_went(string outcome, double force)
    {
        string directory = Directory.CreateTempSubdirectory("lw-queda-").FullName;
        var host = new MultiverseHost(directory, With(Short), population: 14);
        try
        {
            host.Live(4);
            var home = host.Library.CurrentId;
            if (outcome == "aniquilacao") Assert.True(host.Service.Jump(DayMs, enter: false, "outra", "admin").Ok); // outra filha de antes: não é o refúgio
            var line = Sibling(host);
            var name = Embodied(host).Name;
            var view = Ordered(host, force, line);
            Wear(host, home); // o aberto é o que acaba
            host.FailSwitch = true;
            Assert.True(host.Service.EndIncursion(view.Id, outcome).Ok);
            host.LiveWaiting(1);
            Assert.True(host.Service.CurrentJob is { Failed: true });
            Assert.Equal(home, host.Library.CurrentId);
            Assert.True(Only(host) is { Stage: "ended" } over && over.LostUniverseId is not null); // decidido e gravado

            host.Dispose();
            host = new MultiverseHost(directory, With(Short));
            var refuge = host.View(host.Library.CurrentId);
            Assert.True(refuge.Ended is null && refuge.Id != home && refuge.Name != "outra", refuge.ToString());
            if (outcome == "fusao") Assert.Equal(line, refuge.Id);
            var mine = Assert.Single(host.World.Npcs, n => n.PlayerCharacterOf == Player);
            Assert.Equal((name, (string?)null, true), (mine.Name, mine.ControllerId, mine.IsAway)); // ninguém está do outro lado ainda: ele espera fora do mundo
            Assert.True(host.Gateway.Embody(Player, mine.Id, PossessionMode.Common));
            Assert.True(mine.IsAlive);
            host.LiveFlight();
            Assert.Equal(host.View(home).Ended!.Refugees, host.World.Multiverse!.Travelers.Count(t => t.HomeSeed == host.Library.Info(home)!.Seed));
            int universes = host.Service.Universes().Count;
            host.LiveWaiting(2);

            host.Dispose(); // e nada se cumpre duas vezes
            host = new MultiverseHost(directory, With(Short));
            Assert.Equal((refuge.Id, universes), (host.Library.CurrentId, host.Service.Universes().Count));
            Assert.Single(host.World.Npcs, n => n.PlayerCharacterOf == Player);
        }
        finally { host.Dispose(); Directory.Delete(directory, true); }
    }

    /// <summary>A mesma falha sem o processo cair: a virada do dia seguinte leva quem joga, que segue conduzindo.</summary>
    [Fact]
    public void Ended_universe_left_open_is_left_at_the_next_day_and_the_player_keeps_the_body()
    {
        using var host = new MultiverseHost(rules: With(Short), population: 14);
        host.Live(3);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        var name = Embodied(host).Name;
        var view = Ordered(host);
        Wear(host, home);
        host.FailSwitch = true;
        host.Service.EndIncursion(view.Id, "fusao");
        host.LiveWaiting(1);
        Assert.Equal(home, host.Library.CurrentId);
        host.FailSwitch = false;
        host.LiveWaiting(1);
        Assert.Equal((line, name), (host.Library.CurrentId, Body(host).Name));
    }

    /// <summary>Quem saiu do jogo antes do fim tem o personagem fora do mundo: ele também escapa.</summary>
    [Fact]
    public void Character_waiting_out_of_the_world_for_its_player_escapes_and_goes_on_waiting()
    {
        using var host = new MultiverseHost(rules: With(Short with { Outcomes = [.. Short.Outcomes.Select(o => o.Kind == IncursionOutcomeKind.Destroyed ? o with { Escape = 0 } : o)] }), population: 14);
        host.Live(3);
        var home = host.Library.CurrentId;
        Sibling(host);
        var me = Embodied(host);
        host.Gateway.ReleaseBodiesOnOpen();
        Assert.True(me.IsAway);
        var view = Ordered(host);
        Wear(host, home);
        host.Service.EndIncursion(view.Id, "destruicao");
        host.LiveFlight();
        Assert.NotEqual(home, host.Library.CurrentId);
        var mine = Assert.Single(host.World.Npcs, n => n.PlayerCharacterOf == Player);
        Assert.Equal((me.Name, true), (mine.Name, mine.IsAway));
        var spot = mine.CurrentLocation;
        host.LiveWaiting(30); // o dono não voltou: ninguém o vê, e o corpo dele não anda
        Assert.True(mine is { IsAway: true, DeathDate: null } && mine.CurrentLocation == spot);
        int age = mine.AgeYears(host.World.CurrentDate);
        Assert.True(host.Gateway.Embody(Player, mine.Id, PossessionMode.Common));
        Assert.True(mine.IsAlive && mine.AgeYears(host.World.CurrentDate) <= age);
    }

    private static MultiverseRules Owing(int perDay, int waitDays = 2) =>
        With(Short with { Debt = new() { WaitDays = waitDays, LeadDays = 1 } }) with { CatchUpMaxDays = perDay };

    /// <summary>Uma linha aberta no segundo dia e nunca mais visitada: nasce sem dever nada (o "agora" dela é o instante em que divergiu) e passa a dever um dia por dia vivido aqui.</summary>
    private static Guid Forgotten(MultiverseHost host, int days)
    {
        host.Live(2);
        var line = host.Service.Jump(DayMs, enter: false, null, "admin").Value!.Universe!.Id;
        Assert.Equal(0, Owes(host, line));
        host.Live(days);
        Assert.Equal(days, Owes(host, line));
        return line;
    }

    private static long Owes(MultiverseHost host, Guid universe) => (host.View(universe).NowMs - host.View(universe).SimulatedToMs) / DayMs;

    [Fact]
    [Trait("Speed", "Slow")]
    public void Long_debt_is_lived_in_slices_during_the_stages_and_the_end_comes_on_time()
    {
        using var host = new MultiverseHost(rules: Owing(perDay: 30));
        var line = Forgotten(host, 60);
        var ordered = Ordered(host, with: line);
        long deadline = ordered.DeadlineMs;
        Assert.False(ordered.Owing); // deve 60 dias, mas a 30 por dia chega a tempo
        host.Service.Remove(Guid.NewGuid()); // um pedido qualquer espera a fatia do dia
        long before = Owes(host, line), most = 0;
        host.LiveWaiting(8, () =>
        {
            host.Service.Remove(Guid.NewGuid());
            long owes = Owes(host, line);
            (most, before) = (Math.Max(most, before + 1 - owes), owes);
        });
        Assert.True(most is > 0 and <= 30, $"{most} dias numa fatia");
        Assert.True(Owes(host, line) <= 3, $"{Owes(host, line)} dias devidos na véspera");
        var eve = Only(host);
        Assert.Equal(((long?)null, 1L, false), (eve.EndedMs, eve.DaysLeft, eve.Owing)); // o último dia ainda conta como um, mas nada segura a colisão
        host.LiveWaiting(1);
        Assert.Equal(deadline, Only(host).EndedMs);
    }

    /// <summary>Não cabe: a colisão espera o outro lado, um dia de cada vez, e acaba quando ele chega.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Debt_that_does_not_fit_makes_the_collision_wait_and_cancelling_only_delays_it()
    {
        using var host = new MultiverseHost(rules: Owing(perDay: 4));
        var line = Forgotten(host, 60);
        var ordered = Ordered(host, with: line);
        long deadline = ordered.DeadlineMs;
        Assert.True(ordered.Owing);
        Assert.Equal(20, ordered.DaysLeft); // 60 devidos, 2 podem esperar: 4 por dia contra 1 do relógio
        host.LiveWaiting(10);
        var view = Only(host);
        Assert.Equal(("overlap", (long?)null), (view.Stage, view.EndedMs));
        Assert.True(view.Waiting && view.Owing && view.DeadlineMs > deadline, $"{view.DeadlineMs} {deadline} {view.Owing}");
        // A fatia pode acabar sozinha entre a leitura e o pedido: a recusa só vale se ela de fato acabou.
        if (host.Service.CurrentJob is { Done: false, Stage: "catchingUp" } slice && host.Service.Cancel(slice.JobId, Player) is { Ok: false } refused)
            Assert.False(host.Service.CurrentJob is { Done: false } now && now.JobId == slice.JobId, $"recusou parar uma fatia que ainda anda: {refused.Error}");
        bool? dawn = null;
        for (int day = 0; day < 40 && Only(host) is { EndedMs: null }; day++)
        {
            host.Service.Remove(Guid.NewGuid()); // a fatia de hoje acaba e entra no registro no meio do dia
            view = Only(host);
            Assert.Equal(dawn ?? view.Owing, view.Owing); // e isso não muda a resposta
            host.LiveWaiting(1);
            Assert.Equal(!view.Owing, Only(host).EndedMs is not null); // o que a véspera disse é o que a virada fez
            dawn = Only(host).Owing;
        }
        Assert.Equal((false, 1L), (view.Owing, view.DaysLeft)); // no dia em que ela vem, a tela já sabe que vem
        view = Only(host);
        Assert.Equal("merged", view.OutcomeKind);
        Assert.True(view.EndedMs > deadline);
    }

    /// <summary>Quem joga está num terceiro universo: os dois da incursão devem, e dividem o trabalho do dia.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Two_universes_in_debt_share_the_work_of_the_day()
    {
        using var host = new MultiverseHost(rules: With(Short with { Debt = new() { WaitDays = 2, SlicePersonDays = 8 * 12, WorldPeople = 0, LeadDays = 1 } }));
        var home = host.Library.CurrentId;
        var line = Forgotten(host, 60);
        var third = host.Service.Jump(DayMs, enter: false, "terceira", "admin").Value!.Universe!.Id;
        Ordered(host, with: line);
        host.Enter(third);
        Assert.Equal(third, host.Library.CurrentId);
        long[] before = [Owes(host, home), Owes(host, line)], total = [0, 0];
        host.LiveWaiting(7, () =>
        {
            host.Service.Remove(Guid.NewGuid());
            long[] now = [Owes(host, home), Owes(host, line)], lived = [before[0] + 1 - now[0], before[1] + 1 - now[1]];
            if (lived[0] > 0) Assert.True(lived[1] is > 0 and <= 5, $"{lived[1]} dias da linha no dia em que a outra vive {lived[0]}");
            for (int i = 0; i < 2; i++) (before[i], total[i]) = (now[i], total[i] + lived[i]);
        });
        Assert.True(total[0] > 0 && total[1] > 0, $"{total[0]} e {total[1]}");
    }

    /// <summary>O menu abre um universo que já acabou: quem joga vai para onde a gente dele foi, e não para um mundo morto.</summary>
    [Fact]
    public void Loading_an_ended_universe_from_the_menu_opens_the_refuge()
    {
        using var host = new MultiverseHost(rules: With(Short), population: 14);
        host.Live(3);
        var home = host.Library.CurrentId;
        var line = Sibling(host);
        var view = Ordered(host);
        Wear(host, home);
        host.Service.EndIncursion(view.Id, "fusao");
        host.LiveFlight();
        Assert.Equal(line, host.Library.CurrentId);
        Assert.True(host.Library.Load(home, host.Host, host.Simulation, host.ClockFor));
        Assert.Equal(home, host.Library.CurrentId);
        host.Library.Opened!(); // o que a rota /worlds/{id}/load chama
        Assert.Equal(line, host.Library.CurrentId);
    }

    [Theory]
    [InlineData(WorldMillis.HourTick, 9)]
    [InlineData(300_000, 4)] // o passo fino de quem joga
    [Trait("Speed", "Slow")]
    public void Slices_beside_the_open_world_tell_the_same_story_every_time(int deltaMs, int days)
    {
        string Tell(bool paced, bool loop = false)
        {
            using var host = new MultiverseHost(rules: Owing(perDay: 30));
            var line = Forgotten(host, 40);
            Ordered(host, with: line);
            host.LiveWaiting(days, () => host.Service.Universes(), paced, deltaMs, loop: loop); // olhar o registro no meio não muda nada
            host.Library.Closing!(); // a fatia chamada na última virada acaba antes da conta
            var view = Only(host);
            return $"{view.OutcomeKind} {view.EndedMs} {WorldSnapshot.CanonicalHash(host.World)} {string.Join(',', host.Service.Universes().Select(u => $"{u.Seed}:{u.SimulatedToMs}:{u.Ended?.Dead}"))}";
        }
        string story = Tell(paced: false);
        Assert.Equal(story, Tell(paced: true)); // a espera de cada hora muda só o ritmo
        Assert.Equal(story, Tell(paced: false, loop: true)); // e o save do dia ao lado do relógio, só a hora real em que a fatia começa
    }

    /// <summary>A colisão pedida à tarde e o fim pedido às dez da noite: o que eles põem ao lado do mundo começa na virada, com o dia inteiro pela frente, e a última hora daquele dia não
    /// espera nada. A história é a mesma em qualquer ritmo, com o save ao lado do relógio e reabrindo no meio.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void An_end_asked_late_in_the_day_waits_for_a_whole_day_and_tells_the_same_story()
    {
        string Tell(bool paced = false, bool loop = false, bool restart = false)
        {
            string directory = Directory.CreateTempSubdirectory("lw-tarde-").FullName;
            var host = new MultiverseHost(directory, With(Short));
            try
            {
                host.Live(3);
                var line = Sibling(host);
                host.LiveWaiting(0, hours: 14, paced: paced, loop: loop);
                Ordered(host, with: line);
                host.LiveWaiting(0, hours: 8, paced: paced, loop: loop);
                Assert.True(host.Service.EndIncursion(Only(host).Id, "aniquilacao").Ok);
                long asked = host.World.CurrentDate.TotalMilliseconds;
                Assert.Equal(asked + 26L * WorldMillis.PerHour, Only(host).DeadlineMs);
                host.LiveWaiting(0, hours: 1, paced: paced, loop: loop);
                if (loop) host.Library.FinishDailySave(wait: true);
                Assert.False(host.Library.Waits!()); // 23h: nada ao lado, nada a esperar
                if (restart)
                {
                    host.Library.Save(host.World);
                    host.Dispose();
                    host = new MultiverseHost(directory, With(Short));
                }
                host.LiveWaiting(4, hours: 1, paced: paced, loop: loop);
                host.Library.Closing!();
                var view = Only(host);
                Assert.Equal("ended", view.Stage);
                return $"{view.OutcomeId} {view.EndedMs} {host.Library.CurrentId == line} {WorldSnapshot.CanonicalHash(host.World)}";
            }
            finally
            {
                host.Dispose();
                Directory.Delete(directory, recursive: true);
            }
        }
        string story = Tell();
        Assert.Equal(story, Tell(paced: true));
        Assert.Equal(story, Tell(loop: true));
        Assert.Equal(story, Tell(restart: true));
    }

    /// <summary>Com gente passando pela fenda todo dia, para lá e para cá: esperar cada save ou deixá-lo correr ao lado dá o mesmo mundo, os mesmos viajantes e o mesmo diário.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void People_crossing_every_day_tell_the_same_story_with_the_save_beside_the_clock()
    {
        var walked = Short with { Stages = [.. Short.Stages.Select(s => s with { Days = 6, CrossPerDay = 1 })], Debt = new() { WaitDays = 1, LeadDays = 1 } };
        string Tell(bool loop)
        {
            using var host = new MultiverseHost(rules: With(walked), population: 30);
            host.Live(3);
            Ordered(host, with: Sibling(host));
            host.LiveWaiting(14, loop: loop);
            host.Library.Closing!();
            var registry = host.Service.Registry()!;
            Assert.True(registry.Crossings.Count > 3, $"passaram só {registry.Crossings.Count}");
            return string.Join('\n', registry.Journal.Select(e => $"{e.Kind} {e.Payload} {string.Join(',', e.Universes)}")
                .Concat(registry.Crossings.Select(c => $"{c.Id} {c.To} {c.ArrivesAtMs} {c.Waiting is null}")).Append(WorldSnapshot.CanonicalHash(host.World)));
        }
        Assert.Equal(Tell(loop: false), Tell(loop: true));
    }

    /// <summary>#691: o mundo inteiro espera a virada do dia. Três pessoas passam pela fenda na mesma virada em que a etapa muda, e ele é gravado uma vez só. No laço, essa vez é o
    /// save do dia: até ele entrar no banco o registro não sabe de ninguém, e uma queda ali reabre com os três em casa; depois dele, reabre com os três a caminho.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Day_turn_saves_the_open_world_once_however_many_cross(bool loop)
    {
        string directory = Directory.CreateTempSubdirectory("lw-virada-").FullName, crashed = directory + "-queda", later = directory + "-depois";
        var rules = With(Short);
        var host = new MultiverseHost(directory, rules);
        try
        {
            host.Live(3);
            var other = Sibling(host);
            Ordered(host, with: other);
            host.LiveWaiting(2, hours: MultiverseHost.Day - 1); // a segunda etapa começa na próxima virada
            int journal = host.Service.Registry()!.Journal.Count, alive = Living(host.World);
            var leaving = host.World.Npcs.Where(n => n is { IsAlive: true, ControllerId: null }).OrderBy(n => n.Id.Value).Take(3).Select(n => n.Id).ToArray();
            ulong seed = host.Library.Info(other)!.Seed;
            foreach (var npc in leaving) host.World.TouchMultiverse().Request(new CrossingRequest(npc, host.World.CurrentDate.TotalMilliseconds, "fenda", RiftTo: seed));
            host.Library.FinishDailySave(wait: true);

            int saves = 0;
            var saved = host.Library.Saved!;
            host.Library.Saved = (id, world) =>
            {
                if (ReferenceEquals(world, host.World)) saves++;
                saved(id, world);
            };
            lock (host.Library.Gate)
            {
                if (loop)
                {
                    host.LoopTick();
                    host.Library.SaveDaily(host.World); // o laço pede o mesmo save outra vez
                    Assert.Equal(0, saves);
                    Assert.DoesNotContain(host.Service.Registry()!.Crossings, c => c.To == other);
                    Copy(directory, crashed);
                    host.Library.FinishDailySave(wait: true);
                }
                else host.Host.Clock.Tick(host.World);
            }
            Assert.Equal(1, saves);
            Copy(directory, later);

            var registry = host.Service.Registry()!;
            Assert.Contains(registry.Journal.Skip(journal), e => e.Kind == "incursion.stage");
            Assert.Equal(3, registry.Crossings.Count(c => c.To == other && leaving.Contains(c.Person)));
            var absent = host.World.Multiverse!.Absent.Where(a => leaving.Contains(a.Home)).ToArray();
            Assert.Equal(3, absent.Length);
            Assert.All(absent, a => Assert.Null(a.InTransit)); // o registro já sabe deles
            Assert.Equal(alive - 3, Living(host.World));

            if (loop)
                using (var back = new MultiverseHost(crashed, rules))
                {
                    Assert.DoesNotContain(back.Service.Registry()!.Crossings, c => c.To == other);
                    Assert.All(leaving, npc => Assert.True(back.World.FindNpc(npc) is { IsAlive: true, DisappearedAtTick: null }));
                }
            using (var back = new MultiverseHost(later, rules))
            {
                Assert.Equal(3, back.Service.Registry()!.Crossings.Count(c => c.To == other && leaving.Contains(c.Person)));
                Assert.All(leaving, npc => Assert.NotNull(back.World.FindNpc(npc)!.DisappearedAtTick));
            }
        }
        finally
        {
            host.Dispose();
            foreach (string folder in new[] { directory, crashed, later }) if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }

    }

    /// <summary>O outro universo parou de andar: o aberto segue hora a hora, mais devagar, e só a última hora do dia espera por ele.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Open_world_goes_on_hour_by_hour_beside_a_stuck_slice_and_only_the_last_hour_waits()
    {
        using var host = new MultiverseHost(rules: Owing(perDay: 4));
        var line = Forgotten(host, 60);
        Ordered(host, with: line);
        host.LiveWaiting(1);
        host.Service.Remove(Guid.NewGuid()); // a fatia de hoje acaba antes
        lock (host.Library.Gate) // com o portão preso, a fatia de amanhã não abre o outro universo
        {
            for (int hour = 0; hour < MultiverseHost.Day; hour++) Hour(); // a virada chama a fatia
            for (int hour = 0; hour < MultiverseHost.Day - 1; hour++) Hour();
            var still = System.Diagnostics.Stopwatch.StartNew();
            while (still.ElapsedMilliseconds < 400)
            {
                Assert.True(host.Library.Waits!(), "a última hora passou à frente da fatia");
                Thread.Sleep(5);
            }
        }
        host.Service.Remove(Guid.NewGuid());
        Assert.False(host.Library.Waits!());
        host.LiveWaiting(1);

        void Hour()
        {
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (host.Library.Waits!())
            {
                Assert.True(waited.ElapsedMilliseconds < 5000, "o mundo aberto ficou preso à fatia");
                Thread.Sleep(1);
            }
            host.Host.Clock.Tick(host.World);
        }
    }

    /// <summary>No laço a fatia só começa quando o save da virada entra no banco. As horas já andam no passo dela antes disso: senão, no ritmo máximo, o dia acabaria num instante e a
    /// última hora esperaria a fatia inteira.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Hours_already_keep_pace_with_the_slice_while_the_day_save_is_pending()
    {
        using var host = new MultiverseHost(rules: Owing(perDay: 4));
        var line = Forgotten(host, 60);
        Ordered(host, with: line);
        host.LiveWaiting(1, hours: MultiverseHost.Day - 1);
        host.Library.Settling!();
        var leaving = host.World.Npcs.Where(n => n is { IsAlive: true, ControllerId: null }).OrderBy(n => n.Id.Value).First().Id;
        host.World.TouchMultiverse().Request(new CrossingRequest(leaving, host.World.CurrentDate.TotalMilliseconds, "fenda", RiftTo: host.Library.Info(line)!.Seed));
        lock (host.Library.Gate)
        {
            host.LoopTick();
            var opened = System.Diagnostics.Stopwatch.StartNew();
            int hours = 0;
            while (opened.ElapsedMilliseconds < 400) // ninguém confirma o save: a fatia ainda não pode começar
            {
                if (host.Library.Waits!()) Thread.Sleep(1);
                else
                {
                    host.LoopTick();
                    hours++;
                }
            }
            Assert.DoesNotContain(host.Service.Registry()!.Crossings, c => c.Person == leaving);
            Assert.InRange(hours, 1, 10); // anda, e não corre: uma hora dura ao menos 40 ms
            host.Library.FinishDailySave(wait: true);
        }
        Assert.Contains(host.Service.Registry()!.Crossings, c => c.Person == leaving);
        host.LiveWaiting(1);
    }

    /// <summary>Fechar, cair no meio da fatia do dia (na virada, ou às dez da manhã depois de um save), ou cair entre gravar o universo e gravar o registro: a colisão vem no mesmo dia, com o mesmo mundo.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Closing_or_crashing_during_a_slice_ends_the_same_as_never_closing()
    {
        static string Tell(string how)
        {
            string directory = Directory.CreateTempSubdirectory("lw-fatia-").FullName;
            var rules = Owing(perDay: 4);
            var host = new MultiverseHost(directory, rules);
            try
            {
                var line = Forgotten(host, 40);
                Ordered(host, with: line);
                host.LiveWaiting(2);
                if (how == "aberto") host.LiveWaiting(1);
                else
                {
                    for (int hour = 0; hour < MultiverseHost.Day - 1; hour++) Hour(host);
                    while (host.Library.Waits!()) Thread.Sleep(1);
                    string before;
                    string file = Assert.Single(Directory.GetFiles(directory, "*.multiverse.json"));
                    lock (host.Library.Gate) // com o portão preso, a fatia do dia fica em curso
                    {
                        host.Host.Clock.Tick(host.World);
                        host.Library.Save(host.World);
                        before = File.ReadAllText(file);
                        Assert.Contains("\"Slices\"", before, StringComparison.Ordinal);
                        if (how == "dez horas")
                        {
                            for (int hour = 0; hour < 10; hour++) Hour(host);
                            host.Library.Save(host.World);
                        }
                        if (how is "queda" or "dez horas") host.Library.Dispose();
                    }
                    host.Library.Closing!();
                    if (how is "fechado" or "registro")
                    {
                        Assert.DoesNotContain("\"Slices\"", File.ReadAllText(file), StringComparison.Ordinal);
                        host.Library.Close(host.World, error => throw error);
                    }
                    if (how == "registro") File.WriteAllText(file, before);
                    host = new MultiverseHost(directory, rules);
                    if (how == "dez horas")
                    {
                        while (host.World.CurrentDate.TotalHours % MultiverseHost.Day != 0) Hour(host);
                        host.Library.Save(host.World);
                    }
                }
                for (int day = 0; day < 40 && Only(host) is { EndedMs: null }; day++) host.LiveWaiting(1);
                host.Library.Settling!(); // o desfecho já se sabe, mas o universo que acaba ainda corre ao lado: a ficha dele só está pronta depois
                var view = Only(host);
                Assert.NotNull(view.EndedMs);
                return $"{view.OutcomeKind} {view.EndedMs} {WorldSnapshot.CanonicalHash(host.World)} {string.Join(',', host.Service.Universes().Select(u => $"{u.Seed}:{u.SimulatedToMs}:{u.Ended?.Dead}"))}";
            }
            finally { host.Dispose(); Directory.Delete(directory, true); }
        }

        static void Hour(MultiverseHost host)
        {
            while (host.Library.Waits!()) Thread.Sleep(1);
            host.Host.Clock.Tick(host.World);
        }

        string open = Tell("aberto");
        foreach (string how in new[] { "fechado", "queda", "dez horas", "registro" }) Assert.Equal($"{how}: {open}", $"{how}: {Tell(how)}");
    }

    /// <summary>#1060: o processo cai na virada do prazo, depois de o mundo entrar no banco e antes de o registro saber: reaberto, a colisão se refaz antes do primeiro tick, com o mesmo desfecho, a
    /// mesma data de fim e o mesmo mundo de quem nunca caiu.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public void Crash_at_the_deadline_between_the_world_and_the_registry_ends_on_the_same_day()
    {
        static (string Story, int Days) Tell(int? crashAt, bool broken = false)
        {
            string directory = Directory.CreateTempSubdirectory("lw-prazo-").FullName;
            var rules = With(Short);
            var host = new MultiverseHost(directory, rules);
            try
            {
                host.Live(4);
                var line = Sibling(host);
                Ordered(host, with: line);
                IncursionRecord Record() => host.Service.Registry()!.Incursions!.Records.Single();
                int days = 1;
                for (; days < (crashAt ?? 40); days++)
                {
                    host.LiveWaiting(1);
                    if (crashAt is null && Record() is { SettledElapsedMs: not null } or { EndedElapsedMs: not null }) break;
                }
                bool crash = crashAt is not null;
                if (crash) host.LiveWaiting(0, hours: MultiverseHost.Day - 1);
                host.Library.Settling!();
                if (crash) Assert.Null(Record().EndedElapsedMs);
                string file = Assert.Single(Directory.GetFiles(directory, "*.multiverse.json"));
                string before = File.ReadAllText(file);
                if (crash)
                {
                    lock (host.Library.Gate) // com o portão preso, nada do que vem depois da virada corre
                    {
                        host.Host.Clock.Tick(host.World);
                        host.Library.Dispose();
                    }
                    host.Library.Closing!();
                    File.WriteAllText(file, before);
                    if (broken) Break(directory, line);
                    host = new MultiverseHost(directory, rules);
                    host.Library.Closing!();
                    if (broken) return ($"{host.World.Name} {host.World.CurrentDate.TotalHours}", days);
                }
                var ended = Only(host);
                Assert.NotNull(ended.EndedMs); // sem tick nenhum depois de reabrir
                host.LiveWaiting(2);
                host.Library.Settling!();
                var view = Only(host);
                return ($"{view.OutcomeKind} {ended.EndedMs} {view.EndedMs} {WorldSnapshot.CanonicalHash(host.World)} {string.Join(',', host.Service.Universes().Select(u => $"{u.Seed}:{u.SimulatedToMs}:{u.Ended?.Dead}"))}", days);
            }
            finally { host.Dispose(); Directory.Delete(directory, true); }
        }

        var (story, days) = Tell(null);
        Assert.Equal(story, Tell(days).Story);
        Assert.StartsWith("Mundo de teste ", Tell(days, broken: true).Story, StringComparison.Ordinal); // #1437: o outro lado não abre, e o jogo liga assim mesmo
    }

    /// <summary>A gravação da linha parada passa a ser de outra versão do jogo; a do mundo aberto, no mesmo banco, fica boa.</summary>
    private static void Break(string directory, Guid line)
    {
        int branch = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(directory, $"{line:D}.json"))).RootElement.GetProperty("Line").GetProperty("Branch").GetInt32();
        using var connection = new SqliteConnection($"Data Source={Assert.Single(Directory.GetFiles(directory, "*.db"))};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE Snapshots SET CanonicalHash = 'outra-versao' WHERE BranchId = $branch";
        command.Parameters.AddWithValue("$branch", branch);
        Assert.True(command.ExecuteNonQuery() > 0);
    }

    // --- salvar no meio e determinismo ---

    private static MultiverseRules Waves(double escape) => With(Short with
    {
        Flight = new() { WavePeople = 5, WaveHours = 2 },
        Outcomes = [.. Short.Outcomes.Select(o => o.Kind == IncursionOutcomeKind.Destroyed ? o with { Escape = escape } : o)],
    });

    /// <summary>A cada hora da fuga, com quem chegou, quem está a caminho e quem morreu, a conta de quem vivia no universo que acabou fecha; ninguém está em dois lugares e nenhuma família se
    /// divide. Salvar e reabrir no meio, ou cair ali, dá a mesma conta e o mesmo mundo.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [Trait("Speed", "Slow")]
    public void Refugee_waves_account_for_everyone_at_every_hour_and_after_reopening_in_the_middle(bool openEnds)
    {
        string open = Tell("aberto");
        foreach (string how in new[] { "salvo", "queda" }) Assert.Equal($"{how}: {open}", $"{how}: {Tell(how)}");

        string Tell(string how)
        {
            string directory = Directory.CreateTempSubdirectory("lw-levas-").FullName;
            var rules = Waves(0.7);
            var host = new MultiverseHost(directory, rules, population: 30);
            try
            {
                host.Live(3);
                var line = Sibling(host);
                var view = Ordered(host);
                if (openEnds) Wear(host, host.Library.CurrentId);
                else IncursionActs.Record(host.World, IncursionDeedKind.Wear, 0, "travessias");
                Assert.True(host.Service.EndIncursion(view.Id, "destruicao").Ok);
                var arrivals = new SortedDictionary<long, int>();
                bool reopened = how == "aberto", done = false;
                for (int hour = 0; hour < 6 * MultiverseHost.Day && !done; hour++)
                {
                    host.LiveWaiting(0, hours: 1);
                    host.Library.Settling!();
                    var (onTheWay, landed) = Account(host);
                    if (landed > 0) arrivals[host.World.CurrentDate.TotalHours] = landed;
                    if (!reopened && onTheWay > 0 && landed > 0 && host.World.CurrentDate.TotalHours % 2 == 1)
                    {
                        if (how == "salvo") host.Library.Save(host.World);
                        host.Dispose();
                        host = new MultiverseHost(directory, rules);
                        host.Library.Settling!();
                        Account(host);
                        reopened = true;
                    }
                    done = Only(host).EndedMs is not null && host.Service.Registry()!.Crossings.All(c => c.Seat is null || c.Waiting is null) && landed > 0;
                }
                Assert.True(done && reopened, $"{how}: acabou {done}, reabriu {reopened}");
                Assert.True(arrivals.Values.Distinct().Count() > 2, "não houve levas");
                var end = host.View(Only(host).LostUniverseId!.Value).Ended!;
                Assert.Equal(openEnds, host.Library.CurrentId == line);
                while (host.World.CurrentDate.TotalHours % MultiverseHost.Day != 0) host.LiveWaiting(0, hours: 1);
                host.LiveWaiting(1);
                return $"{end} {WorldSnapshot.CanonicalHash(host.World)}";
            }
            finally { host.Dispose(); Directory.Delete(directory, true); }
        }

        static (int OnTheWay, int Landed) Account(MultiverseHost host)
        {
            var registry = host.Service.Registry()!;
            if (Only(host).LostUniverseId is not { } lost || host.View(lost).Ended is not { } end) return default;
            Assert.Equal(end.Population, end.Refugees + end.Dead);
            ulong seed = host.Library.Info(lost)!.Seed;
            var here = host.World.Multiverse!.Travelers.Where(t => t.HomeSeed == seed).Select(t => t.CrossingId).ToList();
            var flying = registry.Crossings.Where(c => c is { Seat: not null, Waiting: not null } && !here.Contains(c.Id)).ToList();
            Assert.Equal(here.Count, here.Distinct().Count());
            Assert.Equal(end.Refugees, here.Count + flying.Count);
            Assert.All(registry.Crossings.Where(c => c.Seat is not null).GroupBy(c => (c.Seat!.Wave, c.Seat.Family)), family => Assert.Single(family.Select(c => here.Contains(c.Id)).Distinct()));
            return (flying.Count, here.Count);
        }
    }

    /// <summary>Quem joga passa com a casa dele na própria virada, antes de todos; o que ficou acaba ao lado, e a hora em que cada leva chega sai do dado: nem o ritmo, nem o save ao lado
    /// do relógio, nem alguém olhando mudam a história.</summary>
    [Theory]
    [InlineData(WorldMillis.HourTick)]
    [InlineData(300_000)]
    [Trait("Speed", "Slow")]
    public void Refugee_waves_tell_the_same_story_at_any_pace_and_the_player_household_goes_first(int deltaMs)
    {
        string Tell(bool paced = false, bool loop = false, bool watched = false)
        {
            using var host = new MultiverseHost(rules: Waves(1), population: 30, history: HistoryRules.Default with { SkeletonSignificanceThreshold = 0.4 }); // o corte dos mundos criados pelo menu
            host.Live(3);
            var home = host.Library.CurrentId;
            var line = Sibling(host);
            var me = Embodied(host);
            int household = me.Household is { } h ? host.World.FindHousehold(h)!.Members.Count(m => host.World.FindNpc(m) is { IsAlive: true }) : 1;
            var view = Ordered(host);
            Wear(host, home);
            Assert.True(host.Service.EndIncursion(view.Id, "destruicao").Ok);
            Action? look = watched ? () => { host.Service.Universes(); host.Service.Incursions(); } : null;
            host.LiveWaiting(1, look, paced, deltaMs, loop: loop);
            if (loop) host.Library.FinishDailySave(wait: true);
            host.WaitCollision();
            Assert.Equal((line, me.Name), (host.Library.CurrentId, Body(host).Name));
            Assert.Equal(household, host.World.Multiverse!.Travelers.Count);
            Assert.Equal(household, host.World.FindHousehold(Body(host).Household!.Value)!.Members.Count);
            for (int day = 0; day < 3; day++) host.LiveWaiting(1, look, paced, deltaMs, loop: loop);
            host.Library.Closing!();
            var facts = host.World.Facts.Where(f => f.Kind == WorldEventKind.RefugeesArrived).ToList();
            Assert.True(facts.Count > 2 && facts.All(f => f.Payload.Split('|')[1] == view.Id), $"{facts.Count} levas");
            return $"{string.Join(' ', facts.Select(f => $"{f.Tick}:{f.Payload}"))} {host.View(home).Ended} {WorldSnapshot.CanonicalHash(host.World)}";
        }
        string story = Tell();
        Assert.Equal(story, Tell(paced: true));
        Assert.Equal(story, Tell(watched: true));
        Assert.Equal(story, Tell(loop: true));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void World_closed_in_the_middle_of_an_incursion_reopens_and_ends_the_same()
    {
        string Tell(bool restart)
        {
            string directory = Directory.CreateTempSubdirectory("lw-incursao-").FullName;
            var host = new MultiverseHost(directory, With(Short));
            try
            {
                host.Live(3);
                Sibling(host);
                Ordered(host);
                host.LiveWaiting(5);
                if (restart)
                {
                    host.Dispose();
                    host = new MultiverseHost(directory, With(Short));
                }
                Assert.Equal("contact", Only(host).Stage);
                host.LiveWaiting(6);
                var view = Only(host);
                return $"{view.OutcomeId} {view.EndedMs} {WorldSnapshot.CanonicalHash(host.World)}";
            }
            finally { host.Dispose(); Directory.Delete(directory, true); }
        }
        Assert.Equal(Tell(false), Tell(true));
    }

    /// <summary>A colisão guarda o nome do outro universo, e o mundo sem nome ganha um com a data de quem joga: com nome dado, o dia em que se joga não muda o mundo;
    /// sem nome, muda.</summary>
    [Fact]
    public void Same_collision_played_on_two_different_days_is_the_same_world()
    {
        Assert.Equal(Tell("Mundo de teste", 9), Tell("Mundo de teste", 10));
        var (one, other) = (Tell("", 9), Tell("", 10));
        Assert.NotEqual(one.Hash, other.Hash);
        Assert.Contains("09/12/2026", one.OtherName, StringComparison.Ordinal);
        Assert.Contains("10/12/2026", other.OtherName, StringComparison.Ordinal);

        static (string Hash, string OtherName) Tell(string name, int day)
        {
            using var host = new MultiverseHost(rules: With(Short), name: name, time: new Playing(day));
            host.Live(3);
            Sibling(host);
            Ordered(host);
            host.LiveWaiting(4);
            return (WorldSnapshot.CanonicalHash(host.World), Assert.Single(host.World.Multiverse!.Incursions!).OtherName);
        }
    }

    /// <summary>Quem joga está neste dia de dezembro de 2026, ao meio-dia de Londres.</summary>
    private sealed class Playing(int day) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, day, 12, 0, 0, TimeSpan.Zero);
    }

    /// <summary>Aceite da #691: mesmo par e mesmos atos, mesmo desfecho, em dois processos.</summary>
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Same_universes_and_same_acts_end_the_same_in_two_processes()
    {
        string[] runs = await Task.WhenAll(new[] { "none", "none", "mend" }.Select(act => Task.Run(() => HostProcess.Run($"incursion-hash 691 {act}"))));
        Assert.Equal(runs[0], runs[1]);
        Assert.StartsWith("merged;", runs[0], StringComparison.Ordinal);
        Assert.StartsWith("averted;", runs[2], StringComparison.Ordinal);
    }

    /// <summary>A história que o teste de dois processos conta: dois universos, uma ordem, e um ato (ou nenhum).</summary>
    internal static string Digest(ulong seed, string act)
    {
        using var host = new MultiverseHost(rules: With(Short), seed: seed);
        host.Live(3);
        Sibling(host);
        var view = Ordered(host);
        host.LiveWaiting(2);
        if (act == "mend") host.Service.MendIncursion(view.Id, null);
        host.LiveWaiting(10);
        view = Only(host);
        return $"{view.OutcomeKind};{view.EndedMs};{(view.LostUniverseId is { } lost ? host.View(lost).ParentId is null : null)};{WorldSnapshot.CanonicalHash(host.World)}";
    }
}
