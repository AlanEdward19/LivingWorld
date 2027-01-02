using System.Text.Json.Nodes;

namespace LivingWorld.Tests.Unit.Cities;

/// <summary>#258: o período do sandbox agora traz também o mercado do bairro e o comerciante que o abastece (<c>Seu Joaquim</c>). Os testes de vida em casa (necessidades,
/// objetos, interações do casal) querem só o casal: esta edição tira o comerciante e o mercado do JSON, sem mudar mais nada do cenário.</summary>
public static class SandboxFixtures
{
    public static string RepoRoot() => LivingWorld.Tests.Shared.RepoFolder.Root;

    /// <summary>#341: o tempo de antes, uma região a cada 5 células (7,5 m) em vez de uma para o bairro: o controle do frio de dentro de casa, e o mundo dos testes que precisam de duas soleiras com tempo
    /// diferente ou cujo achado (uma manhã fria, um dia de chuva da semente) é do tempo que aquelas regiões sorteavam.</summary>
    public static JsonObject RegionalWeather(JsonObject root)
    {
        root["RegionSize"] = 5;
        return root;
    }

    public static JsonObject Parse() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "periods", "sandbox-casal.json")))!.AsObject();

    /// <summary>#258: a entrada de uma necessidade no bloco <c>Needs</c> do período (fome, sede, sono e social estão nele).</summary>
    public static JsonObject Need(JsonObject root, string id) => root["Needs"]!.AsArray().Single(n => n!["id"]!.ToString() == id)!.AsObject();

    /// <summary>As necessidades de <paramref name="needs"/> no bloco <c>Needs</c> do período, por cima das que ele já tem de mesmo id (as outras ficam).</summary>
    public static JsonObject WithNeeds(JsonObject root, IEnumerable<JsonNode?> needs)
    {
        var own = root["Needs"]!.AsArray();
        foreach (var need in needs.Select(n => n!.DeepClone()).ToList())
        {
            foreach (var old in own.Where(o => o!["id"]!.ToString() == need["id"]!.ToString()).ToList()) own.Remove(old);
            own.Add(need);
        }

        return root;
    }

    /// <summary>#264: o período também traz a loja de móveis (2º local) e o marceneiro (3ª família); os testes do mercado do bairro (#258) querem só o casal, o mercado e o comerciante.</summary>
    /// <summary>#295: o plano do dia do catálogo sem as sessões de passatempo (<c>sessionMin</c>, <c>sessionWeight</c>): o controle de quem mede o lazer picado de antes, e o teste que mede outra coisa (o costume da visita no escuro) sem a TV no meio.</summary>
    public static JsonObject WithoutPastimeSessions(JsonObject root)
    {
        var plan = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!.DeepClone();
        plan["pastimes"]!.AsObject().Remove("sessionWeight");
        foreach (var item in plan["pastimes"]!["items"]!.AsArray()) item!.AsObject().Remove("sessionMin");
        root["DayPlan"] = plan;
        return root;
    }

    /// <summary>#297: o plano do dia do catálogo sem os passatempos do caráter e as saídas de casa (arrumar, cozinhar com capricho, as plantas, a caminhada, a praça, olhar a loja) e sem o desejo que a loja olhada dá:
    /// o controle de quem mede a vida antes deles, e o teste que mede outra coisa sem as saídas no meio.</summary>
    public static readonly string[] Pastimes297 = ["tidy", "bake", "garden", "walk", "square", "window-shop", "day-trip"];

    public static JsonObject WithoutPastimes297(JsonObject root)
    {
        var plan = (root["DayPlan"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!).DeepClone();
        var items = plan["pastimes"]!["items"]!.AsArray();
        foreach (var item in items.Where(i => Pastimes297.Contains(i!["id"]!.ToString())).ToList()) items.Remove(item);
        plan["pastimes"]!.AsObject().Remove("settleDark"); // e a acomodação de dia de antes (mais um episódio também à tarde)
        var goals = plan["goals"]!["items"]!.AsArray();
        foreach (var goal in goals.Where(g => g!["id"]!.ToString() == "seen-at-shop").ToList()) goals.Remove(goal);
        root["DayPlan"] = plan;
        return root;
    }

    /// <summary>#1027: a feira que abre sozinha, como antes (sem <c>fair.sellers</c> nem o passeio na feira): o controle, e o mundo do teste que mede outra coisa numa cena achada nele.</summary>
    public static JsonObject WithoutFairSellers(JsonObject root)
    {
        var fair = Shopping349(root)["groceries"]!["stores"]!.AsArray().Select(s => s!["fair"]).First(f => f is not null)!.AsObject();
        fair.Remove("sellers");
        fair["belowDays"] = 3;
        var plan = (root["DayPlan"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"]!).DeepClone();
        var items = plan["pastimes"]!["items"]!.AsArray();
        foreach (var item in items.Where(i => i!["id"]!.ToString() == "fair-stroll").ToList()) items.Remove(item);
        root["DayPlan"] = plan;
        return root;
    }

    public static JsonObject WithoutFurnitureShop(JsonObject root)
    {
        WithoutTradesman(root); // #431: o ofício de reparos tem o posto na loja: sai junto com ela
        var workplaces = root["Workplaces"]!.AsArray();
        workplaces.Remove(workplaces.Single(w => (int)w!["LocationTypeId"]! == 4)); // a loja de móveis (tipo 4); o mercado, o escritório e a escola (#263) ficam, e os lugares sem prédio (#349) também
        var households = root["AuthoredHouseholds"]!.AsArray();
        while (households.Count > 2) households.RemoveAt(households.Count - 1); // e o marceneiro e os vizinhos (#272): só o casal e o comerciante ficam
        var starts = root["CareerStart"]!.AsArray();
        foreach (var start in starts.Where(n => n!["Member"]!.ToString() is "Marcos" or "Helena" or "Seu Tomás").ToList()) starts.Remove(start); // #285: o marceneiro saiu junto com a loja
        var extends = root["CatalogExtends"]!.AsArray();
        foreach (var node in extends.Where(n => n!.ToString() == "home-build").ToList()) extends.Remove(node);
        WithoutMaking304(root); // #304: sem o bloco Home não há onde vender nem pôr a peça nova
        return DropOrphanTenancies(root); // #263: o aluguel da Helena sai com ela
    }

    /// <summary>#304: sem a invenção no sandbox, para o teste que tira do cenário o que ela exige (<c>Home</c>, <c>DayPlan.goals</c>) ou que mede a agenda de antes dela.</summary>
    public static JsonObject WithoutMaking304(JsonObject root)
    {
        var extends = root["CatalogExtends"]!.AsArray();
        foreach (var node in extends.Where(n => n!.ToString() == "making").ToList()) extends.Remove(node);
        return root;
    }

    /// <summary>#272: o período traz também os três vizinhos (Helena, Marcos e Dona Lúcia, as famílias 4 e 5). Os testes de emprego, contas e dinheiro do casal, do comerciante e do marceneiro (#263, #264) querem o mundo de antes da
    /// rodada 10: esta edição tira os vizinhos e o emprego deles, sem mudar mais nada.</summary>
    public static JsonObject WithoutNeighbors(JsonObject root)
    {
        WithoutTradesman(root); // #431: o Paulo (o ofício de reparos) também é de depois
        var households = root["AuthoredHouseholds"]!.AsArray();
        while (households.Count > 3) households.RemoveAt(households.Count - 1);
        var starts = root["CareerStart"]!.AsArray();
        foreach (var start in starts.Where(n => n!["Member"]!.ToString() is "Marcos" or "Helena").ToList()) starts.Remove(start);
        return DropOrphanTenancies(root);
    }

    /// <summary>#431: o sandbox de antes do ofício de reparos (Paulo, o filho do Seu Joaquim, na loja de móveis): sem ele, sem o cargo dele e com as 2 vagas de antes na loja. O controle de quem mede
    /// o ofício, e o mundo dos testes que montam outra coisa (o morador que conserta, o ofício de #427 no Seu Tomás).</summary>
    public static JsonObject WithoutTradesman(JsonObject root)
    {
        foreach (var h in root["AuthoredHouseholds"]!.AsArray())
        {
            var members = h!["Members"]!.AsArray();
            foreach (var paulo in members.Where(m => m!["Name"]!.ToString() == "Paulo").ToList()) members.Remove(paulo);
        }

        if (root["CareerStart"] is JsonArray starts)
            foreach (var start in starts.Where(n => n!["Member"]!.ToString() == "Paulo").ToList()) starts.Remove(start);
        if (root["Workplaces"]?.AsArray().SingleOrDefault(w => (int)w!["LocationTypeId"]! == 4) is { } store) store["MaxVacancies"] = 2;
        return root;
    }

    /// <summary>#272: tira do <c>CareerStart</c> quem não mora mais nas famílias autoradas (os testes que cortam famílias por posição não precisam saber quem tinha emprego).</summary>
    public static JsonObject DropOrphanStarts(JsonObject root)
    {
        if (root["CareerStart"] is not JsonArray starts) return root;
        var names = root["AuthoredHouseholds"]!.AsArray().SelectMany(h => h!["Members"]!.AsArray()).Select(m => m!["Name"]!.ToString()).ToHashSet();
        foreach (var start in starts.Where(n => !names.Contains(n!["Member"]!.ToString())).ToList()) starts.Remove(start);
        return DropOrphanTenancies(root);
    }

    /// <summary>#263: tira do <c>Tenancies</c> o aluguel de quem não mora mais nas famílias autoradas (inquilino ou locador).</summary>
    public static JsonObject DropOrphanTenancies(JsonObject root)
    {
        if (root["Tenancies"] is not JsonArray rents) return root;
        var names = root["AuthoredHouseholds"]!.AsArray().SelectMany(h => h!["Members"]!.AsArray()).Select(m => m!["Name"]!.ToString()).ToHashSet();
        foreach (var rent in rents.Where(n => !names.Contains(n!["Tenant"]!.ToString()) || !names.Contains(n!["Landlord"]!.ToString())).ToList()) rents.Remove(rent);
        return root;
    }

    /// <summary>#316: o sandbox sem a roupa como estado: sem o catálogo <c>clothes</c> e sem o guarda-roupa e a máquina de lavar na mobília de partida (os testes que remontam o <c>CatalogExtends</c> sem ele).</summary>
    public static JsonObject WithoutClothes(JsonObject root)
    {
        var extends = root["CatalogExtends"]!.AsArray();
        foreach (var node in extends.Where(n => n!.ToString() == "clothes").ToList()) extends.Remove(node);
        var furnished = root["Furnishings"]!["-1"]!.AsArray();
        foreach (var node in furnished.Where(n => n!.ToString() is "wardrobe" or "washer").ToList()) furnished.Remove(node);
        return root;
    }

    /// <summary>#360: o sandbox sem a resposta ao aperto de dinheiro (<c>Shopping.shortfall</c>: o básico barato, o fiado e o pedido de ajuda). A medida que é de outra coisa (a geladeira, o agasalho)
    /// e não do dinheiro da Dona Lúcia acabar no dia 7 corre no mundo de antes, hora a hora o mesmo; o efeito do aperto é medido em <c>Shortfall360Tests</c>.</summary>
    /// <summary>#350: o mundo de antes do orçamento até a renda: sem <c>goals.income</c> (a reserva dos desejos e da roupa sem a comida até a renda nem a poupança da renda fixa) e sem
    /// <c>shortfall.untilIncome</c> (no aperto, o básico inteiro no lugar do fresco).</summary>
    public static JsonObject WithoutIncomeBudget(JsonObject root)
    {
        var catalog = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!;
        var plan = catalog["DayPlan"]!.DeepClone();
        plan["goals"]!.AsObject().Remove("income");
        root["DayPlan"] = plan;
        Shopping349(root)["shortfall"]!.AsObject().Remove("untilIncome");
        return root;
    }

    /// <summary>#297 (AD-327): o balcão no aperto sem <c>untilIncome.lean</c> (a comida até a renda sempre com a linha da compra grande): o controle da sacola enxuta.</summary>
    public static JsonObject WithoutLeanBag(JsonObject root)
    {
        var shopping = (root["Shopping"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!).DeepClone();
        shopping["shortfall"]!["untilIncome"]!.AsObject().Remove("lean");
        root["Shopping"] = shopping;
        return root;
    }

    public static JsonObject WithoutShortfall(JsonObject root)
    {
        var shopping = Shopping349(root); // o bloco que outra edição já mexeu, se houver
        shopping.Remove("shortfall");
        return root;
    }

    /// <summary>#349: o mundo de antes da comida de fora: só o mercado do bairro (sem as outras lojas, a feira e os lugares de comer) e a pausa do turno alimentando de graça (sem a marmita). A medida que é de
    /// outra coisa e cujo controle foi achado nesse mundo corre nele; o efeito é medido em <c>MealsOut349Tests</c>.</summary>
    public static JsonObject WithoutMealsOut349(JsonObject root)
    {
        var shopping = Shopping349(root);
        shopping.Remove("mealsOut");
        var groceries = shopping["groceries"]!.AsObject();
        foreach (var key in new[] { "stores", "minuteCost", "shelfWear" }) groceries.Remove(key);
        groceries["big"]!.AsObject().Remove("earlyHours");
        Drop(shopping["supply"]!.AsArray(), "locationType");
        Drop(root["Workplaces"]!.AsArray(), "LocationTypeId");
        return root;

        static void Drop(JsonArray list, string key)
        {
            for (int i = list.Count - 1; i >= 0; i--) if ((int)list[i]![key]! is >= 6 and <= 9) list.RemoveAt(i);
        }
    }

    /// <summary>#1234: o bairro de antes da pia que faltava na casa de Seu Tomás (sem <c>Home.build.essentials</c>, peça nenhuma cede a vez). Com ela a agenda dos vizinhos muda um pouco em toda semente; a medida
    /// que é de outra coisa, com o limite achado naquele mundo, corre nele. A pia no lugar e ao alcance é cobrada em <c>HomeEssentials1234Tests</c>.</summary>
    public static JsonObject WithoutEssentials1234(JsonObject root)
    {
        root["Home"] ??= JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-build.json")))!["Home"]!.DeepClone();
        root["Home"]!["build"]!.AsObject().Remove("essentials");
        return root;
    }

    /// <summary>#349: o bloco <c>Shopping</c> do cenário (o do catálogo, copiado para a raiz, se ele não o declara), para o teste mexer.</summary>
    public static JsonObject Shopping349(JsonObject root)
    {
        if (root["Shopping"] is not JsonObject)
            root["Shopping"] = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"]!.DeepClone();
        return root["Shopping"]!.AsObject();
    }

    /// <summary>#505 (AD-365): o mundo de antes da comida por tipo (sem <c>life</c>, <c>sate</c>, <c>fun</c>, <c>diet</c>, <c>taste</c> nem os blocos <c>Spoilage.diet</c>/<c>thrift</c>). A medida que é
    /// de outra coisa e cujo controle foi achado nesse mundo corre nele; o efeito é medido em <c>FoodKinds505Tests</c>.</summary>
    public static JsonObject WithoutFoodKinds505(JsonObject root)
    {
        FoodKinds505Tests.Before505(root);
        return root;
    }

    /// <summary>#505: só sem a validade por tipo (<c>kinds[].life</c>): o fresco dura o tempo do alimento, o resto do dado fica.</summary>
    public static JsonObject WithoutKindLife505(JsonObject root) => EditSpoilage505(root, kind => kind.Remove("life"), null);

    /// <summary>#505: só sem o aperto da lista (<c>Spoilage.thrift</c>): no balcão a cesta não fica barata com o dinheiro curto, o resto do dado fica.</summary>
    public static JsonObject WithoutThrift505(JsonObject root) => EditSpoilage505(root, null, spoil => spoil.Remove("thrift"));

    private static JsonObject EditSpoilage505(JsonObject root, Action<JsonObject>? kind, Action<JsonObject>? block)
    {
        var spoil = (root["Spoilage"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Spoilage"])!.DeepClone().AsObject();
        if (kind is not null)
            foreach (var item in spoil["items"]!.AsArray())
                if (item!["kinds"] is JsonArray kinds)
                    foreach (var k in kinds) kind(k!.AsObject());
        block?.Invoke(spoil);
        root["Spoilage"] = spoil;
        return root;
    }

    /// <summary>#382: a cidade do sandbox sem caixa no dia 0 (o mundo de antes: a aposentadoria do dia 1 não cai e a primeira vem no dia 8). A medida que é de outra coisa e cujo controle foi achado
    /// nesse mundo corre nele; o efeito do caixa é medido em <c>CityTreasury382Tests</c>.</summary>
    public static JsonObject WithoutCityTreasury(JsonObject root)
    {
        root["Cities"]![0]!["Treasury"] = 0;
        return root;
    }

    /// <summary>#296: o bloco <c>Home.haul.daily</c> (o carro no dia a dia) do catálogo, copiado para o período, para o teste editar.</summary>
    public static JsonObject Daily296(JsonObject root)
    {
        root["Home"] ??= JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-build.json")))!["Home"]!.DeepClone();
        return root["Home"]!["haul"]!["daily"]!.AsObject();
    }

    /// <summary>#296: o período sem o carro no dia a dia: ele só busca móvel, como antes (o passeio de carro, sem carro, não sai).</summary>
    public static JsonObject WithoutDailyCar(JsonObject root)
    {
        if (root["Home"] is null) Daily296(root); // quem já tirou o carro pode tirar de novo (o bairro antigo o tira por conta própria)
        root["Home"]!["haul"]!.AsObject().Remove("daily");
        return root;
    }

    /// <summary>#422: o mundo de antes da busca do móvel: o pedido do plano sempre vem pela entrega (<c>Home.haul.choice</c> nulo). A medida que é de outra coisa e cujo controle foi achado
    /// nesse mundo corre nele (a taxa de entrega poupada muda o dinheiro da casa); o efeito da busca é medido em <c>NpcFetchesFurniture422Tests</c>.</summary>
    public static JsonObject WithoutHaulChoice(JsonObject root)
    {
        var home = root["Home"]?.AsObject() ?? JsonNode.Parse(JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-build.json")))!["Home"]!.ToJsonString())!.AsObject();
        home["haul"]!["choice"] = null;
        root["Home"] = home;
        return root;
    }

    /// <summary>#382: sem a espera entre idas da rápida pelo fresco (<c>topUp.minGapDays</c>): a casa volta ao mercado assim que o fresco passa da linha. Mantém o resto do bloco <c>Shopping</c> que
    /// <paramref name="root"/> já tenha (o de outro fixture).</summary>
    public static JsonObject WithoutFreshRunGap(JsonObject root)
    {
        var shopping = (root["Shopping"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["Shopping"])!.DeepClone();
        shopping["groceries"]!["topUp"]!.AsObject().Remove("minGapDays");
        root["Shopping"] = shopping;
        return root;
    }

    /// <summary>#387 (AD-316): o ritmo sem a noite perdida (<c>rhythm.bed.missedNightPts</c> 0): o vigia fica acordado de manhã depois do turno, o mundo de antes. A medida que é de outra coisa e cujo
    /// controle foi achado nesse mundo corre nele; o sono depois do turno é medido em <c>NightShiftSleep387Tests</c>. Mantém o <c>DayPlan</c> que <paramref name="root"/> já tenha.</summary>
    public static JsonObject WithoutMissedNight(JsonObject root)
    {
        var plan = (root["DayPlan"] ?? JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "catalog", "home-life.json")))!["DayPlan"])!.DeepClone();
        plan["rhythm"]!["bed"]!["missedNightPts"] = 0;
        root["DayPlan"] = plan;
        return root;
    }

    /// <summary>O mundo sem a loja de roupa (#1534) e o bar (#1281): chão das medidas de antes deles.</summary>
    public static JsonObject WithoutNewShops(JsonObject root) => WithoutPlacesFrom(root, 310);

    /// <summary>#1534: sem o catálogo de roupas em peças (e as lojas e o bar, que dependem dos cargos dele).</summary>
    public static JsonObject WithoutFashion(JsonObject root)
    {
        var catalogs = WithoutNewShops(root)["CatalogExtends"]!.AsArray();
        foreach (var node in catalogs.Where(n => n!.ToString() == "fashion").ToList()) catalogs.Remove(node);
        return root;
    }

    /// <summary>#1367: sem a garagem de ônibus (o último lugar da lista): sem ela não há vaga de motorista fora do mapa nem ônibus.</summary>
    public static JsonObject WithoutBus(JsonObject root) => WithoutPlacesFrom(root, 316);

    private static JsonObject WithoutPlacesFrom(JsonObject root, int type)
    {
        var places = root["Workplaces"]!.AsArray();
        bool[] goes = [.. places.Select(w => w!["LocationTypeId"]!.GetValue<int>() >= type)];
        foreach (var shop in places.Where((_, i) => goes[i]).ToList()) places.Remove(shop);
        var starts = root["CareerStart"] as JsonArray ?? [];
        foreach (var start in starts.Where(s => s!["Employer"] is not null).ToList())
        {
            int at = start!["Employer"]!.GetValue<int>();
            if (goes[at]) starts.Remove(start); // quem trabalha neles procura emprego, como antes
            else start["Employer"] = at - goes.Take(at).Count(g => g); // o emprego aponta o lugar pela posição na lista
        }

        foreach (var owner in root["Owners"] as JsonArray ?? []) // #1504: o dono também aponta o lugar pela posição
        {
            int at = owner!["Workplace"]!.GetValue<int>();
            owner["Workplace"] = at - goes.Take(at).Count(g => g);
        }

        return root;
    }

    /// <summary>#305: o sandbox sem a fé e sem o dom (o catálogo <c>faith</c> e os <c>Powers</c> das famílias): o mundo de antes, controle das medidas desta issue e chão das que são de outra coisa.</summary>
    public static JsonObject WithoutFaith(JsonObject root)
    {
        var catalogs = root["CatalogExtends"]!.AsArray();
        foreach (var node in catalogs.Where(n => n!.ToString() == "faith").ToList()) catalogs.Remove(node);
        foreach (var family in root["AuthoredHouseholds"]!.AsArray())
            foreach (var member in family!["Members"]!.AsArray()) member!.AsObject().Remove("Powers");
        return root;
    }

    /// <summary>Só o casal numa casa: sem o mercado, sem o comerciante e sem a rua pavimentada nem o quintal limpo (o que mexe no sorteio do lote).</summary>
    public static JsonObject CoupleOnly(JsonObject root)
    {
        root["Workplaces"] = new JsonArray();
        root["MarketLocationTypeIds"] = new JsonArray();
        root.Remove("CareerStart"); // #263: o emprego do Rafael mora num empregador que o casal sozinho não tem
        root["CatalogExtends"] = new JsonArray("home-life", "social", "moods"); // sem carreiras nem contas (#263): os testes de vida em casa não as querem; o humor (#262) fica
        WithoutClothes(root); // #316: nem a roupa
        WithoutFaith(root); // #305: nem a fé
        root["InitialPantryPerMember"] = 400; // #298: sem mercado o casal não tem onde comprar; a despensa longa de antes (a casa sozinha vive dela)
        var furnished = root["Furnishings"]!["-1"]!.AsArray();
        foreach (var node in furnished.Where(n => n!.ToString() == "newspaper").ToList()) furnished.Remove(node);
        var households = root["AuthoredHouseholds"]!.AsArray();
        while (households.Count > 1) households.RemoveAt(households.Count - 1);
        return DropOrphanTenancies(root); // #263: sem os vizinhos, sem o aluguel deles
    }

    /// <summary>#1426/#1433: a frota da Campina do Poente com a batida e a conta de combustível ligadas, que nenhum cenário traz ainda.</summary>
    public static void WithCrash(JsonObject root)
    {
        var town = JsonNode.Parse(File.ReadAllText(Path.Combine(RepoRoot(), "scenarios", "periods", "campina-do-poente.json")))!;
        root["Home"] = town["Home"]!.DeepClone();
        root["Home"]!["haul"]!["crash"] = new JsonObject();
        foreach (var family in root["AuthoredHouseholds"] as JsonArray ?? []) family!["Vehicle"] ??= "sedan"; // quem bate pesa sempre o mesmo
        var careers = root["Careers"] as JsonObject ?? (JsonObject)(root["Careers"] = new JsonObject());
        var bills = careers["bills"] as JsonArray ?? (JsonArray)(careers["bills"] = new JsonArray());
        bills.Add(JsonNode.Parse("""{"id": "combustivel", "name": "Combustível", "fixed": 0, "perHour": 4, "meterUses": ["vehicle:fuel"], "everyDays": 7, "dueDays": 3, "lateFeeRate": 0.05, "cutAfterDays": 2, "blocks": ["vehicle:fuel"], "firstIssueDay": 1, "allHouses": true}"""));
    }
}
