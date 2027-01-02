using LivingWorld.Domain.Behavior;
using LivingWorld.Domain.Economy;
using LivingWorld.Domain.Geography;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Careers;
using LivingWorld.Simulation.Climate;
using LivingWorld.Simulation.Core;
using LivingWorld.Simulation.Scheduling;

namespace LivingWorld.Simulation.Objects;

/// <summary>A roupa vestida como o cliente a desenha (#316): o tipo (casa, trabalho, dormir...), o nome e a cor do dado, a sujeira (0 limpa, 100 suja, passa disso) e a conservação (100 nova).
/// #361: <c>Outer</c>, a peça de cima vestida por cima (o agasalho), na mesma forma; nula sem ela (o contrato é aditivo).</summary>
public sealed record OutfitView(string Kind, string Name, string? Color, int Dirt, int Condition,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] OutfitView? Outer = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PartView>? Parts = null); // #1534: as peças

/// <summary>#316: uma peça no varal da casa para o cliente: de quem é, o tipo (nome e cor do dado) e quando fica seca (a lavagem na chuva já pôs a hora mais longe, <c>rainFactor</c>).</summary>
public sealed record DryingView(long Owner, string Kind, string Name, string? Color, long ReadyMs);

/// <summary>#316 (ADR-0058): a roupa como estado. Cada pessoa tem um guarda-roupa (<see cref="WardrobeState"/>: peças de um tipo, com conservação e o tempo vestidas) e troca de roupa por um
/// motivo (acordar, o turno pelo código do cargo, deitar, o banho, o frio), pelo uso do guarda-roupa: a troca toma minutos como qualquer uso. A peça tirada volta ao guarda-roupa ou vai ao cesto;
/// lavar (a máquina, o tanque) leva o cesto da casa ao varal, que seca e devolve ao guarda-roupa; cada lavagem gasta a peça, a gasta se desfaz e a falta leva a comprar na loja do bairro (a moeda e o
/// estoque só mudam de mão). Tudo vem do dado (<see cref="ClothesRules"/>); a sujeira é preguiçosa (o tempo vestida e o relógio, na leitura): nada por tick. Sem o bloco <c>Clothes</c>, nada roda.</summary>
public static class Wardrobe
{
    private const long MinuteMs = 60_000L;

    public static ClothesRules? Rules(WorldState world) => HomeLife.Catalog(world)?.Clothes;

    private static long DayMs(WorldState world) => world.Calendar.HoursPerDay * (long)WorldMillis.PerHour;

    // ------------------------------------------------------------------------------------------------ leitura (preguiçosa)

    /// <summary>A sujeira da peça em <paramref name="nowMs"/>: horas vestida desde a lavagem ÷ <c>CleanHours</c> do tipo (1 = suja). A vestida soma a vez em curso.</summary>
    public static double Dirt(ClothesRules rules, WardrobeState state, Garment g, long nowMs)
    {
        double clean = (rules.Find(g.Kind)?.CleanHours ?? 12) * WorldMillis.PerHour;
        long worn = g.WornMs + (g.Id == state.Worn && state.WornSinceMs >= 0 ? Math.Max(0, nowMs - state.WornSinceMs) : 0)
            + (g.Id == state.Over && state.OverSinceMs >= 0 ? Math.Max(0, nowMs - state.OverSinceMs) : 0); // #361: a peça de cima suja pelo tempo dela (pendurada no trabalho, -1, não)
        return worn / clean;
    }

    private static bool Available(Garment g, long nowMs) => g.Place == GarmentPlace.Closet || g.Place == GarmentPlace.Drying && g.ReadyMs <= nowMs;

    private static bool Fits(ClothesRules rules, Garment g, int age) => age >= rules.AdultAgeYears || age - g.BoughtAgeYears < rules.OutgrowYears;

    private static bool Usable(ClothesRules rules, Garment g, int age) => g.Condition >= rules.WornOutBelow && Fits(rules, g, age);

    /// <summary>A peça do tipo <paramref name="kind"/> que a pessoa veste agora: das guardadas e limpas, a que já foi vestida e ainda não vai ao cesto (como quem veste de novo o pijama de ontem), senão a mais limpa.
    /// #359: a peça de cima (<c>outer</c>, o agasalho) sem nenhuma guardada sai do cesto, a menos suja: no frio quem só tem o agasalho sujo o veste assim mesmo (a sujeira cobra o que o dado já cobra).
    /// #384: o tipo com <c>rewearUpTo</c> (o pijama) também sai do cesto, o menos usado, abaixo dessa sujeira: ninguém deita de roupa do dia por falta do pijama lavado.</summary>
    private static Garment? Pick(ClothesRules rules, WardrobeState state, string kind, long nowMs, int age, bool hot = false)
    {
        Garment? reuse = null, fresh = null, hamper = null, light = null;
        double reuseDirt = -1, freshDirt = double.MaxValue;
        var def = rules.Find(kind);
        bool outer = def?.Outer == true;
        double rewear = def?.RewearUpTo ?? 0;
        foreach (var g in state.Items)
        {
            if (g.Kind != kind || !Usable(rules, g, age)) continue;
            if (!Available(g, nowMs))
            {
                if ((outer || rewear > 0 && Dirt(rules, state, g, nowMs) < rewear) && g.Place == GarmentPlace.Hamper && (hamper is null || g.WornMs < hamper.WornMs)) hamper = g; // o cesto: a menos usada (a sujeira é o tempo vestida)
                continue;
            }

            double d = Dirt(rules, state, g, nowMs);
            if (d >= 1) continue;
            if (hot) // #1534: no calor, a mais leve das limpas
            {
                if (light is null || Fashion.WarmthC(rules.Fashion, g) < Fashion.WarmthC(rules.Fashion, light)) light = g;
                continue;
            }

            if (d > 0 && d < rules.HamperAt && d > reuseDirt) { reuse = g; reuseDirt = d; }
            if (d < freshDirt) { fresh = g; freshDirt = d; }
        }

        return light ?? reuse ?? fresh ?? hamper;
    }

    /// <summary>#359: o tipo é de cima (<c>outer</c> no dado, o agasalho)?</summary>
    private static bool Outer(ClothesRules rules, string kind) => rules.Find(kind)?.Outer == true;

    /// <summary>O que vestir para <paramref name="want"/>: uma peça dele ou, faltando, do que o dado manda no lugar (<c>fallback</c>), na ordem.</summary>
    private static Garment? Choice(ClothesRules rules, WardrobeState state, string want, long nowMs, int age, bool hot = false)
    {
        if (Pick(rules, state, want, nowMs, age, hot) is { } g) return g;
        if (rules.Fallback is { } fb && fb.TryGetValue(want, out var others))
            foreach (var other in others)
                if (Pick(rules, state, other, nowMs, age, hot) is { } alt) return alt;
        return null;
    }

    /// <summary>#375: sem peça limpa para sair, a do cesto menos usada entre o tipo pedido e os substitutos do dado que saem de casa (nunca o pijama, <c>indoors</c>); nula sem nenhuma.</summary>
    private static Garment? FromHamper(ClothesRules rules, WardrobeState state, string want, int age)
    {
        Garment? best = null;
        IEnumerable<string> kinds = rules.Fallback is { } fb && fb.TryGetValue(want, out var others) ? others.Prepend(want) : [want];
        foreach (var kind in kinds)
        {
            if (rules.Find(kind) is not { Indoors: false }) continue;
            foreach (var g in state.Items)
                if (g.Kind == kind && g.Place == GarmentPlace.Hamper && Usable(rules, g, age) && (best is null || g.WornMs < best.WornMs)) best = g;
        }

        return best;
    }

    /// <summary>O tipo de roupa do cargo (o código do cargo no dado; sem ele, o de trabalho).</summary>
    private static string WorkKind(WorldState world, Npc npc, ClothesRules rules) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && rules.Moments.Careers is { } map && map.TryGetValue(job.Career, out var kind) ? kind : rules.Moments.Work;

    /// <summary>No turno agora (fora, no empregador, ou no posto do bairro).</summary>
    private static bool AtWork(WorldState world, Npc npc, long nowMs) =>
        CareerWork.IsAway(world, npc) && npc.Wardrobe?.Trip is not { Out: true } && world.Illness?.ErrandOf(npc.Id.Value) is null && !Groceries.IsAway(world, npc) && !HomeRepair.IsAway(world, npc) || world.Careers?.JobOf(npc.Id.Value) is { ArriveMs: > 0, ReturnMs: 0 } onSite && onSite.WorkEndMs > nowMs;

    /// <summary>O motivo de agora (#316): dormindo ou na hora de deitar, o pijama; no turno e nos <c>shiftLeadMin</c> antes de sair, a roupa do cargo; com frio, o agasalho; senão a de casa.
    /// <paramref name="at"/>: a célula cujo tempo decide o frio (sem ela, onde o corpo está).</summary>
    public static string Wanted(WorldState world, Npc npc, ClothesRules rules, long nowMs, CellCoord? at = null)
    {
        var m = rules.Moments;
        if (npc.CurrentAction == ActionType.Sleep) return m.Sleep;
        if (AtWork(world, npc, nowMs)) return WorkKind(world, npc, rules);
        if (Rhythm.WantsBed(world, npc, nowMs)) return m.Sleep; // #416 (AD-327): quem vai deitar de fato (a regra da cama já recusa o cochilo que não cabe antes do turno) deita de pijama; a roupa do cargo vem ao acordar, ou às pressas na porta (Hurry)
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave - nowMs <= m.ShiftLeadMin * MinuteMs) return WorkKind(world, npc, rules);
        if (Rhythm.WantsBed(world, npc, nowMs) || RestedWake.StaysInBed(world, npc, nowMs) || RestedWake.NightWake(world, npc, nowMs)) return m.Sleep; // #361: de pé na madrugada segue de pijama
        if (BodySymptoms.WantsRest(world, npc, nowMs)) return m.Sleep; // #384: a febre que pede cama: deita de pijama, como à noite
        if (m.Cold is { } cold && !Layered(rules) && (at is { } cell ? Apparent(world, cell) : Felt(world, npc, rules)) is { } feel
            && feel < m.ColdBelowC + (npc.Wardrobe?.WornGarment?.Kind == cold ? m.ColdMarginC : 0)) return cold; // quem já pôs o agasalho só o tira quando esquenta de fato
        if (m.Out is { } outKind && (npc.Wardrobe?.Trip is not null || Visits.Holds(world, npc) || Groceries.IsAway(world, npc) || HomeRepair.IsAway(world, npc))) return outKind; // a ida à loja e ao mercado (#298), a visita ao vizinho, a loja da peça (#430)
        return m.Home;
    }

    /// <summary>Quem sai de casa (a visita, a ida à loja) se veste para sair antes, na porta (a troca rápida, sem o tempo do uso): a roupa de sair ou, no frio, o agasalho. Nada se já veste o que serve, limpa,
    /// ou se a peça certa não está limpa no guarda-roupa (sai como está). O frio que conta é o da soleira da porta de casa, por onde a pessoa sai (não o do canto da sala onde ela estava).
    /// #388: e o do destino <paramref name="to"/> (a porta do vizinho), o mais frio dos dois: o tempo muda de uma célula para outra do bairro.</summary>
    public static void Outing(WorldState world, Npc npc, long nowMs, CellCoord? to = null)
    {
        if (Rules(world) is not { } rules || rules.Moments.Out is null || npc.Wardrobe is not { } state) return;
        CellCoord? door = HomeLife.HomeOf(world, npc) is { } home && Players.PlayerGround.DoorOf(home) is { } d ? d.Doorstep : null;
        if (to is { } dest && Apparent(world, dest) is { } there && (door is not { } here || Apparent(world, here) is not { } feel || there < feel)) door = dest;
        string want = Wanted(world, npc, rules, nowMs, door);
        if (!(state.WornGarment is { } worn && worn.Kind == want && Dirt(rules, state, worn, nowMs) < 1) && Pick(rules, state, want, nowMs, npc.AgeYears(world.CurrentDate)) is not null) // sem a peça certa limpa, sai com o que está vestida
            Dress(world, npc, rules, nowMs, want);
        Door(world, npc, nowMs, npc.Wardrobe?.Trip?.BackMs ?? -1, to: to); // #361: no frio, o agasalho por cima
    }

    /// <summary>#341: a sensação do tempo no corpo agora: na rua, a da célula; dentro de um prédio, a da casa (o tempo da soleira mais <c>indoorC</c>), a mesma em todo cômodo. Nula sem clima.</summary>
    public static double? FeltC(WorldState world, Npc npc) => Rules(world) is { } rules ? Felt(world, npc, rules) : null;

    /// <summary>#1534: faz calor para quem escolhe a roupa (<c>fashion.effects.hotAboveC</c>, com a folga de uma roupa comum)?</summary>
    private static bool Hot(WorldState world, Npc npc, ClothesRules rules) => rules.Fashion?.Effects?.HotAboveC is { } line && Felt(world, npc, rules) is { } feel && feel > line - 4;

    private static double? Felt(WorldState world, Npc npc, ClothesRules rules)
    {
        if (world.Weather is null) return null;
        if (Players.PlayerGround.InsideBuilding(world, npc) is not { } id) return Apparent(world, npc.CurrentLocation) + (npc.BodyTask is { } task && HomeHaulTrip.InCar(task) ? rules.Moments.IndoorC : 0); // #296: a cabine do carro também abriga
        return Apparent(world, WeatherNow.DoorstepOf(world, id) ?? npc.CurrentLocation) + rules.Moments.IndoorC;
    }

    /// <summary>A sensação do tempo na célula agora (o que o frio da roupa lê); nula sem clima.</summary>
    public static double? ApparentAt(WorldState world, CellCoord at) => Apparent(world, at);

    /// <summary>#388: o passo à toa que sai de baixo de um teto (a casa, o mercado, a loja) para a rua no frio, agora ou na previsão da porta (<c>layers.lookAheadHours</c>), sem o agasalho por
    /// cima, não é dado: ninguém fica à toa na rua no frio sem agasalho; a pessoa fica no abrigo até a ida (a volta para casa é uma viagem, que passa pela porta). Sem camadas no dado, o passo de sempre.</summary>
    public static bool StaysInFromCold(WorldState world, Npc npc, CellCoord from, CellCoord to)
    {
        if (npc.Wardrobe is not { Over: null } || Rules(world) is not { } rules || !Layered(rules)) return false;
        if (Players.PlayerGround.At(world, from) is null || Players.PlayerGround.At(world, to) is not null) return false;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        return Apparent(world, to) is { } feel && feel < rules.Moments.ColdBelowC
            || ColdAhead(world, to, rules, nowMs, nowMs + (long)(rules.Layers!.LookAheadHours * WorldMillis.PerHour)); // a previsão da porta: a próxima hora que esfria
    }

    /// <summary>#388: na rua sem agasalho (o dele ficou em casa: guardado, no cesto, secando), com frio agora ou chegando na previsão da porta (<c>lookAheadHours</c>): a pessoa volta para casa em vez de ficar à toa
    /// na rua esfriando. A mesma previsão de <see cref="StaysInFromCold"/>, do lado de fora.</summary>
    public static bool ColdCallsHome(WorldState world, Npc npc, long nowMs)
    {
        if (npc.Wardrobe is not { Over: null } w || Rules(world) is not { } rules || !Layered(rules) || !w.Items.Any(g => Outer(rules, g.Kind))) return false;
        if (Players.PlayerGround.At(world, npc.CurrentLocation) is not null) return false; // dentro de um prédio: abrigado
        return Apparent(world, npc.CurrentLocation) is { } feel && feel < rules.Moments.ColdBelowC
            || ColdAhead(world, npc.CurrentLocation, rules, nowMs, nowMs + (long)(rules.Layers!.LookAheadHours * WorldMillis.PerHour));
    }

    /// <summary>#961: quem está em casa sem agasalho e sai agora seria chamado de volta pelo frio (<see cref="ColdCallsHome"/>) até <paramref name="endMs"/>: a porta (<see cref="Door"/>) só vê
    /// <c>lookAheadHours</c> à frente de agora, e na rua a previsão anda com o relógio. O frio que a porta já vê não conta: ela veste o agasalho.</summary>
    internal static bool ColdCallsBack(WorldState world, Npc npc, long nowMs, long endMs)
    {
        if (npc.Wardrobe is not { Over: null } w || Rules(world) is not { } rules || !Layered(rules) || !w.Items.Any(g => Outer(rules, g.Kind))) return false;
        long ahead = (long)(rules.Layers!.LookAheadHours * WorldMillis.PerHour);
        return Apparent(world, npc.CurrentLocation) is { } feel && feel >= rules.Moments.ColdBelowC
            && !ColdAhead(world, npc.CurrentLocation, rules, nowMs, nowMs + ahead) && ColdAhead(world, npc.CurrentLocation, rules, nowMs, endMs + ahead);
    }

    private static double? Apparent(WorldState world, CellCoord at) =>
        world.Weather is not null && WeatherNow.RowAt(world, at) is { } row ? WeatherNow.ApparentC(WeatherNow.TemperatureAt(world, at, world.CurrentDate.TotalHours), row) : null;

    /// <summary>A pessoa quer trocar de roupa agora (e tem o que vestir)? O motivo mudou, a roupa vestida sujou e há outra limpa, ou saiu do banho.</summary>
    public static bool NeedsChange(WorldState world, Npc npc, long nowMs, bool forBed = false)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state) return false;
        string want = Wanted(world, npc, rules, nowMs);
        var worn = state.WornGarment;
        bool fresh = state.Fresh && (state.Wet || worn is null || !Outer(rules, worn.Kind)); // #359: o banho não pede outro agasalho (a peça de cima); molhado da chuva, sim
        if (!fresh && worn is not null && worn.Kind == want && Dirt(rules, state, worn, nowMs) < 1) return false;
        if (!fresh && !forBed && want == rules.Moments.Sleep && ShowerFirst(world, npc, rules, nowMs)) return false; // #397: o banho de antes da cama vem antes do pijama (o banho pede a peça limpa depois)
        int age = npc.AgeYears(world.CurrentDate);
        if (Choice(rules, state, want, nowMs, age, Hot(world, npc, rules)) is not { } choice) return false;
        if (KeepsOuter(rules, state, worn, want, choice)) return false;
        if (!fresh && worn is not null && worn.Kind == want && rules.Find(want) is { RewearUpTo: > 0 and var upTo } && Dirt(rules, state, worn, nowMs) < upTo && (choice.Kind != want || choice.Place == GarmentPlace.Hamper))
            return false; // #384: o pijama sujo que ainda se veste fica no corpo enquanto não há um limpo (antes ia para a roupa de casa e voltava do cesto, sem fim)
        if (worn is null || fresh) return true;
        if (choice.Place == GarmentPlace.Hamper && choice.Kind == worn.Kind) return false; // #384: trocar a peça suja do corpo por outra do cesto, do mesmo tipo, não adianta (o pijama de ontem pelo de anteontem)
        double dirt = Dirt(rules, state, worn, nowMs);
        if (worn.Kind == want || choice.Kind == worn.Kind) return dirt >= 1; // o que serve já está no corpo: só troca se sujou
        if (choice.Kind != want && rules.Fallback?.GetValueOrDefault(want)?.Contains(worn.Kind) == true) return dirt >= 1; // já veste um substituto aceito e a peça certa não voltou: não troca um substituto por outro
        return true;
    }

    /// <summary>#397: o pijama está retido pelo banho de antes da cama (<see cref="ShowerFirst"/>)? Quem vai deitar sem o banho (a vez não veio) o veste com <c>TryDress(forBed: true)</c>.</summary>
    public static bool HeldForShower(WorldState world, Npc npc, long nowMs) =>
        Rules(world) is { } rules && npc.Wardrobe is not null && Wanted(world, npc, rules, nowMs) == rules.Moments.Sleep && !NeedsChange(world, npc, nowMs) && NeedsChange(world, npc, nowMs, forBed: true);

    /// <summary>#410: o pijama retido pelo banho (<see cref="HeldForShower"/>) e o cômodo do banho (<c>moments.freshAfter</c>) trancado por outra pessoa num uso privado (o cônjuge no vaso do banheiro):
    /// a pessoa espera a vez do banho em vez de vestir o pijama agora e trocar de novo ao sair do banho (duas trocas). O chuveiro em si está livre, então a espera do vaso (#301) não a via.</summary>
    public static bool WaitsShowerRoom(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { Moments.FreshAfter: { Count: > 0 } after } || !HeldForShower(world, npc, nowMs) || HomeLife.HomeOf(world, npc) is not { } home || world.ObjectCatalog is not { } catalog) return false;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id)?.Uses is { } uses)
                foreach (var use in uses)
                    if (after.Contains(use.Id) && ObjectUsage.RoomTaken(world, home, i, use.Id, npc)) return true;
        return false;
    }

    /// <summary>#397: indo deitar com a higiene abaixo da linha de antes da cama (<c>NeedCritical.bedtime.before.hygiene</c>) e um banho em casa (<c>moments.freshAfter</c>), com <c>moments.showerFirst</c>, o banho vem primeiro: quem
    /// veste o pijama antes trocava de novo ao sair do banho (duas trocas). Exausto (só o crítico de <c>sleepFirst</c>), o banho espera a manhã e o pijama vem.</summary>
    private static bool ShowerFirst(WorldState world, Npc npc, ClothesRules rules, long nowMs)
    {
        if (!rules.Moments.ShowerFirst || rules.Moments.FreshAfter is not { Count: > 0 } after || CriticalNeeds.RulesOf(world) is not { Bedtime.Before: { } before } critical || !before.TryGetValue("hygiene", out double line)) return false;
        if ((HomeLife.Value(world, npc, "hygiene", nowMs) ?? 100) >= line || CriticalNeeds.Spent(world, npc, critical, nowMs)) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || world.ObjectCatalog is not { } catalog) return false;
        return HomeFurniture.Of(home, catalog).Any(p => p.Spot is not null && catalog.Find(p.Id)?.Uses is { } uses && uses.Any(u => after.Contains(u.Id)));
    }

    /// <summary>#359: no frio, quem veste o único agasalho (a peça de cima do tipo pedido), mesmo sujo, fica com ele em vez de trocá-lo pelo substituto (a roupa de casa): só a chuva o tira (vai secar).</summary>
    private static bool KeepsOuter(ClothesRules rules, WardrobeState state, Garment? worn, string want, Garment choice) =>
        worn is not null && !state.Wet && worn.Kind == want && choice.Kind != want && Outer(rules, want);

    // ------------------------------------------------------------------------------------------------ camadas (#361)

    /// <summary>#361: as camadas valem? O bloco <c>layers</c> e o tipo do frio (<c>moments.cold</c>) de cima (<c>outer</c>). Sem isso, uma peça por vez.</summary>
    public static bool Layered(ClothesRules rules) => rules.Layers is not null && rules.Moments.Cold is { } cold && Outer(rules, cold);

    /// <summary>#361: quem decide o agasalho sozinho: quem ninguém conduz e o corpo do jogador no livre-arbítrio sem ordem (o jogador o põe e tira pelo uso do guarda-roupa).</summary>
    private static bool OwnChoice(WorldState world, Npc npc) => npc.ControllerId is null || CriticalNeeds.FreeBody(world, npc);

    /// <summary>#361: a pessoa quer a peça de cima em <paramref name="at"/>? Acordada e fora do pijama, com a sensação do tempo (+ <c>indoorC</c> dentro de casa) abaixo de <c>coldBelowC</c>; quem já a
    /// veste só a tira acima de <c>coldBelowC + coldMarginC</c>.</summary>
    private static bool WantsOver(WorldState world, Npc npc, ClothesRules rules, WardrobeState state, CellCoord at, bool inside, bool leaving = false)
    {
        if (!leaving && npc.CurrentAction == ActionType.Sleep || state.WornGarment?.Kind == rules.Moments.Sleep) return false; // #375: na porta a pessoa já se levantou (a ação ainda diz Sleep no passo em que sai da cama)
        if (Apparent(world, at) is not { } feel) return false;
        return feel + (inside ? rules.Moments.IndoorC : 0) < rules.Moments.ColdBelowC + (state.Over is not null ? rules.Moments.ColdMarginC : 0);
    }

    /// <summary>#361: veste por cima a peça do tipo do frio (a guardada mais limpa; sem nenhuma, a do cesto, suja, como o #359). <paramref name="damp"/>: saindo para o frio, sem outra, a que ainda seca no
    /// varal (úmida da chuva ou da lavagem) vai no corpo e acaba de secar nele, como a suja do cesto. Nada sem peça.</summary>
    private static WardrobeState PutOver(WorldState world, Npc npc, ClothesRules rules, WardrobeState state, long nowMs, bool damp = false)
    {
        if (state.Over is not null) return state;
        int age = npc.AgeYears(world.CurrentDate);
        var coat = Pick(rules, state, rules.Moments.Cold!, nowMs, age);
        if (coat is null && damp)
            foreach (var g in state.Items)
                if (g.Kind == rules.Moments.Cold && g.Place == GarmentPlace.Drying && Usable(rules, g, age) && (coat is null || g.ReadyMs < coat.ReadyMs)) coat = g;
        if (coat is null) return state;
        var items = state.Items.ToList();
        int at = items.FindIndex(x => x.Id == coat.Id);
        items[at] = coat with { Place = GarmentPlace.Worn, ReadyMs = 0 };
        return state with { Items = items, Over = coat.Id, OverSinceMs = nowMs };
    }

    /// <summary>#361: tira a peça de cima: pendurada na porta (o guarda-roupa), no cesto se já passou de <c>hamperAt</c>, ou, molhada da chuva, no varal.</summary>
    private static WardrobeState TakeOver(ClothesRules rules, WardrobeState state, long nowMs, bool wet = false)
    {
        if (state.OverGarment is not { } coat) return state with { Over = null, OverSinceMs = 0 };
        double dirt = Dirt(rules, state, coat, nowMs);
        long wornMs = coat.WornMs + (state.OverSinceMs >= 0 ? Math.Max(0, nowMs - state.OverSinceMs) : 0);
        var items = state.Items.ToList();
        int at = items.FindIndex(x => x.Id == coat.Id);
        items[at] = wet && dirt < rules.HamperAt ? coat with { WornMs = wornMs, Place = GarmentPlace.Drying, ReadyMs = nowMs + (long)(rules.Laundry.DryHours * WorldMillis.PerHour) }
            : coat with { WornMs = wornMs, Place = dirt >= rules.HamperAt ? GarmentPlace.Hamper : GarmentPlace.Closet };
        return state with { Items = items, Over = null, OverSinceMs = 0 };
    }

    /// <summary>#361: em casa, o agasalho segue o frio de dentro (a sensação + <c>indoorC</c>): veste se a casa está fria, pendura na porta se está amena. Só quem decide sozinho; fora de casa nada muda (o agasalho
    /// fica no corpo: não há onde pendurá-lo, nem como buscá-lo).</summary>
    public static void AtHome(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || !Layered(rules) || npc.Wardrobe is not { } state || !OwnChoice(world, npc) || !CriticalNeeds.AtHomeNow(world, npc)) return;
        bool want = WantsOver(world, npc, rules, state, WeatherNow.FeltCell(world, npc), inside: true);
        if (want == (state.Over is not null)) return;
        if (!want && npc.CurrentAction is ActionType.Travel or ActionType.Work) return; // #357: de saída (o turno, o caminho), o agasalho que a porta pôs (Door) fica: antes a casa amena o tirava no último passo e a pessoa ia ao posto na rua sem ele
        if (!want && LeavesSoonIntoCold(world, npc, rules, state, nowMs)) return; // #376: a espera antes do turno conta como frio previsto: ninguém pendura o casaco minutos antes de sair para o frio
        var next = want ? PutOver(world, npc, rules, state, nowMs) : TakeOver(rules, state, nowMs);
        if (!ReferenceEquals(next, state)) npc.SetWardrobe(next);
    }

    /// <summary>#361: saindo de casa pela porta: no frio da soleira agora, ou no que a curva do dia de hoje dá até <paramref name="backMs"/> (a volta do turno, da loja), a pessoa põe o agasalho por cima da roupa;
    /// sem frio, o deixa pendurado. <paramref name="offMap"/>: o destino é fechado (o empregador, a loja fora do mapa): lá o agasalho fica no cabide e não suja até a volta (<see cref="CameHome"/>).
    /// #388: <paramref name="to"/>, a célula do destino (a porta do vizinho, o posto, a loja): o frio de lá, agora e até a volta, também conta (o tempo muda de uma célula para outra do bairro).</summary>
    public static void Door(WorldState world, Npc npc, long nowMs, long backMs = -1, bool offMap = false, CellCoord? to = null)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null) return;
        bool mine = OwnChoice(world, npc) && CriticalNeeds.AtHomeNow(world, npc) && HomeLife.HomeOf(world, npc) is { } house && Players.PlayerGround.DoorOf(house) is not null;
        if (mine) OutOfIndoors(world, npc, rules, nowMs); // #375: de pijama (o tipo indoors), troca pela roupa da saída antes de abrir a porta
        if (!Layered(rules) || npc.Wardrobe is not { } state) return;
        if (mine && HomeLife.HomeOf(world, npc) is { } home && Players.PlayerGround.DoorOf(home) is { } door)
        {
            var post = CareerWork.OnSiteShiftMs(world, npc, nowMs);
            if (backMs < 0) backMs = post?.End ?? nowMs + (long)(rules.Layers!.LookAheadHours * WorldMillis.PerHour); // o posto no bairro: até o fim do turno; senão as próximas horas
            var sheltered = post is { } p && CoveredPost(world, npc) ? p : ((long, long)?)null; // #376: o posto coberto abriga indoorC no turno; o caminho e a volta são na rua
            bool want = false;
            foreach (var at in to is { } dest && dest != door.Doorstep ? new[] { door.Doorstep, dest } : new[] { door.Doorstep }) // #388: a soleira e o destino
                want = want || WantsOver(world, npc, rules, state, at, inside: false, leaving: true) || state.WornGarment?.Kind != rules.Moments.Sleep && ColdAhead(world, at, rules, nowMs, backMs, sheltered);
            if (want != (state.Over is not null)) state = want ? PutOver(world, npc, rules, state, nowMs, damp: true) : TakeOver(rules, state, nowMs);
        }

        if (offMap && state.OverGarment is { } coat && state.OverSinceMs >= 0) // pendurado no destino: o tempo até aqui fica na peça, o resto não conta
        {
            var items = state.Items.ToList();
            items[items.FindIndex(x => x.Id == coat.Id)] = coat with { WornMs = coat.WornMs + Math.Max(0, nowMs - state.OverSinceMs) };
            state = state with { Items = items, OverSinceMs = -1 };
        }

        if (!ReferenceEquals(state, npc.Wardrobe)) npc.SetWardrobe(state);
    }

    /// <summary>#361: a sensação na soleira fica abaixo de <c>coldBelowC</c> em alguma hora de agora até <paramref name="untilMs"/>, pela curva do dia do tempo de hoje (a mesma previsão da lavagem)?
    /// #376: <paramref name="sheltered"/>, o turno no posto coberto (o prédio do empregador): nas horas dele a sensação ganha <c>indoorC</c>; o caminho e a volta (a hora do fim) seguem na rua.</summary>
    private static bool ColdAhead(WorldState world, CellCoord at, ClothesRules rules, long nowMs, long untilMs, (long Start, long End)? sheltered = null)
    {
        if (untilMs <= nowMs || world.Weather is null || WeatherNow.RowAt(world, at) is not { } row) return false;
        int perDay = world.Calendar.HoursPerDay;
        long hourNow = world.CurrentDate.TotalHours;
        double tempNow = WeatherNow.TemperatureAt(world, at, hourNow), range = (row.MaxCenti - row.MinCenti) / 200.0;
        double shapeNow = WeatherNow.DiurnalShape((int)(hourNow % perDay), perDay);
        long hours = Math.Min(perDay, (untilMs - nowMs) / WorldMillis.PerHour);
        for (long h = 1; h <= hours; h++)
        {
            long ms = nowMs + h * WorldMillis.PerHour;
            double shelter = sheltered is { } s && ms >= s.Start && ms < s.End && h < hours ? rules.Moments.IndoorC : 0; // a última hora é a da volta, na rua
            if (WeatherNow.ApparentC(tempNow + (WeatherNow.DiurnalShape((int)((hourNow + h) % perDay), perDay) - shapeNow) * range, row) + shelter < rules.Moments.ColdBelowC) return true;
        }

        return false;
    }

    /// <summary>#376: o posto do cargo no bairro é coberto? O mesmo critério que põe o corpo no posto (<see cref="Cities.WorkStands"/>): no prédio que não é lavoura o posto é o piso do térreo (lá dentro);
    /// na lavoura (o tipo de lugar da fazenda) e sem prédio, o posto é o chão em volta, ao ar livre.</summary>
    private static bool CoveredPost(WorldState world, Npc npc) =>
        world.Careers?.JobOf(npc.Id.Value) is { } job && world.FindWorkplace(new WorkplaceId(job.Employer)) is { Building: not null } place && !Cities.WorkStands.IsField(place);

    /// <summary>#376: quem sai para o turno dentro de <c>shiftLeadMin</c> (a roupa do cargo já vestida, esperando a hora) e vai ter frio na soleira agora ou até a volta (o posto no bairro: até o fim do turno, ao
    /// ar livre; o coberto abriga) não pendura o agasalho que já veste.</summary>
    private static bool LeavesSoonIntoCold(WorldState world, Npc npc, ClothesRules rules, WardrobeState state, long nowMs)
    {
        if (state.Over is null || HomePlan.NextCommitment(world, npc, nowMs) is not { } next || next.Leave - nowMs > rules.Moments.ShiftLeadMin * MinuteMs) return false;
        if (HomeLife.HomeOf(world, npc) is not { } home || Players.PlayerGround.DoorOf(home) is not { } door) return false;
        var post = CareerWork.OnSiteShiftMs(world, npc, next.Start);
        long back = post?.End ?? next.Start + (long)(rules.Layers!.LookAheadHours * WorldMillis.PerHour);
        return WantsOver(world, npc, rules, state, door.Doorstep, inside: false) || ColdAhead(world, door.Doorstep, rules, nowMs, back, post is { } p && CoveredPost(world, npc) ? p : null);
    }

    /// <summary>#375: quem está de pijama (o tipo <c>indoors</c>) e sai pela porta troca, na hora (a troca rápida, como a pressa do turno), pela roupa do motivo da saída: a do turno perto dele; senão a de sair (sem
    /// ela no dado, a de casa). O motivo que pediria o pijama (a hora de deitar, a madrugada) não vale na porta. Sem peça limpa, a do cesto (a menos usada), como o agasalho do #359; sem nenhuma, a do varal, úmida (#353); sem nenhuma, sai como está.</summary>
    private static void OutOfIndoors(WorldState world, Npc npc, ClothesRules rules, long nowMs)
    {
        if (npc.Wardrobe is not { WornGarment: { } worn } state || rules.Find(worn.Kind) is not { Indoors: true }) return;
        CellCoord? at = HomeLife.HomeOf(world, npc) is { } home && Players.PlayerGround.DoorOf(home) is { } d ? d.Doorstep : null;
        string want = Wanted(world, npc, rules, nowMs, at); // da cama (a ação ainda é Sleep) pede o pijama: a porta vale como acordado
        if (want == rules.Moments.Home || rules.Find(want) is not { Indoors: false })
            want = HomePlan.NextCommitment(world, npc, nowMs) is { } next && next.Leave - nowMs <= rules.Moments.ShiftLeadMin * MinuteMs ? WorkKind(world, npc, rules)
                : rules.Moments.Out ?? rules.Moments.Home; // passar pela porta já é sair: a de casa só sem a de sair no dado
        int age = npc.AgeYears(world.CurrentDate);
        if ((Choice(rules, state, want, nowMs, age) ?? FromHamper(rules, state, want, age)) is null)
        {
            if (FromLine(rules, state, want, age) is not { } damp) return;
            var items = state.Items.ToList();
            items[items.FindIndex(x => x.Id == damp.Id)] = damp with { ReadyMs = nowMs }; // #353: a roupa toda no varal: a mais perto de secar vai úmida no corpo, como o agasalho (#361)
            npc.SetWardrobe(state with { Items = items });
            want = damp.Kind;
        }
        Dress(world, npc, rules, nowMs, want, hamperToo: true); // sem nada limpo, a do cesto (a menos usada): ninguém vai à rua de pijama por falta de roupa lavada
    }

    /// <summary>#353: sem peça limpa nem no cesto (a roupa toda lavada de uma vez e ainda no varal), a do varal mais perto de secar do tipo pedido, senão dos substitutos do dado que saem de casa
    /// (nunca o pijama); nula sem nenhuma.</summary>
    private static Garment? FromLine(ClothesRules rules, WardrobeState state, string want, int age)
    {
        IEnumerable<string> kinds = rules.Fallback is { } fb && fb.TryGetValue(want, out var others) ? others.Prepend(want) : [want];
        foreach (var kind in kinds)
        {
            if (rules.Find(kind) is not { Indoors: false }) continue;
            Garment? best = null;
            foreach (var g in state.Items)
                if (g.Kind == kind && g.Place == GarmentPlace.Drying && Usable(rules, g, age) && (best is null || g.ReadyMs < best.ReadyMs)) best = g;
            if (best is not null) return best;
        }
        return null;
    }

    /// <summary>#361: o uso do guarda-roupa que põe ou tira o agasalho (<c>overUse</c>): o comando do jogador, as mesmas peças e regras (a do cesto, suja, se não há outra).</summary>
    private static void ToggleOver(WorldState world, Npc npc, ClothesRules rules, long nowMs)
    {
        if (npc.Wardrobe is not { } state) return;
        npc.SetWardrobe(state.Over is not null ? TakeOver(rules, state, nowMs) : PutOver(world, npc, rules, state, nowMs));
    }

    // ------------------------------------------------------------------------------------------------ partida

    /// <summary>Dá à pessoa o guarda-roupa de partida (o <c>keep</c> de cada tipo, conservação e uso sorteados pelo RNG do mundo; parte já no cesto) e a veste com a roupa de casa (ou o pijama, dormindo). Idempotente.</summary>
    public static void Seed(WorldState world, Npc npc)
    {
        if (npc.Wardrobe is not null || Rules(world) is not { } rules) return;
        long now = world.CurrentDate.TotalMilliseconds;
        int age = npc.AgeYears(world.CurrentDate);
        double lo = rules.StartCondition is { Count: 2 } sc ? sc[0] : 100, hi = rules.StartCondition is { Count: 2 } sc2 ? sc2[1] : 100;
        var items = new List<Garment>();
        int id = 0;
        foreach (var kind in rules.Kinds)
        {
            if (kind.Issued) continue; // o uniforme vem do empregador
            for (int i = 0; i < kind.Keep; i++)
            {
                var rng = world.Rng.OneShot($"clothes-{npc.Id.Value}-{kind.Id}-{i}");
                double condition = Math.Round(lo + (hi - lo) * rng.NextDouble(), 1);
                bool dirty = rng.NextDouble() < 0.25; // a casa começa com roupa no cesto, não toda lavada no mesmo dia
                long wornMs = (long)((dirty ? 1.0 : rng.NextDouble() * rules.HamperAt) * kind.CleanHours * WorldMillis.PerHour);
                items.Add(new Garment(id++, kind.Id, condition, wornMs, dirty ? GarmentPlace.Hamper : GarmentPlace.Closet, BoughtAgeYears: age));
            }
        }

        var state = new WardrobeState(items, -1, -1, id);
        string want = npc.CurrentAction == ActionType.Sleep ? rules.Moments.Sleep : rules.Moments.Home;
        if (Choice(rules, state, want, now, age) is { } first) state = PutOn(state, first, now);
        npc.SetWardrobe(state);
        if (rules.Fashion is { } fashion && world.CurrentDate.TotalMilliseconds > 0) // #1534: quem nasce ou chega depois; na partida do mundo, Fashion.DressAll, com os empregos já dados
            foreach (var g in items)
                if (Fashion.Given(world, npc, fashion, rules.Find(g.Kind)!, g.Id) is { } parts)
                    npc.SetWardrobe(npc.Wardrobe! with { Items = [.. npc.Wardrobe!.Items.Select(x => x.Id == g.Id ? x with { Parts = parts } : x)] });
    }

    private static WardrobeState PutOn(WardrobeState state, Garment g, long nowMs)
    {
        var items = state.Items.ToList();
        int at = items.FindIndex(x => x.Id == g.Id);
        items[at] = g with { Place = GarmentPlace.Worn, ReadyMs = 0 };
        return state with { Items = items, Worn = g.Id, WornSinceMs = nowMs, Fresh = false, Wet = false };
    }

    // ------------------------------------------------------------------------------------------------ trocar de roupa (o uso do guarda-roupa)

    /// <summary>A peça da casa com o uso de trocar de roupa (o guarda-roupa), no lugar; -1 se a casa não tem.</summary>
    private static int DressPiece(WorldState world, ClothesRules rules, LivingWorld.Domain.Cities.Buildings.Building home)
    {
        if (world.ObjectCatalog is not { } catalog) return -1;
        var pieces = HomeFurniture.Of(home, catalog);
        for (int i = 0; i < pieces.Count; i++)
            if (pieces[i].Spot is not null && catalog.Find(pieces[i].Id)?.Uses is { } uses && uses.Any(u => u.Id == rules.DressUse)) return i;
        return -1;
    }

    /// <summary>Em casa, com motivo para trocar de roupa e o que vestir, a pessoa vai ao guarda-roupa (o uso do dado). <paramref name="queue"/> põe no fim da fila. Devolve o nome do uso, ou nulo.</summary>
    public static string? TryDress(WorldState world, TickContext ctx, Npc npc, long nowMs, bool queue = false, bool forBed = false)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null || HomeLife.HomeOf(world, npc) is not { } home || !CriticalNeeds.AtHomeNow(world, npc) || CareerWork.IsAway(world, npc)) return null;
        if (!NeedsChange(world, npc, nowMs, forBed)) return null; // forBed: a pessoa vai deitar agora (o banho não veio): o pijama vem, sem esperar o banho
        int piece = DressPiece(world, rules, home);
        if (piece < 0) return null;
        if (npc.Wardrobe.Chosen is not null) npc.SetWardrobe(npc.Wardrobe with { Chosen = null }); // #1534: a escolha de uma troca que o jogador largou no meio não vale para esta
        var started = queue ? ObjectUsage.Enqueue(world, ctx, npc, home.Id.Value, piece, rules.DressUse) : ObjectUsage.Begin(world, ctx, npc, home.Id.Value, piece, rules.DressUse);
        if (!started.IsSuccess) return null;
        if (!queue && npc.BodyTask is { Action: ObjectUsage.Action } task) npc.SetBodyTask(task with { Auto = true }); // por vontade dela: a campainha, a conversa e o comando do jogador a interrompem (ela tenta de novo depois)
        return world.ObjectCatalog!.Find(HomeFurniture.Of(home, world.ObjectCatalog).ElementAt(piece).Id)?.Uses?.FirstOrDefault(u => u.Id == rules.DressUse)?.Name ?? rules.DressUse;
    }

    /// <summary>#1534: o jogador escolhe a roupa do guarda-roupa: o corpo vai ao móvel trocar-se (o mesmo uso de sempre). Nulo se foi; senão, o motivo.</summary>
    internal static string? Wear(WorldState world, TickContext ctx, Npc npc, int garment)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } w || w.Items.FirstOrDefault(g => g.Id == garment) is not { Place: GarmentPlace.Closet }) return "essa roupa não está no guarda-roupa";
        if (HomeLife.HomeOf(world, npc) is not { } home || DressPiece(world, rules, home) is not (>= 0 and var piece)) return "a casa não tem guarda-roupa";
        npc.SetWardrobe(w with { Chosen = garment });
        if (ObjectUsage.Begin(world, ctx, npc, home.Id.Value, piece, rules.DressUse) is not { IsSuccess: false } no) return null;
        npc.SetWardrobe(w);
        return no.Error;
    }

    internal static double DirtOf(ClothesRules rules, WardrobeState state, Garment g, long nowMs) => Dirt(rules, state, g, nowMs);

    /// <summary>O fim natural de um uso (<c>ObjectUsage</c>): trocar de roupa veste a peça do motivo de agora; lavar leva o cesto ao varal; depois do banho (<c>freshAfter</c>) a pessoa quer uma peça limpa e a troca entra
    /// na frente da fila de quem decide sozinho.</summary>
    public static void OnUseDone(WorldState world, TickContext ctx, Npc npc, string useId, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null) return;
        if (useId == rules.DressUse) { Dress(world, npc, rules, nowMs); WashOuterNext(world, npc, rules, nowMs); return; }
        if (Layered(rules) && rules.OverUse is { } layerUse && useId == layerUse) { ToggleOver(world, npc, rules, nowMs); return; } // #361: pôr ou tirar o agasalho (o comando do jogador)
        if (rules.Laundry.Loads.TryGetValue(useId, out int load)) { Wash(world, npc, rules, load, nowMs); return; }
        if (rules.Moments.FreshAfter is { } after && after.Contains(useId))
        {
            npc.SetWardrobe(npc.Wardrobe with { Fresh = true, Chosen = null });
            if ((npc.ControllerId is null || CriticalNeeds.FreeBody(world, npc)) && HomeLife.HomeOf(world, npc) is { } home && DressPiece(world, rules, home) is var piece and >= 0
                && npc.UseQueue is not { Count: >= Npc.MaxUseQueue } && ObjectUsage.Resolve(world, home.Id.Value, piece, rules.DressUse).IsSuccess)
                npc.SetUseQueue([new QueuedUse(home.Id.Value, piece, rules.DressUse), .. npc.UseQueue ?? []]); // saiu do banho: veste-se antes do que vinha na fila (a cama, o turno)
        }
    }

    /// <summary>#359: quem acabou de vestir um tipo de <c>outerOnDress</c> (o pijama, indo deitar) com a própria peça de cima suja de vez (<c>outerWashAt</c>) no cesto põe a lavagem na frente da fila, se ela
    /// seca antes de a pessoa precisar do agasalho (a noite inteira dormindo) ou se já está imundo (<c>outerWashAnywayAt</c>): lava antes de deitar, sem esperar o cesto encher. As mesmas regras para o corpo do jogador livre.
    /// #389: também pela peça de que alguém da casa precisa e está no cesto (<see cref="Needed"/>: o único agasalho com frio previsto, a roupa do turno sem outra limpa), se seca antes: a noite é a janela.</summary>
    internal static void WashOuterNext(WorldState world, Npc npc, ClothesRules rules, long nowMs)
    {
        if (rules.Laundry.OuterOnDress is not { } kinds || npc.Wardrobe is not { WornGarment: { } worn } w || !kinds.Contains(worn.Kind)) return;
        if (npc.ControllerId is not null && !CriticalNeeds.FreeBody(world, npc) || npc.UseQueue is { Count: >= Npc.MaxUseQueue }) return;
        double dirt = 0;
        foreach (var g in w.Items)
            if (g.Place == GarmentPlace.Hamper && Outer(rules, g.Kind)) dirt = Math.Max(dirt, Dirt(rules, w, g, nowMs));
        bool due = dirt >= rules.OuterWashAt && (dirt >= rules.OuterWashAnywayAt || !ColdUntil(world, npc, npc, rules, nowMs, ReadyAt(world, npc, rules, nowMs))); // não seca antes de ela precisar (a chuva da noite): espera outra janela, até ficar imundo
        if (!due && (Needed(world, npc, nowMs) == 0 || Exhausted(world, npc, nowMs))) return; // #389: ou a peça de que alguém da casa precisa, secando a tempo (exausto, deita: lava de manhã)
        if (!due && CriticalNeeds.RulesOf(world) is { SleepFirst: not null } && Rhythm.WakeTargetMs(world, npc, nowMs) is var wake && wake > nowMs && Needed(world, npc, nowMs, wake) >= Needed(world, npc, nowMs))
            return; // #396: a hora da cama não é de lavar o que, lavado ao acordar, ainda seca a tempo: deita, e a lavagem fica para a manhã (a peça do turno de cedo, o frio da manhã, essa não espera)
        if (HomeLife.HomeOf(world, npc) is not { } home || world.ObjectCatalog is not { } catalog || HomePlan.MealAtHand(world, npc, nowMs)) return; // #505: a regra da #316 também aqui: com a refeição da casa para começar, a lavagem espera
        if (HomePlan.LaundryPiece(world, npc, home, catalog, HomeFurniture.Of(home, catalog)) is not { } wash || !ObjectUsage.Resolve(world, home.Id.Value, wash.Piece, wash.Use).IsSuccess) return;
        npc.SetUseQueue([new QueuedUse(home.Id.Value, wash.Piece, wash.Use), .. npc.UseQueue ?? []]); // lava o agasalho antes da cama: seca enquanto dorme
    }

    /// <summary>#389: o sono no nível crítico do dado (<c>CriticalNeeds.below.sleep</c>): quem está exausto deita, não põe roupa para lavar antes.</summary>
    private static bool Exhausted(WorldState world, Npc npc, long nowMs) =>
        CriticalNeeds.RulesOf(world)?.Below.GetValueOrDefault("sleep") is > 0 and var line && (HomeLife.Value(world, npc, "sleep", nowMs) ?? 100) <= line;

    /// <summary>Veste a peça do motivo de agora: a que estava no corpo volta ao guarda-roupa (ou ao cesto, se já passou de <c>hamperAt</c>, ou depois do banho); a criança deixa o que não serve mais; o empregador dá o uniforme a quem não tem.</summary>
    public static void Dress(WorldState world, Npc npc, ClothesRules rules, long nowMs, string? wanted = null, bool hamperToo = false)
    {
        if (npc.Wardrobe is not { } state) return;
        int age = npc.AgeYears(world.CurrentDate);
        string want = wanted ?? Wanted(world, npc, rules, nowMs);
        state = Issue(world, npc, rules, state, want, nowMs);
        var items = state.Items.ToList();
        // a criança cresceu: o que não serve sai do guarda-roupa (menos o que está no corpo, que sai na troca)
        int outgrown = items.RemoveAll(g => g.Id != state.Worn && !Fits(rules, g, age) && g.Place != GarmentPlace.Worn);
        if (outgrown > 0) Say(world, npc, rules, nowMs, "outgrown", npc.GivenName, null);
        var picked = wanted is null && state.Chosen is { } asked ? items.Find(g => g.Id == asked && g.Place == GarmentPlace.Closet) : null; // #1534: a roupa que o jogador escolheu
        state = state with { Items = items, Chosen = null };
        if ((picked ?? Choice(rules, state, want, nowMs, age, Hot(world, npc, rules)) ?? (hamperToo ? FromHamper(rules, state, want, age) : null)) is not { } choice || KeepsOuter(rules, state, state.WornGarment, want, choice)) { npc.SetWardrobe(state with { Fresh = false }); return; } // nada para vestir (ou o único agasalho no frio): fica com o que tem
        if (state.WornGarment is { } worn)
        {
            double dirt = Dirt(rules, state, worn, nowMs);
            long wornMs = worn.WornMs + Math.Max(0, nowMs - state.WornSinceMs);
            int at = items.FindIndex(g => g.Id == worn.Id);
            bool shower = state.Fresh && dirt > 0.25 && !Outer(rules, worn.Kind); // #359: o agasalho (a peça de cima) não vai ao cesto a cada banho, só pela própria sujeira
            items[at] = state.Wet && dirt < rules.HamperAt ? worn with { WornMs = wornMs, Place = GarmentPlace.Drying, ReadyMs = nowMs + (long)(rules.Laundry.DryHours * WorldMillis.PerHour) } // molhada da chuva: vai secar
                : worn with { WornMs = wornMs, Place = dirt >= rules.HamperAt || shower ? GarmentPlace.Hamper : GarmentPlace.Closet };
            if (!Fits(rules, worn, age)) items.RemoveAt(at);
        }

        state = PutOn(state with { Items = items, Worn = -1, WornSinceMs = -1 }, choice, nowMs);
        if (state.Over is not null && choice.Kind == rules.Moments.Sleep) state = TakeOver(rules, state, nowMs); // #361: de pijama, o agasalho fica pendurado
        npc.SetWardrobe(state);
        Sweat(world, npc, nowMs);
    }

    /// <summary>O uniforme (tipo <c>issued</c>) do cargo que a pessoa ainda não tem: o empregador o dá (o <c>keep</c> do tipo), sem passar pela loja.</summary>
    private static WardrobeState Issue(WorldState world, Npc npc, ClothesRules rules, WardrobeState state, string want, long nowMs)
    {
        if (rules.Find(want) is not { Issued: true, Keep: > 0 } kind || world.Careers?.JobOf(npc.Id.Value) is null) return state;
        var items = state.Items.ToList();
        if (rules.Fashion is { } fashion) items.RemoveAll(g => g.Kind == want && g.Id != state.Worn && Fashion.OldUniform(world, npc, fashion, g)); // #1534: mudou de ofício, devolve o uniforme do outro
        if (items.Any(g => g.Kind == want)) return state;
        int id = state.NextId, age = npc.AgeYears(world.CurrentDate);
        for (int i = 0; i < kind.Keep; i++) items.Add(new Garment(id++, kind.Id, 100, 0, GarmentPlace.Closet, BoughtMs: nowMs, BoughtAgeYears: age, Parts: Fashion.Given(world, npc, rules.Fashion, kind, id)));
        Say(world, npc, rules, nowMs, "issued", npc.GivenName, kind.Name);
        return state with { Items = items, NextId = id };
    }

    /// <summary>Chegou em casa (do turno, da loja, do remédio) debaixo de chuva: a roupa do corpo está molhada, a pessoa quer trocar e a peça tirada vai secar.
    /// #361: com o agasalho por cima, a chuva molha ele primeiro: vai secar e a roupa de baixo fica seca; o agasalho pendurado no destino volta a contar o tempo; dentro de casa amena, fica na porta.</summary>
    public static void CameHome(WorldState world, Npc npc)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        bool rain = WeatherNow.RowAt(world, npc.CurrentLocation) is { Kind: Precipitation.Rain } && !(DailyCar.Drives(world, npc) && !LivingWorld.Simulation.Objects.Vehicles.IsOpen(world, npc)); // #296: quem veio de carro chega seco; #1426: de moto ou bicicleta, não
        if (state.Over is not null)
        {
            if (state.OverSinceMs < 0) state = state with { OverSinceMs = nowMs }; // o agasalho pendurado no trabalho volta ao corpo para o caminho
            npc.SetWardrobe(rain ? TakeOver(rules, state, nowMs, wet: true) : state);
            AtHome(world, npc, nowMs);
            return;
        }

        if (state.WornGarment is null || !rain) return;
        npc.SetWardrobe(state with { Wet = true, Fresh = true });
    }

    /// <summary>A partida para o turno com a roupa errada (a antecipação ocupou o tempo todo): a pessoa se troca às pressas antes de sair, sem o tempo do uso. Conta no livro como pressa.</summary>
    public static void Hurry(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state || !CriticalNeeds.AtHomeNow(world, npc)) return;
        string work = WorkKind(world, npc, rules);
        if (state.WornGarment is { } worn && (worn.Kind == work || rules.Fallback?.GetValueOrDefault(work)?.Contains(worn.Kind) == true && Pick(rules, state, work, nowMs, npc.AgeYears(world.CurrentDate)) is null)) return;
        if (Choice(rules, state, work, nowMs, npc.AgeYears(world.CurrentDate)) is null) return;
        var before = state.Worn;
        Dress(world, npc, rules, nowMs, work);
        if (npc.Wardrobe!.Worn != before) Say(world, npc, rules, nowMs, "hurried", npc.GivenName, null);
    }

    /// <summary>#416 (AD-327): ao deitar para dormir de verdade (o sono abaixo de <c>bed.neverAbove</c> do ritmo, a mesma linha que separa a cama do cochilo), quem ainda está de roupa do dia veste o pijama limpo
    /// do guarda-roupa ali, como quem se troca às pressas para sair (<see cref="Hurry"/>); o cochilo (acima da linha) fica com a roupa. Jogador e NPC pelo mesmo caminho.</summary>
    public static void LieDown(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state || Rhythm.Rules(world) is not { } rhythm || !CriticalNeeds.AtHomeNow(world, npc)) return;
        if ((HomeLife.Value(world, npc, "sleep", nowMs) ?? 100) >= rhythm.Bed.NeverAbove || state.WornGarment?.Kind == rules.Moments.Sleep) return;
        int age = npc.AgeYears(world.CurrentDate);
        if ((Choice(rules, state, rules.Moments.Sleep, nowMs, age) ?? FromHamper(rules, state, rules.Moments.Sleep, age)) is null) return; // #384: o pijama que ainda se veste também sai do cesto
        Dress(world, npc, rules, nowMs, rules.Moments.Sleep, hamperToo: true);
    }

    // ------------------------------------------------------------------------------------------------ lavar e secar

    /// <summary>#316: o varal da casa da pessoa para o cliente: as peças de todos os moradores que ainda secam agora (lavadas ou molhadas da chuva), pela ordem do dono
    /// e da peça; a que já secou conta como guardada (<see cref="Available"/>) e sai do varal. Nulo sem o catálogo de roupa ou sem nada secando.</summary>
    public static IReadOnlyList<DryingView>? Clothesline(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return null;
        List<DryingView>? line = null;
        foreach (var member in household.Members.OrderBy(m => m.Value))
            if (world.FindNpc(member) is { IsAlive: true, Wardrobe: { } w })
                foreach (var g in w.Items)
                    if (g.Place == GarmentPlace.Drying && g.ReadyMs > nowMs && rules.Find(g.Kind) is var kind)
                        (line ??= []).Add(new DryingView(member.Value, g.Kind, kind?.Name ?? g.Kind, kind?.Color, g.ReadyMs));
        return line;
    }

    /// <summary>Quantas peças estão no cesto da casa da pessoa (todos os moradores).</summary>
    public static int HamperCount(WorldState world, Npc npc)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return 0;
        int n = 0;
        foreach (var member in household.Members)
            if (world.FindNpc(member) is { IsAlive: true, Wardrobe: { } w })
                foreach (var g in w.Items)
                    if (g.Place == GarmentPlace.Hamper) n++;
        return n;
    }

    /// <summary>Lava até <paramref name="load"/> peças do cesto da casa (de todos os moradores, pela ordem do id): cada uma perde conservação; a gasta se desfaz, as outras vão ao varal e voltam ao guarda-roupa secas.
    /// #359: o agasalho sujo de vez (<c>outerWashAt</c>) entra primeiro (é por ele que a pessoa foi lavar); o último agasalho do dono fica de fora se o dono vai sentir frio acordado antes de secar, a menos que esteja
    /// imundo (<c>outerWashAnywayAt</c>).</summary>
    private static void Wash(WorldState world, Npc npc, ClothesRules rules, int load, long nowMs)
    {
        if (npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return;
        long ready = ReadyAt(world, npc, rules, nowMs);
        var rng = world.Rng.OneShot($"wash-{npc.Id.Value}-{nowMs}");
        int washed = 0;
        for (int pass = rules.Kinds.Any(k => k.Outer) || rules.Laundry.NeedAheadHours > 0 ? 0 : 1; pass < 2; pass++) // 0: só o agasalho sujo de vez e a peça necessária (#389); 1: o resto do cesto
            foreach (var member in household.Members.OrderBy(m => m.Value))
            {
                if (washed >= load || world.FindNpc(member) is not { IsAlive: true, Wardrobe: { } w } owner) continue;
                var items = w.Items.ToList();
                bool changed = false;
                int age = owner.AgeYears(world.CurrentDate);
                bool? cold = null, bed = null; // #359: o frio do dono acordado até secar, lido só se houver o último agasalho dele no cesto; #384: a cama do dono antes de secar, só com o último pijama no cesto
                var need = pass == 0 && w.Items.Any(g => g.Place == GarmentPlace.Hamper) ? NeededOf(world, npc, owner, rules, w, nowMs, ready) : (Coat: -1, Work: null);
                for (int i = 0; i < items.Count && washed < load; i++)
                {
                    if (items[i].Place != GarmentPlace.Hamper) continue;
                    bool outer = Outer(rules, items[i].Kind);
                    double dirt = outer ? Dirt(rules, w, items[i], nowMs) : 0;
                    if (pass == 0 && dirt < rules.OuterWashAt && items[i].Id != need.Coat && items[i].Kind != need.Work) continue;
                    if (outer && dirt < rules.OuterWashAnywayAt && LastOne(rules, w, items[i], nowMs, age) && (cold ??= ColdUntil(world, npc, owner, rules, nowMs, ready)))
                        continue; // o último agasalho do dono fica de fora se ele vai precisar antes de secar: lava num dia ameno (ou seca enquanto ele dorme); imundo (outerWashAnywayAt), lava assim mesmo
                    if (!outer && items[i].Kind == rules.Moments.Sleep && rules.Find(items[i].Kind) is { RewearUpTo: > 0 and var upTo } && Dirt(rules, w, items[i], nowMs) < upTo && LastOne(rules, w, items[i], nowMs, age)
                        && (bed ??= BedBefore(world, owner, rules, nowMs, ready)))
                        continue; // #384: o último pijama do dono que ainda se veste fica de fora se ele deita antes de secar (a lavagem do fim da tarde): lava de manhã
                    washed++;
                    changed = true;
                    double condition = Math.Round(items[i].Condition - rules.Laundry.WearPerWash * (0.75 + 0.5 * rng.NextDouble()), 1);
                    if (condition < rules.WornOutBelow)
                    {
                        Say(world, owner, rules, nowMs, "wornOut", owner.GivenName, rules.Find(items[i].Kind)?.Name ?? items[i].Kind);
                        items.RemoveAt(i--);
                        continue;
                    }

                    items[i] = items[i] with { Condition = condition, WornMs = 0, Place = GarmentPlace.Drying, ReadyMs = ready };
                }

                if (changed) owner.SetWardrobe(w with { Items = items });
            }

        if (washed > 0) Say(world, npc, rules, nowMs, "washed", npc.GivenName, washed.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>Quando a roupa lavada agora por <paramref name="npc"/> fica seca: <c>dryHours</c> (× <c>rainFactor</c> se chove).</summary>
    internal static long ReadyAt(WorldState world, Npc npc, ClothesRules rules, long nowMs)
    {
        bool rain = WeatherNow.RowAt(world, npc.CurrentLocation) is { Kind: Precipitation.Rain };
        return nowMs + (long)(rules.Laundry.DryHours * (rain ? rules.Laundry.RainFactor : 1) * WorldMillis.PerHour);
    }

    /// <summary>#359: quantos agasalhos sujos de vez (<c>outerWashAt</c>) estão no cesto da casa com a lavagem cabendo agora: o dono não vai sentir frio acordado antes de secar (a mesma previsão da lavagem).
    /// A cláusula <c>outerDue</c> do plano do dia: a pessoa lava por causa do agasalho sem esperar o cesto encher. 0 sem o catálogo de roupa ou sem peça de cima no dado.</summary>
    public static int OuterDue(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return 0;
        int n = 0;
        long ready = -1;
        foreach (var member in household.Members)
        {
            if (world.FindNpc(member) is not { IsAlive: true, Wardrobe: { } w } owner) continue;
            int due = 0;
            foreach (var g in w.Items)
                if (g.Place == GarmentPlace.Hamper && Outer(rules, g.Kind) && Dirt(rules, w, g, nowMs) >= rules.OuterWashAt) due++;
            if (due == 0) continue;
            if (ready < 0) ready = ReadyAt(world, npc, rules, nowMs);
            if (!ColdUntil(world, npc, owner, rules, nowMs, ready)) n += due; // o dono vai precisar antes de secar: espera a janela (a noite, a hora amena)
        }

        return n;
    }

    /// <summary>#389: quantas peças de que alguém da casa precisa nas próximas <c>needAheadHours</c> estão no cesto com a lavagem cabendo agora (<see cref="NeededOf"/>). A cláusula <c>needed</c> do plano do dia
    /// e a lavagem antes de deitar: quem mora só lava pela peça que falta, sem esperar o cesto encher. 0 sem o dado. <paramref name="washAtMs"/> (#396): a conta para a lavagem começando mais tarde.</summary>
    public static int Needed(WorldState world, Npc npc, long nowMs, long? washAtMs = null)
    {
        if (Rules(world) is not { Laundry.NeedAheadHours: > 0 } rules || npc.Household is not { } hid || world.FindHousehold(hid) is not { } household) return 0;
        int n = 0;
        long ready = -1;
        foreach (var member in household.Members)
        {
            if (world.FindNpc(member) is not { IsAlive: true, Wardrobe: { } w } owner || !w.Items.Any(g => g.Place == GarmentPlace.Hamper)) continue;
            if (ready < 0) ready = ReadyAt(world, npc, rules, nowMs) + Math.Max(0, (washAtMs ?? nowMs) - nowMs); // #396: lavada mais tarde (ao acordar), seca mais tarde
            var (coat, work) = NeededOf(world, npc, owner, rules, w, nowMs, ready);
            n += (coat >= 0 ? 1 : 0) + (work is null ? 0 : 1);
        }

        return n;
    }

    /// <summary>#389: o que o dono precisa e está no cesto, com a lavagem de agora secando a tempo (<paramref name="ready"/>): o último agasalho (<see cref="LastOne"/>) se ele vai sentir frio acordado nas próximas
    /// <c>needAheadHours</c> e não antes de secar; a roupa do turno que sai nesse prazo, sem outra limpa (guardada, ou a vestida que ainda volta ao armário), secando antes da janela de se vestir (<c>shiftLeadMin</c>).
    /// Quem tem outra peça que sirva não precisa: a casa com roupa sobrando não lava antes.</summary>
    private static (int Coat, string? Work) NeededOf(WorldState world, Npc npc, Npc owner, ClothesRules rules, WardrobeState w, long nowMs, long ready)
    {
        int coat = -1;
        string? work = null;
        if (rules.Laundry.NeedAheadHours <= 0) return (coat, work);
        int age = owner.AgeYears(world.CurrentDate);
        long until = nowMs + (long)(rules.Laundry.NeedAheadHours * WorldMillis.PerHour);
        foreach (var g in w.Items)
            if (g.Place == GarmentPlace.Hamper && Outer(rules, g.Kind) && Usable(rules, g, age) && LastOne(rules, w, g, nowMs, age)) { coat = g.Id; break; }
        if (coat >= 0 && (ColdUntil(world, npc, owner, rules, nowMs, ready) || !ColdUntil(world, npc, owner, rules, nowMs, until))) coat = -1; // não seca a tempo, ou não faz frio no prazo
        if (world.Careers?.JobOf(owner.Id.Value) is not null && HomePlan.NextCommitment(world, owner, nowMs) is { } next && next.Leave <= until && next.Leave - rules.Moments.ShiftLeadMin * MinuteMs >= ready)
        {
            string kind = WorkKind(world, owner, rules);
            bool spare = Pick(rules, w, kind, nowMs, age) is not null || w.WornGarment is { } cur && cur.Kind == kind && Dirt(rules, w, cur, nowMs) < rules.HamperAt;
            if (!spare && w.Items.Any(g => g.Kind == kind && g.Place == GarmentPlace.Hamper && Usable(rules, g, age))) work = kind;
        }

        return (coat, work);
    }

    /// <summary>#384: o dono estará na cama (<see cref="Asleep"/>) em alguma hora de agora até <paramref name="untilMs"/>?</summary>
    private static bool BedBefore(WorldState world, Npc owner, ClothesRules rules, long nowMs, long untilMs)
    {
        if (BedAfterShift(world, owner, nowMs, untilMs)) return true; // #416: o do turno da noite deita ao voltar, de manhã, fora do hábito da noite
        if (Rhythm.WantsBed(world, owner, nowMs)) return true; // #607: já quer a cama agora, a caminho do guarda-roupa: o vigia que voltou do turno às 6:05 achava o único pijama lavado às 6:15 e deitava de roupa de casa
        long tired = TiredMs(world, owner); // #384, #961: a folga da cama em toda hora até secar, não só na última: a caminhada da tarde cansa mais que a conta da vigília, e o vigia deitava antes do turno com os dois no varal
        for (long ms = nowMs; ms < untilMs; ms += WorldMillis.PerHour)
            if (Asleep(world, owner, rules, ms) || Rhythm.WantsBed(world, owner, ms, ms > nowMs ? tired : 0)) return true;
        return Asleep(world, owner, rules, untilMs) || Rhythm.WantsBed(world, owner, untilMs, tired);
    }

    /// <summary>A folga do sono previsto, em horas de vigília: a do dado (<c>bed.needMarginMin</c>) ou, se maior, o que a saída mais cansativa do catálogo tira (<see cref="PlanPastimes.OutingTires"/>).</summary>
    private static long TiredMs(WorldState world, Npc owner)
    {
        if (Rhythm.Rules(world) is not { Bed.NeedMarginMin: > 0 and var margin }) return 0;
        double tires = HomePlan.Of(world)?.Pastimes?.OutingTires ?? 0, perHour = owner.SleepNeed.DecayRatePerHour;
        return Math.Max(margin * MinuteMs, perHour > 0 ? (long)(tires / perHour * WorldMillis.PerHour) : 0);
    }

    /// <summary>#416 (AD-327): o dono está no turno, volta antes de <paramref name="untilMs"/> e chega com o sono (a queda de vigília até a volta) abaixo de <c>bed.neverAbove</c>: deita ao chegar (o turno da noite).</summary>
    private static bool BedAfterShift(WorldState world, Npc owner, long nowMs, long untilMs)
    {
        if (world.Careers?.JobOf(owner.Id.Value) is not { } job || Rhythm.Rules(world) is not { } r) return false;
        long back = CareerWork.BackHomeMs(world, job, nowMs);
        return back > nowMs && back < untilMs && owner.SleepNeed.ValueAtMs(back) < r.Bed.NeverAbove; // a projeção do sono acordado até a volta
    }

    /// <summary>#384: na hora de deitar, quem quer o pijama e encontra o guarda-roupa ocupado (o cônjuge se trocando) espera a vez em vez de deitar de roupa do dia, como espera o vaso (#301).
    /// #410: e quem não tem pijama no armário nem no cesto mas tem um no varal que seca dentro da folga da cama do ritmo (<c>bed.needMarginMin</c>) espera ele secar (lavado de manhã com o hábito
    /// da cama 30 minutos depois da secagem, e a pessoa com sono 15 minutos antes dela).</summary>
    public static bool WaitsToDress(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state || HomeLife.HomeOf(world, npc) is not { } home || !CriticalNeeds.AtHomeNow(world, npc)) return false;
        if (Wanted(world, npc, rules, nowMs) != rules.Moments.Sleep) return false;
        if (DriesSoon(world, npc, rules, state, nowMs)) return true;
        if (!NeedsChange(world, npc, nowMs)) return false;
        if (!world.FineTime && Rhythm.ShiftNeedsBed(world, npc, nowMs)) return false; // #1534: de hora em hora cada troca dos outros ocupa a hora: o bombeiro da noite esperava a tarde inteira e ia sem dormir
        int piece = DressPiece(world, rules, home);
        return piece >= 0 && ObjectUsage.OccupiedBy(world, home.Id.Value, piece, npc) is not null;
    }

    private static bool DriesSoon(WorldState world, Npc npc, ClothesRules rules, WardrobeState state, long nowMs)
    {
        if (state.WornGarment?.Kind == rules.Moments.Sleep || Rhythm.Rules(world) is not { Bed.NeedMarginMin: > 0 and var margin }) return false;
        int age = npc.AgeYears(world.CurrentDate);
        if (Pick(rules, state, rules.Moments.Sleep, nowMs, age) is not null) return false;
        foreach (var g in state.Items)
            if (g.Kind == rules.Moments.Sleep && g.Place == GarmentPlace.Drying && g.ReadyMs > nowMs && g.ReadyMs - nowMs <= margin * MinuteMs && Usable(rules, g, age)) return true;
        return false;
    }

    /// <summary>#359: a peça de cima <paramref name="g"/> no cesto é o último agasalho do dono? Nenhuma outra do tipo que sirva fora do cesto (guardada, vestida ou já seca no varal) e, das do cesto, a menos usada
    /// (a que ele vestiria): só ela fica de fora da lavagem, as outras lavam. #384: a mesma conta para o último pijama.</summary>
    private static bool LastOne(ClothesRules rules, WardrobeState w, Garment g, long nowMs, int age)
    {
        foreach (var o in w.Items)
        {
            if (o.Id == g.Id || o.Kind != g.Kind || !Usable(rules, o, age)) continue;
            if (o.Place == GarmentPlace.Worn || Available(o, nowMs)) return false;
            if (o.Place == GarmentPlace.Hamper && (o.WornMs < g.WornMs || o.WornMs == g.WornMs && o.Id < g.Id)) return false;
        }

        return true;
    }

    /// <summary>#359: a pessoa estará na cama em <paramref name="ms"/>? Já dormindo ou de pijama (indo deitar), até o acordar esperado; senão entre a hora em que ela costuma deitar (aprendida; antes da primeira,
    /// o costume do dado) e o acordar esperado seguinte. Sem o ritmo, nunca.</summary>
    private static bool Asleep(WorldState world, Npc npc, ClothesRules rules, long ms)
    {
        if (Rhythm.Rules(world) is not { } r) return false;
        if ((npc.CurrentAction == ActionType.Sleep || npc.Wardrobe?.WornGarment?.Kind == rules.Moments.Sleep) && ms < Rhythm.WakeTargetMs(world, npc, world.CurrentDate.TotalMilliseconds)) return true;
        long dayMs = DayMs(world);
        double bedMin = world.Careers?.RhythmOf(npc.Id.Value) is { BedKnown: true } pr ? pr.BedMin : r.Bed.Custom.Hour * 60;
        double dayMin = dayMs / (double)MinuteMs;
        bedMin = (bedMin % dayMin + dayMin) % dayMin; // #384: o hábito aprendido é circular em volta da meia-noite (negativo: antes dela); sem isso a cama de hoje às 21h caía em ontem e a previsão não a via
        for (long day = ms / dayMs - 1; day <= ms / dayMs; day++)
        {
            long bed = day * dayMs + (long)(bedMin * MinuteMs), wake = Rhythm.ExpectedWakeMs(world, npc, r, day);
            if (wake <= bed) wake = Rhythm.ExpectedWakeMs(world, npc, r, day + 1);
            if (ms >= bed && ms < wake) return true;
        }

        return false;
    }

    /// <summary>#359: o dono vai sentir frio antes de o agasalho lavado secar (<paramref name="untilMs"/>)? A sensação na soleira de casa agora e, pela previsão do dia (a curva do dia do tempo de hoje), em cada hora
    /// até lá em que ele está acordado e fora do turno (o agasalho que seca enquanto ele dorme ou trabalha não faz falta). Sem clima, nunca.</summary>
    internal static bool ColdUntil(WorldState world, Npc npc, Npc owner, ClothesRules rules, long nowMs, long untilMs)
    {
        CellCoord at = HomeLife.HomeOf(world, npc) is { } home && Players.PlayerGround.DoorOf(home) is { } d ? d.Doorstep : npc.CurrentLocation;
        if (world.Weather is null || WeatherNow.RowAt(world, at) is not { } row) return false;
        int perDay = world.Calendar.HoursPerDay;
        long hourNow = world.CurrentDate.TotalHours;
        double tempNow = WeatherNow.TemperatureAt(world, at, hourNow), range = (row.MaxCenti - row.MinCenti) / 200.0;
        double shapeNow = WeatherNow.DiurnalShape((int)(hourNow % perDay), perDay);
        long hours = Math.Max(0, (untilMs - nowMs) / WorldMillis.PerHour);
        for (long h = 0; h <= hours; h++)
        {
            long ms = nowMs + h * WorldMillis.PerHour;
            if (Asleep(world, owner, rules, ms) || CareerWork.OnShiftAt(world, owner, ms)) continue; // dormindo ou no turno (de roupa de trabalho) não precisa do agasalho
            double temp = tempNow + (WeatherNow.DiurnalShape((int)((hourNow + h) % perDay), perDay) - shapeNow) * range; // o mesmo dia de tempo, na hora h adiante
            if (WeatherNow.ApparentC(temp, row) < rules.Moments.ColdBelowC) return true;
        }

        return false;
    }

    // ------------------------------------------------------------------------------------------------ comprar

    /// <summary>A peça que falta: para a pessoa ou para uma criança da casa, o primeiro tipo (comprável) com menos peças usáveis (mais as encomendadas) que o <c>keep</c>. A criança fica de fora enquanto
    /// outro adulto da casa está na loja (quem foi compra para ela).</summary>
    private static (Npc For, ClothesKind Kind)? Missing(WorldState world, Npc npc, ClothesRules rules, ClothesShop shop)
    {
        var household = npc.Household is { } hid ? world.FindHousehold(hid) : null;
        IEnumerable<Npc> people = [npc];
        if (household is not null && !household.Members.Any(m => m != npc.Id && world.FindNpc(m) is { Wardrobe.Trip: not null }))
            people = people.Concat(household.Members.OrderBy(m => m.Value).Select(m => world.FindNpc(m)).OfType<Npc>().Where(c => c.IsAlive && c.Id != npc.Id && c.AgeYears(world.CurrentDate) < shop.MinAgeYears));
        bool ordered = household is not null && household.Members.Any(m => world.FindNpc(m) is { Wardrobe.Orders.Count: > 0 });
        foreach (var person in people)
        {
            if (person.Wardrobe is not { } w) continue;
            int age = person.AgeYears(world.CurrentDate);
            foreach (var kind in rules.Kinds)
            {
                if (kind.Issued || kind.Keep <= 0) continue;
                int have = 0;
                foreach (var g in w.Items)
                    if (g.Kind == kind.Id && Usable(rules, g, age)) have++;
                if (ordered)
                    foreach (var m in household!.Members)
                        if (world.FindNpc(m) is { Wardrobe.Orders: { } orders })
                            foreach (var o in orders)
                                if (o.For == person.Id.Value && o.Kind == kind.Id) have++;
                if (have < kind.Keep) return (person, kind);
            }
        }

        return null;
    }

    /// <summary>A loja do bairro que tem a roupa no estoque (a primeira pelo id), aberta agora se <paramref name="open"/> (a encomenda pela internet não depende da porta aberta), ou nula.</summary>
    private static Workplace? Store(WorldState world, ClothesShop shop, long nowMs, bool open = true, Npc? npc = null, string? garment = null)
    {
        if (Rules(world) is { Fashion: { } fashion } rules && npc is not null) return Fashion.StoreFor(world, npc, fashion, shop, nowMs, open, garment ?? rules.Moments.Out ?? rules.Moments.Home); // #1534
        var resource = new ResourceType(shop.Resource);
        foreach (var w in world.Workplaces.OrderBy(w => w.Id.Value))
        {
            if (w.Closed || w.LocationType.Id != shop.LocationType || w.Stock.GetValueOrDefault(resource) < 1) continue;
            if (open && CareerWork.CatalogOf(world) is { } careers && !CareerWork.PlaceIsOpen(world, careers, shop.LocationType, nowMs)) continue;
            return w;
        }

        return null;
    }

    /// <summary>A roupa que gastou (ou a criança que cresceu) leva a comprar: em casa, adulto, com dinheiro acima da reserva, uma peça do tipo que falta por dia. Pela ida à loja a pé (<c>shop.store</c>) ou
    /// pela encomenda de casa (<c>shop.online</c>): o sorteio do dia (RNG do mundo) escolhe; quem não tem como ir hoje (a loja não abre mais, a hora de deitar) encomenda, quem ainda tem espera a hora; o corpo
    /// do jogador encomenda (a ida a pé é do motor). Sem nenhum dos dois no dado, a compra é na hora. Verdadeiro se comprou, encomendou ou saiu para a loja.</summary>
    public static bool Shop(WorldState world, TickContext ctx, Npc npc, long nowMs)
    {
        if (Rules(world) is not { Shop: { } shop } rules || npc.Wardrobe is not { } mine || mine.Trip is not null || npc.AgeYears(world.CurrentDate) < shop.MinAgeYears || !CriticalNeeds.AtHomeNow(world, npc)) return false;
        long day = nowMs / DayMs(world);
        if (mine.LastBuyDay == day || Missing(world, npc, rules, shop) is not { } missing) return false;
        if (HomePlan.AboveReserve(world, npc, ReserveOf(world, npc, shop, nowMs)) < shop.Price) return false; // #295: sem dinheiro acima da reserva nem sai de casa (ia, voltava sem comprar e ia de novo, dezenas de vezes por dia); #362: a reserva da casa uma vez só
        if (shop.Store is null && shop.Online is null) return Store(world, shop, nowMs, npc: npc, garment: missing.Kind.Id) is { } counter && Buy(world, npc, rules, shop, counter, missing, nowMs);
        var careers = CareerWork.CatalogOf(world);
        bool online = shop.Store is null || careers is null || npc.ControllerId is not null
            || shop.Online is { } web && world.Rng.OneShot($"clothes-shop-{npc.Id.Value}-{day}").NextDouble() < web.Chance;
        if (!online)
        {
            if (Store(world, shop, nowMs, npc: npc, garment: missing.Kind.Id) is { } open && Affords(world, npc, shop, open, 0, nowMs) && TripPlan(world, npc, shop.Store!, open, nowMs) is { } plan) return BeginTrip(world, ctx, npc, rules, open, plan, nowMs); // #298: quem não paga a peça (acima da reserva) não vai à loja à toa
            bool laterToday = CareerWork.NextOpenMs(world, careers!, shop.LocationType, nowMs) / DayMs(world) == day && !Rhythm.WantsBed(world, npc, nowMs);
            if (shop.Online is null || laterToday) return false; // ainda dá para ir hoje: espera a hora (o turno passar, a loja abrir)
        }

        return Store(world, shop, nowMs, open: false, npc, missing.Kind.Id) is { } seller && Order(world, npc, rules, shop, seller, missing, nowMs);
    }

    /// <summary>O preço de uma roupa nesta loja: o da etiqueta; sem ela, o do dado. #1534: a loja de roupa cobra o do dado pelo fator dela (o preço certo sai das peças escolhidas).</summary>
    private static long PriceAt(WorldState world, ClothesShop shop, Workplace store) =>
        store.Prices.TryGetValue(new ResourceType(shop.Resource), out long listed) && listed > 0 ? listed
        : Rules(world)?.Fashion?.StoreOf(store.LocationType.Id) is { } kind ? Math.Max(1, (long)Math.Round(shop.Price * Fashion.FactorAt(world, kind, store))) : world.LocalPrice(store.Location, shop.Price);

    /// <summary>#298: a carteira paga a peça (e o frete) acima da reserva? #362: a reserva é da casa, guardada uma vez (<see cref="HomePlan.AboveReserve"/>). Só lê.</summary>
    private static bool Affords(WorldState world, Npc npc, ClothesShop shop, Workplace store, long fee, long nowMs)
    {
        long price = PriceAt(world, shop, store);
        return HomePlan.AboveReserve(world, npc, ReserveOf(world, npc, shop, nowMs)) >= price + fee;
    }

    /// <summary>A reserva da casa (as contas e a folga do plano; sem o plano, a do dado da loja). #350: a roupa nova espera como os desejos: guarda a comida até a renda e a poupança de quem vive de renda fixa.</summary>
    private static long ReserveOf(WorldState world, Npc npc, ClothesShop shop, long nowMs) => HomePlan.Of(world)?.Goals is { } goals ? IncomeBudget.SpendingReserve(world, npc, goals, nowMs) : shop.Reserve;

    /// <summary>Paga a peça (e o frete) da carteira ao caixa da loja, acima da reserva; um item do estoque sai. Falso se não dá.</summary>
    internal static bool Pay(WorldState world, Npc npc, ClothesShop shop, Workplace store, long fee, long nowMs, long? chosen = null)
    {
        var resource = new ResourceType(shop.Resource);
        long price = chosen ?? PriceAt(world, shop, store); // #1534: as peças escolhidas já couberam no bolso (Outfit)
        if (chosen is null && !Affords(world, npc, shop, store, fee, nowMs) || !npc.TryDebitWallet(new Money(price + fee)).IsSuccess) return false;
        store.CreditTreasury(new Money(price + fee));
        store.Withdraw(resource, 1);
        world.RecordTrade(store.Id, resource, nowMs / DayMs(world), 1, price);
        return true;
    }

    /// <summary>#1534: a roupa escolhida na loja para quem precisa, com o dinheiro acima da reserva de quem compra (menos o frete). Nula se a loja não tem com que vestir ou o dinheiro não dá.</summary>
    private static (IReadOnlyList<GarmentPart> Parts, long Price, double Condition)? Outfit(WorldState world, Npc npc, FashionRules fashion, ClothesShop shop, Workplace store, (Npc For, ClothesKind Kind) missing, long fee, long nowMs, Workplace? shoes = null) =>
        Fashion.Choose(world, missing.For, fashion, missing.Kind.Id, Fashion.Racks(world, fashion, store, shop.Resource, nowMs, shoes),
            HomePlan.AboveReserve(world, npc, ReserveOf(world, npc, shop, nowMs)) - fee, $"fashion-buy-{missing.For.Id.Value}-{nowMs}");

    /// <summary>#1534: a roupa no caixa da loja e o calçado no da sapataria, quando ele veio de lá.</summary>
    private static bool PayBoth(WorldState world, Npc npc, ClothesRules rules, ClothesShop shop, Workplace store, Workplace? shoes, long fee, long nowMs, (IReadOnlyList<GarmentPart> Parts, long Price, double Condition)? outfit)
    {
        long atShoes = shoes is null || outfit is not { } look ? 0 : look.Parts.Where(p => rules.Fashion!.Find(p.Piece)?.Slot == Fashion.Feet).Sum(p => p.Paid);
        return Pay(world, npc, shop, store, fee, nowMs, outfit?.Price - atShoes) && (atShoes == 0 || Pay(world, npc, shop, shoes!, 0, nowMs, atShoes));
    }

    private static void Give(WorldState world, Npc person, string kind, long nowMs, IReadOnlyList<GarmentPart>? parts = null, double condition = 100)
    {
        if (person.Wardrobe is not { } w) return;
        person.SetWardrobe(w with { Items = [.. w.Items, new Garment(w.NextId, kind, condition, 0, GarmentPlace.Closet, BoughtMs: nowMs, BoughtAgeYears: person.AgeYears(world.CurrentDate), Parts: parts)], NextId = w.NextId + 1 });
    }

    /// <summary>A compra no balcão (na loja, ou de casa sem os dois jeitos no dado): a peça vai para o guarda-roupa de quem precisa.</summary>
    private static bool Buy(WorldState world, Npc npc, ClothesRules rules, ClothesShop shop, Workplace store, (Npc For, ClothesKind Kind) missing, long nowMs)
    {
        var (person, kind) = missing;
        var shoes = rules.Fashion is { } look ? Fashion.ShoeStoreFor(world, npc, look, shop, store, kind.Id, nowMs, open: true) : null; // #1534: o calçado, na sapataria, se há uma aberta
        var outfit = rules.Fashion is { } fashion ? Outfit(world, npc, fashion, shop, store, missing, 0, nowMs, shoes) : null;
        if (rules.Fashion is not null && outfit is null || !PayBoth(world, npc, rules, shop, store, shoes, 0, nowMs, outfit)) return false;
        Give(world, person, kind.Id, nowMs, outfit?.Parts, outfit?.Condition ?? 100);
        string what = outfit is { } bought ? $"{kind.Name} ({Fashion.Words(rules.Fashion!, bought.Parts)})" : kind.Name;
        npc.SetWardrobe(npc.Wardrobe! with { LastBuyDay = nowMs / DayMs(world) });
        if (person == npc) Say(world, npc, rules, nowMs, "bought", npc.GivenName, what);
        else Say(world, npc, rules, nowMs, "boughtFor", npc.GivenName, what, person.GivenName);
        return true;
    }

    /// <summary>A encomenda pela internet: paga a peça e o frete agora; a peça chega <c>deliveryHours</c> depois (<see cref="Deliver"/>).</summary>
    private static bool Order(WorldState world, Npc npc, ClothesRules rules, ClothesShop shop, Workplace store, (Npc For, ClothesKind Kind) missing, long nowMs)
    {
        var (person, kind) = missing;
        if (shop.Online is not { } web) return false;
        var shoes = rules.Fashion is { } look ? Fashion.ShoeStoreFor(world, npc, look, shop, store, kind.Id, nowMs, open: false) : null;
        var outfit = rules.Fashion is { } fashion ? Outfit(world, npc, fashion, shop, store, missing, web.Fee, nowMs, shoes) : null;
        if (rules.Fashion is not null && outfit is null || !PayBoth(world, npc, rules, shop, store, shoes, web.Fee, nowMs, outfit)) return false;
        var w = npc.Wardrobe!;
        npc.SetWardrobe(w with { LastBuyDay = nowMs / DayMs(world), Orders = [.. w.Orders ?? [], new ClothesOrder(kind.Id, person.Id.Value, nowMs + (long)(web.DeliveryHours * WorldMillis.PerHour), outfit?.Parts, outfit?.Condition ?? 0)] });
        if (person == npc) Say(world, npc, rules, nowMs, "ordered", npc.GivenName, kind.Name);
        else Say(world, npc, rules, nowMs, "orderedFor", npc.GivenName, kind.Name, person.GivenName);
        return true;
    }

    /// <summary>As encomendas que chegaram vão para o guarda-roupa de quem precisava (a entrega é em casa: quem encomendou a recebe estando lá).</summary>
    public static void Deliver(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { Orders: { Count: > 0 } orders } || !CriticalNeeds.AtHomeNow(world, npc)) return;
        List<ClothesOrder>? left = null;
        bool arrived = false;
        foreach (var o in orders)
        {
            if (o.ArriveMs > nowMs) { (left ??= []).Add(o); continue; }
            arrived = true;
            if (world.FindNpc(new NpcId(o.For)) is { IsAlive: true } person) Give(world, person, o.Kind, nowMs, o.Parts, o.Condition > 0 ? o.Condition : 100);
            Say(world, npc, rules, nowMs, "delivered", npc.GivenName, rules.Find(o.Kind)?.Name ?? o.Kind);
        }

        if (arrived) npc.SetWardrobe(npc.Wardrobe! with { Orders = left });
    }

    /// <summary>A ida à loja cabe agora? As guardas comuns da ida a pé (#298: <see cref="ShopTrip.Plan"/>). Devolve a chegada e a volta.</summary>
    private static (long AtMs, long BackMs)? TripPlan(WorldState world, Npc npc, ClothesStore walk, Workplace store, long nowMs) =>
        ShopTrip.Plan(world, npc, store, walk.WalkMin, walk.StayMin, walk.SlackMin, nowMs);

    /// <summary>Sai para a loja: veste a roupa de sair e o corpo sai pela porta da frente para fora do mapa (como a ida ao remédio, #321); a compra e a volta são eventos marcados (<see cref="TripEvent"/>).</summary>
    private static bool BeginTrip(WorldState world, TickContext ctx, Npc npc, ClothesRules rules, Workplace store, (long AtMs, long BackMs) plan, long nowMs)
    {
        npc.SetWardrobe(npc.Wardrobe! with { Trip = new ClothesTrip(store.Id.Value, plan.AtMs, plan.BackMs, false) });
        Outing(world, npc, nowMs, store.Location); // #388: o frio do lugar da loja também conta
        npc.SetWardrobe(npc.Wardrobe! with { Trip = new ClothesTrip(store.Id.Value, plan.AtMs, plan.BackMs, true) });
        ShopTrip.Leave(world, ctx, npc, plan, "ca", "cb", nowMs, store.Location, store, ShopTrip.WalkMs(world, npc, store, rules.Shop?.Store?.WalkMin ?? 0));
        Say(world, npc, rules, nowMs, "goShop", npc.GivenName, null);
        return true;
    }

    /// <summary>Os eventos da ida à loja: na chegada (<c>ca</c>) a pessoa compra o que falta, se a loja tem e o dinheiro dá; na volta (<c>cb</c>) entra em casa. Evento que já não é o da ida dela sai sem efeito.</summary>
    public static void TripEvent(WorldState world, TickContext ctx, Npc npc, long atMs, string stage)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { Trip: { } trip }) return;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        if (stage == "ca" && trip.AtMs == atMs)
        {
            if (world.FindWorkplace(new WorkplaceId(trip.Store)) is { Closed: false } counter) LivingWorld.Simulation.Careers.WorkTalk.AtCounter(world, npc, counter, nowMs); // #357: a conversa do balcão
            bool bought = npc.IsAlive && rules.Shop is { } shop && world.FindWorkplace(new WorkplaceId(trip.Store)) is { Closed: false } store && store.Stock.GetValueOrDefault(new ResourceType(shop.Resource)) >= 1
                && PlacePantry.Attended(world, store) && Missing(world, npc, rules, shop) is { } missing && Buy(world, npc, rules, shop, store, missing, nowMs);
            if (!bought && npc.IsAlive)
            {
                Say(world, npc, rules, nowMs, "noBuy", npc.GivenName, null);
                npc.SetWardrobe(npc.Wardrobe! with { LastBuyDay = nowMs / DayMs(world) }); // #295: foi e não comprou (sem estoque, sem dinheiro): não volta à loja no mesmo dia
            }
            return;
        }

        if (stage != "cb" || trip.BackMs != atMs) return;
        npc.SetWardrobe(npc.Wardrobe! with { Trip = null });
        ShopTrip.Return(world, ctx, npc);
    }

    /// <summary>#1264: pega no meio da ida à loja de roupa: o que comprou está com ela, e a volta não acontece.</summary>
    internal static void CutTrip(WorldState world, Npc npc)
    {
        if (npc.Wardrobe is { Trip: { Out: true } } state) npc.SetWardrobe(state with { Trip = null });
    }

    // ------------------------------------------------------------------------------------------------ despertar

    /// <summary>Quando olhar de novo por causa da roupa: a abertura da janela da roupa do cargo antes do turno e, em casa e acordada com motivo de troca, daqui a <c>retryMin</c> (o guarda-roupa estava ocupado).
    /// <c>long.MaxValue</c>: nada.</summary>
    public static long NextWakeMs(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is null || npc.CurrentAction == ActionType.Sleep) return long.MaxValue;
        long next = long.MaxValue;
        if (HomePlan.NextCommitment(world, npc, nowMs) is { } c && c.Leave - rules.Moments.ShiftLeadMin * MinuteMs is var open && open > nowMs) next = open;
        if (npc.Wardrobe.Orders is { } orders)
            foreach (var o in orders)
                if (o.ArriveMs > nowMs && o.ArriveMs < next) next = o.ArriveMs; // a encomenda chega: quem está em casa a recebe
        if (!ObjectUsage.Active(npc) && !CareerWork.IsAway(world, npc) && CriticalNeeds.AtHomeNow(world, npc) && HomeLife.HomeOf(world, npc) is { } home && DressPiece(world, rules, home) >= 0 && NeedsChange(world, npc, nowMs))
            next = Math.Min(next, nowMs + rules.RetryMin * MinuteMs);
        return next;
    }

    // ------------------------------------------------------------------------------------------------ consumidores

    /// <summary>A roupa vestida suja: a higiene cai <c>dirtyHygieneFactor</c> vezes mais rápido (a taxa da pessoa, refeita na troca e de hora em hora).</summary>
    public static void Sweat(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { Effects.HygieneNeed: { } need } rules || npc.Wardrobe is not { } state || npc.ExtraNeeds is not { } extra || !extra.TryGetValue(need, out var lazy)
            || HomeLife.Catalog(world)?.Find(need) is not { } def) return;
        bool dirty = state.WornGarment is { } worn && Dirt(rules, state, worn, nowMs) >= 1;
        double rate = HomeLife.BaseRate(npc, def) * (dirty ? rules.Effects.DirtyHygieneFactor : 1);
        if (Math.Abs(rate - lazy.DecayRatePerHour) > 1e-9) npc.SetExtraNeed(need, lazy.WithDecayRateAtMs(rate, nowMs));
    }

    /// <summary>#1223: quem se lava na rua não tem cesto nem varal: enxágua no corpo a roupa vestida que já iria ao cesto (<c>hamperAt</c>). Gasta a peça como qualquer lavagem
    /// (<c>wearPerWash</c>), até o ponto em que se desfaria: a única roupa do corpo fica surrada, mas fica.</summary>
    internal static void RinseWorn(WorldState world, Npc npc, string need, long nowMs)
    {
        if (Rules(world) is not { } rules || rules.Effects.HygieneNeed != need || npc.Wardrobe is not { WornGarment: { } worn } state || Dirt(rules, state, worn, nowMs) < rules.HamperAt) return;
        double condition = Math.Min(worn.Condition, Math.Max(rules.WornOutBelow, worn.Condition - rules.Laundry.WearPerWash));
        npc.SetWardrobe(state with
        {
            Items = [.. state.Items.Select(g => g.Id == worn.Id ? g with { WornMs = 0, Condition = condition } : g)],
            WornSinceMs = state.WornSinceMs < 0 ? state.WornSinceMs : nowMs,
        });
        Sweat(world, npc, nowMs);
    }

    /// <summary>O peso da roupa no laço de quem conversa com a pessoa (soma: suja, surrada); 0 sem roupa.</summary>
    public static double BondPenalty(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } under } state) return 0;
        var worn = state.OverGarment ?? under; // #361: o que o outro vê é a peça de cima
        double sum = 0;
        if (Dirt(rules, state, worn, nowMs) >= 1) sum += rules.Effects.DirtyBond;
        if (worn.Condition < rules.Effects.ShabbyBelow) sum += rules.Effects.ShabbyBond;
        return sum;
    }

    /// <summary>#1534: a boa impressão: o quanto <paramref name="speaker"/>, bem-vestido, limpo e inteiro, sobe na estima de quem ainda mal o conhece (<paramref name="heard"/> abaixo de <c>niceUntil</c>). 0 sem moda no dado.</summary>
    internal static double FirstImpression(WorldState world, Npc speaker, LivingWorld.Domain.Population.Family.Relationship heard, long nowMs)
    {
        if (Rules(world) is not { Fashion: { Effects: { NiceBond: not 0 } nice } fashion } rules || heard.Affection >= nice.NiceUntil || speaker.Wardrobe is not { WornGarment: { } under } state) return 0;
        var worn = state.OverGarment ?? under;
        return worn.Condition >= 60 && Dirt(rules, state, worn, nowMs) < 1 && Fashion.Formality(fashion, worn) >= nice.NiceFrom ? nice.NiceBond : 0;
    }

    /// <summary>O quanto a roupa pesa na chance da entrevista de emprego (1 = nada; a suja e a surrada tiram).</summary>
    public static double InterviewFactor(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return 1;
        if (Outer(rules, worn.Kind)) return 1; // #359: o agasalho fica no cabide da porta durante a entrevista: a peça de cima não é o que se avalia (sem camadas, o que vai por baixo não é modelado)
        double f = 1;
        if (Dirt(rules, state, worn, nowMs) >= 1) f *= 1 - rules.Effects.DirtyInterview;
        if (worn.Condition < rules.Effects.ShabbyBelow) f *= 1 - rules.Effects.ShabbyInterview;
        if (rules.Fashion is { Effects: { } fx } fashion && Fashion.Formality(fashion, worn) is { } formal) f *= 1 + fx.FormalInterview * (formal - 0.5) * 2; // #1534: de chinelo e bermuda conta contra, arrumado conta a favor
        return f;
    }

    /// <summary>A medida da roupa vestida para o humor (<c>dirt</c>: 0 limpa, 100 suja; <c>condition</c>: conservação; <c>chill</c>: o frio do corpo acordado, os graus que faltam à sensação do tempo
    /// mais o calor da peça vestida para chegar a <c>coldBelowC</c>); nula sem roupa vestida (o frio, também sem clima).</summary>
    public static double? Measure(WorldState world, Npc npc, string what, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return null;
        if (what == "chill") // dormindo (a coberta) ou fora do mapa (o turno, a loja: lá dentro) não sente; dentro de casa a casa abriga indoorC graus; #296: a cabine do carro também
            return npc.CurrentAction == ActionType.Sleep || CareerWork.IsAway(world, npc) ? 0
                : Felt(world, npc, rules) is { } feel ? Math.Max(0, rules.Moments.ColdBelowC - feel - Warmth(rules, state, worn)) : null; // #341: o frio da casa, o mesmo em todo cômodo
        if (what == "heat") // #1534: as peças quentes demais para o tempo, na rua ou em casa; sem a linha no dado, nada
            return rules.Fashion?.Effects?.HotAboveC is not { } line || npc.CurrentAction == ActionType.Sleep || CareerWork.IsAway(world, npc) ? 0
                : Felt(world, npc, rules) is { } air ? Math.Max(0, air + Fashion.WarmthC(rules.Fashion, worn) + (state.OverGarment is { } coat ? (rules.Find(coat.Kind)?.WarmthC ?? 0) + Fashion.WarmthC(rules.Fashion, coat) : 0) - line) : null;
        if (state.OverGarment is { } over) // #361: duas camadas: a mais suja e a mais surrada pesam
            return what == "dirt" ? Math.Max(Dirt(rules, state, worn, nowMs), Dirt(rules, state, over, nowMs)) * 100 : Math.Min(worn.Condition, over.Condition);
        return what == "dirt" ? Dirt(rules, state, worn, nowMs) * 100 : worn.Condition;
    }

    /// <summary>#361: o calor vestido: o da peça de baixo mais o da de cima (o isolamento das camadas soma, como o clo das roupas sobrepostas).</summary>
    private static double Warmth(ClothesRules rules, WardrobeState state, Garment worn) =>
        (rules.Find(worn.Kind)?.WarmthC ?? 0) + Fashion.WarmthC(rules.Fashion, worn) + (state.OverGarment is { } over ? (rules.Find(over.Kind)?.WarmthC ?? 0) + Fashion.WarmthC(rules.Fashion, over) : 0);

    /// <summary>O calor que a pessoa pode pôr no corpo para passar a noite ao relento (a peça mais quente que tem e serve, vestida ou no guarda-roupa; #359: a peça de cima também do cesto, suja); 0 sem roupa.</summary>
    public static double BestWarmthC(WorldState world, Npc npc)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { } state) return 0;
        int age = npc.AgeYears(world.CurrentDate);
        double best = 0;
        if (Layered(rules)) // #361: a melhor de baixo mais a melhor de cima (as camadas somam)
        {
            double under = 0, top = 0;
            foreach (var g in state.Items)
            {
                if (!Usable(rules, g, age) || rules.Find(g.Kind) is not { } k) continue;
                if (k.Outer) { if ((g.Place is GarmentPlace.Worn or GarmentPlace.Closet or GarmentPlace.Hamper) && k.WarmthC > top) top = k.WarmthC; }
                else if (g.Place is GarmentPlace.Worn or GarmentPlace.Closet && k.WarmthC > under) under = k.WarmthC;
            }

            return under + top;
        }

        foreach (var g in state.Items)
            if ((g.Place is GarmentPlace.Worn or GarmentPlace.Closet || g.Place == GarmentPlace.Hamper && Outer(rules, g.Kind)) && Usable(rules, g, age) && rules.Find(g.Kind) is { } kind && kind.WarmthC > best) best = kind.WarmthC;
        return best;
    }

    /// <summary>A roupa vestida para o cliente (interior), ou nula.</summary>
    public static OutfitView? View(WorldState world, Npc npc, long nowMs)
    {
        if (Rules(world) is not { } rules || npc.Wardrobe is not { WornGarment: { } worn } state) return null;
        var kind = rules.Find(worn.Kind);
        OutfitView? outer = null;
        if (state.OverGarment is { } over && rules.Find(over.Kind) is var ok) // #361: a peça de cima, na mesma forma
            outer = new OutfitView(over.Kind, ok?.Name ?? over.Kind, ok?.Color, (int)Math.Round(Math.Min(999, Dirt(rules, state, over, nowMs) * 100)), (int)Math.Round(over.Condition), Parts: Fashion.View(rules.Fashion, over));
        return new OutfitView(worn.Kind, kind?.Name ?? worn.Kind, kind?.Color, (int)Math.Round(Math.Min(999, Dirt(rules, state, worn, nowMs) * 100)), (int)Math.Round(worn.Condition), outer, Fashion.View(rules.Fashion, worn));
    }

    private static void Say(WorldState world, Npc npc, ClothesRules rules, long nowMs, string key, string who, string? item, string? whom = null)
    {
        if (rules.Texts?.GetValueOrDefault(key) is not { } text) return;
        HomePlan.Note(world, npc, nowMs, text.Replace("{who}", who).Replace("{item}", item ?? "").Replace("{whom}", whom ?? ""));
    }
}
