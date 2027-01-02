using LivingWorld.Domain.History;
using LivingWorld.Domain.Invention;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Cities.Streets;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Invention;

/// <summary>O rebanho de tração (#179, <see cref="HaulRules.Animals"/>), uma vez por mês: come do pasto comum da cidade, que é finito; magro
/// adoece e morre; cruza se há macho e fêmea nutridos; o potro cresce e é domado por quem na casa sabe lidar com ele, e o saber passa a
/// quem mora junto; o que sobra numa casa é vendido a outra que precisa. Todo sorteio vem do mundo.</summary>
internal static class DraftHerd
{
    private static long Hours(WorldState world, long days) => days * world.Calendar.HoursPerDay;

    internal static bool Adult(WorldState world, in DraftAnimal a, DraftSpecies s) => world.CurrentDate.TotalHours - a.BornTick >= Hours(world, s.AdultDays);

    /// <summary>Puxa ou carrega agora: adulto, domado e com corpo; a fêmea no fim da prenhez descansa.</summary>
    internal static bool Works(WorldState world, in DraftAnimal a) =>
        world.InventionRules!.Haul is { } haul && haul.SpeciesOf(a.Species) is { } s && a.TrainedPm >= haul.ObeysPm && a.ConditionPm >= haul.FitPm && Adult(world, a, s)
        && (a.DueTick == 0 || a.DueTick - world.CurrentDate.TotalHours > Hours(world, s.GestationDays) * haul.RestBeforeBirthPm / 1000);

    internal static void Month(WorldState world, TickContext ctx)
    {
        if (!Transport.On(world) || world.InventionRules!.Haul!.Animals.Count == 0) return;
        var ledger = world.Invention!;
        if (ledger.Herd is null) Start(world, ctx);
        if (ledger.Herd!.Count == 0) return;
        Rehome(world, ctx);
        Graze(world, ctx);
        Breed(world, ctx);
        Train(world);
        Sell(world, ctx);
        ledger.TouchHerd();
    }

    /// <summary>Os animais que a vila já tinha: sorteados pelas casas, adultos e domados, com quem saiba lidar com eles.</summary>
    private static void Start(WorldState world, TickContext ctx)
    {
        var ledger = world.Invention!;
        ledger.Herd = [];
        long now = ctx.CurrentTick;
        foreach (var species in world.InventionRules!.Haul!.Animals)
            foreach (var home in world.Households)
            {
                if (home.IsEmpty || home.IsHomeless || species.StartPer100Homes == 0) continue;
                var rng = ctx.OneShot($"herd-start-{species.Id}-{home.Id.Value}");
                double expected = species.StartPer100Homes / 100.0;
                int count = (int)expected + (rng.NextDouble() < expected - (int)expected ? 1 : 0);
                for (int k = 0; k < count; k++)
                {
                    long age = Hours(world, species.AdultDays + (long)(rng.NextDouble() * (species.LifeDays - species.AdultDays) / 2));
                    ledger.Herd.Add(new DraftAnimal(++ledger.LastAnimalId, species.Id, home.Id.Value, home.City, now - age, rng.NextDouble() < 0.5, 1000, 1000));
                }
                if (count > 0) ledger.PutDrover(home.Head.Value, world.InventionRules.Haul.FirstOwnerSkillPm);
            }
        ledger.TouchHerd();
    }

    /// <summary>O animal segue a casa quando ela muda de cidade; sem casa, fica com a mais perto da cidade que ainda não tem outro.</summary>
    private static void Rehome(WorldState world, TickContext ctx)
    {
        var herd = world.Invention!.Herd!;
        for (int i = herd.Count - 1; i >= 0; i--)
        {
            var a = herd[i];
            if (world.FindHousehold(new HouseholdId(a.HouseholdId)) is { IsEmpty: false } home)
            {
                if (home.City != a.City) herd[i] = a with { City = home.City };
                continue;
            }
            var heir = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless && h.City == a.City).OrderBy(h => herd.Exists(x => x.HouseholdId == h.Id.Value))
                .ThenBy(h => h.Id.Value).FirstOrDefault();
            if (heir is null) Die(world, ctx, i, "solto");
            else herd[i] = a with { HouseholdId = heir.Id.Value, HolderId = -1 };
        }
        world.Invention.TouchHerd();
    }

    /// <summary>A casa se desfez: os animais dela vão com quem fica com as peças (<paramref name="keeper"/>); sem ele, o mês acha outro dono.</summary>
    internal static void HouseEnded(WorldState world, long householdId, long keeper)
    {
        if (world.Invention!.Herd is not { Count: > 0 } herd || keeper < 0) return;
        for (int i = 0; i < herd.Count; i++) if (herd[i].HouseholdId == householdId) herd[i] = herd[i] with { HouseholdId = keeper };
        world.Invention.TouchHerd();
    }

    internal static long FullPastureKg(HaulRules rules) => (long)rules.CommonsHectares * rules.GrassKgPerHa;

    /// <summary>O capim do mês: cresce (menos com o chão gelado ou com neve) e alimenta o rebanho da cidade; o que falta emagrece todos por igual.</summary>
    private static void Graze(WorldState world, TickContext ctx)
    {
        var haul = world.InventionRules!.Haul!;
        var ledger = world.Invention!;
        var herd = ledger.Herd!;
        var pastures = ledger.Pastures ??= [];
        long full = FullPastureKg(haul);
        foreach (var city in herd.Select(a => a.City).Distinct().OrderBy(c => c.Value).ToList())
        {
            int p = pastures.FindIndex(x => x.City == city);
            long kg = p < 0 ? full : pastures[p].Kg;
            bool grows = world.FindCity(city) is not { } c || WeatherNow.RowAt(world, c.Location) is not { } row
                || WeatherNow.Ground(world.ClimateRules.Weather!, row) is not (GroundWeather.Snow or GroundWeather.Frozen);
            if (grows && full > 0) kg = Math.Min(full, kg + Math.Max(full * haul.BareGrassPm / 1000, haul.GrassGrowthPm * kg / 1000 * (full - kg) / full));
            long need = 0;
            foreach (var a in herd) if (a.City == city) need += NeedKg(world, a);
            long eaten = Math.Min(kg, need);
            long fedPm = need == 0 ? 1000 : eaten * 1000 / need;
            if (p < 0) pastures.Add(new Pasture(city, kg - eaten)); else pastures[p] = new Pasture(city, kg - eaten);
            for (int i = herd.Count - 1; i >= 0; i--)
            {
                var a = herd[i];
                if (a.City != city || haul.SpeciesOf(a.Species) is not { } species) continue;
                int condition = (int)Math.Clamp(a.ConditionPm + (fedPm - haul.UpkeepFeedPm) * haul.ConditionStepPm / 1000, 0, 1000);
                herd[i] = a with { ConditionPm = (short)condition };
                long age = ctx.CurrentTick - a.BornTick;
                bool old = age > Hours(world, species.LifeDays);
                int risk = old ? haul.OldDeathPm : species.DeathPm * (condition < haul.FitPm ? haul.ThinDeathTimes : 1);
                if (condition == 0) Die(world, ctx, i, "fome");
                else if (ctx.OneShot($"herd-death-{a.Id}-{ctx.CurrentTick}").NextDouble() * 1000 < risk) Die(world, ctx, i, old ? "velhice" : "doenca");
            }
        }
        pastures.Sort((a, b) => a.City.Value.CompareTo(b.City.Value));
    }

    /// <summary>Quilos de matéria seca do mês; o que ainda cresce come menos.</summary>
    private static long NeedKg(WorldState world, in DraftAnimal a) => world.InventionRules!.Haul is not { } haul || haul.SpeciesOf(a.Species) is not { } s ? 0
        : (long)s.MassKg * s.FeedPm * world.Calendar.DaysPerMonth / 1000 * (Adult(world, a, s) ? 1000 : haul.YoungFeedPm) / 1000;

    private static void Breed(WorldState world, TickContext ctx)
    {
        var ledger = world.Invention!;
        var herd = ledger.Herd!;
        var haul = world.InventionRules!.Haul!;
        long now = ctx.CurrentTick;
        int count = herd.Count; // o que nasce agora só conta no mês que vem
        for (int i = 0; i < count; i++)
        {
            var a = herd[i];
            if (!a.Female || haul.SpeciesOf(a.Species) is not { } species) continue;
            if (a.DueTick > 0)
            {
                if (now < a.DueTick) continue;
                herd[i] = a with { DueTick = 0 };
                bool female = ctx.OneShot($"herd-sex-{a.Id}-{now}").NextDouble() < 0.5;
                herd.Add(new DraftAnimal(++ledger.LastAnimalId, a.Species, a.HouseholdId, a.City, now, female, 0, 1000));
                world.InventionTally.AnimalsBorn++;
                ctx.LogEvent(WorldEventKind.DraftAnimalBorn, $"{ledger.LastAnimalId}|{a.Species}|{a.HouseholdId}|{a.City.Value}", InventionSystem.SystemName);
                continue;
            }
            if (a.ConditionPm < haul.FertilePm || !Adult(world, a, species) || now - a.BornTick > Hours(world, species.LifeDays) * haul.BreedUntilPm / 1000) continue;
            bool male = false;
            foreach (var m in herd) male |= !m.Female && m.Species == a.Species && m.City == a.City && m.ConditionPm >= haul.FertilePm && Adult(world, m, species);
            if (male && ctx.OneShot($"herd-breed-{a.Id}-{now}").NextDouble() * 1000 < species.BirthPm)
                herd[i] = a with { DueTick = now + Hours(world, species.GestationDays) };
        }
    }

    /// <summary>A doma: quem na casa mais sabe lidar com animal gasta nela o tempo livre; lidando aprende, e ensina quem mora junto.</summary>
    private static void Train(WorldState world)
    {
        var ledger = world.Invention!;
        var rules = world.InventionRules!;
        var haul = rules.Haul!;
        var herd = ledger.Herd!;
        ledger.Drovers?.RemoveAll(d => world.FindNpc(new NpcId(d.NpcId)) is not { IsAlive: true });
        foreach (long house in herd.Select(a => a.HouseholdId).Distinct().Order().ToList())
        {
            if (world.FindHousehold(new HouseholdId(house)) is not { } home) continue;
            Npc? best = null;
            int skill = -1;
            foreach (var id in home.Members)
                if (world.FindNpc(id) is { IsAlive: true } n && n.AgeYears(world.CurrentDate) >= rules.MinInventorAgeYears && ledger.DroverSkill(id.Value) > skill)
                    (best, skill) = (n, ledger.DroverSkill(id.Value));
            if (best is null) continue;
            long handling = (haul.NoviceHandlingPm + (1000L - haul.NoviceHandlingPm) * skill / 1000) * InventionSystem.FreeHours(world, best, rules) / Math.Max(1, rules.FreeHoursIdle);
            for (int i = 0; i < herd.Count; i++)
            {
                var a = herd[i];
                if (a.HouseholdId != house || a.TrainedPm >= 1000 || haul.SpeciesOf(a.Species) is not { } species) continue;
                if (world.CurrentDate.TotalHours - a.BornTick < Hours(world, species.AdultDays) * haul.TrainFromPm / 1000) continue;
                herd[i] = a with { TrainedPm = (short)Math.Min(1000, a.TrainedPm + Math.Max(1, handling / species.TrainMonths)) };
            }
            ledger.PutDrover(best.Id.Value, skill + Math.Max(1, haul.PracticePm * (1000 - skill) / 1000));
            foreach (var id in home.Members)
                if (id != best.Id && world.FindNpc(id) is { IsAlive: true } learner && learner.AgeYears(world.CurrentDate) >= haul.LearnerMinAgeYears
                    && ledger.DroverSkill(id.Value) is var known && known < skill * haul.TaughtUpToPm / 1000)
                    ledger.PutDrover(id.Value, Math.Min(skill * haul.TaughtUpToPm / 1000, known + haul.TeachStepPm));
        }
    }

    /// <summary>Quanto se paga pelo animal: jornadas de trabalho da espécie, menos o que falta de doma.</summary>
    internal static long PriceOf(WorldState world, in DraftAnimal a, DraftSpecies species)
    {
        var haul = world.InventionRules!.Haul!;
        return Math.Max(1, species.PriceDays * PavingDecision.DayWage(world) * (haul.UntrainedPricePm + (1000 - haul.UntrainedPricePm) * a.TrainedPm / 1000) / 1000);
    }

    /// <summary>#164: o animal que um ladrão da cidade pode levar: adulto, domado (anda atrás de quem o puxa), no curral de outra casa.</summary>
    internal static bool CanBeStolen(WorldState world, in DraftAnimal a, Npc thief) =>
        a.HolderId < 0 && a.City == thief.City && thief.Household is { } own && own.Value != a.HouseholdId && Works(world, a);

    /// <summary>#164: o animal muda de casa; falso = não está mais no curral.</summary>
    internal static bool Take(WorldState world, long animalId, long householdId)
    {
        if (world.Invention?.Herd is not { } herd || herd.FindIndex(a => a.Id == animalId) is not (>= 0 and var i) || herd[i].HolderId >= 0) return false;
        herd[i] = herd[i] with { HouseholdId = householdId };
        world.Invention.TouchHerd();
        return true;
    }

    /// <summary>A casa com mais adultos de uma espécie do que mantém vende o de menor doma a quem não tem nenhum, primeiro a quem já sofre
    /// para carregar; paga quem compra, sem mexer no dinheiro da comida.</summary>
    private static void Sell(WorldState world, TickContext ctx)
    {
        var ledger = world.Invention!;
        var haul = world.InventionRules!.Haul!;
        var herd = ledger.Herd!;
        foreach (var group in herd.Where(a => a.HolderId < 0 && haul.SpeciesOf(a.Species) is { } s && Adult(world, a, s))
                     .GroupBy(a => (a.HouseholdId, a.Species)).Where(g => g.Count() > haul.KeepPerHome).OrderBy(g => g.Key).ToList())
        {
            var sold = group.OrderBy(a => a.TrainedPm).ThenBy(a => a.Id).First();
            if (world.FindHousehold(new HouseholdId(sold.HouseholdId)) is not { } seller || world.FindNpc(seller.Head) is not { IsAlive: true } owner) continue;
            long price = PriceOf(world, sold, haul.SpeciesOf(sold.Species)!);
            var buyer = world.Households.Where(h => !h.IsEmpty && !h.IsHomeless && h.City == sold.City && ledger.HerdOf(h.Id.Value) is null
                    && world.FindNpc(h.Head) is { IsAlive: true } head && head.Wallet.Amount >= price + h.Members.Count * InventionMarket.FoodReserveDays)
                .OrderByDescending(h => h.Members.Any(m => ledger.CarryMindIndex(m.Value) >= 0)).ThenBy(h => h.Id.Value).FirstOrDefault();
            if (buyer is null || !world.FindNpc(buyer.Head)!.TryDebitWallet(new Money(price)).IsSuccess) continue;
            owner.CreditWallet(new Money(price));
            int i = herd.FindIndex(a => a.Id == sold.Id);
            herd[i] = sold with { HouseholdId = buyer.Id.Value };
            ledger.TouchHerd();
            world.InventionTally.AnimalsSold++;
            ctx.LogEvent(WorldEventKind.DraftAnimalSold, $"{sold.Id}|{sold.Species}|{seller.Id.Value}|{buyer.Id.Value}|{price}", InventionSystem.SystemName);
        }
    }

    private static void Die(WorldState world, TickContext ctx, int index, string cause)
    {
        var a = world.Invention!.Herd![index];
        world.Invention.Herd.RemoveAt(index);
        world.Invention.TouchHerd();
        world.InventionTally.AnimalsDied++;
        if (cause == "fome") world.InventionTally.AnimalsStarved++;
        ctx.LogEvent(WorldEventKind.DraftAnimalDied, $"{a.Id}|{a.Species}|{a.HouseholdId}|{a.City.Value}|{cause}", InventionSystem.SystemName);
    }
}

/// <summary>O conserto do veículo gasto pelo uso (#179): uma vez por mês, quem na casa sabe fazer aquele design (ou alguém da cidade, pago)
/// troca a peça que toca o chão e devolve a vida que o uso tirou; a que o tempo tirou não volta.</summary>
internal static class VehicleRepair
{
    internal static void Month(WorldState world)
    {
        if (!Transport.On(world)) return;
        var ledger = world.Invention!;
        var rules = world.InventionRules!;
        long now = world.CurrentDate.TotalHours;
        foreach (var item in ledger.Items.ToList())
        {
            if (item.ForSale || ledger.FunctionOf(item.DesignId) != 2 || ledger.OutOfHouse(item.Id) || ledger.FindDesign(item.DesignId) is not { } design) continue;
            long life = InventionSystem.FullLifeTicks(world, design) * item.QualityPm / 1000;
            long worn = item.BuiltTick + life - item.ExpiresTick;
            if (worn * 1000 < life * rules.Haul!.RepairFromPm || item.BuiltTick + life <= now) continue;
            if (world.FindHousehold(new HouseholdId(item.HouseholdId)) is not { IsEmpty: false } home || world.FindNpc(home.Head) is not { IsAlive: true } head) continue;
            var maker = MakerFor(world, home, design.Id);
            if (maker is null) continue;
            long hours = Math.Max(1, ledger.PullOf(design, rules).BuildMinutes * (long)rules.Haul!.RepairWorkPm / 1000 * worn / Math.Max(1, life) / 60);
            if (hours > (long)InventionSystem.FreeHours(world, maker, rules) * world.Calendar.DaysPerMonth) continue;
            long wage = maker.Household == home.Id ? 0 : (long)Math.Ceiling(hours * InventionMarket.HourlyWage(world, maker));
            if (head.Wallet.Amount < wage + (wage > 0 ? home.Members.Count * InventionMarket.FoodReserveDays : 0)) continue;
            int zMin = design.Parts.Min(p => p.OffsetZMm);
            if (RawMaterials.On(world) && !RawMaterials.Collect(world, head, [design.Parts.First(p => p.OffsetZMm == zMin)]).Complete) continue;
            if (wage > 0 && head.TryDebitWallet(new Money(wage)).IsSuccess) maker.CreditWallet(new Money(wage));
            ledger.Wear(item.Id, -worn);
            world.InventionTally.VehicleRepairs++;
        }
    }

    private static Npc? MakerFor(WorldState world, Household home, int design)
    {
        Npc? paid = null;
        foreach (var known in world.Invention!.Known)
        {
            if (known.DesignId != design || world.FindNpc(new NpcId(known.NpcId)) is not { IsAlive: true } npc || npc.City != home.City) continue;
            if (npc.Household == home.Id) return npc;
            paid ??= npc;
        }
        return paid;
    }
}
