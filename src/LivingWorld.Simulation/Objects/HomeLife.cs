using LivingWorld.Domain.Cities.Buildings;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Population.Family;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Economy.Supply;

namespace LivingWorld.Simulation.Objects;

/// <summary>Uma necessidade do catálogo como a pessoa a sente agora: o que o cliente desenha (barra, cor, se pede atenção).</summary>
public sealed record NeedReading(string Id, string Name, int Value, bool Urgent, string? Color,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] string? Icon = null);

/// <summary>A dica da necessidade mais urgente: o alerta do cenário ("Você está com a bexiga cheia") e o que a atende em casa (objeto e uso).</summary>
public sealed record NeedHint(string Need, string Alert, string? Object, string? Use);

/// <summary>#255: as necessidades do catálogo do cenário (higiene, diversão, bexiga...) como mecanismo genérico do motor: o mesmo molde preguiçoso das de
/// sempre (<see cref="LazyNeed"/>, nada escrito por tick), a mesma regra para NPC e jogador, e o que acontece quando estão baixas (<see cref="NeedEffect"/>).
/// O código não conhece nenhuma delas pelo nome: id, taxa, limites e efeitos são dado do cenário (<see cref="HomeLifeLoader"/>).</summary>
public static class HomeLife
{
    public static NeedCatalog? Catalog(WorldState world) => world.ObjectCatalog?.Needs;

    /// <summary>Dá à pessoa as necessidades do catálogo, no nível de partida do cenário, a partir de agora. Idempotente; sem catálogo, não faz nada.</summary>
    public static void Seed(WorldState world, Npc npc)
    {
        if (Catalog(world) is not { } catalog) return;
        long ms = world.CurrentDate.TotalMilliseconds;
        bool first = npc.ExtraNeeds is null || catalog.Needs.Any(d => !npc.ExtraNeeds.ContainsKey(d.Id));
        foreach (var def in catalog.Needs)
            if (npc.ExtraNeeds is null || !npc.ExtraNeeds.ContainsKey(def.Id))
            {
                var (start, rate) = Personal(world, npc, def);
                npc.SetExtraNeed(def.Id, new LazyNeed(start, ms, rate));
            }

        Kidney(world, npc, ms); // #301: a bexiga parte na taxa da hidratação de agora
        Wardrobe.Seed(world, npc); // #316: o guarda-roupa de partida

        // #279 (P2.9): o nível de partida segue a hora do dia (quem acorda às 7 passou a noite sem comer), antes da variação por pessoa
        if (first && catalog.StartCurve is { } curves)
            foreach (var (id, curve) in curves.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (npc.BuiltinNeedAtMs(id, ms) is not null) npc.SetBuiltinNeedAtMs(id, StartLevel(curve, CurveHour(world, npc, ms)), ms);
        // #261: o nível de partida das necessidades de sempre varia por pessoa (cada um acorda com a fome e a sede dele), só ao dar as necessidades pela primeira vez
        if (first && catalog.StartJitter is { } jitter)
            foreach (var (id, points) in jitter.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                if (npc.BuiltinNeedAtMs(id, ms) is { } level)
                    npc.SetBuiltinNeedAtMs(id, Math.Clamp(level + (world.Rng.OneShot($"need-start-{npc.Id.Value}-{id}").NextDouble() - 0.5) * 2 * points, 0, 100), ms);
    }

    /// <summary>A hora da curva de partida para esta pessoa (#281): a curva foi desenhada para quem acorda às <c>rhythm.startWakeHour</c>; cada um a lê pelo tempo desde o próprio acordar esperado (cronotipo e o que aprendeu), não pelo relógio do mundo.
    /// Sem o bloco <c>rhythm</c>, a hora do relógio como antes.</summary>
    internal static double CurveHour(WorldState world, Npc npc, long ms)
    {
        long day = world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;
        double hour = ms % day / (double)WorldMillis.PerHour;
        if (Rhythm.Rules(world) is not { } r) return hour;
        double wake = Rhythm.ExpectedWakeMs(world, npc, r, ms / day) % day / (double)WorldMillis.PerHour, hoursPerDay = world.Calendar.HoursPerDay;
        double eff = hour - wake + r.StartWakeHour;
        return eff - Math.Floor(eff / hoursPerDay) * hoursPerDay;
    }

    /// <summary>O nível da curva <paramref name="curve"/> na hora <paramref name="hour"/> do dia: linear entre pontos, fechando o dia.</summary>
    internal static double StartLevel(IReadOnlyList<StartPoint> curve, double hour)
    {
        if (curve.Count == 1) return curve[0].Level;
        for (int i = 0; i < curve.Count; i++)
        {
            var from = curve[i];
            var to = i + 1 < curve.Count ? curve[i + 1] : new StartPoint(curve[0].Hour + 24, curve[0].Level);
            double h = hour < curve[0].Hour && i == curve.Count - 1 ? hour + 24 : hour;
            if (h >= from.Hour && h <= to.Hour) return from.Level + (to.Level - from.Level) * (h - from.Hour) / Math.Max(1e-9, to.Hour - from.Hour);
        }

        return curve[0].Level;
    }

    /// <summary>#261: o nível de partida e a taxa de queda desta pessoa: o dado do cenário (<see cref="NeedVariation"/>) com o sorteio semeado do mundo e a personalidade.</summary>
    private static (double Start, double Rate) Personal(WorldState world, Npc npc, NeedDef def)
    {
        if (def.Variation is not { } v) return (def.Start, def.DecayPerHour);
        double start = Math.Clamp(def.Start + (world.Rng.OneShot($"need-start-{npc.Id.Value}-{def.Id}").NextDouble() - 0.5) * 2 * v.Jitter, 0, 100);
        return (start, def.DecayPerHour * TraitFactor(npc, def));
    }

    /// <summary>#316: a taxa de queda da necessidade para esta pessoa, sem nada por cima (o dado com a personalidade): a roupa suja a multiplica.</summary>
    internal static double BaseRate(Npc npc, NeedDef def) => def.DecayPerHour * TraitFactor(npc, def);

    /// <summary>#261: o fator da personalidade na taxa de queda (<see cref="NeedVariation"/>), 0,5 a 1,5; 1 sem o bloco. Conta pura do momento.</summary>
    private static double TraitFactor(Npc npc, NeedDef def)
    {
        if (def.Variation?.Traits is not { } traits) return 1;
        double factor = 1;
        foreach (var (name, weight) in Ordered.GetValue(traits, static t => [.. t.OrderBy(kv => kv.Key, StringComparer.Ordinal)])) // a ordem é a do dado, achada uma vez: a conta roda a cada olhada na bexiga
            factor += weight * (SocialInteractions.Trait(npc.Personality, name) - 50) / 50.0;
        return Math.Clamp(factor, 0.5, 1.5);
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IReadOnlyDictionary<string, double>, KeyValuePair<string, double>[]> Ordered = new();

    /// <summary>#301: refaz a taxa da necessidade que enche com a água do corpo (<see cref="NeedWater"/>: a bexiga) pela hidratação de agora e pelo sono. Chamado quando a água entra (a sede sobe), ao deitar e
    /// levantar e de hora em hora (<see cref="Hourly"/>): a taxa segue a sede de perto, sem estado novo além da própria necessidade. Sem bloco <c>water</c> no dado, nada muda.</summary>
    public static void Kidney(WorldState world, Npc npc, long ms)
    {
        if (npc.ExtraNeeds is not { } extra || Catalog(world) is not { HasWater: true } catalog) return;
        bool asleep = Asleep(npc);
        foreach (var def in catalog.Needs)
        {
            if (def.Water is not { } water || !extra.TryGetValue(def.Id, out var need)) continue;
            double rate = KidneyRate(world, npc, def, water, asleep, ms);
            if (Math.Abs(rate - need.DecayRatePerHour) > 1e-9) npc.SetExtraNeed(def.Id, need.WithDecayRateAtMs(rate, ms));
        }
    }

    private static bool Asleep(Npc npc) => npc.CurrentAction == LivingWorld.Domain.Behavior.ActionType.Sleep && npc.SleepNeed.DecayRatePerHour < 0;

    private static double KidneyRate(WorldState world, Npc npc, NeedDef def, NeedWater water, bool asleep, long ms)
    {
        double hydration = Math.Clamp(Value(world, npc, water.From, ms) ?? 100, 0, 100) / 100.0;
        double rate = def.DecayPerHour * TraitFactor(npc, def) * (water.DryShare + (1 - water.DryShare) * hydration) * (asleep ? water.SleepFactor : 1)
            + BodySymptoms.DrainPerHour(world, npc, def.Id, ms); // #368: a diarreia apressa a bexiga aos poucos (antes tirava o bloco da hora de uma vez)
        if (npc.Reproduction?.Pregnancy is not null) rate *= PregnancyBody.Factor(world, npc, def.Id, ms); // #323: a gravidez aperta a bexiga (no começo e no fim)
        return rate;
    }

    /// <summary>#1027: a queda por hora de <paramref name="need"/> com a pessoa de pé, ainda que agora durma: a fome e a sede sem o fator do sono (<see cref="Npc.AwakeDecayRate"/>) e a bexiga sem o dela.</summary>
    internal static double AwakeRate(WorldState world, Npc npc, string need, double currentRate) =>
        Asleep(npc) && Catalog(world)?.Find(need) is { Water: { } water } def ? KidneyRate(world, npc, def, water, asleep: false, world.CurrentDate.TotalMilliseconds) : npc.AwakeDecayRate(need, currentRate);

    /// <summary>#1027: o nível em <paramref name="ms"/> se a pessoa se levanta agora: para quem dorme, a queda é a da vigília; para quem está de pé, o de sempre (<see cref="Value"/>).</summary>
    internal static double? AwakeValue(WorldState world, Npc npc, string id, long ms)
    {
        long now = world.CurrentDate.TotalMilliseconds;
        if (!Asleep(npc) || ms <= now || CriticalNeeds.LazyOf(npc, id) is not { } lazy) return Value(world, npc, id, ms);
        return Math.Clamp(lazy.ValueAtMs(now) - AwakeRate(world, npc, id, lazy.DecayRatePerHour) * (ms - now) / WorldMillis.PerHour, 0, 100);
    }

    /// <summary>O nível (0–100) de uma necessidade, de sempre ou do catálogo, em <paramref name="ms"/>; nulo se o id não existe.</summary>
    public static double? Value(WorldState world, Npc npc, string id, long ms)
    {
        if (npc.BuiltinNeedAtMs(id, ms) is { } builtin) return builtin;
        if (Catalog(world)?.Find(id) is not { } def) return null;
        return npc.ExtraNeeds is { } extra && extra.TryGetValue(id, out var need) ? need.ValueAtMs(ms) : def.Start;
    }

    /// <summary>Soma <paramref name="delta"/> (pode ser negativo) ao nível da necessidade em <paramref name="ms"/>, limitado a 0–100.</summary>
    public static void Add(WorldState world, Npc npc, string id, double delta, long ms)
    {
        if (Value(world, npc, id, ms) is not { } now) return;
        double next = Math.Clamp(now + delta, 0, 100);
        if (delta > 0 && npc.WarnedNeeds is not null) CriticalNeeds.Rose(world, npc, id, next); // #958
        if (NeedIds.IsBuiltin(id))
        {
            npc.SetBuiltinNeedAtMs(id, next, ms);
            if (delta > 0) Kidney(world, npc, ms); // #301: a água que entra (a sede sobe) apressa a bexiga
            return;
        }

        var def = Catalog(world)!.Find(id)!;
        var need = npc.ExtraNeeds is { } extra && extra.TryGetValue(id, out var own) ? own : new LazyNeed(def.Start, ms, def.DecayPerHour);
        npc.SetExtraNeed(id, need.WithValueAtMs(next, ms));
        if (delta > 0) Kidney(world, npc, ms); // #301: o vaso (e o resto do catálogo) também refresca a taxa: quem levantou da cama por outro caminho entra no ritmo de vigília
    }

    /// <summary>As necessidades do catálogo da pessoa agora (ordem do cenário); vazio sem catálogo.</summary>
    public static IReadOnlyList<NeedReading> Readings(WorldState world, Npc npc, long ms)
    {
        if (Catalog(world) is not { } catalog) return [];
        var list = new List<NeedReading>(catalog.Needs.Count);
        foreach (var def in catalog.Needs)
        {
            double v = Value(world, npc, def.Id, ms) ?? def.Start;
            list.Add(new NeedReading(def.Id, def.Name, (int)Math.Round(v, MidpointRounding.AwayFromZero), v <= def.UrgentBelow, def.Color, def.Icon));
        }

        return list;
    }

    /// <summary>#260: para onde cada necessidade vai agora, em pontos por hora de mundo (positivo sobe, negativo cai): a queda da necessidade (de sempre ou do
    /// catálogo, a taxa que o corpo tem neste instante, inclusive recuperando ao dormir ou comer) mais o que o uso do catálogo em curso entrega. É o que o cliente
    /// desenha como seta de tendência: nunca ele adivinha pela diferença de duas leituras.</summary>
    public static IReadOnlyDictionary<string, double> Rates(WorldState world, Npc npc)
    {
        var rates = new Dictionary<string, double>
        {
            ["hunger"] = -npc.HungerNeed.DecayRatePerHour,
            ["thirst"] = -npc.ThirstNeed.DecayRatePerHour,
            ["sleep"] = -npc.SleepNeed.DecayRatePerHour,
            ["social"] = -npc.SocialNeed.DecayRatePerHour,
        };
        if (Catalog(world) is { } catalog)
            foreach (var def in catalog.Needs)
                rates[def.Id] = npc.ExtraNeeds is { } extra && extra.TryGetValue(def.Id, out var need) ? -need.DecayRatePerHour : -def.DecayPerHour;
        if (npc.BodyTask is { Action: ObjectUsage.Action, Use: { } useId, Doing: true } task
            && ObjectUsage.Resolve(world, task.Building, task.Piece, useId) is { IsSuccess: true, Value: { } target })
            foreach (var effect in target.Use.Effects)
                if (rates.ContainsKey(effect.Need)) rates[effect.Need] += effect.PerHour * (effect.Need == "hunger" && effect.PerHour > 0 ? FoodNutrition.HungerFactor(world, npc, target.Use) : 1); // #505: o doce enche menos
        return rates;
    }

    /// <summary>A necessidade do catálogo mais urgente (a mais abaixo do próprio limite) se já passou dele; nula se nenhuma pede atenção.</summary>
    public static NeedDef? MostUrgent(WorldState world, Npc npc, long ms)
    {
        if (Catalog(world) is not { } catalog) return null;
        NeedDef? worst = null;
        double gap = 0;
        foreach (var def in catalog.Needs)
        {
            double over = def.UrgentBelow - (Value(world, npc, def.Id, ms) ?? def.Start);
            if (over > gap) { gap = over; worst = def; }
        }

        return worst;
    }

    /// <summary>#495: uma necessidade do catálogo abaixo do limite que a casa atende agora (<see cref="HomeCannotServe"/>): a que chama quem está fora para casa.</summary>
    public static bool UrgentHomeServes(WorldState world, Npc npc, long ms, bool awake = false)
    {
        if (Catalog(world) is not { } catalog) return false;
        foreach (var def in catalog.Needs)
            if (((awake ? AwakeValue(world, npc, def.Id, ms) : Value(world, npc, def.Id, ms)) ?? def.Start) < def.UrgentBelow && !HomeCannotServe(world, npc, def.Id)) return true;
        return false;
    }

    /// <summary>#495: os usos da casa que sobem <paramref name="need"/> estão todos parados: o serviço cortado pela conta atrasada (#263) ou a peça quebrada (#424). Ir para casa por ela não atende nada
    /// (o Seu Tomás, com a água cortada e a higiene em zero, ia do largo para casa e de casa ao largo a cada 10 min). Sem uso que a atenda na casa, falso: a regra de antes vale. A peça ocupada, o banheiro
    /// trancado e a despensa vazia esperam a vez em casa (a compra sai de lá).</summary>
    public static bool HomeCannotServe(WorldState world, Npc npc, string need)
    {
        if (world.ObjectCatalog is not { } catalog || HomeOf(world, npc) is not { } home) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        bool any = false;
        for (int i = 0; i < pieces.Count; i++)
        {
            if (pieces[i].Spot is null || catalog.Find(pieces[i].Id) is not { Uses: { } uses }) continue;
            foreach (var use in uses)
            {
                if (use is not { Action: null, Hidden: false } || !Raises(use, need)) continue;
                any = true;
                if (LivingWorld.Simulation.Careers.CareerWork.BlockedUse(world, npc, use) is null && FurnitureWear.Refusal(world, home.Id.Value, i, use.Id) is null) return false;
            }
        }
        return any;
    }

    /// <summary>#908: a casa da pessoa tem um uso que sobe <paramref name="need"/> e ele não está parado. Sem casa, ou sem a peça, falso.</summary>
    internal static bool HomeServes(WorldState world, Npc npc, string need)
    {
        if (world.ObjectCatalog is not { } catalog || HomeOf(world, npc) is not { } home) return false;
        foreach (var piece in HomeFurniture.Of(home, catalog))
            if (piece.Spot is not null && catalog.Find(piece.Id) is { Uses: { } uses })
                foreach (var use in uses)
                    if (use is { Action: null, Hidden: false } && Raises(use, need)) return !HomeCannotServe(world, npc, need);
        return false;
    }

    private static bool Raises(ObjectUseDef use, string need)
    {
        var effects = use.Effects; // por índice: perguntado a cada peça da casa, e o enumerador da interface aloca
        for (int i = 0; i < effects.Count; i++)
            if (effects[i].PerHour > 0 && effects[i].Need == need) return true;
        return false;
    }

    /// <summary>"Você está com a bexiga cheia → Vaso": o alerta do cenário e o primeiro objeto da casa que atende à necessidade.</summary>
    public static NeedHint? Hint(WorldState world, Npc npc, long ms)
    {
        if (MostUrgent(world, npc, ms) is not { } def || world.ObjectCatalog is not { } catalog) return null;
        string? objectName = null, useName = null;
        double best = 0;
        if (HomeOf(world, npc) is { } building)
        {
            // #246 (6º teste): o objeto que MAIS atende (a TV para a diversão, não o fogão que dá +6 ao cozinhar); empate fica com o primeiro da casa
            foreach (var id in catalog.FurnishingFor(building))
            {
                if (catalog.Find(id) is not { Uses: { } uses } descriptor) continue;
                foreach (var use in uses)
                {
                    if (use.Hidden) continue;
                    double gain = use.Effects.Where(e => e.Need == def.Id).Select(e => e.PerHour).DefaultIfEmpty(0).Max();
                    if (gain <= best) continue;
                    best = gain;
                    objectName = descriptor.Name ?? descriptor.Id;
                    useName = use.Name;
                }
            }
        }

        return new NeedHint(def.Id, def.Alert ?? def.Name, objectName, useName);
    }

    /// <summary>A casa da pessoa (prédio da moradia), ou nulo.</summary>
    public static Building? HomeOf(WorldState world, Npc npc) =>
        npc.Household is { } h && world.FindHousehold(h) is { Dwelling: { } dwelling } ? world.FindBuilding(dwelling) : null;

    /// <summary>A cada hora de mundo (só para quem tem necessidades do catálogo): o que a necessidade baixa faz — saúde, solidão. Sem estado novo:
    /// a conta sai do valor preguiçoso e do relógio. O peso nos laços (<c>bond</c>) é aplicado a cada conversa (<see cref="BondPenalty"/>).</summary>
    public static void Hourly(WorldState world, Npc npc, long nowMs)
    {
        if (npc.ExtraNeeds is null || Catalog(world) is not { } catalog) return;
        Kidney(world, npc, nowMs); // #301: a hidratação caiu um pouco nesta hora (e quem deitou ou levantou por outro caminho entra no fator do sono)
        Wardrobe.Sweat(world, npc, nowMs); // #316: a roupa vestida que sujou apressa a higiene
        CriticalNeeds.MidHour(world, npc, nowMs); // #1150: no passo de uma hora, a ida curta ao vaso
        var home = npc.Household is { } h ? world.FindHousehold(h) : null;
        foreach (var def in catalog.Needs)
        {
            if (def.Effects is not { } effects) continue;
            if (home is { LostHome: true }) CareOutdoors(world, npc, home, def, nowMs);
            double v = Value(world, npc, def.Id, nowMs) ?? def.Start;
            foreach (var effect in effects)
            {
                if (v >= effect.Below) continue;
                if (effect.Target == NeedEffectTargets.Health)
                    npc.SetHealth(npc.Health + (int)Math.Round(effect.PerHour, MidpointRounding.AwayFromZero));
                else if (effect.Target == NeedEffectTargets.Social)
                    Add(world, npc, "social", effect.PerHour, nowMs);
            }
        }
    }

    /// <summary>#908: quem não tem teto não tem vaso nem chuveiro, e a necessidade que tira saúde ficava no zero para sempre: a saúde ia a 0 em dois dias. Ele se atende na rua
    /// só quando não dá mais para segurar (a linha do próprio dado em que ela tira saúde): até lá paga o que o catálogo já cobra de quem está apertado ou sujo (o humor, a vergonha, o laço), e o
    /// banheiro do lugar onde está (<c>interrupt.away</c>), que vale antes dessa linha, vem primeiro. Gasta o que o uso da casa gastaria (<see cref="ObjectUseDef.Consumes"/>): a água do rio ou da
    /// fonte a pé (a mesma distância de quem enche a despensa nela); sem ela, a que a pessoa tem, menos a de beber do dia; sem nenhuma, segue sujo.</summary>
    private static void CareOutdoors(WorldState world, Npc npc, Household onStreet, NeedDef def, long nowMs)
    {
        double level = Value(world, npc, def.Id, nowMs) ?? def.Start;
        bool hurts = def.Effects!.Any(e => NeedEffectTargets.Harms(e) && level < e.Below);
        bool early = !hurts && WashWork.RuleOf(world) is not null && level < WashLine(world, def) && !WaterAtHand(world, npc); // #1223: quem carrega a água do banho não espera a sujeira fazer mal, senão a bebe antes (a do rio não acaba: vale a #908)
        if (!hurts && !early || world.ObjectCatalog is not { } catalog) return;
        foreach (var piece in catalog.Objects)
            foreach (var use in piece.Uses ?? [])
            {
                if (use.UntilFull != def.Id || use.Hidden || early && use.Consumes?.Any(c => c.Resource == world.EconomyRules.WaterResourceId) != true || SpentOutdoors(world, npc, onStreet, use) is not { } spent) continue;
                foreach (var c in spent) onStreet.Withdraw(new ResourceType(c.Resource), c.Quantity);
                Add(world, npc, def.Id, 100, nowMs);
                if (WashWork.RuleOf(world) is not null) Wardrobe.RinseWorn(world, npc, def.Id, nowMs); // #1223
                return;
            }
    }

    /// <summary>#908: o que o uso gastaria do que a pessoa sem teto carrega (o rio a pé dá a água), guardando a de beber do dia; nulo se não dá.</summary>
    private static List<UseConsume>? SpentOutdoors(WorldState world, Npc npc, Household onStreet, ObjectUseDef use)
    {
        var spent = (use.Consumes ?? []).Where(c => c.Resource != world.EconomyRules.WaterResourceId || !WaterAtHand(world, npc)).ToList();
        return spent.Any(c => onStreet.Stock.GetValueOrDefault(new ResourceType(c.Resource)) < c.Quantity + onStreet.Members.Count) ? null : spent;
    }

    private static bool WaterAtHand(WorldState world, Npc npc) => world.NaturalWaterRules is { Enabled: true } rules
        && NaturalWaterSystem.WalkToWater(world, npc.CurrentLocation, rules.SearchRadiusCells) <= rules.MaxWalkTicks;

    /// <summary>#908: sem teto, já precisando de banho (a linha de urgência do próprio dado) e sem a água dele: vale ir buscá-la na banca ou no poço, como quem tem casa vai ao chuveiro.</summary>
    internal static bool LacksWashWater(WorldState world, Npc npc)
    {
        if (npc.ExtraNeeds is null || npc.Household is not { } id || world.FindHousehold(id) is not { LostHome: true } onStreet) return false;
        if (Catalog(world) is not { } needs || world.ObjectCatalog is not { } catalog) return false;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        foreach (var def in needs.Needs)
        {
            if (def.Effects?.Any(NeedEffectTargets.Harms) != true || (Value(world, npc, def.Id, nowMs) ?? def.Start) >= WashLine(world, def)) continue;
            var uses = catalog.Objects.SelectMany(o => o.Uses ?? []).Where(u => u.UntilFull == def.Id && !u.Hidden).ToList();
            if (uses.Count > 0 && uses.All(u => SpentOutdoors(world, npc, onStreet, u) is null)) return true;
        }
        return false;
    }

    /// <summary>#1223: com o serviço em troca do banho no dado, quem não tem teto procura se lavar na mesma linha de quem tem casa (<c>seekBelow</c>); sem ele, só na urgência, como antes.</summary>
    private static double WashLine(WorldState world, NeedDef def) => WashWork.RuleOf(world) is null ? def.UrgentBelow : Math.Max(def.UrgentBelow, def.SeekBelow ?? 0);

    /// <summary>#958: o nível abaixo do qual a necessidade tira saúde: a linha do próprio dado, ou o zero da fome, da sede e do sono (o motor mata quem fica nele). Nulo: não tira.</summary>
    internal static double? HealthLine(WorldState world, string need)
    {
        if (need is "hunger" or "thirst" or "sleep") return AtZero;
        double line = 0;
        if (Catalog(world)?.Find(need)?.Effects is { } effects)
            foreach (var effect in effects)
                if (NeedEffectTargets.Harms(effect)) line = Math.Max(line, effect.Below);
        return line > 0 ? line : null;
    }

    private const double AtZero = 1e-9;

    /// <summary>Quando a pessoa precisa redecidir por causa do catálogo: o fim do uso de objeto em curso, ou o instante em que a necessidade que ainda decai cruza o
    /// limite de urgência (se já cruzou, uma hora depois: o NPC que não achou como atendê-la tenta de novo sem acordar a cada tick). <c>long.MaxValue</c>: nada.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        long next = long.MaxValue;
        if (npc.BodyTask is { Action: ObjectUsage.Action or SocialInteractions.Action } task && task.UntilMs > nowMs) next = task.UntilMs;
        if (npc.BodyTask is null) next = Math.Min(next, SocialInteractions.NextCheckMs(world, npc, nowMs)); // #259: de tempos em tempos quem está só vê se quer companhia
        next = Math.Min(next, CriticalNeeds.NextCheckMs(world, npc, nowMs)); // #268: o corpo conduzido olha a necessidade crítica; #275: o parceiro também (o mesmo caminho)
        if (npc.ExtraNeeds is null || Catalog(world) is not { } catalog) return next;
        next = Math.Min(next, CriticalNeeds.InterruptWakeMs(world, npc, nowMs)); // #273: a ação longa cede quando a necessidade cruza o nível de interromper
        foreach (var def in catalog.Needs)
        {
            if (!npc.ExtraNeeds.TryGetValue(def.Id, out var need) || need.DecayRatePerHour <= 0) continue;
            double v = need.ValueAtMs(nowMs);
            double line = def.SeekBelow ?? def.UrgentBelow; // #261: quem está à toa já procura um uso abaixo de SeekBelow
            long at = v <= line ? nowMs + (npc.CurrentAction != LivingWorld.Domain.Behavior.ActionType.Sleep && (line - v) / need.DecayRatePerHour < 1.0 && Catalog(world)?.Critical is { } critical ? CriticalNeeds.RetryMs(critical) : WorldMillis.PerHour) : nowMs + Math.Max(1L, (long)Math.Ceiling((v - line) / need.DecayRatePerHour * WorldMillis.PerHour));
            if (at < next) next = at;
        }

        return next;
    }

    /// <summary>#255/#258: a conversa de <paramref name="speaker"/> piora (ou não) o laço de <paramref name="listener"/> por ela, conforme o estado dele (<see cref="BondPenalty"/>).
    /// O mesmo peso vale para a conversa do jogador, entre dois NPCs e nas interações sociais do catálogo.</summary>
    public static void WeighBond(WorldState world, Npc speaker, Npc listener, long nowMs)
    {
        if (BondPenalty(world, speaker, nowMs) is var weight && weight >= 0 && Wardrobe.Rules(world)?.Fashion is null
            || !world.Relationships.TryGetValue(new LivingWorld.Domain.Population.Family.RelationshipKey(listener.Id, speaker.Id), out var heard)) return;
        if (weight >= 0) weight = Wardrobe.FirstImpression(world, speaker, heard, nowMs); // #1534: bem-vestido
        if (weight != 0) heard.Shift(LivingWorld.Domain.Population.Family.RelationshipAxis.Affection, weight);
    }

    /// <summary>O quanto o estado da pessoa pesa no laço com quem conversa com ela (soma dos <c>bond</c> das necessidades abaixo do limite; 0 = nada).
    /// Negativo: a conversa piora o laço.</summary>
    public static double BondPenalty(WorldState world, Npc npc, long nowMs)
    {
        if (npc.ExtraNeeds is null || Catalog(world) is not { } catalog) return 0;
        double sum = 0;
        foreach (var def in catalog.Needs)
        {
            if (def.Effects is not { } effects) continue;
            double v = Value(world, npc, def.Id, nowMs) ?? def.Start;
            foreach (var effect in effects)
                if (effect.Target == NeedEffectTargets.Bond && v < effect.Below) sum += effect.PerHour;
        }

        return sum + Wardrobe.BondPenalty(world, npc, nowMs); // #316: a roupa suja ou surrada também pesa na conversa
    }
}
