using LivingWorld.Domain.Geography;
using LivingWorld.Domain.History;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Body;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Behavior.Needs;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Extraordinary.Inheritance;
using LivingWorld.Simulation.Extraordinary.Mechanics;
using LivingWorld.Simulation.Population.Body;
using LivingWorld.Simulation.Population.Family;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Population.Lifecycle;

/// <summary>Concepção por ciclo entre cônjuges (AD-130): uma vez por mês cada mulher casada, fora da gravidez e do intervalo
/// pós-parto, concebe com a fecundabilidade da idade dela (zero depois de estéril) vezes a fertilidade do marido pela idade
/// dele, num dia qualquer do ciclo. Na concepção ficam decididos o sexo de cada feto (gêmeos raros), a duração da gestação
/// (a termo ou prematuro) ou a perda precoce. No fim, <see cref="HandleEvent"/> resolve perda, morte materna e natimorto
/// pelo risco da idade, saúde e paridade da mãe, e os nascimentos.</summary>
[LivingCapability("BIRTH", Events = [WorldEventKind.Birth, WorldEventKind.MaternalDeath, WorldEventKind.StillBirth, WorldEventKind.UnwedPregnancy], Consumers = ["timeline.birth"])]
[RunsAfter(typeof(CourtshipSystem))]
public sealed class NatalitySystem : ISimulationSystem
{
    public const string SystemName = "population-natality";

    /// <summary>Terceiro campo do payload de <see cref="WorldEventKind.StillBirth"/> quando a gestação terminou cedo.</summary>
    public const string MiscarriageMarker = "miscarriage";

    public string Name => SystemName;
    public TickFrequency Frequency => TickFrequency.Monthly;

    public void Tick(WorldState world, TickContext ctx)
    {
        var populationRules = world.PopulationRules;
        var fertility = populationRules.Fertility;
        var familyRules = world.FamilyRules;
        var intimacy = familyRules.Unions.Enabled ? familyRules.Unions.Intimacy : IntimacyRules.Disabled;
        bool hormones = fertility.Endocrine.Enabled;
        long now = ctx.CurrentTick;
        long hoursPerYear = world.Calendar.HoursPerYear;
        long month = world.Calendar.HoursPerMonth;
        Span<long> ovulations = stackalloc long[2];
        var alive = world.AliveNpcIndex.Alive; // em ordem de id; a concepção não muda a lista

        for (int i = 0; i < alive.Count; i++)
        {
            var mother = alive[i];
            if (mother.Sex != Sex.Female || mother.PregnantUntil is not null) continue;
            if (mother.ControllerId is not null && !LivingWorld.Simulation.Players.LifeOfferActs.TriesForChild(world, mother, FindLivingSpouse(world, mother))) continue; // #923, #955: ter um filho é de quem conduz
            if (mother.Reproduction is { } history && history.InfecundUntilTick > now) continue;

            // AD-139: casada concebe pelo ciclo (sexo regular); quem não é casada, só no mês em que houve sexo
            var spouse = FindLivingSpouse(world, mother);
            double sexChance = 1.0;
            var partner = spouse ?? (intimacy.Enabled ? NonMaritalPartner(world, mother, intimacy, now, out sexChance) : null);
            if (partner is null || (partner.ControllerId is not null && !LivingWorld.Simulation.Players.LifeOfferActs.TriesForChild(world, partner, spouse is null ? null : mother))) continue; // #923: o pai conduzido também

            // Mesmo teto de população viva usado por split-on-death (fase 16.4).
            if (populationRules.RemainingAliveSlots(alive.Count) <= 0) return;

            if (spouse is not null ? !MeetsConceptionFloors(world, mother, spouse, familyRules)
                : mother.Health < familyRules.ConceptionHealthFloor || partner.Health < familyRules.ConceptionHealthFloor)
                continue;

            double motherAge = (now - mother.BirthDate.TotalHours) / (double)hoursPerYear;
            double fatherAge = (now - partner.BirthDate.TotalHours) / (double)hoursPerYear;
            double chance = fertility.FemaleCycleFecundability(motherAge, SterilityDraw(world, mother))
                * fertility.MaleFertility.At(fatherAge)
                * AttributeMechanic.FertilityMultiplier(world, mother)
                * AttributeMechanic.FertilityMultiplier(world, partner)
                * LivingWorld.Simulation.Cosmos.Strangers.Fertility(world, mother, partner); // #697: outra espécie
            if (chance > 0 && hormones)
                chance *= (Endocrine.IsPubertal(world, partner, now) ? 1.0 : 0.0)
                    * Genome.FertilityMultiplier(world, mother) * Genome.FertilityMultiplier(world, partner)
                    * PowerGeneticsMechanic.FertilityMultiplier(world, mother) * PowerGeneticsMechanic.FertilityMultiplier(world, partner)
                    * (1 - ContraceptiveProtection(world, mother));
            if (chance > 0 && world.LineageRules is not null) chance *= Lineages.LineageGenes.FertilityMultiplier(world, mother, partner); // #61
            // AD-145: o casal sem trabalho e sem despensa adia o primeiro filho, no tanto em que é prudente
            if (chance > 0 && spouse is not null && (mother.Reproduction?.Parity ?? 0) == 0)
            {
                double readiness = HouseholdMeans.FirstBirthReadiness(
                    world, mother, spouse, mother.Household is { } home ? world.FindHousehold(home) : null);
                if (readiness < 1) world.PurchaseTally.FirstBirthHeldBackMilli += (long)(1000 * chance * (1 - readiness)); // AD-182: só medida
                chance *= readiness;
            }
            if (chance <= 0) continue;

            var rng = ctx.StreamFor("conception", unchecked(mother.Id.Value * 1_000_003L + now));
            if (spouse is null && rng.NextDouble() >= sexChance) continue;
            long conceived = -1;
            if (hormones)
            {
                // AD-139: a concepção cai na ovulação (janela fértil do ciclo dela), um sorteio por ovulação do mês
                int count = Endocrine.Ovulations(world, mother, now, month, ovulations);
                for (int k = 0; k < count && conceived < 0; k++)
                    if (rng.NextDouble() < chance) conceived = ovulations[k];
                if (conceived < 0) continue;
            }
            else if (rng.NextDouble() >= chance) continue;

            var household = mother.Household is { } householdId ? world.FindHousehold(householdId) : null;
            if (household is null) continue;

            var father = spouse is not null ? UnionSystem.BiologicalFather(world, ctx, mother, spouse) : partner; // AD-136: filho do amante
            Conceive(world, ctx, mother, father, household, motherAge, rng, conceived, outOfUnion: spouse is null);
        }
    }

    /// <summary>Com quem uma mulher sem cônjuge pode ter sexo neste mês (AD-139) e a chance de ter: o namorado, o amante
    /// (caso com um casado) ou alguém de quem ela gosta e que gosta dela; a chance da norma vezes o temperamento dos dois
    /// (impulsividade e aversão a risco, já com o impulso da adolescência). #923: quem um jogador conduz não entra nisso sozinho.</summary>
    internal static Npc? NonMaritalPartner(WorldState world, Npc woman, IntimacyRules rules, long now, out double chance)
    {
        chance = 0;
        if (woman.ControllerId is not null || !Endocrine.IsPubertal(world, woman, now)) return null;
        Npc? partner;
        double basis;
        if (woman.CourtingWith is { } c && world.FindNpc(c) is { IsAlive: true, Sex: Sex.Male } suitor && suitor.CourtingWith == woman.Id)
            (partner, basis) = (suitor, rules.CourtingPerMonth);
        else if (woman.Union?.AffairWith is { } l && world.FindNpc(new NpcId(l)) is { IsAlive: true, Sex: Sex.Male } lover
                 && lover.Union?.AffairWith == woman.Id.Value)
            (partner, basis) = (lover, rules.LoverPerMonth);
        else
            (partner, basis) = (CasualPartner(world, woman, rules), rules.CasualPerMonth);
        if (partner is null or { ControllerId: not null } || basis <= 0 || !Endocrine.IsPubertal(world, partner, now)) return null;
        chance = Math.Clamp(basis * Temperament(world, woman, now) * Temperament(world, partner, now), 0, 1);
        return partner;
    }

    /// <summary>Concepção num ato isolado fora da vontade dela (AD-154, violência sexual): as mesmas regras do ciclo (idade,
    /// esterilidade, fertilidade dele, puberdade, genoma, piso de saúde, teto de população), vezes a fração do ciclo que um ato
    /// só tem. Só para mulher adulta, sem gravidez nem intervalo pós-parto. Sem casamento forçado nem reação de vergonha da
    /// vila (a gravidez não passa pelo caminho da mãe solteira).</summary>
    internal static bool TryConceiveByAssault(WorldState world, TickContext ctx, Npc mother, Npc father, double singleActShare, WorldRng rng)
    {
        long now = ctx.CurrentTick;
        if (mother.Sex != Sex.Female || father.Sex != Sex.Male || mother.PregnantUntil is not null || singleActShare <= 0) return false;
        if (mother.Reproduction is { } history && history.InfecundUntilTick > now) return false;
        if (world.LifeStageRules.LifeStageOf(mother.AgeYears(world.CurrentDate)) == LifeStage.Child) return false;
        var populationRules = world.PopulationRules;
        var fertility = populationRules.Fertility;
        if (populationRules.RemainingAliveSlots(world.AliveNpcIndex.Alive.Count) <= 0) return false;
        if (mother.Health < world.FamilyRules.ConceptionHealthFloor) return false;
        long hoursPerYear = world.Calendar.HoursPerYear;
        double motherAge = (now - mother.BirthDate.TotalHours) / (double)hoursPerYear;
        double fatherAge = (now - father.BirthDate.TotalHours) / (double)hoursPerYear;
        double chance = fertility.FemaleCycleFecundability(motherAge, SterilityDraw(world, mother)) * fertility.MaleFertility.At(fatherAge)
            * AttributeMechanic.FertilityMultiplier(world, mother) * AttributeMechanic.FertilityMultiplier(world, father) * singleActShare
            * (1 - Endocrine.AnovulationChance(world, mother, now)) // #161
            * LivingWorld.Simulation.Cosmos.Strangers.Fertility(world, mother, father);
        if (chance > 0 && fertility.Endocrine.Enabled)
            chance *= (Endocrine.IsPubertal(world, mother, now) && Endocrine.IsPubertal(world, father, now) ? 1.0 : 0.0)
                * Genome.FertilityMultiplier(world, mother) * Genome.FertilityMultiplier(world, father);
        if (chance > 0) chance *= Lineages.LineageGenes.FertilityMultiplier(world, mother, father); // #61
        if (chance <= 0 || rng.NextDouble() >= chance) return false;
        if (mother.Household is not { } householdId || world.FindHousehold(householdId) is not { } household) return false;
        Conceive(world, ctx, mother, father, household, motherAge, rng, now, outOfUnion: false);
        return true;
    }

    /// <summary>Disposição a arriscar (≈ 1 no temperamento médio): impulsividade e pouca aversão a risco, com o impulso da
    /// adolescência somado.</summary>
    public static double Temperament(WorldState world, Npc npc, long now)
    {
        var rules = Endocrine.Rules(world);
        double drive = Endocrine.AdolescentDrive(world, npc, now);
        return Endocrine.EffectiveImpulsivity(rules, npc.Personality, drive) / 50.0
            * (1.5 - Endocrine.EffectiveRiskAversion(rules, npc.Personality, drive) / 100.0);
    }

    /// <summary>Entre quem ela conhece na cidade: o homem de quem ela mais gosta, com afeto mútuo acima do mínimo, sem tabu.</summary>
    private static Npc? CasualPartner(WorldState world, Npc woman, IntimacyRules rules)
    {
        var targets = world.RelationshipTargetsOf(woman.Id);
        var relations = world.RelationshipsFrom(woman.Id);
        if (relations is null) return null;
        Npc? best = null;
        double bestAffection = rules.CasualAffectionMin;
        for (int i = 0; i < targets.Count && i < relations.Count; i++)
        {
            if (relations[i].Affection < bestAffection) continue;
            if (world.FindNpc(targets[i]) is not { IsAlive: true, Sex: Sex.Male, ControllerId: null } man || man.City != woman.City) continue;
            if (!world.Relationships.TryGetValue(new RelationshipKey(man.Id, woman.Id), out var back) || back.Affection < rules.CasualAffectionMin) continue;
            if (Kinship.IsTaboo(world, woman, man)) continue;
            (best, bestAffection) = (man, relations[i].Affection);
        }
        return best;
    }

    /// <summary>Proteção da contracepção (AD-139): só se a cidade dela adotou uma tecnologia da categoria do cenário (alguém
    /// a inventou), ela é usuária (sorteio fixo contra a norma) e já tem os filhos que quer ou ainda adia o primeiro. Sem tecnologia: 0, sem custo.</summary>
    public static double ContraceptiveProtection(WorldState world, Npc woman)
    {
        // #177: com a química no mundo vale o que ela mesma usa e o efeito medido, nunca uma categoria de tecnologia
        if (LivingWorld.Simulation.Invention.ChemistryInvention.Rules(world) is { } chemistry)
            return LivingWorld.Simulation.Invention.ChemistryInvention.Protection(world, chemistry, woman);
        if (world.Technologies.Count == 0) return 0;
        var rules = world.PopulationRules.Fertility.Contraception;
        if (woman.AgeYears(world.CurrentDate) < Math.Max(LivingWorld.Domain.Population.Body.ContraceptionRules.LegalAdultYears, rules.AdultAgeYears ?? 0)) return 0; // #992: só adultos
        bool postpones = rules.PostponeUntilAgeYears is { } until && woman.AgeYears(world.CurrentDate) < until; // #183: adia o primeiro filho
        if (!postpones && (woman.Reproduction?.Parity ?? 0) < rules.DesiredChildren) return 0;
        double best = 0;
        foreach (var tech in world.Technologies)
        {
            if (tech.Category != rules.Category || !LivingWorld.Simulation.Cultures.CultureMechanic.Knows(world, tech, woman.Culture) || !tech.AdoptedBy.Contains(woman.City)) continue;
            double axes = tech.Vector.Axes.Length == 0 ? 0 : tech.Vector.Axes.Average();
            best = Math.Max(best, Math.Clamp(axes / Math.Max(1, rules.AxisMax), 0, 1) * rules.MaxEfficacy);
        }
        if (best <= 0) return 0;
        return world.Rng.DrawFor("contraception-user", woman.Id.Value) < UseShareOf(world, woman, rules) ? best : 0;
    }

    /// <summary>#163: a norma, puxada pelo que as mulheres próximas fazem (a disposição de cada uma, sem recursão). O puxão é na razão entre usar e não usar:
    /// onde todas usam, ou nenhuma, ver as outras não muda nada.</summary>
    private static double UseShareOf(WorldState world, Npc woman, LivingWorld.Domain.Population.Body.ContraceptionRules rules)
    {
        double pull = LivingWorld.Simulation.Cognition.BiasMechanic.PeerPull(world, woman,
            other => other.Sex == Sex.Female && other.IsAlive && world.Rng.DrawFor("contraception-user", other.Id.Value) < rules.UseShare);
        return rules.UseShare * pull / (1 - rules.UseShare + rules.UseShare * pull);
    }

    /// <summary>Sorteio fixo da mulher contra a fração estéril por idade: a mesma em toda chamada (inclui a menopausa).</summary>
    public static double SterilityDraw(TickContext ctx, Npc woman) => ctx.DrawFor("sterility", woman.Id.Value);

    private static double SterilityDraw(WorldState world, Npc woman) => Endocrine.SterilityDraw(world, woman);

    /// <summary>#937: a gestação em curso acaba agora (preparado tóxico): a mesma perda de sempre, com o mesmo resguardo.</summary>
    internal static void LosePregnancy(WorldState world, TickContext ctx, Npc mother)
    {
        if (mother.Reproduction is not { Pregnancy: { } pregnancy } history) return;
        foreach (var evt in world.PendingEvents)
            if (IsPregnancyOf(evt, mother.Id)) ctx.CancelEvent(evt.Id); // senão o parto desta faria nascer a gestação seguinte
        mother.ClearPregnancy();
        mother.SetReproduction(history with
        {
            Pregnancy = null,
            InfecundUntilTick = ctx.CurrentTick + world.PopulationRules.Fertility.PregnancyLossInfecundDays * world.Calendar.HoursPerDay,
        });
        ctx.LogEvent(WorldEventKind.StillBirth, $"{mother.Id.Value}|{pregnancy.FatherId}|{MiscarriageMarker}", sourceSystem: SystemName);
    }

    private static void Conceive(
        WorldState world, TickContext ctx, Npc mother, Npc father, Household household, double motherAge, WorldRng rng,
        long conceivedAt, bool outOfUnion)
    {
        var fertility = world.PopulationRules.Fertility;
        long now = ctx.CurrentTick;
        long hoursPerDay = world.Calendar.HoursPerDay;
        long conceived = conceivedAt >= 0 ? conceivedAt : now + (long)(rng.NextDouble() * world.Calendar.HoursPerMonth);
        string sexes = RollSex(rng, fertility).ToString();
        bool identical = false;
        if (rng.NextDouble() < fertility.TwinRate)
        {
            bool oneEgg = rng.NextDouble() < fertility.MonozygoticTwinShare;
            identical = oneEgg && fertility.Transitions is { IdenticalTwinsShareGenome: true }; // #161
            sexes += oneEgg ? sexes : RollSex(rng, fertility).ToString();
        }

        double lossRisk = Math.Min(0.95, fertility.MiscarriageRiskByAge.At(motherAge) * ReproductionRules.HealthFactor(mother.Health));
        bool loss = rng.NextDouble() < lossRisk;
        int days = loss
            ? fertility.MiscarriageMinDays + (int)(rng.NextDouble() * (fertility.MiscarriageMaxDays - fertility.MiscarriageMinDays + 1))
            : fertility.RollGestation(rng, PretermRisk(fertility.Endocrine, mother, motherAge, twins: sexes.Length > 1)).Days;
        long endTick = Math.Max(now + 1, conceived + days * hoursPerDay);

        long conceptionStock = household.Stock.Values.Sum();
        mother.BecomePregnant(world.CurrentDate.AddHours(endTick - now));
        mother.SetReproduction((mother.Reproduction ?? new ReproductiveState()) with
        {
            LastConceptionTick = conceived,
            Pregnancy = new PregnancyState(conceived, endTick, father.Id.Value, sexes, days, loss, Identical: identical),
        });
        HouseholdCare.OnConceived(world, mother); // #151
        ctx.ScheduleEvent(endTick, SystemName, $"{mother.Id.Value}|{father.Id.Value}|{household.Id.Value}|{conceptionStock}");

        // AD-139: grávida sem união — quando a barriga aparece, a família e a vila reagem
        long shows = conceived + world.FamilyRules.Unions.Intimacy.ShowsAfterDays * hoursPerDay;
        if (outOfUnion && shows < endTick)
            ctx.ScheduleEvent(shows, SystemName, $"{ShowsPrefix}{mother.Id.Value}|{father.Id.Value}");
        LivingWorld.Simulation.Crime.RefusedBirths.Conceived(world, ctx, mother, father, conceived, endTick); // #1436
    }

    /// <summary>#690: quem chegou grávida de outro universo dá à luz aqui, na data que a gestação dela já tinha.</summary>
    internal static void ExpectFrom(TickContext ctx, Npc mother, PregnancyState pregnancy, long atTick) =>
        ctx.ScheduleEvent(atTick, SystemName, $"{mother.Id.Value}|{pregnancy.FatherId}|{mother.Household?.Value ?? -1}|0");

    /// <summary>Prefixo do evento em que a gravidez fora da união aparece (AD-139).</summary>
    public const string ShowsPrefix = "show|";

    /// <summary>Gravidez de risco (AD-139): gêmeos, mãe abaixo de 18 anos e desnutrição multiplicam a chance de prematuro.</summary>
    public static double PretermRisk(EndocrineRules rules, Npc mother, double motherAge, bool twins)
    {
        if (!rules.Enabled) return 1.0;
        double risk = 1.0 + rules.PretermUndernutritionGain * mother.Undernutrition;
        if (twins) risk *= rules.PretermTwinMultiplier;
        if (motherAge < 18) risk *= rules.PretermTeenMultiplier;
        return risk;
    }

    private static char RollSex(WorldRng rng, ReproductionRules fertility) =>
        rng.NextDouble() < fertility.MaleBirthShare ? 'M' : 'F';

    /// <summary>#217: o parto, ou a barriga que aparece, de <paramref name="id"/>; a gravidez não volta com quem voltou da morte.</summary>
    internal static bool IsPregnancyOf(ScheduledEvent evt, NpcId id)
    {
        if (evt.SystemName != SystemName || evt.Payload is not { } payload) return false;
        return payload.Split('|')[payload.StartsWith(ShowsPrefix, StringComparison.Ordinal) ? 1 : 0] == id.Value.ToString();
    }

    public void HandleEvent(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        if (evt.Payload!.StartsWith(ShowsPrefix, StringComparison.Ordinal))
        {
            PregnancyShows(world, ctx, evt);
            return;
        }

        var parts = evt.Payload!.Split('|');
        var motherId = new NpcId(long.Parse(parts[0]));
        var fatherId = new NpcId(long.Parse(parts[1]));
        var householdId = new HouseholdId(long.Parse(parts[2]));
        long conceptionStock = long.Parse(parts[3]);

        var mother = world.FindNpc(motherId);
        // #63 (AD-366): a gestação da personagem própria não anda enquanto ela está fora do mundo: o parto espera a volta (dia a dia) e,
        // de volta, a data do parto andou o tempo fora (Npc.ReturnToWorld): o evento vai para lá
        bool chemistry = LivingWorld.Simulation.Invention.ChemistryInvention.Rules(world) is not null; // #937: a perda por preparado acaba a gestação antes deste aviso
        if ((mother?.PlayerCharacterOf is not null || world.Multiverse is not null || chemistry) && mother?.Reproduction?.Pregnancy is { } carried && carried.FatherId == fatherId.Value)
        {
            if (mother.IsAway) { ctx.ScheduleEvent(ctx.CurrentTick + world.Calendar.HoursPerDay, SystemName, evt.Payload); return; }
            if (carried.EndTick > ctx.CurrentTick) { ctx.ScheduleEvent(carried.EndTick, SystemName, evt.Payload); return; }
        }
        // #690: quem partiu grávida levou a gestação (e quem voltou depois do parto não a tem mais): este aviso ficou sem dono
        if ((world.Multiverse is not null || chemistry) && mother is { Reproduction.Pregnancy: null }) return;
        // o bebê nasce onde a mãe mora agora (ela pode ter casado, ou se separado, durante a gravidez)
        var household = mother?.Household is { } currentHome && world.FindHousehold(currentHome) is { } home
            ? home : world.FindHousehold(householdId);
        mother?.ClearPregnancy();
        var history = mother?.Reproduction ?? new ReproductiveState();
        var pregnancy = history.Pregnancy;
        history = history with { Pregnancy = null };
        if (mother is not null && pregnancy is not null) mother.SetReproduction(history);
        if (mother is not { IsAlive: true } || household is null)
            return;

        var father = world.FindNpc(fatherId);
        var familyRules = world.FamilyRules;
        var fertility = world.PopulationRules.Fertility;
        long now = ctx.CurrentTick;
        long lossInfecundUntil = now + fertility.PregnancyLossInfecundDays * world.Calendar.HoursPerDay;

        if (pregnancy is { EndsInLoss: true })
        {
            mother.SetReproduction(history with { InfecundUntilTick = lossInfecundUntil });
            ctx.LogEvent(
                WorldEventKind.StillBirth, $"{motherId.Value}|{fatherId.Value}|{MiscarriageMarker}", sourceSystem: "NatalitySystem");
            return;
        }

        // risco obstétrico pela idade, partos anteriores e saúde da mãe, sobre as taxas-base do cenário
        double risk = fertility.ObstetricRiskMultiplier(mother.AgeYears(world.CurrentDate), history.Parity, mother.Health);
        bool maternalDeath = ctx.OneShot($"natality-maternal-{motherId.Value}-{evt.Id}").NextDouble() < familyRules.MaternalDeathRisk * risk;
        var physiology = world.NeedsRules.Physiology;
        // AD-134: a mãe que morre no parto ainda dá à luz (o filho nasce vivo em parte desses partos); antes não havia bebê
        bool birthDespiteDeath = maternalDeath && physiology.Enabled && physiology.Lactation.Enabled;
        if (maternalDeath && !birthDespiteDeath)
        {
            NpcDeath.Apply(world, ctx, mother, WorldEventKind.MaternalDeath);
            return;
        }

        var delivered = history with { Parity = history.Parity + 1, LastBirthTick = now };
        double stillbirthRisk = birthDespiteDeath ? physiology.Lactation.StillbirthRiskWhenMotherDies : familyRules.InfantDeathRisk * risk;
        if (ctx.OneShot($"natality-infant-{motherId.Value}-{evt.Id}").NextDouble() < stillbirthRisk)
        {
            mother.SetReproduction(delivered with { InfecundUntilTick = lossInfecundUntil });
            ctx.LogEvent(
                WorldEventKind.StillBirth, $"{motherId.Value}|{fatherId.Value}",
                sourceSystem: "NatalitySystem");
            if (birthDespiteDeath) NpcDeath.Apply(world, ctx, mother, WorldEventKind.MaternalDeath);
            else ApplyDeliveryStrain(mother, physiology, risk);
            return;
        }

        int postpartumDays = fertility.RollPostpartumInfecundDays(
            ctx.StreamFor("postpartum", unchecked(motherId.Value * 1_000_003L + now)));
        mother.SetReproduction(delivered with { InfecundUntilTick = now + postpartumDays * world.Calendar.HoursPerDay });

        // Gravidez anterior ao AD-130 (snapshot antigo) não guardou sexo nem duração: sorteia o sexo no parto, a termo.
        string sexes = pregnancy?.Sexes
            ?? (ctx.OneShot($"natality-sex-{motherId.Value}-{evt.Id}").NextDouble() < fertility.MaleBirthShare ? "M" : "F");
        int gestationDays = pregnancy?.GestationDays ?? fertility.TermMeanDays;
        Npc? identicalTwin = null;
        for (int i = 0; i < sexes.Length; i++)
        {
            // Teto de população viva (compartilhado com split-on-death).
            if (world.PopulationRules.RemainingAliveSlots(world.AliveNpcIndex.Alive.Count) <= 0)
                break;
            var born = Deliver(world, ctx, evt, mother, father, fatherId, household, sexes[i] == 'M' ? Sex.Male : Sex.Female,
                gestationDays, conceptionStock, identicalTwin); // gêmeo vê o irmão na casa: nunca o mesmo nome (AD-178)
            if (pregnancy is { Identical: true }) identicalTwin ??= born;
            if (pregnancy is { PoisonHarm: > 0 and var harm }) born.SetHealth(Math.Max(1, born.Health - harm)); // #937
            if (!birthDespiteDeath) LivingWorld.Simulation.Crime.RefusedBirths.Born(world, ctx, mother, born); // #1436
        }

        if (birthDespiteDeath)
        {
            NpcDeath.Apply(world, ctx, mother, WorldEventKind.MaternalDeath);
            return;
        }

        ApplyDeliveryStrain(mother, physiology, risk);
        LivingWorld.Simulation.Invention.ChemistryInvention.OnBirth(world, mother, father); // #177: um filho a mais do que a casa quer
        PostpartumMood(world, ctx, mother, now);
        LivingWorld.Simulation.Health.Lactation.RefreshHousehold(world, mother, now);
        if (world.IsTakenAway(mother.Id)) LivingWorld.Simulation.Crime.CellNursling.Follow(world, mother, now); // #1258: nascido na cadeia, fica com ela desde já
    }

    /// <summary>Tristeza pós-parto (AD-139): parte das mães, pela queda hormonal do parto, fica abatida por meses; pesa como
    /// luto na rotina e na decisão (recolhe do trabalho e do convívio).</summary>
    private static void PostpartumMood(WorldState world, TickContext ctx, Npc mother, long now)
    {
        var rules = world.PopulationRules.Fertility.Endocrine;
        if (!rules.Enabled || rules.PostpartumDepressionShare <= 0 || !world.NeedsRules.Psyche.Enabled) return;
        if (!LivingWorld.Simulation.Health.PostpartumCare.IsLowAfterBirth(world, mother, now))
            return;
        LivingWorld.Simulation.Cognition.PsycheMechanic.Feel(
            world, mother, now, new LivingWorld.Domain.Cognition.LifeEventImpact(0, Grief: rules.PostpartumLowMood), loneliness: 0.3);
    }

    /// <summary>A gravidez fora da união apareceu (AD-139). Se ela casou nesse meio tempo, nada; senão o pai solteiro é levado
    /// a casar na chance da norma (mais se é leal), ou ela é deixada; a mãe e os pais dela sentem a vergonha da vila.</summary>
    private static void PregnancyShows(WorldState world, TickContext ctx, ScheduledEvent evt)
    {
        var parts = evt.Payload!.Split('|');
        var mother = world.FindNpc(new NpcId(long.Parse(parts[1])));
        long fatherId = long.Parse(parts[2]);
        if (mother is not { IsAlive: true } || mother.Reproduction?.Pregnancy is not { } pregnancy || pregnancy.FatherId != fatherId)
            return;
        if (FindLivingSpouse(world, mother) is not null) return;

        var rules = world.FamilyRules.Unions.Intimacy;
        var father = world.FindNpc(new NpcId(fatherId));
        string outcome = "sem_pai";
        if (father is { IsAlive: true })
        {
            outcome = "abandono";
            bool free = FindLivingSpouse(world, father) is null && (father.Union?.CourtFromTick ?? 0) <= ctx.CurrentTick
                && (father.CourtingWith is null || father.CourtingWith == mother.Id) && !Kinship.IsTaboo(world, mother, father);
            double accept = rules.ForcedMarriageShare * (0.5 + father.Personality.Loyalty / 100.0);
            bool asks = free && ctx.OneShot($"natality-shows-{mother.Id.Value}-{evt.Id}").NextDouble() < accept;
            if (free && (father.ControllerId is not null || mother.ControllerId is not null)) // #923, #955: quem é conduzido não é casado à força: a família (ou ele, se quer) propõe
            {
                if (father.ControllerId is not null) LivingWorld.Simulation.Players.LifeOfferActs.AskShotgun(world, father, mother);
                else if (asks) LivingWorld.Simulation.Players.LifeOfferActs.AskShotgun(world, mother, father);
                if (father.ControllerId is not null || asks) return; // o desfecho sai com a resposta
            }
            else if (asks)
            {
                mother.EndCourtship();
                father.EndCourtship();
                MarriageSystem.Marry(world, ctx, mother, father);
                outcome = "casamento";
            }
        }
        ctx.LogEvent(WorldEventKind.UnwedPregnancy, $"{mother.Id.Value}|{fatherId}|{outcome}", sourceSystem: SystemName);
    }

    /// <summary>#955: a resposta ao casamento por gravidez; o desfecho entra na história como o dos outros.</summary>
    internal static string? Settle(WorldState world, TickContext ctx, Npc driven, Npc other, bool yes)
    {
        var (mother, father) = driven.Sex == Sex.Female ? (driven, other) : (other, driven);
        bool can = mother.IsAlive && father.IsAlive && FindLivingSpouse(world, mother) is null && FindLivingSpouse(world, father) is null && !Kinship.IsTaboo(world, mother, father);
        if (yes && !can) return "um dos dois já não pode casar";
        if (yes)
        {
            mother.EndCourtship();
            father.EndCourtship();
            MarriageSystem.Marry(world, ctx, mother, father);
        }
        ctx.LogEvent(WorldEventKind.UnwedPregnancy, $"{mother.Id.Value}|{father.Id.Value}|{(yes ? "casamento" : "abandono")}", sourceSystem: SystemName);
        return null;
    }

    /// <summary>O parto gasta reserva (hemorragia, anemia) na proporção do risco obstétrico; a fisiologia diária recupera.</summary>
    private static void ApplyDeliveryStrain(Npc mother, LivingWorld.Domain.Health.PhysiologyRules physiology, double risk)
    {
        if (!physiology.Enabled || physiology.DeliveryHealthLoss <= 0) return;
        mother.SetHealth(Math.Max(physiology.HealthFloor, mother.Health - (int)Math.Round(physiology.DeliveryHealthLoss * risk)));
    }

    /// <summary>#173: a vitalidade que o parentesco dos pais tira do filho (F = metade do coeficiente de Wright entre eles).</summary>
    internal static double InbreedingDepression(WorldState world, Npc mother, Npc? father, double vitality)
    {
        if (world.FamilyRules.Kin is not { InbreedingVitalityLoss: > 0 } kin || father is null) return vitality;
        double inbreeding = Kinship.Relatedness(world, mother, father, world.FamilyRules.Unions.KinshipDepth) / 2;
        return inbreeding <= 0 ? vitality : Math.Max(0, vitality - kin.InbreedingVitalityLoss * inbreeding);
    }

    private static Npc Deliver(
        WorldState world, TickContext ctx, ScheduledEvent evt, Npc mother, Npc? father, NpcId fatherId, Household household,
        Sex sex, int gestationDays, long conceptionStock, Npc? identicalTwin)
    {
        var motherId = mother.Id;
        var familyRules = world.FamilyRules;
        var babyId = world.NextNpcIdAndAdvance();

        // a personalidade mistura a dos pais com sorteio próprio, no peso do cenário (personality-heredity)
        var personality = Personality.Inherit(
            mother.Nature, father?.Nature ?? mother.Nature, ctx.StreamFor("personality", babyId.Value), // #150: herda-se o nascimento, não a vida
            familyRules.PersonalityHeritability, identicalTwin is null ? null : ctx.StreamFor("personality", identicalTwin.Id.Value),
            world.NeedsRules.Psyche.PersonalityOrDefault.BirthSpread);
        // #161: o gêmeo do mesmo óvulo repete os genes do irmão (estes, a doença, o poder e a estatura); o ambiente é próprio
        // aparência herdada dos pais; só com AppearanceRules (sem ele o stream nem é aberto: hash igual ao de antes)
        var appearance = identicalTwin is not null ? identicalTwin.Appearance : world.AppearanceRules is { } appearanceRules && mother.Appearance is { } motherLook
            ? Appearance.Inherit(motherLook, father?.Appearance ?? motherLook, ctx.StreamFor("appearance", babyId.Value),
                appearanceRules.Heritability)
            : null;
        var profession = ProfessionType.None; // ninguém nasce com ofício: escolhe na juventude (AD-136, VocationMechanic)
        var genetics = world.BodyRules.Genetics;
        var rateGene = identicalTwin is not null ? identicalTwin.RateGene : RateGene.Inherit(
            mother.RateGene, father?.RateGene ?? mother.RateGene, ctx.StreamFor("rategene", babyId.Value), genetics);
        double vitality = identicalTwin is not null ? identicalTwin.Vitality : HeredityService.InheritVitality(
            mother.Vitality, father?.Vitality ?? mother.Vitality, familyRules, genetics,
            ctx.StreamFor("vitality", babyId.Value));
        if (identicalTwin is null) vitality = InbreedingDepression(world, mother, father, vitality); // a do gêmeo idêntico já vem com a perda
        double upbringing = HeredityService.DeriveUpbringingFromConceptionStock(conceptionStock, familyRules);
        var body = world.BodyRules;
        double height = BodyGeneration.RollHeight(ctx.StreamFor("height", babyId.Value), body);
        double weight = BodyGeneration.RollWeight(ctx.StreamFor("weight", babyId.Value), body);
        double muscleMass = BodyGeneration.RollMuscleMass(ctx.StreamFor("musclemass", babyId.Value), body);

        var baby = new Npc(
            babyId, Naming.PersonNaming.NameNewborn(world, mother, father, babyId, sex, household), sex, world.CurrentDate,
            mother.Culture, household.Location, motherId, father is { IsAlive: true } ? fatherId : null,
            household.Id, health: 100,
            personality: personality, profession: profession, currentLocation: household.Location,
            rateGene: rateGene, vitality: vitality, upbringing: upbringing,
            height: height, weight: weight, muscleMass: muscleMass, appearance: appearance);
        baby.SetGestationAtBirth(gestationDays);
        Fatherhood.OnBirth(world, baby, mother, fatherId); // #173
        // AD-142: ganhos sinápticos herdados (só com o cérebro ligado; desligado o stream nem é aberto)
        if (world.BrainRules is { Enabled: true } brainRules)
            baby.SetBrain(LivingWorld.Simulation.Cognition.BrainMechanic.Inherit(
                brainRules, mother.Brain, father?.Brain, ctx.StreamFor("brain", babyId.Value), familyRules.PersonalityHeritability));
        if (world.BodyRules.Disorders.Enabled) // AD-139: um alelo de cada pai, com mutação nova rara
            baby.SetGenome(identicalTwin?.Genome ?? Genome.Inherit(world, mother, father, ctx.StreamFor("genome", babyId.Value)));
        if (identicalTwin is not null)
        {
            baby.SetIdenticalTwin(identicalTwin.Id);
            identicalTwin.SetIdenticalTwin(baby.Id);
        }
        LivingWorld.Simulation.Cosmos.Strangers.OnBirth(world, babyId, mother, father); // #697: antes do corpo, que lê de onde vem a linhagem
        Lineages.LineageGenes.OnBirth(world, baby, mother, father, identicalTwin); // #61: só com o bloco Lineages
        // AD-134: tamanho de recém-nascido (menor se prematuro) e estatura herdada dos dois pais
        LivingWorld.Simulation.Population.Body.BodyGrowth.InitializeNewborn(world, baby, mother, father, identicalTwin);

        baby.JoinCity(mother.City);
        // #115: sem ontogenia ninguém aprende a falar mês a mês; o filho de quem mudou de povo fala a língua que ela fala
        if (!world.OntogenyRules.Enabled && mother.NativeLanguage is { } spoken) baby.SetNativeLanguage(spoken);
        world.AddNpc(baby);
        if (world.OntogenyRules.Enabled)
            baby.SetDevelopment(LivingWorld.Domain.Ontogeny.DevelopmentState.Newborn);
        baby.ConfigureNeedDecay(world.NeedsRules, world.CurrentDate.TotalHours);
        LivingWorld.Simulation.Objects.HomeLife.Seed(world, baby); // #255: necessidades do catálogo do cenário
        household.AddMember(baby.Id);
        LivingWorld.Simulation.Health.Lactation.TryNurse(world, baby, ctx.CurrentTick); // primeira mamada
        long birthEventId = ctx.LogEvent(
            WorldEventKind.Birth,
            $"{baby.Id.Value}|{motherId.Value}|{fatherId.Value}|{household.Id.Value}",
            sourceSystem: "NatalitySystem");
        LivingWorld.Simulation.Behavior.Needs.Customs.Call(world, ctx, LivingWorld.Domain.Behavior.CustomKind.Christening, mother, father, household, birthEventId, newborn: baby); // #149
        if (world.Extraordinary.Enabled) // AD-156: um alelo de cada pai por poder; o início vem na puberdade
            LivingWorld.Simulation.Extraordinary.Inheritance.PowerGeneticsMechanic.OnBirth(world, ctx, baby, mother, father, birthEventId, identicalTwin);
        LivingWorld.Simulation.Multiverse.Signatures.Born(world, ctx, baby, mother, father); // #1172
        NpcInstantiationMechanic.ApplyPendingReincarnation(world, ctx, baby);
        MortalitySystem.CoverUntilNextSweep(world, ctx, baby);
        NpcWakeScheduler.ScheduleWake(world, ctx, baby.Id.Value, world.CurrentDate.TotalHours + 1);
        return baby;
    }

    internal static bool MeetsConceptionFloors(
        WorldState world, Npc mother, Npc father, FamilyRules familyRules)
    {
        if (mother.Health < familyRules.ConceptionHealthFloor
            || father.Health < familyRules.ConceptionHealthFloor)
            return false;

        if (!MeetsRelationshipFloor(world, mother, father, familyRules))
            return false;

        if (mother.Household is not { } householdId)
            return false;

        var household = world.FindHousehold(householdId);
        if (household is null)
            return false;

        // AD-182 (08c item 151): com o ciclo hormonal, o corpo (amenorreia da subnutrição) decide; a despensa do dia não
        if (familyRules.ConceptionFloorReadsBody && world.PopulationRules.Fertility.Endocrine.Enabled) return true;
        foreach (var (resourceId, floor) in familyRules.ConceptionResourceFloor)
        {
            long stock = household.Stock.GetValueOrDefault(new ResourceType(resourceId));
            if (stock < floor)
                return false;
        }

        return true;
    }

    private static bool MeetsRelationshipFloor(WorldState world, Npc a, Npc b, FamilyRules familyRules)
    {
        var aToB = world.Relationships.GetValueOrDefault(new RelationshipKey(a.Id, b.Id));
        var bToA = world.Relationships.GetValueOrDefault(new RelationshipKey(b.Id, a.Id));
        double quality = (RelationshipQuality(aToB) + RelationshipQuality(bToA)) / 2.0;
        return quality >= familyRules.ConceptionRelationshipFloor;
    }

    private static double RelationshipQuality(Relationship? relationship)
    {
        if (relationship is null)
            return 0.0;

        double sum = 0;
        foreach (var axis in Enum.GetValues<RelationshipAxis>())
            sum += relationship.Get(axis);
        return sum / Enum.GetValues<RelationshipAxis>().Length;
    }

    private static Npc? FindLivingSpouse(WorldState world, Npc npc)
    {
        if (npc.Spouse is not { } spouseId)
            return null;

        var spouse = world.FindNpc(spouseId);
        if (spouse is not { IsAlive: true } || spouse.Spouse != npc.Id)
            return null;

        return spouse;
    }
}
