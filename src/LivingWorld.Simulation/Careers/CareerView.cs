using System.Text.Json.Serialization;
using LivingWorld.Domain.Population;
using LivingWorld.Domain.Shared;
using LivingWorld.Simulation.Core;

namespace LivingWorld.Simulation.Careers;

/// <summary>#263: o emprego de quem o corpo é, como o cartão e o painel de carreira o leem. Tudo vem do motor (o cliente só desenha): cargo, salário, horário, desempenho, o turno
/// de agora ou o próximo, o que falta para subir, as contas da casa, os avisos novos e as vagas que a última busca achou. Omitido (nulo) sem carreira nem conta no mundo.</summary>
public sealed record CareerView(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] JobView? Job,
    IReadOnlyList<BillView> Bills,
    IReadOnlyList<NoticeView> Notices,
    IReadOnlyList<ListingView> Listings,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? DayNames = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? StopKinds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<MateView>? Mates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? FreeWill = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? HoldKinds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LivingWorld.Simulation.Objects.FoodView? Food = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ErrandView? Errand = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<NoticeView>? House = null);

/// <summary>#298 (cliente): o corpo fora do mapa numa ida que não é o turno (o turno é <c>Job.Away</c>): <c>Kind</c> (<c>market</c>, <c>doctor</c>, <c>remedy</c>, <c>clothes</c>), a volta
/// (<c>BackMs</c>, <c>BackText</c>) e o lugar com nome (o posto do dado), para o HUD dizer onde está e quando volta em vez de parecer parado.</summary>
public sealed record ErrandView(string Kind, long BackMs, string BackText, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Place = null);

/// <summary>#267: quem mais da casa tem emprego: se está no trabalho e quando volta (para o aviso "Os dois estão fora — Rafael volta às 17:40").</summary>
public sealed record MateView(long Id, string Name, bool Away, long ReturnMs, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReturnText);

public sealed record JobView(
    string Career, string CareerName, string Title, int LevelIndex, int Levels, long WagePerHour, int StartHour, int Hours, IReadOnlyList<int> Days, int Score, int Shifts, long Earned,
    int Good, int PromoteAfter, double PromoteAt, double DemoteBelow, int Bad, int DemoteAfter, int Absences, int AbsencesToFire,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextTitle,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? NextWagePerHour,
    bool Away, long ReturnMs, long WorkEndMs, long ArriveMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? NextShiftMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? NextLeaveMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? NextShiftText,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CannotGo,
    bool CanGo, string? SkillName, double Skill,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReturnText = null);

public sealed record BillView(string Id, string Name, long Open, long Fee, long DueMs, bool Cut, bool Late, double Usage, string DueText, long SavingsTax = 0);

public sealed record NoticeView(long Id, long Ms, string Kind, string Text, long Amount, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Verb);

public sealed record ListingView(string Career, string CareerName, long Employer, string Title, long WagePerHour, int StartHour, int Hours, int Free, double Chance, int CommuteMin = 0);

public static class CareerViews
{
    /// <summary>A carreira da pessoa no instante atual. Nula quando o mundo não tem carreira nem conta (cenário sem o catálogo) ou o livro está vazio.</summary>
    public static CareerView? Of(WorldState world, Npc npc)
    {
        if (CareerWork.CatalogOf(world) is not { } catalog || world.Careers is not { } ledger) return null;
        long nowMs = world.CurrentDate.TotalMilliseconds;
        JobView? job = null;
        if (ledger.JobOf(npc.Id.Value) is { } j && catalog.Find(j.Career) is { } def)
        {
            var level = def.Levels[Math.Clamp(j.Level, 0, def.Levels.Count - 1)];
            var next = j.Level + 1 < def.Levels.Count ? def.Levels[j.Level + 1] : null;
            var shift = CareerWork.NextShift(world, catalog, j, nowMs);
            string? cannot = j.ReturnMs > 0 ? null : CareerWork.CannotGo(world, npc, nowMs);
            double skill = def.SkillId is { } sid ? npc.Skills.Get(new LivingWorld.Domain.Population.Skills.SkillType(sid)) : 0;
            job = new JobView(def.Id, def.Name, level.TitleFor(npc.Sex), j.Level, def.Levels.Count, level.WagePerHour, level.StartHour, level.Hours, level.Days, j.Score, j.Shifts, j.Earned,
                j.Good, level.PromoteAfter, level.PromoteAt, level.DemoteBelow, j.Bad, level.DemoteAfter, j.Absences, catalog.Rules.AbsencesToFire,
                next?.TitleFor(npc.Sex), next?.WagePerHour, j.ReturnMs > 0, j.ReturnMs, j.WorkEndMs, j.ArriveMs,
                shift?.Start, shift?.Leave, shift is { } s ? CareerWork.Clock(world, s.Start) : null, cannot, j.ReturnMs == 0 && cannot is null, def.SkillName, skill, j.ReturnMs > 0 ? CareerWork.Clock(world, j.ReturnMs) : null);
        }

        var bills = new List<BillView>();
        if (npc.Household is { } home)
            foreach (var state in ledger.Bills)
                if (state.Household == home.Value && state.Open > 0 && catalog.FindBill(state.Bill) is { } bill)
                    bills.Add(new BillView(bill.Id, bill.Name, state.Open, state.Fee, state.DueMs, state.Cut, nowMs >= state.DueMs, Math.Round(state.Usage, 2), CareerWork.Clock(world, state.DueMs), state.SavingsTax));

        List<NoticeView>? houseNotices = null; // #298: os avisos da casa que caíram para outro morador (a ida ao mercado do Rafael, a geladeira que quebrou): o painel da casa os mostra a quem joga
        if (npc.Household is { } houseId)
            foreach (var n in ledger.Notices)
                if (n.Npc != npc.Id.Value && n.Household == houseId.Value && IsHouseKind(n.Kind) && world.FindNpc(new NpcId(n.Npc)) is { } other && other.Household == houseId)
                    (houseNotices ??= []).Add(new NoticeView(n.Id, n.Ms, n.Kind, n.Text, n.Amount, n.Verb));
        if (houseNotices is { Count: > 8 }) houseNotices = houseNotices.TakeLast(8).ToList();
        var notices = ledger.Notices.Where(n => n.Npc == npc.Id.Value).TakeLast(12) // #272: o aviso é de UMA pessoa; "Npc == 0 e da casa" lia o aviso do NPC de id 0 (a Marina) como recado da casa inteira: o Rafael via a contratação e a recusa dela
            .Select(n => new NoticeView(n.Id, n.Ms, n.Kind, n.Text, n.Amount, n.Verb)).ToList();
        var listings = new List<ListingView>();
        if (job is null && CareerWork.SearchIsValid(world, catalog, npc, nowMs))
            foreach (var v in CareerWork.Vacancies(world, npc))
                listings.Add(new ListingView(v.Career.Id, v.Career.Name, v.Employer.Id.Value, v.Entry.TitleFor(npc.Sex), v.Entry.WagePerHour, v.Entry.StartHour, v.Entry.Hours, v.Free, Math.Round(v.Chance, 2), CareerWork.CommuteMinOf(world, npc, v.Career, v.Employer.Id.Value))); // #269: a ida do caminho real, não o número do cargo
        List<MateView>? mates = null;
        if (npc.Household is { } house)
            foreach (var other in ledger.Jobs)
                if (other.Npc != npc.Id.Value && world.FindNpc(new NpcId(other.Npc)) is { IsAlive: true } mate && mate.Household == house)
                    (mates ??= []).Add(other.ReturnMs <= 0 && CareerWork.ErrandOf(world, mate) is { } trip // #298: fora do turno, numa ida (o mercado, o posto, a loja): fora até a volta dela
                        ? new MateView(mate.Id.Value, mate.GivenName, true, trip.BackMs, CareerWork.Clock(world, trip.BackMs))
                        : new MateView(mate.Id.Value, mate.GivenName, other.ReturnMs > 0, other.ReturnMs, other.ReturnMs > 0 ? CareerWork.Clock(world, other.ReturnMs) : null));
        if (npc.Household is { } errandHouse && world.FindHousehold(errandHouse) is { } members) // #298: quem da casa sem emprego numa ida também está fora, com a volta
            foreach (var id in members.Members)
                if (id != npc.Id && world.FindNpc(id) is { IsAlive: true } mate && (mates is null || !mates.Any(m => m.Id == id.Value)) && CareerWork.ErrandOf(world, mate) is { } trip)
                    (mates ??= []).Add(new MateView(mate.Id.Value, mate.GivenName, true, trip.BackMs, CareerWork.Clock(world, trip.BackMs)));
        return job is null && bills.Count == 0 && notices.Count == 0 && listings.Count == 0 && !ledger.HasAccount(npc.Household?.Value ?? -1) ? null
            : new CareerView(job, bills, notices, listings, catalog.Rules.DayNames, LivingWorld.Simulation.Objects.CriticalNeeds.StopKindsFor(world, npc, catalog.Rules.StopKinds), mates,
                LivingWorld.Simulation.Objects.CriticalNeeds.RulesOf(world) is null ? null : LivingWorld.Simulation.Objects.CriticalNeeds.FreeWillOn(world, npc), // #268: o livre-arbítrio do corpo (ligar e desligar no HUD)
                catalog.Rules.HoldKinds, // #270: os avisos que ficam mais tempo na tela (desfecho da entrevista, falta ao turno)
                LivingWorld.Simulation.Objects.FoodSpoilage.ViewOf(world, npc), // #322: a despensa (fresco, passando, estragado) e a conta da comida da casa
                CareerWork.ErrandOf(world, npc) is { } away ? new ErrandView(away.Kind, away.BackMs, CareerWork.Clock(world, away.BackMs), away.Place) : null, // #298: a ida fora do mapa do corpo
                houseNotices);
    }

    /// <summary>#298: os tipos de aviso que são da casa, não da pessoa: as compras e as metas (<c>plan</c>), a peça de frio quebrada e consertada, a comida jogada fora (o lixo da casa) e as contas.</summary>
    private static bool IsHouseKind(string kind) => kind is LivingWorld.Simulation.Objects.HomePlan.NoticeKind or "food-broke" or "food-fixed" or "food-threw" || kind.StartsWith("bill-", StringComparison.Ordinal);
}
