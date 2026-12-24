using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cognition;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Credit;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scenarios;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;

namespace LivingWorld.Tests.Unit.Players;

/// <summary>#63 (AD-366, decisões do dono de 2026-12-17): o personagem próprio sai do mundo e volta onde estava, sem envelhecer; a
/// família dá pela falta, pode dá-lo por morto, e só sabe que ele voltou vendo ou ouvindo de quem viu. A pessoa possuída retoma a
/// própria vida pela regra da posse.</summary>
public class PlayerLifeTests
{
    private const int Window = 40;

    /// <summary>Cria o personagem próprio de <paramref name="player"/> como cônjuge de alguém solteiro da vila (com casa).</summary>
    internal static (Npc Me, Npc Spouse) Married(Arm arm, string player = "alan")
    {
        var w = arm.World;
        var city = w.ActiveCities().First();
        foreach (var single in w.Npcs.Where(n => n.IsAlive && n.City == city.Id && n.Spouse is null && n.Household is not null
                     && n.AgeYears(w.CurrentDate) >= 20).OrderBy(n => n.Id.Value))
            for (long seed = 0; seed < 6; seed++)
            {
                var spec = new CharacterSpec(city.Id.Value, "Alan Viajante", single.Sex == Sex.Male ? Sex.Female : Sex.Male,
                    single.AgeYears(w.CurrentDate), Seed: seed, Money: 50, Role: new CharacterRole(CharacterRole.Spouse, single.Id.Value));
                if (!CharacterBuilder.Resolve(w, player, spec).IsSuccess) continue;
                var made = CharacterBuilder.Create(w, arm.Ctx, player, spec);
                Assert.True(made.IsSuccess, made.Error);
                return (made.Value!, single);
            }
        throw new InvalidOperationException("ninguém solteiro aceita casar na vila");
    }

    private static void Days(Arm arm, int days) => arm.Clock.Run(arm.World, (long)days * arm.World.Calendar.HoursPerDay);

    private static void Awake(WorldState world, params Npc[] people)
    {
        foreach (var npc in people)
            if (npc.CurrentAction == ActionType.Sleep) npc.SetCurrentActionAtMs(ActionType.Idle, world.CurrentDate.TotalMilliseconds);
    }

    [Fact]
    public void Creating_marks_the_own_character_and_taking_a_life_does_not()
    {
        var arm = Village(2);
        var (me, _) = Married(arm);
        var taken = Pick(arm.World);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, taken.Id, "bia").IsSuccess);

        Assert.Equal("alan", me.PlayerCharacterOf);
        Assert.Null(taken.PlayerCharacterOf); // a vida tomada é de quem já vivia: segue dela (decisão 2)
        Assert.Null(Married(Village(2, PlayerRules.Off), "ana").Me.PlayerCharacterOf); // sem o subsistema, o mundo de antes
    }

    [Fact]
    [Trait("Category", "Scenario")]
    public void Ten_years_away_the_own_character_comes_back_at_the_same_place_with_the_same_age_and_needs_while_the_world_aged()
    {
        var arm = Village(5);
        var w = arm.World;
        var (me, spouse) = Married(arm);
        arm.Clock.Run(w, 30);
        long leftAt = w.CurrentDate.TotalHours;
        long ageHours = leftAt - me.BirthDate.TotalHours;
        var needs = (me.HungerAt(leftAt), me.ThirstAt(leftAt), me.SleepAt(leftAt), me.SocialAt(leftAt));
        int spouseAge = spouse.AgeYears(w.CurrentDate);

        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess);
        var place = (me.CurrentLocation, me.Interior); // onde o corpo do jogador estava ao sair (a pose dele)
        Assert.True(me.IsAway);
        Assert.False(me.IsAlive); // nenhum sistema o vê
        Assert.Null(me.DeathDate); // não é morte
        Assert.DoesNotContain(w.AliveNpcIndex.Alive, n => n.Id == me.Id);

        arm.Clock.Run(w, 10L * w.Calendar.HoursPerYear);
        Assert.Equal(place, (me.CurrentLocation, me.Interior)); // ninguém o moveu fora do mundo
        Assert.True(PlayerCommands.Incarnate(w, arm.Ctx, me.Id, "alan").IsSuccess);

        long now = w.CurrentDate.TotalHours;
        Assert.False(me.IsAway);
        Assert.True(me.IsAlive);
        Assert.Equal(ageHours, now - me.BirthDate.TotalHours); // a idade de quando saiu
        Assert.Equal(needs, (me.HungerAt(now), me.ThirstAt(now), me.SleepAt(now), me.SocialAt(now)));
        Assert.Equal(place.CurrentLocation, me.CurrentLocation);
        if (spouse.IsAlive)
        {
            Assert.Equal(spouseAge + 10, spouse.AgeYears(w.CurrentDate)); // o mundo envelheceu
            Assert.Equal(me.Id, spouse.Spouse); // sumido não é viúvo: o cenário padrão não o dá por morto
        }
        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.Returned && e.Payload.EndsWith("|jogador", StringComparison.Ordinal));
    }

    [Fact]
    public void Declared_dead_the_estate_widowhood_and_mourning_run_and_his_return_undoes_none_of_them()
    {
        var arm = Village(3, PlayerRules.Default with { Abandonment = AbandonmentPolicy.DeclareDead, DeclareDeadAfterDays = Window });
        var w = arm.World;
        var (me, spouse) = Married(arm);
        var lender = w.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.Id != spouse.Id && n.Household != me.Household);
        lender.CreditWallet(new Money(10_000));
        me.CreditWallet(new Money(3_000));
        Lending.Grant(w, arm.Ctx, new LoanOffer(lender, null, 1_000, 0.1, 12, 1_000), me, LoanPurpose.Working, 0);
        long lenderBefore = lender.Wallet.Amount;
        var home = me.Household;
        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess);

        Days(arm, Window + 1);

        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.PresumedDead && e.Payload.StartsWith($"{me.Id.Value}|", StringComparison.Ordinal));
        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.EstateSettled && e.Payload.StartsWith($"{me.Id.Value}|", StringComparison.Ordinal));
        Assert.True(lender.Wallet.Amount > lenderBefore); // a dívida saiu do espólio
        Assert.Null(spouse.Spouse); // viúva
        Assert.Contains(spouse.Psyche!.Memories, m => m.Kind == LifeEventKind.SpouseDied && m.Other == me.Id.Value); // luto
        Assert.NotNull(me.PresumedDeadAtTick);
        Assert.DoesNotContain(me.Id, w.FindHousehold(home!.Value)?.Members ?? []); // deixou de contar na casa
        Assert.True(me.IsAway); // e segue fora do mundo, à espera do jogador

        var other = w.Npcs.First(n => n.IsAlive && n.Id != spouse.Id && n.Spouse is null && n.AgeYears(w.CurrentDate) >= 18);
        spouse.Marry(other.Id);
        other.Marry(spouse.Id);
        long wallet = me.Wallet.Amount;
        long since = me.AwaySinceMs!.Value, gone = me.DisappearedAtTick!.Value;

        Assert.True(PlayerCommands.Incarnate(w, arm.Ctx, me.Id, "alan").IsSuccess); // o dado por morto volta (decisão do dono)

        var report = ReturnReport.Of(w, me, w.CurrentDate.TotalMilliseconds - since, gone); // o que o jogador vê ao voltar
        Assert.Equal(Window, report.DeclaredDeadDaysAfter);
        Assert.StartsWith("a comunidade", report.DeclaredDeadBy, StringComparison.Ordinal);
        Assert.Contains(report.Mourned, p => p.Id == spouse.Id.Value && p.Tie == "cônjuge");
        Assert.Contains(report.Remarried, p => p.Id == spouse.Id.Value && p.Tie == other.Name);
        Assert.True(report.DaysAway >= Window);

        Assert.Equal(other.Id, spouse.Spouse); // a nova união não é desfeita
        Assert.Null(me.Spouse);
        Assert.Equal(wallet, me.Wallet.Amount); // a herança não volta
    }

    [Fact]
    public void The_family_knows_he_is_back_only_by_seeing_him_or_hearing_from_someone_who_did()
    {
        var arm = Village(4);
        var w = arm.World;
        var (me, spouse) = Married(arm);
        long now = w.CurrentDate.TotalHours;
        var friend = w.Npcs.First(n => n.IsAlive && n.Id != me.Id && n.Id != spouse.Id && n.Household != me.Household
            && n.AgeYears(w.CurrentDate) >= 18);
        w.GetOrCreateRelationship(new RelationshipKey(friend.Id, me.Id), now).CopyAxesFrom(Relationship.FromAxes(90, 90, 50, 0, now));
        w.GetOrCreateRelationship(new RelationshipKey(spouse.Id, me.Id), now).CopyAxesFrom(Relationship.FromAxes(90, 90, 50, 0, now));
        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess);
        Days(arm, 60);

        // o canto do mapa mais longe de onde ele reaparece: dentro do mapa, senão a feira do dia não acha a região de quem ainda está lá
        var far = w.Map.Cells.Where(c => !c.HasWater).Select(c => c.Coord).OrderByDescending(c => Math.Abs(c.X - me.CurrentLocation.X) + Math.Abs(c.Y - me.CurrentLocation.Y)).ThenBy(c => c.Y).ThenBy(c => c.X).First();
        var elsewhere = new LivingWorld.Domain.Cities.City(w.NextCityId(), far, 0, null,
            LivingWorld.Domain.Cities.AggregatePopulationPool.Empty);
        w.AddCity(elsewhere);
        friend.JoinCity(elsewhere.Id);
        friend.MoveTo(far, w.CurrentDate.TotalHours); // longe: não o vê
        if (friend.Interior is not null) friend.ExitBuilding();
        Beside(spouse, me, w.CurrentDate.TotalHours); // a esposa está onde ele reaparece
        if (me.Interior is null && spouse.Interior is not null) spouse.ExitBuilding();
        Awake(w, spouse);
        w.GetOrCreateRelationship(new RelationshipKey(spouse.Id, friend.Id), now); // quem sabe conta a quem conhece
        arm.Sink.Events.Clear();

        Assert.True(PlayerCommands.Incarnate(w, arm.Ctx, me.Id, "alan").IsSuccess);

        Assert.Contains(arm.Sink.Events, e => e.Kind == WorldEventKind.LearnedAlive && e.Payload == $"{spouse.Id.Value}|{me.Id.Value}|viu|-1|60");
        Assert.Contains(ReturnNews.StillUnaware(w, me.Id), u => u.Id == friend.Id.Value); // o amigo ainda o crê sumido
        Assert.DoesNotContain(friend.Psyche?.Memories ?? [], m => m.Kind == LifeEventKind.Reunited && m.Other == me.Id.Value);
        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess); // saiu de novo: o amigo só pode ouvir de quem o viu

        for (int day = 0; day < 400 && ReturnNews.StillUnaware(w, me.Id).Any(u => u.Id == friend.Id.Value); day++) Days(arm, 1);

        var heard = Assert.Single(arm.Sink.Events, e => e.Kind == WorldEventKind.LearnedAlive && e.Payload.StartsWith($"{friend.Id.Value}|", StringComparison.Ordinal));
        Assert.Equal("ouviu", heard.Payload.Split('|')[2]); // não o viu: ouviu de quem sabia
        int Salience(Npc who) => who.Psyche!.Memories.Where(m => m.Kind == LifeEventKind.Reunited && m.Other == me.Id.Value).Sum(m => m.Salience);
        Assert.True(Salience(friend) < Salience(spouse), $"ouvir ({Salience(friend)}) pesa menos que ver ({Salience(spouse)})");
    }

    [Fact]
    public void Another_player_cannot_take_the_own_character_and_the_engine_pool_never_brings_it_back()
    {
        var arm = Village(6, PlayerRules.Default with { Abandonment = AbandonmentPolicy.ReturnToPool, ReturnToPoolAfterDays = 5 });
        var (me, _) = Married(arm);
        Assert.True(PlayerCommands.Logout(arm.World, arm.Ctx, "alan").IsSuccess);

        Assert.StartsWith(PlayerCommands.NotFound, PlayerCommands.Incarnate(arm.World, arm.Ctx, me.Id, "bia").Error);
        Days(arm, 6);
        Assert.True(me.IsAway); // o motor nunca o toma: segue sumido
        Assert.DoesNotContain(arm.Sink.Events, e => e.Kind == WorldEventKind.Returned);
    }

    [Fact]
    public void A_possessed_person_left_by_the_player_takes_her_life_back_and_keeps_home_and_job()
    {
        var arm = Village(7);
        var npc = Pick(arm.World);
        var (home, job) = (npc.Household, npc.Employer);
        Assert.True(PlayerCommands.Incarnate(arm.World, arm.Ctx, npc.Id, "alan").IsSuccess);
        arm.Sink.Events.Clear();

        Assert.True(PlayerCommands.Logout(arm.World, arm.Ctx, "alan").IsSuccess);

        Assert.True(npc.IsAlive);
        Assert.Null(npc.ControllerId);
        Assert.Null(npc.ControlledAction); // a vontade dela de volta: o motor escolhe
        Assert.Null(npc.DisappearedAtTick);
        Assert.Equal((home, job), (npc.Household, npc.Employer));
        Assert.DoesNotContain(arm.Sink.Events, e => e.Kind == WorldEventKind.PlayerDisappeared);
    }

    [Fact]
    public void A_person_whose_will_the_possession_drained_stays_dazed_until_her_will_comes_back()
    {
        var arm = Village(8);
        var w = arm.World;
        var npc = Pick(w);
        Assert.True(PlayerCommands.Incarnate(w, arm.Ctx, npc.Id, "alan").IsSuccess);
        for (int hour = 0; hour < 60 && PossessionContest.Resistance(w, npc, w.CurrentDate.TotalHours) > 0; hour++)
        {
            PossessionContest.Persuade(w, npc, w.CurrentDate.TotalHours); // quem possui a convence a ceder, hora a hora
            arm.Clock.Run(w, 1);
        }
        Assert.Equal(0, PossessionContest.Resistance(w, npc, w.CurrentDate.TotalHours));

        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess);

        Assert.Null(npc.ControllerId);
        Assert.True(npc.Will is { Dazed: true }); // sem vontade própria, não retoma o corpo
        Assert.Equal(ActionType.Idle, npc.ControlledAction);
        arm.Clock.Run(w, 6);
        Assert.Equal(ActionType.Idle, npc.CurrentAction);

        arm.Clock.Run(w, 24);
        Assert.False(npc.Will is { Dazed: true }); // a vontade voltou: retomou a vida
        Assert.Null(npc.ControlledAction);
    }

    [Fact]
    public void Replaying_leaving_and_coming_back_gives_the_same_world_hash()
    {
        var arm = CharacterCreationTests.Village(9, pool: 0);
        var w = arm.World;
        string snapshot = WorldSnapshot.Serialize(w);
        var service = new PlayerService(arm.Sink);
        var made = service.Character(w, "ivo", new CharacterSpec(arm.City.Id.Value, "Ivo Longe", Money: 40, Seed: 9));
        Assert.True(made.IsSuccess, made.Error);
        arm.Clock.Run(w, 30);
        Assert.True(service.Logout(w, "ivo").IsSuccess);
        Assert.True(made.Value!.IsAway);
        arm.Clock.Run(w, 24 * 20);
        Assert.True(service.Incarnate(w, made.Value.Id, "ivo").IsSuccess);
        arm.Clock.Run(w, 48);

        var replayed = PlayerReplay.Run(snapshot, service.Log.Records,
            new WorldClock(ScenarioRunner.DefaultSystems(), sink: new LivingWorld.Infrastructure.EventLog.BufferingWorldEventSink()),
            new LivingWorld.Infrastructure.EventLog.BufferingWorldEventSink(), w.CurrentDate.TotalMilliseconds);

        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(replayed));
    }

    [Fact]
    public void Away_state_and_the_return_news_survive_a_snapshot_round_trip()
    {
        var arm = Village(10);
        var w = arm.World;
        var (me, _) = Married(arm);
        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess);
        Days(arm, 3);
        Assert.True(PlayerCommands.Incarnate(w, arm.Ctx, me.Id, "alan").IsSuccess);
        Assert.True(PlayerCommands.Logout(w, arm.Ctx, "alan").IsSuccess);

        var restored = WorldSnapshot.Deserialize(WorldSnapshot.Serialize(w));

        Assert.Equal(me.AwaySinceMs, restored.FindNpc(me.Id)!.AwaySinceMs);
        Assert.Equal("alan", restored.FindNpc(me.Id)!.PlayerCharacterOf);
        Assert.Equal(WorldSnapshot.CanonicalHash(w), WorldSnapshot.CanonicalHash(restored));
    }

    [Fact]
    public void A_village_without_players_keeps_the_bytes_of_before()
    {
        var arm = Village(12);
        string json = WorldSnapshot.Serialize(arm.World);
        Assert.DoesNotContain("PlayerCharacterOf", json, StringComparison.Ordinal);
        Assert.DoesNotContain("AwaySinceMs", json, StringComparison.Ordinal);
        Assert.DoesNotContain("ReturnNews", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Dazed", json, StringComparison.Ordinal);
    }
}
