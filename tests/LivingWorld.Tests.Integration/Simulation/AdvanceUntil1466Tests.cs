using System.Net;
using System.Net.Http.Json;
using LivingWorld.Api.Advance;
using LivingWorld.Api.Players;
using LivingWorld.Api.Simulation;
using LivingWorld.Api.World;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Multiverse;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Infrastructure.EventLog;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Hosting;
using LivingWorld.Simulation.Observation;
using LivingWorld.Simulation.Players;
using LivingWorld.Tests.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace LivingWorld.Tests.Integration.Simulation;

/// <summary>#1466: «Avançar até». O mundo é o do pulo; o que se prova aqui é onde ele para, quem pode pedir, o que acontece com o corpo de quem joga e o que o resumo conta.</summary>
public class AdvanceUntil1466Tests : IClassFixture<LivingWorldApiFactory>
{
    private readonly LivingWorldApiFactory _factory;
    private readonly TickLoopService _loop;
    private readonly SimulationHost _host;
    private readonly AdvanceService _advance;
    private readonly PlayerService _players;
    private readonly SavedWorldLibrary _library;
    private readonly BufferingWorldEventSink _sink;
    private readonly SteppingClock _time = new();

    /// <summary>Um relógio que anda meio milissegundo a cada leitura: no máximo, a fatia acaba.</summary>
    private sealed class SteppingClock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => _ticks += TimeSpan.TicksPerMillisecond / 2;
        public void Advance(TimeSpan by) => _ticks += by.Ticks;
    }

    public AdvanceUntil1466Tests(LivingWorldApiFactory factory)
    {
        _factory = factory;
        _loop = Of<TickLoopService>();
        _host = Of<SimulationHost>();
        _advance = Of<AdvanceService>();
        _players = Of<PlayerService>();
        _library = Of<SavedWorldLibrary>();
        _sink = Of<BufferingWorldEventSink>();
    }

    private T Of<T>() where T : notnull => _factory.Services.GetRequiredService<T>();
    private WorldState World => Of<WorldHost>().Current;

    private void Open(ulong seed, int people = 20)
    {
        _factory.ResetCanonicalWorld(seed, people);
        _sink.DrainAll(); // o que o teste anterior não gravou
        _library.Save(World); // o mundo aberto da biblioteca passa a ser este
        _loop.Clock = _advance.Clock = _time;
        _loop.LongRun = new LongRunOptions();
        _host.ResetRhythmOverrides();
        _host.Resume();
    }

    /// <summary>Roda o laço até o avanço deixar de andar, ou <paramref name="slices"/> fatias de 10 ms.</summary>
    private void Go(int slices = 200_000)
    {
        for (int i = 0; i < slices && _advance.Running; i++)
        {
            _time.Advance(TimeSpan.FromMilliseconds(10));
            if (_loop.RunLongSlice() is null) _loop.RunOneCycle();
        }
    }

    private AdvanceView Ask(AdvanceRequest request, string? player = null, bool admin = true)
    {
        var reply = _advance.Ask(request, player, admin);
        Assert.True(reply.Ok, reply.Error);
        return reply.View!;
    }

    private Npc Incarnate(string player, int skip = 0)
    {
        var npc = World.Npcs.Where(n => n.IsAlive && n.ControllerId is null && n.AgeYears(World.CurrentDate) is >= 20 and < 40).Skip(skip).First();
        Assert.True(_players.Incarnate(World, npc.Id, player, PossessionMode.Full).IsSuccess);
        return npc;
    }

    private long Days(int days) => World.CurrentDate.TotalMilliseconds + WorldMillis.FromHours(24L * days);

    [Fact]
    [Trait("Speed", "Slow")]
    public void It_stops_on_the_very_hour_and_the_world_is_the_one_of_the_skip()
    {
        Open(146601);
        long until = Days(40) + WorldMillis.FromHours(7);
        Assert.Equal("running", Ask(new AdvanceRequest(UntilMs: until, Stops: [])).Phase);
        Go();
        var view = _advance.View();
        Assert.Equal(("done", "arrived", until), (view.Phase, view.Ended, World.CurrentDate.TotalMilliseconds));
        string hash = WorldSnapshot.CanonicalHash(World);
        for (int i = 0; i < 20; i++) _loop.RunOneCycle();
        Assert.Equal(until, World.CurrentDate.TotalMilliseconds); // o resumo aberto segura o mundo
        Assert.True(_advance.Order("close", null, admin: true).Ok);

        _factory.ResetCanonicalWorld(146601);
        _host.FastForward(until / WorldMillis.PerHour);
        Assert.Equal(hash, WorldSnapshot.CanonicalHash(World));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_summary_counts_what_the_engine_told_and_the_chart_adds_up()
    {
        Open(146602, people: 100);
        var told = new List<WorldEvent>();
        Ask(new AdvanceRequest(Years: 1, Stops: []));
        var counting = _sink.Heard;
        _sink.Heard = evt => { told.Add(evt); counting!(evt); };
        long before = World.CurrentDate.TotalHours, people = AdvanceTally.PeopleOf(World);
        Go();
        var summary = _advance.View().Summary!;
        long Told(string source, params WorldEventKind[] kinds) => told.Count(e => e.SourceSystem == source && kinds.Contains(e.Kind));
        long Count(string id) => summary.Sections.SingleOrDefault(s => s.Id == id)?.Count ?? 0;

        long births = Told(YearEventTally.BirthSource, WorldEventKind.Birth), deaths = Told(YearEventTally.DeathSource, [.. AdvanceOptions.Deaths]);
        Assert.True(births > 0, "um ano sem nascer ninguém não prova nada");
        Assert.True(told.Count(e => e.Kind == WorldEventKind.Birth) >= births);
        Assert.Equal((births, deaths), (Count("births"), Count("deaths")));
        Assert.Equal((births, deaths), (summary.Chart.Sum(p => p.Births), summary.Chart.Sum(p => p.Deaths)));
        Assert.Equal(told.Count(e => e.Kind == WorldEventKind.BuildWorkDone || e.Kind == WorldEventKind.StreetWorkDone), Count("works"));
        Assert.Equal((people, AdvanceTally.PeopleOf(World)), (summary.PeopleBefore, summary.PeopleAfter));
        Assert.Equal(World.Calendar.HoursPerYear, World.CurrentDate.TotalHours - before);
        var born = summary.Sections.Single(s => s.Id == "births").Entries[0];
        Assert.StartsWith($"Nasceu {World.FindNpc(new NpcId(born.NpcId!.Value))!.Name}", born.Text);
        _advance.Order("close", null, admin: true);
    }

    [Fact]
    public void A_long_chart_joins_its_points_and_loses_nobody()
    {
        Open(146603);
        var options = new AdvanceOptions { ChartPoints = 10 };
        var tally = new AdvanceTally(World, options, _ => null).Begin();
        var baby = World.Npcs.First();
        for (int month = 0; month < 100; month++)
        {
            tally.Hear(new WorldEvent(World.CurrentDate.TotalHours, WorldEventKind.Birth, $"{baby.Id.Value}|-1|-1|1", 0, null, YearEventTally.BirthSource));
            _host.FastForward(1);
            tally.Sample();
        }
        var summary = tally.Close();
        Assert.InRange(summary.Chart.Count, 5, 12);
        Assert.Equal(100, summary.Chart.Sum(p => p.Births));
        Assert.Equal(options.EntriesPerSection, summary.Sections.Single().Entries.Count);
        Assert.Equal(100, summary.Sections.Single().Count);
    }

    [Fact]
    public void Until_my_child_is_born_stops_at_that_birth_and_at_no_other()
    {
        Open(146604);
        _loop.LongRun = new LongRunOptions { SliceMs = 0 }; // um tick por fatia
        var (me, other) = (World.Npcs.First(n => n.IsAlive), World.Npcs.Where(n => n.IsAlive).Skip(1).First());
        Ask(new AdvanceRequest(Happening: "child", PersonId: me.Id.Value, Stops: []));
        void Born(Npc mother, string source) => _sink.Record(new WorldEvent(World.CurrentDate.TotalHours, WorldEventKind.Birth, $"{other.Id.Value}|{mother.Id.Value}|-1|1", 0, null, source));
        Born(other, YearEventTally.BirthSource);
        Born(me, "FaunaSystem"); // um bicho com o mesmo número
        Go(3);
        Assert.True(_advance.Running, _advance.View().ToString());
        Born(me, YearEventTally.BirthSource);
        Go(1);
        var view = _advance.View();
        Assert.Equal(("done", "happened"), (view.Phase, view.Ended));
        Assert.StartsWith("Nasceu ", view.EndedText);
        _advance.Order("close", null, admin: true);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_death_of_someone_who_matters_stops_it_only_if_asked(bool asked)
    {
        Open(asked ? 146605ul : 146615ul);
        _loop.LongRun = new LongRunOptions { SliceMs = 0 };
        var me = Incarnate("p");
        var npc = World.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.Household is { } home && home == me.Household);
        var stranger = World.Npcs.First(n => n.IsAlive && n.Household != me.Household && n.Spouse != me.Id && n.Id != me.MotherId && n.Id != me.FatherId && n.MotherId != me.Id && n.FatherId != me.Id);
        try
        {
            Ask(new AdvanceRequest("p", UntilMs: Days(300), Stops: asked ? ["someone"] : []), "p");
            void Dies(Npc who) => _sink.Record(new WorldEvent(World.CurrentDate.TotalHours, WorldEventKind.Disease, $"{who.Id.Value}|gripe", 0, null, YearEventTally.DeathSource));
            Dies(stranger);
            Go(2);
            Assert.True(_advance.Running, _advance.View().ToString());
            Dies(npc);
            Go(2);
            Assert.Equal(!asked, _advance.Running);
            _advance.Order("stop", "p", admin: false);
            var view = _advance.View();
            Assert.Equal(asked ? "someone" : "stopped", view.Ended);
            Assert.Contains(view.Summary!.Sections.Single(s => s.Id == "deaths").Entries, e => e.Mine && e.NpcId == npc.Id.Value && e.Text.EndsWith("de doença"));
        }
        finally { Leave("p"); }
    }

    [Theory]
    [InlineData(AdvanceService.Live)]
    [InlineData(AdvanceService.Watch)]
    public void My_body_lives_on_its_own_and_comes_back_to_me_only_if_i_chose(string body)
    {
        Open(body == AdvanceService.Live ? 146606ul : 146616ul);
        var me = Incarnate("p");
        long born = me.BirthDate.TotalMilliseconds;
        try
        {
            var asked = Ask(new AdvanceRequest("p", UntilMs: Days(20), Stops: [], Body: body), "p", admin: false); // sozinho no mundo, sem ser administrador
            Assert.Equal("running", asked.Phase);
            Assert.True(me is { IsAlive: true, IsAway: false, ControllerId: null }, "o corpo devia seguir no mundo, sem ninguém o conduzindo");
            Of<PlayerCommandGateway>().SetHold("p", true); // a tela aberta não para o mundo
            Go();
            Of<PlayerCommandGateway>().SetHold("p", false);
            var seat = _advance.View().Players!.Single();
            Assert.Equal(born, me.BirthDate.TotalMilliseconds); // envelheceu os vinte dias: fora do mundo o nascimento é empurrado
            Assert.Equal(body == AdvanceService.Live ? "p" : null, me.ControllerId);
            Assert.Equal(body == AdvanceService.Live ? true : null, seat.Back);
            Assert.Contains(_players.Log.Records, r => r.Kind == PlayerCommandKind.LetLive && r.PlayerId == "p");
        }
        finally { Leave("p"); }
    }

    [Fact]
    public void With_others_in_the_world_everybody_must_agree()
    {
        Open(146607);
        Incarnate("a");
        Incarnate("b", 1);
        try
        {
            var request = new AdvanceRequest("a", UntilMs: Days(5), Stops: []);
            Assert.Equal("waiting", Ask(request, "a", admin: false).Phase);
            long now = World.CurrentDate.TotalMilliseconds;
            Assert.Equal(403, _advance.Answer("ninguém", true, null).Status);
            Assert.Equal("none", _advance.Answer("b", false, null).View!.Phase); // um não basta
            Assert.Equal(2, PlayerService.PlayersPresent(World));

            Ask(request, "a", admin: false);
            Assert.Equal("running", _advance.Answer("b", true, AdvanceService.Watch).View!.Phase);
            Go();
            Assert.Equal(now + WorldMillis.FromHours(24 * 5), World.CurrentDate.TotalMilliseconds);
            Assert.Equal([(true), null], _advance.View().Players!.OrderBy(p => p.PlayerId).Select(p => p.Back));

            Leave("a");
            Incarnate("a");
            Incarnate("b", 1);
            Assert.Equal("running", Ask(request with { UntilMs = Days(5) }).Phase); // o administrador não espera ninguém
        }
        finally
        {
            Leave("a");
            Leave("b");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Whoever_enters_a_body_ends_the_run_before_another_day_flies_by(bool same)
    {
        Open(same ? 146611ul : 146621ul);
        _loop.LongRun = new LongRunOptions { SliceMs = 0 };
        var me = Incarnate("a");
        try
        {
            Ask(new AdvanceRequest("a", Years: 10, Stops: []), "a", admin: false);
            Go(5);
            long at = World.CurrentDate.TotalMilliseconds;
            string who = same ? "a" : "b"; // quem assiste clica noutra pessoa, ou chega outro jogador
            var taken = Incarnate(who, 3);
            Assert.NotEqual(me.Id, taken.Id);
            Go(1);
            var view = _advance.View();
            Assert.Equal(("done", "joined", at), (view.Phase, view.Ended, World.CurrentDate.TotalMilliseconds));
            Assert.Contains(taken.Name, view.EndedText);
            Assert.Equal((!same, who), (view.Players!.Single().Back, taken.ControllerId));
            Assert.Equal(same ? null : "a", me.ControllerId);
            Assert.True(_advance.Order("close", who, admin: false).Ok);
            Assert.False(_host.Plan(World, _players).Long);
            Assert.Equal(RhythmMode.RealTime, _host.Plan(World, _players).Mode);
        }
        finally
        {
            Leave("a");
            Leave("b");
        }
    }

    [Fact]
    public void Whoever_has_a_body_may_stop_a_run_they_were_not_asked_about()
    {
        Open(146612);
        _loop.LongRun = new LongRunOptions { SliceMs = 0 };
        try
        {
            Ask(new AdvanceRequest(Years: 10, Stops: []));
            Go(3);
            Assert.Equal(403, _advance.Order("stop", "b", admin: false).Status);
            Incarnate("b");
            Assert.Equal("stopped", _advance.Order("stop", "b", admin: false).View!.Ended);
        }
        finally { Leave("b"); }
    }

    [Theory]
    [InlineData("hunger", "fome")]
    [InlineData("health", "saúde")]
    [InlineData("assault", "")]
    public void A_danger_to_any_of_the_bodies_stops_it_while_they_still_live(string what, string said)
    {
        Open(what switch { "hunger" => 146613ul, "health" => 146623ul, _ => 146633ul });
        _loop.LongRun = new LongRunOptions { SliceMs = 0 };
        Incarnate("a");
        var second = Incarnate("b", 1); // com dois corpos, o segundo também conta
        var stranger = World.Npcs.First(n => n.IsAlive && n.ControllerId is null);
        void Strike(Npc npc)
        {
            if (what == "hunger") npc.SetHunger(2, World.CurrentDate.TotalHours);
            else if (what == "health") npc.SetHealth(30);
            else _sink.Record(new WorldEvent(World.CurrentDate.TotalHours, WorldEventKind.Assault, $"{(npc == second ? stranger : second).Id.Value}|{npc.Id.Value}|ofensa|5|ferido|0|1", 0, null, "CrimeSystem"));
        }
        try
        {
            Assert.True(_advance.Options.Stops.Single(s => s.Id == "danger").On);
            Ask(new AdvanceRequest("a", UntilMs: Days(300), Stops: ["danger"]), "a");
            Go(2);
            Strike(stranger);
            Go(1);
            Assert.True(_advance.Running, _advance.View().ToString());
            Strike(second);
            Go(1);
            var view = _advance.View();
            Assert.Equal(("done", "danger"), (view.Phase, view.Ended));
            Assert.Contains(said, view.EndedText);
            Assert.True(second.IsAlive);
            Assert.Equal("b", second.ControllerId); // quem corre perigo o recebe a tempo de agir
        }
        finally
        {
            Leave("a");
            Leave("b");
        }
    }

    [Fact]
    public void A_danger_that_was_already_there_does_not_stop_it_and_looking_changes_nothing()
    {
        Open(146614);
        var me = Incarnate("p");
        me.SetHealth(40);
        try
        {
            Ask(new AdvanceRequest("p", UntilMs: Days(10), Stops: ["danger"]), "p");
            Go();
            Assert.Equal("arrived", _advance.View().Ended);
            string hash = WorldSnapshot.CanonicalHash(World);
            foreach (var npc in World.Npcs.Where(n => n.IsAlive)) CareWatch.Dangers(World, npc);
            Assert.Equal(hash, WorldSnapshot.CanonicalHash(World));
        }
        finally { Leave("p"); }
    }

    [Fact]
    public void Who_leaves_the_game_does_not_hold_the_request()
    {
        Open(146617);
        Incarnate("a");
        Incarnate("b", 1);
        try
        {
            var request = new AdvanceRequest("a", UntilMs: Days(5), Stops: []);
            Assert.Equal("waiting", Ask(request, "a", admin: false).Phase);
            _loop.RunOneCycle();
            Assert.Equal("waiting", _advance.Phase);
            _players.Logout(World, "b"); // era o único que faltava
            _loop.RunOneCycle();
            Assert.Equal("running", _advance.Phase);
            Leave("a");

            Incarnate("a");
            Incarnate("b", 1);
            Ask(request with { UntilMs = Days(5) }, "a", admin: false);
            _players.Logout(World, "a"); // quem pediu saiu: não há mais pedido
            _loop.RunOneCycle();
            Assert.Equal("none", _advance.Phase);
        }
        finally
        {
            Leave("a");
            Leave("b");
        }
    }

    [Fact]
    public void Pause_holds_the_world_and_who_vanishes_does_not_hold_it_forever()
    {
        Open(146608);
        _host.SetObserverSpeed(1);
        Ask(new AdvanceRequest(Years: 1, Stops: []));
        Go(5);
        Assert.Equal("paused", _advance.Order("pause", null, admin: true).View!.Phase);
        long at = World.CurrentDate.TotalMilliseconds;
        for (int i = 0; i < 5; i++) _loop.RunLongSlice();
        Assert.Equal(at, World.CurrentDate.TotalMilliseconds);
        Assert.Equal(403, _advance.Order("resume", "outro", admin: false).Status);

        _advance.Order("resume", null, admin: true);
        Go(40);
        Assert.True(World.CurrentDate.TotalMilliseconds > at);
        var view = _advance.View();
        Assert.True(view.LeftSeconds > 0 && view.Progress is > 0 and < 1, $"{view.LeftSeconds} {view.Progress}");

        _host.Pause(); // o administrador para o mundo por fora: a tela diz pausa, e continuar o solta
        Assert.Equal("paused", _advance.View().Phase);
        Assert.Equal("running", _advance.Order("resume", null, admin: true).View!.Phase);

        _advance.Order("pause", null, admin: true);
        _time.Advance(TimeSpan.FromMinutes(11));
        _loop.RunOneCycle();
        Assert.Equal(("done", "silence"), (_advance.View().Phase, _advance.View().Ended));
        _time.Advance(TimeSpan.FromMinutes(11));
        _loop.RunOneCycle();
        Assert.Equal("none", _advance.Phase);
        Assert.Equal((false, 1), (_host.Accelerated, _host.ObserverSpeed)); // o ritmo de antes voltou
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void The_moment_before_is_kept_to_go_back_to_however_long_it_ran()
    {
        Open(146609);
        World.UseMultiverse(new MultiverseRules { Instants = new InstantRules { DailyDays = 5, MonthlyYears = 1 } });
        _library.Save(World);
        for (int i = 0; i < 13; i++) _loop.RunOneCycle(); // nem virada de dia nem de mês: a poda a apagaria
        long at = World.CurrentDate.TotalHours;
        Assert.NotEqual(0, at % 24);
        var view = Ask(new AdvanceRequest(UntilMs: Days(100), Stops: []));
        Assert.Equal(WorldMillis.FromHours(at), view.ReturnMs);
        Go();
        _library.FinishDailySave(wait: true);
        var kept = _library.Instants(_library.CurrentId).Select(i => i.Tick).ToList();
        Assert.Contains(at, kept);
        Assert.True(kept.Count < 60, $"{kept.Count} instantes: a poda não rodou, e o teste não prova nada");
        _advance.Order("close", null, admin: true);
    }

    [Fact]
    public async Task The_routes_ask_for_the_admin_or_the_player_and_refuse_what_makes_no_sense()
    {
        Open(146610);
        var admin = _factory.CreateAdminClient();
        var open = _factory.CreateClient();
        async Task<HttpStatusCode> Post(HttpClient who, string path, object body) => (await who.PostAsJsonAsync($"/simulation/advance{path}", body)).StatusCode;

        var options = (await open.GetFromJsonAsync<AdvanceOptionsView>("/simulation/advance/options"))!;
        Assert.Equal([1, 10, 50, 100], options.Years);
        Assert.NotNull(options.Happenings.Single(h => h.Id == "war").Why); // sem multiverso não há guerra nenhuma, e a tela o diz
        Assert.Equal(HttpStatusCode.Forbidden, await Post(open, "", new AdvanceRequest(Years: 1)));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(open, "", new AdvanceRequest("sem-corpo", Years: 1)));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, "", new AdvanceRequest()));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, "", new AdvanceRequest(Years: 1, Happening: "city")));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, "", new AdvanceRequest(Years: 101)));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, "", new AdvanceRequest(UntilMs: 0)));
        Assert.Equal(HttpStatusCode.BadRequest, await Post(admin, "", new AdvanceRequest(Happening: "child")));
        Assert.Equal(HttpStatusCode.Conflict, await Post(admin, "", new AdvanceRequest(Happening: "war")));
        Assert.Null((await open.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status"))!.Advance);

        _host.Pause(); // o mundo pausado volta a ficar pausado no fim
        Assert.Equal(HttpStatusCode.OK, await Post(admin, "", new AdvanceRequest(Years: 10)));
        Assert.Equal("running", (await open.GetFromJsonAsync<SimulationStatusResponse>("/simulation/status"))!.Advance);
        Assert.Equal(HttpStatusCode.Conflict, await Post(admin, "", new AdvanceRequest(Years: 10)));
        Assert.Equal(HttpStatusCode.Forbidden, await Post(open, "/stop", new AdvanceOrderRequest()));
        Assert.Equal(HttpStatusCode.OK, await Post(admin, "/stop", new AdvanceOrderRequest()));
        Assert.True(_host.IsPaused);
        Assert.Equal("done", (await open.GetFromJsonAsync<AdvanceView>("/simulation/advance"))!.Phase);
        Assert.Equal(HttpStatusCode.OK, await Post(admin, "/close", new AdvanceOrderRequest()));
    }

    private void Leave(string player)
    {
        if (_advance.Phase is "running" or "paused") _advance.Order("stop", null, admin: true);
        if (_advance.Phase != "none") _advance.Order(_advance.Phase == "done" ? "close" : "stop", null, admin: true);
        _players.Logout(World, player);
    }
}
