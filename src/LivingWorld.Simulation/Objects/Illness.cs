using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Players;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>#321 (ADR-0060): doenças do sandbox vividas no corpo, tudo em dado (<c>Illness</c> do catálogo da casa). O corpo sente a doença pelo gancho dos sintomas (#320:
/// <see cref="BodySymptoms.Start(WorldState, Npc, SymptomCause, long)"/>, o episódio começa no fim da incubação), e o que o sintoma faz (deitar, faltar avisando, render menos) é de lá. Aqui:
/// pegar (do ambiente, uma vez por dia por pessoa, pela taxa anual do perfil; ou de quem contagia, avaliado no EVENTO de contato do passo fino — a conversa, a visita recebida, o turno junto,
/// a compra com quem atende — e, sob o mesmo teto, de hora em hora só para quem contagia), sarar com imunidade, e o comportamento de quem está doente: tomar o remédio de casa, mandar
/// comprar (o cônjuge que cuida, ou o próprio) na loja do bairro, ir ao médico se não melhora, não visitar e não ser visitado por quem sabe. Todo sorteio pelo RNG semeado
/// (<c>OneShot</c> com a chave do contato). A mesma regra para o jogador e para o NPC; as idas sozinhas são de quem ninguém conduz (o jogador compra na banca e toma na pia).</summary>
public static class Illness
{
    public const string ErrandMedicine = "remedy", ErrandDoctor = "doctor", ErrandPrenatal = "prenatal";
    private const long HourMs = WorldMillis.PerHour, MinuteMs = 60_000L;

    public static IllnessRules? RulesOf(WorldState world) => HomeLife.Catalog(world)?.Illness;

    public static IllnessCase? CaseOf(WorldState world, Npc npc) => world.Illness is { Cases.Count: > 0 } ledger ? ledger.CaseOf(npc.Id.Value) : null;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * HourMs;

    // ---------------- o ciclo ----------------

    /// <summary>O caso contagia em <paramref name="ms"/>: do começo do contágio (antes do sintoma, pelo perfil) até o fim do contágio ou da doença.</summary>
    public static bool Contagious(IllnessProfile profile, IllnessCase c, long ms) =>
        profile.Contagious && ms >= c.InfectedMs && ms >= c.OnsetMs - profile.ContagiousBeforeH * HourMs && ms < Math.Min(c.EndMs, c.OnsetMs + profile.ContagiousAfterH * HourMs);

    /// <summary>Quanto a doença em si pesa no corpo agora (o maior pico do episódio dela vezes a curva; o alívio do remédio não conta: a pessoa sabe que está doente).</summary>
    public static double Felt(Npc npc, IllnessProfile profile, long ms)
    {
        if (npc.Symptoms is not { } state) return 0;
        foreach (var e in state.Episodes)
        {
            if (e.Cause != profile.Cause) continue;
            double share = e.ShareAt(ms), most = 0;
            foreach (var p in e.Peaks) most = Math.Max(most, p.Peak * share);
            return most;
        }

        return 0;
    }

    private static bool Susceptible(WorldState world, Npc npc, IllnessProfile profile, long ms) =>
        npc.IsAlive && npc.ExtraNeeds is not null && CaseOf(world, npc) is null && world.Illness?.IsImmune(npc.Id.Value, profile.Id, ms) != true;

    /// <summary>A pessoa pega a doença agora por <paramref name="via"/> (de <paramref name="source"/>, nulo do ambiente): sorteia a incubação e a gravidade e começa o episódio de sintomas
    /// no fim da incubação. Falso se o corpo não tem sintomas no dado.</summary>
    internal static bool Infect(WorldState world, Npc npc, IllnessProfile profile, string via, long? source, long ms, WorldRng rng)
    {
        if (BodySymptoms.RulesOf(world)?.Cause(profile.Cause) is not { Need: null } cause) return false;
        double incubation = profile.IncubationMinH + rng.NextDouble() * (profile.IncubationMaxH - profile.IncubationMinH);
        double severity = profile.SeverityMin + rng.NextDouble() * (profile.SeverityMax - profile.SeverityMin);
        long onset = ms + (long)(incubation * HourMs);
        var peaks = new List<SymptomPeak>(cause.Peaks.Count);
        foreach (var p in cause.Peaks) peaks.Add(p with { Peak = Math.Clamp(p.Peak * severity, 0, 100) });
        var scaled = cause with { Peaks = peaks, HoldMin = (int)Math.Round(cause.HoldMin * severity) };
        if (!BodySymptoms.Start(world, npc, scaled, onset)) return false;
        var ledger = world.IllnessLedger();
        ledger.AddCase(new IllnessCase
        {
            Npc = npc.Id.Value,
            Profile = profile.Id,
            InfectedMs = ms,
            OnsetMs = onset,
            EndMs = onset + (scaled.RiseMin + scaled.HoldMin + scaled.FallMin) * MinuteMs,
            Via = via,
            Source = source,
            Carer = CarerOf(world, npc)?.Id.Value,
        });
        ledger.Count($"{profile.Id}|{via}");
        world.IllnessChanged();
        return true;
    }

    /// <summary>Introduz a doença <paramref name="profileId"/> (o caso índice de um teste ou do admin): pega agora, com o sintoma em <paramref name="onsetMs"/> e a gravidade 1 do dado.</summary>
    public static bool Introduce(WorldState world, Npc npc, string profileId, long onsetMs)
    {
        if (RulesOf(world)?.Find(profileId) is not { } profile || !Susceptible(world, npc, profile, world.CurrentDate.TotalMilliseconds)) return false;
        var exact = profile with { IncubationMinH = 0, IncubationMaxH = 0, SeverityMin = 1, SeverityMax = 1 };
        long now = world.CurrentDate.TotalMilliseconds;
        if (!Infect(world, npc, exact, "introduced", null, now, world.Rng.OneShot($"ill-intro-{npc.Id.Value}-{now}"))) return false;
        var c = world.Illness!.CaseOf(npc.Id.Value)!;
        long shift = onsetMs - c.OnsetMs;
        if (shift != 0)
        {
            BodySymptoms.Reshape(npc, profile.Cause, e => e with { StartMs = e.StartMs + shift });
            c.OnsetMs += shift;
            c.EndMs += shift;
        }

        return true;
    }

    /// <summary>Quem cuida: o cônjuge vivo da mesma casa; sem ele, o primeiro adulto da casa (menor id).</summary>
    private static Npc? CarerOf(WorldState world, Npc npc)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } home) return null;
        if (npc.Spouse is { } sid && world.FindNpc(sid) is { IsAlive: true } spouse && spouse.Household == hid) return spouse;
        Npc? best = null;
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } m && m.AgeYears(world.CurrentDate) >= 16 && (best is null || m.Id.Value < best.Id.Value)) best = m;
        return best;
    }

    // ---------------- o contato ----------------

    /// <summary>Um contato do passo fino entre <paramref name="a"/> e <paramref name="b"/> pela via (<c>talk</c>, <c>visit</c>, <c>work</c>, <c>shop</c>): quem contagia passa para quem pode pegar com a chance do
    /// perfil, num sorteio próprio do contato. Sem ninguém doente, nada (o custo é o do evento, não por tick).</summary>
    public static void OnContact(WorldState world, TickContext ctx, Npc a, Npc b, string via, long ms)
    {
        if (world.Illness is not { Cases.Count: > 0 } || RulesOf(world) is not { } rules) return;
        Pass(world, ctx, rules, a, b, via, ms);
        Pass(world, ctx, rules, b, a, via, ms);
    }

    private static void Pass(WorldState world, TickContext ctx, IllnessRules rules, Npc from, Npc to, string via, long ms)
    {
        if (CaseOf(world, from) is not { } c || rules.Find(c.Profile) is not { } profile || !Contagious(profile, c, ms) || !Susceptible(world, to, profile, ms)) return;
        double chance = profile.ContactChance(via) * (via == "home" && c.Carer == to.Id.Value ? rules.CarerFactor : 1);
        if (chance <= 0) return;
        var rng = ctx.OneShot($"ill-{via}-{from.Id.Value}-{to.Id.Value}-{ms}");
        if (rng.NextDouble() < chance) Infect(world, to, profile, via, from.Id.Value, ms, rng);
    }

    /// <summary>A volta do turno fora do mapa: quem trabalhou no mesmo empregador em horário que se cruza é contato de trabalho (uma vez por par: quem volta depois já não acha o turno do outro).</summary>
    public static void OnShift(WorldState world, TickContext ctx, Npc npc, long employer, long fromMs, long toMs, long ms)
    {
        if (world.Illness is not { Cases.Count: > 0 } || world.Careers is not { } careers) return;
        foreach (var job in careers.Jobs)
        {
            if (job.Npc == npc.Id.Value || job.Employer != employer || job.ArriveMs <= 0 || Math.Min(toMs, job.WorkEndMs) <= Math.Max(fromMs, job.ArriveMs)) continue;
            if (world.FindNpc(new NpcId(job.Npc)) is { IsAlive: true } other) OnContact(world, ctx, npc, other, "work", ms);
        }
    }

    // ---------------- de hora em hora ----------------

    /// <summary>De hora em hora para quem tem o corpo do catálogo: na primeira passada do dia, o sorteio do ambiente; com doença, o aviso do sintoma, a cura, o contágio da casa (só quem
    /// contagia) e o cuidado (remédio, compra, médico).</summary>
    public static void Hourly(WorldState world, TickContext ctx, Npc npc, long ms)
    {
        if (RulesOf(world) is not { } rules || npc.ExtraNeeds is null || !npc.IsAlive) return;
        if (ms % DayMs(world) < HourMs) Ambient(world, ctx, rules, npc, ms);
        Neglect(world, ctx, rules, npc, ms);
        if (CaseOf(world, npc) is not { } c) return;
        var profile = rules.Find(c.Profile);
        if (profile is null || ms >= c.EndMs) { Recover(world, rules, npc, c, profile, ms); return; }
        if (!c.Told && ms >= c.OnsetMs)
        {
            c.Told = true;
            Tell(world, rules, npc, ms, "onset", profile.Name, 0);
            world.IllnessChanged();
        }

        if (Contagious(profile, c, ms)) Home(world, ctx, rules, npc, c, profile, ms);
        if (ms >= c.OnsetMs) Care(world, ctx, rules, npc, c, profile, ms);
    }

    /// <summary>O ambiente (a rua, o ônibus, a escola dos outros, o pólen): uma chance por dia e perfil, a taxa anual do dado pela idade e pelo mês. Quem já está doente não pega outra.</summary>
    private static void Ambient(WorldState world, TickContext ctx, IllnessRules rules, Npc npc, long ms)
    {
        if (world.Illness is { Immune.Count: > 0 } ledger && ledger.Immune.RemoveAll(i => i.Npc == npc.Id.Value && i.UntilMs <= ms) > 0) world.IllnessChanged();
        if (CaseOf(world, npc) is not null) return;
        int age = npc.AgeYears(world.CurrentDate), month = world.CurrentDate.Month;
        double daysPerYear = (double)world.Calendar.DaysPerMonth * world.Calendar.MonthsPerYear;
        var rng = ctx.OneShot($"ill-amb-{npc.Id.Value}-{ms / DayMs(world)}");
        foreach (var profile in rules.Profiles)
        {
            double roll = rng.NextDouble();
            double rate = profile.AmbientAt(age) * (profile.Season is { } season ? season[month % 12] : 1) / daysPerYear;
            if (roll >= rate || world.Illness?.IsImmune(npc.Id.Value, profile.Id, ms) == true) continue;
            Infect(world, npc, profile, "ambient", null, ms, rng);
            return;
        }
    }

    /// <summary>#1150: o descuido (a bexiga presa, o corpo sem banho): cada hora com a necessidade abaixo da linha do efeito <c>sickness</c> corre a fração horária dos casos a mais por ano do perfil. Quem se
    /// aperta uma tarde quase nunca adoece; quem vive assim adoece mais. Sem estado novo: o tempo exposto é a própria soma das horas.</summary>
    private static void Neglect(WorldState world, TickContext ctx, IllnessRules rules, Npc npc, long ms)
    {
        if (HomeLife.Catalog(world) is not { } catalog) return;
        foreach (var need in catalog.Needs)
        {
            if (need.Effects is not { } effects) continue;
            double line = 0;
            foreach (var e in effects) if (e.Target == NeedEffectTargets.Sickness) line = Math.Max(line, e.Below);
            if (line <= 0 || (HomeLife.Value(world, npc, need.Id, ms) ?? 100) >= line) continue;
            foreach (var profile in rules.Profiles)
            {
                if (profile.Neglect is not { } neglect || !neglect.TryGetValue(need.Id, out var perYear) || perYear <= 0 || !Susceptible(world, npc, profile, ms)) continue;
                var rng = ctx.OneShot($"ill-neglect-{need.Id}-{profile.Id}-{npc.Id.Value}-{ms}");
                if (rng.NextDouble() < perYear / world.Calendar.HoursPerYear && Infect(world, npc, profile, "neglect", null, ms, rng)) return;
            }
        }
    }

    /// <summary>Sob o mesmo teto: cada morador no mesmo prédio que o doente contagioso é um contato por hora (quem cuida, pelo fator do dado).</summary>
    private static void Home(WorldState world, TickContext ctx, IllnessRules rules, Npc npc, IllnessCase c, IllnessProfile profile, long ms)
    {
        if (profile.ContactChance("home") <= 0 || npc.Household is not { } hid || world.FindHousehold(hid) is not { } home || PlayerGround.InsideBuilding(world, npc) is not { } building) return;
        foreach (var id in home.Members)
            if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } other && PlayerGround.InsideBuilding(world, other) == building) Pass(world, ctx, rules, npc, other, "home", ms);
    }

    private static void Recover(WorldState world, IllnessRules rules, Npc npc, IllnessCase c, IllnessProfile? profile, long ms)
    {
        var ledger = world.IllnessLedger();
        ledger.Cases.Remove(c);
        if (profile is { ImmunityDays: > 0 })
        {
            ledger.Immune.RemoveAll(i => i.Npc == npc.Id.Value && i.Profile == profile.Id);
            ledger.Immune.Add(new IllnessImmunity { Npc = npc.Id.Value, Profile = profile.Id, UntilMs = ms + profile.ImmunityDays * DayMs(world) });
        }

        if (profile is not null && c.Told) Tell(world, rules, npc, ms, "recovered", profile.Name, 0);
        world.IllnessChanged();
    }

    // ---------------- cuidar ----------------

    /// <summary>O doente se cuida: o médico se não melhora (ou se a doença pede), senão o remédio de casa quando o sintoma que ele trata aperta, ou a ida à loja para comprar.</summary>
    private static void Care(WorldState world, TickContext ctx, IllnessRules rules, Npc npc, IllnessCase c, IllnessProfile profile, long ms)
    {
        var ledger = world.IllnessLedger();
        if (ledger.ErrandOf(npc.Id.Value) is not null) return;
        foreach (var e in ledger.Errands) if (e.For == npc.Id.Value) return; // alguém já foi buscar o remédio (ou ele foi ao médico)
        double felt = Felt(npc, profile, ms);
        if (c.EasedMs == 0 && Able(world, rules, npc, ms, resting: true) && SocialGifts.Seek(world, ctx, npc, c, felt, ms)) return; // #305: quem tem fé procura primeiro quem tem o dom
        if (rules.Doctor is { } doctor && c.DoctorMs == 0 && NeedsDoctor(world, doctor, npc, c, profile, felt, ms) && TryDoctor(world, ctx, rules, doctor, npc, ms, urgent: false)) return;
        if (rules.Medicine is not { } medicine || c.LastDoseMs > 0 && ms - c.LastDoseMs < medicine.EveryH * HourMs || Treated(world, npc, medicine, ms) < medicine.TakeAbove) return;
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } home) return;
        if (home.Stock.GetValueOrDefault(new ResourceType(medicine.Resource)) > 0) TryDose(world, ctx, rules, medicine, npc, ms);
        else TryBuy(world, ctx, rules, medicine, npc, c, ms);
    }

    private static bool NeedsDoctor(WorldState world, IllnessDoctor doctor, Npc npc, IllnessCase c, IllnessProfile profile, double felt, long ms) =>
        profile.SeeDoctor && felt >= doctor.Above
        || ms - c.OnsetMs >= doctor.AfterH * HourMs && felt >= doctor.Above
        || BodySymptoms.RulesOf(world)?.Faint is { } faint && npc.Symptoms is { Faints.Count: > 0 } s && s.Faints.Count >= faint.RepeatCount; // desmaiou de novo: precisa ver um médico

    /// <summary>A maior intensidade, agora, dos sintomas que o remédio trata (com o alívio de uma dose ainda valendo, ela já está mais baixa).</summary>
    private static double Treated(WorldState world, Npc npc, IllnessMedicine medicine, long ms)
    {
        double most = 0;
        foreach (var s in medicine.Treats) most = Math.Max(most, BodySymptoms.Intensity(world, npc, s, ms));
        return most;
    }

    /// <summary>Quem ninguém conduz pode agir agora por conta da doença: em casa, livre (só o passatempo por vontade cede), acordado — ou, com <paramref name="resting"/>, deitado pela doença
    /// no horário do dia (levanta para o remédio e para o médico). <paramref name="urgent"/> (#410: a ligação ao posto, #320): o afazer da casa em curso (a roupa, a refeição, o banho) não segura a ida, a pessoa
    /// larga o que fazia como larga para o turno; antes a ligação esperava cada uso acabar e o doente deitava com o posto fechando.</summary>
    private static bool Able(WorldState world, IllnessRules rules, Npc npc, long ms, bool resting, bool urgent = false)
    {
        if (npc.ControllerId is not null || !npc.IsAlive || world.IsHeld(npc.Id) || CareerWork.IsAway(world, npc) || Visits.Holds(world, npc) || Fainting.Holds(npc) || !CriticalNeeds.AtHomeNow(world, npc)) return false;
        if (!urgent && (npc.BodyTask is { Auto: false } || npc.UseQueue is { Count: > 0 })) return false;
        if (npc.CurrentAction != ActionType.Sleep) return true;
        int hour = (int)(ms % DayMs(world) / HourMs);
        return resting && hour >= rules.DayFromHour && hour < rules.DayToHour && BodySymptoms.WantsRest(world, npc, ms);
    }

    /// <summary>Toma a dose: o corpo vai à peça da casa com o uso do remédio (a pia) e o usa (o uso gasta a dose e começa o alívio, <see cref="Dosed"/>).</summary>
    private static bool TryDose(WorldState world, TickContext ctx, IllnessRules rules, IllnessMedicine medicine, Npc npc, long ms)
    {
        if (!Able(world, rules, npc, ms, resting: true) || HomeLife.HomeOf(world, npc) is not { } home || world.ObjectCatalog is not { } catalog) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id)?.Uses?.Any(u => u.Id == medicine.Use) != true || ObjectUsage.OccupiedBy(world, home.Id.Value, i, npc) is not null) continue;
            if (npc.CurrentAction == ActionType.Sleep) npc.Step(ms, 0, ms); // levanta da cama para tomar
            return ObjectUsage.Begin(world, ctx, npc, home.Id.Value, i, medicine.Use).IsSuccess;
        }

        return false;
    }

    /// <summary>O uso do remédio chegou (o jogador ou o NPC): começa o alívio do dado e conta a dose no caso (se há doença).</summary>
    public static void Dosed(WorldState world, Npc npc, long ms)
    {
        if (RulesOf(world) is not { Medicine: { } medicine }) return;
        BodySymptoms.Start(world, npc, medicine.Relief, ms);
        var ledger = world.IllnessLedger();
        if (ledger.CaseOf(npc.Id.Value) is { } c) { c.Doses++; c.LastDoseMs = ms; }
        ledger.Count("doses");
        world.IllnessChanged();
    }

    /// <summary>Sem remédio em casa: quem cuida (sem doença que pese) vai comprar na loja do bairro; sem ele, o próprio doente, se não precisa de cama. A loja precisa estar aberta e ter o remédio.</summary>
    private static void TryBuy(WorldState world, TickContext ctx, IllnessRules rules, IllnessMedicine medicine, Npc sick, IllnessCase c, long ms)
    {
        if (c.Carer is { } carerId && world.FindNpc(new NpcId(carerId)) is { } carer && carer.Household == sick.Household && Able(world, rules, carer, ms, resting: false) && !Unwell(world, carer, ms)
            && TryBuyBy(world, ctx, medicine, carer, sick, ms)) return;
        if (Able(world, rules, sick, ms, resting: false) && !BodySymptoms.WantsRest(world, sick, ms)) TryBuyBy(world, ctx, medicine, sick, sick, ms);
    }

    /// <summary>A loja aberta mais perto de casa com o remédio e um preço que <paramref name="who"/> paga; quem tem a hora de sair para o turno antes da volta não vai.</summary>
    private static bool TryBuyBy(WorldState world, TickContext ctx, IllnessMedicine medicine, Npc who, Npc sick, long ms)
    {
        if (EatsFirst(world, who, ms) || HomeLife.HomeOf(world, who) is not { } home || PlayerGround.DoorOf(home) is not { } door) return false;
        var resource = new ResourceType(medicine.Resource);
        Workplace? shop = null;
        long best = long.MaxValue;
        var careers = CareerWork.CatalogOf(world);
        foreach (var w in world.Workplaces)
        {
            long price = w.Prices.GetValueOrDefault(resource);
            if (w.Closed || price <= 0 || w.Stock.GetValueOrDefault(resource) <= 0 || who.Wallet.Amount < price) continue;
            if (careers is not null && !CareerWork.PlaceIsOpen(world, careers, w.LocationType.Id, ms)) continue;
            long cells = Cells(world, door.Doorstep, w);
            if (cells < best || cells == best && shop is not null && w.Id.Value < shop.Id.Value) (best, shop) = (cells, w);
        }

        if (shop is null) return false;
        long walk = WalkMs(world, best), stay = medicine.ShopMin * MinuteMs;
        if (CareerWork.ShiftLeavesBefore(world, who, ms, ms + 2 * walk + stay)) return false;
        StartErrand(world, ctx, who, sick, ErrandMedicine, shop.Id.Value, ms, walk, stay);
        return true;
    }

    private static long Cells(WorldState world, CellCoord from, Workplace w)
    {
        var to = w.Building is { } b && world.FindBuilding(b) is { } place && PlayerGround.DoorOf(place) is { } d ? d.Doorstep : w.Location;
        return Math.Max(Math.Abs(from.X - to.X), Math.Abs(from.Y - to.Y));
    }

    /// <summary>A caminhada de <paramref name="cells"/> células no passo do corpo (o mesmo fator de rota do "ir até"), ao menos um minuto.</summary>
    private static long WalkMs(WorldState world, long cells) =>
        Math.Max(MinuteMs, (long)(cells * 1.4 * world.Players.CellM / Math.Max(0.3, world.Players.WalkMps) * 1000));

    /// <summary>#1147: com fome e comida em casa, come antes de sair para o posto ou a farmácia (a linha da ida ao mercado, <c>leaveHungerAbove</c>); quem não consegue comer pelo enjoo vai assim mesmo.</summary>
    private static bool EatsFirst(WorldState world, Npc npc, long ms) =>
        Groceries.RulesOf(world)?.Groceries is { } g && (HomeLife.Value(world, npc, "hunger", ms) ?? 100) < g.LeaveHungerAbove && npc.Household is { } hid && world.FindHousehold(hid) is { } household
        && Groceries.DaysOf(world, g, household, ms) >= Groceries.EmptyDays && BodySymptoms.Refusing(world, npc, "hunger", ms) is null;

    /// <summary>#1147: com fome e a despensa vazia, a consulta espera a comida do dia (<see cref="Groceries.FoodFirst"/>): o mal-estar é a fome.</summary>
    private static bool FoodBeforeFee(WorldState world, Npc npc, long fee, long ms) =>
        CriticalNeeds.HungryNow(world, npc, ms) && Groceries.FoodFirst(world, npc, fee, Groceries.EmptyDays, ms);

    /// <summary>A consulta: no horário do posto (a chegada e o fim da consulta dentro dele, num dia de atendimento) e com dinheiro para pagar. O próprio doente vai (deitado de dia, levanta).</summary>
    private static bool TryDoctor(WorldState world, TickContext ctx, IllnessRules rules, IllnessDoctor doctor, Npc npc, long ms, bool urgent)
    {
        if (!Able(world, rules, npc, ms, resting: true, urgent) || npc.Wallet.Amount < doctor.Fee || EatsFirst(world, npc, ms) || FoodBeforeFee(world, npc, doctor.Fee, ms)) return false;
        long travel = doctor.TravelMin * MinuteMs, at = ms + travel, done = at + doctor.ConsultMin * MinuteMs;
        long day = DayMs(world), dayStart = at / day * day;
        if (at < dayStart + doctor.OpenHour * HourMs || done > dayStart + doctor.CloseHour * HourMs) return false;
        if (doctor.Days is { } days && !days.Contains(world.Calendar.WeekdayOf(at / day))) return false; // AD-293: o dia da semana é do calendário
        if (!urgent && !BodySymptoms.SkipsShift(world, npc, ms) && CareerWork.ShiftLeavesBefore(world, npc, ms, done + travel)) return false; // quem ainda iria trabalhar não perde o turno pela consulta (a ligação ao posto, #320, é urgente)
        StartErrand(world, ctx, npc, npc, ErrandDoctor, null, ms, travel, doctor.ConsultMin * MinuteMs);
        return true;
    }

    /// <summary>#298: a ordem do jogador "ir ao posto de saúde": o corpo conduzido sai pelo mesmo caminho da consulta do NPC (<see cref="TryDoctor"/>: o posto aberto na chegada e no fim da
    /// consulta, num dia de atendimento, a taxa na carteira, sem turno antes da volta para quem ainda iria trabalhar); lá paga, sai com o tratamento e o atestado, se há doença. Devolve o motivo
    /// da recusa ou nulo.</summary>
    public static string? PlayerDoctor(WorldState world, TickContext ctx, Npc npc, long ms)
    {
        if (RulesOf(world) is not { Doctor: { } doctor }) return "o cenário não tem posto de saúde";
        if (!npc.IsAlive || CareerWork.IsAway(world, npc)) return "já está fora de casa";
        if (!CriticalNeeds.AtHomeNow(world, npc)) return "precisa estar em casa (a ida sai da porta de casa)";
        if (npc.Wallet.Amount < doctor.Fee) return $"a consulta custa {doctor.Fee}";
        long travel = doctor.TravelMin * MinuteMs, at = ms + travel, done = at + doctor.ConsultMin * MinuteMs;
        long day = DayMs(world), dayStart = at / day * day;
        if (at < dayStart + doctor.OpenHour * HourMs || done > dayStart + doctor.CloseHour * HourMs || doctor.Days is { } days && !days.Contains(world.Calendar.WeekdayOf(at / day)))
            return $"o {doctor.Name} está fechado na chegada";
        if (!BodySymptoms.SkipsShift(world, npc, ms) && CareerWork.ShiftLeavesBefore(world, npc, ms, done + travel)) return "não dá tempo antes do turno";
        if (CaseOf(world, npc) is null && PregnancyBody.PrenatalDue(world, npc, ms) is { } prenatal) // #323: a gestante sem doença com a consulta de pré-natal vencida vai ao pré-natal (a mesma consulta do NPC)
            StartErrand(world, ctx, npc, npc, ErrandPrenatal, null, ms, travel, prenatal.ConsultMin * MinuteMs);
        else StartErrand(world, ctx, npc, npc, ErrandDoctor, null, ms, travel, doctor.ConsultMin * MinuteMs);
        return null;
    }

    /// <summary>#323: a consulta de pré-natal que venceu: a gestante que ninguém conduz vai ao posto no horário dele (a chegada e o fim dentro do horário, num dia de atendimento), com o dinheiro do
    /// dado, sem perder o turno (vai na folga ou antes dele) e sem outra ida em curso. Falso se não foi agora (tenta de novo na próxima hora).</summary>
    public static bool Prenatal(WorldState world, TickContext ctx, Npc npc, long ms, PregnancyPrenatal prenatal)
    {
        if (RulesOf(world) is not { Doctor: { } doctor } rules || world.Illness?.ErrandOf(npc.Id.Value) is not null || !Able(world, rules, npc, ms, resting: false) || npc.Wallet.Amount < prenatal.Fee) return false;
        foreach (var e in world.Illness?.Errands ?? []) if (e.For == npc.Id.Value) return false;
        long travel = doctor.TravelMin * MinuteMs, at = ms + travel, done = at + prenatal.ConsultMin * MinuteMs;
        long day = DayMs(world), dayStart = at / day * day;
        if (at < dayStart + doctor.OpenHour * HourMs || done > dayStart + doctor.CloseHour * HourMs) return false;
        if (doctor.Days is { } days && !days.Contains(world.Calendar.WeekdayOf(at / day))) return false;
        if (CareerWork.ShiftLeavesBefore(world, npc, ms, done + travel)) return false;
        StartErrand(world, ctx, npc, npc, ErrandPrenatal, null, ms, travel, prenatal.ConsultMin * MinuteMs);
        return true;
    }

    /// <summary>#298: o posto do cenário (a taxa e o nome, para o rótulo da ordem do jogador); nulo sem ele.</summary>
    public static IllnessDoctor? DoctorOf(WorldState world) => RulesOf(world)?.Doctor;

    /// <summary>#1147: quem já foi examinado segue o que o posto mandou pelos dias do atestado (<c>doctor.noteDays</c>): ninguém liga de novo por causa do mesmo mal, só se a pessoa desmaiar ou cair com outra doença (a do motor, #166) depois da consulta. Sem isto a
    /// saúde no limite, que leva semanas para voltar, custava uma consulta a cada quatro horas: 50 moedas e duas horas fora de cada vez, até a casa ficar sem comida e o doente sem almoço.</summary>
    internal static bool UnderCare(WorldState world, Npc npc, SymptomState state, long ms)
    {
        if (state.SeenMs is not { } seen || RulesOf(world) is not { Doctor: { } doctor } || ms - seen >= doctor.NoteDays * DayMs(world)) return false;
        foreach (var faint in state.Faints) if (faint > seen) return false;
        return !Health.SickBehavior.FellIllBetween(world, npc.Id, seen, ms);
    }

    /// <summary>#320 ("chama ajuda"): alguém ligou para o posto e o doente vai à consulta agora, se o posto atende nesta hora e ele pode ir (quem ninguém conduz, em casa, com o dinheiro). Sem caso de doença
    /// (o desmaio da sede, o calor), a consulta examina e orienta (<c>texts.checkup</c>). Falso se não foi (o posto fechado, a noite): a ligação espera o horário.</summary>
    public static bool SeeDoctor(WorldState world, TickContext ctx, Npc npc, long ms) =>
        RulesOf(world) is { Doctor: { } doctor } rules && world.Illness?.ErrandOf(npc.Id.Value) is null && TryDoctor(world, ctx, rules, doctor, npc, ms, urgent: true);

    // ---------------- a ida ----------------

    /// <summary>O corpo sai de casa (como para o turno: larga o que fazia, porta da frente) e fica fora do mapa até a volta; o que foi fazer acontece em <c>AtMs</c>.</summary>
    private static void StartErrand(WorldState world, TickContext ctx, Npc who, Npc sick, string kind, long? place, long ms, long travelMs, long stayMs)
    {
        var errand = new IllnessErrand { Npc = who.Id.Value, For = sick.Id.Value, Kind = kind, Place = place, AtMs = ms + travelMs, BackMs = ms + 2 * travelMs + stayMs };
        world.IllnessLedger().Errands.Add(errand);
        Wardrobe.Door(world, who, ms, errand.BackMs, offMap: true); // #361: no frio, o agasalho por cima
        if (who.BodyTask is not null || who.UseQueue is { Count: > 0 })
        {
            if (who.BodyTask is { Action: SocialInteractions.Action }) SocialInteractions.Stop(world, ctx, who);
            if (ObjectUsage.Active(who)) ObjectUsage.Stop(world, ctx, who);
            who.SetBodyTask(null);
            who.SetUseQueue(null);
        }

        var home = HomeLife.HomeOf(world, who);
        who.ExitBuilding();
        who.SetFine(null);
        if (home is not null && PlayerGround.DoorOf(home) is { } door)
        {
            who.MoveTo(door.Doorstep, ctx.CurrentTick);
            Noise.AtDoor(world, ctx, home, who.Id.Value, Noise.EventDoor, ms);
        }

        if (who.IntentStatus == IntentStatus.Active) who.InvalidateIntent();
        who.SetCurrentActionAtMs(ActionType.Idle, ms);
        ctx.ScheduleEventAtMs(errand.AtMs, BodyTaskSystem.SystemName, $"{who.Id.Value}|{errand.AtMs}|ia");
        ctx.ScheduleEventAtMs(errand.BackMs, BodyTaskSystem.SystemName, $"{who.Id.Value}|{errand.BackMs}|ib");
        world.IllnessChanged();
    }

    /// <summary>O evento da ida: <c>ia</c> chegou (compra ou consulta), <c>ib</c> voltou para casa. Evento de ida que já não é a dela sai sem efeito.</summary>
    public static void ErrandStep(WorldState world, TickContext ctx, Npc npc, long atMs, string stage)
    {
        if (world.Illness?.ErrandOf(npc.Id.Value) is not { } errand) return;
        long now = world.CurrentDate.TotalMilliseconds;
        var rules = RulesOf(world);
        if (stage == "ia" && errand.AtMs == atMs && !errand.Done)
        {
            errand.Done = true;
            if (rules is not null && npc.IsAlive)
            {
                if (errand.Kind == ErrandMedicine && rules.Medicine is { } medicine) Buy(world, ctx, rules, medicine, npc, errand, now);
                else if (errand.Kind == ErrandDoctor && rules.Doctor is { } doctor) Consult(world, ctx, rules, doctor, npc, now);
                else if (errand.Kind == ErrandPrenatal) PregnancyBody.Checked(world, ctx, npc, now); // #323: a consulta de pré-natal
            }

            world.IllnessChanged();
            return;
        }

        if (stage != "ib" || errand.BackMs != atMs) return;
        world.Illness.Errands.Remove(errand);
        world.IllnessChanged();
        if (!npc.IsAlive) return;
        npc.SetCurrentActionAtMs(ActionType.Idle, now);
        PlayerCommands.WakeNow(world, npc);
        CareerWork.EnterHome(world, ctx, npc);
        if (errand.Kind == ErrandMedicine && rules?.Medicine is { } med && world.FindNpc(new NpcId(errand.For)) is { IsAlive: true } sick && !world.IsHeld(sick.Id)) TryDose(world, ctx, rules, med, sick, now); // trouxe o remédio: toma já
    }

    /// <summary>#1264: pega no meio da ida ao médico ou à farmácia: acaba ali.</summary>
    internal static void CutErrand(WorldState world, TickContext ctx, Npc npc)
    {
        if (world.Illness?.ErrandOf(npc.Id.Value) is not { } errand) return;
        errand.BackMs = world.CurrentDate.TotalMilliseconds;
        ErrandStep(world, ctx, npc, errand.BackMs, "ib");
    }

    /// <summary>Na loja: compra as doses (moeda e estoque mudam de mão, como a compra de qualquer um) e quem atende é um contato.</summary>
    private static void Buy(WorldState world, TickContext ctx, IllnessRules rules, IllnessMedicine medicine, Npc buyer, IllnessErrand errand, long ms)
    {
        var resource = new ResourceType(medicine.Resource);
        if (errand.Place is not { } placeId || world.FindWorkplace(new WorkplaceId(placeId)) is not { } shop || buyer.Household is not { } hid || world.FindHousehold(hid) is not { } home) return;
        foreach (var id in shop.Employees)
            if (world.FindNpc(id) is { IsAlive: true } clerk && clerk.Id != buyer.Id && shop.Building is { } b && PlayerGround.InsideBuilding(world, clerk) == b.Value) OnContact(world, ctx, buyer, clerk, "shop", ms);
        LivingWorld.Simulation.Careers.WorkTalk.AtCounter(world, buyer, shop, ms); // #357: a conversa do balcão
        long price = shop.Prices.GetValueOrDefault(resource);
        long units = price <= 0 ? 0 : Math.Min(medicine.BuyUnits, Math.Min(shop.Stock.GetValueOrDefault(resource), buyer.Wallet.Amount / price));
        if (units <= 0) { Tell(world, rules, buyer, ms, "noMedicine", "", 0); return; }
        var cost = new Money(price * units);
        if (!buyer.TryDebitWallet(cost).IsSuccess) return;
        shop.Withdraw(resource, units);
        shop.CreditTreasury(cost);
        home.Deposit(resource, units);
        LivingWorld.Simulation.Behavior.Decision.BehaviorDecisionSystem.NoteTrade(world, buyer, shop, resource, units, cost.Amount);
        var ledger = world.IllnessLedger();
        ledger.Count("medicine-units", units);
        ledger.Count("medicine-coins", cost.Amount);
        Tell(world, rules, buyer, ms, "bought", "", cost.Amount, units);
    }

    /// <summary>No posto: paga a consulta ao caixa da cidade (ou ao hospital dela, #1426), sai com o tratamento (encurta a doença pelo perfil, alívio) e o atestado.</summary>
    private static void Consult(WorldState world, TickContext ctx, IllnessRules rules, IllnessDoctor doctor, Npc npc, long ms)
    {
        if (doctor.Fee > 0)
        {
            if (!npc.TryDebitWallet(new Money(doctor.Fee)).IsSuccess) { Tell(world, rules, npc, ms, "noDoctor", doctor.Name, 0); return; }
            if (npc.Household is { } hid && world.FindHousehold(hid) is { } home && world.FindCity(home.City) is { } city)
            {
                if (ServiceIncome.OnCall(world, city.Id, npc) is { } hospital) // #1426: o hospital da cidade, com alguém de plantão, fica com a taxa
                {
                    hospital.CreditTreasury(new Money(doctor.Fee));
                    world.IllnessLedger().Count("doctor-hospital");
                }
                else
                {
                    city.CreditTreasury(new Money(doctor.Fee));
                    world.RecordTreasury(city.Id, ctx.CurrentTick, revenue: doctor.Fee, spending: 0);
                }
            }
        }

        var ledger = world.IllnessLedger();
        ledger.Count("doctor");
        ledger.Count("doctor-coins", doctor.Fee);
        string illness = "";
        if (ledger.CaseOf(npc.Id.Value) is { } c && rules.Find(c.Profile) is { } profile)
        {
            illness = profile.Name;
            c.DoctorMs = ms;
            c.NoteUntilMs = (ms / DayMs(world) + doctor.NoteDays) * DayMs(world);
            if (profile.DoctorShorten > 0) Shorten(npc, c, profile, profile.DoctorShorten, ms);
        }

        if (doctor.Relief is { } relief) BodySymptoms.Start(world, npc, relief, ms);
        npc.SetSymptoms((npc.Symptoms ?? SymptomState.Empty) with { SeenMs = ms, CallMs = 0 });
        if (illness.Length == 0 && rules.Texts?.ContainsKey("checkup") == true) Tell(world, rules, npc, ms, "checkup", "", doctor.Fee); // #320: sem doença (o desmaio da sede, o calor): examinado e orientado, sem atestado
        else Tell(world, rules, npc, ms, "doctor", illness, doctor.Fee, doctor.NoteDays);
    }

    /// <summary>O tratamento tira <paramref name="fraction"/> do que falta da doença: primeiro do pico que ainda vem, depois da melhora (que fica com ao menos meia hora).</summary>
    private static void Shorten(Npc npc, IllnessCase c, IllnessProfile profile, double fraction, long ms)
    {
        BodySymptoms.Reshape(npc, profile.Cause, e =>
        {
            long cut = (long)(Math.Max(0, e.EndMs - ms) * fraction / MinuteMs);
            double elapsed = (ms - e.StartMs) / (double)MinuteMs;
            int holdLeft = (int)Math.Clamp(e.RiseMin + e.HoldMin - elapsed, 0, e.HoldMin);
            int fromHold = (int)Math.Min(holdLeft, cut);
            int fromFall = (int)Math.Min(Math.Max(0, e.FallMin - 30), cut - fromHold);
            return e with { HoldMin = e.HoldMin - fromHold, FallMin = e.FallMin - fromFall };
        });
        if (npc.Symptoms?.Episodes.FirstOrDefault(e => e.Cause == profile.Cause) is { } now) c.EndMs = now.EndMs;
    }

    /// <summary>#305: quanto a doença da pessoa pesa agora; 0 sem doença.</summary>
    internal static double FeltNow(WorldState world, Npc npc, long ms) => CaseOf(world, npc) is { } c && RulesOf(world)?.Find(c.Profile) is { } profile ? Felt(npc, profile, ms) : 0;

    /// <summary>#305: há uma doença sentida agora que um dom ainda pode aliviar? Cada uma cede uma vez só.</summary>
    internal static bool CanEase(WorldState world, Npc npc, long ms) =>
        CaseOf(world, npc) is { EasedMs: 0 } c && ms >= c.OnsetMs && ms < c.EndMs && RulesOf(world)?.Find(c.Profile) is not null;

    /// <summary>#305: um dom tira <paramref name="fraction"/> do que falta da doença, pelo mesmo caminho do tratamento do posto. Falso sem doença sentida, ou se ela já cedeu uma vez.</summary>
    internal static bool Ease(WorldState world, Npc npc, double fraction, long ms)
    {
        if (!CanEase(world, npc, ms) || CaseOf(world, npc) is not { } c || RulesOf(world)!.Find(c.Profile) is not { } profile) return false;
        Shorten(npc, c, profile, fraction, ms);
        c.EasedMs = ms;
        world.IllnessLedger().Count("eased");
        world.IllnessChanged();
        return true;
    }

    // ---------------- quem fica longe ----------------

    /// <summary>A doença pesa o bastante para a pessoa não sair visitando (<c>avoidVisitAbove</c>).</summary>
    public static bool Unwell(WorldState world, Npc npc, long ms) =>
        CaseOf(world, npc) is { } c && RulesOf(world) is { } rules && rules.Find(c.Profile) is { } profile && ms >= c.OnsetMs && Felt(npc, profile, ms) >= rules.AvoidVisitAbove;

    /// <summary>Alguém da casa <paramref name="home"/> está doente e <paramref name="visitor"/> sabe: falou com ele depois que o sintoma começou. Quem sabe não vai visitar.</summary>
    public static bool KnownSickAt(WorldState world, Npc visitor, LivingWorld.Domain.Population.Family.Household home, long ms)
    {
        if (world.Illness is not { Cases.Count: > 0 }) return false;
        foreach (var id in home.Members)
        {
            if (world.FindNpc(id) is not { IsAlive: true } m || !Unwell(world, m, ms)) continue;
            long since = SocialInteractions.SinceLastMs(world, visitor, m, ms);
            if (since != long.MaxValue && ms - since >= CaseOf(world, m)!.OnsetMs) return true;
        }

        return false;
    }

    /// <summary>A fração do turno que o empregador paga a quem avisou que está doente: com atestado válido hoje, a do dado com atestado; sem, a sem atestado.</summary>
    public static double SickPay(WorldState world, Npc npc, long ms, out bool note)
    {
        note = false;
        if (RulesOf(world) is not { } rules) return 0;
        note = CaseOf(world, npc) is { NoteUntilMs: > 0 } c && c.NoteUntilMs > ms;
        return note ? rules.SickPayWithNote : rules.SickPayWithout;
    }

    internal static string? SickNoteText(WorldState world) => RulesOf(world)?.Texts?.GetValueOrDefault("sickNote");

    private static void Tell(WorldState world, IllnessRules rules, Npc npc, long ms, string key, string what, long amount, long n = 0)
    {
        if (rules.Texts?.GetValueOrDefault(key) is not { } text || CareerWork.CatalogOf(world) is not { } careers) return;
        text = text.Replace("{who}", npc.GivenName).Replace("{what}", what).Replace("{coins}", amount.ToString(System.Globalization.CultureInfo.InvariantCulture))
            .Replace("{n}", n.ToString(System.Globalization.CultureInfo.InvariantCulture));
        world.CareersLedger().Notify(ms, npc.Id.Value, npc.Household?.Value ?? 0, "ill-" + key, text, amount, null, careers.Rules.NoticeKeep);
        world.CareersChanged();
    }
}
