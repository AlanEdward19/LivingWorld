using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Players;
using static LivingWorld.Tests.Unit.Players.PlayerAbsenceTests;
using static LivingWorld.Tests.Unit.Players.PlayerControlTests;
using static LivingWorld.Tests.Unit.Players.PlayerWalkTests;

namespace LivingWorld.Tests.Unit.Crime;

/// <summary>#165: o jogador diante da justiça: preso, a ordem de sair é recusada com o motivo e o prazo, dentro da cela ele anda, e fiança,
/// apelação e perdão são pedidos dele; banido, fica sem corpo.</summary>
[Trait("Speed", "Slow")]
public class CourtPlayerTests
{
    private const string Player = "alan";

    private static (Arm Arm, Npc Npc, PlayerService Service, CrimeCase Case, CellCoord Cell) Jailed(CustodyKind kind = CustodyKind.Awaiting, long days = 20)
    {
        var (arm, npc, service) = Body(1);
        var w = arm.World;
        var cell = OpenRun(w, npc, 4);
        var crime = new CrimeCase
        {
            Id = w.Crime!.NextCaseId++,
            Kind = CrimeKind.Theft,
            Accused = npc.Id.Value,
            Offender = npc.Id.Value,
            Value = 100,
            City = npc.City.Value,
            Witnesses = 1,
        };
        w.Crime.Cases.Add(crime);
        long now = w.CurrentDate.TotalHours;
        CourtCustody.Put(w, npc, kind, crime.Id, cell, kind == CustodyKind.Sentence ? now + days * w.Calendar.HoursPerDay : null, now);
        Place(w, npc, cell);
        return (arm, npc, service, crime, cell);
    }

    [Fact]
    public void A_jailed_player_is_told_why_and_how_long_and_walks_only_inside_the_cell()
    {
        var (arm, npc, service, _, cell) = Jailed(CustodyKind.Sentence);
        var w = arm.World;
        int commands = service.Log.Count;

        var go = service.Go(w, Player, cell.X + 4, cell.Y, null, null, null);
        Assert.False(go.IsSuccess);
        Assert.StartsWith(PlayerCommands.Conflict, go.Error);
        Assert.Contains("por furto — faltam 20 dias de pena", go.Error);
        foreach (var refused in new[] { service.Act(w, Player, ActionType.Work).Error, service.Act(w, Player, ActionType.Eat).Error,
                     service.Interact(w, Player, "door", 1, "enter").Error, service.Interact(w, Player, "stall", 1, "steal").Error })
            Assert.Contains("faltam 20 dias de pena", refused);
        Assert.Equal((cell, commands), (npc.CurrentLocation, service.Log.Count)); // recusado: nada muda, nem o registro

        for (int i = 0; i < 40; i++) { service.Walk(w, Player, 1000, 0); Wait(arm, 200); }
        Assert.Equal(new CellCoord(cell.X + 1, cell.Y), npc.CurrentLocation); // andou até a beira da cela e não passou
        Assert.Contains("faltam 20 dias de pena", service.Walk(w, Player, 1000, 0).Error);
        Assert.Contains("faltam 20 dias de pena", service.Move(w, Player, 1, 0).Error);
        Assert.True(service.Walk(w, Player, -1000, 0).IsSuccess); // de volta para dentro, sim
    }

    /// <summary>O defeito relatado: a hora da custódia puxava o corpo de volta à célula e o deitava.</summary>
    [Fact]
    public void The_hour_in_custody_does_not_drag_or_lay_down_the_player_inside_the_cell()
    {
        var (arm, npc, _, _, cell) = Jailed();
        var beside = new CellCoord(cell.X + 1, cell.Y);
        Place(arm.World, npc, beside);
        npc.SetHunger(5, arm.World.CurrentDate.TotalHours);
        Assert.True(CourtCustody.Hold(arm.World, npc, arm.World.CurrentDate.TotalHours));
        Assert.Equal((beside, ActionType.Idle), (npc.CurrentLocation, npc.CurrentAction));

        npc.ReleaseController(); // quem ninguém conduz volta ao de sempre
        CourtCustody.Hold(arm.World, npc, arm.World.CurrentDate.TotalHours);
        Assert.Equal((cell, ActionType.Sleep), (npc.CurrentLocation, npc.CurrentAction));
    }

    /// <summary>#908: o corpo conduzido e sem ordem se cuida sozinho; o do preso não sai da cela por isso: come e bebe de quem paga por ele.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_care_of_an_idle_body_never_takes_the_jailed_player_out_of_the_cell(bool jailed)
    {
        var (arm, npc, _, _, cell) = Jailed(CustodyKind.Sentence);
        var w = arm.World;
        if (!jailed) w.Crime!.Court!.Custody.Clear();
        long now = w.CurrentDate.TotalHours;
        npc.SetHunger(5, now);
        npc.SetThirst(5, now);
        w.ReplaceNpcWake(npc.Id.Value, now + 1);
        bool cared = false;
        for (int hour = 0; hour < 48; hour++)
        {
            arm.Clock.Run(w, 1);
            cared |= npc.CurrentAction is ActionType.Travel or ActionType.Buy or ActionType.Eat;
            if (jailed) Assert.True(PlayerCustody.KeepsIn(w, npc, PlayerGround.PoseOf(w, npc)), $"saiu da cela na hora {hour}, fazendo {npc.CurrentAction}");
        }
        Assert.Equal(!jailed, cared); // solto, o mesmo corpo vai atrás de água e comida
        if (jailed) Assert.True(npc.IsAlive && npc.HungerAt(w.CurrentDate.TotalHours) > 5 && npc.ThirstAt(w.CurrentDate.TotalHours) > 5);
    }

    [Fact]
    public void The_time_left_counts_down_and_nobody_free_has_a_custody_to_show()
    {
        var (arm, npc, _, _, _) = Jailed(CustodyKind.Sentence, days: 10);
        var w = arm.World;
        var before = PlayerCustody.View(w, npc)!;
        Assert.Equal(("sentence", 10L * w.Calendar.HoursPerDay * WorldMillis.PerHour, 0.0), (before.Kind, before.RemainingMs, before.Progress));
        w.CurrentDate = w.CurrentDate.AddHours(5 * w.Calendar.HoursPerDay);
        var after = PlayerCustody.View(w, npc)!;
        Assert.Equal((before.RemainingMs / 2, 0.5), (after.RemainingMs, after.Progress));
        Assert.Contains("faltam 5 dias", after.Text);

        CourtCustody.Release(w, arm.Ctx, w.Crime!.Court!.CustodyOf(npc.Id.Value)!, "cumpriu");
        Assert.Null(PlayerCustody.View(w, npc));
        Assert.DoesNotContain(PlayerInteractions.Offers(w, npc), o => o.Kind == PlayerCustody.Kind);
    }

    [Fact]
    public void The_player_pays_the_bail_with_their_own_coin_and_walks_free_until_the_trial()
    {
        var (arm, npc, service, crime, cell) = Jailed();
        var w = arm.World;
        long bail = CourtCustody.BailOf(w, crime);
        var offer = Assert.Single(PlayerInteractions.Offers(w, npc), o => o.Kind == PlayerCustody.Kind);
        Assert.Equal([PlayerCustody.BailVerb, PlayerCustody.AppealVerb], offer.Verbs);
        Assert.Contains($"{bail} moedas", offer.Uses![0].Name);

        npc.CreditWallet(new Money(bail));
        long coin = CrimeTestWorld.Coin(w);
        var paid = service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.BailVerb);
        Assert.True(paid.IsSuccess, paid.Error);
        Assert.Equal((bail, coin), (paid.Value!.Value, CrimeTestWorld.Coin(w)));
        Assert.Equal(npc.Id.Value, Assert.Single(w.Crime!.Court!.Bonds).Payer);
        Assert.Null(w.Crime.Court.CustodyOf(npc.Id.Value));
        for (int i = 0; i < 40; i++) { service.Walk(w, Player, 1000, 0); Wait(arm, 200); }
        Assert.True(npc.CurrentLocation.X > cell.X + 1, "solto, sai da cela");
    }

    [Fact]
    public void A_penniless_player_hears_what_is_missing_and_homicide_has_no_bail()
    {
        var (arm, npc, service, crime, _) = Jailed();
        var w = arm.World;
        npc.TryDebitWallet(npc.Wallet);
        foreach (var kin in Violence.KinOf(w, npc)) kin.TryDebitWallet(kin.Wallet);
        var refused = service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.BailVerb);
        Assert.Contains($"faltam {CourtCustody.BailOf(w, crime)} moedas", refused.Error);
        Assert.NotNull(w.Crime!.Court!.CustodyOf(npc.Id.Value));

        crime.Kind = CrimeKind.Homicide;
        Assert.DoesNotContain(PlayerInteractions.Offers(w, npc), o => o.Verbs.Contains(PlayerCustody.BailVerb));
        Assert.False(service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.BailVerb).IsSuccess);
    }

    [Fact]
    public void A_player_who_asked_to_appeal_is_always_judged_again_when_the_evidence_is_weak()
    {
        int appealed = 0, jailedOrMore = 0;
        for (int i = 0; i < 12; i++)
        {
            var (arm, npc, service, crime, _) = Jailed();
            var w = arm.World;
            w.UseCrime(w.CrimeRules! with { Court = w.CrimeRules!.Court! with { AppealChance = 0 } }, w.Crime);
            crime.Value = 100_000; // cadeia ou mais
            Assert.True(service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.AppealVerb).IsSuccess);
            Assert.False(service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.AppealVerb).IsSuccess); // já avisou
            CourtSession.Try(w, arm.Ctx, crime, w.Rng.OneShot($"t{i}"));
            var verdict = arm.Sink.Events.Last(e => e.Kind == WorldEventKind.Verdict).Payload.Split('|');
            if (verdict[4] == "culpado" || verdict[9] == "apelacao") jailedOrMore++;
            if (verdict[9] == "apelacao") appealed++;
        }
        Assert.True(appealed > 0);
        Assert.Equal(jailedOrMore, appealed);
    }

    [Theory]
    [InlineData(1.0, true)]
    [InlineData(0.0, false)]
    public void A_hidden_player_asks_for_the_pardon_or_gives_themselves_up(double chance, bool pardoned)
    {
        var (arm, npc, service, crime, _) = Jailed(CustodyKind.Hidden);
        var w = arm.World;
        w.UseCrime(w.CrimeRules! with { Court = w.CrimeRules!.Court! with { OutlawPardonChance = chance, PardonBond = 0, PardonRegard = 0, PardonPaid = 0 } }, w.Crime);
        w.Crime!.Court!.Outlaws.Add(new Outlaw { Npc = npc.Id.Value, CaseId = crime.Id, Kind = crime.Kind, City = npc.City.Value, Returns = 1 });
        Assert.Equal([PlayerCustody.PardonVerb, PlayerCustody.SurrenderVerb],
            PlayerInteractions.Offers(w, npc).Single(o => o.Kind == PlayerCustody.Kind).Verbs);

        var asked = service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.PardonVerb);
        Assert.Equal(pardoned ? "done" : "refused", asked.Value!.Outcome);
        Assert.Equal(pardoned, PlayerCustody.View(w, npc) is null);
        if (pardoned) return;
        Assert.True(service.Interact(w, Player, PlayerCustody.Kind, npc.Id.Value, PlayerCustody.SurrenderVerb).IsSuccess);
        Assert.Equal("awaiting", PlayerCustody.View(w, npc)!.Kind);
    }

    /// <summary>O defeito relatado: o banido guardava quem o conduzia, e quem já tinha outro corpo ficava com dois quando ele voltava.</summary>
    [Fact]
    public void Banishment_takes_the_body_from_the_player_who_never_ends_up_with_two()
    {
        var (arm, npc, service, crime, _) = Jailed();
        var w = arm.World;
        Justice.Banish(w, arm.Ctx, npc, crime, "sentenca");
        Assert.Null(npc.ControllerId);
        Assert.Null(PlayerCommands.ControlledBy(w, Player));

        var next = w.Npcs.First(n => n.IsAlive && n.Id != npc.Id && n.AgeYears(w.CurrentDate) >= 18);
        Assert.True(service.Incarnate(w, next.Id, Player, PossessionMode.Full).IsSuccess);
        Assert.True(npc.ReturnFromExile(next.CurrentLocation, 50, w.CurrentDate.TotalHours));
        Assert.Equal([next.Id], w.Npcs.Where(n => n.ControllerId == Player).Select(n => n.Id));
    }

    [Fact]
    public void An_exile_saved_with_a_controller_comes_back_without_one()
    {
        var (arm, npc, _, _, _) = Jailed();
        npc.LeaveWorld(arm.World.CurrentDate); // como o banimento de antes: sem soltar quem conduzia
        Assert.Equal(Player, npc.ControllerId);
        Assert.True(npc.ReturnFromExile(npc.CurrentLocation, 50, arm.World.CurrentDate.TotalHours));
        Assert.Null(npc.ControllerId);
    }
}
