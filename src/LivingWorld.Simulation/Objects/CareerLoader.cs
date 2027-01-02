using System.Globalization;
using System.Text.Json.Nodes;
using LivingWorld.Domain.Objects;
using LivingWorld.Domain.Shared;

namespace LivingWorld.Simulation.Objects;

/// <summary>#263: lê do cenário o bloco <c>Careers</c> ({rules, careers, bills}; ver <see cref="CareerCatalog"/>) e o junta ao catálogo padrão
/// <c>scenarios/catalog/careers.json</c> que o cenário estende (<c>CatalogExtends</c>). O código não conhece nenhuma carreira nem conta: tudo é dado.</summary>
public static class CareerLoader
{
    /// <summary>Junta o bloco do catálogo-base ao do cenário: carreira e conta de mesmo id ficam como o cenário as tem; o resto entra no fim.</summary>
    public static void Merge(JsonObject root, JsonObject catalog)
    {
        if (catalog["Careers"] is not JsonObject baseBlock) return;
        if (baseBlock["fragment"] is not null) { AddFragment(root, baseBlock); return; } // #1534
        if (root["Careers"] is not JsonObject own) { root["Careers"] = baseBlock.DeepClone(); return; }
        if (!own.ContainsKey("rules") && baseBlock["rules"] is { } rules) own["rules"] = rules.DeepClone();
        if (own["rules"] is JsonObject part && part["fragment"] is not null && baseBlock["rules"] is JsonObject whole) // #694: o período muda uma regra e herda as outras do catálogo
        {
            part.Remove("fragment");
            foreach (var (key, value) in whole) if (!part.ContainsKey(key)) part[key] = value?.DeepClone();
        }

        foreach (var (key, value) in baseBlock) // #279, #298; #694: toda chave que o cenário não declara vem do catálogo (sem `places` o comércio ficava aberto dia e noite e a feira sumia); a declarada nula fica sem valor, como em Shopping
            if (key is not ("rules" or "careers" or "bills") && !own.ContainsKey(key) && value is not null) own[key] = value.DeepClone();
        foreach (var key in new[] { "careers", "bills" })
        {
            if (baseBlock[key] is not JsonArray baseList) continue;
            if (own.ContainsKey(key) && own[key] is null) continue;
            if (own[key] is not JsonArray list) { own[key] = baseList.DeepClone(); continue; }
            var have = list.Select(o => o?["id"]?.ToString()).ToHashSet();
            foreach (var item in baseList)
                if (item is JsonObject o && have.Add(o["id"]?.ToString())) list.Add(o.DeepClone());
        }
    }

    /// <summary>#1534: o catálogo que só completa (<c>"fragment": true</c>): os ofícios que o mundo ainda não tem (pelo id), a venda para fora deles e o horário dos tipos de lugar que ele não declara. Sem carreiras no mundo, nada.</summary>
    private static void AddFragment(JsonObject root, JsonObject piece)
    {
        if (root["Careers"] is not JsonObject own) return;
        foreach (var (list, key) in new[] { ("careers", "id"), ("places", "locationType"), ("outsideSales", "career") })
        {
            if (list == "outsideSales" && piece[list] is JsonArray && !own.ContainsKey(list)) own[list] = new JsonArray();
            if (own[list] is not JsonArray have || piece[list] is not JsonArray extra) continue;
            foreach (var item in extra)
                if (item is JsonObject o && have.All(h => h?[key]?.ToString() != o[key]?.ToString())) have.Add(o.DeepClone());
        }
    }

    public static Result<CareerCatalog?> Parse(JsonNode? node, NeedCatalog? needs, IReadOnlyList<ObjectDescriptor> objects)
    {
        if (node is null) return Result<CareerCatalog?>.Ok(null);
        if (node is not JsonObject block) return Fail("Careers: precisa ser um objeto");
        bool KnownNeed(string id) => NeedIds.IsBuiltin(id) || needs?.Find(id) is not null;
        var rules = ParseRules(block["rules"]);
        if (!rules.IsSuccess) return Fail(rules.Error!);

        var careers = new List<CareerDef>();
        if (block["careers"] is JsonArray list)
            for (int i = 0; i < list.Count; i++)
            {
                var at = $"Careers.careers[{i}]";
                var parsed = ParseCareer(list[i], at, KnownNeed);
                if (!parsed.IsSuccess) return Fail(parsed.Error!);
                if (careers.Any(c => c.Id == parsed.Value!.Id)) return Fail($"{at}.id: '{parsed.Value!.Id}' duplicado");
                careers.Add(parsed.Value!);
            }

        var useIds = objects.SelectMany(o => o.Uses ?? []).SelectMany(u => new[] { u.Id, u.Toggle ?? "" }).Append(Vehicles.Fuel).ToHashSet(); // #1426: o veículo da casa também gasta
        var bills = new List<BillDef>();
        if (block["bills"] is JsonArray billList)
            for (int i = 0; i < billList.Count; i++)
            {
                var at = $"Careers.bills[{i}]";
                var parsed = ParseBill(billList[i], at, useIds, KnownNeed);
                if (!parsed.IsSuccess) return Fail(parsed.Error!);
                if (bills.Any(c => c.Id == parsed.Value!.Id)) return Fail($"{at}.id: '{parsed.Value!.Id}' duplicado");
                bills.Add(parsed.Value!);
            }

        var plain = ParsePlainShift(block["plainShift"], KnownNeed);
        if (!plain.IsSuccess) return Fail(plain.Error!);
        var places = ParsePlaces(block["places"], rules.Value!.WeekDays, careers);
        if (!places.IsSuccess) return Fail(places.Error!);
        PensionDef? pensionDef = null;
        if (block["pension"] is { } pn) // #298 (#328): a aposentadoria
        {
            if (pn is not JsonObject po || !Text(po["name"], out var pname) || pname.Length is 0 or > 32 || !Number(po["minAgeYears"], out var page) || page is < 1 or > 150
                || !Number(po["amount"], out var pamount) || pamount is < 1 or > 1_000_000 || pamount != Math.Floor(pamount) || !Number(po["everyDays"], out var pevery) || pevery is < 1 or > 365 || pevery != Math.Floor(pevery))
                return Fail("Careers.pension: {name: 1 a 32 caracteres, minAgeYears: 1 a 150, amount: moeda inteira de 1 a 1000000, everyDays: 1 a 365, firstDay?: 0 ou mais}");
            double pfirst = 1;
            if (po["firstDay"] is not null && (!Number(po["firstDay"], out pfirst) || pfirst < 0 || pfirst != Math.Floor(pfirst))) return Fail("Careers.pension.firstDay: dia, 0 ou mais");
            pensionDef = new PensionDef(pname, (int)page, (long)pamount, (int)pevery, (int)pfirst);
        }

        var sales = ParseOutsideSales(block["outsideSales"], careers);
        if (!sales.IsSuccess) return Fail(sales.Error!);
        var services = ParsePublicServices(block["publicServices"]);
        if (!services.IsSuccess) return Fail(services.Error!);
        var budget = ParseCityBudget(block["cityBudget"], bills);
        if (!budget.IsSuccess) return Fail(budget.Error!);
        return careers.Count == 0 && bills.Count == 0 ? Result<CareerCatalog?>.Ok(null) : Result<CareerCatalog?>.Ok(new CareerCatalog(rules.Value!, careers, bills, plain.Value, places.Value, pensionDef) { OutsideSales = sales.Value, PublicServices = services.Value, CityBudget = budget.Value });
    }

    /// <summary>#1426: <c>Careers.cityBudget</c>: a prefeitura que ajusta o imposto pela reserva.</summary>
    private static Result<CityBudgetDef?> ParseCityBudget(JsonNode? node, List<BillDef> bills)
    {
        if (node is null) return Result<CityBudgetDef?>.Ok(null);
        var o = node as JsonObject;
        bool Whole(string key, double min, double max, out double value) => Number(o?[key], out value) && value >= min && value <= max && value == Math.Floor(value);
        bool Share(string key, out double value) => Number(o?[key], out value) && value is >= 0 and <= 1;
        if (!Whole("everyDays", 1, 365, out var every) || !Whole("firstDay", 0, 3650, out var first) || !Whole("reserveDays", 1, 3650, out var reserve) || !Whole("stepPm", 1, 1000, out var step)
            || !Whole("companyKeepDays", 0, 3650, out var days) || !Whole("companyKeep", 0, 1_000_000_000, out var keep) || !Share("companyPerYear", out var company) || !Share("contractCut", out var cut))
            return Result<CityBudgetDef?>.Fail("Careers.cityBudget: {everyDays: 1 a 365, firstDay: 0 ou mais, reserveDays: 1 a 3650, stepPm: 1 a 1000, companyKeepDays: 0 a 3650, companyKeep: moeda inteira, companyPerYear e contractCut: 0 a 1}");
        string? bill = null;
        double homeKeep = 0, home = 0;
        if (o!["houseBill"] is not null && (!Text(o["houseBill"], out bill) || !bills.Any(b => b.Id == bill && !b.TenantsOnly && b.Surplus is null) || !Whole("houseKeepPerPerson", 0, 1_000_000_000, out homeKeep) || !Share("housePerYear", out home)))
            return Result<CityBudgetDef?>.Fail("Careers.cityBudget.houseBill: uma conta da cidade, com {houseKeepPerPerson: moeda inteira, housePerYear: 0 a 1}");
        return Result<CityBudgetDef?>.Ok(new CityBudgetDef((int)every, (int)first, (int)reserve, (int)step, (int)days, (long)keep, company, bill, (long)homeKeep, home, cut));
    }

    /// <summary>#1426: <c>bills[].surplus</c> = {keepPerPerson, share, payTo: [{locationType, share}], salesTax?, gains?: [{need, amount}]}: a conta do que sobra.</summary>
    private static Result<BillSurplus?> ParseSurplus(JsonNode? node, string at, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<BillSurplus?>.Ok(null);
        if (node is not JsonObject o || !Number(o["keepPerPerson"], out var keep) || keep < 0 || keep != Math.Floor(keep) || !Number(o["share"], out var share) || share is <= 0 or > 1)
            return Result<BillSurplus?>.Fail($"{at}.surplus: {{keepPerPerson: moeda inteira, share: acima de 0 até 1}}");
        double tax = 0;
        if (o["salesTax"] is not null && (!Number(o["salesTax"], out tax) || tax is < 0 or > 1)) return Result<BillSurplus?>.Fail($"{at}.surplus.salesTax: de 0 a 1");
        var payees = new List<BillPayee>();
        foreach (var item in o["payTo"] as JsonArray ?? [])
        {
            if (!Number(item?["locationType"], out var type) || type < 0 || type != Math.Floor(type) || payees.Any(p => p.LocationType == (int)type) || !Number(item?["share"], out var part) || part is <= 0 or > 1)
                return Result<BillSurplus?>.Fail($"{at}.surplus.payTo: lista de {{locationType: tipo de local sem repetir, share: acima de 0 até 1}}");
            var also = new List<int>();
            foreach (var other in item?["also"] as JsonArray ?? [])
            {
                if (!Number(other, out var id) || id < 0 || id != Math.Floor(id) || id == type || also.Contains((int)id) || payees.Exists(p => p.LocationType == (int)id || p.Also?.Contains((int)id) == true))
                    return Result<BillSurplus?>.Fail($"{at}.surplus.payTo: also lista outros tipos de local, sem repetir");
                also.Add((int)id);
            }

            payees.Add(new BillPayee((int)type, part, also.Count > 0 ? also : null));
        }

        if (Math.Abs(payees.Sum(p => p.Share) - 1) > 1e-9) return Result<BillSurplus?>.Fail($"{at}.surplus.payTo: as partes somam 1");
        var gains = new List<ShiftGain>();
        foreach (var item in o["gains"] as JsonArray ?? [])
        {
            if (!Text(item?["need"], out var need) || !knownNeed(need) || !Number(item?["amount"], out var amount) || amount is <= 0 or > 100)
                return Result<BillSurplus?>.Fail($"{at}.surplus.gains: lista de {{need: necessidade do mundo, amount: acima de 0 até 100}}");
            gains.Add(new ShiftGain(need, amount));
        }

        return Result<BillSurplus?>.Ok(new BillSurplus((long)keep, share, payees, gains, tax));
    }

    /// <summary>#694: <c>Careers.outsideSales</c> = [{career, markup, fundsShare}]: o cargo que vende para fora do mapa as horas cumpridas.</summary>
    private static Result<IReadOnlyList<OutsideSale>?> ParseOutsideSales(JsonNode? node, List<CareerDef> careers)
    {
        if (node is null) return Result<IReadOnlyList<OutsideSale>?>.Ok(null);
        if (node is not JsonArray { Count: > 0 } list) return Result<IReadOnlyList<OutsideSale>?>.Fail("Careers.outsideSales: lista de {career, markup, fundsShare}");
        var sales = new List<OutsideSale>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Careers.outsideSales[{i}]";
            if (list[i] is not JsonObject o || !Text(o["career"], out var career) || !careers.Any(c => c.Id == career) || sales.Any(s => s.Career == career)) return Result<IReadOnlyList<OutsideSale>?>.Fail($"{at}.career: um cargo do catálogo, sem repetir");
            if (!Number(o["markup"], out var markup) || markup is <= 0 or > 10 || !Number(o["fundsShare"], out var share) || share is <= 0 or > 1) return Result<IReadOnlyList<OutsideSale>?>.Fail($"{at}: {{markup: acima de 0 até 10, fundsShare: acima de 0 até 1}}");
            sales.Add(new OutsideSale(career, markup, share));
        }

        return Result<IReadOnlyList<OutsideSale>?>.Ok(sales);
    }

    /// <summary>#694: <c>Careers.publicServices</c> = [{employerType, perPerson, everyDays, firstDay?, minAgeYears, maxAgeYears, consults?}]: o local que a bolsa da cidade paga por pessoa atendida.</summary>
    private static Result<IReadOnlyList<PublicServiceDef>?> ParsePublicServices(JsonNode? node)
    {
        if (node is null) return Result<IReadOnlyList<PublicServiceDef>?>.Ok(null);
        if (node is not JsonArray { Count: > 0 } list) return Result<IReadOnlyList<PublicServiceDef>?>.Fail("Careers.publicServices: lista de {employerType, perPerson, everyDays, firstDay?, minAgeYears, maxAgeYears}");
        var services = new List<PublicServiceDef>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Careers.publicServices[{i}]";
            var o = list[i] as JsonObject;
            bool Whole(string key, double min, double max, out double value) => Number(o?[key], out value) && value >= min && value <= max && value == Math.Floor(value);
            double first = 1;
            if (!Whole("employerType", 0, int.MaxValue, out var type) || services.Any(s => s.EmployerType == (int)type) || !Whole("perPerson", 1, 1_000_000, out var coins) || !Whole("everyDays", 1, 365, out var every)
                || !Whole("minAgeYears", 0, 150, out var min) || !Whole("maxAgeYears", min, 150, out var max) || o!["firstDay"] is not null && !Whole("firstDay", 0, 365, out first))
                return Result<IReadOnlyList<PublicServiceDef>?>.Fail($"{at}: {{employerType: tipo de local sem repetir, perPerson: moeda inteira de 1 a 1000000, everyDays: 1 a 365, firstDay?: 0 a 365, minAgeYears e maxAgeYears: 0 a 150}}");
            bool consults = false;
            if (o["consults"] is not null && (o["consults"] is not JsonValue flag || !flag.TryGetValue(out consults))) return Result<IReadOnlyList<PublicServiceDef>?>.Fail($"{at}.consults: true ou false");
            double keep = 0;
            if (o["keepDays"] is not null && !Whole("keepDays", 1, 3650, out keep)) return Result<IReadOnlyList<PublicServiceDef>?>.Fail($"{at}.keepDays: dias de folha, 1 a 3650");
            services.Add(new PublicServiceDef((int)type, (long)coins, (int)every, (int)first, (int)min, (int)max, consults, (int)keep));
        }

        return Result<IReadOnlyList<PublicServiceDef>?>.Ok(services);
    }

    /// <summary>#281: <c>Careers.places</c> = [{locationType, name, openHour 0-23, closeHour 0-24, days?}]: o horário de atendimento de cada tipo de lugar (empregador ou loja). <c>closeHour</c> menor que <c>openHour</c> atravessa a meia-noite (o lugar que só abre à noite). Sem a lista, tudo está sempre aberto.</summary>
    private static Result<IReadOnlyList<PlaceHours>?> ParsePlaces(JsonNode? node, int weekDays, List<CareerDef> careers)
    {
        if (node is null) return Result<IReadOnlyList<PlaceHours>?>.Ok(null);
        if (node is not JsonArray list) return Result<IReadOnlyList<PlaceHours>?>.Fail("Careers.places: precisa ser uma lista");
        var places = new List<PlaceHours>();
        for (int i = 0; i < list.Count; i++)
        {
            string at = $"Careers.places[{i}]";
            if (list[i] is not JsonObject o || !Number(o["locationType"], out var type) || type < 0 || type != Math.Floor(type)) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.locationType: id do tipo de local");
            if (!Text(o["name"], out var name) || name.Length is 0 or > 32) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.name: texto de 1 a 32 caracteres");
            if (!Number(o["openHour"], out var open) || open is < 0 or > 23 || open != Math.Floor(open) || !Number(o["closeHour"], out var close) || close is < 0 or > 24 || close != Math.Floor(close) || close == open)
                return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}: {{openHour 0 a 23, closeHour 0 a 24 diferente de openHour (menor que openHour atravessa a meia-noite)}}");
            if (places.Any(p => p.LocationType == (int)type)) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.locationType: {type} duplicado");
            List<int>? days = null;
            if (o["days"] is not null)
            {
                if (o["days"] is not JsonArray da || da.Count == 0) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.days: lista de dias da semana");
                days = [];
                foreach (var d in da)
                {
                    if (!Number(d, out var dv) || dv < 0 || dv >= weekDays || dv != Math.Floor(dv)) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.days: dias de 0 a {weekDays - 1}");
                    days.Add((int)dv);
                }
            }

            bool staffed = false;
            if (o["staffed"] is not null && (o["staffed"] is not JsonValue sv || !sv.TryGetValue(out staffed))) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.staffed: true ou false");
            bool owner = false;
            if (o["ownerServes"] is not null && (o["ownerServes"] is not JsonValue ov || !ov.TryGetValue(out owner))) return Result<IReadOnlyList<PlaceHours>?>.Fail($"{at}.ownerServes: true ou false");
            places.Add(new PlaceHours((int)type, name, (int)open, (int)close, days) { Staffed = staffed, OwnerServes = owner });
        }

        return Result<IReadOnlyList<PlaceHours>?>.Ok(places);
    }

    /// <summary>#279: <c>Careers.plainShift</c> = {awayEffects:[{need, perHour}], breaks:[{name, afterHours, gains:[{need, amount}]}]}: o turno de quem trabalha sem carreira. Ausente: nulo (o turno comum não dá nada, como antes).</summary>
    private static Result<PlainShift?> ParsePlainShift(JsonNode? node, Func<string, bool> knownNeed)
    {
        if (node is null) return Result<PlainShift?>.Ok(null);
        if (node is not JsonObject o) return Result<PlainShift?>.Fail("Careers.plainShift: precisa ser um objeto");
        var away = new List<UseEffect>();
        if (o["awayEffects"] is JsonArray awayArray)
            foreach (var item in awayArray)
            {
                if (item is not JsonObject a || !Text(a["need"], out var need) || !knownNeed(need) || !Number(a["perHour"], out var per))
                    return Result<PlainShift?>.Fail("Careers.plainShift.awayEffects: {need (de sempre ou do catálogo), perHour}");
                away.Add(new UseEffect(need, per));
            }

        var breaks = new List<ShiftBreak>();
        if (o["breaks"] is JsonArray breakArray)
            foreach (var item in breakArray)
            {
                if (item is not JsonObject b || !Text(b["name"], out var bname) || bname.Length is 0 or > 32 || !Number(b["afterHours"], out var after) || after < 0 || after > 16 || b["gains"] is not JsonArray gainArray)
                    return Result<PlainShift?>.Fail("Careers.plainShift.breaks: {name, afterHours (0 a 16), gains:[{need, amount}]}");
                var gains = new List<ShiftGain>();
                foreach (var g in gainArray)
                {
                    if (g is not JsonObject go || !Text(go["need"], out var gneed) || !knownNeed(gneed) || !Number(go["amount"], out var amount))
                        return Result<PlainShift?>.Fail("Careers.plainShift.breaks.gains: {need (de sempre ou do catálogo), amount}");
                    gains.Add(new ShiftGain(gneed, amount));
                }

                breaks.Add(new ShiftBreak(bname, after, gains));
            }

        return Result<PlainShift?>.Ok(new PlainShift(away, breaks));
    }

    private static Result<CareerRules> ParseRules(JsonNode? node)
    {
        var d = new CareerRules();
        if (node is null) return Result<CareerRules>.Ok(d);
        if (node is not JsonObject o) return Result<CareerRules>.Fail("Careers.rules: precisa ser um objeto");
        int Int(string key, int fallback, int min, int max, out string? error)
        {
            error = null;
            if (o[key] is null) return fallback;
            if (!Number(o[key], out var v) || v < min || v > max || v != Math.Floor(v)) { error = $"Careers.rules.{key}: inteiro de {min} a {max}"; return fallback; }
            return (int)v;
        }

        int week = Int("weekDays", d.WeekDays, 1, 14, out var e1), lead = Int("noticeLeadHours", d.NoticeLeadHours, 0, 12, out var e2), grace = Int("graceHours", d.GraceHours, 0, 12, out var e3),
            fire = Int("absencesToFire", d.AbsencesToFire, 1, 30, out var e4), billHour = Int("billHour", d.BillHour, 0, 23, out var e5), keep = Int("noticeKeep", d.NoticeKeep, 4, 400, out var e6),
            valid = Int("searchValidHours", d.SearchValidHours, 1, 720, out var e7), interviewLate = Int("interviewLateHours", d.InterviewLateHours, 0, 24, out var e8),
            margin = Int("commuteMarginMin", d.CommuteMarginMin, 0, 120, out var e9), // #263: a folga de quem vai a pé
            unpaid = Int("unpaidShiftsToLeave", d.UnpaidShiftsToLeave, 0, 60, out var e10), // #423: o empregador sem caixa dispensa depois de tantos turnos pagos a menos
            reserve = Int("cashReserveDays", d.CashReserveDays, 0, 365, out var e11); // #694: a folga de caixa de quem emprega
        foreach (var error in new[] { e1, e2, e3, e4, e5, e6, e7, e8, e9, e10, e11 }) if (error is not null) return Result<CareerRules>.Fail(error);
        double idle = d.IdleSearchPerDay;
        if (o["idleSearchPerDay"] is not null && (!Number(o["idleSearchPerDay"], out idle) || idle is < 0 or > 1)) return Result<CareerRules>.Fail("Careers.rules.idleSearchPerDay: número de 0 a 1");
        List<string>? names = null;
        if (o["dayNames"] is not null)
        {
            if (o["dayNames"] is not JsonArray nameArray || nameArray.Count != week) return Result<CareerRules>.Fail("Careers.rules.dayNames: lista de textos, um por dia da semana (weekDays)");
            names = [];
            foreach (var item in nameArray)
            {
                if (!Text(item, out var n) || n.Length is 0 or > 8) return Result<CareerRules>.Fail("Careers.rules.dayNames: textos de 1 a 8 caracteres");
                names.Add(n);
            }
        }

        bool atEmployer = o["applyAtEmployer"] is JsonValue av && av.TryGetValue(out bool ab) && ab;
        double reach = d.ApplyReachM;
        if (o["applyReachM"] is not null && (!Number(o["applyReachM"], out reach) || reach is < 1 or > 200)) return Result<CareerRules>.Fail("Careers.rules.applyReachM: metros de 1 a 200");
        List<string>? stop = null; // #267: os tipos de aviso que pedem tempo normal
        if (o["stopKinds"] is not null)
        {
            if (o["stopKinds"] is not JsonArray stopArray) return Result<CareerRules>.Fail("Careers.rules.stopKinds: lista de textos");
            stop = [];
            foreach (var item in stopArray)
            {
                if (!Text(item, out var kind) || kind.Length is 0 or > 24) return Result<CareerRules>.Fail("Careers.rules.stopKinds: textos de 1 a 24 caracteres");
                stop.Add(kind);
            }
        }

        List<string>? hold = null; // #270: os avisos que ficam mais tempo na tela
        if (o["holdKinds"] is not null)
        {
            if (o["holdKinds"] is not JsonArray holdArray) return Result<CareerRules>.Fail("Careers.rules.holdKinds: lista de textos");
            hold = [];
            foreach (var item in holdArray)
            {
                if (!Text(item, out var kind) || kind.Length is 0 or > 24) return Result<CareerRules>.Fail("Careers.rules.holdKinds: textos de 1 a 24 caracteres");
                hold.Add(kind);
            }
        }

        bool freeWillGoes = o["freeWillGoes"] is JsonValue fg && fg.TryGetValue(out bool fgo) && fgo; // playtest 7
        double alarm = 0; // #271: o despertador (horas antes da hora de sair)
        if (o["alarmLeadHours"] is not null && (!Number(o["alarmLeadHours"], out alarm) || alarm is < 0 or > 12)) return Result<CareerRules>.Fail("Careers.rules.alarmLeadHours: horas de 0 a 12");
        var awayMood = ParseAwayMood(o["awayMood"], "Careers.rules.awayMood", out var moodError);
        if (moodError is not null) return Result<CareerRules>.Fail(moodError);
        double moodMin = 0.2, moodMax = 2.0; // #278: os limites do fator do humor no turno, em dado
        if (o["awayMoodMin"] is not null && (!Number(o["awayMoodMin"], out moodMin) || moodMin is < 0 or > 1)) return Result<CareerRules>.Fail("Careers.rules.awayMoodMin: de 0 a 1");
        if (o["awayMoodMax"] is not null && (!Number(o["awayMoodMax"], out moodMax) || moodMax is < 1 or > 10)) return Result<CareerRules>.Fail("Careers.rules.awayMoodMax: de 1 a 10");
        double pickWeight = d.PickCommuteWeight; // #279 (P1-a): quanto a ida pesa na escolha da vaga (o ganho esperado por dia cai com 1 + peso × horas de ida)
        if (o["pickCommuteWeight"] is not null && (!Number(o["pickCommuteWeight"], out pickWeight) || pickWeight is < 0 or > 10)) return Result<CareerRules>.Fail("Careers.rules.pickCommuteWeight: de 0 a 10");
        double minWork = d.MinWorkAgeYears, maxWork = d.MaxWorkAgeYears; // #279: a idade de trabalhar é do dado (quem procura vaga, se candidata e é contratado pelo livro)
        if (o["minWorkAgeYears"] is not null && (!Number(o["minWorkAgeYears"], out minWork) || minWork is < 0 or > 100)) return Result<CareerRules>.Fail("Careers.rules.minWorkAgeYears: de 0 a 100");
        if (o["maxWorkAgeYears"] is not null && (!Number(o["maxWorkAgeYears"], out maxWork) || maxWork < minWork || maxWork > 200)) return Result<CareerRules>.Fail("Careers.rules.maxWorkAgeYears: de minWorkAgeYears a 200");
        bool opening = false; // #1426: a equipe da abertura é o quadro de cada local
        if (o["openingStaffIsPost"] is { } openingNode && (openingNode is not JsonValue openingValue || !openingValue.TryGetValue(out opening))) return Result<CareerRules>.Fail("Careers.rules.openingStaffIsPost: true ou false");

        return Result<CareerRules>.Ok(new CareerRules(week, lead, grace, fire, billHour, keep, valid, idle, names, stop, atEmployer, reach, hold, freeWillGoes, (int)alarm, awayMood, moodMin, moodMax, pickWeight, (int)minWork, (int)maxWork) { OpeningStaffIsPost = opening, InterviewLateHours = interviewLate, CommuteMarginMin = margin, UnpaidShiftsToLeave = unpaid, CashReserveDays = reserve });
    }

    private static Dictionary<string, double>? ParseAwayMood(JsonNode? node, string at, out string? error)
    {
        error = null;
        if (node is null) return null;
        if (node is not JsonObject mo) { error = $"{at}: objeto {{necessidade: peso}}"; return null; }
        var map = new Dictionary<string, double>();
        foreach (var (key, value) in mo)
        {
            if (!Number(value, out var weight) || weight is < -2 or > 2) { error = $"{at}.{key}: peso de -2 a 2"; return null; }
            map[key] = weight;
        }

        return map;
    }

    private static Result<CareerDef> ParseCareer(JsonNode? node, string at, Func<string, bool> knownNeed)
    {
        if (node is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0) return Result<CareerDef>.Fail($"{at}.id: texto obrigatório");
        foreach (string gone in new[] { "applyOpenHour", "applyCloseHour" })
            if (o[gone] is not null) return Result<CareerDef>.Fail($"{at}.{gone} saiu (#281): o horário do atendimento vem de Careers.places (o horário do tipo de local), não de uma janela da carreira");
        if (!Text(o["name"], out var name) || name.Length is 0 or > 32) return Result<CareerDef>.Fail($"{at}.name: texto de 1 a 32 caracteres");
        if (!Number(o["employerType"], out var type) || type < 0) return Result<CareerDef>.Fail($"{at}.employerType: id do tipo de local (LocationType) do empregador");
        if (!Number(o["commuteMin"], out var commute) || commute is < 0 or > 240) return Result<CareerDef>.Fail($"{at}.commuteMin: minutos de 0 a 240");
        double posts = 0;
        if (o["posts"] is not null && (!Number(o["posts"], out posts) || posts is < 1 or > 500 || posts != Math.Floor(posts))) return Result<CareerDef>.Fail($"{at}.posts: de 1 a 500 pessoas");
        int? skill = null;
        string? skillName = null;
        if (o["skillId"] is not null)
        {
            if (!Number(o["skillId"], out var s) || s < 0) return Result<CareerDef>.Fail($"{at}.skillId: id de habilidade");
            skill = (int)s;
            if (o["skillName"] is not null && !Text(o["skillName"], out skillName)) return Result<CareerDef>.Fail($"{at}.skillName: texto");
        }

        if (o["levels"] is not JsonArray levelArray || levelArray.Count == 0) return Result<CareerDef>.Fail($"{at}.levels: lista com ao menos um nível");
        var levels = new List<CareerLevel>();
        for (int i = 0; i < levelArray.Count; i++)
        {
            var path = $"{at}.levels[{i}]";
            if (LikeAnother(o, levelArray[i], path, out var copied) is { } unlike) return Result<CareerDef>.Fail(unlike); // #1366
            if (copied is not JsonObject l || !Text(l["id"], out var lid) || lid.Length == 0 || !Text(l["title"], out var title) || title.Length is 0 or > 40)
                return Result<CareerDef>.Fail($"{path}: {{id, title (1 a 40 caracteres)}}");
            if (levels.Any(x => x.Id == lid)) return Result<CareerDef>.Fail($"{path}.id: '{lid}' duplicado");
            if (!Number(l["wagePerHour"], out var wage) || wage < 0 || wage != Math.Floor(wage)) return Result<CareerDef>.Fail($"{path}.wagePerHour: moeda inteira por hora, 0 ou mais");
            if (!Number(l["startHour"], out var start) || start is < 0 or > 23 || start != Math.Floor(start)) return Result<CareerDef>.Fail($"{path}.startHour: hora de 0 a 23");
            if (!Number(l["hours"], out var hours) || hours is < 1 or > 16 || hours != Math.Floor(hours)) return Result<CareerDef>.Fail($"{path}.hours: horas de 1 a 16");
            var days = new List<int>();
            if (l["days"] is not JsonArray dayArray || dayArray.Count == 0) return Result<CareerDef>.Fail($"{path}.days: lista dos dias da semana (0 a 13)");
            foreach (var day in dayArray)
            {
                if (!Number(day, out var dv) || dv is < 0 or > 13 || dv != Math.Floor(dv)) return Result<CareerDef>.Fail($"{path}.days: dia da semana de 0 a 13");
                days.Add((int)dv);
            }

            double minSkill = 0, promoteAt = 101, demoteBelow = -1;
            int promoteAfter = 1, demoteAfter = 1;
            if (l["minSkill"] is not null && (!Number(l["minSkill"], out minSkill) || minSkill < 0)) return Result<CareerDef>.Fail($"{path}.minSkill: número maior ou igual a 0");
            if (l["promoteAt"] is not null && (!Number(l["promoteAt"], out promoteAt) || promoteAt is < 0 or > 101)) return Result<CareerDef>.Fail($"{path}.promoteAt: desempenho de 0 a 100");
            if (l["demoteBelow"] is not null && (!Number(l["demoteBelow"], out demoteBelow) || demoteBelow is < -1 or > 101)) return Result<CareerDef>.Fail($"{path}.demoteBelow: desempenho de 0 a 100 (101 rebaixa sempre)");
            if (l["promoteAfter"] is not null)
            {
                if (!Number(l["promoteAfter"], out var pa) || pa < 1 || pa > 100) return Result<CareerDef>.Fail($"{path}.promoteAfter: turnos de 1 a 100");
                promoteAfter = (int)pa;
            }

            if (l["demoteAfter"] is not null)
            {
                if (!Number(l["demoteAfter"], out var da) || da < 1 || da > 100) return Result<CareerDef>.Fail($"{path}.demoteAfter: turnos de 1 a 100");
                demoteAfter = (int)da;
            }

            var away = new List<UseEffect>();
            if (l["awayEffects"] is JsonArray awayArray)
                foreach (var item in awayArray)
                {
                    if (item is not JsonObject a || !Text(a["need"], out var need) || !knownNeed(need) || !Number(a["perHour"], out var per))
                        return Result<CareerDef>.Fail($"{path}.awayEffects: {{need (de sempre ou do catálogo), perHour}}");
                    away.Add(new UseEffect(need, per));
                }

            List<ShiftBreak>? breaks = null; // #270: almoço e pausas do turno
            if (l["breaks"] is JsonArray breakArray)
            {
                breaks = [];
                foreach (var item in breakArray)
                {
                    if (item is not JsonObject b || !Text(b["name"], out var bname) || bname.Length is 0 or > 32 || !Number(b["afterHours"], out var after) || after < 0 || after > hours || b["gains"] is not JsonArray gainArray)
                        return Result<CareerDef>.Fail($"{path}.breaks: {{name, afterHours (0 até as horas do turno), gains:[{{need, amount}}]}}");
                    var gains = new List<ShiftGain>();
                    foreach (var g in gainArray)
                    {
                        if (g is not JsonObject go || !Text(go["need"], out var gneed) || !knownNeed(gneed) || !Number(go["amount"], out var amount))
                            return Result<CareerDef>.Fail($"{path}.breaks.gains: {{need (de sempre ou do catálogo), amount}}");
                        gains.Add(new ShiftGain(gneed, amount));
                    }

                    breaks.Add(new ShiftBreak(bname, after, gains));
                }
            }

            string? titleFemale = null; // #534: o cargo no feminino é dado ("Professora"), não regra de texto
            if (l["titleFemale"] is not null && (!Text(l["titleFemale"], out var tf) || (titleFemale = tf).Length is 0 or > 40))
                return Result<CareerDef>.Fail($"{path}.titleFemale: texto de 1 a 40 caracteres");
            levels.Add(new CareerLevel(lid, title, (long)wage, (int)start, (int)hours, days, minSkill, promoteAt, promoteAfter, demoteBelow, demoteAfter, away, breaks, titleFemale));
        }

        var needs = new Dictionary<string, double>();
        double skillWeight = 0, practice = 0, moodWeight = 0;
        if (o["performance"] is JsonObject perf)
        {
            if (perf["needs"] is JsonObject weights)
                foreach (var (key, value) in weights)
                {
                    if (!knownNeed(key) || !Number(value, out var w) || w < 0) return Result<CareerDef>.Fail($"{at}.performance.needs.{key}: necessidade conhecida e peso maior ou igual a 0");
                    needs[key] = w;
                }

            if (perf["skill"] is not null && (!Number(perf["skill"], out skillWeight) || skillWeight < 0)) return Result<CareerDef>.Fail($"{at}.performance.skill: peso maior ou igual a 0");
            if (perf["practice"] is not null && (!Number(perf["practice"], out practice) || practice < 0)) return Result<CareerDef>.Fail($"{at}.performance.practice: número maior ou igual a 0");
            if (perf["mood"] is not null && (!Number(perf["mood"], out moodWeight) || moodWeight < 0)) return Result<CareerDef>.Fail($"{at}.performance.mood: peso maior ou igual a 0");
        }
        else return Result<CareerDef>.Fail($"{at}.performance: {{needs, skill?, practice?, mood?}} obrigatório");

        double baseChance = 0.5, perSkill = 0;
        if (o["search"] is JsonObject search)
        {
            if (search["baseChance"] is not null && (!Number(search["baseChance"], out baseChance) || baseChance is < 0 or > 1)) return Result<CareerDef>.Fail($"{at}.search.baseChance: de 0 a 1");
            if (search["perSkill"] is not null && !Number(search["perSkill"], out perSkill)) return Result<CareerDef>.Fail($"{at}.search.perSkill: número");
        }

        var careerMood = ParseAwayMood(o["awayMood"], $"{at}.awayMood", out var careerMoodError);
        if (careerMoodError is not null) return Result<CareerDef>.Fail(careerMoodError);
        bool onSite = false;
        if (o["onSite"] is not null && (o["onSite"] is not JsonValue onSiteValue || !onSiteValue.TryGetValue(out onSite))) return Result<CareerDef>.Fail($"{at}.onSite: true ou false");
        bool calls = false; // #427: o ofício que atende chamados de conserto (vai à casa no horário do posto)
        if (o["calls"] is not null && (o["calls"] is not JsonValue callsValue || !callsValue.TryGetValue(out calls))) return Result<CareerDef>.Fail($"{at}.calls: true ou false");
        if (calls && (!onSite || skill is null)) return Result<CareerDef>.Fail($"{at}.calls: o ofício que atende chamados é no local (onSite) e tem skillId (a habilidade das peças que conserta)");
        CareerWorkshop? workshop = null; // #498: a oficina do posto (as horas fazem as peças do catálogo de comprar) e a freguesia de fora
        if (o["workshop"] is not null)
        {
            if (!onSite || o["workshop"] is not JsonObject w || !Number(w["keep"], out var keep) || keep < 0 || keep != Math.Floor(keep))
                return Result<CareerDef>.Fail($"{at}.workshop: {{keep (peças inteiras, 0 ou mais), orders?}}, só no cargo no local (onSite)");
            WorkshopOrders? orders = null;
            if (w["orders"] is not null)
            {
                if (w["orders"] is not JsonObject ord || !Number(ord["perDay"], out var perDay) || perDay is < 0 or > 1000 || !Number(ord["hour"], out var hour) || hour < 0 || hour > 23 || hour != Math.Floor(hour)
                    || !Number(ord["backlog"], out var backlog) || backlog < 1 || backlog != Math.Floor(backlog) || ord["items"] is not JsonObject itemsNode || itemsNode.Count == 0)
                    return Result<CareerDef>.Fail($"{at}.workshop.orders: {{perDay (0 a 1000), hour (0–23), backlog (1 ou mais), items {{objeto: peso}}}}");
                var items = new Dictionary<string, double>();
                foreach (var (key, value) in itemsNode)
                {
                    if (key.Length == 0 || !Number(value, out var weight) || weight <= 0) return Result<CareerDef>.Fail($"{at}.workshop.orders.items.{key}: peso maior que 0");
                    items[key] = weight;
                }

                orders = new WorkshopOrders(perDay, (int)hour, (int)backlog, items);
            }

            workshop = new CareerWorkshop((int)keep, orders);
        }

        OutsideCalls? outside = null; // #491: os chamados de fora do mapa do ofício que atende chamados
        if (o["outsideCalls"] is not null)
        {
            if (!calls || o["outsideCalls"] is not JsonObject c || !Number(c["perDay"], out var perDay) || perDay < 0 || !Number(c["minHours"], out var minH) || minH <= 0 || !Number(c["maxHours"], out var maxH) || maxH < minH
                || !Number(c["laborPerHour"], out var labor) || labor < 0 || !Number(c["partResource"], out var partRes) || partRes < 0 || partRes != Math.Floor(partRes)
                || !Number(c["partCoins"], out var partCoins) || partCoins < 0 || partCoins != Math.Floor(partCoins))
                return Result<CareerDef>.Fail($"{at}.outsideCalls: {{perDay, minHours, maxHours, laborPerHour, partResource, partCoins}}, só no ofício que atende chamados (calls)");
            outside = new OutsideCalls(perDay, minH, maxH, labor, (int)partRes, (long)partCoins);
        }

        return Result<CareerDef>.Ok(new CareerDef(id, name, (int)type, (int)commute, levels, new CareerPerformance(needs, skillWeight, practice, moodWeight), new CareerSearch(baseChance, perSkill), skill, skillName, careerMood, onSite, calls,
            workshop, outside, (int)posts));
    }

    /// <summary>#1366: <c>"like": "cargo"</c>: o que o nível não escreve vem do cargo de mesmo id da própria carreira (só dela: um pacote que troque outra carreira não quebra esta). <c>"like": "plainShift"</c>
    /// traz as pausas e o que o turno comum do catálogo dá ao corpo. O cargo copiado pode, ele mesmo, partir do turno comum, e só dele. O dado não muda.</summary>
    private static string? LikeAnother(JsonObject career, JsonNode? level, string path, out JsonNode? copied)
    {
        const string Plain = "plainShift";
        copied = level;
        if (level is not JsonObject o || o["like"] is not { } like) return null;
        var plain = career.Parent?.Parent?[Plain] as JsonObject;
        var full = (JsonObject)o.DeepClone();
        copied = full;
        if (like.ToString() == Plain) return plain is null ? $"{path}.like: o catálogo não tem Careers.plainShift" : Fill(plain);
        var model = (career["levels"] as JsonArray ?? []).OfType<JsonObject>().FirstOrDefault(l => l["id"]?.ToString() == like.ToString() && (l["like"] is null || l["like"]!.ToString() == Plain));
        if (model is null) return $"{path}.like: '{like}' não é um cargo completo desta carreira";
        Fill(model);
        return model["like"] is null ? null : plain is null ? $"{path}.like: o catálogo não tem Careers.plainShift" : Fill(plain);

        string? Fill(JsonObject from)
        {
            foreach (var (key, value) in from)
                if (key is not ("id" or "title" or "titleFemale" or "minSkill" or "like") && !full.ContainsKey(key)) full[key] = value?.DeepClone();
            return null;
        }
    }

    private static Result<BillDef> ParseBill(JsonNode? node, string at, HashSet<string> useIds, Func<string, bool> knownNeed)
    {
        if (node is not JsonObject o || !Text(o["id"], out var id) || id.Length == 0) return Result<BillDef>.Fail($"{at}.id: texto obrigatório");
        if (!Text(o["name"], out var name) || name.Length is 0 or > 32) return Result<BillDef>.Fail($"{at}.name: texto de 1 a 32 caracteres");
        double fixedAmount = 0, perHour = 0, fee = 0, firstDay = 1;
        if (o["fixed"] is not null && (!Number(o["fixed"], out fixedAmount) || fixedAmount < 0 || fixedAmount != Math.Floor(fixedAmount))) return Result<BillDef>.Fail($"{at}.fixed: moeda inteira, 0 ou mais");
        if (!Number(o["everyDays"], out var every) || every < 1 || every > 365 || every != Math.Floor(every)) return Result<BillDef>.Fail($"{at}.everyDays: dias de 1 a 365");
        if (!Number(o["dueDays"], out var due) || due < 0 || due > 365 || due != Math.Floor(due)) return Result<BillDef>.Fail($"{at}.dueDays: dias de 0 a 365");
        if (o["perHour"] is not null && (!Number(o["perHour"], out perHour) || perHour < 0)) return Result<BillDef>.Fail($"{at}.perHour: moeda por hora de uso, 0 ou mais");
        if (o["lateFeeRate"] is not null && (!Number(o["lateFeeRate"], out fee) || fee is < 0 or > 1)) return Result<BillDef>.Fail($"{at}.lateFeeRate: de 0 a 1");
        double cut = 999;
        if (o["cutAfterDays"] is not null && (!Number(o["cutAfterDays"], out cut) || cut < 0)) return Result<BillDef>.Fail($"{at}.cutAfterDays: dias, 0 ou mais");
        if (o["firstIssueDay"] is not null && (!Number(o["firstIssueDay"], out firstDay) || firstDay < 0)) return Result<BillDef>.Fail($"{at}.firstIssueDay: dia, 0 ou mais");
        var meter = new List<string>();
        if (o["meterUses"] is JsonArray meterArray)
            foreach (var item in meterArray)
            {
                if (!Text(item, out var u) || !useIds.Contains(u)) return Result<BillDef>.Fail($"{at}.meterUses: '{item}' não é uso nem toggle de nenhum objeto");
                meter.Add(u);
            }

        var blocks = new List<string>();
        if (o["blocks"] is JsonArray blockArray)
            foreach (var item in blockArray)
            {
                if (!Text(item, out var u) || !useIds.Contains(u)) return Result<BillDef>.Fail($"{at}.blocks: '{item}' não é uso nem toggle de nenhum objeto");
                blocks.Add(u);
            }

        if (perHour > 0 && meter.Count == 0) return Result<BillDef>.Fail($"{at}.perHour: sem meterUses não há o que medir");
        bool allHouses = false; // #298 (#328): a conta que toda casa habitada tem (a luz), com ou sem emprego
        if (o["allHouses"] is { } all)
        {
            if (all.GetValueKind() is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False)) return Result<BillDef>.Fail($"{at}.allHouses: true ou false");
            allHouses = all.GetValue<bool>();
        }
        bool tenants = false;
        if (o["tenantsOnly"] is not null && (o["tenantsOnly"] is not JsonValue tv || !tv.TryGetValue(out tenants))) return Result<BillDef>.Fail($"{at}.tenantsOnly: verdadeiro ou falso");
        if (tenants && allHouses) return Result<BillDef>.Fail($"{at}.tenantsOnly: o aluguel não é conta de toda casa (allHouses)");
        double evict = 0;
        if (o["evictWarnDays"] is not null && (!Number(o["evictWarnDays"], out evict) || evict < 1 || evict > 365 || evict != Math.Floor(evict))) return Result<BillDef>.Fail($"{at}.evictWarnDays: dias de atraso de 1 a 365");
        if (evict > 0 && !tenants) return Result<BillDef>.Fail($"{at}.evictWarnDays: só no aluguel (tenantsOnly)");
        double retake = 0; // #355: a retomada da casa depois do aviso
        if (o["evictAfterDays"] is not null && (!Number(o["evictAfterDays"], out retake) || retake < 1 || retake > 365 || retake != Math.Floor(retake))) return Result<BillDef>.Fail($"{at}.evictAfterDays: dias de atraso de 1 a 365");
        if (retake > 0 && (!tenants || retake <= evict)) return Result<BillDef>.Fail($"{at}.evictAfterDays: só no aluguel (tenantsOnly) e depois do aviso (maior que evictWarnDays)");
        string? to = null;
        if (o["evictTo"] is not null && (o["evictTo"] is not JsonValue ev || !ev.TryGetValue(out to) || to is not ("kin" or "street"))) return Result<BillDef>.Fail($"{at}.evictTo: \"kin\" ou \"street\"");
        if (to is not null && retake == 0) return Result<BillDef>.Fail($"{at}.evictTo: só com evictAfterDays");
        if (retake > 0) to ??= "street";
        var surplus = ParseSurplus(o["surplus"], at, knownNeed);
        if (!surplus.IsSuccess) return Result<BillDef>.Fail(surplus.Error!);
        if (surplus.Value is not null && (tenants || fixedAmount > 0 || perHour > 0 || fee > 0 || blocks.Count > 0)) return Result<BillDef>.Fail($"{at}.surplus: a conta do que sobra não tem valor fixo, medidor, multa nem corte");
        return Result<BillDef>.Ok(new BillDef(id, name, (long)fixedAmount, (int)every, (int)due, meter, perHour, fee, (int)cut, blocks, (int)firstDay, allHouses, tenants, (int)evict, (int)retake, to) { Surplus = surplus.Value });
    }

    private static Result<CareerCatalog?> Fail(string error) => Result<CareerCatalog?>.Fail(error);

    private static bool Text(JsonNode? node, out string value)
    {
        value = "";
        if (node is JsonValue v && v.TryGetValue(out string? s) && s is not null) { value = s; return true; }
        return false;
    }

    private static bool Number(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue(out double d)) value = d;
        else if (v.TryGetValue(out int n)) value = n;
        else if (v.TryGetValue(out string? s) && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)) value = parsed;
        else return false;
        return double.IsFinite(value);
    }
}
