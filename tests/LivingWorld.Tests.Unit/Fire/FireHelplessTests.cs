using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Fire;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Health;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Crime;
using LivingWorld.Simulation.Fire;
using LivingWorld.Simulation.Health;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Population.Family;

namespace LivingWorld.Tests.Unit.Fire;

/// <summary>#1338: quem não foge sozinho do incêndio (o preso, o sequestrado, o idoso que depende dos outros, o acamado, a criança na cela ou no colo) sai com alguém
/// ou morre ali; o corpo do jogador é avisado e só foge por conta própria se ele deixou.</summary>
public class FireHelplessTests
{
    private const int Step = 300_000;

    /// <summary>O fogo fica no prédio e ninguém o apaga; <paramref name="will"/> = 1: todo vizinho abre a porta; 0: ninguém.</summary>
    private static FireRules Rules(double will) => FireWorlds.Quiet with { MaxCrew = 0, SpreadPerStep = 0, GrowthPerStep = 0.3, HelpWill = will, HelpWillAltruism = will, WakePerStep = 1 };

    private static bool Adult(FireWorlds v, Npc n) => n.AgeYears(v.World.CurrentDate) is >= 20 and <= 60;
    private static bool Inside(FireWorlds v, Npc n, Building house) => PlayerGround.InsideBuilding(v.World, n) == house.Id.Value && n.CurrentAction != ActionType.Travel;

    /// <summary>A casa com mais gente dormindo e alguém de fora dela, já dentro (parado na célula de um dos que dormem).</summary>
    private static (FireWorlds V, Building House, Npc Guest, CellCoord Cell) Scene(double will, Func<FireWorlds, Npc, bool>? pick = null)
    {
        for (ulong seed = 3; seed < 40; seed++)
        {
            var v = new FireWorlds(seed, Rules(will));
            var house = v.SleepingHouse();
            var host = v.Sleepers(house.Id.Value).FirstOrDefault(n => Adult(v, n) && FireCrew.CanFight(v.World, v.World.FireRules!, n));
            if (host is null) continue;
            var kin = v.World.AliveNpcIndex.Alive.Where(n => Inside(v, n, house)).SelectMany(n => Violence.KinOf(v.World, n)).Select(n => n.Id).ToHashSet();
            var guest = v.World.AliveNpcIndex.Alive.FirstOrDefault(n => Adult(v, n) && n.City == host.City && n.Household != host.Household && !kin.Contains(n.Id)
                && n.CurrentAction != ActionType.Travel && !Inside(v, n, house) && (pick?.Invoke(v, n) ?? true));
            if (guest is not null) return (v, house, guest, PlayerGround.PoseOf(v.World, host));
        }

        throw new InvalidOperationException("nenhuma cena");
    }

    private static void Burn(FireWorlds v, Building house, Action? each = null)
    {
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 200));
        for (int i = 0; i < 12 * 10 && v.World.Fire!.Burning; i++)
        {
            v.Clock.Tick(v.World, Step);
            each?.Invoke();
        }

        Assert.False(v.World.Fire!.Burning);
    }

    private static void Jail(FireWorlds v, Npc npc, CellCoord cell, CustodyKind kind = CustodyKind.Sentence)
    {
        npc.ExitBuilding();
        CourtCustody.Put(v.World, npc, kind, -1, cell, null, v.World.CurrentDate.TotalHours);
    }

    private static string Cause(FireWorlds v, Npc npc) => Assert.Single(v.Of(WorldEventKind.Accident), p => p[0] == npc.Id.Value.ToString())[1];

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void A_prisoner_leaves_the_burning_jail_only_if_someone_opens_it_and_goes_back_to_custody(double will)
    {
        var (v, house, prisoner, cell) = Scene(will);
        Jail(v, prisoner, cell);
        Assert.True(Inside(v, prisoner, house));
        bool left = false;
        Burn(v, house, () => left |= prisoner.IsAlive && !Inside(v, prisoner, house) && v.World.Fire!.OfBuilding(house.Id.Value) is not null);

        Assert.Equal(will > 0, left);
        Assert.Equal(will > 0, prisoner.IsAlive);
        if (will == 0) { Assert.Equal("fogo", Cause(v, prisoner)); return; }
        var held = v.World.Crime!.Court!.CustodyOf(prisoner.Id.Value)!; // a pena continua, noutro lugar: ninguém volta para a ruína
        Assert.Null(v.World.Fire!.Opened);
        v.Clock.Run(v.World, 2);
        Assert.Equal(new CellCoord(held.X, held.Y), prisoner.CurrentLocation);
        Assert.NotEqual(house.Id.Value, PlayerGround.InsideBuilding(v.World, prisoner));
    }

    [Fact]
    public void Who_is_in_the_asylum_walks_out_alone()
    {
        var (v, house, guest, cell) = Scene(0);
        Jail(v, guest, cell, CustodyKind.Asylum);
        Burn(v, house);
        Assert.True(guest.IsAlive);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(0)]
    public void The_captive_depends_on_the_altruism_of_the_house_that_holds_them(double will)
    {
        var (v, house, victim, _) = Scene(will);
        var captor = v.Sleepers(house.Id.Value).First(n => Adult(v, n));
        foreach (var npc in v.World.AliveNpcIndex.Alive.Where(n => n.Household == captor.Household)) npc.RewritePersonality(Personality.Create(50, 50, 50, 50, 50, 50, 50, 100, 50, 50).Value!);
        victim.ExitBuilding();
        Kidnapping.Abduct(v.World, v.Ctx, captor, victim, "posse", 0, v.World.Rng.OneShot("k"));
        Assert.True(Inside(v, victim, house));
        Burn(v, house);
        Assert.Equal(will > 0, victim.IsAlive);
        if (will == 0) Assert.Equal("fogo", Cause(v, victim));
        else Assert.Equal("incendio", Assert.Single(v.Of(WorldEventKind.KidnappingEnded))[2]);
    }

    [Theory]
    [InlineData("dependent", true)]
    [InlineData("dependent", false)]
    [InlineData("bedridden", true)]
    [InlineData("bedridden", false)]
    public void Who_cannot_walk_is_carried_out_or_dies_of_the_fire(string why, bool company)
    {
        var (v, house, _, _) = Scene(0);
        var weak = v.Sleepers(house.Id.Value).First(n => Adult(v, n));
        if (why == "dependent") v.World.HouseholdCareBook.EnsureElder(weak.Id.Value, 0).Dependent = true;
        else v.World.AddInfection(new Infection(weak.Id, 1, v.World.CurrentDate.TotalHours + 500) { Symptomatic = true, Bedridden = true });
        Assert.False(FireCrew.Able(v.World, weak));
        foreach (var other in v.World.AliveNpcIndex.Alive.Where(n => n.Id != weak.Id && Inside(v, n, house)).ToList())
            if (!company) Kidnapping.Put(other, v.World.Households.First(h => h.Dwelling is { } d && d != house.Id).Location, v.World.CurrentDate.TotalHours);
        if (!company) // quem é da casa vem de onde está (#1338); aqui ninguém dela se aguenta em pé
            foreach (var kin in v.World.FindHousehold(weak.Household!.Value)!.Members.Where(m => m != weak.Id))
                v.World.AddInfection(new Infection(kin, 1, v.World.CurrentDate.TotalHours + 500) { Symptomatic = true, Bedridden = true });
        if (company && !v.Sleepers(house.Id.Value).Any(n => n.Id != weak.Id && FireCrew.CanFight(v.World, v.World.FireRules!, n)))
        {
            var helper = v.World.AliveNpcIndex.Alive.First(n => Adult(v, n) && !Inside(v, n, house) && n.CurrentAction != ActionType.Travel);
            helper.ExitBuilding();
            Kidnapping.Put(helper, weak.CurrentLocation, v.World.CurrentDate.TotalHours);
        }

        Burn(v, house);
        Assert.Equal(company, weak.IsAlive);
        if (!company) Assert.Equal("fogo", Cause(v, weak));
    }

    /// <summary>A mãe presa na casa que vai queimar, com o lactente dela na cela.</summary>
    private static (FireWorlds V, Building House, Npc Mother, Npc Baby) InTheCell(bool zero = false)
    {
        var (v, house, mother, cell) = Scene(1, (w, n) => n.Id.Value != 0 && n.Sex == Sex.Female && n.AgeYears(w.World.CurrentDate) < 40 && n.Household is not null);
        long now = v.World.CurrentDate.TotalHours, birth = now - 60 * 24;
        mother.SetReproduction(new LivingWorld.Domain.Population.Body.ReproductiveState(Parity: 1, LastBirthTick: birth, InfecundUntilTick: now + 200 * 24));
        mother.MarkLactation(now);
        if (zero && v.World.FindNpc(new NpcId(0)) is { } first)
        {
            v.World.FindHousehold(first.Household!.Value)!.RemoveMember(first.Id);
            v.World.RemoveNpc(first.Id);
        }

        var baby = new Npc(zero ? new NpcId(0) : v.World.NextNpcIdAndAdvance(), "Lia", Sex.Female, v.World.CurrentDate.AddHours(-60 * 24), mother.Culture, mother.CurrentLocation, mother.Id, null,
            household: null, health: 100, personality: mother.Personality, profession: mother.Profession, currentLocation: mother.CurrentLocation, city: mother.City);
        baby.SetGestationAtBirth(268);
        v.World.AddNpc(baby);
        var home = v.World.FindHousehold(mother.Household!.Value)!;
        home.AddMember(baby.Id);
        baby.JoinHousehold(home.Id);
        baby.MarkNursed(now);
        Lactation.RefreshHousehold(v.World, mother, now);
        Jail(v, mother, cell);
        Assert.True(Inside(v, mother, house) && Inside(v, baby, house));
        return (v, house, mother, baby);
    }

    /// <summary>O id 0 é uma pessoa como as outras: quem foge sem ninguém nos braços não está levando a criança 0.</summary>
    [Fact]
    public void An_infant_whose_id_is_zero_is_not_taken_for_nobody()
    {
        var (v, house, mother, baby) = InTheCell(zero: true);
        var fire = Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 200)!;
        var alone = v.World.AliveNpcIndex.Alive.First(n => Adult(v, n) && n != mother && !Inside(v, n, house));
        alone.SetBodyTask(new BodyTask(FireCrew.Action, v.Ctx.CurrentMs, v.Ctx.CurrentMs + 60_000) { Use = FireCrew.Flee, Units = fire.Id, Building = house.Id.Value });
        Assert.Equal(baby, FireRescue.Nursling(v.World, fire, house, mother));
        alone.SetBodyTask(alone.BodyTask! with { Use = FireRescue.Carry, Partner = baby.Id.Value });
        Assert.Null(FireRescue.Nursling(v.World, fire, house, mother));
    }

    [Fact]
    public void The_infant_in_the_cell_leaves_with_the_mother_who_was_freed()
    {
        var (v, house, mother, baby) = InTheCell();
        CellCoord? hers = null, its = null;
        bool left = false;
        Burn(v, house, () =>
        {
            if (its is null && !Inside(v, baby, house) && baby.CurrentAction != ActionType.Travel) (hers, its) = (mother.CurrentLocation, baby.CurrentLocation);
            left |= !Inside(v, baby, house);
            Assert.False(left && Inside(v, baby, house), "a criança voltou para a casa em chamas");
        });
        Assert.True(mother.IsAlive && baby.IsAlive);
        Assert.Equal(hers, its); // quem leva deixa a criança onde ele mesmo chega: foi ela
    }

    [Fact]
    public void A_small_child_in_arms_leaves_with_whoever_carries_it()
    {
        var (v, house, visitor, cell) = Scene(0, (w, n) => w.World.AliveNpcIndex.Alive.Any(c => c.Household == n.Household && c.AgeYears(w.World.CurrentDate) < 3) && ChildCare.RulesOf(w.World) is not null);
        var child = v.World.AliveNpcIndex.Alive.First(c => c.Household == visitor.Household && c.AgeYears(v.World.CurrentDate) < 3);
        long now = v.World.CurrentDate.TotalHours;
        foreach (var npc in new[] { visitor, child })
        {
            npc.ExitBuilding();
            Kidnapping.Put(npc, cell, now);
            npc.SetCurrentAction(ActionType.Idle, now);
        }

        ChildCare.Lift(v.World, visitor, child, now);
        Assert.Equal(visitor, ChildCare.BearerOf(v.World, child));
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 700));
        v.Clock.Tick(v.World, Step);
        v.Clock.Tick(v.World, Step);
        Assert.Equal(visitor, ChildCare.BearerOf(v.World, child));
        Assert.Equal(visitor.CurrentLocation, child.CurrentLocation);
        Assert.False(Inside(v, child, house));
        Assert.Equal(100, child.Health);
        Assert.NotEqual(FireCrew.Fight, visitor.BodyTask?.Use);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_body_of_a_player_is_warned_and_flees_alone_only_if_the_player_let_it(bool care)
    {
        var (v, house, _, _) = Scene(0);
        var npc = v.Sleepers(house.Id.Value).First(n => Adult(v, n));
        Assert.True(npc.Incarnate("p1").IsSuccess);
        npc.MarkPlayerCharacter("p1");
        npc.ChooseCare(care);
        npc.SetControlledAction(ActionType.Idle);
        npc.SetCurrentActionAtMs(ActionType.Idle, v.Ctx.CurrentMs);
        Assert.Null(BodyPeril.Of(v.World, npc)?.FirstOrDefault(d => d.Id == "fire"));
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 200));
        Assert.Contains(BodyPeril.Of(v.World, npc)!, d => d is { Id: "fire", Early: false });
        Assert.Equal(!care, CareWatch.Of(v.World, npc).Any(d => d is { Id: "fire", Level: CareLevel.Danger }));
        for (int i = 0; i < 4; i++) v.Clock.Tick(v.World, Step);
        Assert.Equal(!care, Inside(v, npc, house));
        if (care) Assert.False(Fires.Holds(npc)); // lá fora, o corpo volta a ser do jogador
    }

    [Fact]
    public void The_locked_body_of_a_player_may_leave_only_after_someone_opens_the_cell()
    {
        var (v, house, npc, cell) = Scene(1);
        Assert.True(npc.Incarnate("p1").IsSuccess);
        npc.MarkPlayerCharacter("p1");
        npc.ChooseCare(false);
        npc.SetControlledAction(ActionType.Idle);
        Jail(v, npc, cell);
        var street = new CellCoord(cell.X + 5, cell.Y);
        Assert.NotNull(PlayerCustody.LeaveRefusal(v.World, npc, street));
        Assert.NotNull(Fires.IgniteBuilding(v.World, v.Ctx, "cozinha", house, 200));
        Assert.Contains("trancada", BodyPeril.Of(v.World, npc)?.FirstOrDefault(d => d.Id == "fire")?.Text ?? BodyPeril.Of(v.World, Awake(v, npc))!.First(d => d.Id == "fire").Text);
        for (int i = 0; i < 6 && PlayerCustody.LeaveRefusal(v.World, npc, street) is not null; i++) v.Clock.Tick(v.World, Step);
        Assert.Null(PlayerCustody.LeaveRefusal(v.World, npc, street));
        Assert.True(Inside(v, npc, house)); // sair é com ele
    }

    private static Npc Awake(FireWorlds v, Npc npc)
    {
        npc.SetCurrentActionAtMs(ActionType.Idle, v.Ctx.CurrentMs);
        return npc;
    }
}
